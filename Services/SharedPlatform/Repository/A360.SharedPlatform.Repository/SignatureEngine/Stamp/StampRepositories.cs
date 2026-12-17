using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.Stamp;

public sealed class StampDesignRepository(IMongoDatabase database)
    : MongoRepository<StampDesign>(database.GetCollection<StampDesign>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signature_stamps";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<StampDesign> F => Builders<StampDesign>.Filter;

    /// <summary>The client's stamps and the shared ones (no client).</summary>
    public static FilterDefinition<StampDesign> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<StampDesign>> SearchAsync(
        string? clientId, string? type, string? status, string? search, CancellationToken cancellationToken = default, string? category = null)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(type)) query &= F.Regex(x => x.Type, MongoText.Exactly(type));
        if (!string.IsNullOrWhiteSpace(category)) query &= F.Regex(x => x.Category, MongoText.Exactly(category));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Text, pattern);
        }

        return await Find(query).SortBy(x => x.Name).ToListAsync(cancellationToken);
    }

    public async Task<StampDesign?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By code: the client's own before a shared one.</summary>
    public async Task<StampDesign?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default)
    {
        var found = await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).ToListAsync(cancellationToken);
        return found.FirstOrDefault(s => s.ClientId == clientId) ?? found.FirstOrDefault();
    }

    public async Task<StampDesign?> SeededAsync(string seedKey, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.SeedKey, seedKey) & F.Eq(x => x.ClientId, null)).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<StampDesign>(
            Builders<StampDesign>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions<StampDesign>
            {
                Name = "ux_platform_signature_stamp_code", Unique = true, Collation = IgnoreCase, PartialFilterExpression = new BsonDocument("is_deleted", false)
            }), cancellationToken: cancellationToken);
}

public sealed class StampImpressionRepository(IMongoDatabase database)
    : MongoRepository<StampImpression>(database.GetCollection<StampImpression>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_stamp_impressions";

    private static FilterDefinitionBuilder<StampImpression> F => Builders<StampImpression>.Filter;

    private static FilterDefinition<StampImpression> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<StampImpression>> ForSubjectAsync(string? clientId, SubjectQuery subject, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & subject.Filter<StampImpression>()).SortBy(x => x.AppliedAt).Limit(1000).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StampImpression>> ForStampAsync(string stampId, int limit, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.StampId, stampId)).SortByDescending(x => x.AppliedAt).Limit(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);

    public async Task<StampImpression?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The Stamp cards: impressions since <paramref name="since"/>, subjects (documents and records) ever stamped, and the last use.</summary>
    public async Task<(long UsedSince, long SubjectsStamped, DateTime? LastUsedAt)> FiguresAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default)
    {
        var valid = Visible(clientId) & F.Ne(x => x.Status, "Revoked");
        var used = await Collection.CountDocumentsAsync(valid & F.Gte(x => x.AppliedAt, since), cancellationToken: cancellationToken);
        var subjects = await Collection.Aggregate().Match(valid).Group(new BsonDocument("_id", new BsonDocument
            {
                { "kind", "$subject.kind" }, { "document", "$subject.document_id" }, { "module", "$subject.module" }, { "type", "$subject.record_type" },
                { "record", "$subject.record_id" }
            }))
            .Count().FirstOrDefaultAsync(cancellationToken);
        var last = await Find(valid).SortByDescending(x => x.AppliedAt).Limit(1).FirstOrDefaultAsync(cancellationToken);
        return (used, subjects?.Count ?? 0, last?.AppliedAt);
    }

    /// <summary>How often each stamp has been used (not revoked) and when last.</summary>
    public async Task<IReadOnlyDictionary<string, (long Count, DateTime LastUsedAt)>> UsageAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId) & F.Ne(x => x.Status, "Revoked"))
            .Group(new BsonDocument { { "_id", "$stamp_id" }, { "count", new BsonDocument("$sum", 1) }, { "last", new BsonDocument("$max", "$applied_at") } })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r["_id"].ToString()!, r => ((long)r["count"].ToInt64(), r["last"].ToUniversalTime()));
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<StampImpression>(Builders<StampImpression>.IndexKeys.Ascending(x => x.ClientId).Ascending("subject.key"),
                new CreateIndexOptions { Name = "ix_platform_stamp_impression_subject" }),
            new CreateIndexModel<StampImpression>(Builders<StampImpression>.IndexKeys.Ascending(x => x.StampId).Descending(x => x.AppliedAt),
                new CreateIndexOptions { Name = "ix_platform_stamp_impression_stamp" })
        ], cancellationToken);
}

/// <summary>Pictures of image stamps, one per content (id = SHA-256).</summary>
public sealed class StampImageRepository(IMongoDatabase database)
{
    public const string CollectionName = "platform_stamp_images";

    private readonly IMongoCollection<StampImage> _images = database.GetCollection<StampImage>(CollectionName);

    public Task PutAsync(string sha256, byte[] data, CancellationToken cancellationToken = default) =>
        _images.UpdateOneAsync(Builders<StampImage>.Filter.Eq(x => x.Id, sha256),
            Builders<StampImage>.Update.SetOnInsert(x => x.Data, data).SetOnInsert(x => x.CreatedAt, DateTime.UtcNow),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

    public async Task<byte[]?> GetAsync(string? sha256, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(sha256)
            ? null
            : (await _images.Find(Builders<StampImage>.Filter.Eq(x => x.Id, sha256)).FirstOrDefaultAsync(cancellationToken))?.Data;
}
