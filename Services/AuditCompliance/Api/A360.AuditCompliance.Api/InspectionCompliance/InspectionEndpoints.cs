using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.CapaManagement;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.CapaManagement;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Domain.InspectionCompliance;
using A360.Repository.Activity;
using PlanStore = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.InspectionCompliance.ComplianceInspectionPlan>;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.InspectionCompliance.ComplianceInspection>;

namespace A360.AuditCompliance.Api.InspectionCompliance;

/// <summary>The inspection form. AssetCode and Planned are needed.</summary>
/// <param name="AssetCode">The tag or id of an asset of the register.</param>
/// <param name="Type">Safety when left out; it brings its checklist, so it can't change once that has been filled in.</param>
/// <param name="Location">Where the register has the asset when left out.</param>
/// <param name="Plan">Only for a new one: the plan it is scheduled from, which then moves on to its next date.</param>
public sealed record InspectionRequest(string? AssetCode, string? Type, string? Planned, string? Location, string? Inspector, string? Plan);

/// <param name="Results">Pass, Fail, N/A or Pending for every item, in the checklist's order; null keeps what was there.</param>
public sealed record ChecklistRequest(List<string?>? Results);

/// <summary>The corrective action to raise; everything left out is filled in from the inspection.</summary>
/// <param name="Priority">Medium when left out.</param>
/// <param name="Due">In 14 days when left out, as in the corrective action form.</param>
public sealed record RaiseActionRequest(string? Title, string? Description, string? Category, string? Priority, string? Due, string? Owner);

/// <param name="ReminderDays">How many days before the planned date the reminder goes out (0 to 90).</param>
public sealed record InspectionSettingsRequest(int? ReminderDays);

/// <param name="From">Performed on or after this day; those not performed yet always stay.</param>
/// <param name="To">Performed on or before this day.</param>
public sealed record InspectionFilter(string? Search, string? Type, string? Status, string? Compliance, string? Location, string? Inspector, string? Site, string? From, string? To);

