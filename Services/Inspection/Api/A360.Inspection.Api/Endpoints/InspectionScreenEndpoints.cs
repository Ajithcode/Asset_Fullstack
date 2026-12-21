using System.Text.RegularExpressions;
using A360.Inspection.Api.Contracts;
using A360.Inspection.Domain.Entities;
using A360.Inspection.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;
using ChecklistEntity = A360.Inspection.Domain.Entities.Checklist;
using InspectionEntity = A360.Inspection.Domain.Entities.Inspection;
using InspectionPlanEntity = A360.Inspection.Domain.Entities.InspectionPlan;
using InspectionTypeEntity = A360.Inspection.Domain.Entities.InspectionType;

namespace A360.Inspection.Api.Endpoints;

/// <summary>One page of a screen list.</summary>
public sealed record ScreenPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)((Total + PageSize - 1) / PageSize);
}

public sealed record ScreenOption(string Value, string Label);

public sealed record TypeOption(string Code, string Name, string Category, string Frequency, string Priority, string ChecklistCode, string ChecklistName);

public sealed record CountBy(string Name, long Count);

// ---------------------------------------------------------------- inspection types

public sealed record InspectionTypeSummary(long Total, long Active, long Inactive, IReadOnlyList<CountBy> ByCategory, IReadOnlyList<CountBy> ByFrequency);

public sealed record InspectionTypeFormOptions(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Frequencies,
    IReadOnlyList<ScreenOption> ApplicableAssetModes,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> Standards,
    IReadOnlyList<string> Priorities,
    IReadOnlyList<ScreenOption> Checklists,
    IReadOnlyList<string> Statuses);

// ---------------------------------------------------------------- inspection plans

public sealed record InspectionPlanSummary(long Total, long Active, long Inactive, long DueNext7Days, long Overdue, long Unassigned);

public sealed record InspectionPlanFormOptions(
    IReadOnlyList<TypeOption> InspectionTypes,
    IReadOnlyList<string> Frequencies,
    IReadOnlyList<ScreenOption> ScopeTypes,
    IReadOnlyList<string> Assignees,
    IReadOnlyList<ScreenOption> Assets,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> Departments,
    IReadOnlyList<ScreenOption> Checklists,
    IReadOnlyList<string> Statuses);

/// <summary>One entry on the Schedule Calendar: an inspection, or a plan occurrence no inspection exists for yet.</summary>
/// <param name="State">Scheduled, Completed or Overdue (the calendar legend).</param>
public sealed record CalendarEntry(
    string Date,
    string State,
    string Source,
    string? InspectionId,
    string? InspectionCode,
    string Title,
    string? PlanCode,
    string? PlanName,
    string InspectionType,
    string? AssignedTo,
    string? Status);

public sealed record CalendarDay(string Date, int Scheduled, int Completed, int Overdue, IReadOnlyList<CalendarEntry> Entries);

public sealed record InspectionCalendar(int Year, int Month, int Scheduled, int Completed, int Overdue, IReadOnlyList<CalendarDay> Days);

// ---------------------------------------------------------------- new inspection

public sealed record NewInspectionFormOptions(
    IReadOnlyList<TypeOption> InspectionTypes,
    IReadOnlyList<string> Priorities,
    IReadOnlyList<string> Sites,
    IReadOnlyList<string> Departments,
    IReadOnlyList<ScreenOption> Plans,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> ReferenceStandards,
    IReadOnlyList<ScreenOption> Checklists,
    IReadOnlyList<string> Assignees,
    IReadOnlyList<ScreenOption> Assets,
    int DescriptionMaxLength,
    string ReferenceFormat);

public sealed record InspectionSummary(long Total, IReadOnlyList<CountBy> ByStatus, long Overdue, long DueToday);

// ---------------------------------------------------------------- checklists

public sealed record ChecklistSummary(long Total, long Active, long Draft, long Archived, long Templates);

