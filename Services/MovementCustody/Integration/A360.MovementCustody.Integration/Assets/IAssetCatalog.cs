namespace A360.MovementCustody.Integration.Assets;

/// <summary>Movement &amp; Custody's view of where an asset is in its life. Only Active assets can be moved, booked or checked out.</summary>
public enum AssetLifecycle
{
    Active,
    Retired,
    Disposed,
    Lost
}

/// <summary>
/// The current master data of one asset, read from the Assets module at the moment of use. Never stored by
/// Movement &amp; Custody: only <see cref="Id"/> is kept, plus <see cref="DisplayName"/> as a snapshot on history records.
/// </summary>
/// <param name="Id">AssetRegistration _id: the id Movement &amp; Custody stores.</param>
/// <param name="Code">Registration id (AR000001), else tag, else _id.</param>
/// <param name="OperationalStatus">basic_information.status as the Assets module shows it (e.g. Under Maintenance).</param>
public sealed record AssetSnapshot(
    string Id,
    string Code,
    string? AssetTag,
    string? Name,
    string? SerialNumber,
    string? Model,
    string? Category,
    string? AssetType,
    string? ImageUrl,
    AssetLifecycle Lifecycle,
    string? OperationalStatus,
    string? LifecycleStage,
    string? ClientId,
    string? SiteId = null)
{
    /// <summary>"AR000001 · Forklift 3": what history records keep as the asset's name at transaction time.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Code : $"{Code} · {Name}";

    public bool IsTransactable => Lifecycle == AssetLifecycle.Active;

    /// <summary>Every id the asset is known by (_id, registration id, tag): an Asset-level policy may name any of them.</summary>
    public IReadOnlyList<string> Keys => new[] { Id, Code, AssetTag }.Where(key => key is not null).Select(key => key!).Distinct().ToList();
}

/// <summary>An asset linked to another: a parent, a child (sub / connected / supporting asset) or a kit item.</summary>
/// <param name="AssetId">The linked asset's _id; null for a component that is not a registered asset.</param>
/// <param name="Kind">Parent, Sub Asset, Connected Asset, Supporting Asset, Accessory or Component.</param>
public sealed record LinkedAsset(string? AssetId, string? ComponentId, string? Name, string? Tag, string Kind);

/// <summary>Read-only port to the Assets module (AssetRegistration, AssetRelationship, AssetComponent).</summary>
public interface IAssetCatalog
{
    /// <summary>One asset by _id, registration id or tag; null when it does not exist or is deleted.</summary>
    Task<AssetSnapshot?> GetAsync(string assetReference, CancellationToken cancellationToken = default);

    /// <summary>The assets named by the references (_id, registration id or tag), keyed by each reference found.</summary>
    Task<IReadOnlyDictionary<string, AssetSnapshot>> GetManyAsync(
        IReadOnlyCollection<string> assetReferences, CancellationToken cancellationToken = default);

    /// <summary>The asset this one belongs to, if any.</summary>
    Task<LinkedAsset?> GetParentAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>Registered assets under this one (Sub / Connected / Supporting Asset).</summary>
    Task<IReadOnlyList<LinkedAsset>> GetChildrenAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>What goes out with the asset: Accessory and Component links, plus its registered components.</summary>
    Task<IReadOnlyList<LinkedAsset>> GetKitContentsAsync(string assetId, CancellationToken cancellationToken = default);
}
