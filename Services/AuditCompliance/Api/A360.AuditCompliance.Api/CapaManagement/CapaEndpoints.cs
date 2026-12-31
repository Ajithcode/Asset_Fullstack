using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.PermitManagement;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.CapaManagement;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Repository.Activity;

namespace A360.AuditCompliance.Api.CapaManagement;

/// <param name="Step">The step meant, so that a second click doesn't finish the one after it; the next one when left out.</param>
public sealed record CompleteStepRequest(string? Step);

public sealed record CapaTaskRequest(string? Label);

/// <param name="Effectiveness">Effective, Not Effective or Pending.</param>
public sealed record EffectivenessRequest(string? Effectiveness, string? Note);

public sealed record EffectivenessReview(string? Id, string? Effectiveness, string? Note);

public sealed record EffectivenessReviewsRequest(List<EffectivenessReview?>? Reviews);

/// <param name="ReminderDays">How many days before the due date the reminder goes out (0 to 90).</param>
public sealed record CapaSettingsRequest(int? ReminderDays);

/// <param name="From">Raised on or after this day.</param>
/// <param name="To">Raised on or before this day.</param>
public sealed record CapaFilter(string? Search, string? Source, string? Category, string? Status, string? Priority, string? Effectiveness, string? Owner, string? Site, string? From, string? To);

/// <summary>What differs between corrective and preventive actions.</summary>
public sealed record CapaType<T>(
    string Route, string Label, string[] Statuses, string[] Sources, string[] Categories, string[] Steps, string[] Owners, string NumberPrefix,
    Func<T, ComplianceClock, object> Show, Func<T, string?[]> SearchIn, Func<ComplianceSettings, int> ReminderDays, Action<ComplianceSettings, int> SetReminderDays)
    where T : CapaRecord;

/// <summary>Everything that works the same for corrective and preventive actions.</summary>
internal static class CapaEndpoints
{
    public static readonly string[] Priorities = ["High", "Medium", "Low"];
    public static readonly string[] Results = ["Effective", "Not Effective", "Pending"];
    public const int MaxTasks = 100;

    /// <summary>The pictures the screens can draw.</summary>
    public static readonly string[] Kinds =
    [
        "extinguisher", "gauge", "ppe", "leak", "gear", "permit", "shield", "leaf", "sensor", "sop", "access", "spill", "generator", "ahu", "lift", "forklift", "pump", "electrical"
    ];

