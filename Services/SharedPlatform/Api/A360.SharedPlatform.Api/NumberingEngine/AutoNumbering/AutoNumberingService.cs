using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.NumberingEngine.AutoNumbering;

/// <summary>A number asked for by a module (or a person): which record type, for which record, with which context values.</summary>
public sealed record IssueNumberCommand(
    string? Module, string? RecordType, string? Reference = null, Dictionary<string, string>? Context = null, string? DefaultPrefix = null);

/// <summary>A number given out; <c>Repeated</c> when the same number was given before (e.g. after a counter was moved back).</summary>
public sealed record IssueNumberResult(IssuedNumber Issued, string Rule, bool Repeated);

/// <summary>
/// Issues numbers through the shared numbering service (format → Administration sequence → default) and keeps a register
/// of them. A record type with neither a format nor a sequence gets the engine's default: its initials and six digits
/// ("Work Order" → WO-000001), or DefaultPrefix-000001.
/// </summary>
public sealed class AutoNumberingService(NumberingService numbering, IssuedNumberRepository issued, NumberingCatalog catalog)
{
    public const int MaxBatch = 100;

    public async Task<IssueNumberResult> IssueAsync(IssueNumberCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (module, recordType) = Check(command.Module, command.RecordType);
        var context = NumberingText.Context(command.Context);
        var fallback = NumberingText.EngineDefault(module, recordType, command.DefaultPrefix);
        var number = await numbering.NextAsync(module, recordType, fallback, caller.ClientId, context, cancellationToken);
        var rule = await numbering.ResolveAsync(module, recordType, caller.ClientId, cancellationToken);
        var repeated = (await issued.SameNumberAsync(caller.ClientId, module, recordType, number, cancellationToken)).Count > 0;

        var now = DateTime.UtcNow;
        var entry = await issued.CreateAsync(new IssuedNumber
        {
            Number = number,
            Module = module,
            RecordType = recordType,
            Reference = NumberingText.Clean(command.Reference),
            Source = rule.Source,
            RuleCode = rule.Code,
            Context = context,
            IssuedAt = now,
            IssuedBy = caller.Actor.Name,
            Status = IssuedNumberStatus.Issued,
            ClientId = caller.ClientId,
            TenantId = caller.TenantId,
            CreatedAt = now,
            CreatedBy = caller.Actor.Name
        }, cancellationToken);

        return new IssueNumberResult(entry, rule.Description, repeated);
    }

    /// <summary>The number the record type would get next; nothing is taken.</summary>
    public async Task<object> PreviewAsync(string? module, string? recordType, Dictionary<string, string>? context, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (m, r) = Check(module, recordType);
        var fallback = NumberingText.EngineDefault(m, r, null);
        var known = await catalog.FindAsync(m, r, caller.ClientId, cancellationToken);
        var peek = await numbering.PeekAsync(m, r, caller.ClientId, NumberingText.Context(context), known?.DefaultCounter ?? fallback.CounterName, cancellationToken);
        return new
        {
            Module = m,
            RecordType = r,
            peek.Rule.Source,
            Rule = peek.Rule.Description,
            peek.NextNumber,
            IssuedSoFar = peek.CounterValue,
            Note = peek.NextNumber is null
                ? $"Numbered by the module's own default (e.g. {known?.Example ?? fallback.Format(peek.CounterValue + 1)}); add a format to choose the pattern"
                : null
        };
    }

    public async Task<IssuedNumber> VoidAsync(string id, string? reason, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (await issued.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } entry)
        {
            throw PlatformException.NotFound("Number not found");
        }

        if (entry.Status == IssuedNumberStatus.Voided)
        {
            throw PlatformException.Conflict($"{entry.Number} is already void");
        }

        if (NumberingText.Clean(reason) is not { } why || why.Length > 500)
        {
            throw PlatformException.Invalid("Give the reason the number is void (at most 500 characters)");
        }

        entry.Status = IssuedNumberStatus.Voided;
        entry.VoidReason = why;
        entry.VoidedBy = caller.Actor.Name;
        entry.VoidedAt = DateTime.UtcNow;
        entry.UpdatedAt = entry.VoidedAt;
        entry.UpdatedBy = caller.Actor.Name;
        await issued.UpdateAsync(entry.Id, entry, cancellationToken);
        return entry;
    }

    private static (string Module, string RecordType) Check(string? module, string? recordType)
    {
        var m = NumberingText.Clean(module);
        var r = NumberingText.Clean(recordType);
        if (m is null || m.Length > 80 || r is null || r.Length > 80)
        {
            throw PlatformException.Invalid("Give the module and the record type (at most 80 characters each), e.g. Maintenance · Work Order");
        }

        return (m, r);
    }
}
