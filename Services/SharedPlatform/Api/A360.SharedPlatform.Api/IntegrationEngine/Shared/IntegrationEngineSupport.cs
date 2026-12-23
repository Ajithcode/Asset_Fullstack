using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Api.NotificationEngine.EventBased;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

public sealed class IntegrationEngineSettings
{
    public const string SectionName = "IntegrationEngine";

    /// <summary>Header outside systems send their API key in.</summary>
    public const string KeyHeader = "X-Integration-Key";

    /// <summary>Base64 of 32 bytes; when empty, Integrations:SecretEncryptionKey (the one Administration uses) is taken.</summary>
    public string? SecretEncryptionKey { get; set; }

    /// <summary>Runs scheduled sync jobs, ERP posting tries and health checks.</summary>
    public bool WorkerEnabled { get; set; } = true;

    public int WorkerScanSeconds { get; set; } = 30;

    /// <summary>How often each system with a health path is checked.</summary>
    public int HealthCheckMinutes { get; set; } = 15;

    /// <summary>Failed checks in a row before a system counts as down (and people are told).</summary>
    public int DownAfterFailures { get; set; } = 2;

    public int CallLogRetentionDays { get; set; } = 30;

    /// <summary>Longest answer read from a system.</summary>
    public int MaxResponseBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>Records in one inbound push.</summary>
    public int MaxInboundRecords { get; set; } = 1000;

    /// <summary>Characters of each request / response kept in the call log.</summary>
    public int ExcerptLength { get; set; } = 2000;

    /// <summary>Wait before a retry, times the try number.</summary>
    public int RetryDelayMilliseconds { get; set; } = 500;

    /// <summary>Waits between ERP posting tries (the last one repeats).</summary>
    public int[] ErpRetryMinutes { get; set; } = [1, 5, 15, 60, 240];

    /// <summary>How long a worker owns a job run or posting before others may take it over.</summary>
    public int LeaseMinutes { get; set; } = 10;

    /// <summary>
    /// Systems may be on private networks (10.x, 192.168.x, localhost, …). Off: only public addresses are called, so
    /// nobody can use a system's address to reach internal services. Link-local addresses (cloud metadata) are always
    /// refused unless the host is in <see cref="AllowedHosts"/>.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; }

    /// <summary>When set, systems may only be at these hosts ("erp.example.com", "*.example.com"); they may then be private.</summary>
    public string[] AllowedHosts { get; set; } = [];

    /// <summary>
    /// Inbound keys' IP rules use the first X-Forwarded-For address when the call comes through a proxy on a private or
    /// loopback address (the gateway). Off: the connection's own address only (the header can't be trusted when the
    /// service is reachable directly).
    /// </summary>
    public bool TrustForwardedFor { get; set; }

    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Told in-app about failures (system down, ERP posting failed, sync run failed).</summary>
    public string[] AlertUsers { get; set; } = [];

    public string[] AlertRoles { get; set; } = [];

    /// <summary>Also publish failures to the Notification Engine, so its rules can add email, SMS and escalation.</summary>
    public bool PublishToNotificationEngine { get; set; } = true;

    public string SystemLink { get; set; } = "/shared-platform/integration-engine/systems/{id}";

    public string PostingLink { get; set; } = "/shared-platform/integration-engine/erp/postings/{id}";

    public string RunLink { get; set; } = "/shared-platform/integration-engine/sync/runs/{id}";

    /// <summary>API Catalogue: the address consumers call Asset360's APIs at, shown in examples, OpenAPI and Postman (e.g. https://api.asset360.com).</summary>
    public string? CatalogueBaseUrl { get; set; }

    /// <summary>
    /// API Catalogue: where Test API sends calls (usually the API gateway, e.g. http://localhost:5000); none: <see cref="CatalogueBaseUrl"/>;
    /// neither: Test API is off. The tester's own sign-in is sent along, so a test can do only what the tester may do.
    /// </summary>
    public string? CatalogueTestBaseUrl { get; set; }

    public int CatalogueTestTimeoutSeconds { get; set; } = 30;

