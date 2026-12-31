using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.CapaManagement;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Domain.InspectionCompliance;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.CapaManagement.CorrectiveAction>;

namespace A360.AuditCompliance.Api.CapaManagement;

/// <summary>The corrective action form. Title, Description, Priority, Due and Asset are needed.</summary>
/// <param name="Status">Only for a change; a new one is always Open.</param>
/// <param name="RelatedNc">Kept when left out of a change, like RootCause.</param>
/// <param name="RootCause">The screen shows it but has no box for it yet.</param>
/// <param name="Kind">Which picture the screen shows; chosen by category when left out.</param>
public sealed record CorrectiveActionRequest(
    string? Title, string? Description, string? Source, string? Category, string? Priority, string? Status, string? Due, string? Owner, string? Asset, string? Location, string? RelatedNc, string? RootCause, string? Kind);

public static class CorrectiveActionEndpoints
{
    internal static readonly CapaType<CorrectiveAction> Type = new("corrective", "Corrective actions",
        [CapaStatus.Open, CapaStatus.InProgress, CapaStatus.Overdue, CapaStatus.Closed], ["Non-Conformance", "Audit Finding", "Inspection", "Incident"],
        ["Safety", "Calibration", "HSE", "Environment", "Maintenance", "Regulatory"], CorrectiveAction.Steps, ["Facilities Team", "HSE Team", "Maintenance Team", "Quality Team", "Operations Team"], "CAPA-",
        Show, r => [r.Code, r.Name, r.Description, r.Asset, r.Source, r.RelatedNc, r.Owner], s => s.CorrectiveReminderDays, (s, days) => s.CorrectiveReminderDays = days);

