using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Repository.Sequences;

/// <summary>How a service numbers a record type when Administration has no numbering sequence for it.</summary>
/// <param name="CounterName">The counter used so far, so numbering continues where it was.</param>
/// <param name="Format">Turns the counter value into the number, e.g. n => $"CO-{year}-{n:D4}".</param>
public sealed record NumberingDefault(string CounterName, Func<long, string> Format);

/// <summary>
/// Record numbers configured in Administration → Numbering Sequences (administration_numbering_sequences): prefix,
/// separator, digits, start, increment and reset (Never / Yearly / Monthly) per module and record type.
/// </summary>
public interface INumberingService
{
    /// <summary>
    /// The next number for the record type. Uses the client's active sequence for module + record type, else a shared
    /// one (no client), else <paramref name="fallback"/>, which keeps the service's existing format and counter.
    /// </summary>
    Task<string> NextAsync(string module, string recordType, NumberingDefault fallback, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class NumberingService : INumberingService
{
    public const string SequencesCollection = "administration_numbering_sequences";

    private readonly IMongoCollection<BsonDocument> _sequences;
    private readonly ISequenceGenerator _counters;
    private readonly Func<DateTime> _clock;

    public NumberingService(IMongoDatabase database, ISequenceGenerator counters)
        : this(database, counters, () => DateTime.UtcNow)
    {
    }

    public NumberingService(IMongoDatabase database, ISequenceGenerator counters, Func<DateTime> clock)
    {
        _sequences = database.GetCollection<BsonDocument>(SequencesCollection);
        _counters = counters;
        _clock = clock;
    }

    public async Task<string> NextAsync(
        string module, string recordType, NumberingDefault fallback, string? clientId, CancellationToken cancellationToken = default)
    {
        var sequence = await FindAsync(module, recordType, clientId, cancellationToken);
        if (sequence is null)
        {
            return fallback.Format(await _counters.GetNextValueAsync(fallback.CounterName, cancellationToken));
        }

        var now = _clock();
        var reset = Text(sequence, "reset_frequency") ?? "Never";
        var period = reset.Equals("Yearly", StringComparison.OrdinalIgnoreCase) ? now.ToString("yyyy")
            : reset.Equals("Monthly", StringComparison.OrdinalIgnoreCase) ? now.ToString("yyyyMM")
            : null;

        var sequenceId = Text(sequence, "sequence_id") ?? sequence["_id"].ToString();
        var counter = await _counters.GetNextValueAsync(
            period is null ? $"numbering:{sequenceId}" : $"numbering:{sequenceId}:{period}", cancellationToken);

        var start = Number(sequence, "start_number", 1);
        var step = Math.Max(1, Number(sequence, "increment_by", 1));
        var value = start + (counter - 1) * step;
        var digits = (int)Math.Clamp(Number(sequence, "number_length", 4), 1, 18);
        var separator = sequence.TryGetValue("separator", out var sep) && sep.IsString ? sep.AsString : "-";

        var parts = new[] { Text(sequence, "prefix"), period, value.ToString().PadLeft(digits, '0') }
            .Where(part => !string.IsNullOrEmpty(part));
        return string.Join(separator, parts);
    }

    private async Task<BsonDocument?> FindAsync(string module, string recordType, string? clientId, CancellationToken cancellationToken)
    {
        var filter = Builders<BsonDocument>.Filter;
        var query = filter.Ne("is_deleted", true)
            & filter.Regex("module", Exact(module))
            & filter.Regex("record_type", Exact(recordType))
            & filter.Regex("status", Exact("Active"));

        var candidates = await _sequences.Find(query).ToListAsync(cancellationToken);
        return candidates.FirstOrDefault(doc => !string.IsNullOrWhiteSpace(clientId) && Text(doc, "client_id") == clientId)
               ?? candidates.FirstOrDefault(doc => Text(doc, "client_id") is null);
    }

    private static BsonRegularExpression Exact(string value) =>
        new($"^{System.Text.RegularExpressions.Regex.Escape(value.Trim())}$", "i");

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;

    private static long Number(BsonDocument document, string name, long fallback) =>
        document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToInt64() : fallback;
}