    public static void MapCapa<T>(this RouteGroupBuilder group, CapaType<T> type) where T : CapaRecord
    {
        group.MapGet("", async ([AsParameters] CapaFilter filter, int? page, int? pageSize, ComplianceStore<T> store, CancellationToken token) =>
            ComplianceText.Rows(await FilterAsync(type, filter, store, token), page, pageSize, r => type.Show(r, store.Clock)));
        group.MapGet("/summary", async ([AsParameters] CapaFilter filter, ComplianceStore<T> store, CancellationToken token) => Summary(type, await FilterAsync(type, filter, store, token), store.Clock.Today));
        group.MapGet("/options", async (ComplianceStore<T> store, CancellationToken token) => new
        {
            type.Statuses, type.Sources, type.Categories, Priorities, type.Steps, EffectivenessResults = Results, Kinds, Teams = type.Owners, Owners = await store.Register.UsersAsync(token), Places = await store.Register.PlacesAsync(token)
        });
        group.MapGet("/settings", async (ComplianceStore<T> store, CancellationToken token) => Settings(type, await store.SettingsAsync(token)));
        group.MapPut("/settings", async (CapaSettingsRequest request, ComplianceStore<T> store, CancellationToken token) => Settings(type, await store.SaveSettingsAsync((settings, form) =>
        {
            if (request.ReminderDays is < 0 or > 90) form.Error("ReminderDays", "Reminder days must be 0 to 90");
            else if (request.ReminderDays is { } days) type.SetReminderDays(settings, days);
        }, token)));
        group.MapPut("/effectiveness", ReviewManyAsync<T>);
        group.MapGet("/{key}", async (string key, ComplianceStore<T> store, CancellationToken token) => Detail(type, await store.GetAsync(key, token), store));
        group.MapPut("/{key}/status", async (string key, StatusRequest request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var form = new Form();
            var status = form.Pick(request.Status, "Status", "Status", type.Statuses);
            form.Check();
            var record = await store.ForChangeAsync(key, token);
            if (record.StatusOn(store.Clock.Today) == status) throw AuditProblem.Conflict($"{record.Code} is {status.ToLowerInvariant()} already.");
            ChangeStatus(record, status, store.Clock.Today);
            await store.SaveAsync(record, $"Status set to {status}", token);
            return Detail(type, record, store);
        });
        group.MapPut("/{key}/complete-step", async (string key, CompleteStepRequest? request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var record = await store.ForChangeAsync(key, token);
            if (record.StepsDone >= record.StepNames.Count) throw AuditProblem.Conflict($"{record.Code} is closed already.");
            var step = record.StepNames[record.StepsDone];
            if (AuditText.Clean(request?.Step) is { } wanted && !AuditText.Same(wanted, step)) throw AuditProblem.Conflict($"The next step of {record.Code} is {step}.");
            record.CompleteStep(store.Clock.Today);
            await store.SaveAsync(record, record.Status == CapaStatus.Closed ? "Status set to Closed" : $"{step} step completed", token);
            return Detail(type, record, store);
        });
        group.MapPost("/{key}/actions", async (string key, CapaTaskRequest request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var form = new Form();
            var label = form.Need(request.Label, "Label", "Action");
            form.Check();
            var record = await store.ForChangeAsync(key, token);
            if (record.Actions.Count >= MaxTasks) throw AuditProblem.Conflict($"An action plan can have at most {MaxTasks} actions.");
            record.Actions.Add(new CapaTask { Label = label });
            await store.SaveAsync(record, $"Action \"{label}\" added", token);
            return Detail(type, record, store);
        });
        group.MapPut("/{key}/actions/{index:int}", async (string key, int index, TickRequest request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var done = request.Done ?? throw AuditProblem.Invalid("Done", "Send done as true or false");
            var record = await store.ForChangeAsync(key, token);
            if (index < 0 || index >= record.Actions.Count) throw AuditProblem.NotFound("There is no such action in the plan.");
            record.Actions[index].Done = done;
            await store.SaveAsync(record, $"Action \"{record.Actions[index].Label}\" {(done ? "done" : "reopened")}", token);
            return Detail(type, record, store);
        });
        group.MapPut("/{key}/effectiveness", async (string key, EffectivenessRequest request, ComplianceStore<T> store, CancellationToken token) =>
            Detail(type, await ReviewAsync(key, request.Effectiveness, request.Note, store, token), store));
        group.MapDelete<T>();
        group.MapDocuments<T>();
    }

    public static object Detail<T>(CapaType<T> type, T record, ComplianceStore<T> store) where T : CapaRecord => new
    {
        Action = type.Show(record, store.Clock), Evidence = store.FilesOf(record), History = store.HistoryOf(record).Reverse() // oldest first, as the screens list it
    };

    public static object Tasks(CapaRecord record) => record.Actions.Select(a => new { a.Label, a.Done });

    public static async Task<List<T>> FilterAsync<T>(CapaType<T> type, CapaFilter filter, ComplianceStore<T> store, CancellationToken cancellationToken) where T : CapaRecord
    {
        var form = new Form();
        var from = form.Day(filter.From, "from");
        var to = form.Day(filter.To, "to");
        form.Check();
        var today = store.Clock.Today;
        return [.. (await store.ListAsync(cancellationToken)).Where(r => ComplianceText.Is(filter.Source, r.Source) && ComplianceText.Is(filter.Category, r.Category) && ComplianceText.Is(filter.Status, r.StatusOn(today))
            && ComplianceText.Is(filter.Priority, r.Priority) && ComplianceText.Is(filter.Effectiveness, r.Effectiveness) && ComplianceText.Is(filter.Owner, r.Owner)
            && (ComplianceText.Is(filter.Site, r.SiteName) || AuditText.Same(r.SiteId, filter.Site) || AuditText.Same(filter.Site, ComplianceText.AllSites))
            && (from is null || r.StartedOn >= from) && (to is null || r.StartedOn <= to) && ComplianceText.Has(filter.Search, type.SearchIn(r)))];
    }

