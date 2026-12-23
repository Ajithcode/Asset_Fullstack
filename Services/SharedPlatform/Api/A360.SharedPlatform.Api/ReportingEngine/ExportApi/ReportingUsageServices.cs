using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Security;
using A360.SharedPlatform.Api.IntegrationEngine.Shared;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

/// <summary>Settings as typed; what is left out stays as it is.</summary>
public sealed record SaveReportingSettingsRequest(
    string? DefaultFormat = null, int? RetentionDays = null, int? RateLimitPerHour = null, List<string>? IpAllowlist = null, bool? Watermark = null,
    int? RefreshSeconds = null, int? CacheSeconds = null, bool? RefreshOnOpen = null);

/// <summary>The settings in force for a client: its own, else the service's.</summary>
public sealed record ReportingClientView(
    string? DefaultFormat, int RetentionDays, int RateLimitPerHour, IReadOnlyList<string> IpAllowlist, bool Watermark, int RefreshSeconds, int CacheSeconds,
    bool RefreshOnOpen, bool Saved, DateTime? UpdatedAt, string? UpdatedBy);

public sealed class ReportingClientSettingsService(ReportingClientSettingsRepository repository, ReportingEngineSettings settings)
{
    public async Task<ReportingClientView> GetAsync(string? clientId, CancellationToken cancellationToken) => View(await repository.ForClientAsync(clientId, cancellationToken));

    private ReportingClientView View(ReportingClientSettings? s) => new(
        s?.DefaultFormat, s?.RetentionDays ?? settings.KeepExportFilesDays, s?.RateLimitPerHour ?? settings.ApiCallsPerHour, s?.IpAllowlist ?? [], s?.Watermark ?? false,
        s?.RefreshSeconds ?? 300, s?.CacheSeconds ?? 0, s?.RefreshOnOpen ?? true, s is not null, s?.UpdatedAt, s?.UpdatedBy);

    public async Task<ReportingClientView> SaveAsync(SaveReportingSettingsRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (!caller.Allows(A360Actions.Edit)) throw PlatformException.Forbidden($"Changing the reporting settings needs the edit permission of {PlatformAccess.PermissionModule}");
        var now = DateTime.UtcNow;
        var saved = await repository.ForClientAsync(caller.ClientId, cancellationToken)
                    ?? new ReportingClientSettings { Id = "", ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };
        if (request.DefaultFormat is not null)
        {
            saved.DefaultFormat = ExportFormats.Parse(request.DefaultFormat) is { } format && format != ExportFormats.Json
                ? format : throw PlatformException.Invalid($"Default format is one of {string.Join(", ", ExportFormats.Cards.Select(c => c.Label))}");
        }

        if (request.RetentionDays is { } days) saved.RetentionDays = days is >= 1 and <= 730 ? days : throw PlatformException.Invalid("Export files are kept 1 to 730 days");
        if (request.RateLimitPerHour is { } rate) saved.RateLimitPerHour = rate is >= 1 and <= 1_000_000 ? rate : throw PlatformException.Invalid("The rate limit is 1 to 1,000,000 calls an hour");
        if (request.IpAllowlist is not null)
        {
            var rules = request.IpAllowlist.Select(r => r?.Trim() ?? "").Where(r => r.Length > 0).Distinct().ToList();
            if (rules.Count > 50) throw PlatformException.Invalid("At most 50 addresses in the IP allowlist");
            if (rules.FirstOrDefault(r => !IntegrationKeys.IsIpRule(r)) is { } wrong) throw PlatformException.Invalid($"'{wrong}' is not an IP address or range (52.18.4.10, 10.0.0.0/24)");
            saved.IpAllowlist = rules;
        }

        if (request.Watermark is { } watermark) saved.Watermark = watermark;
        if (request.RefreshSeconds is { } refresh) saved.RefreshSeconds = refresh is 0 or (>= 30 and <= 86_400) ? refresh : throw PlatformException.Invalid("Refresh every 30 seconds to 24 hours, or 0 for by hand");
        if (request.CacheSeconds is { } cache) saved.CacheSeconds = cache is >= 0 and <= 3600 ? cache : throw PlatformException.Invalid("Figures are reused for at most an hour");
        if (request.RefreshOnOpen is { } open) saved.RefreshOnOpen = open;
        saved.UpdatedAt = now;
        saved.UpdatedBy = caller.Actor.Name;
        await repository.SaveAsync(saved, cancellationToken);
        return View(saved);
    }
}

