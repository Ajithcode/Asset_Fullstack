using System.Globalization;
using System.Text.Json.Nodes;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>A line of Logs &amp; Monitoring: a call out or in, or a sync run.</summary>
public sealed record IntegrationLogRow(string Id, string Kind, DateTime Time, string Level, string Source, string Message, long? Ms, string? Reference);

public sealed record SaveIntegrationOptionsRequest(
    string? Environment, int? TimeoutSec, int? Retries, string? Backoff, int? RateLimit, string? AlertEmail, bool? AuditLogging, bool? PayloadLogging, bool? DeadLetter);

public sealed record BrokerPublishRequest(JsonNode? Payload);

/// <summary>What happened, newest first: outside calls and sync runs in one list with levels.</summary>
public static class IntegrationLogs
{
    public const string Info = "INFO";
    public const string Warn = "WARN";
    public const string Error = "ERROR";
    public const int MaxRows = 5000;

    public static readonly string[] Levels = [Info, Warn, Error];

    public static string LevelOf(IntegrationCallLog call) => call.Success ? Info : call.StatusCode is 408 or 429 ? Warn : Error;

    public static string LevelOf(SyncRun run) => run.Status switch { SyncRunStatus.Failed => Error, SyncRunStatus.CompletedWithErrors => Warn, _ => Info };

    public static async Task<(List<IntegrationLogRow> Rows, Dictionary<string, long> Counts)> FindAsync(
        IntegrationCallLogRepository calls, SyncRunRepository runs, string? clientId, string? search, DateTime? from, DateTime? to, string? level, int take, CancellationToken cancellationToken)
    {
        var rows = new List<IntegrationLogRow>();
        var counts = new Dictionary<string, long>();
        foreach (var one in Levels)
        {
            var limit = level is null || level == one ? take : 0;
            var (failed, busy, statuses) = one switch
            {
                Info => ((bool?)false, (bool?)null, new[] { SyncRunStatus.Succeeded, SyncRunStatus.Running }),
                Warn => (true, true, [SyncRunStatus.CompletedWithErrors]),
                _ => (true, false, [SyncRunStatus.Failed])
            };
            var (foundCalls, callTotal) = await calls.ListAsync(clientId, from, to, search, failed, busy, limit, cancellationToken);
            var (foundRuns, runTotal) = await runs.ListAsync(new SyncRunQuery(clientId, null, from, to, statuses, search), limit, cancellationToken);
            counts[one] = callTotal + runTotal;
            rows.AddRange(foundCalls.Select(Row));
            rows.AddRange(foundRuns.Select(Row));
        }

        return (rows.OrderByDescending(r => r.Time).ThenBy(r => r.Id, StringComparer.Ordinal).Take(take).ToList(), counts);
    }

    private static IntegrationLogRow Row(IntegrationCallLog c) => new(c.Id, "Call", c.At, LevelOf(c), c.SystemCode ?? "Integration Engine",
        $"{(c.Direction == IntegrationDirections.Inbound ? "Received " : "")}{c.Method} {c.Url} → {(c.StatusCode is { } status ? status.ToString(CultureInfo.InvariantCulture) : "no answer")}"
        + (c.Error is null ? "" : $": {c.Error}") + (c.Attempt > 1 ? $" (try {c.Attempt})" : ""), c.DurationMs, c.Reference);

    private static IntegrationLogRow Row(SyncRun r) => new(r.Id, "Sync", r.StartedAt, LevelOf(r), r.JobCode,
        $"Sync run {r.Number}: " + (r.Status == SyncRunStatus.Running ? "running" : r.Message ?? string.Join(", ", new[]
        {
            r.Read > 0 ? $"{r.Read} read" : null, r.Created > 0 ? $"{r.Created} created" : null, r.Updated > 0 ? $"{r.Updated} updated" : null, r.Sent > 0 ? $"{r.Sent} sent" : null,
            r.Conflicts > 0 ? $"{r.Conflicts} conflict(s)" : null, r.Failed > 0 ? $"{r.Failed} failed" : null
        }.OfType<string>().DefaultIfEmpty("nothing new"))), r.FinishedAt is { } end ? (long)(end - r.StartedAt).TotalMilliseconds : null, r.Number);
}

