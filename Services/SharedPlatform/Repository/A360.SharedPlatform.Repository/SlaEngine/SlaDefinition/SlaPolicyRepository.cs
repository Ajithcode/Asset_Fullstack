using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SlaEngine.SlaDefinition;

public sealed class SlaPolicyRepository(IMongoDatabase database)
    : MongoRepository<SlaPolicy>(database.GetCollection<SlaPolicy>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_sla_definitions";

    private static FilterDefinitionBuilder<SlaPolicy> F => Builders<SlaPolicy>.Filter;

    /// <summary>The client's SLAs and the shared ones (no client).</summary>
    public static FilterDefinition<SlaPolicy> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<SlaPolicy>> SearchAsync(
        string? clientId, string? sourceModule, string? recordType, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(sourceModule)) query &= F.Regex(x => x.SourceModule, MongoText.Exactly(sourceModule));
        if (!string.IsNullOrWhiteSpace(recordType)) query &= F.Regex(x => x.RecordType, MongoText.Exactly(recordType));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.SourceModule, pattern) | F.Regex(x => x.RecordType, pattern);
        }

        return await Find(query).SortBy(x => x.SourceModule).ThenBy(x => x.RecordType).ThenByDescending(x => x.Priority).ToListAsync(cancellationToken);
    }

    public async Task<SlaPolicy?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The SLA with this code; the client's own before a shared one.</summary>
    public async Task<SlaPolicy?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).ToListAsync(cancellationToken))
        .OrderByDescending(p => p.ClientId is not null).FirstOrDefault();

    public async Task<bool> CodeTakenAsync(string code, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Code, MongoText.Exactly(code));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    /// <summary>Codes of the SLAs that count their targets in this working calendar.</summary>
    public async Task<IReadOnlyList<string>> CodesUsingCalendarAsync(string calendarCode, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.CalendarCode, MongoText.Exactly(calendarCode))).Project(x => x.Code).ToListAsync(cancellationToken);

    /// <summary>Active SLAs for records of this module and type, best first (priority, then the client's own).</summary>
    public async Task<IReadOnlyList<SlaPolicy>> CandidatesAsync(string? clientId, string sourceModule, string recordType, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.Status, SlaPolicyStatus.Active)
                    & F.Regex(x => x.SourceModule, MongoText.Exactly(sourceModule)) & F.Regex(x => x.RecordType, MongoText.Exactly(recordType)))
            .ToListAsync(cancellationToken))
        .OrderByDescending(p => p.Priority).ThenByDescending(p => p.ClientId is not null).ThenByDescending(p => p.Conditions.Count).ToList();

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<SlaPolicy>(
                Builders<SlaPolicy>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<SlaPolicy>
                {
                    Name = "ux_platform_sla_definition_code",
                    Unique = true,
                    Collation = new Collation("en", strength: CollationStrength.Secondary),
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<SlaPolicy>(
                Builders<SlaPolicy>.IndexKeys.Ascending(x => x.SourceModule).Ascending(x => x.RecordType).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_platform_sla_definition_scope" })
        ], cancellationToken);
}
