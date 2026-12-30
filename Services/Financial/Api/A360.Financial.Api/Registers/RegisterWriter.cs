using System.Text.Json;
using A360.Domain.Entities;
using A360.Financial.Api.Ledger;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Bson;
using static A360.Financial.Api.Registers.RegisterCatalog;

namespace A360.Financial.Api.Registers;

public enum WriteStatus { Done, Invalid, NotFound, Conflict, Forbidden }

public sealed record WriteResult(WriteStatus Status, string? Message = null, Dictionary<string, string[]>? Errors = null, FinancialEntry? Entry = null, string? Register = null)
{
    public static WriteResult Invalid(Dictionary<string, string[]> errors) => new(WriteStatus.Invalid, Errors: errors);

    public static WriteResult Conflict(string message) => new(WriteStatus.Conflict, message);

    public static readonly WriteResult NotFound = new(WriteStatus.NotFound, "Record not found.");
}

public sealed record ImportError(int Row, string? Key, IReadOnlyList<string> Messages);

public sealed record ImportResult(int Added, int Updated, int Unchanged, IReadOnlyList<ImportError> Errors);

/// <summary>
/// Changes to the registers. A row that comes from another module is never changed there: Financial keeps the new values over it, with who
/// changed what, when and why, and can go back to the source.
/// </summary>
public sealed class RegisterWriter(LedgerLoader loader, IFinancialEntryRepository repository, INumberingService numbering, IEventLogger events)
{
    public const int MaxImportRows = 5000;
    private const int MaxKey = 200;

    /// <summary>Every row of the client: a key or asset the caller may not see must still not be used twice.</summary>
    private Task<FinancialLedger> LoadAsync(string slug, FinancialCaller caller, CancellationToken ct) =>
        loader.LoadAsync(slug, new LedgerScope(caller.ClientId), LedgerLoader.AllTime, cancellationToken: ct);

    public async Task<WriteResult> AddAsync(RegisterDefinition definition, IReadOnlyDictionary<string, JsonElement> body, string? reason, FinancialCaller caller, CancellationToken ct)
    {
        var ledger = await LoadAsync(definition.Slug, caller, ct);
        var result = await PrepareAddAsync(ledger, definition, body, reason, caller, ct);
        return await SaveAsync(result, EventAction.Created, reason, ct);
    }

    public async Task<WriteResult> EditAsync(RegisterDefinition definition, string key, IReadOnlyDictionary<string, JsonElement> body, string? reason, FinancialCaller caller, CancellationToken ct)
    {
        var ledger = await LoadAsync(definition.Slug, caller, ct);
        var result = PrepareEdit(ledger, definition, key, body, reason, caller);
        return await SaveAsync(result, EventAction.Updated, reason, ct);
    }

    public async Task<WriteResult> RemoveAsync(RegisterDefinition definition, string key, string? reason, FinancialCaller caller, CancellationToken ct)
    {
        if (definition.RemoveRefusal is { } refusal) return WriteResult.Conflict(refusal);
        var ledger = await LoadAsync(definition.Slug, caller, ct);
        if (Find(ledger, definition, key, caller) is not { } row) return WriteResult.NotFound;
        if (definition.Slug == DepreciationMethod && row.Number("assets") is > 0 and var used) return WriteResult.Conflict($"{row.Key} is used by {used:0} asset(s).");

        if (Decided(definition, row.Text("status"), caller) is { } forbidden) return forbidden;

        var entry = OwnEntry(row, definition, ledger, caller);
        if (row.Origin == RowOrigins.Manual && ReferenceEquals(entry, row.Entry)) entry.IsDeleted = true;
        else entry.Removed = true;
        Note(entry, "Removed", reason, caller, [], []);
        return await SaveAsync(new WriteResult(WriteStatus.Done, Entry: entry, Register: definition.Slug), EventAction.Deleted, reason, ct);
    }

