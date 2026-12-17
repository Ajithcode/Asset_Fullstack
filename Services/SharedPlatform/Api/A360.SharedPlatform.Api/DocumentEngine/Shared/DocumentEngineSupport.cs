using A360.Security;
using System.Text.RegularExpressions;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.StaticFiles;

namespace A360.SharedPlatform.Api.DocumentEngine.Shared;

/// <summary>Settings of section "DocumentEngine".</summary>
public sealed class DocumentEngineSettings
{
    public const string SectionName = "DocumentEngine";

    /// <summary>Largest file accepted ("Max 100 MB per file"). The gateway route allows MaxFilesPerUpload of them per request.</summary>
    public int MaxFileSizeMb { get; set; } = 100;

    /// <summary>Files one upload request may carry.</summary>
    public int MaxFilesPerUpload { get; set; } = 5;

    /// <summary>Storage the client may use, for the "Storage Used" card (2 TB).</summary>
    public int StorageQuotaGb { get; set; } = 2048;

    /// <summary>Put the default folders (Organization Documents, Asset360 …) in place at start-up.</summary>
    public bool SeedFolders { get; set; } = true;

    /// <summary>Modules records can be picked from on Link to Records: the label shown, and the module + record type links are kept under.</summary>
    public List<DocumentLinkModule> LinkModules { get; set; } =
    [
        new() { Label = "Asset360 – Assets", Module = "Asset360", RecordType = "Asset" },
        new() { Label = "Maintenance – Work Orders", Module = "Maintenance", RecordType = "Work Order" },
        new() { Label = "Inspection – Inspections", Module = "Inspection", RecordType = "Inspection" },
        new() { Label = "Contracts & ERP – Contracts", Module = "Contracts & ERP", RecordType = "Asset Contract" },
        new() { Label = "Movement & Custody – Movements", Module = "Movement & Custody", RecordType = "Asset Movement" },
        new() { Label = "WIP / Operations – Projects", Module = "WIP / Operations", RecordType = "Project" },
        new() { Label = "Inventory – Items", Module = "Inventory", RecordType = "Item" }
    ];

    /// <summary>Document types offered in pickers (types already used are offered too).</summary>
    public List<string> DocumentTypes { get; set; } =
    [
        "Policy", "SOP", "Manual", "Technical Document", "Certificate", "Warranty", "Contract", "Drawing", "Invoice", "Report", "Compliance", "Photo", "Image"
    ];

    public long UploadRequestBytes => MaxBytes * Math.Max(1, MaxFilesPerUpload) + 1024 * 1024;

    /// <summary>File types accepted (with the dot). Anything else is refused.</summary>
    public List<string> AllowedExtensions { get; set; } =
    [
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".ppt", ".pptx", ".txt", ".rtf", ".odt", ".ods", ".odp",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".tif", ".tiff", ".svg", ".heic",
        ".dwg", ".dxf", ".zip", ".msg", ".eml", ".xml", ".json"
    ];

    public long MaxBytes => Math.Max(1, MaxFileSizeMb) * 1024L * 1024L;
}

public sealed class DocumentLinkModule
{
    public string Label { get; set; } = null!;
    public string Module { get; set; } = null!;
    public string RecordType { get; set; } = null!;
}

/// <summary>The engine's document numbers (DOC-000001), through the Numbering Engine like every module.</summary>
public sealed class DocumentNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Document = new("platform_document", n => $"DOC-{n:D6}");

    private static readonly NumberingDefault Group = new("platform_document_group", n => $"DGR-{n:D3}");
    private static readonly NumberingDefault Policy = new("platform_document_policy", n => $"DPL-{n:D3}");

    public Task<string> NextAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Document", Document, clientId, cancellationToken);

    public Task<string> GroupAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Document User Group", Group, clientId, cancellationToken);

    public Task<string> PolicyAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Document Access Policy", Policy, clientId, cancellationToken);
}

