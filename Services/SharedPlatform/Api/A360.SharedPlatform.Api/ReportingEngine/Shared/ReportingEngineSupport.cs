using System.Text.RegularExpressions;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.ReportingEngine.Shared;

/// <summary>Settings of the Reporting Engine (section "ReportingEngine").</summary>
public sealed class ReportingEngineSettings
{
    public const string SectionName = "ReportingEngine";

    /// <summary>Rows a report shows at most (its own row limit can be lower).</summary>
    public int MaxRows { get; set; } = 10_000;

    /// <summary>Rows an export file holds at most.</summary>
    public int MaxExportRows { get; set; } = 50_000;

    /// <summary>Rows per page of the export API at most.</summary>
    public int ApiMaxPageSize { get; set; } = 1_000;

    /// <summary>A report query is stopped after this long.</summary>
    public int QueryTimeoutSeconds { get; set; } = 30;

    /// <summary>Time zone of date filters ("today", "last 7 days") and date grouping; IANA or Windows id.</summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Exports need the "export" permission of the data's module (Role &amp; Access Control); viewing needs "view".</summary>
    public bool RequireExportPermission { get; set; } = true;

    /// <summary>Put the standard reports and dashboards in the database at start-up.</summary>
    public bool SeedStandard { get; set; } = true;
}

public static class ReportActions
{
    /// <summary>The permission-matrix action for taking data out (files, export API).</summary>
    public const string Export = "export";
}

public sealed class ReportingNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Report = new("platform_report", n => $"RPT-{n:D4}");
    private static readonly NumberingDefault Dashboard = new("platform_report_dashboard", n => $"DSH-{n:D3}");

    public Task<string> ReportAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Report", Report, clientId, cancellationToken);
    public Task<string> DashboardAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Dashboard", Dashboard, clientId, cancellationToken);
}

public static partial class ReportText
{
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,40}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,39}$")]
    private static partial Regex CodePattern();

    public static bool IsKey(string? value) => value is not null && KeyPattern().IsMatch(value);

    public static bool IsCode(string? value) => value is not null && CodePattern().IsMatch(value);

    /// <summary>Trimmed, without control characters, at most <paramref name="max"/> characters; null when empty.</summary>
    public static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text.Length == 0 ? null : text.Length > max ? text[..max] : text;
    }

    public static string? Pick(string? value, IEnumerable<string> allowed) =>
        value is null ? null : allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The IANA id of a time zone (MongoDB date functions take IANA ids only).</summary>
    public static (TimeZoneInfo Zone, string Iana) Zone(string? id)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(id) ? "UTC" : id.Trim());
            var iana = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var converted) ? converted : "UTC";
            return (zone, iana);
        }
        catch (TimeZoneNotFoundException)
        {
            return (TimeZoneInfo.Utc, "UTC");
        }
    }
}
