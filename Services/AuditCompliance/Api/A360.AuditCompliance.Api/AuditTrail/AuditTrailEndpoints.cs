using System.Text.RegularExpressions;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Repository.AuditTrail;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.AuditTrail.AuditTrailSchedule>;

namespace A360.AuditCompliance.Api.AuditTrail;

/// <param name="Tab">log (default), access, changes, login or reports; reports has the same events as log.</param>
/// <param name="From">First day, yyyy-MM-dd, in the company's time zone.</param>
/// <param name="To">Last day, included.</param>
public sealed record AuditTrailFilter(string? Tab, string? Search, string? Module, string? Action, string? User, string? From, string? To);

/// <summary>The tabs' lists, the detail panel, the figures and the exports.</summary>
public static partial class AuditTrailEndpoints
{
    private const int MaxExport = 50_000;
    private const int TopUsers = 6;

    /// <summary>The tabs and the group of events each shows.</summary>
    public static readonly (string Key, string Label, string? Group)[] Tabs =
        [("log", "Audit Log", null), ("access", "Access Log", "access"), ("changes", "Data Changes", "change"), ("login", "Login Activities", "login"), ("reports", "Reports", null)];

    private static readonly string[] Modules = ["Asset", "Maintenance", "Compliance", "Inspection", "Permit", "User & Access", "Configuration", "Inventory", "System"];
    private static readonly string[] Actions = ["Create", "Update", "Delete", "Approve", "Complete", "View", "Export", "Login", "Logout", "Failed Login", "Auto"];
    private static readonly string[] Headers = ["Event ID", "Timestamp", "User", "Module", "Action", "Record / Asset", "Details", "IP Address", "Device", "Changes"];

    public static void MapAuditTrailEvents(this RouteGroupBuilder module)
    {
        module.MapGet("", ListAsync);
        module.MapGet("/options", OptionsAsync);
        module.MapGet("/summary", SummaryAsync);
        module.MapGet("/reports", ReportsAsync);
        module.MapGet("/export", ExportAsync).LogsExport("AuditTrail", "Audit trail");
        module.MapGet("/{key}", async (string key, AuditTrailRepository trail, Store store, CancellationToken token) => Show(await FindAsync(key, trail, store, token), store.Clock));
    }

    private static async Task<object> ListAsync([AsParameters] AuditTrailFilter filter, int? page, int? pageSize, AuditTrailRepository trail, Store store, CancellationToken cancellationToken)
    {
        var query = Query(filter, store);
        var total = await TotalAsync(trail, query, store, cancellationToken);
        var size = Math.Clamp(pageSize ?? 8, 1, 200);
        var current = Math.Clamp(page ?? 1, 1, Math.Max(1, (total + size - 1) / size));
        var rows = total == 0 ? [] : await trail.ListAsync(query, (current - 1) * size, size, cancellationToken);
        return new { Rows = rows.Select(e => Show(e, store.Clock)), Total = total, Page = current, PageSize = size };
    }

