using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Repository.Sequences;

/// <summary>How a service numbers a record type when Administration has no numbering sequence for it.</summary>
/// <param name="CounterName">The counter used so far, so numbering continues where it was.</param>
/// <param name="Format">Turns the counter value into the number, e.g. n => $"CO-{year}-{n:D4}".</param>
public sealed record NumberingDefault(string CounterName, Func<long, string> Format);

/// <summary>
/// Record numbers for every module. For a module + record type the first rule that applies wins:
/// <list type="number">
/// <item>an active format of Shared Platform Services › Numbering Engine (platform_numbering_formats), e.g. "WO-{YYYY}-{SEQ:5}";</item>
/// <item>an active sequence of Administration → Numbering Sequences (administration_numbering_sequences): prefix, separator,
/// digits, start, increment and reset (Never / Yearly / Monthly);</item>
/// <item>the service's built-in default (<see cref="NumberingDefault"/>), which keeps its existing format and counter.</item>
/// </list>
/// The client's own format / sequence is used before a shared one (no client). Every number issued is noted in the
/// Numbering Engine's catalogue of record types (platform_numbering_record_types).
/// </summary>
public interface INumberingService
{
    /// <summary>The next number for the record type.</summary>
    Task<string> NextAsync(string module, string recordType, NumberingDefault fallback, string? clientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The next number, with values for a format's {CTX:name} tokens (site, location, department …); formats without
    /// them, sequences and built-in defaults ignore them.
    /// </summary>
    Task<string> NextAsync(
        string module, string recordType, NumberingDefault fallback, string? clientId, IReadOnlyDictionary<string, string>? context,
        CancellationToken cancellationToken = default) =>
        NextAsync(module, recordType, fallback, clientId, cancellationToken);
}

/// <summary>Where a record type's numbers come from: Format (Numbering Engine), Sequence (Administration) or Default (built in).</summary>
public sealed record NumberingRule(string Source, string? Id, string? Code, string Description, BsonDocument? Document)
{
    public const string FormatSource = "Format";
    public const string SequenceSource = "Sequence";
    public const string DefaultSource = "Default";
}

/// <summary>The number the record type would get next (nothing is taken); null when it can't be told (built-in default).</summary>
public sealed record NumberingPeek(NumberingRule Rule, string? NextNumber, string? CounterName, long CounterValue);

public sealed class NumberingService : INumberingService
{
    public const string SequencesCollection = "administration_numbering_sequences";
    public const string FormatsCollection = "platform_numbering_formats";
    public const string CatalogCollection = "platform_numbering_record_types";

    private readonly IMongoCollection<BsonDocument> _sequences;
    private readonly IMongoCollection<BsonDocument> _formats;
    private readonly IMongoCollection<BsonDocument> _catalog;
    private readonly IMongoCollection<BsonDocument> _counterValues;
    private readonly ISequenceGenerator _counters;
    private readonly Func<DateTime> _clock;

    public NumberingService(IMongoDatabase database, ISequenceGenerator counters)
        : this(database, counters, () => DateTime.UtcNow)
    {
    }

    public NumberingService(IMongoDatabase database, ISequenceGenerator counters, Func<DateTime> clock)
    {
        _sequences = database.GetCollection<BsonDocument>(SequencesCollection);
        _formats = database.GetCollection<BsonDocument>(FormatsCollection);
        _catalog = database.GetCollection<BsonDocument>(CatalogCollection);
        _counterValues = database.GetCollection<BsonDocument>(MongoSequenceGenerator.CollectionName);
        _counters = counters;
        _clock = clock;
    }

    public Task<string> NextAsync(string module, string recordType, NumberingDefault fallback, string? clientId, CancellationToken cancellationToken = default) =>
        NextAsync(module, recordType, fallback, clientId, null, cancellationToken);

    public async Task<string> NextAsync(
        string module, string recordType, NumberingDefault fallback, string? clientId, IReadOnlyDictionary<string, string>? context,
        CancellationToken cancellationToken = default)
    {
        var now = _clock();
        var rule = await ResolveAsync(module, recordType, clientId, cancellationToken);
        var number = rule.Source switch
        {
            NumberingRule.FormatSource => await NextFromFormatAsync(rule, context, now, cancellationToken),
            NumberingRule.SequenceSource => await NextFromSequenceAsync(rule.Document!, now, cancellationToken),
            _ => fallback.Format(await _counters.GetNextValueAsync(fallback.CounterName, cancellationToken))
        };

        await NoteAsync(module, recordType, clientId, number, rule, fallback.CounterName, now, cancellationToken);
        return number;
    }

