using A360.Asset.Repository.Repositories;
using A360.Asset.Domain.Entities;
using A360.Security;

namespace A360.Asset.Api.Contracts;

/// <summary>
/// Upload Document form. Upload the file with POST /api/media/upload (category "asset-documents") first,
/// then send its url and details here. One document is saved for each selected asset.
/// </summary>
public sealed record CreateAssetDocumentRequest(
    IReadOnlyCollection<string>? AssetRegistrationIds,
    string? DocumentName,
    string? DocumentType,
    string? LifecycleStage,
    string? Version,
    DateTime? ExpiryDate,
    string? Description,
    IReadOnlyCollection<string>? Tags,
    string? Status,
    string? FileName,
    string? FileUrl,
    string? ContentType,
    long? FileSize,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? Access = null,
    bool? Notify = null,
    bool? Draft = null,
    string? VersionNote = null,
    string? OwnerModule = null)
{
    public AssetDocumentRecord ToEntity(AssetRegistration asset, CurrentUser? currentUser)
    {
        var document = new AssetDocumentRecord
        {
            AssetRegistrationId = asset.AssetRegistrationId,
            AssetName = asset.BasicInformation.AssetName,
            AssetTag = asset.BasicInformation.AssetTag,
            DocumentName = DocumentName!.Trim(),
            DocumentType = DocumentType!.Trim(),
            LifecycleStage = LifecycleStage!.Trim(),
            Version = Version!.Trim(),
            ExpiryDate = ContractText.DateOnly(ExpiryDate),
            Description = ContractText.TrimOrNull(Description),
            Tags = ContractText.CleanList(Tags, StringComparer.OrdinalIgnoreCase),
            Status = ContractText.TrimOrNull(Status) ?? AssetDocumentStatuses.Active,
            FileName = ContractText.TrimOrNull(FileName) ?? string.Empty,
            FileUrl = ContractText.TrimOrNull(FileUrl) ?? string.Empty,
            ContentType = ContractText.TrimOrNull(ContentType),
            FileSize = FileSize,
            Access = AssetDocumentAccessLevels.Normalize(Access) ?? AssetDocumentAccessLevels.Default,
            // Expiry reminders default on for documents that expire.
            Notify = Notify ?? ExpiryDate is not null,
            Draft = Draft ?? false,
            VersionNote = ContractText.TrimOrNull(VersionNote),
            OwnerModule = AssetDocumentOwnerModules.Normalize(OwnerModule),
            CreatedBy = ContractText.FirstNonEmpty(CreatedBy, currentUser?.UserName),
            CreatedAt = DateTime.UtcNow,
            ClientId = ContractText.FirstNonEmpty(ClientId, currentUser?.ClientId),
            TenantId = ContractText.FirstNonEmpty(TenantId, currentUser?.TenantId),
            IsDeleted = false
        };

        return document;
    }
}

/// <summary>Edit from the Document Details panel. Leave FileUrl empty to keep the current file.</summary>
public sealed record UpdateAssetDocumentRequest(
    string? AssetRegistrationId,
    string? DocumentName,
    string? DocumentType,
    string? LifecycleStage,
    string? Version,
    DateTime? ExpiryDate,
    string? Description,
    IReadOnlyCollection<string>? Tags,
    string? Status,
    string? FileName,
    string? FileUrl,
    string? ContentType,
    long? FileSize,
    string? Access = null,
    bool? Notify = null,
    bool? Draft = null,
    string? VersionNote = null)
{
    public void ApplyTo(AssetDocumentRecord document, AssetRegistration asset, CurrentUser? currentUser)
    {
        document.AssetRegistrationId = asset.AssetRegistrationId;
        document.AssetName = asset.BasicInformation.AssetName;
        document.AssetTag = asset.BasicInformation.AssetTag;
        document.DocumentName = DocumentName!.Trim();
        document.DocumentType = DocumentType!.Trim();
        document.LifecycleStage = LifecycleStage!.Trim();
        document.Version = Version!.Trim();
        document.ExpiryDate = ContractText.DateOnly(ExpiryDate);
        document.Description = ContractText.TrimOrNull(Description);
        document.Tags = ContractText.CleanList(Tags, StringComparer.OrdinalIgnoreCase);
        document.Status = ContractText.TrimOrNull(Status) ?? AssetDocumentStatuses.Active;
        // Left out = unchanged, so older clients keep the stored values.
        document.Access = AssetDocumentAccessLevels.Normalize(Access) ?? document.Access ?? AssetDocumentAccessLevels.Default;
        document.Notify = Notify ?? document.Notify;
        document.Draft = Draft ?? document.Draft;

        if (!string.IsNullOrWhiteSpace(FileUrl))
        {
            document.FileUrl = FileUrl.Trim();
            document.FileName = FileName!.Trim();
            document.ContentType = ContractText.TrimOrNull(ContentType);
            document.FileSize = FileSize;
            document.VersionNote = ContractText.TrimOrNull(VersionNote);
        }
        else if (VersionNote is not null)
        {
            document.VersionNote = ContractText.TrimOrNull(VersionNote);
        }

        document.UpdatedBy = currentUser?.UserName;
        document.UpdatedAt = DateTime.UtcNow;
    }
}

