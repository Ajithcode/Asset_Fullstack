using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>What a call is for (written to the call log).</summary>
public sealed record IntegrationCall(string Trigger, string? Reference, string? ClientId);

/// <summary>The outcome of a call (after any retries).</summary>
public sealed record IntegrationResponse(bool Success, int? StatusCode, string? Body, JsonNode? Json, string? Error, long DurationMs, bool Retryable, string Url, int Attempts);

/// <summary>A system's address is refused by the network rules.</summary>
public sealed class IntegrationBlockedException(string message) : Exception(message);

/// <summary>
/// Which addresses the engine may call. Unless allowed in settings, only public addresses: no loopback, private ranges,
/// carrier-grade NAT, link-local (cloud metadata), multicast or reserved. Checked on the address actually connected to,
/// so a host name that later resolves to an internal address is refused too.
/// </summary>
public static class IntegrationNetworkGuard
{
    private static readonly IPNetwork[] Private =
    [
        IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("100.64.0.0/10"), IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("198.18.0.0/15"), IPNetwork.Parse("224.0.0.0/3"),
        IPNetwork.Parse("::1/128"), IPNetwork.Parse("::/128"), IPNetwork.Parse("fc00::/7"), IPNetwork.Parse("ff00::/8")
    ];

    private static readonly IPNetwork[] LinkLocal = [IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("fe80::/10")];

    public static bool IsLinkLocal(IPAddress address) => LinkLocal.Any(n => n.Contains(Normal(address)));

    public static bool IsPrivate(IPAddress address) => Private.Any(n => n.Contains(Normal(address)));

