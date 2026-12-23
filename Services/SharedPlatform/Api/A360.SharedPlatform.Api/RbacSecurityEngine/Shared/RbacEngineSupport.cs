using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

public sealed class RbacEngineSettings
{
    public const string SectionName = "RbacSecurityEngine";

    /// <summary>Add the standard modules and the Administrator, Auditor and Viewer roles at start-up.</summary>
    public bool SeedStandard { get; set; } = true;

    /// <summary>Write an audit entry for every access check that is denied.</summary>
    public bool AuditDeniedChecks { get; set; } = true;

    /// <summary>Also for granted checks (noisy; off by default).</summary>
    public bool AuditGrantedChecks { get; set; }

    public int MaxExportRows { get; set; } = 50000;

    /// <summary>Base address of the web app for links in emails, e.g. https://piq-a360demo.purpleiq.ai.</summary>
    public string AppBaseUrl { get; set; } = "";

    /// <summary>Invitation link; {token} is replaced with the invitation token.</summary>
    public string InvitationLink { get; set; } = "/accept-invitation?token={token}";

    /// <summary>Password reset link; {token} is replaced with the token.</summary>
    public string PasswordResetLink { get; set; } = "/reset-password?token={token}";

    /// <summary>How long a password reset link works.</summary>
    public int PasswordResetMinutes { get; set; } = 60;

    /// <summary>Apply each client's audit retention policy in the background (daily).</summary>
    public bool RetentionWorkerEnabled { get; set; } = true;

    /// <summary>Retention can't be set shorter than this.</summary>
    public int MinRetentionDays { get; set; } = 30;
}

/// <summary>A page of a list and how many items match in all.</summary>
public sealed record RbacPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public static (int Page, int PageSize, int Skip) Of(int? page, int? pageSize, int defaultSize = 25, int max = 500)
    {
        var size = Math.Clamp(pageSize ?? defaultSize, 1, max);
        var number = Math.Max(1, page ?? 1);
        return (number, size, (number - 1) * size);
    }
}

/// <summary>IP addresses and CIDR ranges (IPv4 and IPv6; IPv4-mapped IPv6 addresses count as IPv4).</summary>
public static class RbacNetwork
{
    public static bool TryParseRange(string? text, out IPNetwork network)
    {
        network = default;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return false;
        if (!value.Contains('/'))
        {
            if (!IPAddress.TryParse(value, out var single)) return false;
            single = Normal(single);
            network = new IPNetwork(single, single.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128);
            return true;
        }

        return IPNetwork.TryParse(value, out network);
    }

    public static bool InAny(string? ip, IEnumerable<string> ranges)
    {
        if (ip is null || !IPAddress.TryParse(ip.Trim(), out var address)) return false;
        address = Normal(address);
        return ranges.Any(r => TryParseRange(r, out var network) && network.Contains(address));
    }

