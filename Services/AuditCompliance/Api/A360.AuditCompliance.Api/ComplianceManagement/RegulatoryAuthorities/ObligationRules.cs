using A360.AuditCompliance.Domain.ComplianceManagement;

namespace A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;

/// <summary>An obligation's status follows from its due date; marking it compliant moves the date on by its frequency.</summary>
public static class ObligationRules
{
    public const string Compliant = "Compliant";
    public const string DueSoon = "Due Soon";
    public const string NonCompliant = "Non-Compliant";
    public static readonly string[] Statuses = [Compliant, DueSoon, NonCompliant];

    public const string OnChange = "On Change";
    private static readonly Dictionary<string, int> Months = new() { ["Monthly"] = 1, ["Quarterly"] = 3, ["Semi-Annual"] = 6, ["Annual"] = 12, ["Biennial"] = 24 };
    public static readonly string[] Frequencies = [.. Months.Keys, OnChange];

    /// <param name="reminderDays">From the settings; at most half the period, or a monthly obligation would always be due soon.</param>
    public static string StatusOf(Obligation obligation, DateTime today, int reminderDays)
    {
        if (obligation.NextDue is not { } due) return obligation.Reopened ? DueSoon : Compliant;
        if (due < today) return NonCompliant;
        var window = Months.TryGetValue(obligation.Frequency, out var months) ? Math.Min(reminderDays, months * 15) : reminderDays;
        return obligation.Reopened || (due - today).Days <= window ? DueSoon : Compliant;
    }

    public static void MarkCompliant(Obligation obligation, DateTime today)
    {
        obligation.PreviousDue = obligation.NextDue;
        obligation.LastDone = today;
        obligation.Reopened = false;
        if (obligation.NextDue is not { } due) return;
        if (!Months.TryGetValue(obligation.Frequency, out var months))
        {
            obligation.NextDue = null;
            return;
        }

        var periods = 1;
        while (due.AddMonths(periods * months) <= today) periods++;
        obligation.NextDue = due.AddMonths(periods * months);
    }

    public static void Reopen(Obligation obligation)
    {
        obligation.Reopened = true;
        obligation.LastDone = null;
        if (obligation.PreviousDue is not { } due) return;
        (obligation.NextDue, obligation.PreviousDue) = (due, null);
    }
}
