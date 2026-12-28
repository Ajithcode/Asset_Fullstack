using System.Globalization;
using A360.Inspection.Domain.Entities;
using InspectionPlanEntity = A360.Inspection.Domain.Entities.InspectionPlan;

namespace A360.Inspection.Api.Contracts;

/// <summary>The values the Inspection screens offer in their pickers, and how screen wording maps onto stored values.</summary>
public static class InspectionScreenValues
{
    public static readonly string[] TypeCategories = ["Safety", "Condition", "Operational", "Regulatory", "Quality", "Environmental"];

    public static readonly string[] Frequencies = ["Daily", "Weekly", "Fortnightly", "Monthly", "Quarterly", "Half-Yearly", "Annually"];

    public static readonly string[] Standards = ["ISO 9001", "ISO 14001", "ISO 45001", "ISO 55001", "NFPA 25", "NFPA 72", "OSHA 1910", "IEC 60364", "ASHRAE 180", "Local Statutory Regulation"];

    public static readonly string[] Priorities = ["Low", "Medium", "High", "Critical"];

    public static readonly string[] Triggers = ["Manual", "Scheduled", "Event-based", "Regulatory", "Incident Follow-up", "Audit"];

    public static readonly string[] InspectionScopes = ["Asset-based", "Location-based", "Process-based"];

    public static readonly string[] InspectionCategories = ["Internal", "External", "Statutory", "Third-party", "Self-inspection"];

    public static readonly string[] Departments = ["Maintenance & Engineering", "Operations", "EHS", "Facilities", "Quality", "Production", "Logistics"];

    public static readonly string[] ChecklistScorings = ["Pass / Fail", "Weighted", "Percentage", "None"];

    public static readonly string[] TypeStatuses = ["Active", "Inactive"];

    public static readonly string[] PlanStatuses = ["Active", "Inactive"];

    /// <summary>The statuses an inspection moves through.</summary>
    public static readonly string[] InspectionStatuses = ["Draft", "Scheduled", "In Progress", "Completed", "Overdue", "Cancelled"];

    public static string? Frequency(string? value) => Frequencies.FirstOrDefault(f => f.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
                                                       ?? (value?.Trim().ToLowerInvariant() switch { "yearly" or "annual" => "Annually", "semi-annually" or "half yearly" => "Half-Yearly", "biweekly" => "Fortnightly", _ => null });

    /// <summary>A type's default frequency as the Inspection Type form offers it: "Semi-annually" for Half-Yearly, and "On demand" (no fixed schedule).</summary>
    public static string? TypeFrequency(string? value) =>
        (value?.Trim().ToLowerInvariant()) is "on demand" or "on-demand" ? "On demand"
        : Frequency(value) is not { } known ? null
        : known == "Half-Yearly" ? "Semi-annually" : known;

    /// <summary>"All" / "All Assets" → All; "Selected" / "Selected Asset Types / Categories" → Selected.</summary>
    public static string? Applicability(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null
        : value.Trim().StartsWith("all", StringComparison.OrdinalIgnoreCase) ? InspectionApplicability.All
        : value.Trim().StartsWith("select", StringComparison.OrdinalIgnoreCase) ? InspectionApplicability.Selected
        : value.Trim();

    /// <summary>"By Asset / Asset Group" → Asset, "By Location / Facility" → Location, "By Organization / Department" → Department, "Custom Selection" → Custom.</summary>
    public static string? Scope(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (text.StartsWith("by ", StringComparison.OrdinalIgnoreCase)) text = text[3..];
        return PlanScopeTypes.All.FirstOrDefault(s => text.StartsWith(s, StringComparison.OrdinalIgnoreCase))
               ?? (text.StartsWith("org", StringComparison.OrdinalIgnoreCase) ? PlanScopeTypes.Department
                   : text.StartsWith("facil", StringComparison.OrdinalIgnoreCase) ? PlanScopeTypes.Location
                   : text);
    }

    public static List<string> Clean(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>When a plan's inspections fall due: from the start date, every frequency step, up to the end date.</summary>
public static class PlanSchedule
{
    public static DateTime? Date(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date) ? date.Date : null;

    public static string Text(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime Step(DateTime date, string frequency, int count = 1) => frequency switch
    {
        "Daily" => date.AddDays(count),
        "Weekly" => date.AddDays(7 * count),
        "Fortnightly" => date.AddDays(14 * count),
        "Quarterly" => date.AddMonths(3 * count),
        "Half-Yearly" => date.AddMonths(6 * count),
        "Annually" => date.AddYears(count),
        _ => date.AddMonths(count)   // Monthly, and anything unknown
    };

    /// <summary>Due dates of an active plan from <paramref name="from"/> to <paramref name="to"/> (inclusive).</summary>
    public static IEnumerable<DateTime> Occurrences(InspectionPlanEntity plan, DateTime from, DateTime to)
    {
        if (!plan.IsActive || Date(plan.StartDate) is not { } start) yield break;
        var frequency = InspectionScreenValues.Frequency(plan.Frequency) ?? "Monthly";
        var end = Date(plan.EndDate) is { } last && last < to ? last : to;
        // Jump close to the window, then walk (months are stepped from the start so the 31st stays the 31st where it can).
        var n = 0;
        var date = start;
        while (date < from && n < 100_000)
        {
            date = Step(start, frequency, ++n);
        }

        while (date <= end && n < 100_000)
        {
            yield return date;
            date = Step(start, frequency, ++n);
        }
    }

    /// <summary>The next due date on or after <paramref name="today"/> (yyyy-MM-dd); null without a start date, or after the end date.</summary>
    public static string? NextDue(InspectionPlanEntity plan, DateTime today)
    {
        if (Date(plan.StartDate) is null) return null;
        var probe = new InspectionPlanEntity { IsActive = true, StartDate = plan.StartDate, EndDate = plan.EndDate, Frequency = plan.Frequency };
        var next = Occurrences(probe, today, today.AddYears(5)).Cast<DateTime?>().FirstOrDefault();
        return next is null ? null : Text(next.Value);
    }

    public static string ScopeLabel(InspectionPlanEntity plan)
    {
        string Count(int n, string one) => $"{n} {one}{(n == 1 ? "" : "s")}";
        return plan.ScopeType switch
        {
            PlanScopeTypes.Location when plan.ScopeItems.Count > 0 => Count(plan.ScopeItems.Count, "location"),
            PlanScopeTypes.Department when plan.ScopeItems.Count > 0 => Count(plan.ScopeItems.Count, "department"),
            PlanScopeTypes.Custom when plan.ScopeItems.Count > 0 => Count(plan.ScopeItems.Count, "item"),
            _ => Count(plan.AssetCount, "asset")
        };
    }
}
