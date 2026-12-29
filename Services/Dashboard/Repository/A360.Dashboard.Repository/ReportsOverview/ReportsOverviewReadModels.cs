namespace A360.Dashboard.Repository.ReportsOverview;

// Read-only views of records the Report Analytics and Shared Platform (Reporting Engine) services own in the shared database.

/// <param name="Keys">What the services know the person by: ids, sign-in name and email, in lower case.</param>
public sealed record ReportViewer(string? ClientId, IReadOnlyList<string> Keys, IReadOnlyList<string> Roles)
{
    public bool Is(string? person) => person is not null && Keys.Contains(person.Trim().ToLowerInvariant());
}

public static class ReportSources
{
    /// <summary>Reports &amp; Analytics › Standard Reports (/api/standard-reports).</summary>
    public const string Standard = "standard";

    /// <summary>Reports &amp; Analytics › Custom Reports (/api/custom-reports).</summary>
    public const string Custom = "custom";

    /// <summary>The Reporting Engine's library (/api/reporting-engine/reports).</summary>
    public const string Engine = "engine";
}

/// <param name="Code">The number people know it by, unique within its source.</param>
/// <param name="Module">Null when the report names none.</param>
/// <param name="Owner">Null for the built-in ones.</param>
/// <param name="GeneratedAt">Its last run, when the source keeps it.</param>
/// <param name="IsShared">Somebody else's, visible to the viewer.</param>
/// <param name="Schedule">For standard and custom reports, which hold their own; the engine's are separate records.</param>
public sealed record LibraryReport(
    string Source, string Id, string Code, string Name, string? Description, string? Module, string? Owner, string? Status,
    DateTime? CreatedAt, DateTime? UpdatedAt, DateTime? GeneratedAt, bool IsFavorite, bool IsMine, bool IsShared, ReportTimetable? Schedule);

/// <param name="Id">The record to pause or change: the report for a standard or custom one, else the engine's schedule.</param>
/// <param name="Days">Weekly: day names; monthly and quarterly: days of the month.</param>
/// <param name="Format">Null when the schedule has none.</param>
/// <param name="LastStatus">Sent, Failed or Skipped; null when it never ran.</param>
/// <param name="IsRun">False for custom reports: their schedule is saved, but no service runs it.</param>
public sealed record ReportTimetable(
    string Source, string Id, string Name, string ReportCode, string? Frequency, IReadOnlyList<string> Days, string? Time, string? TimeZone, string? Format,
    int Recipients, DateTime? NextRunAt, bool IsActive, DateTime? LastRunAt, string? LastStatus, bool IsRun);

/// <summary>An engine report taken out of the system.</summary>
/// <param name="Channel">Download, Api or Feed.</param>
/// <param name="IsScheduled">Made by a schedule, not by a person.</param>
public sealed record ReportExportRecord(string Id, string ReportCode, string? ReportName, string? Format, string? Channel, bool IsScheduled, DateTime At);

/// <summary>An engine report sent to its recipients.</summary>
public sealed record ReportDeliveryRecord(string ReportCode, bool IsScheduled, string Outcome, DateTime At);

public sealed record ReportEvent(string EntityType, string EntityId, string? Name, string Action, string? By, DateTime At);
