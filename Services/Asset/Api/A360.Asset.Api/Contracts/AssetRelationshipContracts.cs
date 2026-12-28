using A360.Asset.Domain.Entities;

namespace A360.Asset.Api.Contracts;

/// <summary>
/// Submit from the Related Assets popup: one entry per ticked main asset with the sub assets to link.
/// A main asset that already has a relationship record gets these sub assets merged into it.
/// </summary>
public sealed record SaveAssetRelationshipsRequest(
    IReadOnlyCollection<AssetRelationshipItemRequest>? Relationships,
    string? CreatedBy,
    string? ClientId,
    string? TenantId);

public sealed record AssetRelationshipItemRequest(
    string? MainAssetRegistrationId,
    IReadOnlyCollection<AssetRelationshipSubAssetRequest>? SubAssets);

/// <summary>Edit from the row's + action or the expanded row: replaces the sub assets of one main asset.</summary>
public sealed record UpdateAssetRelationshipRequest(
    IReadOnlyCollection<AssetRelationshipSubAssetRequest>? SubAssets);

/// <summary>Send AssetRegistrationId for a registered asset, or ComponentId for a component of the main asset.</summary>
/// <param name="RelationshipType">One of AssetRelationshipTypes.All; defaults to "Component" for a component and "Sub Asset" otherwise.</param>
/// <param name="Direction">One of AssetRelationshipDirections.All; "Child" when empty.</param>
/// <param name="To">Leave empty while the link is in place; cannot be before Since.</param>
/// <param name="Status">"Active" (default) or "Inactive".</param>
public sealed record AssetRelationshipSubAssetRequest(
    string? AssetRegistrationId,
    string? ComponentId,
    string? RelationshipType,
    string? Direction = null,
    DateTime? Since = null,
    DateTime? To = null,
    string? Status = null,
    string? Description = null,
    string? Reference = null,
    string? Remarks = null);

public sealed record DeleteAssetRelationshipsRequest(IReadOnlyCollection<string>? Ids);

public static class AssetRelationshipTypes
{
    public const string ConnectedAsset = "Connected Asset";
    public const string SupportingAsset = "Supporting Asset";
    public const string Component = "Component";
    public const string SubAsset = "Sub Asset";

    /// <summary>Goes out with the main asset (charger, case, cable); Movement &amp; Custody lists it as kit contents.</summary>
    public const string Accessory = "Accessory";

    /// <summary>The linked asset is the parent of the main asset (Asset Relationship detail tab).</summary>
    public const string ParentAsset = "Parent Asset";

    public static IEnumerable<string> All => [ConnectedAsset, SupportingAsset, Component, SubAsset, Accessory, ParentAsset];

