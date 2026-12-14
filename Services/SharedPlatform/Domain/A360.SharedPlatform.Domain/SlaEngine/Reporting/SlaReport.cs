namespace A360.SharedPlatform.Domain.SlaEngine.Reporting;

/// <summary>
/// Compliance of the targets in one group (an SLA, a module, a target, a period …). Met counts targets met in time
/// plus breaches excluded from compliance; Breached the rest that were late (met late or still open past due);
/// Pending those still running in time. Cancelled clocks are left out.
/// </summary>
public sealed record SlaComplianceRow(
    string Group,
    string? Label,
    int Total,
    int Met,
    int Breached,
    int Pending,
    int Excluded,
    double? CompliancePercent,
    double? AverageMinutesToMeet,
    double? AveragePausedMinutes);

/// <summary>How report rows are grouped.</summary>
public static class SlaReportGroups
{
    public const string Definition = "definition";
    public const string Module = "module";
    public const string Target = "target";
    public const string RecordType = "recordType";
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";

    public static readonly string[] All = [Definition, Module, Target, RecordType, Day, Week, Month];

    /// <summary>Everything in one row (the report's totals).</summary>
    public const string Overall = "overall";
}
