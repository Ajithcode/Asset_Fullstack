using System.Globalization;
using A360.AuditCompliance.Api.AssetAudit.Shared;

namespace A360.AuditCompliance.Api.ComplianceManagement.Shared;

/// <summary>
/// The company's clock. Certificates expire on a local day and permits at a local time, and the screens send both without
/// a zone, so "today" and "now" are taken in the zone of the setting BusinessTimeZone (Asia/Kolkata unless set).
/// </summary>
public sealed class ComplianceClock(TimeProvider time, IConfiguration configuration)
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["BusinessTimeZone"] is { Length: > 0 } zone ? zone : "Asia/Kolkata");

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public DateTime Now => Local(UtcNow);

    public DateTime Today => Now.Date;

    /// <summary>The local time; marked UTC so that MongoDB stores it as it is.</summary>
    public DateTime Local(DateTime utc) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone), DateTimeKind.Utc);

    /// <summary>The IANA name of the zone, as MongoDB wants it.</summary>
    public string Zone => TimeZoneInfo.TryConvertWindowsIdToIanaId(_zone.Id, out var iana) ? iana : _zone.Id;

    /// <summary>The UTC moment a local day begins.</summary>
    public DateTime StartOf(DateTime day) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified), _zone);

    public int DaysTo(DateTime date) => (date.Date - Today).Days;

    /// <summary>"2026-11-20T08:00" as a datetime-local box sends it; one with a zone is turned into local time.</summary>
    public DateTime? Moment(string? text)
    {
        if (AuditText.Clean(text) is not { } value) return null;
        string[] local = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"];
        if (DateTime.TryParseExact(value, local, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var typed)) return InRange(typed);
        string[] zoned = ["yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"];
        return DateTimeOffset.TryParseExact(value, zoned, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact) ? InRange(Local(exact.UtcDateTime)) : null;

        static DateTime? InRange(DateTime moment) => moment.Year is >= 2000 and <= 2200 ? moment : null;
    }

    public static string Minute(DateTime moment) => moment.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
}