/// <summary>A row of the Connectors tab. Health: Healthy, Degraded (a failed check, or over 10 % of the day's calls failed), Down, or Not Checked.</summary>
public sealed record IntegrationConnectorRow(
    string Id, string Code, string Name, string System, string? Protocol, string? Version, string Environment, string Status, bool Enabled, string Health, string? HealthReason,
    DateTime? LastCheckAt, long? LatencyMs, long Calls24Hours, double? SuccessRate, string? BaseUrl, string AuthType, bool HasSecret, string? SecretHint)
{
    public static IntegrationConnectorRow From(IntegrationSystem s, IEnumerable<IntegrationCallFigures> day, int downAfter)
    {
        var mine = day.Where(d => string.Equals(d.SystemCode, s.Code, StringComparison.OrdinalIgnoreCase)).ToList();
        var (calls, failures) = (mine.Sum(d => d.Calls), mine.Sum(d => d.Failures));
        var (health, reason) = s.BaseUrl is null ? ("Not Checked", "No address yet")
            : s.LastCheckOk is null && calls == 0 ? ("Not Checked", s.HealthPath is null ? "Test it, or give a health path to have it checked" : null)
            : s.LastCheckOk == false && s.ConsecutiveFailures >= downAfter ? ("Down", s.LastCheckMessage)
            : s.LastCheckOk == false ? ("Degraded", s.LastCheckMessage)
            : calls >= 10 && failures * 10 > calls ? ("Degraded", $"{failures} of {calls} calls failed in the last 24 hours")
            : ("Healthy", (string?)null);
        return new IntegrationConnectorRow(s.Id, s.Code, s.Name, s.Vendor ?? s.SystemType ?? s.Category, s.IntegrationType, s.ConnectorVersion, s.Environment,
            s.Status ?? IntegrationSystemStatus.Active, s.Status == IntegrationSystemStatus.Active, health, reason, s.LastCheckAt, s.LastLatencyMs, calls,
            IntegrationLabels.Percent(calls - failures, calls), s.BaseUrl, s.AuthType, s.SecretProtected is not null, s.SecretHint);
    }
}

