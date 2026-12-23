using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Bson;

namespace A360.SharedPlatform.Api.NumberingEngine.ConfigurableFormat;

public sealed record SaveNumberFormatRequest(
    string? Code,
    string? Name,
    string? Description,
    string? Status,
    string? Module,
    string? RecordType,
    string? Pattern,
    string? Prefix,
    long? StartNumber,
    int? IncrementBy,
    string? ResetFrequency,
    string? TimeZone,
    Dictionary<string, string>? ContextDefaults,
    bool? SharedCounter,
    int? PaddingLength = null,
    string? SequenceScope = null,
    string? SiteCode = null,
    IReadOnlyList<FormatSegment>? Segments = null,
    string? StartFrom = null,
    bool? LeadingZeros = null,
    bool? AllowManualOverride = null,
    bool? LockAfterGeneration = null);

/// <summary>Try a pattern without saving it: the first numbers it would give.</summary>
public sealed record PreviewNumberFormatRequest(
    string? Pattern, string? Prefix, long? StartNumber, int? IncrementBy, string? TimeZone, Dictionary<string, string>? ContextDefaults,
    Dictionary<string, string>? Context, int? Count, int? PaddingLength = null, string? SiteCode = null, IReadOnlyList<FormatSegment>? Segments = null);

/// <summary>Optional name / module / entity of a copy (default: "{name} (Copy)", same module and entity).</summary>
public sealed record DuplicateNumberingRuleRequest(string? Name, string? Module, string? Entity, string? Status = null);

/// <summary>Sets where a counter of the format carries on: the {SEQ} value the next number gets.</summary>
public sealed record SetNumberFormatCounterRequest(long? NextSequence, Dictionary<string, string>? Context, bool? AllowLower);

/// <summary>
/// Configurable Format: number formats as token patterns, one active per module + record type (Shared Platform Services
/// permissions). An active format numbers that record type for every service at once; set it Inactive to go back to
/// the Administration sequence or the module's own default.
/// </summary>
public static class ConfigurableFormatEndpoints
{
    private const string Entity = "NumberFormat";
    private const long MaxStart = 1_000_000_000_000_000;

