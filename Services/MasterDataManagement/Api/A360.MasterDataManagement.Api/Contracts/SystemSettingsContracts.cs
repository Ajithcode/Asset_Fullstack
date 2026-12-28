using SystemSettingsEntity = A360.MasterDataManagement.Domain.Entities.SystemSettings;
using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.Entities;

namespace A360.MasterDataManagement.Api.Contracts;

public static class TimeFormats
{
    public static readonly string[] All = ["24Hour", "12Hour"];

    /// <summary>Returns the matching value in its standard spelling, or null when it is not one of <see cref="All"/>.</summary>
    public static string? Normalize(string? value)
    {
        return All.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

// Each section is optional: a section left out keeps its saved values, so a tab can be saved on its own.
public sealed record UpdateSystemSettingsRequest(
    string? ClientId,
    string? TenantId,
    string? UpdatedBy,
    GeneralSettingsDto? General,
    [property: JsonPropertyName("dateTime")] DateTimeSettings? DateAndTime,
    BrandingSettings? Branding,
    FileUploadSettings? FileUpload,
    SessionSettings? Session,
    DefaultValueSettings? Defaults,
    SecuritySettings? Security,
    EmailSettings? Email,
    LocalizationSettings? Localization,
    NumberingSettings? Numbering,
    IntegrationSettings? Integration,
    BackupSettings? Backup,
    OtherSettings? Other)
{
    public void ApplyTo(SystemSettingsEntity settings)
    {
        if (General is not null)
        {
            settings.General = General.ToSettings();
        }

        // The other sections are stored as sent.
        if (DateAndTime is not null) settings.DateAndTime = DateAndTime;
        if (Branding is not null) settings.Branding = Branding;
        if (FileUpload is not null) settings.FileUpload = FileUpload;
        if (Session is not null) settings.Session = Session;
        if (Defaults is not null) settings.Defaults = Defaults;
        if (Security is not null) settings.Security = Security;
        if (Email is not null) settings.Email = Email;
        if (Localization is not null) settings.Localization = Localization;
        if (Numbering is not null) settings.Numbering = Numbering;
        if (Integration is not null) settings.Integration = Integration;
        if (Backup is not null) settings.Backup = Backup;
        if (Other is not null) settings.Other = Other;

        settings.TenantId ??= TenantId;
        settings.UpdatedBy = UpdatedBy;
        settings.UpdatedAt = DateTime.UtcNow;
    }
}

// Every field is required when the section is sent, so saving the tab replaces the whole section.
public sealed record GeneralSettingsDto(
    string? SystemName,
    string? SystemUrl,
    string? DefaultTimeZone,
    string? DateFormat,
    string? TimeFormat,
    string? DefaultLanguage,
    string? DefaultCurrency,
    int? RecordsPerPage,
    bool? EnableAuditLog,
    bool? AllowOfflineMode,
    bool? SystemMaintenanceMode)
{
    public GeneralSettings ToSettings()
    {
        return new GeneralSettings
        {
            SystemName = SystemName!.Trim(),
            SystemUrl = string.IsNullOrWhiteSpace(SystemUrl) ? null : SystemUrl.Trim(),
            DefaultTimeZone = DefaultTimeZone!.Trim(),
            DateFormat = DateFormat!.Trim(),
            TimeFormat = TimeFormats.Normalize(TimeFormat)!,
            DefaultLanguage = DefaultLanguage!.Trim(),
            DefaultCurrency = DefaultCurrency!.Trim().ToUpperInvariant(),
            RecordsPerPage = RecordsPerPage!.Value,
            EnableAuditLog = EnableAuditLog ?? false,
            AllowOfflineMode = AllowOfflineMode ?? false,
            SystemMaintenanceMode = SystemMaintenanceMode ?? false
        };
    }

    public static GeneralSettingsDto FromSettings(GeneralSettings settings)
    {
        return new GeneralSettingsDto(
            settings.SystemName,
            settings.SystemUrl,
            settings.DefaultTimeZone,
            settings.DateFormat,
            settings.TimeFormat,
            settings.DefaultLanguage,
            settings.DefaultCurrency,
            settings.RecordsPerPage,
            settings.EnableAuditLog,
            settings.AllowOfflineMode,
            settings.SystemMaintenanceMode);
    }
}

// Id is null until the client's settings are saved for the first time; until then the defaults are returned.
public sealed record SystemSettingsResponse(
    string? Id,
    string? ClientId,
    string? TenantId,
    GeneralSettingsDto General,
    [property: JsonPropertyName("dateTime")] DateTimeSettings DateAndTime,
    BrandingSettings Branding,
    FileUploadSettings FileUpload,
    SessionSettings Session,
    DefaultValueSettings Defaults,
    SecuritySettings Security,
    EmailSettings Email,
    LocalizationSettings Localization,
    NumberingSettings Numbering,
    IntegrationSettings Integration,
    BackupSettings Backup,
    OtherSettings Other,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static SystemSettingsResponse FromEntity(SystemSettingsEntity settings)
    {
        return new SystemSettingsResponse(
            string.IsNullOrEmpty(settings.Id) ? null : settings.Id,
            settings.ClientId,
            settings.TenantId,
            GeneralSettingsDto.FromSettings(settings.General ?? new GeneralSettings()),
            settings.DateAndTime ?? new DateTimeSettings(),
            settings.Branding ?? new BrandingSettings(),
            settings.FileUpload ?? new FileUploadSettings(),
            settings.Session ?? new SessionSettings(),
            settings.Defaults ?? new DefaultValueSettings(),
            settings.Security ?? new SecuritySettings(),
            settings.Email ?? new EmailSettings(),
            settings.Localization ?? new LocalizationSettings(),
            settings.Numbering ?? new NumberingSettings(),
            settings.Integration ?? new IntegrationSettings(),
            settings.Backup ?? new BackupSettings(),
            settings.Other ?? new OtherSettings(),
            settings.UpdatedBy,
            settings.UpdatedAt);
    }
}

/// <summary>A dropdown entry: Value is what is saved, Label is what the form shows.</summary>
public sealed record SystemSettingOption(string Value, string Label);

public sealed record SystemSettingsOptionsResponse(
    IReadOnlyList<SystemSettingOption> TimeZones,
    IReadOnlyList<SystemSettingOption> DateFormats,
    IReadOnlyList<SystemSettingOption> TimeFormats,
    IReadOnlyList<SystemSettingOption> Languages,
    IReadOnlyList<SystemSettingOption> Currencies,
    IReadOnlyList<int> RecordsPerPage);

// Dropdown choices of the General tab (Master Data > System Configuration > System Settings).
public static class SystemSettingsChoices
{
    // IANA id and the places shown after the UTC offset.
    private static readonly (string Id, string Places)[] TimeZonePlaces =
    [
        ("UTC", "Coordinated Universal Time"),
        ("Europe/London", "London, Dublin, Lisbon"),
        ("Europe/Berlin", "Berlin, Paris, Rome, Madrid"),
        ("Africa/Cairo", "Cairo"),
        ("Asia/Riyadh", "Riyadh, Kuwait"),
        ("Asia/Qatar", "Doha"),
        ("Asia/Bahrain", "Manama"),
        ("Asia/Dubai", "Abu Dhabi, Dubai, Muscat"),
        ("Asia/Karachi", "Karachi, Islamabad"),
        ("Asia/Kolkata", "Mumbai, Pune, Chennai, Kolkata, New Delhi"),
        ("Asia/Dhaka", "Dhaka"),
        ("Asia/Singapore", "Singapore, Kuala Lumpur"),
        ("Asia/Shanghai", "Beijing, Shanghai, Hong Kong"),
        ("Asia/Tokyo", "Tokyo, Osaka"),
        ("Australia/Sydney", "Sydney, Melbourne"),
        ("America/New_York", "Eastern Time (US & Canada)"),
        ("America/Chicago", "Central Time (US & Canada)"),
        ("America/Los_Angeles", "Pacific Time (US & Canada)")
    ];

    private static readonly string[] DatePatterns = ["dd-MMM-yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy-MM-dd", "dd.MM.yyyy", "dd MMM yyyy"];

    public static readonly SystemSettingOption[] TimeFormatOptions =
    [
        new("24Hour", "24 Hour (14:30)"),
        new("12Hour", "12 Hour (02:30 PM)")
    ];

    public static readonly SystemSettingOption[] Languages =
    [
        new("en", "English"), new("ar", "Arabic"), new("hi", "Hindi"), new("ta", "Tamil"), new("fr", "French")
    ];

    public static readonly SystemSettingOption[] Currencies =
    [
        new("INR", "INR - Indian Rupee"), new("AED", "AED - UAE Dirham"), new("SAR", "SAR - Saudi Riyal"),
        new("QAR", "QAR - Qatari Riyal"), new("OMR", "OMR - Omani Rial"), new("KWD", "KWD - Kuwaiti Dinar"),
        new("BHD", "BHD - Bahraini Dinar"), new("USD", "USD - US Dollar"), new("EUR", "EUR - Euro"),
        new("GBP", "GBP - British Pound"), new("SGD", "SGD - Singapore Dollar")
    ];

    public static readonly int[] RecordsPerPage = [10, 20, 25, 50, 100];

    /// <summary>"(UTC+05:30) Mumbai, Pune, ...", with the offset this server has for the zone (zones it lacks are left out).</summary>
    public static IReadOnlyList<SystemSettingOption> TimeZones()
    {
        return TimeZonePlaces
            .Select(zone => TimeZoneInfo.TryFindSystemTimeZoneById(zone.Id, out var info) ? (zone, info) : (zone, null))
            .Where(pair => pair.info is not null)
            .Select(pair =>
            {
                var offset = pair.info!.BaseUtcOffset;
                var sign = offset < TimeSpan.Zero ? "-" : "+";
                return new SystemSettingOption(pair.zone.Id, $"(UTC{sign}{offset:hh\\:mm}) {pair.zone.Places}");
            })
            .ToList();
    }

    /// <summary>Each date pattern with today's example, e.g. "dd-MMM-yyyy (26-Oct-2026)".</summary>
    public static IReadOnlyList<SystemSettingOption> DateFormats()
    {
        var today = DateTime.UtcNow;
        return DatePatterns
            .Select(pattern => new SystemSettingOption(pattern, $"{pattern} ({today.ToString(pattern, System.Globalization.CultureInfo.InvariantCulture)})"))
            .ToList();
    }
}
