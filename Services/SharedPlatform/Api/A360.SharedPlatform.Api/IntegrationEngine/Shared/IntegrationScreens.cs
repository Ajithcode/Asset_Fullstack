using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>A page of a list, as the screens show it.</summary>
public sealed record IntegrationPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public static (int Page, int PageSize, int Skip) Of(int? page, int? pageSize, int defaultSize = 10)
    {
        var size = Math.Clamp(pageSize ?? defaultSize, 1, 200);
        var number = Math.Max(1, page ?? 1);
        return (number, size, (number - 1) * size);
    }

    public static IntegrationPage<T> Slice(IReadOnlyList<T> all, int? page, int? pageSize, int defaultSize = 10)
    {
        var (number, size, skip) = Of(page, pageSize, defaultSize);
        return new IntegrationPage<T>(all.Skip(skip).Take(size).ToList(), all.Count, number, size);
    }
}

/// <summary>How the screens word statuses and figures.</summary>
public static class IntegrationLabels
{
    public static string Run(string? status) => status switch
    {
        SyncRunStatus.Succeeded => "Success",
        SyncRunStatus.CompletedWithErrors => "Partial",
        SyncRunStatus.Failed => "Failed",
        SyncRunStatus.Running => "Running",
        null => "Never Run",
        _ => status
    };

    public static string Trigger(string trigger, int? retry) => retry is > 0 ? "Retry" : trigger switch
    {
        IntegrationTriggers.Schedule => "Scheduled",
        IntegrationTriggers.Inbound => "Pushed",
        _ => trigger
    };

