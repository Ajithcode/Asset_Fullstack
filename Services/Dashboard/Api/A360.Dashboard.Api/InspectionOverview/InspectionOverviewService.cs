using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.InspectionOverview;

namespace A360.Dashboard.Api.InspectionOverview;

/// <summary>
/// Dashboard › Inspection Overview. Read-only. Which inspections a period holds: see <see cref="InspectionWindow"/>; findings
/// belong to the period they were raised in. Cancelled records are left out. A figure without data is null, never an assumed value.
/// </summary>
public sealed class InspectionOverviewService(IInspectionOverviewRepository repository, DashboardScopeLoader scopes)
{
    public const string All = "all";
    public const string Upcoming = "upcoming";
    public const string Overdue = "overdue";
    public const string FailedPending = "failed-pending";
    public const string InProgress = "in-progress";

    public static readonly string[] Views = [All, Upcoming, Overdue, FailedPending, InProgress];

    private const int WidgetRows = 5;
    private const int UpcomingDays = 7;

    private const string Passed = "Passed";
    private const string PassedWithRemarks = "Passed with remarks";
    private const string Failed = "Failed";

    private static readonly string[] ActionStatuses = ["Closed", "In Progress", "Pending", "Overdue"];

    /// <summary>What a request works on: the scope, its inspections and findings, and the chosen period.</summary>
    private sealed record Data(
        DashboardScope Scope, List<OverviewInspection> Inspections, InspectionWindow Window, List<OverviewFinding> Findings, DashboardPeriod Period, DateTime Now)
    {
        private readonly ILookup<string, OverviewFinding> _byInspection =
            Findings.Where(f => f.InspectionCode is not null).ToLookup(f => f.InspectionCode!, StringComparer.OrdinalIgnoreCase);

        public IEnumerable<OverviewFinding> FindingsOf(OverviewInspection inspection) => inspection.Code is null ? [] : _byInspection[inspection.Code];
    }

    public async Task<(InspectionOverviewResponse? Overview, Dictionary<string, string[]>? Errors)> GetAsync(string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, withHistory: true, ct);
        if (data is null) return (null, errors);

        var (period, now, window) = (data.Period, data.Now, data.Window);
        var before = new InspectionWindow(data.Inspections, period.Previous.From, period.Previous.To, now);
        var items = window.Items;
        var total = items.Count;
        InspectionKpi Card(string status, bool higherIsBetter = true)
        {
            var count = items.Count(i => i.Status == status);
            return new InspectionKpi(count, "inspections", Percent(count, total), HigherIsBetter: higherIsBetter);
        }

        var complianceChange = Points(window.Compliance, before.Compliance);
        var raised = data.Findings.Where(f => period.Contains(f.CreatedAt)).ToList();