public static class InspectionEndpoints
{
    public static void MapInspections(this RouteGroupBuilder module)
    {
        module.MapGet("/summary", SummaryAsync);
        module.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            InspectionRules.Types, InspectionRules.Statuses, InspectionRules.Compliances, InspectionRules.Results, InspectionRules.Frequencies, InspectionRules.PlanStates,
            Assets = (await store.Register.AssetsAsync(token)).Select(a => new { Code = a.Tag ?? a.RegistrationId, a.Name, Id = a.RegistrationId, a.Category, Location = a.Location.Label }),
            Inspectors = await store.Register.UsersAsync(token), Places = await store.Register.PlacesAsync(token)
        });
        module.MapGet("/checklists", async (string? site, string? from, string? to, Store store, CancellationToken token) =>
        {
            var rows = await FilterAsync(new InspectionFilter(null, null, null, null, null, null, site, from, to), store, token);
            return InspectionRules.Checklists.Select(c => new { Type = c.Key, Name = $"{c.Key} Inspection Checklist", Items = c.Value, Used = rows.Count(r => r.Type == c.Key) });
        });
        module.MapGet("/settings", async (Store store, CancellationToken token) => Settings(await store.SettingsAsync(token)));
        module.MapPut("/settings", async (InspectionSettingsRequest request, Store store, CancellationToken token) => Settings(await store.SaveSettingsAsync((settings, form) =>
        {
            if (request.ReminderDays is < 0 or > 90) form.Error("ReminderDays", "Reminder days must be 0 to 90");
            settings.InspectionReminderDays = request.ReminderDays ?? settings.InspectionReminderDays;
        }, token)));
        module.MapGet("/findings", FindingsAsync);
        module.MapGet("/findings/export", ExportFindingsAsync).LogsExport(Store.EntityType, "Inspection findings");

        var group = module.MapGroup("/inspections");
        group.MapGet("", ListAsync);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Inspection records");
        group.MapGet("/export/by-type", ExportByTypeAsync).LogsExport(Store.EntityType, "Compliance by type");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Inspections");
        group.MapPost("", async (InspectionRequest request, Store store, PlanStore plans, ComplianceStore<CorrectiveAction> actions, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, plans, token);
            return Results.Created($"{InspectionComplianceModule.Route}/inspections/{added.Id}", await DetailAsync(added, store, actions, token));
        });
        group.MapGet("/{key}", async (string key, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken token) => await DetailAsync(await store.GetAsync(key, token), store, actions, token));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/checklist", SubmitAsync);
        group.MapPut("/{key}/status", SetStatusAsync);
        group.MapPost("/{key}/corrective-actions", RaiseAsync);
        group.MapDelete<ComplianceInspection>();
    }

    private static object Settings(ComplianceSettings settings) => new { Numbering = "INS-{year}-####", ReminderDays = settings.InspectionReminderDays };

    // ---- showing

    private static async Task<ILookup<string, CorrectiveAction>> ActionsAsync(ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken) =>
        (await actions.ListAsync(cancellationToken)).Where(a => a.RelatedNc is not null).OrderBy(a => a.Code, StringComparer.Ordinal).ToLookup(a => a.RelatedNc!, StringComparer.OrdinalIgnoreCase);

    public static object AssetOf(InspectionRecord r) => new { Code = r.AssetCode, Name = r.AssetName, Id = r.AssetId, Category = r.AssetCategory };

    private static object Show(ComplianceInspection i, ILookup<string, CorrectiveAction> actions)
    {
        int Of(string result) => i.Checklist.Count(c => c.Result == result);
        var (pass, fail) = (Of(CheckResult.Pass), Of(CheckResult.Fail));
        return new
        {
            Key = i.Id, Id = i.Code, Asset = AssetOf(i), i.Type, i.Location, Site = i.SiteName, i.Inspector, Planned = AuditText.Day(i.Planned), Actual = i.Actual is { } on ? AuditText.Day(on) : null,
            Compliance = InspectionRules.ComplianceOf(i), i.Status, Plan = i.PlanCode, Checklist = i.Checklist.Select(c => new { c.Item, c.Result }),
            Counts = new { Pass = pass, Fail = fail, Na = Of(CheckResult.NotApplicable), Pending = Of(CheckResult.Pending), Total = i.Checklist.Count },
            CompliancePercent = pass + fail == 0 ? (int?)null : (int)Math.Round(100.0 * pass / (pass + fail), MidpointRounding.AwayFromZero), Capas = actions[i.Code].Select(a => a.Code)
        };
    }

    private static async Task<object> DetailAsync(ComplianceInspection i, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var raised = await ActionsAsync(actions, cancellationToken);
        return new
        {
            Inspection = Show(i, raised), CorrectiveActions = raised[i.Code].Select(a => new { Key = a.Id, Id = a.Code, Title = a.Name, Status = a.StatusOn(store.Clock.Today), Due = AuditText.Day(a.Due), a.Owner }),
            History = store.HistoryOf(i).Reverse() // oldest first, as the screen lists it
        };
    }

    private static async Task<List<ComplianceInspection>> FilterAsync(InspectionFilter filter, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var from = form.Day(filter.From, "from");
        var to = form.Day(filter.To, "to");
        form.Check();
        return [.. (await store.ListAsync(cancellationToken)).Where(i => ComplianceText.Is(filter.Type, i.Type) && ComplianceText.Is(filter.Status, i.Status) && ComplianceText.Is(filter.Compliance, InspectionRules.ComplianceOf(i))
            && ComplianceText.Is(filter.Location, i.Location) && ComplianceText.Is(filter.Inspector, i.Inspector) && At(i, filter.Site)
            && (i.Actual is not { } done || ((from is null || done >= from) && (to is null || done <= to))) && ComplianceText.Has(filter.Search, i.Code, i.AssetCode, i.AssetName, i.Location, i.Inspector))];
    }

    public static bool At(InspectionRecord r, string? site) => ComplianceText.Is(site, r.SiteName) || AuditText.Same(r.SiteId, site) || AuditText.Same(site, ComplianceText.AllSites);

    private static async Task<object> ListAsync([AsParameters] InspectionFilter filter, int? page, int? pageSize, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var raised = await ActionsAsync(actions, cancellationToken);
        return ComplianceText.Rows(await FilterAsync(filter, store, cancellationToken), page, pageSize, i => Show(i, raised));
    }

    /// <summary>Inspections with failed checklist items.</summary>
    private static async Task<object> FindingsAsync([AsParameters] InspectionFilter filter, int? page, int? pageSize, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var raised = await ActionsAsync(actions, cancellationToken);
        return ComplianceText.Rows((await FilterAsync(filter, store, cancellationToken)).FindAll(i => i.HasFindings), page, pageSize, i => Show(i, raised));
    }

    // ---- figures

    private sealed record Rate(string Name, int Total, int Compliant, int Percent);

    /// <summary>Largest first.</summary>
    private static List<Rate> Rates(IEnumerable<ComplianceInspection> rows, Func<ComplianceInspection, string?> by) =>
        [.. rows.Where(i => by(i) is not null).GroupBy(i => by(i)!).Select(g => (g.Key, Total: g.Count(), Compliant: g.Count(i => InspectionRules.ComplianceOf(i) == InspectionRules.Compliant)))
            .Select(g => new Rate(g.Key, g.Total, g.Compliant, (int)Math.Round(100.0 * g.Compliant / g.Total, MidpointRounding.AwayFromZero))).OrderByDescending(g => g.Total).ThenBy(g => g.Name, StringComparer.Ordinal)];

    /// <summary>The figures above the list and those of the Compliance Status and Reports tabs. What is due counts the plans and the inspections waiting to be performed.</summary>
    private static async Task<object> SummaryAsync([AsParameters] InspectionFilter filter, Store store, PlanStore plans, CancellationToken cancellationToken)
    {
        var today = store.Clock.Today;
        var rows = await FilterAsync(filter, store, cancellationToken);
        var results = rows.ConvertAll(InspectionRules.ComplianceOf);
        object Share(int count) => new { Count = count, Share = ComplianceText.Share(count, rows.Count) };
        int Of(string compliance) => results.Count(r => r == compliance);
        var states = rows.Where(InspectionRules.IsWaiting).Select(i => i.Planned)
            .Concat((await plans.ListAsync(cancellationToken)).Where(p => At(p, filter.Site)).Select(p => p.NextDue)).Select(due => InspectionRules.StateOf(due, today)).ToList();
        var (compliant, nonCompliant) = (Of(InspectionRules.Compliant), Of(InspectionRules.NonCompliant));
        var first = today.AddDays(1 - today.Day);
        return new
        {
            Total = rows.Count, Compliant = Share(compliant), InProgress = Share(rows.Count(i => i.Status == InspectionRules.InProgress)), NonCompliant = Share(nonCompliant),
            DueNext30Days = states.Count(s => s == InspectionRules.DueSoon), Overdue = states.Count(s => s == InspectionRules.Overdue),
            ByCompliance = InspectionRules.Compliances.Select(c => new { Name = c, Value = Of(c) }), OverallRate = compliant + nonCompliant == 0 ? (double?)null : ComplianceText.Share(compliant, compliant + nonCompliant),
            ByType = Rates(rows, i => i.Type), ByLocation = Rates(rows, i => i.Location),
            Monthly = Enumerable.Range(-5, 6).Select(n => first.AddMonths(n)).Select(month =>
            {
                int In(string compliance) => rows.Where((i, n) => i.Actual >= month && i.Actual < month.AddMonths(1) && results[n] == compliance).Count();
                return new { Month = AuditText.Day(month)[..7], Compliant = In(InspectionRules.Compliant), Partial = In(InspectionRules.Partial), NonCompliant = In(InspectionRules.NonCompliant) };
            })
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] InspectionFilter filter, string? codes, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var raised = await ActionsAsync(actions, cancellationToken);
        return AuditText.Csv("inspection-records", ["Inspection No.", "Asset", "Asset Name", "Location", "Type", "Planned", "Actual", "Inspector", "Compliance", "Status", "Findings", "CAPA"],
            ComplianceText.Ticked(await FilterAsync(filter, store, cancellationToken), codes, i => i.Code).Select(i => new object?[]
            {
                i.Code, i.AssetCode, i.AssetName, i.Location, i.Type, i.Planned, i.Actual, i.Inspector, InspectionRules.ComplianceOf(i), i.Status, i.Checklist.Count(c => c.Result == CheckResult.Fail), CodesOf(raised, i)
            }));
    }

    private static string CodesOf(ILookup<string, CorrectiveAction> raised, ComplianceInspection i) => string.Join(' ', raised[i.Code].Select(a => a.Code));

    private static async Task<IResult> ExportFindingsAsync([AsParameters] InspectionFilter filter, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var raised = await ActionsAsync(actions, cancellationToken);
        return AuditText.Csv("inspection-findings", ["Inspection No.", "Asset", "Finding", "CAPA"],
            (await FilterAsync(filter, store, cancellationToken)).SelectMany(i => i.Checklist.Where(c => c.Result == CheckResult.Fail).Select(c => new object?[] { i.Code, $"{i.AssetCode} {i.AssetName}", c.Item, CodesOf(raised, i) })));
    }

    private static async Task<IResult> ExportByTypeAsync([AsParameters] InspectionFilter filter, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("compliance-by-type", ["Type", "Inspections", "Compliant", "Compliance %"],
            Rates(await FilterAsync(filter, store, cancellationToken), i => i.Type).Select(r => new object?[] { r.Name, r.Total, r.Compliant, r.Percent }));

    // ---- changes

    /// <summary>The fields an inspection and a plan share, checked against the register.</summary>
    public static async Task ApplyAsync<T>(T r, Form form, string? assetCode, string? type, string? location, string? inspector, ComplianceStore<T> store, CancellationToken cancellationToken) where T : InspectionRecord
    {
        var code = form.Need(assetCode, "AssetCode", "Asset", 200);
        r.Type = form.Pick(type, "Type", "Inspection type", InspectionRules.Types, r.Type.Length > 0 ? r.Type : InspectionRules.Types[0]);
        r.Inspector = form.Text(inspector, "Inspector", "Inspector", 200);
        var place = form.Text(location, "Location", "Location", 300);
        // An asset that has left the register since doesn't stop a change of something else.
        if (code.Length > 0 && !AuditText.Same(code, r.AssetCode))
        {
            var asset = (await store.Register.AssetsAsync(cancellationToken)).Find(a => AuditText.Same(a.Tag, code) || AuditText.Same(a.RegistrationId, code));
            if (asset is null) form.Error("AssetCode", $"{code} isn't in the asset register");
            else
            {
                (r.AssetId, r.AssetCode, r.AssetName) = (asset.RegistrationId, asset.Tag ?? asset.RegistrationId, asset.Name);
                place ??= asset.Location.Label;
            }
        }

        r.Location = place ?? r.Location;
        form.Check();
        await store.PlaceAsync(r, r.Location, "Location", r.AssetId, cancellationToken);
    }

    /// <summary>The number comes from the Inspection service's own counter, so that no two inspections of the company ever have the same one.</summary>
    private static async Task<ComplianceInspection> CreateAsync(InspectionRequest request, Store store, PlanStore plans, CancellationToken cancellationToken)
    {
        var inspection = new ComplianceInspection { Status = InspectionRules.Scheduled };
        var form = new Form();
        inspection.Planned = form.NeedDay(request.Planned, "Planned", "Planned date");
        await ApplyAsync(inspection, form, request.AssetCode, request.Type, request.Location, request.Inspector, store, cancellationToken);
        inspection.Checklist = InspectionRules.NewChecklist(inspection.Type);
        var year = store.Clock.Today.Year;
        var plan = AuditText.Clean(request.Plan) is { } key ? await plans.ForChangeAsync(key, cancellationToken) : null;
        if (plan is not null && !AuditText.Same(plan.AssetId, inspection.AssetId)) throw AuditProblem.Invalid("AssetCode", $"{plan.Code} is for {plan.AssetCode}");
        var number = await store.NumberAsync($"inspection.inspection.ins.{year}", $"INS-{year}-", 4, cancellationToken);
        if (plan is not null)
        {
            inspection.PlanCode = plan.Code;
            InspectionRules.MoveOn(plan, inspection.Planned);
            await plans.SaveAsync(plan, $"{number} scheduled; next due {AuditText.Day(plan.NextDue)}", cancellationToken);
        }

        await store.AddAsync(inspection, number, $"{number} scheduled ({inspection.Type})", cancellationToken);
        return inspection;
    }

    private static async Task<object> UpdateAsync(string key, InspectionRequest request, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var inspection = await store.ForChangeAsync(key, cancellationToken);
        var (type, started) = (inspection.Type, InspectionRules.ComplianceOf(inspection) != InspectionRules.Pending);
        var form = new Form();
        inspection.Planned = form.NeedDay(request.Planned, "Planned", "Planned date");
        await ApplyAsync(inspection, form, request.AssetCode, request.Type, request.Location, request.Inspector, store, cancellationToken);
        if (inspection.Type != type)
        {
            if (started) throw AuditProblem.Invalid("Type", $"The {type} checklist has been filled in already, so the type can't change");
            inspection.Checklist = InspectionRules.NewChecklist(inspection.Type);
        }

        await store.SaveAsync(inspection, "Inspection details updated", cancellationToken);
        return await DetailAsync(inspection, store, actions, cancellationToken);
    }

    /// <summary>The answers decide the result and the status; the first ones make today the day it was performed.</summary>
    private static async Task<object> SubmitAsync(string key, ChecklistRequest request, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var inspection = await store.ForChangeAsync(key, cancellationToken);
        var results = request.Results ?? [];
        if (results.Count != inspection.Checklist.Count) throw AuditProblem.Invalid("Results", $"Send a result for each of the {inspection.Checklist.Count} items");
        string[] allowed = [.. InspectionRules.Results, CheckResult.Pending];
        for (var n = 0; n < results.Count; n++)
        {
            if (AuditText.Clean(results[n]) is not { } result) continue;
            inspection.Checklist[n].Result = AuditText.Option(allowed, result) ?? throw AuditProblem.Invalid("Results", $"Item {n + 1}: the result must be one of {string.Join(", ", allowed)}");
        }

        var compliance = InspectionRules.ComplianceOf(inspection);
        inspection.Status = InspectionRules.StatusFor(compliance);
        if (compliance != InspectionRules.Pending) inspection.Actual ??= store.Clock.Today;
        await store.SaveAsync(inspection, $"Checklist submitted – {compliance}", cancellationToken);
        return await DetailAsync(inspection, store, actions, cancellationToken);
    }

    /// <summary>Close it, or reopen a closed one ("In Progress"). The other statuses follow from the checklist.</summary>
    private static async Task<object> SetStatusAsync(string key, StatusRequest request, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", [InspectionRules.Closed, InspectionRules.InProgress]);
        form.Check();
        var inspection = await store.ForChangeAsync(key, cancellationToken);
        if (inspection.Status == status) throw AuditProblem.Conflict($"{inspection.Code} is {status.ToLowerInvariant()} already.");
        if (status == InspectionRules.InProgress && inspection.Status != InspectionRules.Closed) throw AuditProblem.Conflict($"{inspection.Code} isn't closed. Fill in its checklist to move it on.");
        if (status == InspectionRules.Closed && InspectionRules.ComplianceOf(inspection) == InspectionRules.NonCompliant && !(await ActionsAsync(actions, cancellationToken))[inspection.Code].Any())
            throw AuditProblem.Conflict("Raise a corrective action before closing a non-compliant inspection");
        inspection.Status = status;
        await store.SaveAsync(inspection, $"Status set to {status}", cancellationToken);
        return await DetailAsync(inspection, store, actions, cancellationToken);
    }

    /// <summary>Adds a corrective action to CAPA Management that names this inspection as its source.</summary>
    private static async Task<IResult> RaiseAsync(string key, RaiseActionRequest? request, Store store, ComplianceStore<CorrectiveAction> actions, CancellationToken cancellationToken)
    {
        var inspection = await store.ForChangeAsync(key, cancellationToken);
        var failed = string.Join("; ", inspection.Checklist.Where(c => c.Result == CheckResult.Fail).Select(c => c.Item));
        var asset = $"{inspection.AssetCode} ({inspection.AssetName})";
        var name = inspection.AssetName.Length > 400 ? inspection.AssetCode : inspection.AssetName;
        var action = await CorrectiveActionEndpoints.CreateAsync(new CorrectiveActionRequest(
            AuditText.Clean(request?.Title) ?? $"{name} – inspection findings", AuditText.Clean(request?.Description) ?? (failed.Length > 0 ? $"Failed: {failed}" : $"Raised from inspection {inspection.Code}"), "Inspection",
            AuditText.Clean(request?.Category) ?? inspection.Type switch { "Safety" => "Safety", "Statutory" or "Regulatory" => "Regulatory", _ => "Maintenance" }, AuditText.Clean(request?.Priority) ?? "Medium", null,
            AuditText.Clean(request?.Due) ?? AuditText.Day(store.Clock.Today.AddDays(14)), request?.Owner, asset.Length > 200 ? inspection.AssetCode : asset, inspection.Location, inspection.Code, null, null), actions, cancellationToken);
        await store.SaveAsync(inspection, $"{action.Code} raised for findings", cancellationToken);
        return Results.Created($"{CapaManagementModule.Route}/corrective-actions/{action.Id}", await DetailAsync(inspection, store, actions, cancellationToken));
    }

    /// <summary>Every row is scheduled as new, whatever result the file gives it.</summary>
    private static async Task<object> ImportAsync(IFormFile? file, Store store, PlanStore plans, CancellationToken cancellationToken) =>
        await ComplianceText.ImportAsync(file, async row =>
        {
            if (row["Inspection No."] is { } number && await store.TakenAsync(number, null, cancellationToken)) throw AuditProblem.Conflict($"{number} already exists");
            await CreateAsync(new InspectionRequest(row["Asset", "Asset Code"], row["Type", "Inspection Type"], ComplianceText.ImportDay(row["Planned", "Planned Date"]), row["Location"], row["Inspector"], null), store, plans, cancellationToken);
        });
}
