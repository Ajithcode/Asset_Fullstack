using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.Templates;

/// <summary>One published version, without its content (the Versions tab lists those of every template).</summary>
public sealed record ChecklistVersionRow(string TemplateId, int Version, string Label, DateTime PublishedAt, string? PublishedBy, string? Notes, bool Live);

/// <summary>A module's process point using the template.</summary>
/// <param name="AssetCategory">None: every category.</param>
/// <param name="NextDue">Earliest due date of the checklists in progress there.</param>
public sealed record ChecklistTemplateUsageRow(string Module, string Context, string? AssetCategory, bool Mandatory, DateTime? NextDue);

public sealed record ChecklistHistoryRow(DateTime? At, string? By, string Text);

/// <param name="Module">None: checklists started without a module.</param>
public sealed record ChecklistModuleUsageRow(string TemplateId, string? Module, int Year, int Month, int Count);

/// <param name="Direction">Import or Export.</param>
/// <param name="Failed">The file could not be used.</param>
public sealed record SaveChecklistTransferRequest(string? File, string? Direction, int? Rows, bool? Failed = null);

public sealed record ChecklistTransferRow(string File, string Direction, int Rows, DateTime? At, string? By, string Status);

/// <summary>
/// What the Templates and Reusable Across Modules screens show about templates besides the templates themselves: versions of all
/// of them, where one is used, its history, checklists filled in per module and month, and the latest imports / exports.
/// </summary>
public static class ChecklistTemplateActivityEndpoints
{
    private const int HistoryLimit = 100;
    private const int TransferLimit = 50;

    public static void MapChecklistTemplateActivityEndpoints(this IEndpointRouteBuilder routes)
    {
        var templates = routes.MapGroup("/api/checklist-engine/templates").WithTags("Checklist Engine · Templates");
        templates.MapGet("/versions", VersionsAsync).WithName("GetAllChecklistTemplateVersions");
        templates.MapGet("/{id}/usage", UsageAsync).WithName("GetChecklistTemplateUsage");
        templates.MapGet("/{id}/history", HistoryAsync).WithName("GetChecklistTemplateHistory");

        routes.MapGet("/api/checklist-engine/module-usage", ModuleUsageAsync)
            .WithTags("Checklist Engine · Reusable across modules").WithName("GetChecklistModuleUsage");

        var transfers = routes.MapGroup("/api/checklist-engine/transfers").WithTags("Checklist Engine · Templates");
        transfers.MapGet("", TransfersAsync).WithName("GetChecklistTransfers");
        transfers.MapPost("", RecordTransferAsync).WithName("RecordChecklistTransfer");
    }

