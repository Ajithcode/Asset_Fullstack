using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.AuditCompliance.Repository.ComplianceManagement;

public static class ComplianceCollections
{
    public const string Authorities = "compliance_authorities";
    public const string Standards = "compliance_standards";
    public const string Certifications = "compliance_certifications";
    public const string Permits = "compliance_permits";
    public const string RenewalItems = "compliance_renewal_items";
    public const string NonConformances = "compliance_non_conformances";
    public const string Settings = "compliance_management_settings";
}

public sealed class ComplianceRepository<T>(IMongoDatabase database, string collection) : VersionedRepository<T>(database.GetCollection<T>(collection))
    where T : ComplianceRecord
{
    /// <summary>The client's records, newest first.</summary>
    public async Task<List<T>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).SortByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(cancellationToken);

    /// <summary>The same with the deleted ones, whose past still counts (finished renewals).</summary>
    public async Task<List<T>> ListWithDeletedAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.In(x => x.ClientId, new[] { clientId, null })).ToListAsync(cancellationToken);

    /// <summary>By record id or by code; the client's own before a shared one.</summary>
    public async Task<T?> FindAsync(string key, string? clientId, CancellationToken cancellationToken = default)
    {
        var text = key.Trim();
        if (MongoObjectId.IsValid(text) && await Find(Visible(clientId) & F.Eq(x => x.Id, text)).FirstOrDefaultAsync(cancellationToken) is { } byId) return byId;
        var found = await Find(Visible(clientId) & F.Eq(x => x.CodeKey, text.ToUpperInvariant())).ToListAsync(cancellationToken);
        return found.FirstOrDefault(x => x.ClientId == clientId) ?? found.FirstOrDefault();
    }

    /// <summary>Every client's records, for the hourly work.</summary>
    public async Task<List<T>> AllAsync(CancellationToken cancellationToken = default) => await Find(F.Ne(x => x.IsDeleted, true)).ToListAsync(cancellationToken);

    /// <summary>False when the code is taken.</summary>
    public async Task<bool> AddAsync(T record, CancellationToken cancellationToken = default)
    {
        try
        {
            await CreateAsync(record, cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public override Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<T>(
            Builders<T>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.CodeKey),
            new CreateIndexOptions<T> { Name = "ux_" + collection + "_code", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            cancellationToken: cancellationToken);
}

public sealed class ComplianceSettingsRepository(IMongoDatabase database) : VersionedRepository<ComplianceSettings>(database.GetCollection<ComplianceSettings>(ComplianceCollections.Settings))
{
    /// <summary>The client's own settings, else the shared ones, else the defaults (not stored: no id).</summary>
    public async Task<ComplianceSettings> GetAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var found = await Find(F.In(x => x.ClientId, new[] { clientId, null })).ToListAsync(cancellationToken);
        return found.FirstOrDefault(x => x.ClientId == clientId) ?? found.FirstOrDefault() ?? new ComplianceSettings();
    }

    /// <summary>Saves the client's own record; false when somebody else saved it meanwhile.</summary>
    public async Task<bool> SaveForAsync(ComplianceSettings settings, string? clientId, CancellationToken cancellationToken = default)
    {
        if (settings.Id is not null && settings.ClientId == clientId) return await SaveAsync(settings, cancellationToken);
        settings.Id = MongoObjectId.Create();
        settings.ClientId = clientId;
        settings.Version = 0;
        try
        {
            await CreateAsync(settings, cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public override Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ComplianceSettings>(
            Builders<ComplianceSettings>.IndexKeys.Ascending(x => x.ClientId), new CreateIndexOptions { Name = "ux_compliance_management_settings", Unique = true }), cancellationToken: cancellationToken);
}
