using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.CapaManagement;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.CapaManagement.PreventiveAction>;

namespace A360.AuditCompliance.Api.CapaManagement;

/// <summary>The preventive action form. Title, Priority and Due are needed.</summary>
/// <param name="Description">The title when left out of a new one; kept when left out of a change.</param>
/// <param name="Status">"Planned" when left out of a new one.</param>
/// <param name="Risk">The risk addressed; the screen shows it but has no box for it yet. Kept when left out of a change.</param>
/// <param name="Kind">Which picture the list shows; chosen by category when left out.</param>
/// <param name="AssetKind">Which picture the related asset gets; chosen by category when left out.</param>
public sealed record PreventiveActionRequest(
    string? Title, string? Description, string? Source, string? Category, string? Priority, string? Status, string? Due, string? Owner, string? Asset, string? Location, string? Risk, string? Kind, string? AssetKind);

public static class PreventiveActionEndpoints
{
    internal static readonly CapaType<PreventiveAction> Type = new("preventive", "Preventive actions",
        [CapaStatus.Open, CapaStatus.Planned, CapaStatus.InProgress, CapaStatus.Overdue, CapaStatus.Closed], ["Audit Finding", "Inspection", "Maintenance", "Regulatory", "Risk Assessment", "Incident"],
        ["Safety", "Environment", "Equipment", "Regulatory", "Security"], PreventiveAction.Steps, ["Facilities Team", "HSE Team", "Maintenance Team", "Quality Team", "Security Team"], "PA-",
        Show, r => [r.Code, r.Name, r.Description, r.Asset, r.Source, r.Location], s => s.PreventiveReminderDays, (s, days) => s.PreventiveReminderDays = days);