/// <summary>The tabs every Integration Engine screen shows: Connectors, Message Broker, Logs &amp; Monitoring and Settings.</summary>
public static class IntegrationSectionEndpoints
{
    public static void MapIntegrationSectionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine").WithTags("Integration Engine · Overview");
        group.MapGet("/connectors", ConnectorsAsync).WithName("GetIntegrationConnectors");
        group.MapGet("/broker", BrokerAsync).WithName("GetIntegrationBroker");
        group.MapPost("/broker/{channel}/publish", PublishAsync).WithName("PublishToIntegrationBroker");
        group.MapPost("/broker/{channel}/retry", RetryAsync).WithName("RetryIntegrationBroker");
        group.MapPost("/broker/{channel}/send", SendAsync).WithName("SendIntegrationBroker");
        group.MapGet("/logs", LogsAsync).WithName("GetIntegrationLogs");
        group.MapGet("/logs/export", ExportLogsAsync).WithName("ExportIntegrationLogs");
        group.MapGet("/settings", SettingsAsync).WithName("GetIntegrationSettings");
        group.MapPut("/settings", SaveSettingsAsync).WithName("SaveIntegrationSettings");
    }

    private static Task<IResult> ConnectorsAsync(
        string? search, HttpContext context, IntegrationSystemRepository systems, IntegrationCallLogRepository logs, IntegrationEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var day = await logs.FiguresAsync(caller.ClientId, DateTime.UtcNow.AddHours(-24), cancellationToken);
            var rows = (await systems.SearchAsync(caller.ClientId, null, null, null, cancellationToken)).Select(s => IntegrationConnectorRow.From(s, day, settings.DownAfterFailures))
                .Where(r => string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Code, r.System, r.Protocol }.Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(rows);
        }, A360Actions.View);

    private static Task<IResult> BrokerAsync(
        HttpContext context, IntegrationBroker broker, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await broker.ChannelsAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    private static Task<IResult> PublishAsync(
        string channel, BrokerPublishRequest request, HttpContext context, IntegrationBroker broker, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await broker.PublishAsync(channel, request.Payload, caller.ClientId, caller.TenantId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    private static Task<IResult> RetryAsync(
        string channel, HttpContext context, IntegrationBroker broker, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await broker.RetryAsync(channel, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    private static Task<IResult> SendAsync(
        string channel, HttpContext context, IntegrationBroker broker, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await broker.SendAsync(channel, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    private static string? Level(string? level) =>
        string.IsNullOrWhiteSpace(level) ? null : IntegrationText.Pick(level, IntegrationLogs.Levels, "") is { Length: > 0 } known ? known
            : throw PlatformException.Invalid($"Level is one of {IntegrationText.Join(IntegrationLogs.Levels)}.");

    private static Task<IResult> LogsAsync(
        string? level, string? search, DateTime? from, DateTime? to, int? page, int? pageSize, HttpContext context, IntegrationCallLogRepository calls, SyncRunRepository runs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var wanted = Level(level);
            var size = Math.Clamp(pageSize ?? 50, 1, 200);
            var at = Math.Clamp(page ?? 1, 1, IntegrationLogs.MaxRows / size);
            var (rows, counts) = await IntegrationLogs.FindAsync(calls, runs, caller.ClientId, search, from?.ToUniversalTime(), to?.ToUniversalTime(), wanted, at * size, cancellationToken);
            return Results.Ok(new
            {
                Items = rows.Skip((at - 1) * size), Total = wanted is null ? counts.Values.Sum() : counts[wanted], Page = at, PageSize = size,
                Info = counts[IntegrationLogs.Info], Warn = counts[IntegrationLogs.Warn], Error = counts[IntegrationLogs.Error]
            });
        }, A360Actions.View);

    private static Task<IResult> ExportLogsAsync(
        string? format, string? level, string? search, DateTime? from, DateTime? to, HttpContext context, IntegrationCallLogRepository calls, SyncRunRepository runs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (rows, _) = await IntegrationLogs.FindAsync(calls, runs, caller.ClientId, search, from?.ToUniversalTime(), to?.ToUniversalTime(), Level(level), IntegrationLogs.MaxRows, cancellationToken);
            return RbacExport.File(format, "integration-logs", ["Time (UTC)", "Level", "Source", "Message", "Duration (ms)", "Reference"], rows.Select(r => new[]
            {
                r.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), r.Level, r.Source, r.Message, r.Ms?.ToString(CultureInfo.InvariantCulture), r.Reference
            }));
        }, A360Actions.View);

    private static object View(IntegrationOptions o) => new
    {
        o.Environment, TimeoutSec = o.TimeoutSeconds, o.Retries, o.Backoff, RateLimit = o.RateLimitPerMinute, o.AlertEmail, o.AuditLogging, o.PayloadLogging, o.DeadLetter,
        SavedAt = o.Id is null ? (DateTime?)null : o.UpdatedAt, SavedBy = o.UpdatedBy
    };

    private static Task<IResult> SettingsAsync(
        HttpContext context, IntegrationOptionsRepository options, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Settings = View(await options.InForceAsync(caller.ClientId, cancellationToken)), Defaults = View(new IntegrationOptions()),
            Environments = IntegrationStages.All, Backoffs = IntegrationBackoffs.All
        }), A360Actions.View);

    private static Task<IResult> SaveSettingsAsync(
        SaveIntegrationOptionsRequest request, HttpContext context, IntegrationOptionsRepository options, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await options.SavedAsync(caller.ClientId, cancellationToken);
            var o = saved ?? new IntegrationOptions { ClientId = caller.ClientId, TenantId = caller.TenantId };
            Apply(o, request);
            o.UpdatedAt = DateTime.UtcNow;
            o.UpdatedBy = caller.Actor.Name;
            if (saved is null) o = await options.CreateAsync(o, cancellationToken);
            else await options.UpdateAsync(o.Id, o, cancellationToken);
            await eventLogger.LogAsync("IntegrationOptions", o.Id, "Integration Engine settings", EventAction.Updated, cancellationToken);
            return Results.Ok(View(o));
        }, A360Actions.Edit);

    /// <summary>What isn't given stays as it is; an empty alert address switches the emails off.</summary>
    public static void Apply(IntegrationOptions o, SaveIntegrationOptionsRequest r)
    {
        var errors = new IntegrationErrors();
        var environment = IntegrationText.Pick(r.Environment, IntegrationStages.All, o.Environment);
        if (environment.Length == 0) errors.Add("Environment", $"Environment is one of {IntegrationText.Join(IntegrationStages.All)}");
        var backoff = IntegrationText.Pick(r.Backoff, IntegrationBackoffs.All, o.Backoff);
        if (backoff.Length == 0) errors.Add("Backoff", $"Backoff is one of {IntegrationText.Join(IntegrationBackoffs.All)}");
        var (timeout, retries, rate) = (r.TimeoutSec ?? o.TimeoutSeconds, r.Retries ?? o.Retries, r.RateLimit ?? o.RateLimitPerMinute);
        if (timeout is < 1 or > 300) errors.Add("TimeoutSec", "Timeout is 1 to 300 seconds");
        if (retries is < 0 or > 10) errors.Add("Retries", "Retries are 0 to 10");
        if (rate is < 1 or > 100_000) errors.Add("RateLimit", "The rate limit is 1 to 100000 calls a minute");
        var email = r.AlertEmail is null ? o.AlertEmail : IntegrationText.Clean(r.AlertEmail);
        if (email is not null && !IntegrationText.IsEmail(email)) errors.Add("AlertEmail", "Give a valid email address");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);
        (o.Environment, o.Backoff, o.TimeoutSeconds, o.Retries, o.RateLimitPerMinute, o.AlertEmail) = (environment, backoff, timeout, retries, rate, email);
        (o.AuditLogging, o.PayloadLogging, o.DeadLetter) = (r.AuditLogging ?? o.AuditLogging, r.PayloadLogging ?? o.PayloadLogging, r.DeadLetter ?? o.DeadLetter);
    }
}