    /// <summary>Modules offered on the Create API form (others may be typed).</summary>
    public string[] CatalogueModules { get; set; } =
        ["Asset360", "People360", "IoT Engine", "Maintenance", "Inventory", "Procurement", "Movement & Custody", "Shared Platform Services"];

    /// <summary>API Resources links (none: the entry is left out).</summary>
    public string? DocumentationUrl { get; set; }

    public string? SdkUrl { get; set; }

    public string? GuideUrl { get; set; }
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to the engine's own counters.</summary>
public sealed class IntegrationNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault SystemDefault = new("platform_integration_system", n => $"SYS-{n:D3}");
    private static readonly NumberingDefault EndpointDefault = new("platform_integration_endpoint", n => $"API-{n:D3}");
    private static readonly NumberingDefault ConnectorDefault = new("platform_integration_erp_connector", n => $"ERC-{n:D3}");
    private static readonly NumberingDefault PostingDefault = new("platform_integration_erp_posting", n => $"ERP-{n:D6}");
    private static readonly NumberingDefault JobDefault = new("platform_integration_sync_job", n => $"JOB-{n:D3}");
    private static readonly NumberingDefault RunDefault = new("platform_integration_sync_run", n => $"SYN-{n:D6}");
    private static readonly NumberingDefault CatalogueDefault = new("platform_integration_api_catalogue", n => $"CAT-{n:D3}");
    private static readonly NumberingDefault ConsumerDefault = new("platform_integration_api_consumer", n => $"CON-{n:D3}");

    public Task<string> SystemAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "Integration System", SystemDefault, clientId, ct);

    public Task<string> EndpointAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "Integration API", EndpointDefault, clientId, ct);

    public Task<string> ConnectorAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "ERP Connector", ConnectorDefault, clientId, ct);

    public Task<string> PostingAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "ERP Posting", PostingDefault, clientId, ct);

    public Task<string> JobAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "Sync Job", JobDefault, clientId, ct);

    public Task<string> RunAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "Sync Run", RunDefault, clientId, ct);

    public Task<string> CatalogueAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "Catalogue API", CatalogueDefault, clientId, ct);

    public Task<string> ConsumerAsync(string? clientId, CancellationToken ct) => numbering.NextAsync(Module, "API Consumer", ConsumerDefault, clientId, ct);
}

