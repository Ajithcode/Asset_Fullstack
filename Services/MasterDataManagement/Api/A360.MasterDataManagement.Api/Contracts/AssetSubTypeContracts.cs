using System.Text.RegularExpressions;
using AssetSubTypeEntity = A360.MasterDataManagement.Domain.Entities.AssetSubType;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Category is not sent: it follows the asset type.</summary>
public sealed record CreateAssetSubTypeRequest(
    string? SubTypeName,
    string? Code,
    MasterDataReferenceDto? AssetType,
    MasterDataReferenceDto? SubCategory,
    string? TaggingFormat,
    string? Description,
    string? ImageUrl,
    string? Icon,
    string? Status,
    List<AssetSpecificationDto>? Specifications,
    AssetLifecycleSettingsDto? Lifecycle,
    AssetDefaultSettingsDto? Defaults,
    List<AssetCustomFieldDto>? CustomFields,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : AssetSubTypeScreenFields
{
    public AssetSubTypeEntity ToEntity()
    {
        var assetSubType = new AssetSubTypeEntity
        {
            SubTypeName = SubTypeName!.Trim(),
            Code = Code!.Trim(),
            AssetType = AssetType!.ToReference(),
            SubCategory = AssetMasterText.ReferenceOrNull(SubCategory),
            TaggingFormat = TaggingFormat?.Trim() ?? string.Empty,
            Description = AssetMasterText.TrimOrNull(Description),
            ImageUrl = AssetMasterText.TrimOrNull(ImageUrl),
            Icon = AssetMasterText.TrimOrNull(Icon),
            Specifications = AssetSpecificationDto.ToEntities(Specifications),
            Lifecycle = Lifecycle?.ToEntity(),
            Defaults = Defaults?.ToEntity(),
            CustomFields = AssetCustomFieldDto.ToEntities(CustomFields),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status.Trim(),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(assetSubType);

        return assetSubType;
    }
}

/// <summary>
/// Replaces the basic fields. The image, icon, specifications, tabs and custom fields are replaced only when sent
/// (null keeps what is stored), so each tab can be saved on its own from the detail page's Edit buttons.
/// To clear the image or icon send an empty string; to clear a list send an empty list.
/// </summary>
public sealed record UpdateAssetSubTypeRequest(
    string? SubTypeName,
    string? Code,
    MasterDataReferenceDto? AssetType,
    MasterDataReferenceDto? SubCategory,
    string? TaggingFormat,
    string? Description,
    string? ImageUrl,
    string? Icon,
    string? Status,
    List<AssetSpecificationDto>? Specifications,
    AssetLifecycleSettingsDto? Lifecycle,
    AssetDefaultSettingsDto? Defaults,
    List<AssetCustomFieldDto>? CustomFields,
    string? UpdatedBy) : AssetSubTypeScreenFields
{
    public void ApplyTo(AssetSubTypeEntity subType)
    {
        subType.SubTypeName = SubTypeName!.Trim();
        subType.Code = Code!.Trim();
        subType.AssetType = AssetType!.ToReference();
        // The screen sends the sub-category inside its settings.
        subType.SubCategory = Sent && SubCategory is null ? subType.SubCategory : AssetMasterText.ReferenceOrNull(SubCategory);
        subType.TaggingFormat = TaggingFormat?.Trim() ?? subType.TaggingFormat;
        subType.Description = AssetMasterText.TrimOrNull(Description);

        if (ImageUrl is not null)
        {
            subType.ImageUrl = AssetMasterText.TrimOrNull(ImageUrl);
        }

        if (Icon is not null)
        {
            subType.Icon = AssetMasterText.TrimOrNull(Icon);
        }

        if (Specifications is not null)
        {
            subType.Specifications = AssetSpecificationDto.ToEntities(Specifications, subType.Specifications);
        }

        if (Lifecycle is not null)
        {
            subType.Lifecycle = Lifecycle.ToEntity();
        }

        if (Defaults is not null)
        {
            subType.Defaults = Defaults.ToEntity();
        }

        if (CustomFields is not null)
        {
            subType.CustomFields = AssetCustomFieldDto.ToEntities(CustomFields, subType.CustomFields);
        }

        if (!string.IsNullOrWhiteSpace(Status))
        {
            subType.Status = Status.Trim();
        }

        subType.UpdatedBy = UpdatedBy;
        subType.UpdatedAt = DateTime.UtcNow;

        Apply(subType);
    }
}

public sealed record UpdateAssetSubTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

/// <summary>Duplicate: the copy's name and code; when left out they become "Copy of …" and "…-COPY" (numbered if taken).</summary>
public sealed record DuplicateAssetSubTypeRequest(
    string? SubTypeName,
    string? Code,
    string? CreatedBy);

public sealed record AssetSubTypeResponse(
    string Id,
    string SubTypeName,
    string Code,
    MasterDataReferenceDto AssetType,
    MasterDataReferenceDto? Category,
    MasterDataReferenceDto? SubCategory,
    string TaggingFormat,
    string TaggingSample,
    string? Description,
    string? ImageUrl,
    string? Icon,
    int? LifecycleYears,
    long AssetCount,
    IReadOnlyList<AssetSpecificationDto> Specifications,
    AssetLifecycleSettingsDto? Lifecycle,
    AssetDefaultSettingsDto? Defaults,
    IReadOnlyList<AssetCustomFieldDto> CustomFields,
    string? Status,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    bool IsDeleted) : AssetSubTypeScreenFields
{
    /// <param name="assetCounts">Registered assets per sub type name; null leaves AssetCount at 0.</param>
    public static AssetSubTypeResponse FromEntity(AssetSubTypeEntity subType, IReadOnlyDictionary<string, long>? assetCounts = null)
    {
        var response = new AssetSubTypeResponse(
            subType.Id ?? string.Empty,
            subType.SubTypeName ?? string.Empty,
            subType.Code ?? string.Empty,
            MasterDataReferenceDto.FromReference(subType.AssetType),
            AssetMasterText.ReferenceDtoOrNull(subType.Category),
            AssetMasterText.ReferenceDtoOrNull(subType.SubCategory),
            subType.TaggingFormat ?? string.Empty,
            AssetTagFormat.Sample(subType.TaggingFormat),
            subType.Description,
            subType.ImageUrl,
            subType.Icon,
            subType.Lifecycle?.UsefulLifeYears,
            assetCounts?.GetValueOrDefault(subType.SubTypeName ?? string.Empty) ?? 0,
            AssetSpecificationDto.FromEntities(subType.Specifications),
            AssetLifecycleSettingsDto.FromEntity(subType.Lifecycle),
            AssetDefaultSettingsDto.FromEntity(subType.Defaults),
            AssetCustomFieldDto.FromEntities(subType.CustomFields),
            subType.Status,
            subType.CreatedBy,
            subType.CreatedAt,
            subType.UpdatedBy,
            subType.UpdatedAt,
            subType.ClientId,
            subType.TenantId,
            subType.IsDeleted);

        response.Fill(subType);

        return response;
    }
}

/// <summary>The cards above the Asset Sub Type list.</summary>
public sealed record AssetSubTypeSummaryResponse(
    int TotalSubTypes,
    int Active,
    int Inactive,
    int ParentAssetTypes);

public sealed record AssetTagSampleResponse(
    string Format,
    string Sample,
    bool IsValid,
    string? Error);

/// <summary>
/// Asset tag patterns such as "DGS-{YY}-{0000}": {YYYY} year, {YY} two-digit year, {MM} month, {DD} day,
/// and {0000} (one or more zeros) the running number padded to that many digits. Text outside braces is kept.
/// </summary>
public static partial class AssetTagFormat
{
    public const int MaxLength = 50;

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Token();

    [GeneratedRegex(@"^0+$")]
    private static partial Regex Sequence();

    /// <summary>Null when the format is usable, otherwise why not.</summary>
    public static string? Problem(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return "Tagging format is required";
        }

        var trimmed = format.Trim();
        if (trimmed.Length > MaxLength)
        {
            return $"Tagging format cannot be longer than {MaxLength} characters";
        }

        var withoutTokens = Token().Replace(trimmed, string.Empty);
        if (withoutTokens.Contains('{') || withoutTokens.Contains('}'))
        {
            return "Tagging format has an unmatched { or }";
        }

        var sequences = 0;
        foreach (Match match in Token().Matches(trimmed))
        {
            var token = match.Groups[1].Value.ToUpperInvariant();
            if (Sequence().IsMatch(token))
            {
                sequences++;
                if (token.Length > 10)
                {
                    return "The running number can have at most 10 digits";
                }
            }
            else if (token is not ("YYYY" or "YY" or "MM" or "DD"))
            {
                return $"Unknown placeholder {{{match.Groups[1].Value}}}; use {{YYYY}}, {{YY}}, {{MM}}, {{DD}} or {{0000}}";
            }
        }

        return sequences switch
        {
            0 => "Tagging format needs a running number such as {0000}",
            > 1 => "Tagging format can have only one running number",
            _ => null
        };
    }

    /// <summary>The first tag the format gives today, or "-" when the format is not usable.</summary>
    public static string Sample(string? format, int number = 1, DateTime? on = null)
    {
        if (Problem(format) is not null)
        {
            return "-";
        }

        var date = on ?? DateTime.UtcNow;
        return Token().Replace(format!.Trim(), match =>
        {
            var token = match.Groups[1].Value.ToUpperInvariant();
            return token switch
            {
                "YYYY" => date.ToString("yyyy"),
                "YY" => date.ToString("yy"),
                "MM" => date.ToString("MM"),
                "DD" => date.ToString("dd"),
                _ => number.ToString().PadLeft(token.Length, '0')
            };
        });
    }
}
