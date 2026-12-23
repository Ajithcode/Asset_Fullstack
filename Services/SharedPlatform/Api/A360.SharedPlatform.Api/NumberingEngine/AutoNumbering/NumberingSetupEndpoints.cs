using System.Globalization;
using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Bson;

namespace A360.SharedPlatform.Api.NumberingEngine.AutoNumbering;

/// <summary>
/// A counter of a numbering rule, for Number Series and Sequence Control. Status: Active; Exhausted (its period is over, or
/// the last number its padding holds was given); Reserved (its rule is not active).
/// </summary>
/// <param name="Series">What its numbers start with, e.g. "WO-S03-2026".</param>
/// <param name="Scope">"Global" or e.g. "Site: S03".</param>
/// <param name="InPeriod">The counter numbers are drawn from now (not one of an earlier year, month or day).</param>
/// <param name="End">Largest number its padding holds; none when it isn't padded.</param>
/// <param name="Current">The last number given; 0 when none.</param>
public sealed record NumberSequenceRow(
    string RuleId, string Counter, string RuleName, string Module, string Series, string Scope, bool InPeriod, long Start, long? End, long Current,
    DateTime? LastIssuedAt, bool Locked, string Status);

/// <param name="Counter">The counter's name; none: the one the rule's next number is drawn from.</param>
/// <param name="Locked">For the lock call only.</param>
public sealed record NumberSequenceRequest(string? RuleId, string? Counter = null, bool? Locked = null);

public sealed record SaveNumberPrefixRequest(string? Module, string? Prefix, string? Suffix, string? Separator);

public sealed record NumberPrefixRow(string Id, string Module, string Prefix, string Suffix, string Separator);

/// <summary>The Settings tab. On save, a field left out stays as it is.</summary>
public sealed record NumberingSettingsView(
    int? PaddingLength, string? ResetPolicy, string? SequenceScope, int? AlertPercent, bool? AllowManualOverride, bool? LockAfterGeneration, bool? GapFree,
    bool? NotifyOnReset);

public sealed record NumberingAuditRow(DateTime? At, string? By, string Action, string Target, string Detail);

/// <summary>
/// The other tabs of the Numbering Engine screens: Number Series and Sequence Control (/sequences), Prefixes &amp; Suffixes
/// (/prefixes), Reset &amp; Audit (/audit) and Settings (/settings). Shared Platform Services permissions.
/// </summary>
public static partial class NumberingSetupEndpoints
{
    private const int AuditLimit = 500;
    private static readonly string[] Separators = ["-", "/", "_", ""];

    [GeneratedRegex(@"[-_/.]?\{(#+|SEQ(:\d+)?)\}", RegexOptions.IgnoreCase)]
    private static partial Regex SequenceToken();

    [GeneratedRegex(@"^[A-Z0-9\-_/.#]{0,20}$")]
    private static partial Regex Affix();

    public static void MapNumberingSetupEndpoints(this IEndpointRouteBuilder routes)
    {
        var sequences = routes.MapGroup("/api/numbering-engine/sequences").WithTags("Numbering Engine · Sequence Control");
        sequences.MapGet("", SequencesAsync).WithName("GetNumberSequences");
        sequences.MapPost("/skip", SkipAsync).WithName("SkipNumber");
        sequences.MapPost("/reset", ResetAsync).WithName("ResetNumberSequence");
        sequences.MapPost("/lock", LockAsync).WithName("LockNumberSequence");

        var prefixes = routes.MapGroup("/api/numbering-engine/prefixes").WithTags("Numbering Engine · Prefixes & Suffixes");
        prefixes.MapGet("", PrefixesAsync).WithName("GetNumberPrefixes");
        prefixes.MapPost("", CreatePrefixAsync).WithName("CreateNumberPrefix");
        prefixes.MapDelete("/{id}", DeletePrefixAsync).WithName("DeleteNumberPrefix");

        routes.MapGet("/api/numbering-engine/audit", AuditAsync).WithTags("Numbering Engine · Reset & Audit").WithName("GetNumberingAudit");

        var settings = routes.MapGroup("/api/numbering-engine/settings").WithTags("Numbering Engine · Settings");
        settings.MapGet("", SettingsAsync).WithName("GetNumberingSettings");
        settings.MapPut("", SaveSettingsAsync).WithName("SaveNumberingSettings");
    }

    // ----- Number Series, Sequence Control -----

    internal static Task<IResult> SequencesAsync(
        HttpContext context, NumberFormatRepository formats, NumberingService numbering, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken,
            async caller => Results.Ok(await RowsAsync(caller.ClientId, formats, numbering, cancellationToken)), A360Actions.View);

