using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.ExportApi;

/// <summary>The export log: who took which data out, when, how and how much.</summary>
public sealed class ReportExportRepository(IMongoDatabase database)
    : MongoRepository<ReportExport>(database.GetCollection<ReportExport>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_exports";

    private static FilterDefinitionBuilder<ReportExport> F => Builders<ReportExport>.Filter;

    /// <summary>The client's exports; only those by <paramref name="byKeys"/> when given.</summary>
    public async Task<IReadOnlyList<ReportExport>> SearchAsync(
        string? clientId, IReadOnlyList<string>? byKeys, string? reportCode, string? channel, DateTime? from, DateTime? to, int limit,
        CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= F.Eq(x => x.ClientId, clientId);
        if (byKeys is not null) query &= F.AnyIn(x => x.ExportedByKeys, byKeys);
        if (!string.IsNullOrWhiteSpace(reportCode)) query &= F.Regex(x => x.ReportCode, MongoText.Exactly(reportCode));
        if (!string.IsNullOrWhiteSpace(channel)) query &= F.Regex(x => x.Channel, MongoText.Exactly(channel));
        if (from is not null) query &= F.Gte(x => x.ExportedAt, from.Value);
        if (to is not null) query &= F.Lt(x => x.ExportedAt, to.Value);
        return await Find(query).SortByDescending(x => x.ExportedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    /// <summary>Recent files (not API pages) the caller may see: all of the client's, or theirs and those shared with them.</summary>
    public async Task<IReadOnlyList<ReportExport>> RecentFilesAsync(
        string? clientId, IReadOnlyList<string>? visibleTo, string? format, string? search, int skip, int limit, CancellationToken cancellationToken = default) =>
        await Find(Files(clientId, visibleTo, format, search)).SortByDescending(x => x.ExportedAt).Skip(Math.Max(0, skip)).Limit(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);

    public Task<long> CountFilesAsync(string? clientId, IReadOnlyList<string>? visibleTo, string? format, string? search, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Files(clientId, visibleTo, format, search), cancellationToken: cancellationToken);

    /// <summary>Files made in a period (by <paramref name="byKeys"/> when given).</summary>
    public Task<long> CountMadeAsync(string? clientId, IReadOnlyList<string>? byKeys, DateTime from, DateTime to, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(F.Eq(x => x.IsDeleted, false) & F.Ne(x => x.Number, null) & F.Eq(x => x.ClientId, clientId) & F.Gte(x => x.ExportedAt, from)
            & F.Lt(x => x.ExportedAt, to) & (byKeys is null ? F.Empty : F.AnyIn(x => x.ExportedByKeys, byKeys)), cancellationToken: cancellationToken);

    private static FilterDefinition<ReportExport> Files(string? clientId, IReadOnlyList<string>? visibleTo, string? format, string? search)
    {
        var query = F.Eq(x => x.IsDeleted, false) & F.Ne(x => x.Number, null);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= F.Eq(x => x.ClientId, clientId);
        if (visibleTo is not null) query &= F.AnyIn(x => x.ExportedByKeys, visibleTo) | F.AnyIn(x => x.SharedWith, visibleTo);
        if (!string.IsNullOrWhiteSpace(format)) query &= F.Regex(x => x.Format, MongoText.Exactly(format));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = MongoText.Containing(search);
            query &= F.Regex(x => x.Number, pattern) | F.Regex(x => x.ReportName, pattern) | F.Regex(x => x.ReportCode, pattern) | F.Regex(x => x.ExportedBy, pattern);
        }

        return query;
    }

    public async Task<ReportExport?> GetAsync(string idOrNumber, string? clientId, CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false) & (MongoObjectId.IsValid(idOrNumber) ? F.Eq(x => x.Id, idOrNumber) : F.Regex(x => x.Number, MongoText.Exactly(idOrNumber)));
        if (!string.IsNullOrWhiteSpace(clientId)) query &= F.Eq(x => x.ClientId, clientId);
        return await Find(query).FirstOrDefaultAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportExport>(Builders<ReportExport>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.ExportedAt),
                new CreateIndexOptions { Name = "ix_platform_report_export_client_at" }),
            new CreateIndexModel<ReportExport>(Builders<ReportExport>.IndexKeys.Ascending(x => x.ExportedByKeys).Descending(x => x.ExportedAt),
                new CreateIndexOptions { Name = "ix_platform_report_export_by" })
        ], cancellationToken);
}

/// <summary>Kept export files; MongoDB removes them when they expire (TTL index).</summary>
public sealed class ReportFileRepository(IMongoDatabase database)
    : MongoRepository<ReportFile>(database.GetCollection<ReportFile>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_files";

    public async Task<ReportFile?> ForExportAsync(string exportId, CancellationToken cancellationToken = default) =>
        await Find(Builders<ReportFile>.Filter.Eq(x => x.ExportId, exportId) & Builders<ReportFile>.Filter.Gt(x => x.ExpiresAt, DateTime.UtcNow))
            .FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportFile>(Builders<ReportFile>.IndexKeys.Ascending(x => x.ExpiresAt),
                new CreateIndexOptions { Name = "ttl_platform_report_file", ExpireAfter = TimeSpan.Zero }),
            new CreateIndexModel<ReportFile>(Builders<ReportFile>.IndexKeys.Ascending(x => x.ExportId), new CreateIndexOptions { Name = "ix_platform_report_file_export" })
        ], cancellationToken);
}

public sealed class ReportApiKeyRepository(IMongoDatabase database)
    : MongoRepository<ReportApiKey>(database.GetCollection<ReportApiKey>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_api_keys";

    private static FilterDefinitionBuilder<ReportApiKey> K => Builders<ReportApiKey>.Filter;

    /// <summary>The client's keys; only those created by <paramref name="ownerKeys"/> when given.</summary>
    public async Task<IReadOnlyList<ReportApiKey>> SearchAsync(string? clientId, IReadOnlyList<string>? ownerKeys, string? status, CancellationToken cancellationToken = default)
    {
        var query = K.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= K.Eq(x => x.ClientId, clientId);
        if (ownerKeys is not null) query &= K.AnyIn(x => x.OwnerKeys, ownerKeys);
        if (!string.IsNullOrWhiteSpace(status)) query &= K.Regex(x => x.Status, MongoText.Exactly(status));
        return await Find(query).SortByDescending(x => x.IssuedAt).Limit(500).ToListAsync(cancellationToken);
    }

    public async Task<ReportApiKey?> GetByHashAsync(string hash, CancellationToken cancellationToken = default) =>
        await Find(K.Eq(x => x.KeyHash, hash) & K.Eq(x => x.IsDeleted, false)).FirstOrDefaultAsync(cancellationToken);

    public Task NoteUseAsync(string id, DateTime at, string? ip, CancellationToken cancellationToken = default) =>
        Collection.UpdateOneAsync(K.Eq(x => x.Id, id),
            Builders<ReportApiKey>.Update.Set(x => x.LastUsedAt, at).Set(x => x.LastUsedIp, ip).Inc(x => x.Uses, 1), cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportApiKey>(Builders<ReportApiKey>.IndexKeys.Ascending(x => x.KeyHash), new CreateIndexOptions { Name = "ux_platform_report_api_key_hash", Unique = true }),
            new CreateIndexModel<ReportApiKey>(Builders<ReportApiKey>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.IssuedAt),
                new CreateIndexOptions { Name = "ix_platform_report_api_key_client" })
        ], cancellationToken);
}
