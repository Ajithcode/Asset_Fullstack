using A360.AuditCompliance.Domain.InspectionCompliance;

namespace A360.AuditCompliance.Api.InspectionCompliance;

public static class InspectionRules
{
    public const string Compliant = "Compliant";
    public const string NonCompliant = "Non-Compliant";
    public const string Partial = "Partial";
    public const string Pending = "Pending";
    public const string Scheduled = "Scheduled";
    public const string InProgress = "In Progress";
    public const string ActionOpen = "Action Open";
    public const string Closed = "Closed";
    public const string Overdue = "Overdue";
    public const string DueSoon = "Due Soon";

    /// <summary>How far ahead "due soon" looks.</summary>
    public const int Window = 30;

    public static readonly string[] Compliances = [Compliant, NonCompliant, Partial, Pending];
    public static readonly string[] Statuses = [Scheduled, InProgress, ActionOpen, Closed];
    public static readonly string[] PlanStates = [Overdue, DueSoon, Scheduled];
    public static readonly string[] Results = [CheckResult.Pass, CheckResult.Fail, CheckResult.NotApplicable];

    private static readonly string[] Common =
    [
        "Visual condition of the asset", "Nameplate and asset tag legible", "Guards and covers in place", "Warning signage visible",
        "No leaks, smoke or unusual noise", "Housekeeping around the asset", "Access route clear", "Service record up to date"
    ];

    /// <summary>The central checklists: the common items and four of the type's own.</summary>
    public static readonly Dictionary<string, string[]> Checklists = new()
    {
        ["Safety"] = [.. Common, "Emergency stop functional", "Earthing / bonding intact", "Fire protection available", "Safety interlocks tested"],
        ["Statutory"] = [.. Common, "Statutory certificate valid", "Pressure test within date", "Inspection tag attached", "Authority approval displayed"],
        ["Preventive"] = [.. Common, "Filters / belts condition", "Lubrication done", "Vibration within limit", "Temperature within limit"],
        ["Regulatory"] = [.. Common, "Load test certificate valid", "Rescue procedure displayed", "Alarm / intercom working", "Logbook signed"],
        ["Operational"] = [.. Common, "Daily pre-use check done", "Brakes and steering tested", "Horn and lights working", "Operator licence verified"]
    };

    public static readonly string[] Types = [.. Checklists.Keys];

    /// <summary>Months between two inspections; a week is counted in days.</summary>
    private static readonly Dictionary<string, int> Months = new() { ["Weekly"] = 0, ["Monthly"] = 1, ["Quarterly"] = 3, ["Half-yearly"] = 6, ["Yearly"] = 12 };
    public static readonly string[] Frequencies = [.. Months.Keys];

    /// <summary>Nothing answered is Pending and something unanswered Partial; then any Fail makes it Non-Compliant.</summary>
    public static string ComplianceOf(ComplianceInspection i) =>
        i.Checklist.TrueForAll(c => c.Result == CheckResult.Pending) ? Pending
        : i.Checklist.Exists(c => c.Result == CheckResult.Pending) ? Partial
        : i.HasFindings ? NonCompliant : Compliant;

    /// <summary>The status a submitted checklist leads to.</summary>
    public static string StatusFor(string compliance) => compliance switch { Pending => Scheduled, Partial => InProgress, NonCompliant => ActionOpen, _ => Closed };

    public static List<InspectionCheck> NewChecklist(string type) => [.. Checklists[type].Select(item => new InspectionCheck { Item = item })];

    /// <summary>Planned and not performed yet.</summary>
    public static bool IsWaiting(ComplianceInspection i) => i.Status == Scheduled && i.Actual is null;

    public static string StateOf(DateTime due, DateTime today) => due < today ? Overdue : due <= today.AddDays(Window) ? DueSoon : Scheduled;

    /// <summary>Moves the plan on to its first date after the inspection just scheduled.</summary>
    public static void MoveOn(ComplianceInspectionPlan plan, DateTime planned)
    {
        var step = Months[plan.Frequency];
        var first = plan.NextDue;
        for (var n = 1; plan.NextDue <= planned || plan.NextDue == first; n++)
        {
            if (step == 0)
            {
                plan.NextDue = first.AddDays(7 * n);
                continue;
            }

            var month = first.AddDays(1 - first.Day).AddMonths(step * n);
            plan.NextDue = month.AddDays(Math.Min(plan.DueDay, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
        }
    }
}