public sealed record ChecklistFormOptions(
    IReadOnlyList<TypeOption> InspectionTypes,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> AssetCategories,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Scorings,
    IReadOnlyList<string> Owners,
    IReadOnlyList<string> Statuses);

/// <summary>
/// What the Inspection Type, Inspection Plan &amp; Schedule, New Inspection and Checklist (Central) screens read on top of
/// the CRUD in the per-entity endpoints: filtered, paged lists (/board), tiles (/summary), picker values (/form-options),
/// the plan calendar, and publishing a checklist.
/// </summary>
public static class InspectionScreenEndpoints
{
    private const int MaxPageSize = 200;

    public static IEndpointRouteBuilder MapInspectionScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var types = routes.MapGroup("/api/inspection-types").WithTags("InspectionTypes");
        types.MapGet("/board", TypeBoardAsync).WithName("GetInspectionTypeBoard");
        types.MapGet("/summary", TypeSummaryAsync).WithName("GetInspectionTypeSummary");
        types.MapGet("/form-options", TypeFormOptionsAsync).WithName("GetInspectionTypeFormOptions");

        var plans = routes.MapGroup("/api/inspection-plans").WithTags("InspectionPlans");
        plans.MapGet("/board", PlanBoardAsync).WithName("GetInspectionPlanBoard");
        plans.MapGet("/summary", PlanSummaryAsync).WithName("GetInspectionPlanSummary");
        plans.MapGet("/form-options", PlanFormOptionsAsync).WithName("GetInspectionPlanFormOptions");
        plans.MapGet("/calendar", CalendarAsync).WithName("GetInspectionScheduleCalendar");

        var inspections = routes.MapGroup("/api/inspections").WithTags("Inspections");
        inspections.MapGet("/board", InspectionBoardAsync).WithName("GetInspectionBoard");
        inspections.MapGet("/summary", InspectionSummaryAsync).WithName("GetInspectionSummary");
        inspections.MapGet("/form-options", InspectionFormOptionsAsync).WithName("GetNewInspectionFormOptions");

        var checklists = routes.MapGroup("/api/checklists").WithTags("Checklists");
        checklists.MapGet("/board", ChecklistBoardAsync).WithName("GetChecklistBoard");
        checklists.MapGet("/summary", ChecklistSummaryAsync).WithName("GetChecklistSummary");
        checklists.MapGet("/form-options", ChecklistFormOptionsAsync).WithName("GetChecklistFormOptions");
        checklists.MapPost("/{id}/publish", PublishChecklistAsync).WithName("PublishChecklist");

