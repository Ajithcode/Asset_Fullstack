using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.InspectionOverview;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.InspectionOverview;
using A360.Dashboard.Repository.Mobile;
using A360.Dashboard.Repository.MyTasks;

namespace A360.Dashboard.Api.MyTasks;

/// <summary>
/// Dashboard › My Tasks / Approvals: the signed-in person's work orders, inspections and workflow tasks, and the requests
/// waiting for their decision. Read-only: a decision goes to the service that owns the request. Only work given to the person,
/// or to a role they hold, is shown, also for administrators.
/// </summary>
public sealed class MyTasksService(
    IMyTasksRepository repository, IInspectionOverviewRepository inspections, IMobileDashboardRepository people, DashboardScopeLoader scopes)
{
    public const string Overdue = "Overdue";
    public const string InProgress = "In Progress";
    public const string Open = "Open";

    private const string Completed = "Completed";
    private const string Maintenance = "Maintenance";
    private const string Inspection = "Inspection";
    private const string OtherModule = "Workflow";
    private const int WidgetRows = 12;
    private const int NextDays = 3;

    private sealed record Data(DashboardPeriod Period, DateTime Now, List<MyTaskRow> Open, int Completed, List<MyApprovalRow> Approvals);

    public async Task<MyTasksFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct)
    {
        var filters = await scopes.GetFiltersAsync(clientId, ct);
        return new MyTasksFiltersResponse(filters.Organizations, filters.Sites, MyTasksQuery.Periods, MyTasksQuery.DefaultPeriod);
    }

    public async Task<(MyTasksResponse? Dashboard, Dictionary<string, string[]>? Errors)> GetAsync(MyTasksCaller caller, MyTasksQuery query, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(caller, query, ct);
        if (data is null) return (null, errors);

        var today = data.Now.Date;
        int Due(int fromDay, int toDay) => data.Open.Count(t => t.Due >= today.AddDays(fromDay) && t.Due < today.AddDays(toDay + 1));
        int In(string state) => data.Open.Count(t => t.State == state);
        var all = data.Open.Count + data.Completed;
        MyTasksSlice Slice(string name, int count, int total) => new(name, count, Ratio(count, total) ?? 0);

        return (new MyTasksResponse(
            data.Period.From,
            data.Period.To,
            data.Now,
            new MyTasksCards(data.Open.Count, data.Approvals.Count, Due(0, 0), In(Overdue), data.Completed, Ratio(data.Completed, all)),
            data.Open.Take(WidgetRows).ToList(),
            data.Approvals.Take(WidgetRows).ToList(),
            [Slice(Completed, data.Completed, all), Slice(InProgress, In(InProgress), all), Slice(Open, In(Open), all), Slice(Overdue, In(Overdue), all)],
            data.Open.GroupBy(t => t.Module, StringComparer.OrdinalIgnoreCase).Select(g => Slice(g.Key, g.Count(), data.Open.Count))
                .OrderByDescending(s => s.Count).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            new MyTasksUpcoming(In(Overdue), Due(0, 0), Due(1, NextDays), data.Approvals.Count(a => a.RequestedAt < data.Now.AddHours(-24)))), null);
    }

    /// <summary>My Tasks, View All: open ones by due date, undated last.</summary>
    public async Task<(List<MyTaskRow>? Rows, Dictionary<string, string[]>? Errors)> GetTasksAsync(
        MyTasksCaller caller, MyTasksQuery query, string? module, string? state, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(caller, query, ct);
        return (data?.Open.Where(t => (module is null || Same(t.Module, module)) && (state is null || Same(t.State, state))).ToList(), errors);
    }

    /// <summary>My Approvals, View All: the longest waiting first.</summary>
    public async Task<(List<MyApprovalRow>? Rows, Dictionary<string, string[]>? Errors)> GetApprovalsAsync(MyTasksCaller caller, MyTasksQuery query, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(caller, query, ct);
        return (data?.Approvals, errors);
    }

    private async Task<(Data? Data, Dictionary<string, string[]>? Errors)> LoadAsync(MyTasksCaller caller, MyTasksQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var filter = query.Filter(now);
        var period = filter.Period(now);
        var namesTask = people.GetUserAssigneeNamesAsync(caller.UserId, caller.UserName, ct);
        var (scope, _, errors) = await scopes.LoadAsync(caller.ClientId, filter, ct);
        if (errors is not null) return (null, errors);

        var person = new TaskPerson(
            caller.ClientId, Distinct([caller.UserId, caller.Id]), Distinct([.. await namesTask, caller.Email]), Distinct(caller.Roles).Select(r => r.ToLowerInvariant()).ToList());
        var ordersTask = repository.GetWorkOrdersAsync(person, period.From, ct);
        var inspectionsTask = inspections.GetInspectionsAsync(caller.ClientId, period.From, ct);
        var workflowTask = repository.GetWorkflowTasksAsync(person, period.From, ct);
        var approvalsTask = repository.GetApprovalsAsync(person, ct);
        await Task.WhenAll(ordersTask, inspectionsTask, workflowTask, approvalsTask);

        var open = new List<MyTaskRow>();
        var completed = 0;

        void Add(bool done, DateTime? doneAt, MyTaskRow row)
        {
            if (!done) open.Add(row);
            else if (period.Contains(doneAt)) completed++;
        }

        // A task is overdue from the day after its due date.
        string State(DateTime? due, string? status) => due < now.Date ? Overdue : IsInProgress(status) ? InProgress : Open;

        foreach (var o in ordersTask.Result.Where(o => scope.Covers(o.AssetId, o.Site)))
        {
            var asset = scope.FindAsset(o.AssetId);
            Add(WorkOrderRules.IsCompleted(o.Status), o.CompletedAt, new MyTaskRow(
                "work-order", o.Id, o.Number, o.Title ?? $"{o.WorkType ?? "Maintenance"} work order", asset?.Name ?? o.AssetName, asset?.Tag ?? o.AssetId, Maintenance,
                o.Priority, o.Due, o.Status, State(o.Due, o.Status), $"/api/work-orders/{o.Id}"));
        }

        foreach (var i in inspectionsTask.Result.Where(i => person.IsNamed(i.AssignedTo) && scope.Covers(i.AssetCode, i.SiteName, i.Location)))
        {
            var asset = scope.FindAsset(i.AssetCode);
            var due = InspectionWindow.DueOf(i);
            Add(InspectionWindow.StatusAt(i, now, now) == InspectionWindow.Completed, i.CompletedAt, new MyTaskRow(
                "inspection", i.Id, i.Code, i.Title ?? i.TypeName ?? "Inspection", asset?.Name ?? i.AssetName, asset?.Tag ?? i.AssetCode, Inspection,
                i.Priority, due, i.Status, State(due, i.Status), $"/api/inspections/{i.Id}"));
        }

        // Workflow tasks name no asset or site, so they cannot be placed when one is chosen.
        foreach (var t in workflowTask.Result.Where(_ => scope.IsEverything))
        {
            Add(Same(t.Status, Completed), t.CompletedAt, new MyTaskRow(
                "workflow-task", t.Id, t.Number, t.Title, null, null, t.Module ?? OtherModule, t.Priority, t.Due, t.Status, State(t.Due, t.Status), t.Link));
        }

        return (new Data(
            period, now,
            open.OrderBy(t => t.Due ?? DateTime.MaxValue).ThenBy(t => t.Number, StringComparer.OrdinalIgnoreCase).ToList(),
            completed,
            approvalsTask.Result.Where(a => a.AssetKeys.Count == 0 ? scope.IsEverything : a.AssetKeys.Any(key => scope.Covers(key)))
                .OrderBy(a => a.RequestedAt ?? DateTime.MaxValue).ThenBy(a => a.Number, StringComparer.OrdinalIgnoreCase)
                .Select(a => Row(a, scope, now)).ToList()), null);
    }

    private static MyApprovalRow Row(PersonalApproval a, DashboardScope scope, DateTime now)
    {
        var asset = scope.FindAsset(a.AssetKeys.FirstOrDefault());
        return new MyApprovalRow(
            a.Source, a.Id, a.Number, a.Type, a.Title, asset?.Name, asset?.Tag ?? a.AssetKeys.FirstOrDefault(), a.AssetKeys.Count, a.Module ?? OtherModule, a.RequestedBy,
            a.RequestedAt, a.RequestedAt is { } at ? Math.Max(0, (int)(now - at).TotalHours) : null, a.Due, a.Priority, DecisionOf(a));
    }

    /// <summary>The body fields of the approve and reject calls as each service has them.</summary>
    private static MyApprovalDecision? DecisionOf(PersonalApproval a)
    {
        if (a.Path is null) return null;

        var (approve, reject, needsReason) = a.Source switch
        {
            ApprovalSources.Disposal => ("comments", "comments", false),
            ApprovalSources.StatusChange or ApprovalSources.Criticality => ("comments", "comments", true),
            ApprovalSources.Movement when !Same(a.Type, "Ownership Change") => ("remarks", "reason", true),
            _ => ("remarks", "remarks", true)
        };
        return new MyApprovalDecision($"{a.Path}/approve", $"{a.Path}/reject", approve, reject, needsReason);
    }

    private static bool IsInProgress(string? status) => Same(status?.Replace("-", "").Replace("_", "").Replace(" ", ""), "InProgress");

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static double? Ratio(int part, int total) => total == 0 ? null : Math.Round(100d * part / total, 1);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