    // ---- figures

    /// <summary>The figures above the list and the breakdowns, risk, effectiveness and report tabs.</summary>
    private static object Summary<T>(CapaType<T> type, List<T> rows, DateTime today) where T : CapaRecord
    {
        var statuses = rows.ConvertAll(r => r.StatusOn(today));
        object Share(int count) => new { Count = count, Share = ComplianceText.Share(count, rows.Count) };
        object Of(string status) => Share(statuses.Count(s => s == status));
        var closed = rows.Where(r => r.Status == CapaStatus.Closed).ToList();
        var effective = closed.Count(r => r.Effectiveness == Results[0]);
        return new
        {
            Total = rows.Count, Closed = Of(CapaStatus.Closed), InProgress = Of(CapaStatus.InProgress), Overdue = Of(CapaStatus.Overdue),
            DueNext30Days = Share(rows.Where((r, i) => statuses[i] is not (CapaStatus.Closed or CapaStatus.Overdue) && r.Due <= today.AddDays(30)).Count()),
            ByStatus = type.Statuses.Select(s => new { Name = s, Value = statuses.Count(x => x == s) }), BySource = Breakdown(rows, r => r.Source), ByCategory = Breakdown(rows, r => r.Category),
            Effectiveness = new
            {
                Closed = closed.Count, Rate = closed.Count == 0 ? (double?)null : ComplianceText.Share(effective, closed.Count), Results = Results.Select(e => new { Name = e, Value = closed.Count(r => r.Effectiveness == e) })
            },
            RiskMatrix = type.Categories.Select(c => new { Name = c, Cells = Priorities.Select(p => rows.Count(r => r.Category == c && r.Priority == p && r.Status != CapaStatus.Closed)) })
        };
    }

    public sealed record BreakdownRow(string Name, int Total, int Closed, int Open, int Pct);

    /// <summary>Largest first; the percentage is of the largest, for the bars.</summary>
    public static List<BreakdownRow> Breakdown<T>(IEnumerable<T> rows, Func<T, string> by) where T : CapaRecord
    {
        var groups = rows.GroupBy(by).Select(g => (g.Key, Total: g.Count(), Closed: g.Count(r => r.Status == CapaStatus.Closed))).OrderByDescending(g => g.Total).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        return groups.ConvertAll(g => new BreakdownRow(g.Key, g.Total, g.Closed, g.Total - g.Closed, (int)Math.Round(100.0 * g.Total / groups[0].Total, MidpointRounding.AwayFromZero)));
    }

    private static object Settings<T>(CapaType<T> type, ComplianceSettings settings) where T : CapaRecord => new { Numbering = type.NumberPrefix + "{year}-####", ReminderDays = type.ReminderDays(settings) };

    // ---- changes

    /// <summary>Past its due date an action stays overdue until it is closed or gets a later date, so saying otherwise is refused.</summary>
    private static void ChangeStatus(CapaRecord record, string status, DateTime today)
    {
        if (status is not (CapaStatus.Closed or CapaStatus.Overdue) && record.Status != CapaStatus.Closed && record.Due < today)
            throw AuditProblem.Conflict($"{record.Code} was due on {AuditText.Day(record.Due)}. Give it a later due date first.");
        record.SetStatus(status, today);
    }

    /// <summary>The status of an edit form: it was filled with the one shown, so only another one is a change.</summary>
    public static void ApplyFormStatus<T>(T record, string? status, string shownBefore, ComplianceStore<T> store) where T : CapaRecord
    {
        if (status is null || status == shownBefore) return;
        ChangeStatus(record, status, store.Clock.Today);
        store.Note(record, $"Status set to {status}");
    }

