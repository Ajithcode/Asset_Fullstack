using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.WorkflowEngine.SlaEscalation;

public sealed class WorkflowSlaRuleRepository(IMongoDatabase database)
    : MongoRepository<WorkflowSlaRule>(database.GetCollection<WorkflowSlaRule>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_sla_rules";

    private static FilterDefinitionBuilder<WorkflowSlaRule> F => Builders<WorkflowSlaRule>.Filter;

    /// <summary>Not deleted; the client's own and the shared ones (no client).</summary>
    public static FilterDefinition<WorkflowSlaRule> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<WorkflowSlaRule>> SearchAsync(
        string? clientId, string? module, string? status, string? workflowCode, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(module)) query &= F.Regex(x => x.Module, MongoText.Exactly(module));
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(workflowCode)) query &= F.Regex(x => x.WorkflowCode, MongoText.Exactly(workflowCode));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.WorkflowName, pattern);
        }

        return await Find(query).SortBy(x => x.Name).Limit(500).ToListAsync(cancellationToken);
    }

    public async Task<WorkflowSlaRule?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>The active rule for tasks of a workflow: the client's own before a shared one.</summary>
    public async Task<WorkflowSlaRule?> ActiveForWorkflowAsync(string workflowCode, string? clientId, CancellationToken cancellationToken = default) =>
        (await Find(Visible(clientId) & F.Eq(x => x.Status, WorkflowSlaRuleStatus.Active) & F.Regex(x => x.WorkflowCode, MongoText.Exactly(workflowCode)))
            .ToListAsync(cancellationToken))
        .OrderByDescending(r => r.ClientId is not null)
        .FirstOrDefault();

    /// <summary>Another active rule of the same client for the workflow (only one may be active).</summary>
    public async Task<WorkflowSlaRule?> OtherActiveAsync(string workflowCode, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.Status, WorkflowSlaRuleStatus.Active)
                    & F.Regex(x => x.WorkflowCode, MongoText.Exactly(workflowCode));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> CodesUsingTemplateAsync(string templateCode, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.EscalationTemplateCode, MongoText.Exactly(templateCode)))
            .Project(x => x.Code).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> CodesUsingCalendarAsync(string calendarCode, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Regex(x => x.CalendarCode, MongoText.Exactly(calendarCode)))
            .Project(x => x.Code).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> CodesUsingWorkflowAsync(string workflowId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.WorkflowId, workflowId)).Project(x => x.Code).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<WorkflowSlaRule>(
                Builders<WorkflowSlaRule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<WorkflowSlaRule>
                {
                    Name = "ux_platform_workflow_sla_rule_code", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false)
                }),
            new CreateIndexModel<WorkflowSlaRule>(
                Builders<WorkflowSlaRule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.WorkflowCode),
                new CreateIndexOptions<WorkflowSlaRule>
                {
                    // One active rule per workflow: two saves at the same moment can't both activate one.
                    Name = "ux_platform_workflow_sla_rule_active_workflow", Unique = true,
                    PartialFilterExpression = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.Status, WorkflowSlaRuleStatus.Active)
                })
        ], cancellationToken);
}

public sealed class WorkflowEscalationTemplateRepository(IMongoDatabase database)
    : MongoRepository<WorkflowEscalationTemplate>(database.GetCollection<WorkflowEscalationTemplate>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_workflow_escalation_templates";

    private static FilterDefinitionBuilder<WorkflowEscalationTemplate> F => Builders<WorkflowEscalationTemplate>.Filter;

    public static FilterDefinition<WorkflowEscalationTemplate> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & (F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null));
    }

    public async Task<IReadOnlyList<WorkflowEscalationTemplate>> SearchAsync(
        string? clientId, string? status, string? search, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(status)) query &= F.Regex(x => x.Status, MongoText.Exactly(status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Name, pattern) | F.Regex(x => x.Code, pattern);
        }

        return await Find(query).SortBy(x => x.Name).Limit(500).ToListAsync(cancellationToken);
    }

    public async Task<WorkflowEscalationTemplate?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>By code: the client's own before a shared one.</summary>
    public async Task<WorkflowEscalationTemplate?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Regex(x => x.Code, MongoText.Exactly(code))).SortByDescending(x => x.ClientId).FirstOrDefaultAsync(cancellationToken);

    /// <summary>By id, code or name (what a form may send).</summary>
    public async Task<WorkflowEscalationTemplate?> FindAsync(string idCodeOrName, string? clientId, CancellationToken cancellationToken = default) =>
        await GetVisibleAsync(idCodeOrName, clientId, cancellationToken)
        ?? await GetByCodeAsync(idCodeOrName, clientId, cancellationToken)
        ?? await Find(Visible(clientId) & F.Regex(x => x.Name, MongoText.Exactly(idCodeOrName))).SortByDescending(x => x.ClientId).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> NameTakenAsync(string name, string? clientId, string? exceptId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Eq(x => x.ClientId, clientId) & F.Regex(x => x.Name, MongoText.Exactly(name));
        if (exceptId is not null) query &= F.Ne(x => x.Id, exceptId);
        return await Find(query).AnyAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<WorkflowEscalationTemplate>(
                Builders<WorkflowEscalationTemplate>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<WorkflowEscalationTemplate>
                {
                    Name = "ux_platform_workflow_escalation_template_code", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false)
                }),
            cancellationToken: cancellationToken);
}
