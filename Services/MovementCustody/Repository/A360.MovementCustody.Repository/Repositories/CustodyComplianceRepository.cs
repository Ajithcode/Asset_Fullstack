using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public sealed record ComplianceViolationFilter(
    string? Search,
    string? Status,
    string? RuleCode,
    string? Severity,
    string? SiteId,
    string? Department,
    string? CustodianId,
    string? ClientId);

/// <summary>Custody Compliance: rules, violations and the history of compliance checks.</summary>
public interface ICustodyComplianceRepository
{
    /// <summary>The client's rules, creating the built-in ones the client does not have yet.</summary>
    Task<IReadOnlyList<CustodyComplianceRule>> GetRulesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task UpdateRuleAsync(CustodyComplianceRule rule, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustodyComplianceViolation>> SearchViolationsAsync(ComplianceViolationFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Open and Acknowledged violations of the client.</summary>
    Task<IReadOnlyList<CustodyComplianceViolation>> GetActiveViolationsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<CustodyComplianceViolation?> GetViolationAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Inserts the violation; false when an active one with the same key already exists.</summary>
    Task<bool> TryInsertViolationAsync(CustodyComplianceViolation violation, CancellationToken cancellationToken = default);

    Task UpdateViolationAsync(CustodyComplianceViolation violation, CancellationToken cancellationToken = default);

    Task InsertRunAsync(CustodyComplianceRun run, CancellationToken cancellationToken = default);

    Task<CustodyComplianceRun?> GetLatestRunAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustodyComplianceRun>> GetRunsSinceAsync(DateTime since, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class CustodyComplianceRepository(IMongoDatabase database) : ICustodyComplianceRepository, IMongoIndexConfigurator
{
    public const string RulesCollection = "movement_custody_compliance_rules";
    public const string ViolationsCollection = "movement_custody_compliance_violations";
    public const string RunsCollection = "movement_custody_compliance_runs";

    private readonly IMongoCollection<CustodyComplianceRule> rules = database.GetCollection<CustodyComplianceRule>(RulesCollection);
    private readonly IMongoCollection<CustodyComplianceViolation> violations = database.GetCollection<CustodyComplianceViolation>(ViolationsCollection);
    private readonly IMongoCollection<CustodyComplianceRun> runs = database.GetCollection<CustodyComplianceRun>(RunsCollection);

    public async Task<IReadOnlyList<CustodyComplianceRule>> GetRulesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var existing = await rules.Find(rule => rule.ClientId == clientId && !rule.IsDeleted).ToListAsync(cancellationToken);
        var missing = CustodyComplianceRules.Defaults().Where(rule => existing.All(item => item.Code != rule.Code)).ToList();
        foreach (var rule in missing)
        {
            rule.Id = ObjectId.GenerateNewId().ToString();
            rule.ClientId = clientId;
            rule.CreatedBy = "system";
            rule.CreatedAt = DateTime.UtcNow;
            try
            {
                await rules.InsertOneAsync(rule, cancellationToken: cancellationToken);
                existing.Add(rule);
            }
            catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                // Another request created it first.
                existing.Add(await rules.Find(item => item.ClientId == clientId && item.Code == rule.Code).FirstAsync(cancellationToken));
            }
        }

        return existing.OrderBy(rule => rule.Code, StringComparer.Ordinal).ToList();
    }

    public Task UpdateRuleAsync(CustodyComplianceRule rule, CancellationToken cancellationToken = default) =>
        rules.ReplaceOneAsync(item => item.Id == rule.Id, rule, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<CustodyComplianceViolation>> SearchViolationsAsync(
        ComplianceViolationFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<CustodyComplianceViolation>.Filter;
        var conditions = new List<FilterDefinition<CustodyComplianceViolation>> { builder.Eq(x => x.IsDeleted, false) };
        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            conditions.Add(builder.Eq(x => x.ClientId, filter.ClientId));
        }

        // "Open + Acknowledged" (the screen's default), "active", or one status.
        var status = filter.Status?.Trim();
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var statuses = status.Equals("Active", StringComparison.OrdinalIgnoreCase)
                ? ComplianceViolationStatus.Active.ToList()
                : status.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(value => ComplianceViolationStatus.All.FirstOrDefault(item => item.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? value)
                    .ToList();
            conditions.Add(builder.In(x => x.Status, statuses));
        }

        if (!string.IsNullOrWhiteSpace(filter.RuleCode))
        {
            conditions.Add(builder.Regex(x => x.RuleCode, Exact(filter.RuleCode)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Severity))
        {
            conditions.Add(builder.Regex(x => x.Severity, Exact(filter.Severity)));
        }

        if (!string.IsNullOrWhiteSpace(filter.SiteId))
        {
            conditions.Add(builder.Eq(x => x.SiteId, filter.SiteId.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(filter.Department))
        {
            conditions.Add(builder.Regex(x => x.Department, Exact(filter.Department)));
        }

        if (!string.IsNullOrWhiteSpace(filter.CustodianId))
        {
            conditions.Add(builder.Eq("custodian.custodian_id", filter.CustodianId.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            conditions.Add(builder.Or(
                builder.Regex(x => x.ViolationNumber, pattern),
                builder.Regex(x => x.AssetCode, pattern),
                builder.Regex(x => x.AssetName, pattern),
                builder.Regex(x => x.SubjectNumber, pattern),
                builder.Regex("custodian.custodian_name", pattern)));
        }

        return await violations.Find(builder.And(conditions)).SortByDescending(x => x.DetectedAt).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CustodyComplianceViolation>> GetActiveViolationsAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await violations.Find(x => x.ClientId == clientId && !x.IsDeleted && x.ActiveKey != null).ToListAsync(cancellationToken);

    public async Task<CustodyComplianceViolation?> GetViolationAsync(string id, CancellationToken cancellationToken = default) =>
        ObjectId.TryParse(id, out _) ? await violations.Find(x => x.Id == id).FirstOrDefaultAsync(cancellationToken) : null;

    public async Task<bool> TryInsertViolationAsync(CustodyComplianceViolation violation, CancellationToken cancellationToken = default)
    {
        try
        {
            await violations.InsertOneAsync(violation, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public Task UpdateViolationAsync(CustodyComplianceViolation violation, CancellationToken cancellationToken = default) =>
        violations.ReplaceOneAsync(x => x.Id == violation.Id, violation, cancellationToken: cancellationToken);

    public Task InsertRunAsync(CustodyComplianceRun run, CancellationToken cancellationToken = default) =>
        runs.InsertOneAsync(run, cancellationToken: cancellationToken);

    public async Task<CustodyComplianceRun?> GetLatestRunAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await runs.Find(x => x.ClientId == clientId).SortByDescending(x => x.FinishedAt).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CustodyComplianceRun>> GetRunsSinceAsync(DateTime since, string? clientId, CancellationToken cancellationToken = default) =>
        await runs.Find(x => x.ClientId == clientId && x.FinishedAt >= since).SortBy(x => x.FinishedAt).ToListAsync(cancellationToken);

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        await rules.Indexes.CreateOneAsync(new CreateIndexModel<CustodyComplianceRule>(
            Builders<CustodyComplianceRule>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions { Name = "ux_compliance_rule_client_code", Unique = true }), cancellationToken: cancellationToken);

        var keys = Builders<CustodyComplianceViolation>.IndexKeys;
        await violations.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<CustodyComplianceViolation>(keys.Ascending(x => x.ClientId).Ascending(x => x.ActiveKey),
                new CreateIndexOptions<CustodyComplianceViolation>
                {
                    Name = "ux_compliance_violation_active", Unique = true,
                    PartialFilterExpression = Builders<CustodyComplianceViolation>.Filter.Type(x => x.ActiveKey, BsonType.String)
                }),
            new CreateIndexModel<CustodyComplianceViolation>(keys.Ascending(x => x.ClientId).Ascending(x => x.Status).Descending(x => x.DetectedAt),
                new CreateIndexOptions { Name = "ix_compliance_violation_status_detected" })
        ], cancellationToken);

        await runs.Indexes.CreateOneAsync(new CreateIndexModel<CustodyComplianceRun>(
            Builders<CustodyComplianceRun>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.FinishedAt),
            new CreateIndexOptions { Name = "ix_compliance_run_client_finished" }), cancellationToken: cancellationToken);
    }

    private static BsonRegularExpression Exact(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");
}