/// <summary>The external API's rules (addresses, calls per hour), its log, and the figures of the Export / API cards.</summary>
public sealed class ReportApiUsageService(
    ReportApiCallRepository calls, ReportExportRepository exports, ReportApiKeyRepository keys, ReportingClientSettingsService clientSettings, ReportingEngineSettings settings)
{
    /// <summary>Refuses a call from an address that isn't allowed (403) or beyond the key's calls of this hour (429).</summary>
    public async Task CheckAsync(ReportApiKey key, IPAddress? address, HttpContext context, CancellationToken cancellationToken)
    {
        var rules = await clientSettings.GetAsync(key.ClientId, cancellationToken);
        if (rules.IpAllowlist.Count > 0 && !IntegrationKeys.IpAllowed(address, rules.IpAllowlist))
        {
            throw PlatformException.Forbidden("This address may not call the reporting API (Export / API › Settings › IP allowlist)");
        }

        var now = DateTime.UtcNow;
        var made = await calls.CountInHourAsync(key.Id, now, cancellationToken);
        context.Response.Headers["X-RateLimit-Limit"] = rules.RateLimitPerHour.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers["X-RateLimit-Remaining"] = Math.Max(0, rules.RateLimitPerHour - made).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (made <= rules.RateLimitPerHour) return;
        context.Response.Headers.RetryAfter = ((int)Math.Ceiling((now.Date.AddHours(now.Hour + 1) - now).TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        throw new PlatformException(StatusCodes.Status429TooManyRequests, $"This key has made its {rules.RateLimitPerHour:#,0} calls of this hour; try again in the next one");
    }

    public Task LogAsync(ReportApiKey key, HttpContext context, IPAddress? address, int status, long ms, string? error)
    {
        var now = DateTime.UtcNow;
        var path = context.Request.Path.Value ?? "";
        return calls.CreateAsync(new ReportApiCall
        {
            ClientId = key.ClientId, TenantId = key.TenantId, At = now, CreatedAt = now, Method = context.Request.Method, Path = path.Length > 200 ? path[..200] : path,
            StatusCode = status, TookMs = ms, ApiKeyId = key.Id, ApiKeyName = key.Name, IpAddress = address?.ToString(), Error = ReportText.Clean(error, 300),
            ExpiresAt = now.AddDays(Math.Max(62, settings.KeepApiCallsDays))
        }, CancellationToken.None);
    }

    /// <summary>Everyone's with the view permission, else only what the caller's own keys did.</summary>
    private async Task<IReadOnlyList<string>?> KeysOfAsync(PlatformCaller caller, CancellationToken cancellationToken) =>
        caller.Actor.FullAccess || caller.Allows(A360Actions.View) ? null
            : (await keys.SearchAsync(caller.ClientId, caller.Actor.Keys, null, cancellationToken)).Select(k => k.Id).ToList();

    public async Task<(IReadOnlyList<ReportApiCall> Items, long Total)> SearchAsync(
        string? status, DateTime? from, DateTime? to, int skip, int take, PlatformCaller caller, CancellationToken cancellationToken) =>
        await calls.SearchAsync(caller.ClientId, await KeysOfAsync(caller, cancellationToken),
            status?.ToLowerInvariant() switch { "ok" => false, "error" => true, _ => null }, from, to, skip, take, cancellationToken);

    /// <summary>The cards: this month against the same days of last month, active keys, and how the calls went.</summary>
    public async Task<object> SummaryAsync(PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (zone, _) = ReportText.Zone(settings.TimeZone);
        var now = DateTime.UtcNow;
        var local = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
        DateTime Start(DateTime month) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(month.Year, month.Month, 1, 0, 0, 0, DateTimeKind.Unspecified), zone);
        var (month, before) = (Start(local), Start(local.AddMonths(-1)));
        var sameDay = before + (now - month) is var end && end > month ? month : end;
        var mine = await KeysOfAsync(caller, cancellationToken);
        var byKeys = mine is null ? null : caller.Actor.Keys;
        var exported = await exports.CountMadeAsync(caller.ClientId, byKeys, month, now.AddMinutes(1), cancellationToken);
        var exportedBefore = await exports.CountMadeAsync(caller.ClientId, byKeys, before, sameDay, cancellationToken);
        var called = await calls.FiguresAsync(caller.ClientId, mine, month, now.AddMinutes(1), cancellationToken);
        var calledBefore = await calls.FiguresAsync(caller.ClientId, mine, before, sameDay, cancellationToken);
        var recent = await calls.FiguresAsync(caller.ClientId, mine, now.AddDays(-30), now.AddMinutes(1), cancellationToken);
        static double? Change(long value, long was) => was == 0 ? null : Math.Round((value - was) * 100d / was, 1);
        return new
        {
            ExportsThisMonth = exported, ExportsChangePercent = Change(exported, exportedBefore), ApiCallsThisMonth = called.Calls,
            ApiCallsChangePercent = Change(called.Calls, calledBefore.Calls),
            ActiveKeys = (await keys.SearchAsync(caller.ClientId, mine is null ? null : caller.Actor.Keys, ReportApiKeyStatus.Active, cancellationToken)).Count(k => k.ExpiresAt is null || k.ExpiresAt > now),
            AverageResponseMs = called.AverageMs is { } ms ? (long?)Math.Round(ms) : null,
            // Whether the service was up can't be told from inside it: the share of calls it answered without failing is what is known.
            AnsweredPercent = recent.Calls == 0 ? null : (double?)Math.Round((recent.Calls - recent.ServerErrors) * 100d / recent.Calls, 2)
        };
    }
}

/// <summary>A data feed as typed. <c>Token</c>: null keeps it, "" removes it.</summary>
public sealed record SaveFeedRequest(string? Name = null, string? Report = null, string? Format = null, string? Url = null, string? Token = null, string? Frequency = null);

/// <summary>
/// Data feeds: a report's rows posted to another system's address every hour, day or week, with the owner's permissions
/// as they were when it was saved. Sent through the Integration Engine's guarded client, so not to internal addresses.
/// </summary>
public sealed class ReportDataFeedService(
    ReportDataFeedRepository feeds, ReportService reports, ReportRunner runner, ExportService exports, ReportingNumbers numbers, ReportingEngineSettings settings,
    IntegrationSecrets secrets, IntegrationEngineSettings network, IHttpClientFactory httpClients, IOutbox outbox)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public Task<IReadOnlyList<ReportDataFeed>> SearchAsync(PlatformCaller caller, CancellationToken cancellationToken) =>
        feeds.SearchAsync(caller.ClientId, caller.Actor.FullAccess || caller.Allows(A360Actions.View) ? null : caller.Actor.Keys, cancellationToken);

    public async Task<ReportDataFeed> SaveAsync(string? id, SaveFeedRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (caller.Actor.IsService) throw PlatformException.Forbidden("A feed runs as a person; sign in as one to set it up");
        var now = DateTime.UtcNow;
        if (id is null && !caller.Allows(A360Actions.Create)) throw PlatformException.Forbidden($"Creating a data feed needs the create permission of {PlatformAccess.PermissionModule}");
        var feed = id is null
            ? new ReportDataFeed
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, Status = ReportScheduleStatus.Active, TimeZone = ReportText.Zone(settings.TimeZone).Iana,
                CreatedAt = now, CreatedBy = caller.Actor.Name
            }
            : await EditableAsync(id, caller, A360Actions.Edit, cancellationToken);
        feed.Name = ReportText.Clean(request.Name, 120) ?? (id is null ? throw PlatformException.Invalid("Name is required") : feed.Name);
        if (await feeds.NameTakenAsync(feed.Name, caller.ClientId, id is null ? null : feed.Id, cancellationToken)) throw PlatformException.Conflict($"A feed called {feed.Name} exists");
        // Whoever saves it gives it their permissions, so they need them for the report it sends (also when only its address changes).
        var report = await reports.GetAsync((request.Report ?? feed.ReportCode)?.Trim() ?? throw PlatformException.Invalid("Choose the report whose rows are sent"), caller, cancellationToken);
        runner.RequireAccess(runner.Plan(report).Source, caller, export: true);
        (feed.ReportCode, feed.ReportName) = (report.Code, report.Name);
        if (request.Format is not null)
        {
            feed.Format = ExportFormats.Parse(request.Format) is { } format && format is ExportFormats.Json or ExportFormats.Csv
                ? ExportFormats.Parse(request.Format)! : throw PlatformException.Invalid("A feed is sent as JSON or CSV");
        }

        if (request.Url is not null || id is null)
        {
            var url = Address(request.Url);
            if (id is not null && request.Token is null && feed.TokenProtected is not null && !SameHost(url, feed.Url)) throw PlatformException.Invalid("Another host: enter its access token again");
            feed.Url = url;
        }

        if (request.Token is { } token)
        {
            if (token.Length > 2000 || token.Any(char.IsControl)) throw PlatformException.Invalid("The access token is too long or has characters that can't be sent");
            feed.TokenProtected = string.IsNullOrWhiteSpace(token) ? null : secrets.Protect(token.Trim());
        }

        if (request.Frequency is not null) feed.Frequency = ReportText.Pick(request.Frequency, FeedFrequencies.All) ?? throw PlatformException.Invalid($"Frequency is one of {string.Join(", ", FeedFrequencies.All)}");
        (feed.Owner, feed.OwnerKeys, feed.Access) = (caller.Actor.Name, caller.Actor.Keys.ToList(), ReportAccess.Snapshot(caller));
        if (feed.Status == ReportScheduleStatus.Active) feed.NextRunAt = Next(feed, now);
        (feed.UpdatedAt, feed.UpdatedBy) = (now, caller.Actor.Name);
        if (id is null)
        {
            feed.Code = await numbers.FeedAsync(caller.ClientId, cancellationToken);
            await feeds.CreateAsync(feed, cancellationToken);
        }
        else await feeds.UpdateAsync(feed.Id, feed, cancellationToken);
        return feed;
    }

    public async Task<ReportDataFeed> SetStatusAsync(string id, string status, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var feed = await EditableAsync(id, caller, A360Actions.Edit, cancellationToken);
        (feed.Status, feed.NextRunAt) = (status, status == ReportScheduleStatus.Active ? Next(feed, DateTime.UtcNow) : null);
        (feed.UpdatedAt, feed.UpdatedBy) = (DateTime.UtcNow, caller.Actor.Name);
        await feeds.UpdateAsync(feed.Id, feed, cancellationToken);
        return feed;
    }

    public async Task<ReportDataFeed> DeleteAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var feed = await EditableAsync(id, caller, A360Actions.Delete, cancellationToken);
        (feed.IsDeleted, feed.TokenProtected, feed.UpdatedAt, feed.UpdatedBy) = (true, null, DateTime.UtcNow, caller.Actor.Name);
        await feeds.UpdateAsync(feed.Id, feed, cancellationToken);
        return feed;
    }

    /// <summary>"Send now": the timetable is unchanged.</summary>
    public async Task<ReportDataFeed> SendNowAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var feed = await EditableAsync(id, caller, A360Actions.Edit, cancellationToken);
        await RunAsync(feed, null, cancellationToken);
        return await feeds.GetAsync(feed.Id, caller.ClientId, cancellationToken) ?? feed;
    }

    /// <summary>Sends every feed due now (at most 50 per pass).</summary>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        var sent = 0;
        for (; sent < 50; sent++)
        {
            var now = DateTime.UtcNow;
            if (await feeds.ClaimDueAsync(now, TimeSpan.FromMinutes(15), cancellationToken) is not { } feed) break;
            await RunAsync(feed, Next(feed, now), cancellationToken);
        }

        return sent;
    }

    private async Task RunAsync(ReportDataFeed feed, DateTime? next, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var rows = 0;
        string? error;
        try
        {
            var caller = ReportAccess.Caller(feed.Access, feed.Owner ?? "Data feed", feed.OwnerKeys, feed.ClientId, feed.TenantId);
            var (_, file) = await exports.ExportAsync(new ExportRequest(feed.ReportCode, feed.Format), caller, new ExportContext(ExportChannels.Feed, feed.Code, KeepFile: false), cancellationToken);
            rows = file.Rows;
            error = await PostAsync(feed, file, now, cancellationToken);
        }
        catch (PlatformException refusal)
        {
            error = refusal.Message;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            error = "The rows could not be produced; it is tried again at its next time";
        }

        await feeds.RecordRunAsync(feed.Id, now, ReportText.Clean(error, 500), rows, next, cancellationToken);
        if (error is null || next is null || feed.LastStatus == "Failed" || feed.OwnerKeys.FirstOrDefault() is not { } owner) return;   // told once, when it starts failing
        await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"report-feed:{feed.Id}:{now:yyyyMMddHHmm}", new NotificationEvent(
            $"report-feed:{feed.Id}:{now:yyyyMMddHHmm}", NotificationEventTypes.ReportDeliveryFailed, ReportScheduleService.SourceModule, $"Data feed not sent: {feed.Name}", error,
            NotificationSeverities.Medium, null, feed.Code, null, [owner], [], feed.ClientId, now), cancellationToken);
    }

    /// <summary>Null when the other system took the rows (2xx), else what went wrong.</summary>
    private async Task<string?> PostAsync(ReportDataFeed feed, ExportFile file, DateTime at, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, feed.Url) { Content = new ByteArrayContent(file.Content) };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
        request.Headers.TryAddWithoutValidation("X-A360-Feed", feed.Code);
        request.Headers.TryAddWithoutValidation("X-A360-Report", feed.ReportCode);
        request.Headers.TryAddWithoutValidation("X-A360-Rows", file.Rows.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("X-A360-Sent-At", at.ToString("O"));
        if (feed.TokenProtected is not null)
        {
            if (secrets.TryUnprotect(feed.TokenProtected) is not { } token) return "The access token can't be read (the encryption key changed?): enter it again";
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        try
        {
            using var answer = await httpClients.CreateClient(IntegrationHttp.ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            return answer.IsSuccessStatusCode ? null : $"{new Uri(feed.Url).Host} answered {(int)answer.StatusCode} {answer.ReasonPhrase}".TrimEnd();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return $"{new Uri(feed.Url).Host} didn't answer within {Timeout.TotalSeconds:0} seconds";
        }
        catch (Exception exception) when (exception is HttpRequestException or IntegrationBlockedException)
        {
            for (var inner = exception; inner is not null; inner = inner.InnerException!)
            {
                if (inner is IntegrationBlockedException) return inner.Message;
            }

            return $"{new Uri(feed.Url).Host} could not be reached";
        }
    }

    private string Address(string? value)
    {
        var text = value?.Trim();
        if (text is not { Length: > 0 and <= 500 } || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw PlatformException.Invalid("The destination is a web address, e.g. https://data.example.com/feeds/assets");
        }

        if (uri.UserInfo.Length > 0) throw PlatformException.Invalid("Don't put a password in the address: use the access token");
        if (uri.Scheme == "http" && !network.AllowPrivateNetworks && !IntegrationNetworkGuard.HostListed(uri.Host, network)) throw PlatformException.Invalid("Use an https:// address: the rows would be sent unprotected");
        if (IntegrationNetworkGuard.HostProblem(uri.Host, network) is { } problem) throw PlatformException.Invalid(problem);
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address) && !IntegrationNetworkGuard.AddressAllowed(address, uri.Host, network))
        {
            throw PlatformException.Invalid($"{uri.Host} is an internal address; feeds go to other systems");
        }

        return text;
    }

    private static bool SameHost(string a, string b) => new Uri(a).GetLeftPart(UriPartial.Authority).Equals(new Uri(b).GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);

    /// <summary>On the hour; every day at 02:00; every Monday at 02:00 (the feed's time zone).</summary>
    public static DateTime Next(ReportDataFeed feed, DateTime after) => feed.Frequency == FeedFrequencies.Hourly
        ? DateTime.SpecifyKind(after.Date.AddHours(after.Hour + 1), DateTimeKind.Utc)
        : ReportScheduleService.Next(new ReportSchedule
        {
            Frequency = feed.Frequency == FeedFrequencies.Weekly ? ScheduleFrequencies.Weekly : ScheduleFrequencies.Daily, TimeOfDay = "02:00",
            DaysOfWeek = [nameof(DayOfWeek.Monday)], TimeZone = feed.TimeZone
        }, after)!.Value;

    private static bool Owns(ReportDataFeed feed, PlatformCaller caller) =>
        !caller.Actor.IsService && feed.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any();

    private async Task<ReportDataFeed> EditableAsync(string id, PlatformCaller caller, string action, CancellationToken cancellationToken)
    {
        var feed = await feeds.GetAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"Data feed {id} not found");
        return Owns(feed, caller) || caller.Actor.FullAccess || caller.Allows(action)
            ? feed
            : throw PlatformException.Forbidden($"Only the owner of {feed.Code}, or someone allowed to {action} in {PlatformAccess.PermissionModule}, can do that");
    }

    public static object View(ReportDataFeed f, PlatformCaller caller) => new
    {
        f.Id, f.Code, f.Name, f.ReportCode, f.ReportName, f.Format, f.Url, Host = new Uri(f.Url).Host, HasToken = f.TokenProtected is not null, f.Frequency,
        Schedule = f.Frequency switch { FeedFrequencies.Hourly => "Hourly", FeedFrequencies.Weekly => "Weekly (Mon 02:00)", _ => "Daily 02:00" }, f.TimeZone,
        f.Status, f.NextRunAt, f.LastRunAt, f.LastStatus, f.LastError, f.LastRows, f.RunCount, f.Owner,
        CanEdit = Owns(f, caller) || caller.Allows(A360Actions.Edit), CanDelete = Owns(f, caller) || caller.Allows(A360Actions.Delete)
    };
}
