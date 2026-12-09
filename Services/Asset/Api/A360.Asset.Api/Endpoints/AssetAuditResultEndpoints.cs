using A360.Asset.Domain.Entities;
using A360.Asset.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.Asset.Api.Endpoints;

/// <param name="AssetId">The asset's registration id or tag (or the scanned tag).</param>
/// <param name="Result">Found, Missing, Misplaced or Damaged.</param>
public sealed record AssetAuditResultInput(
    string? AssetId, string? Result, string? VerifiedLocation, string? VerifiedLocationId, string? ScannedTag,
    string? VerificationMethod, string? Condition, string? Remarks, string? PhotoUrl, DateTime? VerifiedAt);

public sealed record RecordAssetAuditResultsRequest(List<AssetAuditResultInput>? Results);

public sealed record AssetAuditResultResponse(
    string Id, string AssetRegistrationId, string? AssetTag, string? AssetName, string Result, string? ExpectedLocation,
    string? VerifiedLocation, string? VerifiedLocationId, string? ScannedTag, string? VerificationMethod, string? Condition,
    string? Remarks, string? PhotoUrl, string? VerifiedBy, DateTime VerifiedAt)
{
    public static AssetAuditResultResponse FromEntity(AssetAuditResult r) => new(
        r.Id, r.AssetRegistrationId, r.AssetTag, r.AssetName, r.Result, r.ExpectedLocation, r.VerifiedLocation, r.VerifiedLocationId,
        r.ScannedTag, r.VerificationMethod, r.Condition, r.Remarks, r.PhotoUrl, r.VerifiedBy, r.VerifiedAt);
}

/// <param name="Pending">Assets in the audit with no result yet.</param>
public sealed record AssetAuditResultsSummary(
    int Total, int Found, int Missing, int Misplaced, int Damaged, int Pending, IReadOnlyList<AssetAuditResultResponse> Results);

/// <summary>
/// Per-asset audit results: what the auditor found for each asset (single scan or a batch). Recording a result starts a
/// scheduled audit; the audit's discrepancy count follows the results.
/// </summary>
public static class AssetAuditResultEndpoints
{
    private const int MaxBatch = 500;
    private const int MaxText = 500;

