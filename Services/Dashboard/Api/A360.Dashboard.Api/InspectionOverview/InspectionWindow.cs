using A360.Dashboard.Repository.InspectionOverview;

namespace A360.Dashboard.Api.InspectionOverview;

/// <summary>
/// The inspections of [from, to), each with the state it had when the window closed (now, for a window still running), so an
/// earlier period is judged as it stood then and compares fairly with the current one.
/// <list type="bullet">
/// <item>completed by then: belongs to the window it was completed in;</item>
/// <item>not completed: belongs to the window it was due in, or when not due yet, the one it was created in.</item>
/// </list>
/// As in the Inspection service, an inspection is overdue from the day after its due date.
/// </summary>
public sealed class InspectionWindow
{
    public const string Completed = "Completed";
    public const string InProgress = "In Progress";
    public const string Scheduled = "Scheduled";
    public const string Overdue = "Overdue";

    public sealed record Item(OverviewInspection Inspection, string Status)
    {
        public bool IsCompleted => Status == Completed;

        /// <summary>Overdue, or completed after its due date.</summary>
        public bool Missed => Status == Overdue || (IsCompleted && Inspection.CompletedAt?.Date > DueOf(Inspection)?.Date);
    }

    public InspectionWindow(IEnumerable<OverviewInspection> inspections, DateTime from, DateTime to, DateTime now)
    {
        Items = inspections
            .Select(i => new Item(i, StatusAt(i, to < now ? to : now, now)))
            .Where(x => DateOf(x) is { } date && date >= from && date < to)
            .ToList();

        DateTime? DateOf(Item x)
        {
            var due = DueOf(x.Inspection);
            return x.IsCompleted ? DoneAt(x.Inspection) : due is null || due >= to ? x.Inspection.CreatedAt : due;
        }
    }

    public List<Item> Items { get; }

    public int CompletedCount => Items.Count(i => i.IsCompleted);

    /// <summary>Passed ÷ completed × 100; null when none was completed.</summary>
    public double? Compliance => CompletedCount == 0 ? null : Math.Round(100d * Items.Count(i => i.IsCompleted && !i.Inspection.Failed) / CompletedCount, 1);

    public int Missed => Items.Count(i => i.Missed);

    /// <summary>Not missed ÷ all × 100; null without inspections.</summary>
    public double? Adherence => Items.Count == 0 ? null : Math.Round(100d * (Items.Count - Missed) / Items.Count, 1);

    public static DateTime? DueOf(OverviewInspection inspection) => inspection.DueDate ?? inspection.ScheduledStart;

    public static string StatusAt(OverviewInspection inspection, DateTime at, DateTime now)
    {
        var current = at >= now;
        if ((inspection.CompletedAt is not null || Is(inspection.Status, Completed)) && (current || DoneAt(inspection) < at)) return Completed;
        if (DueOf(inspection)?.Date.AddDays(1) <= at || (current && Is(inspection.Status, Overdue))) return Overdue;
        return (current ? Is(inspection.Status, InProgress) : inspection.StartedAt < at) ? InProgress : Scheduled;
    }

    private static DateTime? DoneAt(OverviewInspection inspection) => inspection.CompletedAt ?? DueOf(inspection) ?? inspection.CreatedAt;

    private static bool Is(string? status, string expected) =>
        string.Equals(status?.Replace("-", " ").Replace("_", " ").Replace(" ", ""), expected.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
}
