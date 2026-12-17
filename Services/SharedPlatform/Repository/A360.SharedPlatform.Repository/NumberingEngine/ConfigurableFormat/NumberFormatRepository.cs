using System.Text.RegularExpressions;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NumberingEngine.ConfigurableFormat;

/// <summary>A counter of a format: one per reset period and (unless shared) per context values.</summary>
public sealed record NumberFormatCounter(string Name, string? Period, string? Context, long Value);

public sealed class NumberFormatRepository(IMongoDatabase database)
    : MongoRepository<NumberFormat>(database.GetCollection<NumberFormat>(NumberingService.FormatsCollection)), IMongoIndexConfigurator
{
    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<NumberFormat> F => Builders<NumberFormat>.Filter;

    private IMongoCollection<BsonDocument> Counters => database.GetCollection<BsonDocument>(MongoSequenceGenerator.CollectionName);

    /// <summary>The client's formats and the shared ones (no client).</summary>
    public static FilterDefinition<NumberFormat> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<NumberFormat>> SearchAsync(
        string? clientId, string? module, string? recordType, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Regex(x => x.Module, MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(recordType)) query &= F.Regex(x => x.RecordType, MongoText.Exactly(recordType));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Pattern, pattern) | F.Regex(x => x.RecordType, pattern);
        }

        return await Find(query).SortBy(x => x.Module).ThenBy(x => x.RecordType).ToListAsync(cancellationToken);
    }

    public async Task<NumberFormat?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>The client's other active format for the module + record type, if any.</summary>
    public async Task<NumberFormat?> ActiveForAsync(string? clientId, string module, string recordType, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Status, NumberFormatStatus.Active)
                    & F.Regex(x => x.Module, MongoText.Exactly(module)) & F.Regex(x => x.RecordType, MongoText.Exactly(recordType));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Active formats the client sees (its own and shared), for the catalogue.</summary>
    public async Task<IReadOnlyList<NumberFormat>> ActiveAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Eq(x => x.Status, NumberFormatStatus.Active)).ToListAsync(cancellationToken);

    /// <summary>The format's counters, newest period first.</summary>
    public async Task<IReadOnlyList<NumberFormatCounter>> CountersAsync(string formatId, CancellationToken cancellationToken = default)
    {
        var prefix = $"numbering-format:{formatId}";
        var documents = await Counters.Find(Builders<BsonDocument>.Filter.Regex("_id", new BsonRegularExpression($"^{Regex.Escape(prefix)}(:|$)")))
            .Limit(500).ToListAsync(cancellationToken);
        return documents.Select(d =>
        {
            var name = d["_id"].AsString;
            var rest = name.Length > prefix.Length ? name[(prefix.Length + 1)..] : "";
            string? period = null, context = null;
            foreach (var part in rest.Split(':', 2, StringSplitOptions.RemoveEmptyEntries))
            {
                if (period is null && context is null && Regex.IsMatch(part, "^[0-9]{4,8}$")) period = part;
                else context = part;
            }

            return new NumberFormatCounter(name, period, context, d.TryGetValue("seq", out var seq) && seq.IsNumeric ? seq.ToInt64() : 0);
        }).OrderByDescending(c => c.Period).ThenBy(c => c.Context).ToList();
    }

    /// <summary>How many counters (number series: one per format, reset period and scope value) the formats have.</summary>
    public async Task<long> CounterCountAsync(IEnumerable<string> formatIds, CancellationToken cancellationToken = default)
    {
        var ids = formatIds.Where(MongoObjectId.IsValid).Distinct().ToList();
        if (ids.Count == 0) return 0;
        var pattern = $"^numbering-format:({string.Join("|", ids.Select(Regex.Escape))})(:|$)";
        return await Counters.CountDocumentsAsync(Builders<BsonDocument>.Filter.Regex("_id", new BsonRegularExpression(pattern)), cancellationToken: cancellationToken);
    }

    /// <summary>Sets a counter so the next number drawn from it is <paramref name="nextValue"/> (counter values count from 1).</summary>
    public Task SetCounterAsync(string name, long nextValue, CancellationToken cancellationToken = default) =>
        Counters.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", name), Builders<BsonDocument>.Update.Set("seq", Math.Max(0, nextValue - 1)),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<NumberFormat>(
                Builders<NumberFormat>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<NumberFormat>
                {
                    Name = "ux_platform_numbering_format_code", Unique = true, Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            // One active format per module + record type (per client).
            new CreateIndexModel<NumberFormat>(
                Builders<NumberFormat>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Module).Ascending(x => x.RecordType),
                new CreateIndexOptions<NumberFormat>
                {
                    Name = "ux_platform_numbering_format_active", Unique = true, Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument { { "is_deleted", false }, { "status", NumberFormatStatus.Active } }
                })
        ], cancellationToken);
}