    /// <summary>The rule in effect for the record type: Numbering Engine format, Administration sequence or built-in default.</summary>
    public async Task<NumberingRule> ResolveAsync(string module, string recordType, string? clientId, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(_formats, module, recordType, clientId, cancellationToken) is { } format)
        {
            return new NumberingRule(NumberingRule.FormatSource, format["_id"].ToString(), Text(format, "code"),
                $"Numbering Engine format {Text(format, "code")}: {Text(format, "pattern")}", format);
        }

        if (await FindAsync(_sequences, module, recordType, clientId, cancellationToken) is { } sequence)
        {
            return new NumberingRule(NumberingRule.SequenceSource, Text(sequence, "sequence_id") ?? sequence["_id"].ToString(), Text(sequence, "sequence_code"),
                $"Administration sequence {Text(sequence, "sequence_code")}: prefix {Text(sequence, "prefix")}, {Number(sequence, "number_length", 4)} digits, reset {Text(sequence, "reset_frequency") ?? "Never"}",
                sequence);
        }

        return new NumberingRule(NumberingRule.DefaultSource, null, null, "The module's built-in default", null);
    }

    /// <summary>The number the record type would get next, without taking it.</summary>
    public async Task<NumberingPeek> PeekAsync(
        string module, string recordType, string? clientId, IReadOnlyDictionary<string, string>? context, string? defaultCounterName,
        CancellationToken cancellationToken = default)
    {
        var now = _clock();
        var rule = await ResolveAsync(module, recordType, clientId, cancellationToken);
        switch (rule.Source)
        {
            case NumberingRule.FormatSource:
            {
                var (counter, render) = FormatCounter(rule, context, now);
                var current = await CounterValueAsync(counter, cancellationToken);
                return new NumberingPeek(rule, render(current + 1), counter, current);
            }

            case NumberingRule.SequenceSource:
            {
                var (counter, render) = SequenceCounter(rule.Document!, now);
                var current = await CounterValueAsync(counter, cancellationToken);
                return new NumberingPeek(rule, render(current + 1), counter, current);
            }

            default:
                return new NumberingPeek(rule, null, defaultCounterName,
                    defaultCounterName is null ? 0 : await CounterValueAsync(defaultCounterName, cancellationToken));
        }
    }

    /// <summary>The number a format (stored document of platform_numbering_formats) would give next, active or not.</summary>
    public async Task<NumberingPeek> PeekFormatAsync(BsonDocument format, IReadOnlyDictionary<string, string>? context, CancellationToken cancellationToken = default)
    {
        var rule = new NumberingRule(NumberingRule.FormatSource, format["_id"].ToString(), Text(format, "code"),
            $"Numbering Engine format {Text(format, "code")}: {Text(format, "pattern")}", format);
        var (counter, render) = FormatCounter(rule, context, _clock());
        var current = await CounterValueAsync(counter, cancellationToken);
        return new NumberingPeek(rule, render(current + 1), counter, current);
    }

    private async Task<string> NextFromFormatAsync(NumberingRule rule, IReadOnlyDictionary<string, string>? context, DateTime now, CancellationToken cancellationToken)
    {
        var (counter, render) = FormatCounter(rule, context, now);
        var number = render(await _counters.GetNextValueAsync(counter, cancellationToken));
        try
        {
            // "Last Generated" of the Numbering Engine's Sequence Control (best effort, like the catalogue).
            await _counterValues.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", counter), Builders<BsonDocument>.Update.Max("last_issued_at", now),
                cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Informational.
        }

        return number;
    }