    private static IPAddress Normal(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>The host is in AllowedHosts ("host" or "*.domain").</summary>
    public static bool HostListed(string host, IntegrationEngineSettings settings) =>
        settings.AllowedHosts.Any(h => h.StartsWith("*.", StringComparison.Ordinal)
            ? host.EndsWith(h[1..], StringComparison.OrdinalIgnoreCase)
            : host.Equals(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a host may be used at all (when AllowedHosts is set, only those).</summary>
    public static string? HostProblem(string host, IntegrationEngineSettings settings) =>
        settings.AllowedHosts.Length > 0 && !HostListed(host, settings) ? $"{host} isn't one of the hosts systems may be at ({IntegrationText.Join(settings.AllowedHosts)})" : null;

    public static bool AddressAllowed(IPAddress address, string host, IntegrationEngineSettings settings)
    {
        if (HostListed(host, settings)) return true;
        if (IsLinkLocal(address)) return false;
        return settings.AllowPrivateNetworks || !IsPrivate(address);
    }

    /// <summary>The handler behind the engine's HttpClient: no redirects, no cookies, connects only to allowed addresses.</summary>
    public static SocketsHttpHandler Handler(IntegrationEngineSettings settings) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = async (context, cancellationToken) =>
        {
            var host = context.DnsEndPoint.Host;
            if (HostProblem(host, settings) is { } problem) throw new IntegrationBlockedException(problem);
            var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellationToken);
            var allowed = addresses.Where(a => AddressAllowed(a, host, settings)).ToArray();
            if (allowed.Length == 0)
            {
                throw new IntegrationBlockedException($"{host} is on a private or internal network, which systems may not use here (IntegrationEngine:AllowPrivateNetworks / AllowedHosts).");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };
}

/// <summary>
/// Calls outside systems: builds the address from the system and API operation, signs in (API key, basic, bearer token or
/// OAuth 2.0 client credentials with the token kept until it expires), retries timeouts / 408 / 429 / 5xx, caps the answer's
/// size and writes every try to the call log.
/// </summary>
public sealed class IntegrationHttp(
    IHttpClientFactory httpClients, IntegrationSecrets secrets, IntegrationCallLogRepository logs, IntegrationEndpointRepository endpoints,
    IntegrationEngineSettings settings, TimeProvider? clock = null, IntegrationOptionsRepository? options = null)
{
    public const string ClientName = "IntegrationEngine";

    private sealed class RateWindow
    {
        public long Minute;
        public int Calls;
    }

    private static readonly ConcurrentDictionary<string, RateWindow> Rates = new();

    private readonly ConcurrentDictionary<string, (IntegrationOptions Options, DateTime Until)> _options = new();

    /// <summary>The client's engine settings (read again after ten seconds).</summary>
    private async Task<IntegrationOptions> OptionsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var now = Now();
        if (_options.TryGetValue(clientId ?? "", out var known) && known.Until > now) return known.Options;
        var found = options is null ? new IntegrationOptions() : await options.InForceAsync(clientId, cancellationToken);
        _options[clientId ?? ""] = (found, now.AddSeconds(10));
        return found;
    }

    /// <summary>Waits for the next minute when a system had its calls for this one (counted per running service).</summary>
    private static async Task ThrottleAsync(string systemId, int limit, CancellationToken cancellationToken)
    {
        while (true)
        {
            var now = DateTime.UtcNow.Ticks;
            var minute = now / TimeSpan.TicksPerMinute;
            var window = Rates.GetOrAdd(systemId, _ => new RateWindow());
            lock (window)
            {
                if (window.Minute != minute) (window.Minute, window.Calls) = (minute, 0);
                if (window.Calls < Math.Max(1, limit))
                {
                    window.Calls++;
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromTicks((minute + 1) * TimeSpan.TicksPerMinute - now) + TimeSpan.FromMilliseconds(5), cancellationToken);
        }
    }

    /// <summary>Wait before the next try: always the same, growing by the same step, or doubling; at most 30 seconds.</summary>
    public static TimeSpan RetryWait(string backoff, int milliseconds, int attempt) => TimeSpan.FromMilliseconds(Math.Min(30_000, backoff switch
    {
        IntegrationBackoffs.Fixed => milliseconds,
        IntegrationBackoffs.Linear => (double)milliseconds * attempt,
        _ => milliseconds * Math.Pow(2, attempt - 1)
    }));

    private static readonly ConcurrentDictionary<string, (string Token, DateTime Until)> Tokens = new();

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>Calls one API operation; <paramref name="data"/> fills {placeholders}; <paramref name="body"/> is sent as JSON (POST / PUT / PATCH).</summary>
    public async Task<IntegrationResponse> CallAsync(
        IntegrationSystem system, IntegrationEndpoint endpoint, JsonNode? data, JsonNode? body, IReadOnlyDictionary<string, string>? extraQuery, IntegrationCall call,
        CancellationToken cancellationToken)
    {
        var (path, missing) = IntegrationMapper.Fill(endpoint.Path, data);
        var query = new List<KeyValuePair<string, string>>();
        foreach (var (name, template) in endpoint.Query)
        {
            var (value, absent) = IntegrationMapper.Fill(template, data, escape: false);
            missing.AddRange(absent);
            query.Add(KeyValuePair.Create(name, value));
        }

        foreach (var (name, value) in extraQuery ?? new Dictionary<string, string>()) query.Add(KeyValuePair.Create(name, value));

        var url = Url(system.BaseUrl, path, query);
        if (system.BaseUrl is null) return await RefuseAsync(system, endpoint, url, call, $"System {system.Code} has no address yet", cancellationToken);
        if (missing.Count > 0) return await RefuseAsync(system, endpoint, url, call, $"No value for {IntegrationText.Join(missing.Distinct())} in the record", cancellationToken);
        if (system.Status != IntegrationSystemStatus.Active) return await RefuseAsync(system, endpoint, url, call, $"System {system.Code} is inactive", cancellationToken);
        if (endpoint.Status != IntegrationEndpointStatus.Active) return await RefuseAsync(system, endpoint, url, call, $"API {endpoint.Code} is inactive", cancellationToken);

        var json = body is not null && IntegrationMethods.HasBody(endpoint.Method) ? body.ToJsonString() : null;
        var engine = await OptionsAsync(call.ClientId ?? system.ClientId, cancellationToken);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(endpoint.TimeoutSeconds ?? system.TimeoutSeconds ?? engine.TimeoutSeconds, 1, 300));
        var tries = 1 + Math.Clamp(endpoint.MaxRetries ?? engine.Retries, 0, 10);
        IntegrationResponse? response = null;
        var renewedToken = false;
        for (var attempt = 1; attempt <= tries; attempt++)
        {
            await ThrottleAsync(system.Id, engine.RateLimitPerMinute, cancellationToken);
            response = await SendAsync(system, endpoint.Method, url, endpoint.Headers, json, timeout, call, endpoint.Code, attempt, cancellationToken);
            if (response.StatusCode == 401 && system.AuthType == IntegrationAuthTypes.OAuth2 && !renewedToken)
            {
                Tokens.TryRemove(TokenKey(system), out _);   // the token may have been revoked: get a new one, once
                renewedToken = true;
                tries++;
                continue;
            }

            if (response.Success || !response.Retryable || attempt == tries) break;
            if (settings.RetryDelayMilliseconds > 0) await Task.Delay(RetryWait(engine.Backoff, settings.RetryDelayMilliseconds, attempt), cancellationToken);
        }

        await endpoints.RecordCallAsync(endpoint.Id, Now(), response!.StatusCode, response.Success, cancellationToken);
        return response;
    }

    /// <summary>GETs the system's health path once (no retries): healthy on 2xx / 3xx.</summary>
    public async Task<IntegrationResponse> CheckAsync(IntegrationSystem system, IntegrationCall call, CancellationToken cancellationToken) =>
        await SendAsync(system, IntegrationMethods.Get, Url(system.BaseUrl, system.HealthPath ?? "", []), new Dictionary<string, string>(), null,
            TimeSpan.FromSeconds(Math.Clamp(system.TimeoutSeconds ?? (await OptionsAsync(call.ClientId ?? system.ClientId, cancellationToken)).TimeoutSeconds, 1, 60)), call, null, 1, cancellationToken, healthy: code => code is >= 200 and < 400);

    public static string Url(string? baseUrl, string path, IEnumerable<KeyValuePair<string, string>> query)
    {
        var url = (baseUrl ?? "").TrimEnd('/') + (string.IsNullOrEmpty(path) ? "" : "/" + path.TrimStart('/'));
        var parts = query.Where(q => q.Value is not null).Select(q => $"{Uri.EscapeDataString(q.Key)}={Uri.EscapeDataString(q.Value)}").ToList();
        return parts.Count == 0 ? url : url + (url.Contains('?') ? "&" : "?") + string.Join("&", parts);
    }

    private async Task<IntegrationResponse> RefuseAsync(IntegrationSystem system, IntegrationEndpoint endpoint, string url, IntegrationCall call, string error, CancellationToken cancellationToken)
    {
        await LogAsync(system, endpoint.Code, endpoint.Method, url, call, 1, null, false, 0, error, null, null, cancellationToken);
        return new IntegrationResponse(false, null, null, null, error, 0, false, url, 0);
    }

    private async Task<IntegrationResponse> SendAsync(
        IntegrationSystem system, string method, string url, IReadOnlyDictionary<string, string> headers, string? json, TimeSpan timeout, IntegrationCall call,
        string? endpointCode, int attempt, CancellationToken cancellationToken, Func<int, bool>? healthy = null)
    {
        var watch = Stopwatch.StartNew();
        int? status = null;
        string? text = null;
        string? error = null;
        var retryable = false;
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            foreach (var (name, value) in system.Headers.Concat(headers)) request.Headers.TryAddWithoutValidation(name, value);
            request.Headers.Accept.ParseAdd("application/json");
            if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (await AuthorizeAsync(system, request, timeout, call, cancellationToken) is { } authProblem)
            {
                error = authProblem;
            }
            else
            {
                using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(timeout);
                using var answer = await httpClients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
                status = (int)answer.StatusCode;
                text = await ReadAsync(answer.Content, timeoutSource.Token);
                var ok = healthy?.Invoke(status.Value) ?? answer.IsSuccessStatusCode;
                if (!ok)
                {
                    error = $"{status} {answer.ReasonPhrase}".Trim() + (text is { Length: > 0 } ? $": {IntegrationText.Cut(text, 300)}" : "");
                    retryable = status is 408 or 429 or >= 500;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            error = $"No answer within {timeout.TotalSeconds:0} s";
            retryable = true;
        }
        catch (HttpRequestException exception) when (Blocked(exception) is { } blocked)
        {
            error = blocked.Message;
        }
        catch (HttpRequestException exception)
        {
            error = $"Couldn't reach {new Uri(url).Host}: {exception.Message}";
            retryable = true;
        }
        catch (IntegrationBlockedException blocked)
        {
            error = blocked.Message;
        }
        catch (InvalidDataException tooLarge)
        {
            error = tooLarge.Message;
        }

        watch.Stop();
        var success = error is null;
        await LogAsync(system, endpointCode, method, url, call, attempt, status, success, watch.ElapsedMilliseconds, error, json, text, cancellationToken);
        return new IntegrationResponse(success, status, text, success ? IntegrationJson.TryParse(text) : null, error, watch.ElapsedMilliseconds, retryable, url, attempt);
    }

    private static IntegrationBlockedException? Blocked(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is IntegrationBlockedException blocked) return blocked;
        }

        return null;
    }

    /// <summary>Reads at most <paramref name="maxBytes"/> of an answer (the rest is dropped), as UTF-8 text.</summary>
    public static async Task<string> ReadLimitedAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[maxBytes];
        var total = 0;
        int read;
        while (total < maxBytes && (read = await stream.ReadAsync(buffer.AsMemory(total, maxBytes - total), cancellationToken)) > 0) total += read;
        return System.Text.Encoding.UTF8.GetString(buffer, 0, total);
    }

