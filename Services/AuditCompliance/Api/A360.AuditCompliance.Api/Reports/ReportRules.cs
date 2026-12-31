namespace A360.AuditCompliance.Api.Reports;

/// <param name="Tag">The short name on the category pill.</param>
/// <param name="Dated">True when the period picks the records; false when they are reported as they stand on the day it is made.</param>
public sealed record ReportGroup(string Key, string Label, string Tag, bool Dated);

public sealed record ReportTemplate(string Name, string Group, string Type, string Description);

public static class ReportRules
{
    public const string Generated = "Generated";
    public const string Scheduled = "Scheduled";
    public const string Summary = "Summary";
    public const string Detail = "Detail";
    public const string Alert = "Alert";
    public const string Trend = "Trend";

    public const string Audit = "audit", Compliance = "compliance", Certification = "certification", Permit = "permit", Inspection = "inspection", Capa = "capa", Nc = "nc", Expiry = "expiry", Analytics = "analytics";

    public static readonly ReportGroup[] Groups =
    [
        new(Audit, "Audit Reports", "Audit", true), new(Compliance, "Compliance Reports", "Compliance", false), new(Certification, "Certification Reports", "Certification", false),
        new(Permit, "Permit Reports", "Permit", true), new(Inspection, "Inspection Reports", "Inspection", true), new(Capa, "CAPA Reports", "CAPA", true),
        new(Nc, "Non-Conformance Reports", "Non-Conformance", true), new(Expiry, "Expiry & Renewal Reports", "Expiry & Renewal", false), new(Analytics, "Analytics & Trend Reports", "Analytics", true)
    ];

    public static readonly string[] Statuses = [Generated, Scheduled, "In Progress", "Failed"];
    public static readonly string[] Types = [Summary, Detail, Alert, Trend];
    public static readonly string[] Frequencies = ["Daily", "Weekly", "Monthly", "Quarterly"];
    public static readonly string[] Formats = ["PDF", "Excel", "CSV"];
    public static readonly string[] Keeps = ["3 months", "6 months", "12 months", "24 months"];

    public static readonly ReportTemplate[] Templates =
    [
        new("Compliance Summary", Compliance, Summary, "Compliance status by regulation, site and asset class."),
        new("Audit Findings", Audit, Detail, "All findings of an audit campaign with severity and owner."),
        new("Inspection Compliance", Inspection, Detail, "Inspections completed, overdue and non-compliant."),
        new("CAPA Status", Capa, Summary, "Open and closed corrective / preventive actions and ageing."),
        new("Certificate Expiry", Expiry, Alert, "Certificates and permits expiring in the next 90 days."),
        new("Compliance Trend", Analytics, Trend, "Monthly compliance rate with targets.")
    ];

    public static ReportGroup GroupOf(string key) => Groups.First(g => g.Key == key);

    /// <summary>The first run after the day, counted from the first one.</summary>
    public static DateTime NextRun(DateTime first, string frequency, DateTime after)
    {
        var next = first;
        for (var n = 1; next <= after; n++)
            next = frequency switch { "Daily" => first.AddDays(n), "Weekly" => first.AddDays(7 * n), "Monthly" => first.AddMonths(n), _ => first.AddMonths(3 * n) };
        return next;
    }

    /// <summary>Compliant of what is judged, in whole percent as the screen shows it; null when nothing is.</summary>
    public static int? PercentOf(int compliant, int nonCompliant) => compliant + nonCompliant == 0 ? null : (int)Math.Floor(100.0 * compliant / (compliant + nonCompliant));
}