    private (string Counter, Func<long, string> Render) FormatCounter(NumberingRule rule, IReadOnlyDictionary<string, string>? context, DateTime now)
    {
        var format = rule.Document!;
        var pattern = Text(format, "pattern") ?? "{SEQ}";
        var prefix = Text(format, "prefix");
        var start = Number(format, "start_number", 1);
        var step = Math.Max(1, Number(format, "increment_by", 1));
        var local = NumberFormatTemplate.Local(now, Text(format, "time_zone"));
        var defaults = format.TryGetValue("context_defaults", out var d) && d.IsBsonDocument
            ? d.AsBsonDocument.Elements.Where(e => e.Value.IsString).ToDictionary(e => e.Name, e => e.Value.AsString, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var values = NumberFormatTemplate.ContextValues(pattern, context, defaults);
        var shared = format.TryGetValue("shared_counter", out var s) && s.IsBoolean && s.AsBoolean;
        var scope = NumberFormatTemplate.Scopes.KeysOf(Text(format, "sequence_scope"));
        int? padding = format.TryGetValue("padding_length", out var p) && p.IsNumeric ? (int)Math.Clamp(p.ToInt64(), 1, 18) : null;
        if (format.TryGetValue("leading_zeros", out var zeros) && zeros.IsBoolean && !zeros.AsBoolean) padding = 1;
        var counter = NumberFormatTemplate.CounterName(rule.Id!, NumberFormatTemplate.Period(Text(format, "reset_frequency"), local), values, shared, scope);
        return (counter, n => NumberFormatTemplate.Render(pattern, prefix, start + (n - 1) * step, local, values, padding));
    }

    private async Task<string> NextFromSequenceAsync(BsonDocument sequence, DateTime now, CancellationToken cancellationToken)
    {
        var (counter, render) = SequenceCounter(sequence, now);
        return render(await _counters.GetNextValueAsync(counter, cancellationToken));
    }

    private static (string Counter, Func<long, string> Render) SequenceCounter(BsonDocument sequence, DateTime now)
    {
        var reset = Text(sequence, "reset_frequency") ?? "Never";
        var period = reset.Equals("Yearly", StringComparison.OrdinalIgnoreCase) ? now.ToString("yyyy")
            : reset.Equals("Monthly", StringComparison.OrdinalIgnoreCase) ? now.ToString("yyyyMM")
            : null;

        var sequenceId = Text(sequence, "sequence_id") ?? sequence["_id"].ToString();
        var counter = period is null ? $"numbering:{sequenceId}" : $"numbering:{sequenceId}:{period}";
        var start = Number(sequence, "start_number", 1);
        var step = Math.Max(1, Number(sequence, "increment_by", 1));
        var digits = (int)Math.Clamp(Number(sequence, "number_length", 4), 1, 18);
        var separator = sequence.TryGetValue("separator", out var sep) && sep.IsString ? sep.AsString : "-";
        var prefix = Text(sequence, "prefix");
        return (counter, n =>
        {
            var parts = new[] { prefix, period, (start + (n - 1) * step).ToString().PadLeft(digits, '0') }.Where(part => !string.IsNullOrEmpty(part));
            return string.Join(separator, parts);
        });
    }

    private async Task<long> CounterValueAsync(string counter, CancellationToken cancellationToken)
    {
        var document = await _counterValues.Find(Builders<BsonDocument>.Filter.Eq("_id", counter)).FirstOrDefaultAsync(cancellationToken);
        return document is not null && document.TryGetValue("seq", out var seq) && seq.IsNumeric ? seq.ToInt64() : 0;
    }

    private static async Task<BsonDocument?> FindAsync(
        IMongoCollection<BsonDocument> collection, string module, string recordType, string? clientId, CancellationToken cancellationToken)
    {
        var filter = Builders<BsonDocument>.Filter;
        var query = filter.Ne("is_deleted", true)
            & filter.Regex("module", Exact(module))
            & filter.Regex("record_type", Exact(recordType))
            & filter.Regex("status", Exact("Active"));

        var candidates = await collection.Find(query).ToListAsync(cancellationToken);
        return candidates.FirstOrDefault(doc => !string.IsNullOrWhiteSpace(clientId) && Text(doc, "client_id") == clientId)
               ?? candidates.FirstOrDefault(doc => Text(doc, "client_id") is null);
    }

    /// <summary>Notes the number in the catalogue of record types (best effort: numbering never fails because of it).</summary>
    private async Task NoteAsync(
        string module, string recordType, string? clientId, string number, NumberingRule rule, string defaultCounter, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            var update = Builders<BsonDocument>.Update
                .SetOnInsert("module", module.Trim())
                .SetOnInsert("record_type", recordType.Trim())
                .SetOnInsert("client_id", string.IsNullOrWhiteSpace(clientId) ? BsonNull.Value : (BsonValue)clientId)
                .SetOnInsert("first_issued_at", now)
                .Set("last_number", number)
                .Set("last_issued_at", now)
                .Set("last_source", rule.Source)
                .Set("last_rule_code", rule.Code is null ? BsonNull.Value : (BsonValue)rule.Code)
                .Set("default_counter", defaultCounter)
                .Inc("issued_count", 1L);
            await _catalog.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", CatalogKey(module, recordType, clientId)), update,
                new UpdateOptions { IsUpsert = true }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The catalogue is informational.
        }
    }

    public static string CatalogKey(string module, string recordType, string? clientId) =>
        $"{(string.IsNullOrWhiteSpace(clientId) ? "*" : clientId)}|{module.Trim().ToLowerInvariant()}|{recordType.Trim().ToLowerInvariant()}";

    private static BsonRegularExpression Exact(string value) =>
        new($"^{System.Text.RegularExpressions.Regex.Escape(value.Trim())}$", "i");

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;

    private static long Number(BsonDocument document, string name, long fallback) =>
        document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToInt64() : fallback;
}
