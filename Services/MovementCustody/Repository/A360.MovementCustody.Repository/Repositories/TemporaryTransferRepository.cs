using System.Text.RegularExpressions;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

/// <param name="Status">A stored status; "Overdue" is applied by the caller.</param>
/// <param name="SiteId">Transfers from or to this site.</param>
public sealed record TemporaryTransferFilter(
    string? Search,
    string? Status,
    string? TransferType,
    string? SiteId,
    string? AssetId,
    string? ClientId);

public interface ITemporaryTransferRepository : IMongoRepository<TemporaryTransfer>
{
    /// <summary>Not-deleted transfers matching the filter, newest first.</summary>
    Task<IReadOnlyList<TemporaryTransfer>> SearchAsync(TemporaryTransferFilter filter, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transfers holding one of the assets (Requested, Approved, Active, Return Initiated) at some time between
    /// fromUtc and toUtc. A loan that is out holds its asset until returned, even past its expected return.
    /// </summary>
    Task<IReadOnlyList<TemporaryTransfer>> GetHoldingAsync(
        IReadOnlyCollection<string> assetIds, DateTime fromUtc, DateTime toUtc, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The not-deleted transfer linked to this Movement Request, if any.</summary>
    Task<TemporaryTransfer?> GetByMovementIdAsync(string movementId, CancellationToken cancellationToken = default);
}

public sealed class TemporaryTransferRepository(IMongoDatabase database)
    : MongoRepository<TemporaryTransfer>(database.GetCollection<TemporaryTransfer>(CollectionName)),
        ITemporaryTransferRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "movement_custody_temporary_transfers";

    private static readonly FilterDefinitionBuilder<TemporaryTransfer> Filter = Builders<TemporaryTransfer>.Filter;

    public async Task<IReadOnlyList<TemporaryTransfer>> SearchAsync(TemporaryTransferFilter filter, CancellationToken cancellationToken = default)
    {
        var query = Filter.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            query &= Filter.Eq(x => x.ClientId, filter.ClientId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query &= Filter.Regex(x => x.Status, Exactly(filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.TransferType))
        {
            query &= Filter.Regex(x => x.TransferType, Exactly(filter.TransferType));
        }

        if (!string.IsNullOrWhiteSpace(filter.SiteId))
        {
            var site = filter.SiteId.Trim();
            query &= Filter.Eq(x => x.FromLocation.SiteId, site) | Filter.Eq(x => x.Destination.SiteId, site);
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetId))
        {
            var asset = filter.AssetId.Trim();
            query &= Filter.Eq(x => x.Asset.AssetId, asset)
                     | Filter.Regex(x => x.Asset.AssetCode, Exactly(asset))
                     | Filter.Regex(x => x.Asset.AssetTag, Exactly(asset));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= Filter.Regex(x => x.TransferNumber, pattern)
                     | Filter.Regex(x => x.MovementNumber, pattern)
                     | Filter.Regex(x => x.Asset.AssetCode, pattern)
                     | Filter.Regex(x => x.Asset.AssetTag, pattern)
                     | Filter.Regex(x => x.Asset.AssetName, pattern)
                     | Filter.Regex(x => x.Borrower.Name, pattern)
                     | Filter.Regex(x => x.Borrower.Company, pattern)
                     | Filter.Regex(x => x.Destination.Label, pattern)
                     | Filter.Regex(x => x.Purpose, pattern);
        }

        return await Find(query)
            .Sort(Builders<TemporaryTransfer>.Sort.Descending(x => x.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TemporaryTransfer>> GetHoldingAsync(
        IReadOnlyCollection<string> assetIds, DateTime fromUtc, DateTime toUtc, string? excludeId, CancellationToken cancellationToken = default)
    {
        if (assetIds.Count == 0)
        {
            return [];
        }

        // ExpectedReturnDate is a date: the loan runs to its end.
        var query = Filter.Ne(x => x.IsDeleted, true)
                    & Filter.In(x => x.Asset.AssetId, assetIds)
                    & Filter.In(x => x.Status, TemporaryTransferStatus.Holding)
                    & Filter.Lt(x => x.StartDate, toUtc)
                    & (Filter.In(x => x.Status, TemporaryTransferStatus.Out) | Filter.Gt(x => x.ExpectedReturnDate, fromUtc.Date.AddDays(-1)));
        if (!string.IsNullOrWhiteSpace(excludeId) && ObjectId.TryParse(excludeId, out _))
        {
            query &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Find(query).ToListAsync(cancellationToken);
    }

    public async Task<TemporaryTransfer?> GetByMovementIdAsync(string movementId, CancellationToken cancellationToken = default) =>
        await Find(Filter.Ne(x => x.IsDeleted, true) & Filter.Eq(x => x.MovementId, movementId)).FirstOrDefaultAsync(cancellationToken);

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<TemporaryTransfer>.IndexKeys;
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<TemporaryTransfer>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.TransferNumber),
                new CreateIndexOptions<TemporaryTransfer>
                {
                    Name = "ux_temporary_transfers_client_number",
                    Unique = true,
                    PartialFilterExpression = Filter.Gt(x => x.TransferNumber, string.Empty)
                }),
            new CreateIndexModel<TemporaryTransfer>(
                keys.Ascending(x => x.Asset.AssetId).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_temporary_transfers_asset_status" }),
            new CreateIndexModel<TemporaryTransfer>(
                keys.Ascending(x => x.MovementId),
                new CreateIndexOptions { Name = "ix_temporary_transfers_movement" }),
            new CreateIndexModel<TemporaryTransfer>(
                keys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_temporary_transfers_client_created" })
        ], cancellationToken);
    }

    private static BsonRegularExpression Exactly(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");
}
