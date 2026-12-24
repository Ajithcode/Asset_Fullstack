using A360.Asset.Domain.Entities;
using A360.Security;

namespace A360.Asset.Api.Contracts;

/// <summary>
/// Upload Images form. Upload each file with POST /api/media/upload (category "asset-images") first,
/// then send the urls and shared details here. Every image is saved once for each selected asset.
/// </summary>
/// <param name="Location">Leave empty to use each asset's own location.</param>
public sealed record CreateAssetImagesRequest(
    IReadOnlyCollection<string>? AssetRegistrationIds,
    IReadOnlyCollection<AssetImageFileRequest>? Images,
    string? ImageType,
    IReadOnlyCollection<string>? Tags,
    string? Location,
    string? Remarks,
    string? Description,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? Source = null,
    DateTime? CapturedAt = null,
    string? Component = null,
    string? LinkedRef = null)
{
    public AssetImage ToEntity(AssetRegistration asset, AssetImageFileRequest file, CurrentUser? currentUser)
    {
        var image = new AssetImage
        {
            AssetRegistrationId = asset.AssetRegistrationId,
            AssetName = asset.BasicInformation.AssetName,
            AssetTag = asset.BasicInformation.AssetTag,
            ImageType = ImageType!.Trim(),
            Tags = ContractText.CleanList(Tags, StringComparer.OrdinalIgnoreCase),
            Location = ContractText.TrimOrNull(Location) ?? asset.LocationAssignment.Location.LocationPath,
            Remarks = ContractText.TrimOrNull(Remarks),
            Description = ContractText.TrimOrNull(Description),
            Source = AssetImageOptions.Sources.NormalizeOrKeep(Source),
            CapturedAt = file.CapturedAt ?? CapturedAt,
            Component = ContractText.TrimOrNull(Component),
            LinkedRef = ContractText.TrimOrNull(LinkedRef),
            CreatedBy = ContractText.FirstNonEmpty(CreatedBy, currentUser?.UserName),
            CreatedAt = DateTime.UtcNow,
            ClientId = ContractText.FirstNonEmpty(ClientId, currentUser?.ClientId),
            TenantId = ContractText.FirstNonEmpty(TenantId, currentUser?.TenantId),
            IsDeleted = false
        };

        file.CopyTo(image);
        return image;
    }
}

/// <summary>One uploaded image file. Width and height are the resolution read by the browser.</summary>
/// <param name="ImageName">Defaults to the file name without its extension.</param>
/// <param name="CapturedAt">Original capture time read from the file (EXIF); overrides the request's CapturedAt.</param>
public sealed record AssetImageFileRequest(
    string? ImageName,
    string? FileName,
    string? FileUrl,
    string? ContentType,
    long? FileSize,
    int? Width,
    int? Height,
    DateTime? CapturedAt = null)
{
    public void CopyTo(AssetImage image)
    {
        image.FileName = FileName!.Trim();
        image.FileUrl = FileUrl!.Trim();
        image.ImageName = ContractText.TrimOrNull(ImageName) ?? Path.GetFileNameWithoutExtension(image.FileName);
        image.ContentType = ContractText.TrimOrNull(ContentType);
        image.FileSize = FileSize;
        image.Width = Width;
        image.Height = Height;
    }
}

/// <summary>Edit from the Image Details panel. Leave File empty to keep the current file.</summary>
/// <param name="Annotations">The full list of pins; null keeps the current pins.</param>
public sealed record UpdateAssetImageRequest(
    string? AssetRegistrationId,
    string? ImageName,
    string? ImageType,
    IReadOnlyCollection<string>? Tags,
    string? Location,
    string? Remarks,
    string? Description,
    AssetImageFileRequest? File,
    string? Source = null,
    DateTime? CapturedAt = null,
    string? Component = null,
    string? LinkedRef = null,
    IReadOnlyCollection<AssetImageAnnotationRequest>? Annotations = null)
{
    public void ApplyTo(AssetImage image, AssetRegistration asset, CurrentUser? currentUser)
    {
        image.AssetRegistrationId = asset.AssetRegistrationId;
        image.AssetName = asset.BasicInformation.AssetName;
        image.AssetTag = asset.BasicInformation.AssetTag;

        if (File is not null && !string.IsNullOrWhiteSpace(File.FileUrl))
        {
            File.CopyTo(image);
        }

        image.ImageName = ImageName!.Trim();
        image.ImageType = ImageType!.Trim();
        image.Tags = ContractText.CleanList(Tags, StringComparer.OrdinalIgnoreCase);
        image.Location = ContractText.TrimOrNull(Location) ?? asset.LocationAssignment.Location.LocationPath;
        image.Remarks = ContractText.TrimOrNull(Remarks);
        image.Description = ContractText.TrimOrNull(Description);
        // Left out = unchanged, so older clients keep the stored values.
        image.Source = AssetImageOptions.Sources.NormalizeOrKeep(Source) ?? image.Source;
        image.CapturedAt = CapturedAt ?? File?.CapturedAt ?? image.CapturedAt;
        image.Component = Component is null ? image.Component : ContractText.TrimOrNull(Component);
        image.LinkedRef = LinkedRef is null ? image.LinkedRef : ContractText.TrimOrNull(LinkedRef);
        if (Annotations is not null)
        {
            image.Annotations = Annotations
                .Select(a => new AssetImageAnnotation { X = a.X, Y = a.Y, Label = a.Label!.Trim() })
                .ToList();
        }
        image.UpdatedBy = currentUser?.UserName;
        image.UpdatedAt = DateTime.UtcNow;
    }
}