    private static IPAddress Normal(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}

/// <summary>Time zones and time windows (24 × 7, business hours, chosen days and hours).</summary>
public static class RbacTime
{
    public static TimeZoneInfo? Zone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Trim().Equals("UTC", StringComparison.OrdinalIgnoreCase)) return TimeZoneInfo.Utc;
        return TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var zone) ? zone : null;
    }

    public static bool IsZone(string? id) => Zone(id) is not null;

    public static bool TryParseClock(string? text, out TimeSpan time) =>
        TimeSpan.TryParseExact(text?.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out time) && time < TimeSpan.FromDays(1);

    /// <summary>Whether <paramref name="utc"/> falls in the window (business hours taken from the client's settings).</summary>
    public static bool Within(RbacTimeWindow? window, DateTime utc, RbacBusinessHours businessHours)
    {
        if (window is null || window.Mode == RbacTimeModes.Always) return true;
        var (days, start, end, zone) = window.Mode == RbacTimeModes.BusinessHours
            ? (businessHours.Days, businessHours.Start, businessHours.End, businessHours.TimeZone)
            : (window.Days, window.Start, window.End, window.TimeZone);
        return Within(days, start, end, zone, utc);
    }

    public static bool Within(IReadOnlyCollection<DayOfWeek> days, string? start, string? end, string? zoneId, DateTime utc)
    {
        if (!TryParseClock(start, out var from) || !TryParseClock(end, out var to)) return false;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone(zoneId) ?? TimeZoneInfo.Utc);
        var time = local.TimeOfDay;
        if (from <= to)
        {
            return days.Contains(local.DayOfWeek) && time >= from && time < to;
        }

        // Past midnight: the evening belongs to today, the early hours to the day before.
        return (days.Contains(local.DayOfWeek) && time >= from) || (days.Contains(local.AddDays(-1).DayOfWeek) && time < to);
    }

    public static string Describe(RbacTimeWindow? window) => window is null || window.Mode == RbacTimeModes.Always ? "24 × 7"
        : window.Mode == RbacTimeModes.BusinessHours ? "Business hours"
        : $"{string.Join(", ", window.Days.Select(d => d.ToString()[..3]))} {window.Start}–{window.End} {window.TimeZone ?? "UTC"}";

    /// <summary>Adds problems with a window to <paramref name="errors"/>.</summary>
    public static RbacTimeWindow? Check(RbacTimeWindow? window, string field, RbacErrors errors)
    {
        if (window is null) return null;
        var mode = RbacText.Pick(window.Mode, RbacTimeModes.All, RbacTimeModes.Always);
        if (mode.Length == 0) { errors.Add(field, $"Mode is one of {RbacText.Join(RbacTimeModes.All)}"); return null; }
        if (mode != RbacTimeModes.Custom) return new RbacTimeWindow { Mode = mode };
        var days = (window.Days ?? []).Distinct().Order().ToList();
        if (days.Count == 0) errors.Add(field, "Choose at least one day");
        if (!TryParseClock(window.Start, out var start)) errors.Add(field, "Start is HH:mm (24 h)");
        if (!TryParseClock(window.End, out var end)) errors.Add(field, "End is HH:mm (24 h)");
        else if (start == end) errors.Add(field, "Start and end can't be the same time");
        if (!IsZone(window.TimeZone)) errors.Add(field, $"Unknown time zone \"{window.TimeZone}\"");
        return new RbacTimeWindow { Mode = mode, Days = days, Start = window.Start?.Trim(), End = window.End?.Trim(), TimeZone = RbacText.Clean(window.TimeZone) ?? "UTC" };
    }
}

/// <summary>CSV and Excel files of a list (cells that a spreadsheet would run as a formula are made inert).</summary>
public static class RbacExport
{
    public static readonly string[] Formats = ["csv", "xlsx"];

    public static IResult File(string? format, string name, IReadOnlyList<string> columns, IEnumerable<string?[]> rows)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Results.File(Xlsx(name, columns, rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}-{stamp}.xlsx");
        }

        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Csv(columns, rows))).ToArray(), "text/csv", $"{name}-{stamp}.csv");
    }

    public static string Csv(IReadOnlyList<string> columns, IEnumerable<string?[]> rows)
    {
        var csv = new StringBuilder().AppendJoin(',', columns.Select(Cell)).Append("\r\n");
        foreach (var row in rows)
        {
            csv.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        }

        return csv.ToString();
    }

    public static byte[] Xlsx(string name, IReadOnlyList<string> columns, IEnumerable<string?[]> rows)
    {
        using var workbook = new ClosedXML.Excel.XLWorkbook();
        var sheet = workbook.Worksheets.Add(name.Length > 31 ? name[..31] : name);
        for (var c = 0; c < columns.Count; c++) sheet.Cell(1, c + 1).Value = columns[c];
        sheet.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++) sheet.Cell(r, c + 1).SetValue(row[c] ?? "");   // text, never a formula
            r++;
        }

        sheet.SheetView.FreezeRows(1);
        if (r > 2) sheet.Range(1, 1, r - 1, columns.Count).SetAutoFilter();
        sheet.Columns(1, columns.Count).AdjustToContents(1, Math.Min(r, 200), 8, 60);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public static string Cell(string? value)
    {
        var text = value ?? "";
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to USR- / ROL- counters.</summary>
public sealed class RbacNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault User = new("platform_rbac_user", n => $"USR-{n:D5}");
    private static readonly NumberingDefault Role = new("platform_rbac_role", n => $"ROL-{n:D3}");
    private static readonly NumberingDefault Policy = new("platform_rbac_policy", n => $"PR-{n:D2}");

    public Task<string> UserAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "RBAC User", User, clientId, cancellationToken);

    public Task<string> RoleAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "RBAC Role", Role, clientId, cancellationToken);

    public Task<string> PolicyAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "RBAC Access Policy", Policy, clientId, cancellationToken);
}