public static partial class DocumentText
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    /// <summary>Types a browser may show in the page; everything else (SVG and HTML included) is always downloaded.</summary>
    private static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".txt" };

    [GeneratedRegex(@"[^\w\-. ()\[\]]")]
    private static partial Regex Unsafe();

    public static string? Clean(string? value, int max = 500) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length > max ? value.Trim()[..max] : value.Trim();

    /// <summary>The file's name without a path or odd characters (at most 150).</summary>
    public static string FileName(string? name)
    {
        var bare = Path.GetFileName((name ?? "").Replace('\\', '/').Split('/').Last()).Trim();
        var safe = Unsafe().Replace(bare, "_");
        if (safe.Length > 150) safe = Path.GetFileNameWithoutExtension(safe)[..Math.Max(1, 150 - Path.GetExtension(safe).Length)] + Path.GetExtension(safe);
        return string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(safe)) ? "file" + Path.GetExtension(safe) : safe;
    }

    public static string Extension(string fileName) => Path.GetExtension(fileName).ToLowerInvariant();

    /// <summary>The content type from the extension (what the client says isn't trusted).</summary>
    public static string ContentType(string fileName) =>
        ContentTypes.TryGetContentType(fileName, out var type) ? type : "application/octet-stream";

    public static bool ShowsInline(string extension) => Inline.Contains(extension);

    /// <summary>Tags from a list or "a, b; c": trimmed, distinct, at most 20 of 40 characters.</summary>
    public static List<string> Tags(IEnumerable<string>? tags) =>
        (tags ?? []).SelectMany(t => (t ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(t => t.Length > 0).Select(t => t.Length > 40 ? t[..40] : t).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();

    public static string Size(long bytes) =>
        bytes >= 1024L * 1024 * 1024 * 1024 ? $"{bytes / 1024d / 1024d / 1024d / 1024d:0.#} TB"
        : bytes >= 1024L * 1024 * 1024 ? $"{bytes / 1024d / 1024d / 1024d:0.#} GB"
        : bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024d:0.#} MB" : bytes >= 1024 ? $"{bytes / 1024d:0.#} KB" : $"{bytes} bytes";

    /// <summary>"PDF", "DOCX" from ".pdf".</summary>
    public static string FileType(string? extension) => (extension ?? "").TrimStart('.').ToUpperInvariant();

    /// <summary>Lines of a "one per line" box: trimmed, no blanks, at most 50 of 300 characters.</summary>
    public static List<string> Lines(IEnumerable<string>? values) =>
        (values ?? []).SelectMany(v => (v ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(v => v.Length > 0).Select(v => v.Length > 300 ? v[..300] : v).Take(50).ToList();

    public static DateTime? Day(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v.Date, DateTimeKind.Utc) : null;
}

/// <summary>
/// Who may do what with a document. Module permissions (Shared Platform Services, from Role &amp; Access Control) give
/// access to Everyone documents — View → View, Edit → Edit, Delete → Manage — and Create to add documents. Restricted
/// documents are only for their owner (Manage), the users and roles they are shared with (their level), and full access.
/// A person without access is told the document doesn't exist.
/// </summary>
public static class DocumentAccessPolicy
{
    public static string LevelOf(PlatformDocument document, PlatformCaller caller)
    {
        if (caller.Actor.FullAccess)
        {
            return DocumentAccessLevels.Manage;
        }

        var keys = caller.Actor.AssigneeKeys;
        if (document.OwnerKeys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any())
        {
            return DocumentAccessLevels.Manage;
        }

        var level = document.Grants.Where(g => g.Keys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any())
            .Select(g => g.Level).Aggregate(DocumentAccessLevels.None, DocumentAccessLevels.Max);

        if (document.Visibility == DocumentVisibility.Everyone)
        {
            var byRole = caller.Allows(A360Actions.Delete) ? DocumentAccessLevels.Manage
                : caller.Allows(A360Actions.Edit) ? DocumentAccessLevels.Edit
                : caller.Allows(A360Actions.View) ? DocumentAccessLevels.View
                : DocumentAccessLevels.None;
            level = DocumentAccessLevels.Max(level, byRole);
        }

        return level;
    }

    /// <summary>The caller's level, at least <paramref name="needed"/>; refuses otherwise (404 without any access).</summary>
    public static string Require(PlatformDocument document, PlatformCaller caller, string needed) => Require(document, needed, LevelOf(document, caller));

    /// <summary>Refuses unless <paramref name="level"/> (worked out already, user groups included) is at least <paramref name="needed"/>.</summary>
    public static string Require(PlatformDocument document, string needed, string level)
    {
        if (level == DocumentAccessLevels.None)
        {
            throw PlatformException.NotFound("Document not found");
        }

        if (DocumentAccessLevels.Rank(level) < DocumentAccessLevels.Rank(needed))
        {
            throw PlatformException.Forbidden($"You have {level} access to {document.Code}; this needs {needed}. Ask its owner ({document.Owner}).");
        }

        return level;
    }

    /// <summary>The documents the caller may list: all of the client with full access, else by keys (+ Everyone with view).</summary>
    public static DocumentQuery Query(PlatformCaller caller) =>
        caller.Actor.FullAccess
            ? new DocumentQuery(caller.ClientId, null, true)
            : new DocumentQuery(caller.ClientId, caller.Actor.AssigneeKeys, caller.Allows(A360Actions.View));

    /// <summary>Owner and grant keys, kept on the document for <see cref="Query"/>.</summary>
    public static void RefreshKeys(PlatformDocument document) =>
        document.AccessKeys = document.OwnerKeys.Concat(document.Grants.SelectMany(g => g.Keys))
            .Select(k => k.ToLowerInvariant()).Distinct().ToList();

    public static List<string> UserKeys(IEnumerable<string?> keys) =>
        keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => "user:" + k!.Trim().ToLowerInvariant()).Distinct().ToList();
}