    public static RouteGroupBuilder MapAssetAuditResultEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-audits").WithTags("Asset Audit");
        group.MapGet("/result-options", () => Results.Ok(new { Results = AssetAuditResultTypes.All })).WithName("GetAssetAuditResultOptions");
        group.MapGet("/{id}/results", GetAsync).WithName("GetAssetAuditResults");
        group.MapPost("/{id}/results", RecordAsync).WithName("RecordAssetAuditResults");
        return group;
    }

    private static async Task<AssetAudit?> LoadAsync(string id, IAssetAuditRepository audits, CancellationToken cancellationToken) =>
        MongoObjectId.IsValid(id) && await audits.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } audit ? audit : null;

    private static async Task<IResult> GetAsync(
        string id, IAssetAuditRepository audits, IAssetAuditResultRepository results, CancellationToken cancellationToken)
    {
        var audit = await LoadAsync(id, audits, cancellationToken);
        if (audit is null)
        {
            return Results.NotFound(new { message = "Audit not found." });
        }

        var recorded = await results.GetByAuditAsync(audit.Id, cancellationToken);
        int Count(string result) => recorded.Count(r => r.Result == result);
        var done = recorded.Select(r => r.AssetRegistrationId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Results.Ok(new AssetAuditResultsSummary(
            audit.Assets.Count, Count(AssetAuditResultTypes.Found), Count(AssetAuditResultTypes.Missing), Count(AssetAuditResultTypes.Misplaced),
            Count(AssetAuditResultTypes.Damaged), audit.Assets.Count(a => !done.Contains(a.AssetRegistrationId)),
            recorded.Select(AssetAuditResultResponse.FromEntity).ToList()));
    }

    private static async Task<IResult> RecordAsync(
        string id, RecordAssetAuditResultsRequest? request, IAssetAuditRepository audits, IAssetAuditResultRepository results,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var audit = await LoadAsync(id, audits, cancellationToken);
        if (audit is null)
        {
            return Results.NotFound(new { message = "Audit not found." });
        }

        if (audit.Status is not (AssetAuditRepository.ScheduledStatus or AssetAuditRepository.InProgressStatus))
        {
            return Results.Conflict(new { message = $"Results can be recorded only while the audit is scheduled or in progress; {audit.AuditReference} is {audit.Status}." });
        }

        var inputs = request?.Results ?? [];
        var errors = new Dictionary<string, string[]>();
        if (inputs.Count is 0 or > MaxBatch)
        {
            errors["Results"] = [$"Send 1 to {MaxBatch} results"];
            return Results.ValidationProblem(errors);
        }

        var now = DateTime.UtcNow;
        var matched = new List<(AssetAuditResultInput Input, AssetAuditAsset Asset, string Result)>();
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var problems = new List<string>();
            var reference = input?.AssetId?.Trim();
            var asset = string.IsNullOrEmpty(reference) ? null : audit.Assets.FirstOrDefault(a =>
                string.Equals(a.AssetRegistrationId, reference, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.AssetTag, reference, StringComparison.OrdinalIgnoreCase));
            if (asset is null) problems.Add(string.IsNullOrEmpty(reference) ? "Say which asset" : $"{reference} is not in this audit");
            var result = AssetAuditResultTypes.All.FirstOrDefault(r => r.Equals(input?.Result?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (result is null) problems.Add($"Result must be one of {string.Join(", ", AssetAuditResultTypes.All)}");
            if (result is AssetAuditResultTypes.Misplaced && string.IsNullOrWhiteSpace(input?.VerifiedLocation))
                problems.Add("Say where a misplaced asset was found");
            if (input?.VerifiedAt > now.AddMinutes(5)) problems.Add("VerifiedAt cannot be in the future");
            if (new[] { input?.Remarks, input?.Condition, input?.VerifiedLocation }.Any(text => text?.Trim().Length > MaxText))
                problems.Add($"Text fields are at most {MaxText} characters");
            if (problems.Count > 0)
            {
                errors[$"Results[{i}]"] = [.. problems];
            }
            else
            {
                matched.Add((input!, asset!, result!));
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser()?.UserName;
        var saved = new List<AssetAuditResult>();
        foreach (var (input, asset, result) in matched)
        {
            var found = result != AssetAuditResultTypes.Missing;
            saved.Add(await results.RecordAsync(new AssetAuditResult
            {
                AuditId = audit.Id,
                AuditReference = audit.AuditReference,
                AssetRegistrationId = asset.AssetRegistrationId,
                AssetTag = asset.AssetTag,
                AssetName = asset.AssetName,
                Result = result,
                ExpectedLocation = asset.Location,
                VerifiedLocation = found ? Clean(input.VerifiedLocation) ?? asset.Location : null,
                VerifiedLocationId = found ? Clean(input.VerifiedLocationId) : null,
                ScannedTag = Clean(input.ScannedTag),
                VerificationMethod = Clean(input.VerificationMethod) ?? "Manual",
                Condition = Clean(input.Condition),
                Remarks = Clean(input.Remarks),
                PhotoUrl = Clean(input.PhotoUrl),
                VerifiedBy = user,
                VerifiedAt = Utc(input.VerifiedAt) ?? now,
                RecordedAt = now,
                ClientId = audit.ClientId,
                Status = "Active",
                CreatedAt = now,
                CreatedBy = user,
                UpdatedAt = now,
                UpdatedBy = user
            }, cancellationToken));
        }

        if (audit.Status == AssetAuditRepository.ScheduledStatus)
        {
            audit.Status = AssetAuditRepository.InProgressStatus;
            audit.StartedAt ??= now;
        }

        audit.DiscrepancyCount = await results.CountDiscrepanciesAsync(audit.Id, cancellationToken);
        audit.UpdatedAt = now;
        audit.UpdatedBy = user;
        await audits.UpdateAsync(audit.Id, audit, cancellationToken);

        var summary = string.Join(", ", saved.GroupBy(r => r.Result).Select(g => $"{g.Count()} {g.Key}"));
        await eventLogger.LogAsync("AssetAudit", audit.Id, $"{audit.AuditReference}: results recorded ({summary})", EventAction.Updated, cancellationToken);
        return Results.Ok(saved.Select(AssetAuditResultResponse.FromEntity));
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DateTime? Utc(DateTime? value) =>
        value is { } at ? DateTime.SpecifyKind(at, at.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : at.Kind).ToUniversalTime() : null;
}