public static class RbacText
{
    private static readonly Regex CodePattern = new("^[A-Za-z0-9][A-Za-z0-9_-]{0,29}$", RegexOptions.Compiled);
    private static readonly Regex ModuleKeyPattern = new("^[a-z0-9][a-z0-9-]{0,49}$", RegexOptions.Compiled);
    private static readonly Regex ActionPattern = new("^[a-z][a-z0-9-]{0,29}$", RegexOptions.Compiled);
    private static readonly Regex FieldKeyPattern = new("^[A-Za-z][A-Za-z0-9_.-]{0,59}$", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> List(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool IsCode(string? code) => code is not null && CodePattern.IsMatch(code);

    public static bool IsModuleKey(string? key) => key is not null && ModuleKeyPattern.IsMatch(key);

    public static bool IsAction(string? action) => action is not null && ActionPattern.IsMatch(action);

    public static bool IsFieldKey(string? key) => key is not null && FieldKeyPattern.IsMatch(key);

    public static bool IsEmail(string? email) => email is not null && email.Length <= 200 && EmailPattern.IsMatch(email);

    /// <summary>The allowed value matching <paramref name="value"/> (ignoring case); <paramref name="fallback"/> when none was given; "" when it isn't allowed.</summary>
    public static string Pick(string? value, string[] allowed, string fallback) =>
        value is null ? fallback : allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";

    public static string Join(IEnumerable<string> values) => string.Join(", ", values);
}

/// <summary>Validation errors in the shape of Results.ValidationProblem.</summary>
public sealed class RbacErrors : Dictionary<string, string[]>
{
    public void Add(string field, string message) => this[field] = TryGetValue(field, out var list) ? [.. list, message] : [message];
}

/// <summary>Who did it and from where, for the audit trail.</summary>
public sealed record RbacAuditContext(string Actor, bool IsService, string? IpAddress, string? UserAgent)
{
    public static RbacAuditContext Of(PlatformCaller caller, HttpContext? context) => new(
        caller.Actor.Name, caller.Actor.IsService, context?.Connection.RemoteIpAddress?.ToString(),
        context?.Request.Headers.UserAgent.ToString() is { Length: > 0 } agent ? (agent.Length > 300 ? agent[..300] : agent) : null);

    public static readonly RbacAuditContext System = new("system (RBAC engine)", true, null, null);
}

/// <summary>Field-by-field differences between two snapshots, for audit entries.</summary>
public static class RbacChanges
{
    public static List<RbacAuditChange> Between(IReadOnlyDictionary<string, string?>? before, IReadOnlyDictionary<string, string?> after)
    {
        var changes = new List<RbacAuditChange>();
        foreach (var field in (before?.Keys ?? []).Union(after.Keys))
        {
            var old = before?.GetValueOrDefault(field);
            var now = after.GetValueOrDefault(field);
            if (!string.Equals(old, now, StringComparison.Ordinal))
            {
                changes.Add(new RbacAuditChange { Field = field, Before = old, After = now });
            }
        }

        return changes;
    }

    public static string? Text(IEnumerable<string>? values) => values is null ? null : string.Join(", ", values.Order(StringComparer.OrdinalIgnoreCase));

    public static string? Text(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Text(bool value) => value ? "Yes" : "No";
}

public sealed record RbacAuditRecord(
    string Category, string Action, string? EntityType = null, string? EntityId = null, string? EntityName = null, string? Details = null,
    List<RbacAuditChange>? Changes = null, string Outcome = RbacAuditOutcomes.Success, string? Module = null);

public sealed record RbacChainVerification(bool Valid, long Entries, long? BrokenAtSequence, string? Problem)
{
    /// <summary>First sequence checked (after entries the retention policy removed).</summary>
    public long FromSequence { get; init; } = 1;

    public long Removed { get; init; }
}

/// <summary>
/// Appends audit entries to the client's hash chain: entry n carries hash(entry n's content + hash of entry n-1). The
/// sequence number is unique per chain, so concurrent writers retry with the new last entry instead of forking the chain.
/// </summary>
public sealed class RbacAuditTrail(RbacAuditRepository audit, TimeProvider? clock = null)
{
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";

    public async Task<RbacAuditEntry> RecordAsync(RbacAuditContext context, string? clientId, RbacAuditRecord record, CancellationToken cancellationToken)
    {
        var chain = RbacAuditRepository.ChainOf(clientId);
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var at = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);   // as MongoDB keeps it, so the hash still matches when read back
        for (var attempt = 0; ; attempt++)
        {
            var last = await audit.LastAsync(chain, cancellationToken);
            var entry = new RbacAuditEntry
            {
                Chain = chain, ClientId = clientId, Sequence = (last?.Sequence ?? 0) + 1, At = at, Actor = context.Actor, ActorIsService = context.IsService,
                Category = record.Category, Action = record.Action, Outcome = record.Outcome, Module = record.Module, EntityType = record.EntityType,
                EntityId = record.EntityId, EntityName = record.EntityName, Details = record.Details, Changes = record.Changes ?? [],
                IpAddress = context.IpAddress, UserAgent = context.UserAgent, PreviousHash = last?.Hash ?? Genesis
            };
            entry.Hash = HashOf(entry);
            if (await audit.TryAppendAsync(entry, cancellationToken))
            {
                return entry;
            }

            if (attempt == 20)
            {
                throw PlatformException.Conflict("The audit log is busy; try again.");
            }
        }
    }

    /// <summary>Walks the chain from the first entry: numbering without gaps, each entry linked to the one before and its hash intact.</summary>
    public async Task<RbacChainVerification> VerifyAsync(string? clientId, CancellationToken cancellationToken)
    {
        var chain = RbacAuditRepository.ChainOf(clientId);
        var checkpoint = await audit.CheckpointAsync(chain, cancellationToken);
        long from = checkpoint?.FirstSequence ?? 1, expected = from, count = 0;
        var previous = checkpoint?.AnchorHash ?? Genesis;
        RbacChainVerification Result(bool valid, long? brokenAt, string? problem) =>
            new(valid, count, brokenAt, problem) { FromSequence = from, Removed = checkpoint?.PurgedTotal ?? 0 };
        while (true)
        {
            var page = await audit.ChainPageAsync(chain, expected - 1, 1000, cancellationToken);
            if (page.Count == 0)
            {
                // Entries before the checkpoint that are still there (a purge that stopped half way) are not checked.
                return Result(true, null, null);
            }

            foreach (var entry in page)
            {
                if (entry.Sequence != expected)
                    return Result(false, expected, $"Entry {expected} is missing.");
                if (entry.PreviousHash != previous)
                    return Result(false, entry.Sequence, $"Entry {entry.Sequence} doesn't follow entry {entry.Sequence - 1}.");
                if (HashOf(entry) != entry.Hash)
                    return Result(false, entry.Sequence, $"Entry {entry.Sequence} was changed after it was written.");

                previous = entry.Hash;
                expected++;
                count++;
            }
        }
    }

    public static string HashOf(RbacAuditEntry e)
    {
        const char S = '\u001f';
        var text = new StringBuilder()
            .Append(e.Chain).Append(S).Append(e.Sequence).Append(S).Append(e.At.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)).Append(S)
            .Append(e.Actor).Append(S).Append(e.ActorIsService).Append(S).Append(e.Category).Append(S).Append(e.Action).Append(S).Append(e.Outcome).Append(S)
            .Append(e.Module).Append(S).Append(e.EntityType).Append(S).Append(e.EntityId).Append(S).Append(e.EntityName).Append(S).Append(e.Details).Append(S)
            .Append(string.Join('\u001e', e.Changes.Select(c => $"{c.Field}\u001d{c.Before}\u001d{c.After}"))).Append(S)
            .Append(e.IpAddress).Append(S).Append(e.UserAgent).Append(S).Append(e.PreviousHash);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