    /// <summary>The screen's modules and actions, then any others that occur, and everybody who did something.</summary>
    private static async Task<object> OptionsAsync(AuditTrailRepository trail, Store store, CancellationToken cancellationToken)
    {
        var used = await trail.CountAsync(Everything(store), store.Clock.Zone, ["module", "action", "user"], cancellationToken);
        return new
        {
            Tabs = Tabs.Select(t => new { t.Key, t.Label }), Modules = With(Modules, used.Select(u => u.Module)), Actions = With(Actions, used.Select(u => u.Action)), Users = With([], used.Select(u => u.User)),
            AuditTrailScheduleEndpoints.Frequencies, AuditTrailScheduleEndpoints.Formats, AuditTrailScheduleEndpoints.Retentions
        };

        static List<string> With(string[] known, IEnumerable<string?> found) =>
            [.. known, .. found.OfType<string>().Where(f => f.Length > 0).Except(known, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The figures above the tabs: of all events, or of the header's dates. Today's events are always today's.</summary>
    private static async Task<object> SummaryAsync(string? from, string? to, AuditTrailRepository trail, Store store, CancellationToken cancellationToken)
    {
        var clock = store.Clock;
        var kinds = await trail.CountAsync(Query(new AuditTrailFilter(null, null, null, null, null, from, to), store), clock.Zone, ["kind"], cancellationToken);
        var today = await TotalAsync(trail, Everything(store) with { From = clock.StartOf(clock.Today), Until = clock.StartOf(clock.Today.AddDays(1)) }, store, cancellationToken);
        var total = kinds.Sum(k => k.Count);
        return new { Total = total, User = Of("user"), System = Of("system"), Security = Of("security"), Today = today };

        object Of(string kind)
        {
            var count = kinds.Where(k => k.Kind == kind).Sum(k => k.Count);
            return new { Count = count, Percent = total == 0 ? 0 : Math.Round(count * 100.0 / total, 1) };
        }
    }

    /// <summary>The Reports tab: the filtered events by module, type, day and user.</summary>
    private static async Task<object> ReportsAsync([AsParameters] AuditTrailFilter filter, AuditTrailRepository trail, Store store, CancellationToken cancellationToken)
    {
        var counts = await trail.CountAsync(Query(filter, store), store.Clock.Zone, ["module", "kind", "day", "user"], cancellationToken);
        int Of(Func<TrailCount, bool> which) => counts.Where(which).Sum(c => c.Count);
        return new
        {
            Total = Of(_ => true),
            Modules = Modules.Concat(counts.Select(c => c.Module).OfType<string>().Except(Modules).Order(StringComparer.OrdinalIgnoreCase)).Select(m => new { Module = m, Count = Of(c => c.Module == m) }),
            Types = new[] { ("user", "User Actions"), ("system", "System Actions"), ("security", "Security Events") }.Select(t => new { Kind = t.Item1, Name = t.Item2, Count = Of(c => c.Kind == t.Item1) }),
            Daily = counts.Where(c => c.Day is not null).GroupBy(c => c.Day).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new { Date = g.Key, All = g.Sum(c => c.Count), Security = g.Where(c => c.Kind == "security").Sum(c => c.Count) }),
            TopUsers = counts.Where(c => c.User is not null).GroupBy(c => c.User).Select(g => new { Name = g.Key, Count = g.Sum(c => c.Count) })
                .OrderByDescending(u => u.Count).ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase).Take(TopUsers)
        };
    }

    /// <param name="codes">Only these events, by key or event ID, separated by commas; the filters then don't matter.</param>
    private static async Task<IResult> ExportAsync([AsParameters] AuditTrailFilter filter, string? codes, AuditTrailRepository trail, Store store, CancellationToken cancellationToken)
    {
        var events = new List<TrailEvent>();
        var name = "audit-trail";
        if (AuditText.Set(codes) is { Count: > 0 } wanted)
        {
            if (wanted.Count > 200) throw AuditProblem.Invalid("codes", "At most 200 events can be picked; use the filters for more");
            foreach (var key in wanted) events.Add(await FindAsync(key, trail, store, cancellationToken));
            events = [.. events.DistinctBy(e => e.Event.Id).OrderByDescending(e => e.Event.CreatedAt)];
            if (events.Count == 1) name = NumberOf(events[0].Event, store.Clock);
        }
        else
        {
            var query = Query(filter, store);
            // Refused rather than cut short: a trail with events missing must not look complete.
            if (await TotalAsync(trail, query, store, cancellationToken) is > MaxExport and var total) throw AuditProblem.Invalid("From", $"{total} events are too many for one file (at most {MaxExport}). Choose a shorter period.");
            events = await trail.ListAsync(query, 0, MaxExport, cancellationToken);
        }

        var mask = (await store.SettingsAsync(cancellationToken)).TrailMaskIp;
        return AuditText.Csv(name, Headers, events.Select(e => (IReadOnlyList<object?>)
        [
            NumberOf(e.Event, store.Clock), e.Event.CreatedAt is { } at ? store.Clock.Local(at).ToString("yyyy-MM-dd HH:mm:ss") : null, e.User, e.Module, e.Action, RecordOf(e.Event), DetailsOf(e.Event),
            mask ? Mask(e.Event.IpAddress) : e.Event.IpAddress, DeviceOf(e), null
        ]));
    }

    private static async Task<int> TotalAsync(AuditTrailRepository trail, TrailQuery query, Store store, CancellationToken cancellationToken) =>
        (await trail.CountAsync(query, store.Clock.Zone, [], cancellationToken)).Sum(c => c.Count);

    /// <summary>By key or by event ID.</summary>
    private static async Task<TrailEvent> FindAsync(string key, AuditTrailRepository trail, Store store, CancellationToken cancellationToken)
    {
        var text = key.Trim();
        var isKey = MongoObjectId.IsValid(text);
        if (!isKey && TrailNumber.EndOf(text) is null) throw AuditProblem.NotFound($"There is no event {key}.");
        var query = Everything(store) with { Ids = isKey ? [text] : null, Search = isKey ? null : text };
        var found = await trail.ListAsync(query, 0, 10, cancellationToken);
        if (!isKey) found = found.FindAll(e => AuditText.Same(NumberOf(e.Event, store.Clock), text));
        if (found.Count > 1) throw AuditProblem.Conflict($"More than one event has the ID {key}. Use its key.");
        return found.Count == 1 ? found[0] : throw AuditProblem.NotFound($"There is no event {key}.");
    }

    /// <summary>Events carry no site or category, so somebody limited to some of them only sees what they did themselves.</summary>
    private static TrailQuery Everything(Store store) => new(store.Caller.ClientId, store.Caller.IsLimited ? store.Caller.UserName : null);

    private static TrailQuery Query(AuditTrailFilter filter, Store store)
    {
        var form = new Form();
        var tab = form.Pick(filter.Tab, "Tab", "Tab", [.. Tabs.Select(t => t.Key)], "log");
        var from = form.Day(filter.From, "From");
        var to = form.Day(filter.To, "To");
        if (from > to) form.Error("To", "To can't be before From");
        var search = form.Text(filter.Search, "Search", "Search");
        form.Check();
        return Everything(store) with
        {
            Group = Tabs.First(t => t.Key == tab).Group, From = from is { } first ? store.Clock.StartOf(first) : null, Until = to is { } last ? store.Clock.StartOf(last.AddDays(1)) : null,
            Module = AuditText.Wanted(filter.Module), Action = AuditText.Wanted(filter.Action), User = AuditText.Wanted(filter.User), Search = search
        };
    }

    private static object Show(TrailEvent e, ComplianceClock clock) => new
    {
        Key = e.Event.Id, Id = NumberOf(e.Event, clock), Ts = e.Event.CreatedAt is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : (long?)null,
        e.User, e.Module, e.Action, Record = RecordOf(e.Event), Details = DetailsOf(e.Event), Ip = e.Event.IpAddress, Device = DeviceOf(e), e.Kind, e.Group,
        // The log doesn't keep what fields were before and after, so there is nothing to compare yet.
        Changes = Array.Empty<object>()
    };

    private static string NumberOf(EventLog e, ComplianceClock clock) => TrailNumber.Of(e.Id, e.CreatedAt is { } at ? clock.Local(at).Year : 0);

    /// <summary>The record's number; its name when all there is besides is a database id.</summary>
    private static string? RecordOf(EventLog e) => AuditText.Clean(e.EntityId) is { } id && !MongoObjectId.IsValid(id) ? id : AuditText.Clean(e.EntityName) ?? AuditText.Clean(e.EntityId);

    private static string DetailsOf(EventLog e)
    {
        var text = AuditText.Clean(e.Details) ?? AuditClassifier.EventNameOf(e.EntityType, e.Action, e.EntityName);
        return AuditText.Clean(e.Reason) is { } reason ? $"{text} (Reason: {reason})" : text;
    }

    private static string? DeviceOf(TrailEvent e) => e.User == AuditTrailRepository.SystemUser ? "Scheduler Service" : Device(e.Event.UserAgent);

    /// <summary>"Web Browser (Chrome, Windows)" or "Mobile App (Android)"; null when the event has no device, the text itself when it is something else.</summary>
    public static string? Device(string? userAgent)
    {
        if (AuditText.Clean(userAgent) is not { } agent) return null;
        bool Has(string text) => agent.Contains(text, StringComparison.OrdinalIgnoreCase);
        var os = Has("Windows") ? "Windows" : Has("iPhone") || Has("iPad") || Has("CFNetwork") ? "iOS" : Has("Android") || Has("okhttp") ? "Android" : Has("Mac OS X") ? "macOS" : Has("CrOS") ? "ChromeOS" : Has("Linux") ? "Linux" : null;
        if (Has("okhttp") || Has("CFNetwork") || Has("Dart/")) return os is null ? "Mobile App" : $"Mobile App ({os})";
        var browser = Has("Edg") ? "Edge" : Has("OPR/") ? "Opera" : Has("Firefox/") || Has("FxiOS/") ? "Firefox" : Has("Chrome/") || Has("CriOS/") ? "Chrome" : Has("Safari/") ? "Safari" : null;
        return browser is not null ? $"Web Browser ({(os is null ? browser : $"{browser}, {os}")})" : agent.Length <= 60 ? agent : agent[..60];
    }

    /// <summary>The first half stays: "10.20.x.x", "2001:db8:x".</summary>
    public static string? Mask(string? ip) => ip is null ? null : ip.Contains(':') ? string.Join(':', ip.Split(':').Take(2)) + ":x" : LastTwo().Replace(ip, ".x.x");

    [GeneratedRegex(@"\.[0-9]+\.[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex LastTwo();
}
