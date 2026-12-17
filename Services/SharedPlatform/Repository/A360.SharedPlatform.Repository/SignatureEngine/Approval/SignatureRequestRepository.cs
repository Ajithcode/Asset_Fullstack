using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.Approval;

public sealed record SignatureRequestQuery(
    string? ClientId,
    string? Status = null,
    bool OpenOnly = false,
    IReadOnlyList<string>? PendingFor = null,
    IReadOnlyList<string>? RequestedBy = null,
    IReadOnlyList<string>? Involving = null,
    SubjectQuery? Subject = null,
    string? Search = null,
    int Limit = 200,
    string? Kind = null,
    string? Module = null,
    int Skip = 0,
    /// <summary>Several statuses (any of them).</summary>
    IReadOnlyCollection<string>? Statuses = null,
    string? WorkflowId = null);

public sealed class SignatureRequestRepository(IMongoDatabase database)
    : MongoRepository<SignatureRequest>(database.GetCollection<SignatureRequest>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signature_requests";

    private static FilterDefinitionBuilder<SignatureRequest> F => Builders<SignatureRequest>.Filter;

    public static FilterDefinition<SignatureRequest> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<SignatureRequest>> SearchAsync(SignatureRequestQuery query, CancellationToken cancellationToken = default) =>
        await Find(Filter(query)).SortByDescending(x => x.CreatedAt).Skip(Math.Max(0, query.Skip)).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);

    public Task<long> CountAsync(SignatureRequestQuery query, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Filter(query), cancellationToken: cancellationToken);

    /// <summary>Requests of a kind (and module) by status, for the cards.</summary>
    public async Task<IReadOnlyDictionary<string, long>> StatusCountsAsync(string? clientId, string? kind, string? module, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Filter(new SignatureRequestQuery(clientId, Kind: kind, Module: module)))
            .Group(new MongoDB.Bson.BsonDocument { { "_id", "$status" }, { "count", new MongoDB.Bson.BsonDocument("$sum", 1) } })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r["_id"].IsBsonNull ? "" : r["_id"].AsString, r => (long)r["count"].ToInt64());
    }

    /// <summary>Open requests past their due time.</summary>
    public Task<long> OverdueAsync(string? clientId, string? kind, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Filter(new SignatureRequestQuery(clientId, OpenOnly: true, Kind: kind)) & F.Lt(x => x.DueAt, DateTime.UtcNow),
            cancellationToken: cancellationToken);

    private static FilterDefinition<SignatureRequest> Filter(SignatureRequestQuery query)
    {
        var filter = Visible(query.ClientId);
        if (!string.IsNullOrWhiteSpace(query.Kind)) filter &= F.Eq(x => x.Kind, query.Kind);
        if (!string.IsNullOrWhiteSpace(query.Module)) filter &= F.Regex(x => x.Module, MongoText.Exactly(query.Module));
        if (!string.IsNullOrWhiteSpace(query.WorkflowId)) filter &= F.Eq(x => x.WorkflowId, query.WorkflowId);
        if (query.Statuses is { Count: > 0 } statuses) filter &= F.In(x => x.Status, statuses);
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (query.OpenOnly) filter &= F.In(x => x.Status, SignatureRequestStatus.Open);
        if (query.PendingFor is { } pending) filter &= F.AnyIn(x => x.PendingKeys, pending);
        if (query.RequestedBy is { } requester) filter &= F.AnyIn(x => x.RequestedByKeys, requester);
        if (query.Involving is { } involving)
        {
            filter &= F.AnyIn(x => x.RequestedByKeys, involving) | F.ElemMatch(x => x.Signers, Builders<RequestSigner>.Filter.AnyIn(s => s.Keys, involving));
        }

        if (query.Subject is { IsEmpty: false } subject) filter &= subject.Filter<SignatureRequest>();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.Title, pattern) | F.Regex("subject.reference", pattern)
                      | F.Regex(x => x.DocumentName, pattern) | F.Regex("related_record.display", pattern) | F.Regex("subject.title", pattern);
        }

        return filter;
    }

    public async Task<SignatureRequest?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<bool> ReplaceIfRevisionAsync(SignatureRequest request, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, request.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, request, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, request, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<SignatureRequest>(Builders<SignatureRequest>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.PendingKeys),
                new CreateIndexOptions { Name = "ix_platform_signature_request_pending" }),
            new CreateIndexModel<SignatureRequest>(Builders<SignatureRequest>.IndexKeys.Ascending(x => x.ClientId).Ascending("subject.key"),
                new CreateIndexOptions { Name = "ix_platform_signature_request_subject" }),
            new CreateIndexModel<SignatureRequest>(Builders<SignatureRequest>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.RequestedAt),
                new CreateIndexOptions { Name = "ix_platform_signature_request_at" }),
            new CreateIndexModel<SignatureRequest>(Builders<SignatureRequest>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Kind).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_signature_request_kind" })
        ], cancellationToken);
}
