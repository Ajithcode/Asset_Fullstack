using A360.Domain.Entities;
using A360.Repository.Activity;

namespace A360.SharedPlatform.Api.NumberingEngine.Shared;

/// <summary>A save of a number format: the format, or the problems that stopped it.</summary>
public sealed record NumberFormatSave(NumberFormat? Format, Dictionary<string, string[]> Errors)
{
    public static NumberFormatSave Failed(string field, string message) => new(null, new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>
/// Creates, changes, duplicates, (de)activates and deletes number formats for every screen of the engine (Numbering
/// Rules, Configurable Format, All Modules): they are the same records, read by the shared numbering service.
/// On a change, a field left out (null) keeps its value; "" clears text, 0 clears the padding length.
/// </summary>
public sealed class NumberFormatCommands(NumberFormatRepository formats, NumberingNumbers numbers, IEventLogger eventLogger, NumberingAudit audit)
{
    public const string Entity = "NumberFormat";

    /// <summary>The pattern "Blank format" starts from.</summary>
    public const string BlankPattern = "NEW-{YYYY}-{####}";

    public async Task<NumberFormatSave> CreateAsync(SaveNumberFormatRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (await FromStartAsync(request, caller, cancellationToken) is not { } started)
        {
            return NumberFormatSave.Failed("StartFrom", "The format to start from was not found");
        }

        request = started;
        if (NumberingText.Clean(request.Status) is null)
        {
            // Left out: active, unless another format already numbers the record type.
            request = request with { Status = await StatusFreeAsync(caller.ClientId, request.Module, request.RecordType ?? NumberingText.EntityFromName(request.Name), null, cancellationToken) };
        }

        var now = DateTime.UtcNow;
        var format = new NumberFormat
        {
            Status = NumberFormatStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
            UpdatedAt = now, UpdatedBy = caller.Actor.Name
        };
        if (await ConfigurableFormatEndpoints.ApplyAsync(format, request, formats, cancellationToken) is { Count: > 0 } errors)
        {
            return new NumberFormatSave(null, errors);
        }

        format.Code ??= await numbers.FormatAsync(caller.ClientId, cancellationToken);
        format = await formats.CreateAsync(format, cancellationToken);
        await eventLogger.LogAsync(Entity, format.Id, $"{format.Code} {format.Module} · {format.RecordType}: {format.Pattern}", EventAction.Created, cancellationToken);
        await audit.AddAsync(caller, "Rule Created", format.Name, format.Pattern, cancellationToken);
        return new NumberFormatSave(format, []);
    }

    public async Task<NumberFormatSave> UpdateAsync(string id, SaveNumberFormatRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (await EditableAsync(id, caller, cancellationToken) is not { } format)
        {
            return new NumberFormatSave(null, []);
        }

        var before = Describe(format);
        if (await ConfigurableFormatEndpoints.ApplyAsync(format, Merge(request, format), formats, cancellationToken) is { Count: > 0 } errors)
        {
            return new NumberFormatSave(null, errors);
        }

        format.UpdatedAt = DateTime.UtcNow;
        format.UpdatedBy = caller.Actor.Name;
        await formats.UpdateAsync(format.Id, format, cancellationToken);
        await eventLogger.LogAsync(Entity, format.Id, $"{format.Code} {format.Module} · {format.RecordType}: {format.Pattern} ({format.Status})", EventAction.Updated, cancellationToken);
        var changes = before.Zip(Describe(format)).Where(p => p.First.Value != p.Second.Value)
            .Select(p => $"{p.First.Name} {Shown(p.First.Value)} → {Shown(p.Second.Value)}").ToList();
        if (changes.Count > 0) await audit.AddAsync(caller, "Format Updated", format.Name, string.Join("; ", changes), cancellationToken);
        return new NumberFormatSave(format, []);
    }

    /// <summary>Activates or deactivates; only one format per module + record type may be active.</summary>
    public async Task<NumberFormat> SetStatusAsync(string id, string status, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (await EditableAsync(id, caller, cancellationToken) is not { } format)
        {
            throw PlatformException.NotFound("Numbering rule not found");
        }

        if (string.Equals(format.Status, status, StringComparison.OrdinalIgnoreCase))
        {
            return format;
        }

        if (status == NumberFormatStatus.Active && await formats.ActiveForAsync(format.ClientId, format.Module, format.RecordType, format.Id, cancellationToken) is { } other)
        {
            throw PlatformException.Conflict($"{other.Name} ({other.Code}) already numbers {format.Module} · {format.RecordType}; deactivate it first");
        }

        var was = format.Status;
        format.Status = status;
        format.UpdatedAt = DateTime.UtcNow;
        format.UpdatedBy = caller.Actor.Name;
        await formats.UpdateAsync(format.Id, format, cancellationToken);
        await eventLogger.LogAsync(Entity, format.Id, $"{format.Code} {format.Module} · {format.RecordType} {status.ToLowerInvariant()}", EventAction.Updated, cancellationToken);
        await audit.AddAsync(caller, status == NumberFormatStatus.Active ? "Rule Activated" : "Rule Deactivated", format.Name, $"Status {was} → {status}", cancellationToken);
        return format;
    }

    /// <summary>
    /// A copy under a new code (a shared format may be copied into the client's own). It is inactive when another format
    /// already numbers the record type (always so for a copy of an active format for the same record type).
    /// </summary>
    public async Task<NumberFormatSave> DuplicateAsync(
        string id, string? name, string? module, string? recordType, PlatformCaller caller, CancellationToken cancellationToken,
        string? status = null)
    {
        if (await formats.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } source)
        {
            return new NumberFormatSave(null, []);
        }

        var copyName = NumberingText.Clean(name) ?? $"{source.Name} (Copy)";
        return await CreateAsync(new SaveNumberFormatRequest(
            null, copyName.Length > 120 ? copyName[..120] : copyName, source.Description, status, NumberingText.Clean(module) ?? source.Module,
            NumberingText.Clean(recordType) ?? source.RecordType, source.Pattern, source.Prefix, source.StartNumber, source.IncrementBy, source.ResetFrequency,
            source.TimeZone, new Dictionary<string, string>(source.ContextDefaults), source.SharedCounter, source.PaddingLength, source.SequenceScope,
            LeadingZeros: source.LeadingZeros, AllowManualOverride: source.AllowManualOverride, LockAfterGeneration: source.LockAfterGeneration), caller, cancellationToken);
    }

    /// <summary>Soft delete: the counters stay. The record type goes back to the Administration sequence or the module's default.</summary>
    public async Task<NumberFormat?> DeleteAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (await EditableAsync(id, caller, cancellationToken) is not { } format)
        {
            return null;
        }

        format.IsDeleted = true;
        format.Status = NumberFormatStatus.Inactive;
        format.UpdatedAt = DateTime.UtcNow;
        format.UpdatedBy = caller.Actor.Name;
        await formats.UpdateAsync(format.Id, format, cancellationToken);
        await eventLogger.LogAsync(Entity, format.Id, $"{format.Code} {format.Module} · {format.RecordType}", EventAction.Deleted, cancellationToken);
        await audit.AddAsync(caller, "Rule Deleted", format.Name, format.Pattern, cancellationToken);
        return format;
    }