    private async Task<string> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > settings.MaxResponseBytes) throw new InvalidDataException($"The answer is larger than {settings.MaxResponseBytes / 1024} KB");
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > settings.MaxResponseBytes) throw new InvalidDataException($"The answer is larger than {settings.MaxResponseBytes / 1024} KB");
            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Adds the sign-in to the request; a problem (no secret, token refused) instead.</summary>
    private async Task<string?> AuthorizeAsync(IntegrationSystem system, HttpRequestMessage request, TimeSpan timeout, IntegrationCall call, CancellationToken cancellationToken)
    {
        if (system.AuthType == IntegrationAuthTypes.None) return null;
        if (secrets.TryUnprotect(system.SecretProtected) is not { Length: > 0 } secret)
        {
            return system.SecretProtected is null ? $"System {system.Code} has no secret set" : $"System {system.Code}'s secret can't be read (the encryption key changed?): enter it again";
        }

        switch (system.AuthType)
        {
            case IntegrationAuthTypes.ApiKey:
                request.Headers.TryAddWithoutValidation(system.ApiKeyHeader ?? "X-API-Key", secret);
                return null;
            case IntegrationAuthTypes.Basic:
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{system.AuthUserName}:{secret}")));
                return null;
            case IntegrationAuthTypes.Bearer:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
                return null;
            case IntegrationAuthTypes.OAuth2:
                var (token, problem) = await TokenAsync(system, secret, timeout, call, cancellationToken);
                if (token is null) return problem;
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return null;
            default:
                return $"Unknown sign-in type {system.AuthType}";
        }
    }

    private static string TokenKey(IntegrationSystem system) => $"{system.Id}:{system.UpdatedAt?.Ticks}";

    /// <summary>An OAuth 2.0 client-credentials token, kept until a minute before it expires.</summary>
    private async Task<(string? Token, string? Problem)> TokenAsync(IntegrationSystem system, string secret, TimeSpan timeout, IntegrationCall call, CancellationToken cancellationToken)
    {
        var key = TokenKey(system);
        if (Tokens.TryGetValue(key, out var cached) && cached.Until > Now()) return (cached.Token, null);

        var form = new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["client_id"] = system.AuthUserName ?? "", ["client_secret"] = secret };
        if (!string.IsNullOrWhiteSpace(system.TokenScope)) form["scope"] = system.TokenScope;
        var watch = Stopwatch.StartNew();
        int? status = null;
        string? error;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, system.TokenUrl) { Content = new FormUrlEncodedContent(form) };
            request.Headers.Accept.ParseAdd("application/json");
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            using var answer = await httpClients.CreateClient(ClientName).SendAsync(request, timeoutSource.Token);
            status = (int)answer.StatusCode;
            var text = await ReadAsync(answer.Content, timeoutSource.Token);
            var json = IntegrationJson.TryParse(text);
            if (answer.IsSuccessStatusCode && IntegrationJson.Text(IntegrationJson.Get(json, "access_token")) is { Length: > 0 } token)
            {
                var seconds = int.TryParse(IntegrationJson.Text(IntegrationJson.Get(json, "expires_in")), out var s) ? s : 3600;
                Tokens[key] = (token, Now().AddSeconds(Math.Max(30, seconds - 60)));
                await LogAsync(system, "(token)", "POST", system.TokenUrl!, call, 1, status, true, watch.ElapsedMilliseconds, null, null, "(token issued)", cancellationToken);
                return (token, null);
            }

            error = $"Token refused: {status} {IntegrationText.Cut(IntegrationJson.Text(IntegrationJson.Get(json, "error_description")) ?? IntegrationJson.Text(IntegrationJson.Get(json, "error")) ?? text, 200)}";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            error = "No answer from the token address";
        }
        catch (Exception exception) when (exception is HttpRequestException or IntegrationBlockedException or InvalidDataException)
        {
            error = $"Couldn't get a token: {Blocked(exception)?.Message ?? exception.Message}";
        }

        await LogAsync(system, "(token)", "POST", system.TokenUrl ?? "", call, 1, status, false, watch.ElapsedMilliseconds, error, null, null, cancellationToken);
        return (null, error);
    }

    private async Task LogAsync(
        IntegrationSystem system, string? endpointCode, string method, string url, IntegrationCall call, int attempt, int? status, bool success, long ms, string? error,
        string? request, string? response, CancellationToken cancellationToken)
    {
        var engine = await OptionsAsync(call.ClientId ?? system.ClientId, CancellationToken.None);
        if (success && !engine.AuditLogging) return;
        await logs.AddAsync(new IntegrationCallLog
        {
            ClientId = call.ClientId ?? system.ClientId, At = Now(), Direction = IntegrationDirections.Outbound, Trigger = call.Trigger, Reference = call.Reference,
            SystemCode = system.Code, EndpointCode = endpointCode, Method = method, Url = IntegrationText.Cut(url, 1000)!, Attempt = attempt, StatusCode = status,
            Success = success, DurationMs = ms, Error = IntegrationText.Cut(error, 1000), RequestExcerpt = engine.PayloadLogging ? IntegrationText.Cut(request, settings.ExcerptLength) : null,
            ResponseExcerpt = engine.PayloadLogging ? IntegrationText.Cut(response, settings.ExcerptLength) : null
        }, CancellationToken.None);
    }
}
