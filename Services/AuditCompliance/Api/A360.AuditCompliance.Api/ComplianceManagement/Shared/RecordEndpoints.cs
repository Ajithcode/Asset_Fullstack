using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;

namespace A360.AuditCompliance.Api.ComplianceManagement.Shared;

/// <param name="Url">What the Media service gave when the file was uploaded.</param>
/// <param name="Size">In bytes.</param>
public sealed record DocumentRequest(string? Name, string? Url, long? Size);

/// <param name="Replaces">The id of the document these take the place of.</param>
public sealed record DocumentsRequest(List<DocumentRequest>? Documents, string? Replaces);

public sealed record LinkAssetsRequest(List<string>? AssetIds, string? Status, bool? Covered);

public sealed record LinkedAssetRequest(string? Status, bool? Covered);

/// <summary>What works the same for every kind of record: deleting, its documents and its linked assets.</summary>
internal static class RecordEndpoints
{
    public const int MaxDocuments = 100;
    public const int MaxAssets = 5000;

    public static void MapDelete<T>(this RouteGroupBuilder group) where T : ComplianceRecord =>
        group.MapDelete("/{key}", async (string key, ComplianceStore<T> store, CancellationToken token) =>
        {
            await store.DeleteAsync(key, token);
            return Results.NoContent();
        });

    public static void MapDocuments<T>(this RouteGroupBuilder group) where T : ComplianceRecord
    {
        group.MapGet("/{key}/documents", async (string key, ComplianceStore<T> store, CancellationToken token) => store.FilesOf(await store.GetAsync(key, token)));
        group.MapPost("/{key}/documents", async (string key, DocumentsRequest request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var record = await store.ForChangeAsync(key, token);
            var sent = request.Documents ?? [];
            if (sent.Count == 0) throw AuditProblem.Invalid("Documents", "Choose a file");
            if (sent.Any(d => d is null || AuditText.Clean(d.Name) is not { Length: <= 300 } || AuditText.Clean(d.Url) is not { Length: <= 2000 } url || !VerificationRules.IsLink(url) || d.Size < 0))
                throw AuditProblem.Invalid("Documents", "Every document needs a Name and the Url the Media service gave");
            var replaced = AuditText.Clean(request.Replaces) is { } old ? record.Documents.Find(d => d.Id == old) ?? throw AuditProblem.NotFound("The document to replace is no longer there.") : null;
            var at = replaced is null ? record.Documents.Count : record.Documents.IndexOf(replaced);
            if (replaced is not null) record.Documents.Remove(replaced);
            if (record.Documents.Count + sent.Count > MaxDocuments) throw AuditProblem.Invalid("Documents", $"At most {MaxDocuments} documents");
            record.Documents.InsertRange(at, sent.Select(d => new ComplianceDocument
            {
                Id = ComplianceText.NewId(), Name = d.Name!.Trim(), Url = d.Url!.Trim(), Size = d.Size, UploadedBy = store.Caller.UserName, UploadedAt = store.Clock.UtcNow
            }));
            await store.SaveAsync(record, replaced is null ? $"{AuditText.Count(sent.Count, "document")} uploaded" : $"{replaced.Name} replaced with {sent[0].Name!.Trim()}", token);
            return store.FilesOf(record);
        });
        group.MapDelete("/{key}/documents/{id}", async (string key, string id, ComplianceStore<T> store, CancellationToken token) =>
        {
            var record = await store.ForChangeAsync(key, token);
            var document = record.Documents.Find(d => d.Id == id) ?? throw AuditProblem.NotFound("There is no such document.");
            record.Documents.Remove(document);
            await store.SaveAsync(record, $"{document.Name} removed", token);
            return store.FilesOf(record);
        });
    }

    /// <param name="statuses">The statuses a linked asset can have here; none when it has only "covered".</param>
    public static void MapAssets<T>(this RouteGroupBuilder group, IReadOnlyList<string> statuses) where T : ComplianceRecord
    {
        string? StatusOf(string? value)
        {
            if (AuditText.Clean(value) is null) return null;
            return AuditText.Option(statuses, value) ?? throw AuditProblem.Invalid("Status", statuses.Count == 0 ? "An asset has no status here" : $"Status must be one of {string.Join(", ", statuses)}");
        }

        group.MapGet("/{key}/assets", async (string key, ComplianceStore<T> store, CancellationToken token) => await store.AssetsOfAsync(await store.GetAsync(key, token), token));
        group.MapPost("/{key}/assets", async (string key, LinkAssetsRequest request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var record = await store.ForChangeAsync(key, token);
            var status = StatusOf(request.Status);
            var wanted = (request.AssetIds ?? []).Select(AuditText.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (wanted.Count == 0) throw AuditProblem.Invalid("AssetIds", "Choose at least one asset");
            if (wanted.Count + record.Assets.Count > MaxAssets) throw AuditProblem.Invalid("AssetIds", $"At most {MaxAssets} assets");
            var register = await store.Register.AssetsAsync(token);
            var found = wanted.Select(id => (Id: id, Asset: register.Find(a => AuditText.Same(a.RegistrationId, id) || AuditText.Same(a.Tag, id)))).ToList();
            if (found.Where(f => f.Asset is null).Select(f => f.Id).ToList() is { Count: > 0 } unknown)
                throw AuditProblem.Invalid("AssetIds", $"Not in the asset register: {string.Join(", ", unknown.Take(5))}{(unknown.Count > 5 ? $" and {unknown.Count - 5} more" : "")}");
            var added = found.Select(f => f.Asset!.RegistrationId).Distinct().Where(id => record.Assets.TrueForAll(l => !AuditText.Same(l.AssetId, id))).ToList();
            if (added.Count == 0) throw AuditProblem.Conflict("These assets are linked already.");
            record.Assets.AddRange(added.Select(id => new LinkedAsset { AssetId = id, Status = status, Covered = request.Covered ?? true }));
            await store.SaveAsync(record, $"{AuditText.Count(added.Count, "asset")} linked", token);
            return await store.AssetsOfAsync(record, token);
        });
        group.MapPut("/{key}/assets/{assetId}", async (string key, string assetId, LinkedAssetRequest request, ComplianceStore<T> store, CancellationToken token) =>
        {
            var record = await store.ForChangeAsync(key, token);
            var link = record.Assets.Find(l => AuditText.Same(l.AssetId, assetId)) ?? throw AuditProblem.NotFound($"{assetId} isn't linked.");
            link.Status = StatusOf(request.Status) ?? link.Status;
            link.Covered = request.Covered ?? link.Covered;
            await store.SaveAsync(record, $"Linked asset {link.AssetId} updated", token);
            return await store.AssetsOfAsync(record, token);
        });
        group.MapDelete("/{key}/assets/{assetId}", async (string key, string assetId, ComplianceStore<T> store, CancellationToken token) =>
        {
            var record = await store.ForChangeAsync(key, token);
            if (record.Assets.RemoveAll(l => AuditText.Same(l.AssetId, assetId)) == 0) throw AuditProblem.NotFound($"{assetId} isn't linked.");
            await store.SaveAsync(record, $"Asset {assetId} unlinked", token);
            return await store.AssetsOfAsync(record, token);
        });
    }
}