    public static bool IsValid(string? type) =>
        All.Any(value => string.Equals(value, type?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Stores the type with its standard spelling, e.g. "sub asset" as "Sub Asset".</summary>
    public static string Normalize(string? type, bool isComponent) =>
        All.FirstOrDefault(value => string.Equals(value, type?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? (isComponent ? Component : SubAsset);
}

public static class AssetRelationshipDirections
{
    public const string Parent = "Parent";
    public const string Child = "Child";
    public const string Sibling = "Sibling";

    public static IEnumerable<string> All => [Parent, Child, Sibling];

    public static string? Normalize(string? direction) =>
        All.FirstOrDefault(value => string.Equals(value, direction?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class AssetRelationshipLinkStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static IEnumerable<string> All => [Active, Inactive];

    public static string? Normalize(string? status) =>
        All.FirstOrDefault(value => string.Equals(value, status?.Trim(), StringComparison.OrdinalIgnoreCase));
}

internal static class AssetRelationshipAssets
{
    /// <summary>Copies the link details (direction, dates, status and texts) sent for a row.</summary>
    public static AssetRelationshipSubAsset WithDetails(this AssetRelationshipSubAsset subAsset, AssetRelationshipSubAssetRequest request)
    {
        subAsset.Direction = AssetRelationshipDirections.Normalize(request.Direction) ?? AssetRelationshipDirections.Child;
        subAsset.Since = ContractText.DateOnly(request.Since);
        subAsset.To = ContractText.DateOnly(request.To);
        subAsset.Status = AssetRelationshipLinkStatuses.Normalize(request.Status) ?? AssetRelationshipLinkStatuses.Active;
        subAsset.Description = ContractText.TrimOrNull(request.Description);
        subAsset.Reference = ContractText.TrimOrNull(request.Reference);
        subAsset.Remarks = ContractText.TrimOrNull(request.Remarks);
        return subAsset;
    }

    public static void CopyMain(AssetRelationship relationship, AssetRegistration asset)
    {
        relationship.MainAssetRegistrationId = asset.AssetRegistrationId;
        relationship.MainAssetName = asset.BasicInformation.AssetName;
        relationship.MainAssetTag = asset.BasicInformation.AssetTag;
        relationship.MainCategory = asset.Classification.Category;
        relationship.MainLocation = asset.LocationAssignment.Location.LocationPath;
    }

    public static AssetRelationshipSubAsset FromAsset(AssetRegistration asset, string? relationshipType)
    {
        return new AssetRelationshipSubAsset
        {
            AssetRegistrationId = asset.AssetRegistrationId,
            Name = asset.BasicInformation.AssetName ?? asset.AssetRegistrationId,
            Tag = asset.BasicInformation.AssetTag,
            RelationshipType = AssetRelationshipTypes.Normalize(relationshipType, isComponent: false),
            Category = asset.Classification.Category,
            Location = asset.LocationAssignment.Location.LocationPath
        };
    }

    /// <summary>A component sits inside the main asset, so it takes the main asset's category and location.</summary>
    public static AssetRelationshipSubAsset FromComponent(AssetComponent component, AssetRegistration mainAsset, string? relationshipType)
    {
        return new AssetRelationshipSubAsset
        {
            ComponentId = component.Id,
            Name = component.ComponentName,
            Tag = component.ComponentTag,
            RelationshipType = AssetRelationshipTypes.Normalize(relationshipType, isComponent: true),
            Category = mainAsset.Classification.Category,
            Location = mainAsset.LocationAssignment.Location.LocationPath
        };
    }

    /// <summary>The key that identifies a sub asset within one main asset, so the same one is not added twice.</summary>
    public static string Key(AssetRelationshipSubAsset subAsset) =>
        subAsset.ComponentId is { Length: > 0 } componentId ? $"component:{componentId}" : $"asset:{subAsset.AssetRegistrationId}";
}

public sealed record AssetRelationshipSubAssetResponse(
    string? AssetRegistrationId,
    string? ComponentId,
    string Name,
    string? Tag,
    string RelationshipType,
    string? Category,
    string? Location,
    string Direction,
    DateTime? Since,
    DateTime? To,
    string Status,
    string? Description,
    string? Reference,
    string? Remarks)
{
    public static AssetRelationshipSubAssetResponse FromEntity(AssetRelationshipSubAsset subAsset)
    {
        return new AssetRelationshipSubAssetResponse(
            subAsset.AssetRegistrationId,
            subAsset.ComponentId,
            subAsset.Name,
            subAsset.Tag,
            subAsset.RelationshipType,
            subAsset.Category,
            subAsset.Location,
            subAsset.Direction ?? AssetRelationshipDirections.Child,
            subAsset.Since,
            subAsset.To,
            subAsset.Status ?? AssetRelationshipLinkStatuses.Active,
            subAsset.Description,
            subAsset.Reference,
            subAsset.Remarks);
    }
}

/// <param name="CreatedBy">Created By column.</param>
/// <param name="LastUpdated">Last Updated column: UpdatedAt, or CreatedAt when never edited.</param>
public sealed record AssetRelationshipResponse(
    string Id,
    string MainAssetRegistrationId,
    string? MainAssetName,
    string? MainAssetTag,
    string? MainCategory,
    string? MainLocation,
    int SubAssetCount,
    IReadOnlyCollection<AssetRelationshipSubAssetResponse> SubAssets,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    DateTime? LastUpdated,
    string? ClientId,
    string? TenantId)
{
    public static AssetRelationshipResponse FromEntity(AssetRelationship relationship)
    {
        return new AssetRelationshipResponse(
            relationship.Id,
            relationship.MainAssetRegistrationId,
            relationship.MainAssetName,
            relationship.MainAssetTag,
            relationship.MainCategory,
            relationship.MainLocation,
            relationship.SubAssets.Count,
            relationship.SubAssets.Select(AssetRelationshipSubAssetResponse.FromEntity).ToList(),
            relationship.CreatedBy,
            relationship.CreatedAt,
            relationship.UpdatedBy,
            relationship.UpdatedAt,
            relationship.UpdatedAt ?? relationship.CreatedAt,
            relationship.ClientId,
            relationship.TenantId);
    }
}

/// <param name="TotalSubAssetLinks">For the "2 main assets · 5 sub asset links" header.</param>
public sealed record AssetRelationshipListResponse(
    IReadOnlyCollection<AssetRelationshipResponse> Items,
    long TotalCount,
    long TotalSubAssetLinks,
    int Page,
    int PageSize);

/// <summary>
/// One section of the Related Assets popup: the ticked asset's header and the rows to show for it,
/// made of the sub assets already saved for it plus its components that are not linked yet.
/// </summary>
/// <param name="RelationshipId">The saved relationship record, or null when this asset has none yet.</param>
/// <param name="Status">The asset's status, e.g. "Active".</param>
public sealed record AssetRelatedAssetsResponse(
    string? RelationshipId,
    string MainAssetRegistrationId,
    string? MainAssetName,
    string? MainAssetTag,
    string? MainCategory,
    string? MainLocation,
    string? Status,
    int SubAssetCount,
    IReadOnlyCollection<AssetRelationshipSubAssetResponse> SubAssets);