    /// <summary>Drops the changes made here, so the row is again what its source says. Also brings back a row that was left out.</summary>
    public async Task<WriteResult> ResetAsync(RegisterDefinition definition, string key, string? reason, FinancialCaller caller, CancellationToken ct)
    {
        var target = Get(definition.EditsTo ?? definition.Slug);
        var ledger = await LoadAsync(definition.Slug, caller, ct);
        var entry = (await repository.GetAsync([target.Slug], caller.ClientId, ct))
            .FirstOrDefault(e => e.Kind == FinancialEntryKinds.Adjustment && (Same(e.Key, key) || (target.KeyField == "assetId" && ledger.FindAsset(e.AssetId)?.Key is { } current && Same(current, key))));
        if (entry is null || !FinancialLedger.Covers(caller.Scope(), new FinancialRow(entry.Key, ledger.FindAsset(entry.AssetId), []))) return WriteResult.NotFound;
        if (entry.ClientId != caller.ClientId && caller.ClientId is not null) return WriteResult.Conflict("This change was made for every client; only an administrator of all clients can undo it.");
        if (Decided(target, entry.Values.GetValue("status", BsonNull.Value).ToString(), caller) is { } forbidden) return forbidden;
        entry.IsDeleted = true;
        Note(entry, "Reset", reason, caller, entry.Values, []);
        return await SaveAsync(new WriteResult(WriteStatus.Done, Entry: entry, Register: target.Slug), EventAction.Updated, reason, ct);
    }

    /// <summary>Adds the rows with a new key and changes the others. Rows with errors are reported and left out; the rest is stored.</summary>
    public async Task<ImportResult> ImportAsync(
        RegisterDefinition shown, IReadOnlyList<Dictionary<string, JsonElement>> rows, string? reason, FinancialCaller caller, CancellationToken ct)
    {
        // Rows for a table of totals are single entries behind it.
        var definition = Get(shown.AddsTo ?? shown.Slug);
        var ledger = await LoadAsync(shown.Slug, caller, ct);
        var known = ledger.Rows(definition.Slug).ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<ImportError>();
        var entries = new List<FinancialEntry>();
        int added = 0, updated = 0, unchanged = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var body = new Dictionary<string, JsonElement>(rows[i], StringComparer.OrdinalIgnoreCase);
            var key = body.TryGetValue(definition.KeyField, out var given) && given.ValueKind is JsonValueKind.String or JsonValueKind.Number ? given.ToString().Trim() : null;
            if (key is not null && definition.KeyField == "assetId") key = ledger.FindAsset(key)?.Key ?? key;
            if (!string.IsNullOrEmpty(key) && !seen.Add(key))
            {
                errors.Add(new ImportError(i + 1, key, [$"{key} is in the file more than once"]));
                continue;
            }

            var exists = !string.IsNullOrEmpty(key) && known.ContainsKey(key);
            if (exists && !caller.May(A360Actions.Edit))
            {
                errors.Add(new ImportError(i + 1, key, ["Your role doesn't allow you to edit existing records"]));
                continue;
            }

            var result = exists ? PrepareEdit(ledger, definition, key!, body, reason, caller, import: true) : await PrepareAddAsync(ledger, shown, body, reason, caller, ct);
            if (result.Status != WriteStatus.Done) errors.Add(new ImportError(i + 1, key, result.Errors?.SelectMany(e => e.Value).ToList() ?? [result.Message!]));
            else if (result.Entry is null) unchanged++;
            else
            {
                entries.Add(result.Entry);
                if (exists) updated++;
                else added++;
            }
        }

        if (!await repository.SaveAsync(entries, ct))
        {
            // Someone added one of the keys meanwhile: say which rows didn't make it.
            var stored = (await repository.GetAsync([definition.EditsTo ?? definition.Slug], caller.ClientId, ct)).Select(e => e.Id).ToHashSet();
            foreach (var lost in entries.Where(e => !stored.Contains(e.Id)))
            {
                errors.Add(new ImportError(0, lost.Key, [$"{lost.Key} was added by someone else in the meantime"]));
                added--;
            }
        }