public sealed record DeleteAssetImagesRequest(IReadOnlyCollection<string>? Ids);

/// <summary>A labelled pin; X and Y are percentages (0-100) of the image size.</summary>
public sealed record AssetImageAnnotationRequest(double X, double Y, string? Label);

public sealed record AssetImageAnnotationResponse(double X, double Y, string Label);

/// <summary>Choices of the Asset Images screen.</summary>
public static class AssetImageOptions
{
    public static readonly OptionList Sources = new("Registration", "Mobile", "Inspection", "Maintenance", "IoT", "Audit");
}

/// <summary>File types and size accepted by the Upload Images form.</summary>
public static class AssetImageFiles
{
    public const long MaxFileSizeBytes = 50 * 1024 * 1024;
    public const int MaxImagesPerUpload = 50;

    public static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];
}

/// <param name="Resolution">e.g. "4032 x 3024"; null when the size was not sent.</param>
/// <param name="UploadedBy">Who uploaded the image (CreatedBy).</param>
/// <param name="UploadDate">When it was uploaded (CreatedAt).</param>
public sealed record AssetImageResponse(
    string Id,
    string AssetRegistrationId,
    string? AssetName,
    string? AssetTag,
    string ImageName,
    string ImageType,
    IReadOnlyCollection<string> Tags,
    string? Location,
    string? Remarks,
    string? Description,
    string FileName,
    string FileUrl,
    string? ContentType,
    long? FileSize,
    int? Width,
    int? Height,
    string? Resolution,
    string? UploadedBy,
    DateTime? UploadDate,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Source = null,
    DateTime? CapturedAt = null,
    string? Component = null,
    string? LinkedRef = null,
    IReadOnlyCollection<AssetImageAnnotationResponse>? Annotations = null,
    bool IsPrimary = false)
{
    public static AssetImageResponse FromEntity(AssetImage image)
    {
        return new AssetImageResponse(
            image.Id,
            image.AssetRegistrationId,
            image.AssetName,
            image.AssetTag,
            image.ImageName,
            image.ImageType,
            image.Tags,
            image.Location,
            image.Remarks,
            image.Description,
            image.FileName,
            image.FileUrl,
            image.ContentType,
            image.FileSize,
            image.Width,
            image.Height,
            image is { Width: { } width, Height: { } height } ? $"{width} x {height}" : null,
            image.CreatedBy,
            image.CreatedAt,
            image.UpdatedBy,
            image.UpdatedAt,
            image.ClientId,
            image.TenantId,
            image.Source,
            image.CapturedAt,
            image.Component,
            image.LinkedRef,
            image.Annotations.Select(a => new AssetImageAnnotationResponse(a.X, a.Y, a.Label)).ToList(),
            image.IsPrimary);
    }
}

public sealed record AssetImageListResponse(
    IReadOnlyCollection<AssetImageResponse> Items,
    long TotalCount,
    int Page,
    int PageSize);

/// <summary>Options for the Asset Images filter dropdowns, from the images already uploaded.</summary>
public sealed record AssetImageFilterOptionsResponse(
    IReadOnlyList<string> ImageTypes,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Uploaders,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Components)
{
    public static AssetImageFilterOptionsResponse From(IReadOnlyCollection<AssetImage> images) => new(
        FilterOptionValues.Distinct(images.Select(image => image.ImageType)),
        FilterOptionValues.Distinct(images.SelectMany(image => image.Tags)),
        FilterOptionValues.Distinct(images.Select(image => image.CreatedBy)),
        AssetImageOptions.Sources.All,
        FilterOptionValues.Distinct(images.Select(image => image.Component)));
}
