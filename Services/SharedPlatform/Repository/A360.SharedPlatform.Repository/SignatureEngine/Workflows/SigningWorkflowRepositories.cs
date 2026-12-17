using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.Workflows;

public sealed class SigningWorkflowRepository(IMongoDatabase database)
    : MongoRepository<SigningWorkflow>(database.GetCollection<SigningWorkflow>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signing_workflows";

    private static FilterDefinitionBuilder<SigningWorkflow> F => Builders<SigningWorkflow>.Filter;

    /// <summary>The client's workflows and the shared ones (no client).</summary>
    public static FilterDefinition<SigningWorkflow> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    /// <param name="module">Workflows offered for the module (those for all modules included).</param>
    public async Task<IReadOnlyList<SigningWorkflow>> SearchAsync(
        string? clientId, string? kind, string? module, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(kind)) query &= F.Regex(x => x.Kind, MongoText.Exactly(kind));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Size(x => x.Modules, 0) | F.Regex("modules", MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Description, pattern);
        }

        return await Find(query).SortBy(x => x.Name).Limit(1000).ToListAsync(cancellationToken);
    }

    public async Task<SigningWorkflow?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By name (the client's own before a shared one).</summary>
    public async Task<SigningWorkflow?> GetByNameAsync(string name, string? clientId, CancellationToken cancellationToken = default)
    {
        var found = await Find(Visible(clientId) & (F.Regex(x => x.Name, MongoText.Exactly(name)) | F.Regex(x => x.Code, MongoText.Exactly(name)))).ToListAsync(cancellationToken);
        return found.FirstOrDefault(w => w.ClientId == clientId) ?? found.FirstOrDefault();
    }

    public Task<bool> NameTakenAsync(string? clientId, string name, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return Find(query).AnyAsync(cancellationToken);
    }

    public async Task<SigningWorkflow?> SeededAsync(string seedKey, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.SeedKey, seedKey) & F.Eq(x => x.ClientId, null)).FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<SigningWorkflow>(Builders<SigningWorkflow>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Kind),
                new CreateIndexOptions { Name = "ix_platform_signing_workflow_kind" }),
            new CreateIndexModel<SigningWorkflow>(Builders<SigningWorkflow>.IndexKeys.Ascending(x => x.SeedKey),
                new CreateIndexOptions<SigningWorkflow>
                {
                    Name = "ux_platform_signing_workflow_seed", Unique = true,
                    PartialFilterExpression = Builders<SigningWorkflow>.Filter.Type(x => x.SeedKey, BsonType.String)
                })
        ], cancellationToken);
}

public sealed class SignatureTemplateRepository(IMongoDatabase database)
    : MongoRepository<SignatureTemplate>(database.GetCollection<SignatureTemplate>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_signature_templates";

    private static FilterDefinitionBuilder<SignatureTemplate> F => Builders<SignatureTemplate>.Filter;

    private static FilterDefinition<SignatureTemplate> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<SignatureTemplate>> SearchAsync(
        string? clientId, string? module, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Regex(x => x.Module, MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Code, pattern) | F.Regex(x => x.Name, pattern) | F.Regex(x => x.Title, pattern);
        }

        return await Find(query).SortBy(x => x.Name).Limit(1000).ToListAsync(cancellationToken);
    }

    public async Task<SignatureTemplate?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task<bool> NameTakenAsync(string? clientId, string name, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return Find(query).AnyAsync(cancellationToken);
    }

    public Task<bool> UsesWorkflowAsync(string workflowId, CancellationToken cancellationToken = default) =>
        Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.WorkflowId, workflowId)).AnyAsync(cancellationToken);

    public Task CountUseAsync(string id, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(F.Eq(x => x.Id, id), Builders<SignatureTemplate>.Update.Inc(x => x.UseCount, 1), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<SignatureTemplate>(
            Builders<SignatureTemplate>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name),
            new CreateIndexOptions { Name = "ix_platform_signature_template_name" }), cancellationToken: cancellationToken);
}