    internal static Task<IResult> VersionsAsync(
        HttpContext context, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var live = (await templates.AllVisibleAsync(caller.ClientId, cancellationToken)).ToDictionary(t => t.Id, t => t.PublishedVersion);
            return Results.Ok((await versions.ListWithoutContentAsync(live.Keys, cancellationToken)).Select(v => new ChecklistVersionRow(
                v.TemplateId, v.Version, v.Label ?? $"v{v.Version}.0", v.PublishedAt, v.PublishedBy, v.Notes, live[v.TemplateId] == v.Version)));
        });

    internal static Task<IResult> UsageAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistBindingRepository bindings, ChecklistRunRepository runs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok(await UsageRowsAsync(template, caller.ClientId, bindings, runs, cancellationToken))
                : Results.NotFound());

    internal static async Task<IReadOnlyList<ChecklistTemplateUsageRow>> UsageRowsAsync(
        ChecklistTemplate template, string? clientId, ChecklistBindingRepository bindings, ChecklistRunRepository runs, CancellationToken cancellationToken)
    {
        static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
        var links = (await bindings.SearchAsync(clientId, null, null, template.Code, cancellationToken)).Where(b => b.TemplateId == template.Id && b.Active).ToList();
        var due = await runs.OpenDueAsync(template.Id, clientId, cancellationToken);
        return links.Select(b => new ChecklistTemplateUsageRow(b.Module, b.Context, b.AssetCategory, b.Mandatory, due
            .Where(d => Same(d.Module, b.Module) && Same(d.Context, b.Context)
                        // A checklist belongs to the link of its category, or to the general one when there is none.
                        && (b.AssetCategory is not null
                            ? Same(d.AssetCategory, b.AssetCategory)
                            : !links.Any(o => o.AssetCategory is not null && Same(o.Module, b.Module) && Same(o.Context, b.Context) && Same(o.AssetCategory, d.AssetCategory))))
            .Min(d => (DateTime?)d.DueAt))).ToList();
    }

    internal static Task<IResult> HistoryAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, IEventLogRepository events, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            var found = await events.QueryAsync(new EventLogQuery(null, "ChecklistTemplate", template.Id, null, null, null, 1, HistoryLimit), cancellationToken);
            return Results.Ok(found.Items.Select(e => new ChecklistHistoryRow(e.CreatedAt, e.PerformedBy, HistoryText(e.Action, e.EntityName))));
        });

    /// <summary>What the event says, read from its action and the note the endpoints put after the template's name.</summary>
    internal static string HistoryText(string action, string entityName)
    {
        string? Note(string start) => entityName.EndsWith(')') && entityName.LastIndexOf(start, StringComparison.Ordinal) is >= 0 and var at
            ? entityName[(at + start.Length)..^1]
            : null;
        return action switch
        {
            EventAction.Created => Note(" (from ") is { } source ? $"Duplicated from {source}" : "Template created",
            EventAction.Updated => Note(" (reusable in ") is { } modules ? $"Reusable in {modules}"
                : entityName.EndsWith(" (module mapping removed)", StringComparison.Ordinal) ? "Module mapping removed"
                : entityName.EndsWith(" (items refreshed)", StringComparison.Ordinal) ? "Items refreshed from the library"
                : "Template details updated",
            "Published" => $"Published {entityName[(entityName.LastIndexOf(' ') + 1)..]}",
            "Archived" => "Template deactivated",
            "Unarchived" => "Template activated",
            _ => action
        };
    }

    /// <summary>Checklists filled in or in progress (not the cancelled ones), by template, module and month started.</summary>
    internal static Task<IResult> ModuleUsageAsync(
        HttpContext context, ChecklistRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await runs.CountByModuleAndMonthAsync(caller.ClientId, cancellationToken))
                .Select(u => new ChecklistModuleUsageRow(u.TemplateId, u.Module, u.Year, u.Month, u.Count))));

    internal static Task<IResult> TransfersAsync(
        HttpContext context, ChecklistTransferRepository transfers, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await transfers.LatestAsync(caller.ClientId, TransferLimit, cancellationToken)).Select(Row)));

    /// <summary>The screen reads and writes the CSV files itself and reports each one here.</summary>
    internal static Task<IResult> RecordTransferAsync(
        SaveChecklistTransferRequest request, HttpContext context, ChecklistTransferRepository transfers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            var file = request.File?.Trim();
            if (string.IsNullOrEmpty(file) || file.Length > 260) errors["File"] = ["File is required (at most 260 characters)"];
            var direction = new[] { "Import", "Export" }.FirstOrDefault(d => d.Equals(request.Direction?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (direction is null) errors["Direction"] = ["Direction is Import or Export"];
            if (request.Rows is null or < 0) errors["Rows"] = ["Rows is 0 or more"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var transfer = await transfers.CreateAsync(new ChecklistTransfer
            {
                File = file!, Direction = direction!, Rows = request.Rows!.Value, Status = request.Failed == true ? "Failed" : "Completed", ClientId = caller.ClientId,
                TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name
            }, cancellationToken);
            await eventLogger.LogDetailedAsync("ChecklistTemplate", transfer.File, transfer.File,
                direction == "Export" ? EventAction.Exported : request.Failed == true ? EventAction.ImportFailed : EventAction.Imported,
                $"Checklist templates: {transfer.Rows} row(s)", cancellationToken);
            return Results.Created("/api/checklist-engine/transfers", Row(transfer));
        }, A360Actions.View);

    private static ChecklistTransferRow Row(ChecklistTransfer t) => new(t.File, t.Direction, t.Rows, t.CreatedAt, t.CreatedBy, t.Status ?? "Completed");
}
