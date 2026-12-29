using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.ReportAnalytics.Repository.Repositories;

/// <summary>
/// Read-only access to the records other services own (inventory, contracts, tracking, inspection, WIP …), limited to one
/// tenant / client. Used by the analytics pages that summarise more than the asset and maintenance records.
/// </summary>
public interface IAnalyticsSourceRepository
{
    Task<IReadOnlyList<BsonDocument>> ReadAsync(
        string collection, string? tenantId, string? clientId, BsonDocument? filter = null, IReadOnlyCollection<string>? fields = null,
        int? limit = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BsonDocument>> AggregateAsync(
        string collection, string? tenantId, string? clientId, BsonDocument? filter, IReadOnlyCollection<BsonDocument> stages, CancellationToken cancellationToken = default);

    Task<long> CountAsync(string collection, string? tenantId, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class AnalyticsSourceRepository(IMongoDatabase database) : IAnalyticsSourceRepository
{
    public async Task<IReadOnlyList<BsonDocument>> ReadAsync(
        string collection, string? tenantId, string? clientId, BsonDocument? filter = null, IReadOnlyCollection<string>? fields = null,
        int? limit = null, CancellationToken cancellationToken = default)
    {
        var find = database.GetCollection<BsonDocument>(collection).Find(Match(tenantId, clientId, filter));
        if (fields is { Count: > 0 })
        {
            find = find.Project<BsonDocument>(new BsonDocument(fields.Select(field => new BsonElement(field, 1))));
        }

        return await find.Limit(limit).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BsonDocument>> AggregateAsync(
        string collection, string? tenantId, string? clientId, BsonDocument? filter, IReadOnlyCollection<BsonDocument> stages, CancellationToken cancellationToken = default)
    {
        BsonDocument[] pipeline = [new BsonDocument("$match", Match(tenantId, clientId, filter)), .. stages];
        using var cursor = await database.GetCollection<BsonDocument>(collection).AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken);
        return await cursor.ToListAsync(cancellationToken);
    }

    public Task<long> CountAsync(string collection, string? tenantId, string? clientId, CancellationToken cancellationToken = default) =>
        database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(Match(tenantId, clientId, null), cancellationToken: cancellationToken);

    private static BsonDocument Match(string? tenantId, string? clientId, BsonDocument? filter)
    {
        var match = new BsonDocument("is_deleted", new BsonDocument("$ne", true));
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            match["tenant_id"] = tenantId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(clientId))
        {
            match["client_id"] = clientId.Trim();
        }

        return filter is null || filter.ElementCount == 0 ? match : new BsonDocument("$and", new BsonArray { match, filter });
    }
}

/// <summary>Reads values from source records by dotted path; missing or badly typed values are null.</summary>
public static class BsonFields
{
    public static BsonValue? Value(this BsonDocument document, string path)
    {
        BsonValue current = document;
        foreach (var part in path.Split('.'))
        {
            if (!current.IsBsonDocument || !current.AsBsonDocument.TryGetValue(part, out current!))
            {
                return null;
            }
        }

        return current.IsBsonNull ? null : current;
    }

    public static string? Text(this BsonDocument document, string path)
    {
        var text = document.Value(path) switch { null => null, { IsString: true } value => value.AsString, var value => value.ToString() };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>A stored date, or a date kept as text ("2026-10-22", "2026-10-14T10:58:00"), read as UTC.</summary>
    public static DateTime? Date(this BsonDocument document, string path) => document.Value(path) switch
    {
        { IsValidDateTime: true } value => value.ToUniversalTime(),
        { IsString: true } value when DateTime.TryParse(
            value.AsString, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
        _ => null
    };

    public static double? Number(this BsonDocument document, string path) => document.Value(path) switch
    {
        { IsNumeric: true } value => value.ToDouble(),
        { IsString: true } value when double.TryParse(value.AsString, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null
    };

    public static bool Flag(this BsonDocument document, string path) => document.Value(path) is { IsBoolean: true } value && value.AsBoolean;

    public static IEnumerable<BsonDocument> Items(this BsonDocument document, string path) =>
        document.Value(path) is { IsBsonArray: true } value ? value.AsBsonArray.OfType<BsonDocument>() : [];

    public static IEnumerable<string> Texts(this BsonDocument document, string path) =>
        document.Value(path) is { IsBsonArray: true } value ? value.AsBsonArray.Where(item => item.IsString).Select(item => item.AsString.Trim()) : [];

    public static string Key(this BsonDocument document) => document["_id"].ToString()!;
}
