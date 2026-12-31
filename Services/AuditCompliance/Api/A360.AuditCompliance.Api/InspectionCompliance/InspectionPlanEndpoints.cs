using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.InspectionCompliance;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.InspectionCompliance.ComplianceInspectionPlan>;

namespace A360.AuditCompliance.Api.InspectionCompliance;

/// <summary>An inspection plan. AssetCode, Frequency and NextDue are needed. The screen lists plans but has no form for them yet.</summary>
public sealed record InspectionPlanRequest(string? AssetCode, string? Type, string? Frequency, string? NextDue, string? Location, string? Inspector);

/// <param name="State">Overdue, Due Soon (within 30 days) or Scheduled.</param>
public sealed record InspectionPlanFilter(string? Search, string? Type, string? State, string? Inspector, string? Site);

/// <summary>Inspection Plans tab. "Schedule" is adding an inspection that names the plan.</summary>
public static class InspectionPlanEndpoints
{
    public static void MapInspectionPlans(this RouteGroupBuilder module)
    {
        var group = module.MapGroup("/plans");
        group.MapGet("", ListAsync);
        group.MapPost("", async (InspectionPlanRequest request, Store store, CancellationToken token) =>
        {
            var plan = new ComplianceInspectionPlan { Status = "Active" };
            await ApplyAsync(request, plan, store, token);
            // The Inspection service's counter as well, so that a plan number means one plan.
            var number = await store.NumberAsync("inspection.inspection_plan.pln", "PLN-", 4, token);
            await store.AddAsync(plan, number, $"{number} added ({plan.Frequency})", token);
            return Results.Created($"{InspectionComplianceModule.Route}/plans/{plan.Id}", Detail(plan, store));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => Detail(await store.GetAsync(key, token), store));
        group.MapPut("/{key}", async (string key, InspectionPlanRequest request, Store store, CancellationToken token) =>
        {
            var plan = await store.ForChangeAsync(key, token);
            await ApplyAsync(request, plan, store, token);
            await store.SaveAsync(plan, "Plan details updated", token);
            return Detail(plan, store);
        });
        group.MapDelete<ComplianceInspectionPlan>();
    }

    private static object Show(ComplianceInspectionPlan p, DateTime today) => new
    {
        Key = p.Id, Id = p.Code, Asset = InspectionEndpoints.AssetOf(p), p.Type, p.Frequency, NextDue = AuditText.Day(p.NextDue), p.Location, Site = p.SiteName, p.Inspector, State = InspectionRules.StateOf(p.NextDue, today)
    };

    private static object Detail(ComplianceInspectionPlan p, Store store) => new { Plan = Show(p, store.Clock.Today), History = store.HistoryOf(p).Reverse() };

    /// <summary>By number, with how many of them are due.</summary>
    private static async Task<object> ListAsync([AsParameters] InspectionPlanFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken)
    {
        var today = store.Clock.Today;
        var plans = (await store.ListAsync(cancellationToken)).Where(p => InspectionEndpoints.At(p, filter.Site) && ComplianceText.Is(filter.Type, p.Type) && ComplianceText.Is(filter.Inspector, p.Inspector)
            && ComplianceText.Has(filter.Search, p.Code, p.AssetCode, p.AssetName, p.Location, p.Inspector)).OrderBy(p => p.Code, StringComparer.Ordinal).ToList();
        int Of(string state) => plans.Count(p => InspectionRules.StateOf(p.NextDue, today) == state);
        var (rows, current, size) = AuditText.Page(plans.FindAll(p => ComplianceText.Is(filter.State, InspectionRules.StateOf(p.NextDue, today))), page, pageSize, 50);
        return new
        {
            Rows = rows.Select(p => Show(p, today)), Total = plans.Count(p => ComplianceText.Is(filter.State, InspectionRules.StateOf(p.NextDue, today))), Page = current, PageSize = size,
            DueNext30Days = Of(InspectionRules.DueSoon), Overdue = Of(InspectionRules.Overdue)
        };
    }

    private static async Task ApplyAsync(InspectionPlanRequest request, ComplianceInspectionPlan p, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        p.Frequency = form.Pick(request.Frequency, "Frequency", "Frequency", InspectionRules.Frequencies);
        var due = form.NeedDay(request.NextDue, "NextDue", "Next due");
        if (due != p.NextDue) (p.NextDue, p.DueDay) = (due, due.Day);
        await InspectionEndpoints.ApplyAsync(p, form, request.AssetCode, request.Type, request.Location, request.Inspector, store, cancellationToken);
    }
}