    /// <summary>The fields both forms have, except the description. A field left out keeps its value in a change and gets the form's default in a new one.</summary>
    /// <returns>The status asked for, if any.</returns>
    public static string? ApplyCommon<T>(CapaType<T> type, Form form, T r, string? title, string? source, string? category, string? priority, string? due, string? owner, string? location, string? kind, string? status)
        where T : CapaRecord
    {
        static string Or(string current, string otherwise) => current.Length > 0 ? current : otherwise;
        r.Name = form.Need(title, "Title", "Title");
        r.Source = form.Pick(source, "Source", "Source", type.Sources, Or(r.Source, type.Sources[0]));
        r.Category = form.Pick(category, "Category", "Category", type.Categories, Or(r.Category, type.Categories[0]));
        r.Priority = form.Pick(priority, "Priority", "Priority", Priorities);
        r.Owner = form.Text(owner, "Owner", "Owner", 200) ?? Or(r.Owner, type.Owners[0]);
        r.Location = form.Text(location, "Location", "Location", 300);
        if (AuditText.Clean(kind) is not null) r.Kind = form.Pick(kind, "Kind", "Kind", Kinds);
        var day = form.NeedDay(due, "Due", "Due date");
        if (day != r.Due) r.MarkedOverdue = false; // said about the old date
        r.Due = day;
        return AuditText.Clean(status) is null ? null : form.Pick(status, "Status", "Status", type.Statuses);
    }

    /// <summary>Puts it at the site of its location; the asset may be written as "AST-0033 (Fire Extinguisher)".</summary>
    public static Task PlaceAsync<T>(T record, ComplianceStore<T> store, CancellationToken cancellationToken) where T : CapaRecord =>
        store.PlaceAsync(record, record.Location, "Location", record.Asset?.Split(" (")[0], cancellationToken);

    public static async Task AddAsync<T>(CapaType<T> type, T record, ComplianceStore<T> store, CancellationToken cancellationToken) where T : CapaRecord
    {
        var year = store.Clock.Today.Year;
        var number = await store.NumberAsync($"capa-{type.Route}-{year}", $"{type.NumberPrefix}{year}-", 4, cancellationToken);
        await store.AddAsync(record, number, $"{number} raised from {record.Source}", cancellationToken);
    }

    private static async Task<T> ReviewAsync<T>(string key, string? result, string? note, ComplianceStore<T> store, CancellationToken cancellationToken) where T : CapaRecord
    {
        var form = new Form();
        var effectiveness = form.Pick(result, "Effectiveness", "Result", Results);
        var notes = form.Text(note, "Note", "Review notes", AuditText.MaxNotes);
        form.Check();
        var record = await store.ForChangeAsync(key, cancellationToken);
        record.Effectiveness = effectiveness;
        await store.SaveAsync(record, $"Effectiveness reviewed: {effectiveness}{(notes is null ? "" : $" – {notes}")}", cancellationToken);
        return record;
    }

    /// <summary>"Submit Reviews": the results of several actions together. One that can't be saved doesn't stop the rest.</summary>
    private static async Task<object> ReviewManyAsync<T>(EffectivenessReviewsRequest request, ComplianceStore<T> store, CancellationToken cancellationToken) where T : CapaRecord
    {
        var reviews = (request.Reviews ?? []).OfType<EffectivenessReview>().Where(r => AuditText.Clean(r.Id) is not null).ToList();
        if (reviews.Count == 0) throw AuditProblem.Invalid("Reviews", "No review changes to submit");
        if (reviews.Count > 1000) throw AuditProblem.Invalid("Reviews", "At most 1000 reviews at a time");
        var (done, failed) = (0, new List<object>());
        foreach (var review in reviews)
        {
            try
            {
                await ReviewAsync(review.Id!, review.Effectiveness, review.Note, store, cancellationToken);
                done++;
            }
            catch (AuditProblem problem)
            {
                failed.Add(new { review.Id, problem.Message });
            }
        }

        return new { Done = done, Failed = failed };
    }
}