public sealed record DeleteAssetDocumentsRequest(IReadOnlyCollection<string>? Ids);

public static class AssetDocumentStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static IEnumerable<string> All => [Active, Inactive];
}

/// <summary>Who may see a document.</summary>
public static class AssetDocumentAccessLevels
{
    public const string Default = "Internal";

    public static readonly OptionList Options = new("Public", "Internal", "Restricted", "Confidential");

    public static string? Normalize(string? value) => Options.Normalize(value);
}

/// <summary>Module that owns a document in the common document repository; Assets only edits its own.</summary>
public static class AssetDocumentOwnerModules
{
    public const string Assets = "Assets";

    public static readonly OptionList Options = new(
        Assets, "Procurement", "ERP", "Maintenance", "Inspection", "Compliance", "Warranty", "Lifecycle", "Disposal");

    public static string? Normalize(string? value) => Options.NormalizeOrKeep(value);

    /// <summary>True when another module owns the document, so it is read-only in Assets.</summary>
    public static bool IsReadOnly(AssetDocumentRecord document) =>
        !string.IsNullOrWhiteSpace(document.OwnerModule)
        && !string.Equals(document.OwnerModule.Trim(), Assets, StringComparison.OrdinalIgnoreCase);
}

/// <summary>File types and size accepted by the Upload Document form.</summary>
public static class AssetDocumentFiles
{
    public const long MaxFileSizeBytes = 50 * 1024 * 1024;

    public static readonly string[] AllowedExtensions = [".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx", ".xls", ".xlsx"];
}

/// <param name="UploadedBy">Who uploaded the document (CreatedBy).</param>
/// <param name="UploadDate">When it was uploaded (CreatedAt).</param>
public sealed record AssetDocumentResponse(
    string Id,
    string AssetRegistrationId,
    string? AssetName,
    string? AssetTag,
    string DocumentName,
    string DocumentType,
    string LifecycleStage,
    string Version,
    DateTime? ExpiryDate,
    string? Description,
    IReadOnlyCollection<string> Tags,
    string? Status,
    string FileName,
    string FileUrl,
    string? ContentType,
    long? FileSize,
    string? UploadedBy,
    DateTime? UploadDate,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    bool IsExpired = false,
    string? Access = null,
    bool Notify = false,
    bool Draft = false,
    string? VersionNote = null,
    string? OwnerModule = null,
    bool IsReadOnly = false)
{
    public static AssetDocumentResponse FromEntity(AssetDocumentRecord document)
    {
        var status = AssetDocumentEffectiveStatus.Of(document, DateTime.UtcNow);
        return new AssetDocumentResponse(
            document.Id,
            document.AssetRegistrationId,
            document.AssetName,
            document.AssetTag,
            document.DocumentName,
            document.DocumentType,
            document.LifecycleStage,
            document.Version,
            document.ExpiryDate,
            document.Description,
            document.Tags,
            status,
            document.FileName,
            document.FileUrl,
            document.ContentType,
            document.FileSize,
            document.CreatedBy,
            document.CreatedAt,
            document.UpdatedBy,
            document.UpdatedAt,
            document.ClientId,
            document.TenantId,
            status == AssetDocumentEffectiveStatus.Expired,
            document.Access ?? AssetDocumentAccessLevels.Default,
            document.Notify,
            document.Draft,
            document.VersionNote,
            document.OwnerModule ?? AssetDocumentOwnerModules.Assets,
            AssetDocumentOwnerModules.IsReadOnly(document));
    }
}

/// <summary>Options for the Asset Documents filter dropdowns, from the documents already uploaded.</summary>
public sealed record AssetDocumentFilterOptionsResponse(
    IReadOnlyList<string> DocumentTypes,
    IReadOnlyList<string> LifecycleStages,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Uploaders)
{
    public static AssetDocumentFilterOptionsResponse From(IReadOnlyCollection<AssetDocumentRecord> documents) => new(
        FilterOptionValues.Distinct(documents.Select(document => document.DocumentType)),
        FilterOptionValues.Distinct(documents.Select(document => document.LifecycleStage)),
        [AssetDocumentEffectiveStatus.Active, AssetDocumentEffectiveStatus.Expired, AssetDocumentEffectiveStatus.Draft, AssetDocumentEffectiveStatus.Inactive],
        FilterOptionValues.Distinct(documents.SelectMany(document => document.Tags)),
        FilterOptionValues.Distinct(documents.Select(document => document.CreatedBy)));
}

public static class FilterOptionValues
{
    public static List<string> Distinct(IEnumerable<string?> values) => values
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Select(value => value!.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
        .ToList();
}

public sealed record AssetDocumentListResponse(
    IReadOnlyCollection<AssetDocumentResponse> Items,
    long TotalCount,
    int Page,
    int PageSize);
