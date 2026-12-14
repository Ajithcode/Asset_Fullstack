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

    public async Task<IReadOnlyList<StampDesign>> SearchAsync(string? clientId, string? type, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(type)) query &= F.Regex(x => x.Type, MongoText.Exactly(type));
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

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<StampImpression>(Builders<StampImpression>.IndexKeys.Ascending(x => x.ClientId).Ascending("subject.key"),
                new CreateIndexOptions { Name = "ix_platform_stamp_impression_subject" }),
            new CreateIndexModel<StampImpression>(Builders<StampImpression>.IndexKeys.Ascending(x => x.StampId).Descending(x => x.AppliedAt),
                new CreateIndexOptions { Name = "ix_platform_stamp_impression_stamp" })
        ], cancellationToken);
}
