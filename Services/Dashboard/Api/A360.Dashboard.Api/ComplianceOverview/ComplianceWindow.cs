using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.ComplianceOverview;

namespace A360.Dashboard.Api.ComplianceOverview;

/// <summary>
/// The items that count in [from, to), with the state they had when it closed (now, for a window still running): everything
/// assessed in it, plus everything overdue at its end however old. An assessment is a non-compliance while it has an open
/// finding, or when it failed and no finding was raised; it becomes compliant once all its findings are closed. An item is
/// overdue from the day after its due date.
/// </summary>
public sealed class ComplianceWindow
{
    public const string Compliant = "Compliant";
    public const string Minor = "Minor";
    public const string Major = "Major";
    public const string Overdue = "Overdue";
    public const string Due = "Due";

    /// <param name="Issue">The worst open finding of a non-compliance, when it has one.</param>
    public sealed record Entry(ComplianceItem Item, string State, ComplianceIssue? Issue = null)
    {
        public bool IsNonCompliance => State is Minor or Major;
    }

    public ComplianceWindow(IEnumerable<ComplianceItem> items, DateTime from, DateTime to, DateTime now)
    {
        var at = to < now ? to : now;
        Entries = items.Select(i => At(i, at, now)).OfType<Entry>()
            .Where(e => e.State == Overdue || (e.State != Due && e.Item.DoneAt >= from && e.Item.DoneAt < to)).ToList();
    }

    public List<Entry> Entries { get; }

    public int Count(string state) => Entries.Count(e => e.State == state);

    public double? Compliance => ComplianceOf(Entries);

    public static double? ComplianceOf(IReadOnlyCollection<Entry> entries) =>
        entries.Count == 0 ? null : Math.Round(100d * entries.Count(e => e.State == Compliant) / entries.Count, 1);

    /// <summary>The item's state at a moment; null when there is nothing to count: not raised yet, a met follow-up, or no due date.</summary>
    public static Entry? At(ComplianceItem item, DateTime at, DateTime now)
    {
        if (item.DoneAt is { } done && (done < at || at >= now)) return item.IsAssessment ? Assess(item, at) : null;
        if (item.RaisedAt > at) return null;
        if (item.DueAt?.Date.AddDays(1) <= at || (item.MarkedOverdue && at >= now)) return new Entry(item, Overdue);
        return item.DueAt is null ? null : new Entry(item, Due);
    }

    private static Entry Assess(ComplianceItem item, DateTime at)
    {
        var raised = item.Issues.Where(i => i.RaisedAt is null || i.RaisedAt <= at).ToList();
        var open = raised.Where(i => !FindingRules.IsClosed(i.Status) || i.ClosedAt > at).ToList();
        if (open.Count > 0)
        {
            var worst = open.FirstOrDefault(i => FindingRules.SeverityOf(i.Severity) == FindingRules.Critical)
                ?? open.FirstOrDefault(i => FindingRules.SeverityOf(i.Severity) == FindingRules.Major);
            return worst is null ? new Entry(item, Minor, open[0]) : new Entry(item, Major, worst);
        }

        return new Entry(item, item.FailedSeverity is null || raised.Count > 0 ? Compliant : item.FailedSeverity == Minor ? Minor : Major);
    }
}