public static class IntegrationText
{
    private static readonly Regex CodePattern = new("^[A-Za-z0-9][A-Za-z0-9_-]{0,29}$", RegexOptions.Compiled);
    private static readonly Regex HeaderPattern = new("^[A-Za-z0-9!#%&'*+^_`|~-]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex SegmentPattern = new("^[A-Za-z_][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex IndexPattern = new("^[0-9]{1,5}$", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    /// <summary>Headers the engine sets itself, or that would hold a secret in plain sight.</summary>
    public static readonly string[] ReservedHeaders = ["Authorization", "Proxy-Authorization", "Cookie", "Host", "Content-Length", "Content-Type", "Transfer-Encoding", "Connection", IntegrationEngineSettings.KeyHeader];

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> List(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool IsCode(string? code) => code is not null && CodePattern.IsMatch(code);

    public static bool IsEmail(string? email) => email is not null && email.Length <= 200 && EmailPattern.IsMatch(email);

    public static bool IsHeaderName(string? name) => name is not null && HeaderPattern.IsMatch(name);

    /// <summary>A dotted path to read: names, or numbers for list items (lines.0.amount).</summary>
    public static bool IsSourcePath(string? path) =>
        path is { Length: > 0 and <= 300 } && path.Split('.').All(s => SegmentPattern.IsMatch(s) || IndexPattern.IsMatch(s));

    /// <summary>A dotted path to write: names only (stored as field names, so no '$' or empty parts).</summary>
    public static bool IsTargetPath(string? path) => path is { Length: > 0 and <= 300 } && path.Split('.').All(SegmentPattern.IsMatch);

    public static string Pick(string? value, string[] allowed, string fallback) =>
        value is null ? fallback : allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";

    public static string Join(IEnumerable<string> values) => string.Join(", ", values);

    public static string? Cut(string? text, int max) => text is null ? null : text.Length > max ? text[..max] + "…" : text;
}

/// <summary>Validation errors in the shape of Results.ValidationProblem.</summary>
public sealed class IntegrationErrors : Dictionary<string, string[]>
{
    public void Add(string field, string message) => this[field] = TryGetValue(field, out var list) ? [.. list, message] : [message];
}

/// <summary>Validation problems (400) raised from a service.</summary>
public sealed class IntegrationValidationException(IntegrationErrors errors) : Exception("Validation failed.")
{
    public IntegrationErrors Errors { get; } = errors;
}

/// <summary>Inbound API keys: random, shown once, kept as SHA-256.</summary>
public static class IntegrationKeys
{
    public static string NewKey() => "int_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();

    public static string Prefix(string key) => key[..Math.Min(10, key.Length)];

    /// <summary>Whether <paramref name="ip"/> matches one of the addresses or CIDR ranges (none listed: any address).</summary>
    public static bool IpAllowed(IPAddress? ip, IReadOnlyCollection<string> rules)
    {
        if (rules.Count == 0) return true;
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        foreach (var rule in rules)
        {
            if (rule.Contains('/') ? IPNetwork.TryParse(rule, out var network) && network.Contains(ip) : IPAddress.TryParse(rule, out var single) && single.Equals(ip))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsIpRule(string rule) => rule.Contains('/') ? IPNetwork.TryParse(rule, out _) : IPAddress.TryParse(rule, out _);
}

/// <summary>Encrypts system secrets at rest with AES-256-GCM: "v1:" + base64(nonce | tag | ciphertext) — the same format Administration uses.</summary>
public sealed class IntegrationSecrets
{
    public const string FallbackConfigurationKey = "Integrations:SecretEncryptionKey";

    private const string Version = "v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[]? _key;

    public IntegrationSecrets(string? base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key)) return;
        try
        {
            var key = Convert.FromBase64String(base64Key.Trim());
            _key = key.Length == 32 ? key : null;
        }
        catch (FormatException)
        {
            _key = null;
        }
    }

    public static IntegrationSecrets From(IConfiguration configuration, IntegrationEngineSettings settings) =>
        new(string.IsNullOrWhiteSpace(settings.SecretEncryptionKey) ? configuration[FallbackConfigurationKey] : settings.SecretEncryptionKey);

    /// <summary>A valid key is configured: secrets can be kept.</summary>
    public bool Available => _key is not null;

    public string Protect(string plaintext)
    {
        if (_key is null) throw PlatformException.Invalid($"Secrets can't be stored: set {IntegrationEngineSettings.SectionName}:SecretEncryptionKey (or {FallbackConfigurationKey}) to a base64 32-byte key.");
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var payload = new byte[NonceSize + TagSize + plain.Length];
        RandomNumberGenerator.Fill(payload.AsSpan(0, NonceSize));
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(payload.AsSpan(0, NonceSize), plain, payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize));
        return Version + Convert.ToBase64String(payload);
    }

    /// <summary>The secret, or null when it can't be read (no key, or encrypted with another key).</summary>
    public string? TryUnprotect(string? protectedValue)
    {
        if (_key is null || protectedValue is null || !protectedValue.StartsWith(Version, StringComparison.Ordinal)) return null;
        try
        {
            var payload = Convert.FromBase64String(protectedValue[Version.Length..]);
            if (payload.Length < NonceSize + TagSize) return null;
            var plain = new byte[payload.Length - NonceSize - TagSize];
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(payload.AsSpan(0, NonceSize), payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }

    public static string Hint(string secret) => "••••" + (secret.Length >= 8 ? secret[^4..] : "");
}

/// <summary>A failure people should hear about (outbox payload).</summary>
public sealed record IntegrationAlert(
    string EventId, string EventType, string Severity, string Title, string Message, string Reference, string Link, Dictionary<string, string> Data,
    string? ClientId, string? TenantId, DateTime At);

/// <summary>
/// Tells people about failures: in-app (Notifications module) to the configured users / roles, and as an event to the
/// Notification Engine, whose rules may add email, SMS and escalation. Queued in the shared outbox, keyed by the event.
/// </summary>
public sealed class IntegrationNotifier(IOutbox outbox, IntegrationEngineSettings settings)
{
    public const string SourceModule = "Shared Platform Services";

    public async Task RaiseAsync(IntegrationAlert alert, CancellationToken cancellationToken)
    {
        if (!settings.NotificationsEnabled) return;
        if (settings.AlertUsers.Length + settings.AlertRoles.Length > 0)
        {
            await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"{alert.EventId}:inapp", new NotificationEvent(
                alert.EventId, alert.EventType, SourceModule, alert.Title, alert.Message, alert.Severity, null, alert.Reference, alert.Link,
                [.. settings.AlertUsers], [.. settings.AlertRoles], alert.ClientId, alert.At), cancellationToken);
        }

        if (settings.PublishToNotificationEngine)
        {
            await outbox.EnqueueAsync(IntegrationNotificationEngineHandler.MessageType, $"{alert.EventId}:engine", alert, cancellationToken);
        }
    }

    /// <summary>A test alert someone sent from the Message Broker tab.</summary>
    public Task TestAsync(string message, string actor, string? clientId, string? tenantId, DateTime at, CancellationToken cancellationToken) => RaiseAsync(new IntegrationAlert(
        $"integration-test:{Guid.NewGuid():N}", "integration.test", NotificationSeverities.Info, "Test alert from the Integration Engine", message, "Test",
        "/platform-services/integration-engine", new() { ["sentBy"] = actor }, clientId, tenantId, at), cancellationToken);

    public Task SystemDownAsync(IntegrationSystem system, DateTime at, CancellationToken cancellationToken) => RaiseAsync(new IntegrationAlert(
        $"integration-system-down:{system.Id}:{system.DownSince:yyyyMMddHHmmss}", NotificationEventTypes.IntegrationSystemDown, NotificationSeverities.High,
        $"{system.Name} is unreachable", $"{system.Code} {system.Name} failed {system.ConsecutiveFailures} health checks in a row: {system.LastCheckMessage}",
        system.Code, settings.SystemLink.Replace("{id}", system.Id),
        new() { ["systemCode"] = system.Code, ["systemName"] = system.Name, ["category"] = system.Category, ["error"] = system.LastCheckMessage ?? "" },
        system.ClientId, system.TenantId, at), cancellationToken);

    public Task PostingFailedAsync(ErpPosting posting, DateTime at, CancellationToken cancellationToken) => RaiseAsync(new IntegrationAlert(
        $"integration-erp-posting-failed:{posting.Id}:{posting.Attempts}", NotificationEventTypes.IntegrationErpPostingFailed, NotificationSeverities.High,
        $"ERP posting {posting.Number} failed", $"{posting.DocumentType} {posting.SourceReference ?? posting.SourceRecordId} could not be posted to {posting.ConnectorCode} after {posting.Attempts} tries: {posting.LastError}",
        posting.Number, settings.PostingLink.Replace("{id}", posting.Id),
        new() { ["postingNumber"] = posting.Number, ["connectorCode"] = posting.ConnectorCode, ["documentType"] = posting.DocumentType,
                ["sourceReference"] = posting.SourceReference ?? "", ["error"] = posting.LastError ?? "" },
        posting.ClientId, posting.TenantId, at), cancellationToken);

    public Task SyncFailedAsync(SyncRun run, DateTime at, CancellationToken cancellationToken) => RaiseAsync(new IntegrationAlert(
        $"integration-sync-failed:{run.Id}", NotificationEventTypes.IntegrationSyncFailed, run.Status == SyncRunStatus.Failed ? NotificationSeverities.High : NotificationSeverities.Medium,
        $"Sync {run.JobCode} {(run.Status == SyncRunStatus.Failed ? "failed" : "had errors")}",
        run.Message ?? $"{run.Failed} record(s) failed in run {run.Number}" + (run.Errors.Count > 0 ? $", e.g. {run.Errors[0].Key}: {run.Errors[0].Message}" : "."),
        run.Number, settings.RunLink.Replace("{id}", run.Id),
        new() { ["runNumber"] = run.Number, ["jobCode"] = run.JobCode, ["status"] = run.Status ?? "", ["failed"] = run.Failed.ToString() },
        run.ClientId, run.TenantId, at), cancellationToken);
}

/// <summary>Publishes an Integration Engine failure to the Notification Engine's event intake (idempotent on its event id).</summary>
public sealed class IntegrationNotificationEngineHandler(IServiceScopeFactory scopes) : IOutboxHandler
{
    public const string MessageType = "integration-engine.notification-event";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var a = message.PayloadAs<IntegrationAlert>();
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationEventProcessor>().PublishAsync(new PublishNotificationEventCommand(
            a.EventId, a.EventType, IntegrationNotifier.SourceModule, a.Severity, a.Title, a.Message, a.Reference, null, a.Link, a.Data, [], [], a.At, a.ClientId, a.TenantId),
            cancellationToken);

        // The alert address of the engine's Settings tab: one email per alert (the key keeps retries from sending it twice).
        var options = await scope.ServiceProvider.GetRequiredService<IntegrationOptionsRepository>().InForceAsync(a.ClientId, cancellationToken);
        if (options.AlertEmail is not { Length: > 0 } address) return;
        await scope.ServiceProvider.GetRequiredService<NotificationSender>().SendAsync(EmailOf(a, address, options.Environment), cancellationToken);
    }

    public static NotificationSendRequest EmailOf(IntegrationAlert a, string address, string environment)
    {
        var values = new Dictionary<string, string>(a.Data, StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = a.Title, ["message"] = a.Message, ["severity"] = a.Severity, ["sourceModule"] = IntegrationNotifier.SourceModule, ["reference"] = a.Reference, ["link"] = a.Link
        };
        return new NotificationSendRequest($"{a.EventId}:alert-email", NotificationDeliveryOrigins.Event, [NotificationChannelNames.Email], null, values, [], [], [address], a.EventType,
            IntegrationNotifier.SourceModule, a.Severity, a.Reference, null, a.Link, a.EventId, a.ClientId, a.TenantId,
            Prefix: environment == IntegrationStages.Production ? null : $"[{environment}] ");
    }
}

/// <summary>PlatformAccess.RunAsync that also answers validation refusals with 400.</summary>
public static class IntegrationAccess
{
    public static Task<IResult> RunAsync(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken, Func<PlatformCaller, Task<IResult>> body,
        string action) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            try
            {
                return await body(caller);
            }
            catch (IntegrationValidationException invalid)
            {
                return Results.ValidationProblem(invalid.Errors);
            }
        }, action);
}

/// <summary>Checks http(s) addresses and header lists the same way everywhere.</summary>
public static class IntegrationChecks
{
    public static string? Address(string? value, string field, IntegrationErrors errors, IntegrationEngineSettings settings)
    {
        var text = IntegrationText.Clean(value);
        if (text is null || text.Length > 500 || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            errors.Add(field, "Give an http(s) address (at most 500 characters)");
            return text;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo)) errors.Add(field, "Don't put credentials in the address: use the sign-in settings");
        if (IntegrationNetworkGuard.HostProblem(uri.Host, settings) is { } problem) errors.Add(field, problem);
        return text;
    }

    public static Dictionary<string, string> Headers(Dictionary<string, string>? headers, string field, IntegrationErrors errors)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawName, value) in headers ?? [])
        {
            var name = rawName?.Trim() ?? "";
            if (!IntegrationText.IsHeaderName(name)) errors.Add(field, $"\"{name}\" isn't a header name");
            else if (IntegrationText.ReservedHeaders.Contains(name, StringComparer.OrdinalIgnoreCase)) errors.Add(field, $"{name} is set by the engine (sign-in goes in the system's authentication)");
            else if (value is null || value.Length > 1000 || value.Contains('\r') || value.Contains('\n')) errors.Add(field, $"{name}: value is one line of at most 1000 characters");
            else result[name] = value;
        }

        if (result.Count > 30) errors.Add(field, "At most 30 headers");
        return new Dictionary<string, string>(result, StringComparer.Ordinal);
    }
}