    public static void MapCorrectiveActions(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/corrective-actions").WithTags("CAPA Management › Corrective Action");
        group.MapCapa(Type);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, Type.Label);
        group.MapGet("/export/overdue", ExportOverdueAsync).LogsExport(Store.EntityType, "Overdue corrective actions");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, Type.Label);
        group.MapPost("", async (CorrectiveActionRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{CapaManagementModule.Route}/corrective-actions/{added.Id}", CapaEndpoints.Detail(Type, added, store));
        });
        group.MapPut("/{key}", UpdateAsync);
        group.MapGet("/{key}/related", RelatedAsync);
    }

    private static object Show(CorrectiveAction r, ComplianceClock clock) => new
    {
        Key = r.Id, Id = r.Code, Title = r.Name, r.Description, r.Source, r.Category, r.Priority, Status = r.StatusOn(clock.Today), Raised = AuditText.Day(r.Raised), Due = AuditText.Day(r.Due), DaysLeft = clock.DaysTo(r.Due),
        ClosedOn = r.ClosedOn is { } on ? AuditText.Day(on) : null, r.RelatedNc, r.Asset, r.Location, Site = r.SiteName, r.Owner, r.Kind,
        Steps = CorrectiveAction.Steps.Select((_, i) => i < r.StepDates.Count ? AuditText.Day(r.StepDates[i]) : null), r.RootCause, Actions = CapaEndpoints.Tasks(r), EvidenceCount = r.Documents.Count, r.Effectiveness
    };

    internal static async Task<CorrectiveAction> CreateAsync(CorrectiveActionRequest request, Store store, CancellationToken cancellationToken)
    {
        var today = store.Clock.Today;
        var action = new CorrectiveAction
        {
            Status = CapaStatus.Open, Raised = today, StepDates = [today], Kind = "",
            Actions = [new CapaTask { Label = "Contain the issue" }, new CapaTask { Label = "Implement correction" }, new CapaTask { Label = "Verify and close" }]
        };
        await ApplyAsync(request, action, store, cancellationToken);
        if (action.Kind.Length == 0) action.Kind = action.Category switch { "Environment" => "leak", "Calibration" => "gauge", "Regulatory" => "permit", _ => "shield" };
        await CapaEndpoints.AddAsync(Type, action, store, cancellationToken);
        return action;
    }

    private static async Task<object> UpdateAsync(string key, CorrectiveActionRequest request, Store store, CancellationToken cancellationToken)
    {
        var action = await store.ForChangeAsync(key, cancellationToken);
        var shown = action.StatusOn(store.Clock.Today);
        var status = await ApplyAsync(request, action, store, cancellationToken);
        CapaEndpoints.ApplyFormStatus(action, status, shown, store);
        await store.SaveAsync(action, "CAPA details updated", cancellationToken);
        return CapaEndpoints.Detail(Type, action, store);
    }

    private static async Task<string?> ApplyAsync(CorrectiveActionRequest request, CorrectiveAction r, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = CapaEndpoints.ApplyCommon(Type, form, r, request.Title, request.Source, request.Category, request.Priority, request.Due, request.Owner, request.Location, request.Kind, request.Status);
        r.Description = form.Need(request.Description, "Description", "Description", AuditText.MaxNotes);
        r.Asset = form.Need(request.Asset, "Asset", "Asset", 200);
        r.RelatedNc = form.Text(request.RelatedNc, "RelatedNc", "Related NC / finding", 100) ?? r.RelatedNc;
        r.RootCause = form.Text(request.RootCause, "RootCause", "Root cause", AuditText.MaxNotes) ?? r.RootCause;
        form.Check();
        await CapaEndpoints.PlaceAsync(r, store, cancellationToken);
        return status;
    }

    /// <summary>Where the "Related NC" link goes: the non-conformance or inspection with that number, or nothing when there is none here.</summary>
    private static async Task<object> RelatedAsync(string key, Store store, ComplianceStore<NonConformance> ncs, ComplianceStore<ComplianceInspection> inspections, CancellationToken cancellationToken)
    {
        var action = await store.GetAsync(key, cancellationToken);
        var nc = action.RelatedNc is null ? null : (await ncs.ListAsync(cancellationToken)).Find(n => AuditText.Same(n.Code, action.RelatedNc));
        var inspection = action.RelatedNc is null || nc is not null ? null : (await inspections.ListAsync(cancellationToken)).Find(i => AuditText.Same(i.Code, action.RelatedNc));
        return new
        {
            action.RelatedNc, NonConformance = nc is null ? null : new { Key = nc.Id, Id = nc.Code, Title = nc.Name }, Inspection = inspection is null ? null : new { Key = inspection.Id, Id = inspection.Code, inspection.Title }
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] CapaFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("corrective-actions",
            ["CAPA No.", "Description", "Source", "Category", "Priority", "Raised", "Due Date", "Status", "Owner", "Asset", "Related NC", "Title", "Location", "Closed", "Root Cause", "Effectiveness"],
            ComplianceText.Ticked(await CapaEndpoints.FilterAsync(Type, filter, store, cancellationToken), codes, r => r.Code).Select(r => new object?[]
            {
                r.Code, r.Description, r.Source, r.Category, r.Priority, r.Raised, r.Due, r.StatusOn(store.Clock.Today), r.Owner, r.Asset, r.RelatedNc, r.Name, r.Location, r.ClosedOn, r.RootCause, r.Effectiveness
            }));

    private static async Task<IResult> ExportOverdueAsync([AsParameters] CapaFilter filter, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("overdue-capa", ["CAPA No.", "Description", "Owner", "Due Date", "Priority"],
            (await CapaEndpoints.FilterAsync(Type, filter with { Status = CapaStatus.Overdue }, store, cancellationToken)).Select(r => new object?[] { r.Code, r.Description, r.Owner, r.Due, r.Priority }));

    /// <summary>Every row is raised as new and open, whatever status the file gives it.</summary>
    private static async Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        await ComplianceText.ImportAsync(file, async row =>
        {
            if (row["CAPA No."] is { } number && await store.TakenAsync(number, null, cancellationToken)) throw AuditProblem.Conflict($"{number} already exists");
            await CreateAsync(new CorrectiveActionRequest(row["Title", "Description"], row["Description", "Title"], row["Source"], row["Category"], row["Priority"], null, ComplianceText.ImportDay(row["Due Date", "Target Closure"]),
                row["Owner"], row["Asset"], row["Location"], row["Related NC", "Related NC / Finding"], row["Root Cause"], null), store, cancellationToken);
        });
}