    public static void MapPreventiveActions(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/preventive-actions").WithTags("CAPA Management › Preventive Action");
        group.MapCapa(Type);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, Type.Label);
        group.MapGet("/export/by-category", ([AsParameters] CapaFilter filter, Store store, CancellationToken token) => ExportBreakdownAsync("preventive-by-category", r => r.Category, filter, store, token))
            .LogsExport(Store.EntityType, "Preventive actions by category");
        group.MapGet("/export/by-source", ([AsParameters] CapaFilter filter, Store store, CancellationToken token) => ExportBreakdownAsync("preventive-by-source", r => r.Source, filter, store, token))
            .LogsExport(Store.EntityType, "Preventive actions by source");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, Type.Label);
        group.MapPost("", async (PreventiveActionRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{CapaManagementModule.Route}/preventive-actions/{added.Id}", CapaEndpoints.Detail(Type, added, store));
        });
        group.MapPut("/{key}", UpdateAsync);
    }

    private static object Show(PreventiveAction r, ComplianceClock clock) => new
    {
        Key = r.Id, Id = r.Code, Title = r.Name, r.Description, r.Source, r.Category, r.Priority, Status = r.StatusOn(clock.Today), Due = AuditText.Day(r.Due), DaysLeft = clock.DaysTo(r.Due), r.Owner, r.Kind, r.AssetKind, r.Asset,
        r.Location, Site = r.SiteName, StepDates = r.StepDates.Select(AuditText.Day), r.Stage, Actions = CapaEndpoints.Tasks(r), r.Progress, EvidenceCount = r.Documents.Count, r.Risk, r.Effectiveness,
        ClosedOn = r.ClosedOn is { } on ? AuditText.Day(on) : null
    };

    /// <summary>Raising it is the first step; planning is due in 5 days and doing it in 12, but not after the due date.</summary>
    private static async Task<PreventiveAction> CreateAsync(PreventiveActionRequest request, Store store, CancellationToken cancellationToken)
    {
        var today = store.Clock.Today;
        var action = new PreventiveAction
        {
            Status = CapaStatus.Planned, Stage = 1, Kind = "", AssetKind = "",
            Actions = [new CapaTask { Label = "Assess the risk", Done = true }, new CapaTask { Label = "Implement the measure" }, new CapaTask { Label = "Validate and close" }]
        };
        var status = await ApplyAsync(request, action, store, cancellationToken);
        DateTime By(int days) => action.Due <= today ? today : action.Due < today.AddDays(days) ? action.Due : today.AddDays(days);
        action.StepDates = [today, By(5), By(12), action.Due];
        if (action.Kind.Length == 0) action.Kind = action.Category switch { "Environment" => "leaf", "Security" => "access", _ => "shield" };
        if (action.AssetKind.Length == 0) action.AssetKind = action.Category switch { "Environment" => "leak", "Security" => "access", _ => "extinguisher" };
        if (status is not null) action.SetStatus(status, today);
        await CapaEndpoints.AddAsync(Type, action, store, cancellationToken);
        return action;
    }

    private static async Task<object> UpdateAsync(string key, PreventiveActionRequest request, Store store, CancellationToken cancellationToken)
    {
        var action = await store.ForChangeAsync(key, cancellationToken);
        var shown = action.StatusOn(store.Clock.Today);
        var status = await ApplyAsync(request, action, store, cancellationToken);
        action.StepDates[^1] = action.Due;
        CapaEndpoints.ApplyFormStatus(action, status, shown, store);
        await store.SaveAsync(action, "Action details updated", cancellationToken);
        return CapaEndpoints.Detail(Type, action, store);
    }

    private static async Task<string?> ApplyAsync(PreventiveActionRequest request, PreventiveAction r, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = CapaEndpoints.ApplyCommon(Type, form, r, request.Title, request.Source, request.Category, request.Priority, request.Due, request.Owner, request.Location, request.Kind, request.Status);
        r.Description = form.Text(request.Description, "Description", "Description", AuditText.MaxNotes) ?? (r.Description.Length > 0 ? r.Description : r.Name);
        r.Asset = form.Text(request.Asset, "Asset", "Related asset", 200);
        r.Risk = form.Text(request.Risk, "Risk", "Risk addressed", AuditText.MaxNotes) ?? r.Risk;
        if (AuditText.Clean(request.AssetKind) is not null) r.AssetKind = form.Pick(request.AssetKind, "AssetKind", "Asset kind", CapaEndpoints.Kinds);
        form.Check();
        await CapaEndpoints.PlaceAsync(r, store, cancellationToken);
        return status;
    }

    /// <summary>"Description" holds the title, as the screen's own export has it; the longer text is under "Details".</summary>
    private static async Task<IResult> ExportAsync([AsParameters] CapaFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("preventive-actions",
            ["Action No.", "Description", "Source", "Category", "Priority", "Due Date", "Status", "Owner", "Progress %", "Details", "Related Asset", "Location", "Risk Addressed", "Effectiveness"],
            ComplianceText.Ticked(await CapaEndpoints.FilterAsync(Type, filter, store, cancellationToken), codes, r => r.Code).Select(r => new object?[]
            {
                r.Code, r.Name, r.Source, r.Category, r.Priority, r.Due, r.StatusOn(store.Clock.Today), r.Owner, r.Progress, r.Description, r.Asset, r.Location, r.Risk, r.Effectiveness
            }));

    private static async Task<IResult> ExportBreakdownAsync(string name, Func<PreventiveAction, string> by, CapaFilter filter, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv(name, ["Name", "Total", "Closed", "Open"], CapaEndpoints.Breakdown(await CapaEndpoints.FilterAsync(Type, filter, store, cancellationToken), by).Select(b => new object?[] { b.Name, b.Total, b.Closed, b.Open }));

    /// <summary>Every row is added as a new plan, whatever status the file gives it.</summary>
    private static async Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        await ComplianceText.ImportAsync(file, async row =>
        {
            if (row["Action No."] is { } number && await store.TakenAsync(number, null, cancellationToken)) throw AuditProblem.Conflict($"{number} already exists");
            await CreateAsync(new PreventiveActionRequest(row["Title", "Description"], row["Details"] ?? row["Description"], row["Source"], row["Category"], row["Priority"], null, ComplianceText.ImportDay(row["Due Date"]), row["Owner"],
                row["Related Asset", "Asset"], row["Location"], row["Risk Addressed", "Risk"], null, null), store, cancellationToken);
        });
}
