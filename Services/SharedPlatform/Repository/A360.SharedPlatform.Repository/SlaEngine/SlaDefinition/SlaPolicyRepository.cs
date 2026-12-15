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
        string? clientId, string? sourceModule, string? recordType, string? status, string? search, CancellationToken cancellationToken = default,
        string? businessService = null, string? priorityLevel = null)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(businessService)) query &= F.Regex(x => x.BusinessService, MongoText.Exactly(businessService));
        if (!string.IsNullOrWhiteSpace(priorityLevel)) query &= F.Regex(x => x.PriorityLevel, MongoText.Exactly(priorityLevel));
        if (!string.IsNullOrWhiteSpace(sourceModule)) query &= F.Regex(x => x.SourceModule, MongoText.Exactly(sourceModule));
        if (!string.IsNullOrWhiteSpace(recordType)) query &= F.Regex(x => x.RecordType, MongoText.Exactly(recordType));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.SourceModule, pattern) | F.Regex(x => x.RecordType, pattern)
                     | F.Regex(x => x.BusinessService, pattern);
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

    /// <summary>
    /// Active SLAs for records of this module and type, best first (precedence, then the client's own, then the most
    /// specific). An SLA without a module covers that type of record from any module; its type is its record type or any of
    /// its Applicable To.
    /// </summary>
    public async Task<IReadOnlyList<SlaPolicy>> CandidatesAsync(string? clientId, string sourceModule, string recordType, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.Status, SlaPolicyStatus.Active)
                    & (F.Regex(x => x.SourceModule, MongoText.Exactly(sourceModule)) | F.Eq(x => x.SourceModule, null) | F.Eq(x => x.SourceModule, ""))
                    & (F.Regex(x => x.RecordType, MongoText.Exactly(recordType)) | F.Regex("applicable_to", MongoText.Exactly(recordType))))
            .ToListAsync(cancellationToken))
        .OrderByDescending(p => p.Priority).ThenByDescending(p => p.ClientId is not null)
        .ThenByDescending(p => !string.IsNullOrEmpty(p.SourceModule)).ThenByDescending(p => p.PriorityLevel is not null).ThenByDescending(p => p.Conditions.Count).ToList();

    /// <summary>How many of the visible SLAs are in each status.</summary>
    public async Task<Dictionary<string, int>> CountByStatusAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var groups = await Collection.Aggregate().Match(Visible(clientId)).Group(x => x.Status, g => new { Status = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return groups.ToDictionary(g => g.Status ?? "", g => g.Count, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<SlaPolicy>> GetManyVisibleAsync(IEnumerable<string> ids, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.In(x => x.Id, ids.Where(MongoObjectId.IsValid).Distinct())).ToListAsync(cancellationToken);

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