        return (new InspectionOverviewResponse(
            period.From,
            period.To,
            now,
            new InspectionCards(
                new InspectionKpi(total, "inspections", null, before.Items.Count == 0 ? null : Math.Round(100d * (total - before.Items.Count) / before.Items.Count, 1), "%"),
                Card(InspectionWindow.Completed),
                Card(InspectionWindow.InProgress),
                Card(InspectionWindow.Scheduled),
                Card(InspectionWindow.Overdue, higherIsBetter: false),
                new InspectionKpi(window.Compliance, "%", null, complianceChange, "pts")),
            Breakdown(items.Select(i => TypeOf(i.Inspection))),
            new InspectionComplianceTrend(window.Compliance, complianceChange, period.Intervals()
                .Select(i => new InspectionTrendPoint(i.Label, i.To, new InspectionWindow(data.Inspections, i.To.AddDays(-period.Days), i.To, now).Compliance))
                .ToList()),
            Breakdown(items.Where(i => i.IsCompleted).Select(i => ResultOf(data, i.Inspection)), [Passed, PassedWithRemarks, Failed]),
            Breakdown(raised.Select(f => FindingRules.SeverityOf(f.Severity)), [FindingRules.Minor, FindingRules.Major, FindingRules.Critical]),
            Breakdown(raised.Select(f => ActionStatusOf(f, now)), ActionStatuses),
            Breakdown(items.Select(i => data.Scope.FindAsset(i.Inspection.AssetCode)?.Category ?? "Uncategorized")),
            new InspectionScheduleStatus(
                window.Adherence, Points(window.Adherence, before.Adherence),
                total - window.Missed, Percent(total - window.Missed, total), window.Missed, Percent(window.Missed, total)),
            Pick(data, Upcoming).Take(WidgetRows).Select(i => Row(data, i)).ToList(),
            Alerts(data)), null);
    }

    /// <summary>The inspections of one view, by due date; "all" is every inspection of the period.</summary>
    public async Task<(List<InspectionRow>? Rows, Dictionary<string, string[]>? Errors)> GetInspectionsAsync(
        string? clientId, DashboardFilterQuery query, string view, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, withHistory: false, ct);
        return data is null ? (null, errors) : (Pick(data, view).Select(i => Row(data, i)).ToList(), null);
    }

    private async Task<(Data? Data, Dictionary<string, string[]>? Errors)> LoadAsync(string? clientId, DashboardFilterQuery query, bool withHistory, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);

        var scopeTask = scopes.LoadAsync(clientId, query, ct);
        // The first trend point looks back one period from its own date, which is never before the previous period.
        var inspectionsTask = repository.GetInspectionsAsync(clientId, withHistory ? period.Previous.From : period.From, ct);
        await Task.WhenAll(scopeTask, inspectionsTask);

        var (scope, _, errors) = scopeTask.Result;
        if (errors is not null) return (null, errors);

        var inspections = inspectionsTask.Result.Where(i => scope.Covers(i.AssetCode, i.SiteName, i.Location)).ToList();
        var window = new InspectionWindow(inspections, period.From, period.To, now);

        // A completed inspection's result depends on its findings, whenever they were raised.
        var codes = window.Items.Where(i => i.IsCompleted).Select(i => i.Inspection.Code).OfType<string>().Distinct().ToList();
        var siteOfInspection = inspections.Where(i => i.Code is not null).GroupBy(i => i.Code!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SiteName, StringComparer.OrdinalIgnoreCase);
        var findings = (await repository.GetFindingsAsync(clientId, period.From, codes, ct))
            .Where(f => scope.Covers(f.AssetCode, f.SiteName, f.Location, f.InspectionCode is null ? null : siteOfInspection.GetValueOrDefault(f.InspectionCode)))
            .ToList();

        return (new Data(scope, inspections, window, findings, period, now), null);
    }

    // ------------------------------------------------------------------ inspections

    /// <summary>Upcoming is as of now, whatever the period; the other views list the period's inspections with the status the cards count.</summary>
    private static IEnumerable<InspectionWindow.Item> Pick(Data data, string view)
    {
        var today = data.Now.Date;
        var items = data.Window.Items;

        return (view switch
            {
                Upcoming => data.Inspections
                    .Where(i => InspectionWindow.DueOf(i) is { } due && due >= today && due < today.AddDays(UpcomingDays))
                    .Select(i => new InspectionWindow.Item(i, InspectionWindow.StatusAt(i, data.Now, data.Now)))
                    .Where(i => i.Status is InspectionWindow.Scheduled or InspectionWindow.InProgress),
                Overdue => items.Where(i => i.Status == InspectionWindow.Overdue),
                InProgress => items.Where(i => i.Status == InspectionWindow.InProgress),
                FailedPending => items.Where(i => i.IsCompleted && i.Inspection.Failed && !IsCorrected(data, i.Inspection)),
                _ => items
            })
            .OrderBy(i => InspectionWindow.DueOf(i.Inspection) ?? DateTime.MaxValue).ThenBy(i => i.Inspection.Code, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A failed inspection is dealt with once it has findings and all of them are closed.</summary>
    private static bool IsCorrected(Data data, OverviewInspection inspection)
    {
        var findings = data.FindingsOf(inspection).ToList();
        return findings.Count > 0 && findings.All(f => FindingRules.IsClosed(f.Status));
    }

    private static string ResultOf(Data data, OverviewInspection inspection) =>
        inspection.Failed ? Failed : inspection.FindingsCount > 0 || data.FindingsOf(inspection).Any() ? PassedWithRemarks : Passed;

    /// <summary>"Safety Inspection" is shown as "Safety".</summary>
    private static string TypeOf(OverviewInspection inspection)
    {
        const string suffix = " Inspection";
        var name = inspection.TypeName ?? inspection.TypeShort ?? "Other";
        return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length].TrimEnd() : name;
    }

    private static InspectionRow Row(Data data, InspectionWindow.Item item)
    {
        var i = item.Inspection;
        var asset = data.Scope.FindAsset(i.AssetCode);
        return new InspectionRow(
            i.Id, i.Code, i.Title, asset?.RegistrationId ?? i.AssetCode, asset?.Tag, asset?.Name ?? i.AssetName, i.Location,
            data.Scope.SiteOf(i.AssetCode, i.SiteName, i.Location)?.Name ?? i.SiteName, TypeOf(i), InspectionWindow.DueOf(i), i.Priority, item.Status,
            item.IsCompleted ? ResultOf(data, i) : null, i.AssignedTo, i.CompletedAt);
    }

    // ------------------------------------------------------------------ findings

    /// <summary>Work done but awaiting verification is still in progress; past its due date a finding is overdue whatever its step.</summary>
    private static string ActionStatusOf(OverviewFinding finding, DateTime now)
    {
        if (FindingRules.IsClosed(finding.Status)) return "Closed";
        if (string.Equals(finding.Status, "Overdue", StringComparison.OrdinalIgnoreCase) || finding.DueDate?.Date < now.Date) return "Overdue";
        return FindingRules.IsInProgress(finding.Status) || FindingRules.IsPendingVerification(finding.Status) ? "In Progress" : "Pending";
    }

    // ------------------------------------------------------------------ alerts

    /// <summary>Only those with something to act on.</summary>
    private static List<InspectionAlert> Alerts(Data data)
    {
        InspectionAlert Alert(string view, string severity, string one, string many)
        {
            var count = Pick(data, view).Count();
            return new InspectionAlert(view, severity, count, $"{count} {(count == 1 ? one : many)}");
        }

        return new List<InspectionAlert>
        {
            Alert(Overdue, "Critical", "overdue inspection requires immediate attention", "overdue inspections require immediate attention"),
            Alert(FailedPending, "Warning", "failed inspection pending corrective action", "failed inspections pending corrective action"),
            Alert(InProgress, "Info", "inspection in progress", "inspections in progress"),
            Alert(Upcoming, "Info", $"inspection scheduled in next {UpcomingDays} days", $"inspections scheduled in next {UpcomingDays} days")
        }.Where(a => a.Count > 0).ToList();
    }

    // ------------------------------------------------------------------ maths

    /// <summary>Counts per name: the fixed ones first and always, then the others by count.</summary>
    private static InspectionBreakdown Breakdown(IEnumerable<string> names, params string[] always)
    {
        var groups = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var total = groups.Values.Sum();
        return new InspectionBreakdown(total, always
            .Concat(groups.Keys.Except(always, StringComparer.OrdinalIgnoreCase).OrderByDescending(n => groups[n]).ThenBy(n => n, StringComparer.OrdinalIgnoreCase))
            .Select(n => new InspectionSlice(n.ToLowerInvariant().Replace(' ', '-'), n, groups.GetValueOrDefault(n), Percent(groups.GetValueOrDefault(n), total)))
            .ToList());
    }

    private static double Percent(int part, int total) => total == 0 ? 0 : Math.Round(100d * part / total, 1);

    private static double? Points(double? current, double? before) => current is null || before is null ? null : Math.Round(current.Value - before.Value, 1);
}
