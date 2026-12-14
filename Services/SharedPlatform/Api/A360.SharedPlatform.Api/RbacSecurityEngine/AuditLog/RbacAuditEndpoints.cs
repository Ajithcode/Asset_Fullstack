using System.Globalization;
using System.Text;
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
        group.MapGet("/options", () => Results.Ok(new { Categories = RbacAuditCategories.All, Outcomes = RbacAuditOutcomes.All })).WithName("GetRbacAuditOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetRbacAuditSummary");
        group.MapGet("/export", ExportAsync).WithName("ExportRbacAuditLog");
        group.MapGet("/verify", VerifyAsync).WithName("VerifyRbacAuditLog");
        group.MapGet("/{id}", GetAsync).WithName("GetRbacAuditEntry");
        group.MapPost("", RecordAsync).WithName("RecordRbacAuditEntry");
    }

    private static RbacAuditQuery Query(
        string? clientId, string? category, string? action, string? outcome, string? actor, string? module, string? entityType, string? entityId, string? search,
        DateTime? from, DateTime? to, int limit) =>
        new(clientId, category, action, outcome, actor, module, entityType, entityId, search, from?.ToUniversalTime(), to?.ToUniversalTime(), limit);

    private static Task<IResult> SearchAsync(
        string? category, string? action, string? outcome, string? actor, string? module, string? entityType, string? entityId, string? search, DateTime? from,
        DateTime? to, int? limit, HttpContext context, RbacAuditRepository audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await audit.SearchAsync(Query(caller.ClientId, category, action, outcome, actor, module, entityType, entityId, search, from, to,
                Math.Clamp(limit ?? 200, 1, 1000)), cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, RbacAuditRepository audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await audit.GetAsync(id, caller.ClientId, cancellationToken) is { } entry ? Results.Ok(entry) : Results.NotFound(), A360Actions.View);

    /// <summary>Entries per category, outcome and action over the last <c>days</c> (default 30).</summary>
    private static Task<IResult> SummaryAsync(
        int? days, HttpContext context, RbacAuditRepository audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var since = DateTime.UtcNow.AddDays(-Math.Clamp(days ?? 30, 1, 366));
            return Results.Ok(new
            {
                Since = since,
                ByCategory = await audit.CountByAsync(caller.ClientId, since, "category", cancellationToken),
                ByOutcome = await audit.CountByAsync(caller.ClientId, since, "outcome", cancellationToken),
                ByAction = await audit.CountByAsync(caller.ClientId, since, "action", cancellationToken)
            });
        }, A360Actions.View);

    private static Task<IResult> ExportAsync(
        string? category, string? action, string? outcome, string? actor, string? module, string? entityType, string? entityId, string? search, DateTime? from,
        DateTime? to, HttpContext context, RbacAuditRepository audit, RbacEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var entries = await audit.SearchAsync(Query(caller.ClientId, category, action, outcome, actor, module, entityType, entityId, search, from, to,
                settings.MaxExportRows), cancellationToken);
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Csv(entries))).ToArray(), "text/csv",
                $"security-audit-log-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
        }, A360Actions.View);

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

    public static string Csv(IEnumerable<RbacAuditEntry> entries)
    {
        var csv = new StringBuilder("Sequence,At (UTC),Actor,Category,Action,Outcome,Module,Entity type,Entity id,Entity,Details,Changes,IP address\r\n");
        foreach (var e in entries)
        {
            var changes = string.Join("; ", e.Changes.Select(c => $"{c.Field}: {c.Before ?? "—"} → {c.After ?? "—"}"));
            csv.AppendJoin(',', new[]
            {
                e.Sequence.ToString(CultureInfo.InvariantCulture), e.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), e.Actor, e.Category, e.Action, e.Outcome,
                e.Module, e.EntityType, e.EntityId, e.EntityName, e.Details, changes, e.IpAddress
            }.Select(Cell)).Append("\r\n");
        }

        return csv.ToString();
    }

    /// <summary>Quoted, and text that a spreadsheet would run as a formula made inert.</summary>
    private static string Cell(string? value)
    {
        var text = value ?? "";
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    private static string? Cut(string? text, int max) => text is null ? null : text.Length > max ? text[..max] : text;
}
