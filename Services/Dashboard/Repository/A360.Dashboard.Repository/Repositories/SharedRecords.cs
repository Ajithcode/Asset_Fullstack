using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Dashboard.Repository.Repositories;

/// <summary>Tolerant, read-only access to the records other services own in the shared database, for the dashboard screens.</summary>
internal static class SharedRecords
{
    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    // Statuses are matched ignoring case, as everywhere else in the services.
    public static readonly Collation CaseInsensitive = new("en", strength: CollationStrength.Secondary);

    public static Task<List<BsonDocument>> FindAsync(
        IMongoDatabase database, string collection, FilterDefinition<BsonDocument> match, string[] fields, CancellationToken ct) =>
        database.GetCollection<BsonDocument>(collection)
            .Find(match, new FindOptions { Collation = CaseInsensitive })
            .Project(new BsonDocument(fields.Select(field => new BsonElement(field, 1))))
            .ToListAsync(ct);

    /// <summary>Not deleted, and the client's own or shared by every client (no client_id); a null client sees everything.</summary>
    public static FilterDefinition<BsonDocument> Visible(string? clientId)
    {
        var visible = F.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId) ? visible : visible & F.In("client_id", new BsonValue[] { clientId.Trim(), BsonNull.Value });
    }

    public static FilterDefinition<BsonDocument> Between(string field, DateTime fromUtc, DateTime toUtc) => F.Gte(field, fromUtc) & F.Lt(field, toUtc);

    public static string IdOf(BsonDocument document) => document["_id"].ToString()!;

    /// <summary>The value at a dotted path; null when missing or null.</summary>
    public static BsonValue? Value(BsonDocument document, string path)
    {
        BsonValue current = document;
        foreach (var part in path.Split('.'))
        {
            if (!current.IsBsonDocument || !current.AsBsonDocument.TryGetValue(part, out current!)) return null;
        }

        return current.IsBsonNull ? null : current;
    }

    public static string? Text(BsonDocument document, string path) =>
        Value(document, path)?.ToString()?.Trim() is { Length: > 0 } text ? text : null;

    public static DateTime? Date(BsonDocument document, string path) => Value(document, path) switch
    {
        { IsValidDateTime: true } value => value.ToUniversalTime(),
        { IsString: true } value when DateTime.TryParse(value.AsString, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) => parsed,
        _ => null
    };

    public static double? Number(BsonDocument document, string path) => Value(document, path) is { IsNumeric: true } value ? value.ToDouble() : null;

    public static IEnumerable<BsonDocument> Items(BsonDocument document, string path) =>
        Value(document, path) is { IsBsonArray: true } value ? value.AsBsonArray.OfType<BsonDocument>() : [];

    /// <summary>A useful life in years; null when it is not given in time.</summary>
    public static double? Years(double? value, string? unit) => value is not > 0 ? null
        : unit?.StartsWith("Month", StringComparison.OrdinalIgnoreCase) == true ? value / 12
        : unit?.StartsWith("Day", StringComparison.OrdinalIgnoreCase) == true ? value / 365.25
        : unit is null || unit.StartsWith("Year", StringComparison.OrdinalIgnoreCase) ? value
        : null; // hours or cycles say nothing about age
}
