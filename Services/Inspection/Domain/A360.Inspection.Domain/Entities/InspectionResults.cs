using System.Globalization;

namespace A360.Inspection.Domain.Entities;

/// <summary>Overall result of an inspection and the date strings Inspection stores.</summary>
public static class InspectionResults
{
    public const string Pass = "Pass";
    public const string Fail = "Fail";

    public static readonly string[] ClosedFindingStatuses = ["Closed", "Resolved", "Verified", "Cancelled", "Canceled"];

    /// <summary>Fail when any checklist item failed; Pass when completed with no failure; else none yet.</summary>
    public static string? Overall(Inspection inspection) =>
        inspection.Responses.Any(response => string.Equals(response.Result, Fail, StringComparison.OrdinalIgnoreCase)) ? Fail
        : string.Equals(inspection.Status, "Completed", StringComparison.OrdinalIgnoreCase) ? Pass
        : null;

    /// <summary>"2026-10-22" or "2026-10-14T10:58:00" (UTC when no zone is given).</summary>
    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
            : null;
}