    public static void MapConfigurableFormatEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/numbering-engine/formats").WithTags("Numbering Engine · Configurable Format");
        group.MapGet("", SearchAsync).WithName("GetNumberFormats");
        group.MapGet("/templates", TemplatesAsync).WithName("GetNumberFormatTemplates");
        group.MapGet("/options", OptionsAsync).WithName("GetNumberFormatOptions");
        group.MapGet("/tokens", () => Results.Ok(NumberingTokens.All)).WithName("GetNumberFormatTokens");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewNumberFormat");
        group.MapGet("/{id}", GetAsync).WithName("GetNumberFormat");
        group.MapPost("", CreateAsync).WithName("CreateNumberFormat");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateNumberFormat");
        group.MapPost("/{id}/duplicate", DuplicateAsync).WithName("DuplicateNumberFormat");
        group.MapPost("/{id}/activate", (string id, HttpContext context, NumberFormatCommands commands, NumberingService numbering, ICurrentUserAccessor currentUser,
            ICallerAccessProvider access, CancellationToken cancellationToken) =>
            SetStatusAsync(id, NumberFormatStatus.Active, context, commands, numbering, currentUser, access, cancellationToken)).WithName("ActivateNumberFormat");
        group.MapPost("/{id}/deactivate", (string id, HttpContext context, NumberFormatCommands commands, NumberingService numbering, ICurrentUserAccessor currentUser,
            ICallerAccessProvider access, CancellationToken cancellationToken) =>
            SetStatusAsync(id, NumberFormatStatus.Inactive, context, commands, numbering, currentUser, access, cancellationToken)).WithName("DeactivateNumberFormat");
        group.MapPut("/{id}/counter", SetCounterAsync).WithName("SetNumberFormatCounter");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteNumberFormat");
    }

    private static Task<IResult> SearchAsync(
        string? module, string? recordType, string? status, string? search, HttpContext context, NumberFormatRepository formats,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await formats.SearchAsync(caller.ClientId, module, recordType, status, search, cancellationToken)), A360Actions.View);

    /// <summary>Format Templates (left list of Configurable Format): name, module, status and preview, searchable.</summary>
    private static Task<IResult> TemplatesAsync(
        string? search, string? module, string? status, HttpContext context, NumberFormatRepository formats, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = await formats.SearchAsync(caller.ClientId, module, null, status, search, cancellationToken);
            var items = list.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(f => NumberingViews.Rule(f, null)).Select(v => new
            {
                v.Id, v.Code, Name = v.RuleName, v.Module, v.Entity, v.Status, v.NumberFormat, v.FormatPreview, v.Shared
            }).ToList();
            return Results.Ok(new { Items = items, Total = items.Count });
        }, A360Actions.View);

    private static Task<IResult> OptionsAsync(
        HttpContext context, NumberingCatalog catalog, NumberFormatRepository formats, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Statuses = NumberFormatStatus.All,
            ResetFrequencies = NumberResetFrequencies.All,
            SequenceScopes = NumberFormatTemplate.Scopes.All,
            NumberFormatTemplate.Tokens,
            AvailableTokens = NumberingTokens.All,
            SegmentTypes = new[] { FormatSegments.Text, FormatSegments.Token, FormatSegments.Sequence },
            StartFrom = new[] { new { Value = "blank", Label = $"Blank format ({NumberFormatCommands.BlankPattern})" } }
                .Concat((await formats.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken))
                    .Select(f => new { Value = f.Id, Label = $"{f.Name} ({f.Pattern})" })),
            NumberFormatTemplate.MaxLength,
            Examples = new[] { "WO-{YYYY}-{SEQ:5}", "{PREFIX}/{YY}{MM}/{SEQ:4}", "INS-{CTX:site}-{YYYY}-{SEQ:4}", "PO{YY}Q{Q}-{SEQ:6}" },
            RecordTypes = (await catalog.RecordTypesAsync(caller.ClientId, cancellationToken)).Select(t => new { t.Module, t.RecordType, t.Example })
        }), A360Actions.View);

    private static Task<IResult> PreviewAsync(
        PreviewNumberFormatRequest request, HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, _ => Task.FromResult(Preview(request)));

    private static IResult Preview(PreviewNumberFormatRequest request)
    {
        var defaults = Clean(request.ContextDefaults);
        if (NumberingText.Clean(request.SiteCode) is { } siteCode) defaults["site"] = siteCode;
        var pattern = NumberingText.Clean(request.Pattern) ?? (request.Segments is { Count: > 0 } segments ? FormatSegments.Build(segments) : null);
        var errors = NumberFormatTemplate.Check(pattern, request.Prefix, defaults);
        if (request.PaddingLength is < 1 or > 18) errors.Add("The padding length is 1 to 18 digits.");
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Pattern"] = errors.ToArray() });
        }

        var local = NumberFormatTemplate.Local(DateTime.UtcNow, request.TimeZone);
        var values = NumberFormatTemplate.ContextValues(pattern!, NumberingText.Context(request.Context), defaults);
        var start = Math.Max(0, request.StartNumber ?? 1);
        var step = Math.Clamp(request.IncrementBy ?? 1, 1, 1000);
        var numbers = Enumerable.Range(0, Math.Clamp(request.Count ?? 3, 1, 20))
            .Select(i => NumberFormatTemplate.Render(pattern!, request.Prefix, start + i * step, local, values, request.PaddingLength)).ToList();
        return Results.Ok(new
        {
            Pattern = pattern,
            FormatPreview = numbers[0],
            Numbers = numbers,
            Context = values,
            Segments = FormatSegments.Parse(pattern!),
            TooLong = numbers.Any(n => n.Length > NumberFormatTemplate.MaxLength)
        });
    }

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NumberFormatRepository formats, IssuedNumberRepository issued, NumberingService numbering,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await formats.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } format)
            {
                return Results.NotFound();
            }

            var next = await numbering.PeekFormatAsync(format.ToBsonDocument(), null, cancellationToken);
            var rule = await numbering.ResolveAsync(format.Module, format.RecordType, caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                Format = format,
                View = NumberingViews.Rule(format, next.NextNumber),
                NextNumber = next.NextNumber,
                InEffect = rule.Source == NumberingRule.FormatSource && rule.Id == format.Id,
                RuleInEffect = rule.Description,
                Counters = await formats.CountersAsync(format.Id, cancellationToken),
                Recent = await issued.SearchAsync(new IssuedNumberQuery(caller.ClientId, format.Module, format.RecordType, Limit: 10), cancellationToken)
            });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveNumberFormatRequest request, HttpContext context, NumberFormatCommands commands, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await commands.CreateAsync(request, caller, cancellationToken);
            return saved.Format is { } format ? Results.Created($"/api/numbering-engine/formats/{format.Id}", format) : Results.ValidationProblem(saved.Errors);
        }, A360Actions.Create);

    /// <summary>Changes the format; fields left out keep their value.</summary>
    private static Task<IResult> UpdateAsync(
        string id, SaveNumberFormatRequest request, HttpContext context, NumberFormatCommands commands, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await commands.UpdateAsync(id, request, caller, cancellationToken);
            return saved.Format is { } format ? Results.Ok(format) : saved.Errors.Count > 0 ? Results.ValidationProblem(saved.Errors) : Results.NotFound();
        }, A360Actions.Edit);

    private static Task<IResult> DuplicateAsync(
        string id, DuplicateNumberingRuleRequest? request, HttpContext context, NumberFormatCommands commands, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await commands.DuplicateAsync(id, request?.Name, request?.Module, request?.Entity, caller, cancellationToken, request?.Status);
            return saved.Format is { } format ? Results.Created($"/api/numbering-engine/formats/{format.Id}", format)
                : saved.Errors.Count > 0 ? Results.ValidationProblem(saved.Errors) : Results.NotFound();
        }, A360Actions.Create);

    private static Task<IResult> SetStatusAsync(
        string id, string status, HttpContext context, NumberFormatCommands commands, NumberingService numbering, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await NumberingViews.RuleAsync(await commands.SetStatusAsync(id, status, caller, cancellationToken), numbering, cancellationToken)),
            A360Actions.Edit);

    /// <summary>
    /// Moves the counter of the current period (and context) so the next number gets <c>NextSequence</c> as {SEQ}. Going
    /// back would give out numbers again, so it needs AllowLower.
    /// </summary>
    private static Task<IResult> SetCounterAsync(
        string id, SetNumberFormatCounterRequest request, HttpContext context, NumberFormatRepository formats, NumberingService numbering, NumberingAudit audit,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await Editable(id, caller, formats, cancellationToken) is not { } format)
            {
                return Results.NotFound();
            }

            var step = Math.Max(1, format.IncrementBy);
            if (request.NextSequence is not { } sequence || sequence < format.StartNumber || (sequence - format.StartNumber) % step != 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["NextSequence"] = [$"Give a sequence value from {format.StartNumber} in steps of {step}"]
                });
            }

            var peek = await numbering.PeekFormatAsync(format.ToBsonDocument(), NumberingText.Context(request.Context), cancellationToken);
            if (format.LockedCounters.Contains(peek.CounterName!))
            {
                return Results.Conflict(new { message = "This sequence is locked; unlock it in Sequence Control first." });
            }

            var position = (sequence - format.StartNumber) / step + 1;
            if (position <= peek.CounterValue && request.AllowLower != true)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["NextSequence"] = [$"Numbers up to {peek.CounterValue} of this counter were already given; going back repeats them (send AllowLower to do it anyway)"]
                });
            }

            await formats.SetCounterAsync(peek.CounterName!, position, cancellationToken);
            var after = await numbering.PeekFormatAsync(format.ToBsonDocument(), NumberingText.Context(request.Context), cancellationToken);
            await audit.AddAsync(caller, "Sequence Set", format.Name, $"Next number {after.NextNumber}", cancellationToken);
            await eventLogger.LogAsync(Entity, format.Id, $"{format.Code} counter {peek.CounterName}: next {after.NextNumber}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { Counter = peek.CounterName, Previous = peek.NextNumber, after.NextNumber });
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NumberFormatCommands commands, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await commands.DeleteAsync(id, caller, cancellationToken) is null ? Results.NotFound() : Results.NoContent(), A360Actions.Delete);

    /// <summary>The caller's own format (a shared one only with full access).</summary>
    private static async Task<NumberFormat?> Editable(string id, PlatformCaller caller, NumberFormatRepository formats, CancellationToken cancellationToken) =>
        await formats.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } format && (format.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? format
            : null;

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        NumberFormat format, SaveNumberFormatRequest request, NumberFormatRepository formats, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string key, string message) => errors[key] = errors.TryGetValue(key, out var messages) ? [.. messages, message] : [message];

        var code = NumberingText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && !Regex.IsMatch(code, "^[A-Z0-9_-]{1,40}$")) Add("Code", "Code: letters, digits, - and _ (at most 40)");
        var name = NumberingText.Clean(request.Name);
        if (name is null || name.Length > 120) Add("Name", "A name is required (at most 120 characters)");
        var module = NumberingText.Clean(request.Module);
        if (module is null || module.Length > 80) Add("Module", "A module is required (at most 80 characters), e.g. Maintenance");
        // The screens pick one "Module / Entity": without a record type it comes from the name ("Work Order No." → Work Order).
        var recordType = NumberingText.Clean(request.RecordType) ?? NumberingText.EntityFromName(name);
        if (recordType is null || recordType.Length > 80) Add("RecordType", "A record type is required (at most 80 characters), e.g. Work Order");
        var status = NumberFormatStatus.All.FirstOrDefault(s => s.Equals(NumberingText.Clean(request.Status) ?? format.Status, StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", $"Status is one of {string.Join(", ", NumberFormatStatus.All)}");
        var reset = NumberResetFrequencies.All.FirstOrDefault(r => r.Equals(NumberingText.Clean(request.ResetFrequency) ?? NumberResetFrequencies.Never, StringComparison.OrdinalIgnoreCase));
        if (reset is null) Add("ResetFrequency", $"Reset is one of {string.Join(", ", NumberResetFrequencies.All)}");
        var start = request.StartNumber ?? 1;
        if (start is < 0 or > MaxStart) Add("StartNumber", "The start number is 0 or more");
        var step = request.IncrementBy ?? 1;
        if (step is < 1 or > 1000) Add("IncrementBy", "The step is 1 to 1000");
        var zone = NumberingText.Clean(request.TimeZone);
        if (zone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) Add("TimeZone", $"Unknown time zone {zone}");

        var pattern = NumberingText.Clean(request.Pattern) ?? (request.Segments is { Count: > 0 } segments ? FormatSegments.Build(segments) : null);
        var prefix = NumberingText.Clean(request.Prefix);
        var defaults = Clean(request.ContextDefaults);
        if (NumberingText.Clean(request.SiteCode) is { } siteCode) defaults["site"] = siteCode;
        else if (request.SiteCode is not null) defaults.Remove("site"); // "" clears the site code
        var padding = request.PaddingLength is 0 ? null : request.PaddingLength;
        if (padding is < 1 or > 18) Add("PaddingLength", "The padding length is 1 to 18 digits");
        var scope = NumberingText.Clean(request.SequenceScope) is { } askedScope
            ? NumberFormatTemplate.Scopes.All.FirstOrDefault(x => x.Equals(askedScope, StringComparison.OrdinalIgnoreCase))
            : null;
        if (NumberingText.Clean(request.SequenceScope) is not null && scope is null) Add("SequenceScope", $"Sequence scope is one of {string.Join(", ", NumberFormatTemplate.Scopes.All)}");
        var problems = NumberFormatTemplate.Check(pattern, prefix, defaults);
        foreach (var problem in problems) Add("Pattern", problem);
        if (problems.Count == 0 && NumberFormatTemplate.Scopes.KeysOf(scope) is { Count: > 0 } scopeKeys
            && !scopeKeys.All(k => NumberFormatTemplate.ContextNames(pattern!).Contains(k)))
        {
            // Counting per site without the site in the number gives two sites the same number.
            Add("SequenceScope", $"{scope} needs {{{NumberFormatTemplate.ContextTokens.First(t => scopeKeys.Contains(t.Value)).Key}}} in the number format, or numbers repeat; use Global otherwise");
        }

        if (problems.Count == 0 && reset is not null && reset != NumberResetFrequencies.Never)
        {
            // A counter that restarts must have the period in the number, or the same numbers come back each period.
            var tokens = NumberFormatTemplate.TokenNames(pattern!);
            var hasYear = tokens.Overlaps(["YYYY", "YY", "YYYYMM", "YYYYMMDD"]);
            var hasMonth = tokens.Overlaps(["MM", "YYYYMM", "YYYYMMDD"]);
            var hasDay = tokens.Overlaps(["DD", "YYYYMMDD"]);
            var missing = reset switch
            {
                NumberResetFrequencies.Yearly => !hasYear,
                NumberResetFrequencies.Monthly => !hasYear || !hasMonth,
                _ => !hasYear || !hasMonth || !hasDay
            };
            if (missing) Add("Pattern", $"A {reset.ToLowerInvariant()} reset needs the period in the number ({reset switch { NumberResetFrequencies.Yearly => "{YYYY} or {YY}", NumberResetFrequencies.Monthly => "year and {MM}", _ => "year, {MM} and {DD}" }}), or numbers repeat");
        }

        if (problems.Count == 0)
        {
            var values = NumberFormatTemplate.ContextValues(pattern!, null, defaults)
                .ToDictionary(v => v.Key, _ => new string('W', 20), StringComparer.OrdinalIgnoreCase);
            var longest = NumberFormatTemplate.Render(pattern!, prefix, Math.Max(start, 999_999) + step * 1000L, new DateTime(2026, 12, 31), values, padding);
            if (longest.Length > NumberFormatTemplate.MaxLength) Add("Pattern", $"Numbers could be {longest.Length} characters long; keep them to {NumberFormatTemplate.MaxLength}");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        if (code is not null && await formats.CodeTakenAsync(code, format.ClientId, format.Id, cancellationToken))
        {
            Add("Code", $"Code {code} is already used");
        }

        if (status == NumberFormatStatus.Active && await formats.ActiveForAsync(format.ClientId, module!, recordType!, format.Id, cancellationToken) is { } other)
        {
            Add("Status", $"Format {other.Code} already numbers {module} · {recordType}; set it Inactive first");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        format.Code = code ?? format.Code;
        format.Name = name!;
        format.Description = NumberingText.Clean(request.Description);
        format.Status = status;
        format.Module = module!;
        format.RecordType = recordType!;
        format.Pattern = pattern!;
        format.Prefix = prefix;
        format.StartNumber = start;
        format.IncrementBy = step;
        format.ResetFrequency = reset!;
        format.TimeZone = zone;
        // Keep defaults only for the context names the pattern uses.
        var used = NumberFormatTemplate.ContextNames(pattern!);
        format.ContextDefaults = defaults.Where(d => used.Contains(d.Key.ToLowerInvariant())).ToDictionary(d => d.Key.ToLowerInvariant(), d => d.Value);
        format.SharedCounter = request.SharedCounter ?? false;
        format.PaddingLength = padding;
        format.SequenceScope = scope;
        format.LeadingZeros = request.LeadingZeros ?? true;
        format.AllowManualOverride = request.AllowManualOverride ?? false;
        format.LockAfterGeneration = request.LockAfterGeneration ?? true;
        return errors;
    }

    private static Dictionary<string, string> Clean(Dictionary<string, string>? defaults) => NumberingText.Context(defaults);
}
