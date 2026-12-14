using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NumberingEngine.AutoNumbering;

public sealed record IssuedNumberQuery(
    string? ClientId,
    string? Module = null,
    string? RecordType = null,
    string? Status = null,
    string? Reference = null,
    string? Search = null,
    DateTime? From = null,
    DateTime? To = null,
    int Limit = 200);

public sealed class IssuedNumberRepository(IMongoDatabase database)
    : MongoRepository<IssuedNumber>(database.GetCollection<IssuedNumber>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_numbering_issued";

    private static FilterDefinitionBuilder<IssuedNumber> F => Builders<IssuedNumber>.Filter;

    public static FilterDefinition<IssuedNumber> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<IssuedNumber>> SearchAsync(IssuedNumberQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Module)) filter &= F.Regex(x => x.Module, MongoText.Exactly(query.Module));
        if (!string.IsNullOrWhiteSpace(query.RecordType)) filter &= F.Regex(x => x.RecordType, MongoText.Exactly(query.RecordType));
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (!string.IsNullOrWhiteSpace(query.Reference)) filter &= F.Eq(x => x.Reference, query.Reference.Trim());
        if (!string.IsNullOrWhiteSpace(query.Search)) filter &= F.Regex(x => x.Number, MongoText.Containing(query.Search));
        if (query.From is { } from) filter &= F.Gte(x => x.IssuedAt, from);
        if (query.To is { } to) filter &= F.Lt(x => x.IssuedAt, to);
        return await Find(filter).SortByDescending(x => x.IssuedAt).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Earlier issues of the same number for the module + record type.</summary>
    public async Task<IReadOnlyList<IssuedNumber>> SameNumberAsync(string? clientId, string module, string recordType, string number, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.Module, MongoText.Exactly(module))
                   & F.Regex(x => x.RecordType, MongoText.Exactly(recordType)) & F.Eq(x => x.Number, number)).ToListAsync(cancellationToken);

    public async Task<IssuedNumber?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<IssuedNumber>(
                Builders<IssuedNumber>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Module).Ascending(x => x.RecordType).Ascending(x => x.Number),
                new CreateIndexOptions { Name = "ix_platform_numbering_issued_number" }),
            new CreateIndexModel<IssuedNumber>(
                Builders<IssuedNumber>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.IssuedAt),
                new CreateIndexOptions { Name = "ix_platform_numbering_issued_at" }),
            new CreateIndexModel<IssuedNumber>(
                Builders<IssuedNumber>.IndexKeys.Ascending(x => x.Reference),
                new CreateIndexOptions { Name = "ix_platform_numbering_issued_reference" })
        ], cancellationToken);
}