    /// <summary>Every counter of the visible rules, and for an active rule the one its next number comes from even before its first number.</summary>
    internal static async Task<IReadOnlyList<NumberSequenceRow>> RowsAsync(
        string? clientId, NumberFormatRepository formats, NumberingService numbering, CancellationToken cancellationToken)
    {
        var rows = new List<NumberSequenceRow>();
        foreach (var format in (await formats.SearchAsync(clientId, null, null, null, null, cancellationToken)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            var active = format.Status == NumberFormatStatus.Active;
            var counters = (await formats.CountersAsync(format.Id, cancellationToken)).ToList();
            var local = NumberFormatTemplate.Local(DateTime.UtcNow, format.TimeZone);
            var period = NumberFormatTemplate.Period(format.ResetFrequency, local);
            if (active && await numbering.PeekFormatAsync(format.ToBsonDocument(), null, cancellationToken) is { CounterName: { } next }
                && counters.All(c => c.Name != next))
            {
                counters.Insert(0, NumberFormatRepository.CounterOf(format.Id, next, 0, null));
            }

            var step = Math.Max(1, format.IncrementBy);
            var digits = format.PaddingLength ?? NumberFormatTemplate.SequenceDigits(format.Pattern);
            long? end = digits is { } d ? (long)Math.Pow(10, Math.Clamp(d, 1, 18)) - 1 : null;
            foreach (var counter in counters)
            {
                var current = counter.Value > 0 ? format.StartNumber + (counter.Value - 1) * step : 0;
                var inPeriod = counter.Period == period;
                rows.Add(new NumberSequenceRow(
                    format.Id, counter.Name, format.Name, format.Module, SeriesOf(format, counter, inPeriod ? local : DateOf(counter.Period) ?? local), ScopeOf(counter.Context),
                    inPeriod, format.StartNumber, end, current, counter.LastIssuedAt, format.LockedCounters.Contains(counter.Name),
                    !inPeriod || current >= end ? "Exhausted" : active ? "Active" : "Reserved"));
            }
        }

        return rows;
    }

    /// <summary>Leaves out the next number of the sequence.</summary>
    internal static Task<IResult> SkipAsync(
        NumberSequenceRequest request, HttpContext context, NumberFormatRepository formats, NumberFormatCommands commands, NumberingService numbering,
        NumberingAudit audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (format, counter) = await UnlockedAsync(request, commands, numbering, caller, cancellationToken);
            var value = await formats.AdvanceCounterAsync(counter, cancellationToken);
            var skipped = format.StartNumber + (value - 1) * Math.Max(1, format.IncrementBy);
            await audit.AddAsync(caller, "Number Skipped", format.Name, $"{LabelOf(format, counter)}: {skipped}", cancellationToken);
            await eventLogger.LogAsync(NumberFormatCommands.Entity, format.Id, $"{format.Code} counter {counter}: skipped {skipped}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { Skipped = skipped });
        }, A360Actions.Edit);

    /// <summary>Starts the sequence again at the rule's starting number. Numbers it gave in this period will be given again.</summary>
    internal static Task<IResult> ResetAsync(
        NumberSequenceRequest request, HttpContext context, NumberFormatRepository formats, NumberFormatCommands commands, NumberingService numbering,
        NumberingAudit audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (format, counter) = await UnlockedAsync(request, commands, numbering, caller, cancellationToken);
            await formats.SetCounterAsync(counter, 1, cancellationToken);
            await audit.AddAsync(caller, "Sequence Reset", format.Name, $"{LabelOf(format, counter)} reset to {format.StartNumber}", cancellationToken);
            await eventLogger.LogAsync(NumberFormatCommands.Entity, format.Id, $"{format.Code} counter {counter}: reset to {format.StartNumber}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { Next = format.StartNumber });
        }, A360Actions.Edit);

    /// <summary>Locks a sequence against skipping and resetting (records still get their numbers), or unlocks it.</summary>
    internal static Task<IResult> LockAsync(
        NumberSequenceRequest request, HttpContext context, NumberFormatRepository formats, NumberFormatCommands commands, NumberingService numbering,
        NumberingAudit audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (format, counter) = await FindAsync(request, commands, numbering, caller, cancellationToken);
            var locked = request.Locked ?? true;
            await formats.SetLockedAsync(format.Id, counter, locked, cancellationToken);
            await audit.AddAsync(caller, locked ? "Sequence Locked" : "Sequence Unlocked", format.Name, LabelOf(format, counter), cancellationToken);
            await eventLogger.LogAsync(NumberFormatCommands.Entity, format.Id, $"{format.Code} counter {counter} {(locked ? "locked" : "unlocked")}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { Locked = locked });
        }, A360Actions.Edit);

    private static async Task<(NumberFormat Format, string Counter)> UnlockedAsync(
        NumberSequenceRequest request, NumberFormatCommands commands, NumberingService numbering, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var found = await FindAsync(request, commands, numbering, caller, cancellationToken);
        return found.Format.LockedCounters.Contains(found.Counter)
            ? throw PlatformException.Conflict($"{found.Format.Name} ({LabelOf(found.Format, found.Counter)}) is locked; unlock it first")
            : found;
    }

    private static async Task<(NumberFormat Format, string Counter)> FindAsync(
        NumberSequenceRequest request, NumberFormatCommands commands, NumberingService numbering, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (NumberingText.Clean(request.RuleId) is not { } id || await commands.EditableAsync(id, caller, cancellationToken) is not { } format)
        {
            throw PlatformException.NotFound("Numbering rule not found");
        }

        if (NumberingText.Clean(request.Counter) is not { } counter)
        {
            return (format, (await numbering.PeekFormatAsync(format.ToBsonDocument(), null, cancellationToken)).CounterName!);
        }

        // Only this rule's own counters: the collection holds every module's.
        var prefix = $"numbering-format:{format.Id}";
        return counter == prefix || (counter.StartsWith(prefix + ":", StringComparison.Ordinal) && counter.Length <= 300)
            ? (format, counter)
            : throw PlatformException.Invalid("The sequence isn't one of this rule");
    }

    private static string LabelOf(NumberFormat format, string counter)
    {
        var parsed = NumberFormatRepository.CounterOf(format.Id, counter, 0, null);
        return parsed.Period is null ? ScopeOf(parsed.Context) : $"{ScopeOf(parsed.Context)}, {parsed.Period}";
    }

    /// <summary>"site=S03" → "Site: S03".</summary>
    private static string ScopeOf(string? context) => string.IsNullOrEmpty(context)
        ? NumberFormatTemplate.Scopes.Global
        : string.Join(", ", ContextOf(context).Select(c => $"{c.Key switch
        {
            "site" => "Site", "wh" => "Warehouse", "org" => "Organization", "dept" => "Department", "type" => "Type", _ => c.Key
        }}: {c.Value}"));

    private static Dictionary<string, string> ContextOf(string? context) =>
        (context ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);

    private static string SeriesOf(NumberFormat format, NumberFormatCounter counter, DateTime date)
    {
        var values = NumberFormatTemplate.ContextValues(format.Pattern, ContextOf(counter.Context), format.ContextDefaults);
        return NumberFormatTemplate.Render(SequenceToken().Replace(format.Pattern, ""), format.Prefix, 0, date, values).Trim('-', '_', '/', '.');
    }

    private static DateTime? DateOf(string? period) =>
        period is not null && DateTime.TryParseExact(period.Length == 4 ? period + "0101" : period.Length == 6 ? period + "01" : period, "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    // ----- Prefixes & Suffixes -----

    internal static Task<IResult> PrefixesAsync(
        HttpContext context, NumberPrefixRepository prefixes, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken,
            async caller => Results.Ok((await prefixes.ListAsync(caller.ClientId, cancellationToken)).Select(Row)), A360Actions.View);

    internal static Task<IResult> CreatePrefixAsync(
        SaveNumberPrefixRequest request, HttpContext context, NumberPrefixRepository prefixes, NumberingAudit audit, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            var module = NumberingText.Clean(request.Module);
            if (module is null || module.Length > 80) errors["Module"] = ["Module is required (at most 80 characters)"];
            var prefix = NumberingText.Clean(request.Prefix)?.ToUpperInvariant();
            if (prefix is null || !Affix().IsMatch(prefix)) errors["Prefix"] = ["Prefix is required: letters, digits and - _ / . # (at most 20)"];
            var suffix = NumberingText.Clean(request.Suffix)?.ToUpperInvariant() ?? "";
            if (!Affix().IsMatch(suffix)) errors["Suffix"] = ["Suffix: letters, digits and - _ / . # (at most 20)"];
            var separator = request.Separator?.Trim() ?? "-";
            if (!Separators.Contains(separator)) errors["Separator"] = ["Separator is -, /, _ or none"];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            if ((await prefixes.ListAsync(caller.ClientId, cancellationToken)).Any(p => p.Prefix == prefix && p.Module.Equals(module, StringComparison.OrdinalIgnoreCase)))
            {
                return Results.Conflict(new { message = $"{module} already has the prefix {prefix}." });
            }

            var now = DateTime.UtcNow;
            var item = await prefixes.CreateAsync(new NumberPrefix
            {
                Module = module!, Prefix = prefix!, Suffix = suffix, Separator = separator, ClientId = caller.ClientId, TenantId = caller.TenantId,
                CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            }, cancellationToken);
            await audit.AddAsync(caller, "Prefix Added", item.Module, $"{prefix}{separator}000001{suffix}", cancellationToken);
            await eventLogger.LogAsync("NumberPrefix", item.Id, $"{prefix} · {module}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/numbering-engine/prefixes/{item.Id}", Row(item));
        }, A360Actions.Create);

    internal static Task<IResult> DeletePrefixAsync(
        string id, HttpContext context, NumberPrefixRepository prefixes, NumberingAudit audit, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await prefixes.GetAsync(id, caller.ClientId, cancellationToken) is not { } item) return Results.NotFound();
            item.IsDeleted = true;
            item.UpdatedAt = DateTime.UtcNow;
            item.UpdatedBy = caller.Actor.Name;
            await prefixes.UpdateAsync(item.Id, item, cancellationToken);
            await audit.AddAsync(caller, "Prefix Removed", item.Module, item.Prefix, cancellationToken);
            await eventLogger.LogAsync("NumberPrefix", item.Id, $"{item.Prefix} · {item.Module}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static NumberPrefixRow Row(NumberPrefix p) => new(p.Id, p.Module, p.Prefix, p.Suffix, p.Separator);

    // ----- Reset & Audit -----

    internal static Task<IResult> AuditAsync(
        HttpContext context, NumberingAuditRepository entries, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await entries.LatestAsync(caller.ClientId, AuditLimit, cancellationToken))
                .Select(e => new NumberingAuditRow(e.CreatedAt, e.CreatedBy, e.Action, e.Target, e.Detail))), A360Actions.View);

    // ----- Settings -----

    internal static Task<IResult> SettingsAsync(
        HttpContext context, NumberingSettingsRepository settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(View(await settings.GetForAsync(caller.ClientId, cancellationToken) ?? new NumberingSettings())), A360Actions.View);

    internal static Task<IResult> SaveSettingsAsync(
        NumberingSettingsView request, HttpContext context, NumberingSettingsRepository settings, NumberingAudit audit, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var saved = await settings.GetForAsync(caller.ClientId, cancellationToken);
            var item = saved ?? new NumberingSettings { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };

            var errors = new Dictionary<string, string[]>();
            var padding = request.PaddingLength ?? item.PaddingLength;
            if (padding is < 1 or > 18) errors["PaddingLength"] = ["The padding length is 1 to 18 digits"];
            var reset = Pick(NumberResetFrequencies.All, request.ResetPolicy ?? item.ResetPolicy);
            if (reset is null) errors["ResetPolicy"] = [$"Reset policy is one of {string.Join(", ", NumberResetFrequencies.All)}"];
            var scope = Pick(NumberFormatTemplate.Scopes.All, request.SequenceScope ?? item.SequenceScope);
            if (scope is null) errors["SequenceScope"] = [$"Sequence scope is one of {string.Join(", ", NumberFormatTemplate.Scopes.All)}"];
            var alert = request.AlertPercent ?? item.AlertPercent;
            if (alert is < 1 or > 100) errors["AlertPercent"] = ["The utilisation alert is 1 to 100 %"];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            item.PaddingLength = padding;
            item.ResetPolicy = reset!;
            item.SequenceScope = scope!;
            item.AlertPercent = alert;
            item.AllowManualOverride = request.AllowManualOverride ?? item.AllowManualOverride;
            item.LockAfterGeneration = request.LockAfterGeneration ?? item.LockAfterGeneration;
            item.GapFree = request.GapFree ?? item.GapFree;
            item.NotifyOnReset = request.NotifyOnReset ?? item.NotifyOnReset;
            item.UpdatedAt = now;
            item.UpdatedBy = caller.Actor.Name;
            if (saved is null) item = await settings.CreateAsync(item, cancellationToken);
            else await settings.UpdateAsync(item.Id, item, cancellationToken);

            await audit.AddAsync(caller, "Settings Updated", "Numbering Settings", $"Padding {padding}, reset {reset}, scope {scope}", cancellationToken);
            await eventLogger.LogAsync("NumberingSettings", item.Id, "Numbering settings", EventAction.Updated, cancellationToken);
            return Results.Ok(View(item));
        }, A360Actions.Edit);

    private static string? Pick(string[] all, string value) => all.FirstOrDefault(x => x.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));

    private static NumberingSettingsView View(NumberingSettings s) => new(
        s.PaddingLength, s.ResetPolicy, s.SequenceScope, s.AlertPercent, s.AllowManualOverride, s.LockAfterGeneration, s.GapFree, s.NotifyOnReset);
}