        await events.LogDetailedAsync("FinancialRecord", definition.Slug, definition.Title, EventAction.Imported,
            $"{added} added, {updated} updated, {errors.Count} with errors" + (reason is null ? string.Empty : $" · Reason: {reason}"), ct);
        return new ImportResult(added, updated, unchanged, errors);
    }

    // ----- preparing

    private async Task<WriteResult> PrepareAddAsync(
        FinancialLedger ledger, RegisterDefinition shown, IReadOnlyDictionary<string, JsonElement> body, string? reason, FinancialCaller caller, CancellationToken ct)
    {
        if (shown.AddRefusal is { } refusal) return WriteResult.Conflict(refusal);
        var definition = shown.AddsTo is null ? shown : Get(shown.AddsTo);
        var (values, errors) = RowInput.Read(definition, body);
        foreach (var (field, value) in definition.Defaults)
        {
            if (values.GetValueOrDefault(field) is null && !errors.ContainsKey(field)) values[field] = value;
        }

        if (shown.AddsTo is not null && definition.Find("date") is not null && values.GetValueOrDefault("date") is null && !errors.ContainsKey("date")) values["date"] = ledger.Now.Date;
        if (definition.Slug is LaborCost) values.TryAdd("date", ledger.Now.Date);

        var reference = AssetReference(definition, body, values);
        // Forms with only a name: a name that one asset has links the row to it, any other name is kept as text.
        var asset = ledger.FindAsset(reference ?? (definition.AssetField is null ? null : values.GetValueOrDefault("assetName") as string));
        if (asset is not null && !FinancialLedger.Covers(caller.Scope(), new FinancialRow(asset.Key, asset, []))) asset = null;
        if (definition.AssetField is { } assetField && asset is null && reference is not null
            && (definition.AssetRequired || assetField == "assetId" || ledger.FindAsset(reference) is not null))
        {
            errors[assetField] = [$"Asset {reference} is not in the asset register"];
        }

        DropAssetValues(definition, asset, values);
        foreach (var field in definition.Fields.Where(f => f is { Required: true, Computed: false, AssetOwned: false }))
        {
            if (values.GetValueOrDefault(field.Key) is null && !(asset is not null && field.Key is "assetName" or "category")) errors.TryAdd(field.Key, [$"{field.Label} is required"]);
        }

        var key = definition.KeyField == "assetId" ? asset?.Key : values.GetValueOrDefault(definition.KeyField) as string;
        if (key?.Length > MaxKey) errors[definition.KeyField] = [$"At most {MaxKey} characters"];
        RowInput.CheckTogether(definition, values.GetValueOrDefault, errors);
        if (errors.Count == 0 && asset is not null) CheckValuation(ledger, definition, asset, string.Empty, null, values.GetValueOrDefault, errors);
        if (errors.Count > 0) return WriteResult.Invalid(errors);
        if (Undecidable(definition, values.GetValueOrDefault("status"), caller) is { } forbidden) return forbidden;

        key ??= await numbering.NextAsync(FinancialCaller.Module, definition.Title, new NumberingDefault($"financial:{definition.Slug}:{caller.ClientId}:{ledger.Now.Year}",
            n => $"{definition.KeyPrefix}-{ledger.Now.Year}-{n:D4}"), caller.ClientId, ct);
        if (ledger.Rows(definition.Slug).Any(r => Same(r.Key, key))) return WriteResult.Conflict($"{key} already exists.");
        if (ledger.IsRemoved(definition.Slug, key)) return WriteResult.Conflict($"{key} was deleted here but still exists in its own module. Restore it instead of adding it again.");

        values.Remove(definition.KeyField);
        var entry = new FinancialEntry
        {
            Register = definition.Slug, Key = key, Kind = FinancialEntryKinds.Manual, AssetId = asset?.Source.RegistrationId, Currency = ledger.Rates.Currency,
            ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.UserName, Status = "Active",
            Values = Document(values.Where(v => v.Value is not null))
        };
        if (!FinancialLedger.Covers(caller.Scope(), Preview(entry, asset)) && !definition.Shared)
        {
            return new WriteResult(WriteStatus.Forbidden, "Your access is limited to some sites or categories; name an asset or site you can access.");
        }

        Note(entry, "Added", reason, caller, [], entry.Values);
        return new WriteResult(WriteStatus.Done, Entry: entry, Register: definition.Slug);
    }

    private static WriteResult PrepareEdit(
        FinancialLedger ledger, RegisterDefinition shown, string key, IReadOnlyDictionary<string, JsonElement> body, string? reason, FinancialCaller caller, bool import = false)
    {
        if (shown.EditRefusal is { } refusal) return WriteResult.Conflict(refusal);
        var definition = Get(shown.EditsTo ?? shown.Slug);
        if (Find(ledger, definition, key, caller) is not { } row) return WriteResult.NotFound;

        var (values, errors) = RowInput.Read(definition, body);
        var books = definition.Slug == AccumulatedDepreciation;
        var changed = new Dictionary<string, object?>();
        foreach (var (name, value) in values)
        {
            var field = definition.Find(name)!;
            if (SameInput(field, value, row[field.Key])) continue;
            if (field.Key == definition.KeyField)
            {
                if (field.Key != "assetId" || ledger.FindAsset(value as string)?.Key != row.Key) errors[field.Key] = [$"{field.Label} can't be changed"];
            }
            else if (field.AssetOwned || (row.Asset is not null && IsAssetValue(definition, field.Key)))
            {
                // A file may carry an older name or location; a person changing one is told where to do it.
                if (!import) errors[field.Key] = [$"{field.Label} comes from the asset register; change it there"];
            }
            else if (field.Required && value is null) errors[field.Key] = [$"{field.Label} is required"];
            else changed[field.Key] = value;
        }

        if (books && body.FirstOrDefault(b => b.Key.Equals("capitalizedCost", StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.Number } sent
            && (!sent.TryGetDecimal(out var cost) || cost != row.Number("capitalizedCost")))
        {
            errors["capitalizedCost"] = ["The cost comes from Acquisition Cost and Capitalization; change it there"];
        }

        if (books && changed.Count > 0)
        {
            if (changed.GetValueOrDefault("accumDep") is decimal balance && balance > row.Number("capitalizedCost")) errors["accumDep"] = ["Accumulated depreciation can't be more than the cost"];
            changed.TryAdd("accumDep", row.Number("accumDep"));
            changed.TryAdd("asOf", ledger.Now.Date);
            if (changed["asOf"] is not DateTime asOf || asOf > ledger.Now) errors["asOf"] = ["The opening balance date can't be in the future"];
        }

        // Another asset for a row that was entered here; a source record's asset is the source's to say.
        string? assetId = null;
        if (row.Origin == RowOrigins.Manual && definition.AssetField is { } assetField && assetField != definition.KeyField && changed.TryGetValue(assetField, out var named))
        {
            var asset = ledger.FindAsset(named as string);
            if (asset is not null && FinancialLedger.Covers(caller.Scope(), new FinancialRow(asset.Key, asset, [])))
            {
                assetId = asset.Source.RegistrationId;
                if (assetField == "assetId") changed[assetField] = asset.Key;
            }
            else if (asset is not null || (assetField == "assetId" && named is not null)) errors[assetField] = [$"Asset {named} is not in the asset register"];
        }
        else if (row.Origin != RowOrigins.Manual && definition.AssetField is { } fixedField && changed.ContainsKey(fixedField))
        {
            errors[fixedField] = ["The asset comes from the source record and can't be changed here"];
        }

        object? Value(string name) => changed.TryGetValue(name, out var value) ? value : row[name];
        RowInput.CheckTogether(definition, Value, errors);
        if (errors.Count == 0 && changed.Count > 0 && (assetId is null ? row.Asset : ledger.FindAsset(assetId)) is { } valued)
        {
            CheckValuation(ledger, definition, valued, row.Key, row.Entry?.CreatedAt, Value, errors);
        }

        if (errors.Count > 0) return WriteResult.Invalid(errors);
        if (changed.Count == 0) return new WriteResult(WriteStatus.Done, Register: definition.Slug);
        if ((Decided(definition, row.Text("status"), caller) ?? Undecidable(definition, changed.GetValueOrDefault("status"), caller)) is { } forbidden) return forbidden;

        var entry = OwnEntry(row, definition, ledger, caller);
        if (entry.Currency != ledger.Rates.Currency)
        {
            // Entered in another reporting currency: keep one currency per entry.
            foreach (var name in entry.Values.Names.Where(n => definition.Find(n)?.Type == FieldType.Money && !changed.ContainsKey(n)).ToList())
            {
                if (row.Number(name) is null && !entry.Values[name].IsBsonNull) return WriteResult.Conflict($"Set an exchange rate for {entry.Currency} first; this record has amounts in it.");
                entry.Values[name] = BsonValues.ToBson(row[name]);
            }

            entry.Currency = ledger.Rates.Currency;
        }

        if (assetId is not null) entry.AssetId = assetId;
        BsonDocument from = [], to = [];
        foreach (var (name, value) in changed)
        {
            from[name] = BsonValues.ToBson(row[name]);
            to[name] = BsonValues.ToBson(value);
            var source = row.SourceValues?.GetValueOrDefault(name);
            if (!books && row.Origin != RowOrigins.Manual && SameInput(definition.Find(name)!, value, source))
            {
                entry.Values.Remove(name);
                entry.SourceValues.Remove(name);
                continue;
            }

            entry.Values[name] = to[name];
            if (!books && row.Origin != RowOrigins.Manual) entry.SourceValues[name] = BsonValues.ToBson(source);
        }

        entry.UpdatedAt = DateTime.UtcNow;
        entry.UpdatedBy = caller.UserName;
        Note(entry, "Changed", reason, caller, from, to);
        // Back to exactly what the source says: nothing left to keep over it.
        if (entry.Kind == FinancialEntryKinds.Adjustment && entry.Values.ElementCount == 0) entry.IsDeleted = true;
        return new WriteResult(WriteStatus.Done, Entry: entry, Register: definition.Slug);
    }

    private async Task<WriteResult> SaveAsync(WriteResult result, string action, string? reason, CancellationToken ct)
    {
        if (result.Status != WriteStatus.Done || result.Entry is not { } entry) return result;
        if (!await repository.SaveAsync([entry], ct)) return WriteResult.Conflict($"{entry.Key} was just added by someone else. Reload and try again.");
        var last = entry.History.LastOrDefault();
        var details = last is null ? null : string.Join(", ", last.To.Select(v => last.From.Contains(v.Name) ? $"{v.Name}: {last.From[v.Name]} → {v.Value}" : $"{v.Name}: {v.Value}"));
        await events.LogWithReasonAsync("FinancialRecord", entry.Id, $"{Get(entry.Register).Title}: {entry.Key}", action, reason, details, cancellationToken: ct);
        return result;
    }

    // ----- helpers

    private static FinancialRow? Find(FinancialLedger ledger, RegisterDefinition definition, string key, FinancialCaller caller) =>
        ledger.Rows(definition.Slug).FirstOrDefault(r => Same(r.Key, key)) is { } row && (definition.Shared || FinancialLedger.Covers(caller.Scope(), row)) ? row : null;

    private static bool Same(string a, string b) => a.Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The entry to change: the client's own, else a copy of the shared one, else a new one over the source row.</summary>
    private static FinancialEntry OwnEntry(FinancialRow row, RegisterDefinition definition, FinancialLedger ledger, FinancialCaller caller)
    {
        if (row.Entry is { } existing && (existing.ClientId == caller.ClientId || caller.ClientId is null)) return existing;
        return new FinancialEntry
        {
            Register = definition.Slug, Key = row.Key, Kind = row.Entry?.Kind ?? FinancialEntryKinds.Adjustment, AssetId = row.Asset?.Source.RegistrationId,
            Currency = row.Entry?.Currency ?? ledger.Rates.Currency, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.UserName,
            Status = "Active", Values = row.Entry?.Values.DeepClone().AsBsonDocument ?? [], SourceValues = row.Entry?.SourceValues.DeepClone().AsBsonDocument ?? []
        };
    }

    private static WriteResult? Undecidable(RegisterDefinition definition, object? status, FinancialCaller caller) =>
        status is string text && definition.DecisionStatuses.Contains(text) && !caller.May(A360Actions.Approve)
            ? new WriteResult(WriteStatus.Forbidden, $"Your role doesn't allow you to set the status to {text}. Ask someone who can approve in {FinancialCaller.Module}.")
            : null;

    /// <summary>What was approved or rejected can only be changed by someone who may decide.</summary>
    private static WriteResult? Decided(RegisterDefinition definition, string? status, FinancialCaller caller) =>
        status is not null && definition.DecisionStatuses.Contains(status) && !caller.May(A360Actions.Approve)
            ? new WriteResult(WriteStatus.Forbidden, $"This record is {status}; only someone who can approve in {FinancialCaller.Module} may change it.")
            : null;

    /// <summary>A revaluation or impairment needs a book value to start from.</summary>
    private static void CheckValuation(
        FinancialLedger ledger, RegisterDefinition definition, LedgerAsset asset, string key, DateTime? createdAt, Func<string, object?> value, Dictionary<string, string[]> errors)
    {
        if (definition.Slug is not (Revaluation or Impairment)) return;
        if (FinancialLedger.ValuationOf(definition.Slug, key, createdAt, value) is not { } valuation)
        {
            errors["valueInUse"] = ["Give the value in use, the fair value less costs of disposal, or both"];
            return;
        }

        var book = ledger.BookAt(asset, valuation.Date, valuation);
        if (book.NetBookValue is not { } carrying) errors["assetId"] = [$"{asset.Key} has no cost yet, so it has no book value"];
        else if (valuation.Date > ledger.Now) errors["date"] = ["The date can't be in the future"];
        else if (valuation.Date < book.Start) errors["date"] = [$"The date is before the asset's depreciation starts ({book.Start:yyyy-MM-dd})"];
        else if (!ledger.HeldAt(asset, valuation.Date)) errors["date"] = [$"{asset.Key} was disposed of by then"];
        else if (!valuation.IsImpairment && valuation.Value > carrying && carrying <= book.ResidualValue && book.Rule.Depreciates && valuation.RemainingLife is null)
        {
            errors["remainingLife"] = ["The asset is fully depreciated; give its remaining useful life"];
        }
    }

    private static string? AssetReference(RegisterDefinition definition, IReadOnlyDictionary<string, JsonElement> body, Dictionary<string, object?> values)
    {
        // Registers whose form only has a name also take an assetId.
        var id = body.FirstOrDefault(b => b.Key.Equals("assetId", StringComparison.OrdinalIgnoreCase)).Value;
        if (definition.AssetField is null) return null;
        return id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } given ? given : values.GetValueOrDefault(definition.AssetField) as string;
    }

    /// <summary>What the asset register says about the row's asset: not stored, so it follows the asset.</summary>
    private static bool IsAssetValue(RegisterDefinition definition, string field) => field switch
    {
        "assetName" => definition.AssetField != "assetName",
        "category" => definition.Slug != PartConsumptions,
        "assetCategory" or "location" => true,
        _ => false
    };

    private static void DropAssetValues(RegisterDefinition definition, LedgerAsset? asset, Dictionary<string, object?> values)
    {
        foreach (var field in definition.Fields.Where(f => f.AssetOwned || (asset is not null && IsAssetValue(definition, f.Key)))) values.Remove(field.Key);
        if (asset is null) return;
        if (definition.AssetField is "assetId") values["assetId"] = asset.Key;
        if (definition.AssetField is "assetName" && asset.Source.Name is { } name) values["assetName"] = name;
    }

    private static FinancialRow Preview(FinancialEntry entry, LedgerAsset? asset) => new(entry.Key, asset, entry.Values.ToDictionary(v => v.Name, v => BsonValues.FromBson(v.Value)));

    /// <summary>A form sends dates without a time and times without seconds; that alone is no change.</summary>
    private static bool SameInput(Field field, object? sent, object? current) => (sent, current) switch
    {
        (DateTime a, DateTime b) when field.Type == FieldType.Date => a.Date == b.Date,
        (DateTime a, DateTime b) => Math.Abs((a - b).TotalSeconds) < 60 && a.Minute == b.Minute,
        _ => BsonValues.Same(sent, current)
    };

    private static BsonDocument Document(IEnumerable<KeyValuePair<string, object?>> values) => new(values.Select(v => new BsonElement(v.Key, BsonValues.ToBson(v.Value))));

    private static void Note(FinancialEntry entry, string action, string? reason, FinancialCaller caller, BsonDocument from, BsonDocument to) =>
        entry.History.Add(new FinancialEntryChange
        {
            At = DateTime.UtcNow, By = caller.UserName, Action = action, Reason = reason, From = from.DeepClone().AsBsonDocument, To = to.DeepClone().AsBsonDocument
        });
}
