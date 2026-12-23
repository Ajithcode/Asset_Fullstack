using System.Globalization;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.AuditLog;

/// <summary>An entry a module sends about something done in it.</summary>
public sealed record RecordRbacAuditRequest(
    string? Module, string? Action, string? Outcome, string? Actor, string? EntityType, string? EntityId, string? EntityName, string? Details, List<RbacAuditChange>? Changes);

/// <summary>
/// Audit Log: the engine's security trail (every user, role and module change, denied access checks) plus entries modules
/// send. Read-only: searched, exported as CSV and verified as an unbroken hash chain. Reading and exporting need view;
/// sending needs create (services always may).
/// </summary>
public static class RbacAuditEndpoints
{
    public static void MapRbacAuditEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/audit-log").WithTags("RBAC & Security Engine · Audit Log");
        group.MapGet("", SearchAsync).WithName("GetRbacAuditLog");
        group.MapGet("/options", OptionsAsync).WithName("GetRbacAuditOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetRbacAuditSummary");
        group.MapGet("/insights", InsightsAsync).WithName("GetRbacAuditInsights");
        group.MapGet("/export", ExportAsync).WithName("ExportRbacAuditLog");
        group.MapGet("/verify", VerifyAsync).WithName("VerifyRbacAuditLog");
        group.MapGet("/retention", RetentionAsync).WithName("GetRbacAuditRetention");
        group.MapPut("/retention", SaveRetentionAsync).WithName("SaveRbacAuditRetention");
        group.MapPost("/retention/apply", ApplyRetentionAsync).WithName("ApplyRbacAuditRetention");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacAuditEntry");
        group.MapPost("", RecordAsync).WithName("RecordRbacAuditEntry");
    }

    /// <summary>
    /// The filters of the log. <c>area</c> is a Module / Area value: an area of the engine (Users, Roles &amp; Permissions, …)
    /// picks its category, anything else a module. <c>range</c> is today, 7d, 30d, 90d or all (from / to win when given).
    /// </summary>
    private static RbacAuditQuery Query(
        string? clientId, string? category, string? action, string? outcome, string? actor, string? module, string? area, string? entityType, string? entityId,
        string? search, string? range, DateTime? from, DateTime? to, int limit, int skip = 0, string? sort = null, bool descending = true,
        string? @event = null, bool archived = false)
    {
        if (RbacText.Clean(area) is { } picked)
        {
            var categoryOfArea = RbacAuditCategories.All.FirstOrDefault(c => c != RbacAuditCategories.Access && c != RbacAuditCategories.External
                && RbacAuditCategories.AreaOf(c, null).Equals(picked, StringComparison.OrdinalIgnoreCase));
            if (categoryOfArea is not null) category ??= categoryOfArea;
            else module ??= picked;
        }

        var start = from?.ToUniversalTime() ?? (range?.Trim().ToLowerInvariant() switch
        {
            "today" => DateTime.UtcNow.Date,
            "7d" => DateTime.UtcNow.AddDays(-7),
            "30d" => DateTime.UtcNow.AddDays(-30),
            "90d" => DateTime.UtcNow.AddDays(-90),
            _ => (DateTime?)null
        });
        return new(clientId, category, action, outcome, actor, module, entityType, entityId, search, start, to?.ToUniversalTime(), limit, skip, sort, descending)
        {
            Event = @event, Archived = archived
        };
    }

    /// <summary>An entry with its Module / Area as the log shows it (module keys turned into names).</summary>
    public static object Row(RbacAuditEntry e, IReadOnlyDictionary<string, string> moduleNames) => new
    {
        e.Id, e.Sequence, Timestamp = e.At, User = e.Actor, e.ActorIsService, e.Category, e.Action, e.Outcome, e.Module,
        Area = RbacAuditCategories.AreaOf(e.Category, e.Module is { } key ? moduleNames.GetValueOrDefault(key, key) : null),
        e.EntityType, e.EntityId, e.EntityName, e.Details, e.Changes, e.IpAddress, e.UserAgent, e.Hash
    };

    public static async Task<Dictionary<string, string>> ModuleNamesAsync(RbacModuleRepository modules, string? clientId, CancellationToken cancellationToken) =>
        (await modules.SearchAsync(clientId, null, null, cancellationToken)).GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.First().Name);

    /// <summary>A page of the log (newest first unless sorted by another column: at, actor, action, ip_address, outcome).</summary>
    private static Task<IResult> SearchAsync(
        string? category, string? action, string? outcome, string? actor, string? module, string? area, string? entityType, string? entityId, string? search,
        string? range, DateTime? from, DateTime? to, int? page, int? pageSize, int? limit, string? sort, bool? descending, string? @event, bool? archived,
        HttpContext context, RbacAuditRepository audit, RbacModuleRepository modules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = RbacPage<object>.Of(page, pageSize ?? limit, 25, 1000);
            var (items, total) = await audit.PageAsync(Query(caller.ClientId, category, action, outcome, actor, module, area, entityType, entityId, search, range, from, to,
                size, skip, sort, descending ?? true, @event, archived ?? false), cancellationToken);
            var names = await ModuleNamesAsync(modules, caller.ClientId, cancellationToken);
            return Results.Ok(new RbacPage<object>(items.Select(e => Row(e, names)).ToList(), total, number, size));
        }, A360Actions.View);

    private static Task<IResult> OptionsAsync(
        HttpContext context, RbacAuditRepository audit, RbacModuleRepository modules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var names = await ModuleNamesAsync(modules, caller.ClientId, cancellationToken);
            var used = await audit.DistinctAsync(caller.ClientId, "module", cancellationToken);
            return Results.Ok(new
            {
                Categories = RbacAuditCategories.All, Outcomes = RbacAuditOutcomes.All, Actions = await audit.DistinctAsync(caller.ClientId, "action", cancellationToken),
                Areas = RbacAuditCategories.All.Where(c => c is not RbacAuditCategories.Access and not RbacAuditCategories.External).Select(c => RbacAuditCategories.AreaOf(c, null))
                    .Concat(used.Select(m => names.GetValueOrDefault(m, m))).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Modules = used.Select(m => new { Key = m, Name = names.GetValueOrDefault(m, m) }),
                Ranges = new[] { "today", "7d", "30d", "90d", "all" }, SortFields = RbacAuditRepository.SortFields, ExportFormats = RbacExport.Formats,
                Events = RbacSecurityEventKinds.All, Archived = await audit.CountArchivedAsync(RbacAuditRepository.ChainOf(caller.ClientId), cancellationToken)
            });
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacAuditRepository audit, RbacModuleRepository modules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await audit.GetAsync(id, caller.ClientId, cancellationToken) is { } entry
                ? Results.Ok(Row(entry, await ModuleNamesAsync(modules, caller.ClientId, cancellationToken)))
                : Results.NotFound(), A360Actions.View);

    /// <summary>
    /// The tiles for the filters chosen (total, successful with %, failed / denied with %, unique users, admin actions,
    /// security events), and counts per category, outcome and action. Without a range: the last <c>days</c> (default 30;
    /// range=all for everything).
    /// </summary>
    private static Task<IResult> SummaryAsync(
        int? days, string? category, string? action, string? outcome, string? actor, string? module, string? area, string? search, string? range, DateTime? from,
        DateTime? to, HttpContext context, RbacAuditRepository audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var since = DateTime.UtcNow.AddDays(-Math.Clamp(days ?? 30, 1, 3660));
            var query = Query(caller.ClientId, category, action, outcome, actor, module, area, null, null, search, range, from, to, 1);
            if (query.From is null && !string.Equals(range, "all", StringComparison.OrdinalIgnoreCase)) query = query with { From = since };
            var stats = await audit.StatsAsync(query, cancellationToken);
            double Percent(long part) => stats.Total == 0 ? 0 : Math.Round(part * 100.0 / stats.Total, 1);
            var countFrom = query.From ?? DateTime.MinValue;
            return Results.Ok(new
            {
                Since = query.From, Until = query.To,
                Tiles = new
                {
                    TotalLogEntries = stats.Total, SuccessfulEvents = stats.Successful, SuccessfulPercent = Percent(stats.Successful), FailedOrDenied = stats.FailedOrDenied,
                    FailedOrDeniedPercent = Percent(stats.FailedOrDenied), stats.UniqueUsers, stats.AdminActions, stats.SecurityEvents
                },
                ByCategory = await audit.CountByAsync(caller.ClientId, countFrom, "category", cancellationToken),
                ByOutcome = await audit.CountByAsync(caller.ClientId, countFrom, "outcome", cancellationToken),
                ByAction = await audit.CountByAsync(caller.ClientId, countFrom, "action", cancellationToken)
            });
        }, A360Actions.View);

    /// <summary>
    /// Log Insights, Top Activities and Security Events of the last <c>days</c> (default 7): entries and how many more or
    /// fewer than in the period before (null without one), the five most frequent actions, and the events by kind — "failed"
    /// counts people with three or more failed sign-ins, the others entries.
    /// </summary>
    private static Task<IResult> InsightsAsync(
        int? days, HttpContext context, RbacAuditRepository audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var span = Math.Clamp(days ?? 7, 1, 365);
            var since = DateTime.UtcNow.AddDays(-span);
            var query = new RbacAuditQuery(caller.ClientId, From: since);
            var total = await audit.CountAsync(query, cancellationToken);
            var success = await audit.CountAsync(query with { Outcome = RbacAuditOutcomes.Success }, cancellationToken);
            var before = await audit.CountAsync(query with { From = since.AddDays(-span), To = since }, cancellationToken);
            var actions = await audit.CountByAsync(caller.ClientId, since, "action", cancellationToken);
            return Results.Ok(new
            {
                Days = span, Since = since, Total = total, Success = success, Failed = total - success,
                SuccessPercent = total == 0 ? (double?)null : Math.Round(success * 100.0 / total, 1),
                ChangePercent = before == 0 ? (double?)null : Math.Round((total - before) * 100.0 / before, 1),
                TopActivities = actions.OrderByDescending(a => a.Value).ThenBy(a => a.Key).Take(5).Select(a => new { Action = a.Key, Count = a.Value, Percent = Math.Round(a.Value * 100.0 / total, 1) }),
                SecurityEvents = new[]
                {
                    new { Key = RbacSecurityEventKinds.Failed, Count = await audit.RepeatedFailuresAsync(query, 3, cancellationToken) },
                    new { Key = RbacSecurityEventKinds.Denied, Count = await audit.CountAsync(query with { Event = RbacSecurityEventKinds.Denied }, cancellationToken) },
                    new { Key = RbacSecurityEventKinds.Privilege, Count = await audit.CountAsync(query with { Event = RbacSecurityEventKinds.Privilege }, cancellationToken) },
                    new { Key = RbacSecurityEventKinds.Device, Count = await audit.CountAsync(query with { Event = RbacSecurityEventKinds.Device }, cancellationToken) }
                }
            });
        }, A360Actions.View);

    /// <summary>The entries matching the filters as CSV (default) or Excel (format=xlsx). The export itself is audited.</summary>
    private static Task<IResult> ExportAsync(
        string? category, string? action, string? outcome, string? actor, string? module, string? area, string? entityType, string? entityId, string? search,
        string? range, DateTime? from, DateTime? to, string? format, string? @event, bool? archived, HttpContext context, RbacAuditRepository audit, RbacAuditTrail trail, RbacModuleRepository modules,
        RbacEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var entries = await audit.SearchAsync(Query(caller.ClientId, category, action, outcome, actor, module, area, entityType, entityId, search, range, from, to,
                settings.MaxExportRows, @event: @event, archived: archived ?? false), cancellationToken);
            var names = await ModuleNamesAsync(modules, caller.ClientId, cancellationToken);
            await trail.RecordAsync(RbacAuditContext.Of(caller, context), caller.ClientId, new RbacAuditRecord(RbacAuditCategories.Settings, "Exported", "RbacAuditLog", null,
                "Audit log", $"Exported {entries.Count} audit entries ({(string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase) ? "Excel" : "CSV")})"), cancellationToken);
            return RbacExport.File(format, "security-audit-log", CsvColumns, entries.Select(e => CsvRow(e, names)));
        }, A360Actions.View);

    private static Task<IResult> RetentionAsync(
        HttpContext context, RbacSecurityService service, RbacAuditRepository audit, RbacEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var retention = (await service.GetAsync(caller.ClientId, cancellationToken)).AuditRetention;
            var chain = RbacAuditRepository.ChainOf(caller.ClientId);
            var oldest = await audit.FirstAsync(chain, cancellationToken);
            var checkpoint = await audit.CheckpointAsync(chain, cancellationToken);
            return Results.Ok(new
            {
                retention.Enabled, retention.RetentionDays, MinimumDays = settings.MinRetentionDays, retention.LastAppliedAt, retention.LastRemoved,
                OldestEntryAt = oldest?.At, RemovedInAll = checkpoint?.PurgedTotal ?? 0, retention.ArchiveEnabled, retention.ArchiveAfterDays, retention.LastArchived,
                Archived = await audit.CountArchivedAsync(chain, cancellationToken)
            });
        }, A360Actions.View);

    private static Task<IResult> SaveRetentionAsync(
        SaveRbacRetentionRequest request, HttpContext context, RbacSecurityService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await service.SaveRetentionAsync(request, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken)).AuditRetention), A360Actions.Edit);

    /// <summary>Removes entries older than the retention days now (deleting needs the delete permission).</summary>
    private static Task<IResult> ApplyRetentionAsync(
        HttpContext context, RbacSecurityService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.ApplyRetentionAsync(caller.ClientId, RbacAuditContext.Of(caller, context), true, cancellationToken)), A360Actions.Delete);

    /// <summary>Whether the client's audit trail is complete and unchanged.</summary>
    private static Task<IResult> VerifyAsync(
        HttpContext context, RbacAuditTrail trail, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await trail.VerifyAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    private static Task<IResult> RecordAsync(
        RecordRbacAuditRequest request, HttpContext context, RbacAuditTrail trail, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new RbacErrors();
            if (string.IsNullOrWhiteSpace(request.Module) || request.Module.Trim().Length > 100) errors.Add("Module", "Module is required (at most 100 characters)");
            if (string.IsNullOrWhiteSpace(request.Action) || request.Action.Trim().Length > 100) errors.Add("Action", "Action is required (at most 100 characters)");
            var outcome = RbacText.Pick(request.Outcome, RbacAuditOutcomes.All, RbacAuditOutcomes.Success);
            if (outcome.Length == 0) errors.Add("Outcome", $"Outcome is one of {RbacText.Join(RbacAuditOutcomes.All)}");
            if (request.Details?.Length > 4000) errors.Add("Details", "Details are at most 4000 characters");
            if (request.Changes?.Count > 200) errors.Add("Changes", "At most 200 changes");
            foreach (var (field, value) in new[] { ("Actor", request.Actor), ("EntityType", request.EntityType), ("EntityId", request.EntityId), ("EntityName", request.EntityName) })
            {
                if (value?.Trim().Length > 200) errors.Add(field, $"{field} is at most 200 characters");
            }

            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            // A service may say on whose behalf it acted; a person is always recorded as themselves.
            var auditContext = RbacAuditContext.Of(caller, context);
            if (caller.Actor.IsService && RbacText.Clean(request.Actor) is { } onBehalfOf)
            {
                auditContext = auditContext with { Actor = $"{onBehalfOf} (via {caller.Actor.Name})" };
            }

            var changes = (request.Changes ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Field))
                .Select(c => new RbacAuditChange { Field = Cut(c.Field.Trim(), 100)!, Before = Cut(c.Before, 1000), After = Cut(c.After, 1000) }).ToList();
            var entry = await trail.RecordAsync(auditContext, caller.ClientId, new RbacAuditRecord(
                RbacAuditCategories.External, request.Action!.Trim(), RbacText.Clean(request.EntityType), RbacText.Clean(request.EntityId), RbacText.Clean(request.EntityName),
                RbacText.Clean(request.Details), changes, outcome, request.Module!.Trim()), cancellationToken);
            return Results.Created($"/api/rbac-engine/audit-log/{entry.Id}", entry);
        }, A360Actions.Create);

    private static readonly string[] CsvColumns =
        ["Sequence", "At (UTC)", "Actor", "Category", "Action", "Outcome", "Module / Area", "Entity type", "Entity id", "Entity", "Details", "Changes", "IP address"];

    private static string?[] CsvRow(RbacAuditEntry e, IReadOnlyDictionary<string, string>? names = null) =>
    [
        e.Sequence.ToString(CultureInfo.InvariantCulture), e.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), e.Actor, e.Category, e.Action, e.Outcome,
        RbacAuditCategories.AreaOf(e.Category, e.Module is { } key ? names?.GetValueOrDefault(key, key) ?? key : null), e.EntityType, e.EntityId, e.EntityName, e.Details,
        string.Join("; ", e.Changes.Select(c => $"{c.Field}: {c.Before ?? "—"} → {c.After ?? "—"}")), e.IpAddress
    ];

    public static string Csv(IEnumerable<RbacAuditEntry> entries) => RbacExport.Csv(CsvColumns, entries.Select(e => CsvRow(e)));

    private static string? Cut(string? text, int max) => text is null ? null : text.Length > max ? text[..max] : text;
}