    /// <summary>48700000 → "48.7M".</summary>
    public static string Compact(long value) => value switch
    {
        >= 1_000_000_000 => (value / 1_000_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (value / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 10_000 => (value / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K",
        _ => value.ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>Change from <paramref name="before"/> to <paramref name="now"/> in percent (null when there was nothing before).</summary>
    public static double? Change(double now, double before) => before <= 0 ? null : Math.Round(100 * (now - before) / before, 1);

    public static double? Percent(long part, long whole) => whole <= 0 ? null : Math.Round(100.0 * part / whole, 2);

    public static string Duration(DateTime from, DateTime? to) => to is null ? "" : (to.Value - from).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// A job's schedule. Screen labels: Manual, Every 5 min, Every 15 min, Every 30 min, Hourly, Every 6 hours, Daily (01:00).
/// Interval schedules run that long after the last run; daily ones at the time in the job's time zone (UTC when none).
/// </summary>
public static class SyncSchedule
{
    public const string Manual = "Manual";

    public static readonly string[] Presets = [Manual, "Every 5 min", "Every 15 min", "Every 30 min", "Hourly", "Every 6 hours", "Daily (01:00)"];

    private static readonly Regex Every = new(@"^every\s+(\d{1,5})\s*(min|mins|minutes?|h|hrs?|hours?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Daily = new(@"^daily(?:\s*\(?\s*(?:at\s*)?(\d{1,2}:\d{2})\s*\)?)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Reads a label: (interval, daily time); false when it isn't one.</summary>
    public static bool TryParse(string label, out int? intervalMinutes, out string? dailyAt)
    {
        intervalMinutes = null;
        dailyAt = null;
        var text = label.Trim();
        if (text.Equals(Manual, StringComparison.OrdinalIgnoreCase) || text.Equals("None", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.Equals("Hourly", StringComparison.OrdinalIgnoreCase))
        {
            intervalMinutes = 60;
            return true;
        }

        if (Every.Match(text) is { Success: true } every)
        {
            var n = int.Parse(every.Groups[1].Value, CultureInfo.InvariantCulture);
            intervalMinutes = every.Groups[2].Value.StartsWith('h') || every.Groups[2].Value.StartsWith('H') ? n * 60 : n;
            return true;
        }

        if (Daily.Match(text) is { Success: true } daily)
        {
            dailyAt = daily.Groups[1].Success ? daily.Groups[1].Value : "00:00";
            return TryClock(dailyAt, out dailyAt);
        }

        return false;
    }

    public static bool TryClock(string? text, out string? clock)
    {
        clock = null;
        if (text is null || !TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return false;
        clock = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        return true;
    }

    public static string Label(SyncJob job) =>
        job.DailyAt is { } at ? $"Daily ({at})"
        : job.IntervalMinutes switch
        {
            null => Manual,
            60 => "Hourly",
            var m when m % 1440 == 0 => m == 1440 ? "Daily" : $"Every {m / 1440} days",
            var m when m % 60 == 0 => $"Every {m / 60} hours",
            var m => $"Every {m} min"
        };

    public static TimeZoneInfo Zone(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>When a job should next run after <paramref name="now"/> (null: only by hand).</summary>
    public static DateTime? Next(SyncJob job, DateTime now)
    {
        if (job.DailyAt is { } at && TimeOnly.TryParseExact(at, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            var zone = Zone(job.ScheduleTimeZone);
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(now, DateTimeKind.Utc), zone);
            var candidate = local.Date + time.ToTimeSpan();
            if (candidate <= local) candidate = candidate.AddDays(1);
            if (zone.IsInvalidTime(candidate)) candidate = candidate.AddHours(1);   // the clock skipped that hour
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified), zone);
        }

        return job.IntervalMinutes is { } minutes ? now.AddMinutes(minutes) : null;
    }
}

/// <summary>Retry policies for failed sync runs. Labels like "3 Retries (5 min, 15 min, 30 min)".</summary>
public static class SyncRetryPolicy
{
    public const string None = "No Retry";

    public static readonly string[] Presets = [None, "1 Retry (5 min)", "3 Retries (5 min, 15 min, 30 min)", "5 Retries (1 min, 5 min, 15 min, 30 min, 60 min)"];

    private static readonly Regex Minutes = new(@"(\d{1,4})\s*min", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Count = new(@"^(\d)\s*retr(?:y|ies)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryParse(string label, out int attempts, out List<int> delays)
    {
        attempts = 0;
        delays = [];
        var text = label.Trim();
        if (text.Equals(None, StringComparison.OrdinalIgnoreCase) || text.Equals("None", StringComparison.OrdinalIgnoreCase)) return true;
        if (Count.Match(text) is not { Success: true } count) return false;
        attempts = int.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture);
        delays = Minutes.Matches(text).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        if (delays.Count == 0) delays = [5];
        return attempts is >= 0 and <= 5;
    }

    public static string Label(int attempts, IReadOnlyList<int> delays) =>
        attempts == 0 ? None : $"{attempts} {(attempts == 1 ? "Retry" : "Retries")} ({string.Join(", ", Enumerable.Range(0, attempts).Select(i => $"{Delay(delays, i + 1)} min"))})";

    /// <summary>Wait before retry number <paramref name="retry"/> (1-based): its delay, or the last one given.</summary>
    public static int Delay(IReadOnlyList<int> delays, int retry) => delays.Count == 0 ? 5 : delays[Math.Min(retry, delays.Count) - 1];
}

/// <summary>Data scopes on the sync job form: all records each run, or only those changed since the last one.</summary>
public static class SyncDataScopes
{
    public const string All = "All Records";
    public const string Changed = "Changed Records Only";

    public static readonly string[] Presets = [All, Changed];

    public static string Of(string mode) => mode == SyncModes.Incremental ? Changed : All;

    public static string? Mode(string label) =>
        label.Trim().Equals(All, StringComparison.OrdinalIgnoreCase) ? SyncModes.Full
        : label.Trim().Equals(Changed, StringComparison.OrdinalIgnoreCase) || label.Trim().Equals("Incremental", StringComparison.OrdinalIgnoreCase) ? SyncModes.Incremental
        : null;
}

/// <summary>Keeps or leaves out a mapped record by the job's filters.</summary>
public static class SyncFilters
{
    public static bool Matches(JsonObject record, IReadOnlyCollection<SyncFilter> filters) => filters.All(f => Matches(record, f));

    private static bool Matches(JsonObject record, SyncFilter filter)
    {
        var value = IntegrationJson.Text(IntegrationJson.Get(record, filter.Field));
        var empty = string.IsNullOrEmpty(value);
        var wanted = filter.Value ?? "";
        IEnumerable<string> List() => wanted.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0);
        return filter.Operator switch
        {
            SyncFilterOperators.Exists => !empty,
            SyncFilterOperators.Missing => empty,
            SyncFilterOperators.IsNot => !string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase),
            SyncFilterOperators.In => !empty && List().Contains(value!, StringComparer.OrdinalIgnoreCase),
            SyncFilterOperators.NotIn => empty || !List().Contains(value!, StringComparer.OrdinalIgnoreCase),
            SyncFilterOperators.Contains => !empty && value!.Contains(wanted, StringComparison.OrdinalIgnoreCase),
            SyncFilterOperators.StartsWith => !empty && value!.StartsWith(wanted, StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase)
        };
    }

    public static List<SyncFilter> Check(IEnumerable<SyncFilter>? filters, IntegrationErrors errors, string field)
    {
        var result = new List<SyncFilter>();
        foreach (var filter in filters ?? [])
        {
            var name = filter.Field?.Trim();
            var op = IntegrationText.Pick(filter.Operator, SyncFilterOperators.All, SyncFilterOperators.Is);
            if (!IntegrationText.IsTargetPath(name)) errors.Add(field, $"\"{name}\" isn't a field (a dotted name of the mapped record)");
            else if (op.Length == 0) errors.Add(field, $"{name}: the condition is one of {IntegrationText.Join(SyncFilterOperators.All)}");
            else if (filter.Value?.Length > 500) errors.Add(field, $"{name}: the value is at most 500 characters");
            else if (op is not (SyncFilterOperators.Exists or SyncFilterOperators.Missing) && string.IsNullOrEmpty(filter.Value)) errors.Add(field, $"{name}: give the value to compare with");
            else result.Add(new SyncFilter { Field = name!, Operator = op, Value = op is SyncFilterOperators.Exists or SyncFilterOperators.Missing ? null : filter.Value });
        }

        if (result.Count > 20) errors.Add(field, "At most 20 filters");
        return result;
    }

    public static string Describe(IReadOnlyCollection<SyncFilter> filters) =>
        filters.Count == 0 ? "None" : string.Join(" and ", filters.Select(f => f.Operator is SyncFilterOperators.Exists or SyncFilterOperators.Missing
            ? $"{f.Field} {(f.Operator == SyncFilterOperators.Exists ? "is set" : "is empty")}" : $"{f.Field} {f.Operator} {f.Value}"));
}

/// <summary>An Asset360 field a mapping can use.</summary>
public sealed record IntegrationDataField(string Key, string Label, bool Key360 = false);

/// <summary>Something Asset360 exchanges with other systems: its module, record type and fields.</summary>
public sealed record IntegrationDataObject(string Name, string Module, string RecordType, IReadOnlyList<IntegrationDataField> Fields);

/// <summary>The data objects offered on the flow and sync job forms, and their fields for mapping.</summary>
public static class IntegrationDataObjects
{
    public static readonly IntegrationDataObject[] All =
    [
        new("Asset Master", "Asset360", "Asset",
        [
            new("assetCode", "Asset Code", true), new("assetName", "Asset Name"), new("category", "Category"), new("subCategory", "Sub Category"),
            new("siteCode", "Location (Site)"), new("costCenter", "Cost Center"), new("serialNumber", "Serial Number"), new("manufacturer", "Manufacturer"),
            new("model", "Model"), new("purchaseDate", "Purchase Date"), new("purchaseCost", "Purchase Cost"), new("bookValue", "Book Value"),
            new("status", "Status"), new("custodian", "Custodian"), new("companyCode", "Company Code")
        ]),
        new("Work Order", "Asset360", "Work Order",
        [
            new("workOrderNumber", "Work Order No.", true), new("title", "Title"), new("assetCode", "Asset Code"), new("type", "Type"), new("priority", "Priority"),
            new("status", "Status"), new("siteCode", "Location (Site)"), new("costCenter", "Cost Center"), new("plannedStart", "Planned Start"),
            new("plannedEnd", "Planned End"), new("actualCost", "Actual Cost"), new("assignedTo", "Assigned To")
        ]),
        new("Inventory", "Asset360", "Inventory Item",
        [
            new("itemCode", "Item Code", true), new("itemName", "Item Name"), new("unitOfMeasure", "Unit of Measure"), new("warehouse", "Warehouse"),
            new("quantityOnHand", "Quantity on Hand"), new("reorderLevel", "Reorder Level"), new("unitCost", "Unit Cost"), new("category", "Category")
        ]),
        new("Cost Center", "Asset360", "Cost Center",
        [
            new("costCenterCode", "Cost Center Code", true), new("name", "Name"), new("companyCode", "Company Code"), new("department", "Department"),
            new("manager", "Manager"), new("validFrom", "Valid From"), new("validTo", "Valid To")
        ]),
        new("Location / Site", "Asset360", "Site",
        [
            new("siteCode", "Site Code", true), new("siteName", "Site Name"), new("address", "Address"), new("city", "City"), new("country", "Country"),
            new("latitude", "Latitude"), new("longitude", "Longitude"), new("status", "Status")
        ]),
        new("Vendor", "Asset360", "Vendor",
        [
            new("vendorCode", "Vendor Code", true), new("vendorName", "Vendor Name"), new("taxNumber", "Tax Number"), new("email", "Email"), new("phone", "Phone"),
            new("country", "Country"), new("status", "Status")
        ]),
        new("Purchase Order", "Asset360", "Purchase Order",
        [
            new("poNumber", "PO Number", true), new("vendorCode", "Vendor Code"), new("orderDate", "Order Date"), new("totalAmount", "Total Amount"),
            new("currency", "Currency"), new("status", "Status")
        ]),
        new("Employee Master", "People360", "Employee",
        [
            new("employeeCode", "Employee Code", true), new("fullName", "Full Name"), new("email", "Email"), new("department", "Department"),
            new("designation", "Designation"), new("siteCode", "Location (Site)"), new("costCenter", "Cost Center"), new("manager", "Manager"),
            new("joiningDate", "Joining Date"), new("status", "Status")
        ]),
        new("Attendance", "People360", "Attendance",
        [
            new("recordId", "Record ID", true), new("employeeCode", "Employee Code"), new("date", "Date"), new("checkIn", "Check In"), new("checkOut", "Check Out"),
            new("source", "Source (Device)"), new("siteCode", "Location (Site)")
        ]),
        new("Contractor Certification", "People360", "Certification",
        [
            new("certificationId", "Certification ID", true), new("employeeCode", "Employee / Contractor Code"), new("certificate", "Certificate"),
            new("issuedOn", "Issued On"), new("expiresOn", "Expires On"), new("issuer", "Issuer")
        ])
    ];

    public static readonly string[] Modules = All.Select(o => o.Module).Distinct().ToArray();

    public static readonly string[] RecordTypes = All.Select(o => o.RecordType).Distinct().ToArray();

    public static IntegrationDataObject? Find(string? nameOrType) =>
        nameOrType is null ? null
        : All.FirstOrDefault(o => o.Name.Equals(nameOrType.Trim(), StringComparison.OrdinalIgnoreCase))
          ?? All.FirstOrDefault(o => o.RecordType.Equals(nameOrType.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? LabelOf(IntegrationDataObject? data, string field) => data?.Fields.FirstOrDefault(f => f.Key == field)?.Label;
}