        return routes;
    }

    // ================================================================ helpers

    private static IMongoCollection<T> Collection<T>(IMongoDatabase database, string name) => database.GetCollection<T>(name);

    private static FilterDefinition<T> Live<T>() where T : A360.Domain.Entities.BaseEntity => Builders<T>.Filter.Ne(x => x.IsDeleted, true);

    private static BsonRegularExpression Contains(string text) => new(Regex.Escape(text.Trim()), "i");

    private static FilterDefinition<T> Equal<T>(string field, string value) => Builders<T>.Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

    private static bool Given(string? value) => !string.IsNullOrWhiteSpace(value) && !value.Trim().StartsWith("All ", StringComparison.OrdinalIgnoreCase) && !value.Trim().Equals("All", StringComparison.OrdinalIgnoreCase);

    private static (int Page, int Size) Paging(int? page, int? pageSize) => (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 10, 1, MaxPageSize));

    private static async Task<ScreenPage<TOut>> PageAsync<T, TOut>(IMongoCollection<T> collection, FilterDefinition<T> filter, SortDefinition<T> sort,
        int? page, int? pageSize, Func<T, TOut> map, CancellationToken ct)
    {
        var (number, size) = Paging(page, pageSize);
        var total = await collection.CountDocumentsAsync(filter, cancellationToken: ct);
        var items = await collection.Find(filter).Sort(sort).Skip((number - 1) * size).Limit(size).ToListAsync(ct);
        return new ScreenPage<TOut>(items.Select(map).ToList(), total, number, size);
    }

    private static List<string> Merge(IEnumerable<string> defaults, IEnumerable<string?> found) =>
        defaults.Concat(found.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static List<string> Sorted(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();

    private static async Task<List<TypeOption>> TypeOptionsAsync(IMongoDatabase database, CancellationToken ct)
    {
        var types = await Collection<InspectionTypeEntity>(database, InspectionTypeRepository.CollectionName)
            .Find(Live<InspectionTypeEntity>() & Builders<InspectionTypeEntity>.Filter.Ne(x => x.IsActive, false))
            .SortBy(x => x.InspectionTypeName).ToListAsync(ct);
        return types.Select(t => new TypeOption(t.InspectionTypeCode, t.InspectionTypeName, t.Category, t.DefaultFrequency, t.DefaultPriority,
            t.DefaultChecklistCode, t.DefaultChecklistName)).ToList();
    }

    private static async Task<List<ChecklistEntity>> ChecklistsAsync(IMongoDatabase database, CancellationToken ct) =>
        await Collection<ChecklistEntity>(database, ChecklistRepository.CollectionName)
            .Find(Live<ChecklistEntity>()).SortBy(x => x.TemplateName).ToListAsync(ct);

    private static List<ScreenOption> PublishedChecklists(IEnumerable<ChecklistEntity> checklists) =>
        checklists.Where(c => c.Status == ChecklistStatuses.Published)
            .Select(c => new ScreenOption(c.ChecklistCode, $"{c.TemplateName} v{(string.IsNullOrWhiteSpace(c.VersionLabel) ? $"{c.Version}.0" : c.VersionLabel)}"))
            .ToList();

    private static async Task<(List<ScreenOption> Assets, List<string> Locations, List<string> Assignees, List<string> Sites, List<string> Departments)>
        InspectionValuesAsync(IMongoDatabase database, CancellationToken ct)
    {
        var inspections = await Collection<InspectionEntity>(database, InspectionRepository.CollectionName)
            .Find(Live<InspectionEntity>()).Limit(5000).ToListAsync(ct);
        var assets = inspections.SelectMany(i => i.Assets.Count > 0
                ? i.Assets
                : [new InspectionAssetRef { AssetCode = i.AssetCode, AssetName = i.AssetName, Location = i.Location }])
            .Where(a => !string.IsNullOrWhiteSpace(a.AssetCode))
            .GroupBy(a => a.AssetCode, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ScreenOption(g.Key, g.First().AssetName))
            .OrderBy(a => a.Value, StringComparer.OrdinalIgnoreCase).ToList();
        return (assets,
            Sorted(inspections.Select(i => i.Location)),
            Sorted(inspections.Select(i => i.AssignedTo)),
            Sorted(inspections.Select(i => i.SiteName)),
            Sorted(inspections.Select(i => i.Department)));
    }

    // ================================================================ inspection types

    /// <summary>Inspection Type list: search on name / code / description, category, status (Active / Inactive), frequency.</summary>
    private static async Task<IResult> TypeBoardAsync(string? search, string? category, string? status, string? frequency, int? page, int? pageSize,
        IMongoDatabase database, CancellationToken ct)
    {
        var f = Builders<InspectionTypeEntity>.Filter;
        var filter = Live<InspectionTypeEntity>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = Contains(search);
            filter &= f.Regex(x => x.InspectionTypeName, text) | f.Regex(x => x.InspectionTypeCode, text) | f.Regex(x => x.Description, text);
        }

        if (Given(category)) filter &= Equal<InspectionTypeEntity>("category", category!);
        if (Given(frequency)) filter &= Equal<InspectionTypeEntity>("default_frequency", InspectionScreenValues.Frequency(frequency) ?? frequency!);
        if (Given(status)) filter &= Equal<InspectionTypeEntity>("status", status!);

        return Results.Ok(await PageAsync(Collection<InspectionTypeEntity>(database, InspectionTypeRepository.CollectionName), filter,
            Builders<InspectionTypeEntity>.Sort.Ascending(x => x.InspectionTypeName), page, pageSize, InspectionTypeResponse.FromEntity, ct));
    }

    private static async Task<IResult> TypeSummaryAsync(IMongoDatabase database, CancellationToken ct)
    {
        var types = await Collection<InspectionTypeEntity>(database, InspectionTypeRepository.CollectionName).Find(Live<InspectionTypeEntity>()).ToListAsync(ct);
        static List<CountBy> By(IEnumerable<string> values) => values.Select(v => string.IsNullOrWhiteSpace(v) ? "Unspecified" : v)
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase).Select(g => new CountBy(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList();
        var active = types.Count(t => string.Equals(t.Status, "Active", StringComparison.OrdinalIgnoreCase));
        return Results.Ok(new InspectionTypeSummary(types.Count, active, types.Count - active, By(types.Select(t => t.Category)), By(types.Select(t => t.DefaultFrequency))));
    }

    private static async Task<IResult> TypeFormOptionsAsync(IMongoDatabase database, CancellationToken ct)
    {
        var types = await Collection<InspectionTypeEntity>(database, InspectionTypeRepository.CollectionName).Find(Live<InspectionTypeEntity>()).ToListAsync(ct);
        var checklists = await ChecklistsAsync(database, ct);
        return Results.Ok(new InspectionTypeFormOptions(
            Merge(InspectionScreenValues.TypeCategories, types.Select(t => t.Category)),
            InspectionScreenValues.Frequencies,
            [new ScreenOption(InspectionApplicability.All, "All Assets"), new ScreenOption(InspectionApplicability.Selected, "Selected Asset Types / Categories")],
            Sorted(checklists.SelectMany(c => new[] { c.AssetCategory, c.AssetType }).Concat(types.SelectMany(t => t.ApplicableAssetTypes)))
                .Where(v => !v.StartsWith("All ", StringComparison.OrdinalIgnoreCase)).ToList(),
            Merge(InspectionScreenValues.Standards, types.Select(t => t.Standard)),
            InspectionScreenValues.Priorities,
            PublishedChecklists(checklists),
            InspectionScreenValues.TypeStatuses));
    }

    // ================================================================ inspection plans

    /// <summary>Plan List: search on plan name, code, asset or location in scope, inspector; status, inspection type, frequency.</summary>
    private static async Task<IResult> PlanBoardAsync(string? search, string? status, string? inspectionType, string? frequency, int? page, int? pageSize,
        IMongoDatabase database, CancellationToken ct)
    {
        var f = Builders<InspectionPlanEntity>.Filter;
        var filter = Live<InspectionPlanEntity>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = Contains(search);
            filter &= f.Regex(x => x.PlanName, text) | f.Regex(x => x.PlanCode, text) | f.Regex(x => x.InspectorName, text)
                      | f.Regex("scope_items.name", text) | f.Regex("scope_items.code", text);
        }

        if (Given(status)) filter &= Equal<InspectionPlanEntity>("status", status!);
        if (Given(inspectionType)) filter &= Equal<InspectionPlanEntity>("inspection_type_name", inspectionType!) | Equal<InspectionPlanEntity>("inspection_type_code", inspectionType!);
        if (Given(frequency)) filter &= Equal<InspectionPlanEntity>("frequency", InspectionScreenValues.Frequency(frequency) ?? frequency!);

        return Results.Ok(await PageAsync(Collection<InspectionPlanEntity>(database, InspectionPlanRepository.CollectionName), filter,
            Builders<InspectionPlanEntity>.Sort.Ascending(x => x.NextDueDate).Ascending(x => x.PlanName), page, pageSize, InspectionPlanResponse.FromEntity, ct));
    }

    private static async Task<IResult> PlanSummaryAsync(IMongoDatabase database, TimeProvider clock, CancellationToken ct)
    {
        var plans = await Collection<InspectionPlanEntity>(database, InspectionPlanRepository.CollectionName).Find(Live<InspectionPlanEntity>()).ToListAsync(ct);
        var today = clock.GetUtcNow().UtcDateTime.Date;
        var active = plans.Where(p => p.IsActive && !string.Equals(p.Status, "Inactive", StringComparison.OrdinalIgnoreCase)).ToList();
        var due = active.Select(p => PlanSchedule.Date(p.NextDueDate)).ToList();
        return Results.Ok(new InspectionPlanSummary(
            plans.Count,
            active.Count,
            plans.Count - active.Count,
            due.Count(d => d is { } date && date >= today && date < today.AddDays(7)),
            due.Count(d => d is { } date && date < today),
            active.Count(p => string.IsNullOrWhiteSpace(p.InspectorName) || p.InspectorName.Equals("Unassigned", StringComparison.OrdinalIgnoreCase))));
    }

    private static async Task<IResult> PlanFormOptionsAsync(IMongoDatabase database, CancellationToken ct)
    {
        var plans = await Collection<InspectionPlanEntity>(database, InspectionPlanRepository.CollectionName).Find(Live<InspectionPlanEntity>()).ToListAsync(ct);
        var values = await InspectionValuesAsync(database, ct);
        return Results.Ok(new InspectionPlanFormOptions(
            await TypeOptionsAsync(database, ct),
            InspectionScreenValues.Frequencies,
            [
                new ScreenOption(PlanScopeTypes.Asset, "By Asset / Asset Group"),
                new ScreenOption(PlanScopeTypes.Location, "By Location / Facility"),
                new ScreenOption(PlanScopeTypes.Department, "By Organization / Department"),
                new ScreenOption(PlanScopeTypes.Custom, "Custom Selection")
            ],
            Sorted(plans.Select(p => p.InspectorName).Concat(values.Assignees).Where(n => !"Unassigned".Equals(n, StringComparison.OrdinalIgnoreCase))),
            values.Assets,
            Sorted(values.Locations.Concat(plans.SelectMany(p => p.ScopeItems.Where(i => i.Kind == "Location").Select(i => i.Name)))),
            Merge(InspectionScreenValues.Departments, values.Departments),
            PublishedChecklists(await ChecklistsAsync(database, ct)),
            InspectionScreenValues.PlanStatuses));
    }

    /// <summary>
    /// Schedule Calendar for one month (default: this month). Inspections are placed on their due date (else scheduled start):
    /// Completed when completed, Overdue when marked so or past due and not completed / cancelled, else Scheduled.
    /// Active plans add their occurrences (from start date by frequency, or the stored next due date) that no inspection of the
    /// plan covers yet: Scheduled from today on, Overdue before.
    /// </summary>
    private static async Task<IResult> CalendarAsync(int? year, int? month, string? planCode, string? inspectionType, string? assignedTo,
        IMongoDatabase database, TimeProvider clock, CancellationToken ct)
    {
        var today = clock.GetUtcNow().UtcDateTime.Date;
        var y = year ?? today.Year;
        var m = month ?? today.Month;
        if (m is < 1 or > 12 || y is < 2000 or > 2100)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Month"] = ["Give a month 1-12 and a year 2000-2100"] });
        }

        var first = new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Utc);
        var last = first.AddMonths(1).AddDays(-1);
        bool Matches(string? value, string? wanted) => !Given(wanted) || string.Equals(value?.Trim(), wanted!.Trim(), StringComparison.OrdinalIgnoreCase);

        var inspections = await Collection<InspectionEntity>(database, InspectionRepository.CollectionName).Find(Live<InspectionEntity>()).ToListAsync(ct);
        var plans = await Collection<InspectionPlanEntity>(database, InspectionPlanRepository.CollectionName).Find(Live<InspectionPlanEntity>()).ToListAsync(ct);

        var entries = new List<CalendarEntry>();
        var covered = new HashSet<(string Plan, DateTime Date)>();
        foreach (var inspection in inspections)
        {
            var date = PlanSchedule.Date(inspection.DueDate) ?? PlanSchedule.Date(inspection.ScheduledStart);
            if (date is null) continue;
            if (!string.IsNullOrWhiteSpace(inspection.PlanCode)) covered.Add((inspection.PlanCode, date.Value));
            if (date < first || date > last) continue;
            if (!Matches(inspection.PlanCode, planCode) || !Matches(inspection.InspectionTypeName, inspectionType) || !Matches(inspection.AssignedTo, assignedTo)) continue;
            if (inspection.Status == "Cancelled") continue;

            var state = inspection.Status == "Completed" || PlanSchedule.Date(inspection.CompletedAt) is not null ? "Completed"
                : inspection.Status == "Overdue" || date < today ? "Overdue"
                : "Scheduled";
            entries.Add(new CalendarEntry(PlanSchedule.Text(date.Value), state, "Inspection", inspection.Id, inspection.InspectionCode, inspection.Title,
                Blank(inspection.PlanCode), Blank(inspection.PlanName), inspection.InspectionTypeName, Blank(inspection.AssignedTo), inspection.Status));
        }

        foreach (var plan in plans.Where(p => p.IsActive && !string.Equals(p.Status, "Inactive", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Matches(plan.PlanCode, planCode) || !Matches(plan.InspectionTypeName, inspectionType) || !Matches(plan.InspectorName, assignedTo)) continue;
            var dates = PlanSchedule.Date(plan.StartDate) is not null
                ? PlanSchedule.Occurrences(plan, first, last).ToList()
                : PlanSchedule.Date(plan.NextDueDate) is { } next && next >= first && next <= last ? [next] : [];
            foreach (var date in dates.Where(d => !covered.Contains((plan.PlanCode, d))))
            {
                entries.Add(new CalendarEntry(PlanSchedule.Text(date), date < today ? "Overdue" : "Scheduled", "Plan", null, null, plan.PlanName,
                    plan.PlanCode, plan.PlanName, plan.InspectionTypeName, Blank(plan.InspectorName), null));
            }
        }

        var days = entries.GroupBy(e => e.Date).OrderBy(g => g.Key)
            .Select(g => new CalendarDay(g.Key, g.Count(e => e.State == "Scheduled"), g.Count(e => e.State == "Completed"), g.Count(e => e.State == "Overdue"),
                g.OrderBy(e => e.State).ThenBy(e => e.Title).ToList()))
            .ToList();
        return Results.Ok(new InspectionCalendar(y, m, entries.Count(e => e.State == "Scheduled"), entries.Count(e => e.State == "Completed"),
            entries.Count(e => e.State == "Overdue"), days));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    // ================================================================ inspections

    /// <summary>Inspections: search on title / reference / asset / location; status, type, priority, site, plan, assignee.</summary>
    private static async Task<IResult> InspectionBoardAsync(string? search, string? status, string? inspectionType, string? priority, string? site,
        string? planCode, string? assignedTo, int? page, int? pageSize, IMongoDatabase database, CancellationToken ct)
    {
        var f = Builders<InspectionEntity>.Filter;
        var filter = Live<InspectionEntity>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = Contains(search);
            filter &= f.Regex(x => x.Title, text) | f.Regex(x => x.InspectionCode, text) | f.Regex(x => x.AssetCode, text)
                      | f.Regex(x => x.AssetName, text) | f.Regex(x => x.Location, text) | f.Regex("assets.asset_code", text) | f.Regex("assets.asset_name", text);
        }

        if (Given(status)) filter &= Equal<InspectionEntity>("status", status!);
        if (Given(inspectionType)) filter &= Equal<InspectionEntity>("inspection_type_name", inspectionType!) | Equal<InspectionEntity>("inspection_type_code", inspectionType!);
        if (Given(priority)) filter &= Equal<InspectionEntity>("priority", priority!);
        if (Given(site)) filter &= Equal<InspectionEntity>("site_name", site!);
        if (Given(planCode)) filter &= Equal<InspectionEntity>("plan_code", planCode!);
        if (Given(assignedTo)) filter &= Equal<InspectionEntity>("assigned_to", assignedTo!);

        return Results.Ok(await PageAsync(Collection<InspectionEntity>(database, InspectionRepository.CollectionName), filter,
            Builders<InspectionEntity>.Sort.Descending(x => x.CreatedAt), page, pageSize, InspectionResponse.FromEntity, ct));
    }

    private static async Task<IResult> InspectionSummaryAsync(IMongoDatabase database, TimeProvider clock, CancellationToken ct)
    {
        var inspections = await Collection<InspectionEntity>(database, InspectionRepository.CollectionName).Find(Live<InspectionEntity>()).ToListAsync(ct);
        var today = clock.GetUtcNow().UtcDateTime.Date;
        bool Open(InspectionEntity i) => i.Status is not ("Completed" or "Cancelled");
        return Results.Ok(new InspectionSummary(
            inspections.Count,
            inspections.GroupBy(i => string.IsNullOrWhiteSpace(i.Status) ? "Draft" : i.Status!).Select(g => new CountBy(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList(),
            inspections.Count(i => Open(i) && (i.Status == "Overdue" || PlanSchedule.Date(i.DueDate) < today)),
            inspections.Count(i => Open(i) && PlanSchedule.Date(i.DueDate) == today)));
    }

    private static async Task<IResult> InspectionFormOptionsAsync(IMongoDatabase database, CancellationToken ct)
    {
        var plans = await Collection<InspectionPlanEntity>(database, InspectionPlanRepository.CollectionName)
            .Find(Live<InspectionPlanEntity>() & Builders<InspectionPlanEntity>.Filter.Ne(x => x.IsActive, false)).SortBy(x => x.PlanName).ToListAsync(ct);
        var types = await Collection<InspectionTypeEntity>(database, InspectionTypeRepository.CollectionName).Find(Live<InspectionTypeEntity>()).ToListAsync(ct);
        var values = await InspectionValuesAsync(database, ct);
        return Results.Ok(new NewInspectionFormOptions(
            await TypeOptionsAsync(database, ct),
            InspectionScreenValues.Priorities,
            values.Sites,
            Merge(InspectionScreenValues.Departments, values.Departments),
            plans.Select(p => new ScreenOption(p.PlanCode, p.PlanName)).ToList(),
            InspectionScreenValues.Triggers,
            InspectionScreenValues.InspectionScopes,
            InspectionScreenValues.InspectionCategories,
            Merge(InspectionScreenValues.Standards, types.Select(t => t.Standard)),
            PublishedChecklists(await ChecklistsAsync(database, ct)),
            values.Assignees,
            values.Assets,
            Validation.InspectionValidationExtensions.DescriptionLength,
            $"INS-{DateTime.UtcNow.Year}-NNNN (generated on save)"));
    }

    // ================================================================ checklists

    /// <summary>
    /// Checklist (Central) list: search on name / code / inspection type / owner; category matches the asset category or the
    /// inspection type's category; status takes Active (= Published), Draft, Published or Archived; module.
    /// </summary>
    private static async Task<IResult> ChecklistBoardAsync(string? search, string? category, string? status, string? inspectionType, string? module,
        int? page, int? pageSize, IMongoDatabase database, CancellationToken ct)
    {
        var f = Builders<ChecklistEntity>.Filter;
        var filter = Live<ChecklistEntity>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = Contains(search);
            filter &= f.Regex(x => x.TemplateName, text) | f.Regex(x => x.ChecklistCode, text) | f.Regex(x => x.InspectionTypeName, text) | f.Regex(x => x.Owner, text);
        }

        if (Given(category))
        {
            var typeNames = await Collection<InspectionTypeEntity>(database, InspectionTypeRepository.CollectionName)
                .Find(Live<InspectionTypeEntity>() & Equal<InspectionTypeEntity>("category", category!)).Project(t => t.InspectionTypeName).ToListAsync(ct);
            filter &= Equal<ChecklistEntity>("asset_category", category!) | f.In(x => x.InspectionTypeName, typeNames);
        }

        if (Given(status))
        {
            filter &= Equal<ChecklistEntity>("status", status!.Trim().Equals("Active", StringComparison.OrdinalIgnoreCase) ? ChecklistStatuses.Published : status);
        }

        if (Given(inspectionType)) filter &= Equal<ChecklistEntity>("inspection_type_name", inspectionType!) | Equal<ChecklistEntity>("inspection_type_id", inspectionType!);
        if (Given(module)) filter &= Equal<ChecklistEntity>("modules", module!);

        return Results.Ok(await PageAsync(Collection<ChecklistEntity>(database, ChecklistRepository.CollectionName), filter,
            Builders<ChecklistEntity>.Sort.Ascending(x => x.ChecklistCode), page, pageSize, ChecklistResponse.FromEntity, ct));
    }

    /// <summary>Total, Active (published), Draft, Archived; Templates counts every checklist that isn't archived (each is a reusable template).</summary>
    private static async Task<IResult> ChecklistSummaryAsync(IMongoDatabase database, CancellationToken ct)
    {
        var statuses = await Collection<ChecklistEntity>(database, ChecklistRepository.CollectionName).Find(Live<ChecklistEntity>()).Project(c => c.Status).ToListAsync(ct);
        long Count(string status) => statuses.Count(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase));
        var archived = Count(ChecklistStatuses.Archived);
        return Results.Ok(new ChecklistSummary(statuses.Count, Count(ChecklistStatuses.Published), statuses.Count(s => string.IsNullOrWhiteSpace(s) || s == ChecklistStatuses.Draft),
            archived, statuses.Count - archived));
    }

    private static async Task<IResult> ChecklistFormOptionsAsync(IMongoDatabase database, CancellationToken ct)
    {
        var checklists = await ChecklistsAsync(database, ct);
        var types = await TypeOptionsAsync(database, ct);
        return Results.Ok(new ChecklistFormOptions(
            types,
            Merge(InspectionScreenValues.TypeCategories, types.Select(t => t.Category)),
            Sorted(checklists.Select(c => c.AssetCategory)),
            Sorted(checklists.Select(c => c.AssetType)),
            ChecklistStatuses.Modules,
            Merge(InspectionScreenValues.ChecklistScorings, checklists.Select(c => c.Scoring)),
            Sorted(checklists.Select(c => c.Owner)),
            ChecklistStatuses.All));
    }

    /// <summary>Publishes a draft: it needs at least one section with a task. Sets the effective date to today when none is set.</summary>
    private static async Task<IResult> PublishChecklistAsync(string id, IChecklistRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(new { message = "Invalid checklist id." });
        }

        var checklist = await repository.GetByIdAsync(id, ct);
        if (checklist is null || checklist.IsDeleted)
        {
            return Results.NotFound();
        }

        if (checklist.Status == ChecklistStatuses.Published)
        {
            return Results.Conflict(new { message = $"{checklist.ChecklistCode} is already published." });
        }

        if (!checklist.Sections.Any(section => section.Tasks.Count > 0))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Sections"] = ["Add at least one section with a task before publishing"] });
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var user = currentUser.GetCurrentUser()?.UserName;
        checklist.Status = ChecklistStatuses.Published;
        checklist.IsActive = true;
        checklist.PublishedAt = now;
        checklist.PublishedBy = user;
        checklist.EffectiveDate ??= now.Date;
        checklist.UpdatedAt = now;
        checklist.UpdatedBy = user ?? checklist.UpdatedBy;
        if (!await repository.UpdateAsync(id, checklist, ct))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync("Checklist", checklist.ChecklistCode, checklist.TemplateName, EventAction.Updated, ct);
        return Results.Ok(ChecklistResponse.FromEntity(checklist));
    }
}
