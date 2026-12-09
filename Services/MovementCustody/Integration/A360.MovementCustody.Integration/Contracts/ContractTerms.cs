using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Contracts;

public sealed class ContractIntegrationSettings
{
    public const string SectionName = "Contracts";

    /// <summary>Inbound leases / rentals / loans: nothing may run past the date the asset is due back.</summary>
    public bool EnforceReturnDates { get; set; } = true;

    /// <summary>Movements only to the sites a contract allows.</summary>
    public bool EnforceAllowedSites { get; set; } = true;

    /// <summary>Movement types that may take an asset past its return date (returning it to the counterparty).</summary>
    public List<string> MovementTypesAllowed { get; set; } = ["Return"];
}

/// <summary>What an active contract says about one asset.</summary>
/// <param name="ReturnDeadline">Inbound lease / rental / loan: the date the asset must be back with the counterparty.</param>
/// <param name="AllowedSiteIds">Empty: any site.</param>
public sealed record ContractTerm(
    string AssetReference, string ContractNumber, string ContractType, string Counterparty, DateTime? ReturnDeadline,
    IReadOnlyList<string> AllowedSiteIds, string? LegalOwner);

/// <summary>Read-only port to Contracts &amp; ERP.</summary>
public interface IContractTermsReader
{
    Task<IReadOnlyList<ContractTerm>> GetActiveAsync(IReadOnlyCollection<string> assetReferences, CancellationToken cancellationToken = default);
}

/// <summary>Reads asset_contracts (Contracts &amp; ERP, same database): Active, not deleted.</summary>
public sealed class MongoContractTermsReader(IMongoDatabase database) : IContractTermsReader
{
    private static readonly string[] Returnable = ["Lease", "Rental", "Loan"];

    public Task<IReadOnlyList<ContractTerm>> GetActiveAsync(IReadOnlyCollection<string> assetReferences, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.ContractsErp, "read asset contracts", async () =>
        {
            if (assetReferences.Count == 0)
            {
                return (IReadOnlyList<ContractTerm>)[];
            }

            var filter = Builders<BsonDocument>.Filter;
            var documents = await database.GetCollection<BsonDocument>("asset_contracts")
                .Find(filter.In("asset_ids", new BsonArray(assetReferences)) & filter.Eq("status", "Active") & filter.Ne("is_deleted", true),
                    new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
                .ToListAsync(cancellationToken);

            var wanted = new HashSet<string>(assetReferences, StringComparer.OrdinalIgnoreCase);
            return (IReadOnlyList<ContractTerm>)documents.SelectMany(document =>
            {
                var type = Text(document, "contract_type") ?? "Contract";
                var inbound = string.Equals(Text(document, "direction") ?? "In", "In", StringComparison.OrdinalIgnoreCase)
                              && Returnable.Contains(type, StringComparer.OrdinalIgnoreCase);
                var deadline = inbound ? Date(document, "return_due_date") ?? Date(document, "end_date") : null;
                var sites = document.TryGetValue("allowed_site_ids", out var list) && list.IsBsonArray
                    ? list.AsBsonArray.Where(value => value.IsString).Select(value => value.AsString).ToList()
                    : [];
                var assets = document.TryGetValue("asset_ids", out var ids) && ids.IsBsonArray
                    ? ids.AsBsonArray.Where(value => value.IsString && wanted.Contains(value.AsString)).Select(value => value.AsString)
                    : [];
                return assets.Select(asset => new ContractTerm(asset, Text(document, "contract_number") ?? document["_id"].ToString()!, type,
                    Text(document, "counterparty") ?? "the counterparty", deadline, sites, Text(document, "legal_owner")));
            }).ToList();
        });

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;

    private static DateTime? Date(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;
}

/// <summary>
/// Contract terms: an asset leased, rented or loaned in cannot be checked out, reserved or moved for a period that ends
/// after it is due back (a Return movement is allowed), and a movement may only go to the sites its contract allows.
/// Runs inside the save transaction.
/// </summary>
public sealed class ContractRule(IContractTermsReader contracts, IAssetCatalog assets, ContractIntegrationSettings settings) : IAvailabilityRule
{
    public int Order => 60;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var owner = new Dictionary<string, AssetSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in found.Values)
        {
            foreach (var key in asset.Keys)
            {
                owner.TryAdd(key, asset);
            }
        }

        if (owner.Count == 0)
        {
            return [];
        }

        var blocks = new List<AvailabilityBlock>();
        foreach (var term in await contracts.GetActiveAsync(owner.Keys.ToList(), cancellationToken))
        {
            if (owner.GetValueOrDefault(term.AssetReference) is not { } asset)
            {
                continue;
            }

            var movementType = request.Operation == AvailabilityOperation.Movement ? request.MovementTypeOf(asset.Id) : null;
            var allowedMovement = movementType is not null && settings.MovementTypesAllowed.Contains(movementType, StringComparer.OrdinalIgnoreCase);

            if (settings.EnforceReturnDates && !allowedMovement && term.ReturnDeadline is { } due && request.ToUtc > due)
            {
                blocks.Add(new AvailabilityBlock(asset.Id, SourceModules.ContractsErp,
                    due <= request.FromUtc
                        ? $"{asset.Code} was due back to {term.Counterparty} on {due:dd MMM yyyy} ({term.ContractType.ToLowerInvariant()})"
                        : $"{asset.Code} must be back with {term.Counterparty} by {due:dd MMM yyyy} ({term.ContractType.ToLowerInvariant()}); end the period by then",
                    term.ContractNumber));
            }

            if (settings.EnforceAllowedSites && request.Operation == AvailabilityOperation.Movement && term.AllowedSiteIds.Count > 0
                && request.DestinationSiteOf(asset.Id) is { } site && !term.AllowedSiteIds.Contains(site, StringComparer.OrdinalIgnoreCase)
                && !allowedMovement)
            {
                blocks.Add(new AvailabilityBlock(asset.Id, SourceModules.ContractsErp,
                    $"{asset.Code} may not be moved to this site under {term.ContractType.ToLowerInvariant()} {term.ContractNumber}", term.ContractNumber));
            }
        }

        return blocks.DistinctBy(block => (block.AssetId, block.Reason)).ToList();
    }
}