    /// <summary>The caller's own format (a shared one only with full access).</summary>
    public async Task<NumberFormat?> EditableAsync(string id, PlatformCaller caller, CancellationToken cancellationToken) =>
        await formats.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } format && (format.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? format
            : null;

    /// <summary>Active when no other active format numbers the module + record type, otherwise Inactive.</summary>
    public async Task<string> StatusFreeAsync(string? clientId, string? module, string? recordType, string? exceptId, CancellationToken cancellationToken) =>
        NumberingText.Clean(module) is { } m && NumberingText.Clean(recordType) is { } r
        && await formats.ActiveForAsync(clientId, m, r, exceptId, cancellationToken) is not null
            ? NumberFormatStatus.Inactive
            : NumberFormatStatus.Active;

    /// <summary>"Start From": a blank format (NEW-{YYYY}-{####}) or a copy of another format's settings; given fields win.</summary>
    private async Task<SaveNumberFormatRequest?> FromStartAsync(SaveNumberFormatRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var start = NumberingText.Clean(request.StartFrom);
        var hasPattern = NumberingText.Clean(request.Pattern) is not null || request.Segments is { Count: > 0 };
        if (start is null || start.Equals("blank", StringComparison.OrdinalIgnoreCase))
        {
            return hasPattern ? request : request with { Pattern = BlankPattern };
        }

        if (await formats.GetVisibleAsync(start, caller.ClientId, cancellationToken) is not { } template)
        {
            return null;
        }

        return request with
        {
            Pattern = hasPattern ? request.Pattern : template.Pattern,
            Prefix = request.Prefix ?? template.Prefix,
            StartNumber = request.StartNumber ?? template.StartNumber,
            IncrementBy = request.IncrementBy ?? template.IncrementBy,
            ResetFrequency = request.ResetFrequency ?? template.ResetFrequency,
            TimeZone = request.TimeZone ?? template.TimeZone,
            ContextDefaults = request.ContextDefaults ?? new Dictionary<string, string>(template.ContextDefaults),
            SharedCounter = request.SharedCounter ?? template.SharedCounter,
            PaddingLength = request.PaddingLength ?? template.PaddingLength,
            SequenceScope = request.SequenceScope ?? template.SequenceScope,
            LeadingZeros = request.LeadingZeros ?? template.LeadingZeros,
            AllowManualOverride = request.AllowManualOverride ?? template.AllowManualOverride,
            LockAfterGeneration = request.LockAfterGeneration ?? template.LockAfterGeneration
        };
    }

    /// <summary>Fills what a change leaves out from the format as it is.</summary>
    public static SaveNumberFormatRequest Merge(SaveNumberFormatRequest request, NumberFormat format) => request with
    {
        Code = request.Code ?? format.Code,
        Name = request.Name ?? format.Name,
        Description = request.Description ?? format.Description,
        Status = request.Status ?? format.Status,
        Module = request.Module ?? format.Module,
        RecordType = request.RecordType ?? format.RecordType,
        Pattern = request.Pattern ?? (request.Segments is { Count: > 0 } ? null : format.Pattern),
        Prefix = request.Prefix ?? format.Prefix,
        StartNumber = request.StartNumber ?? format.StartNumber,
        IncrementBy = request.IncrementBy ?? format.IncrementBy,
        ResetFrequency = request.ResetFrequency ?? format.ResetFrequency,
        TimeZone = request.TimeZone ?? format.TimeZone,
        ContextDefaults = request.ContextDefaults ?? new Dictionary<string, string>(format.ContextDefaults),
        SharedCounter = request.SharedCounter ?? format.SharedCounter,
        PaddingLength = request.PaddingLength ?? format.PaddingLength,
        SequenceScope = request.SequenceScope ?? format.SequenceScope,
        SiteCode = request.SiteCode ?? format.ContextDefaults.GetValueOrDefault("site"),
        LeadingZeros = request.LeadingZeros ?? format.LeadingZeros,
        AllowManualOverride = request.AllowManualOverride ?? format.AllowManualOverride,
        LockAfterGeneration = request.LockAfterGeneration ?? format.LockAfterGeneration
    };

    /// <summary>What the audit log compares before and after a change.</summary>
    private static List<(string Name, string? Value)> Describe(NumberFormat f) =>
    [
        ("Name", f.Name), ("Module", f.Module), ("Entity", f.RecordType), ("Description", f.Description), ("Status", f.Status), ("Format", f.Pattern),
        ("Prefix", f.Prefix), ("Start", f.StartNumber.ToString()), ("Step", f.IncrementBy.ToString()), ("Padding", f.PaddingLength?.ToString()),
        ("Reset", f.ResetFrequency), ("Scope", f.SequenceScope), ("Time zone", f.TimeZone),
        ("Codes", string.Join(", ", f.ContextDefaults.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}"))),
        ("Leading zeros", f.LeadingZeros ? "On" : "Off"), ("Manual override", f.AllowManualOverride ? "On" : "Off"),
        ("Lock after generation", f.LockAfterGeneration ? "On" : "Off")
    ];

    private static string Shown(string? value) => string.IsNullOrEmpty(value) ? "none" : value;
}
