using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Master Data → Asset → Asset Lifecycle Configuration: the stages an asset passes through and the allowed moves
/// between them. A client without stages gets the seven default stages on first read.
/// </summary>
public static class AssetLifecycleStageEndpoints
{
    private const string EntityType = "AssetLifecycleStage";

    public static RouteGroupBuilder MapAssetLifecycleStageEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/asset-lifecycle-stages")
            .WithTags("AssetLifecycleStages");

        group.MapGet("", GetStagesAsync)
            .WithName("GetAssetLifecycleStages");

        group.MapGet("/summary", GetSummaryAsync)
            .WithName("GetAssetLifecycleSummary");

        group.MapGet("/transition-map", GetTransitionMapAsync)
            .WithName("GetAssetLifecycleTransitionMap");

        group.MapGet("/transition-check", CheckTransitionAsync)
            .WithName("CheckAssetLifecycleTransition");

        group.MapPost("/reset", ResetAsync)
            .WithName("ResetAssetLifecycleStages");

        group.MapGet("/{id}", GetStageByIdAsync)
            .WithName("GetAssetLifecycleStageById");

        group.MapPost("", CreateStageAsync)
            .WithName("CreateAssetLifecycleStage");

        group.MapPut("/{id}", UpdateStageAsync)
            .WithName("UpdateAssetLifecycleStage");

        group.MapDelete("/{id}", DeleteStageAsync)
            .WithName("DeleteAssetLifecycleStage");

        return group;
    }

    private static async Task<IResult> GetStagesAsync(
        string? search,
        string? status,
        string? clientId,
        IAssetLifecycleStageRepository repository,
        CancellationToken cancellationToken)
    {
        var stages = await LoadOrSeedAsync(clientId, repository, cancellationToken);
        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);
        var term = search?.Trim();

        var shown = stages.Where(stage =>
            (string.IsNullOrEmpty(term)
                || stage.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || stage.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (stage.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
            && (string.IsNullOrWhiteSpace(status) || string.Equals(stage.Status, status.Trim(), StringComparison.OrdinalIgnoreCase)));

        return Results.Ok(shown.Select(stage => AssetLifecycleStageResponse.FromEntity(stage, stages, assetCounts)));
    }

    // The cards: Lifecycle Stages, Active, Requiring Approval and Terminal.
    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        IAssetLifecycleStageRepository repository,
        CancellationToken cancellationToken)
    {
        var stages = await LoadOrSeedAsync(clientId, repository, cancellationToken);

        return Results.Ok(new AssetLifecycleSummaryResponse(
            stages.Count,
            stages.Count(IsActive),
            stages.Count(stage => stage.ApprovalRequired),
            stages.Count(stage => stage.IsTerminal)));
    }

    private static async Task<IResult> GetTransitionMapAsync(
        string? clientId,
        IAssetLifecycleStageRepository repository,
        CancellationToken cancellationToken)
    {
        var stages = await LoadOrSeedAsync(clientId, repository, cancellationToken);
        var byCode = stages.ToDictionary(stage => stage.Code);

        return Results.Ok(stages.Select(stage => new LifecycleTransitionMapItem(
            stage.Sequence,
            stage.Code,
            stage.Name,
            stage.Color,
            stage.IsTerminal,
            IsActive(stage),
            stage.NextStages
                .Where(byCode.ContainsKey)
                .Select(code => AssetLifecycleStageResponse.Link(byCode[code]))
                .ToList())));
    }

    // Whether an asset may move from one stage to another (codes or names), and what the move needs.
    private static async Task<IResult> CheckTransitionAsync(
        string? from,
        string? to,
        string? clientId,
        IAssetLifecycleStageRepository repository,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(to))
        {
            return Results.BadRequest(new { message = "Give the stage to move to (to=)." });
        }

        var stages = await LoadOrSeedAsync(clientId, repository, cancellationToken);
        var target = Find(stages, to);

        if (target is null)
        {
            return Results.NotFound(new { message = $"Lifecycle stage '{to}' was not found." });
        }

        LifecycleTransitionCheckResponse Answer(bool allowed, string? reason) => new(
            allowed,
            reason,
            target.ApprovalRequired,
            target.ApproverRoles,
            target.MandatoryFields,
            target.RequiredDocuments);

        if (!IsActive(target))
        {
            return Results.Ok(Answer(false, $"{target.Name} is inactive."));
        }

        // A new asset may start at the first active stage only.
        if (string.IsNullOrWhiteSpace(from))
        {
            var first = stages.Where(IsActive).OrderBy(stage => stage.Sequence).FirstOrDefault();
            return Results.Ok(first?.Id == target.Id
                ? Answer(true, null)
                : Answer(false, $"New assets start at {first?.Name ?? "the first stage"}."));
        }

        var source = Find(stages, from);
        if (source is null)
        {
            return Results.NotFound(new { message = $"Lifecycle stage '{from}' was not found." });
        }

        if (source.Id == target.Id)
        {
            return Results.Ok(Answer(false, $"The asset is already in {target.Name}."));
        }

        if (source.IsTerminal)
        {
            return Results.Ok(Answer(false, $"{source.Name} is a terminal stage; the asset cannot move on."));
        }

        return Results.Ok(source.NextStages.Contains(target.Code)
            ? Answer(true, null)
            : Answer(false, $"{source.Name} cannot move to {target.Name}. Allowed: {string.Join(", ", source.NextStages)}."));
    }

    // Reset to defaults: replaces the client's stages with the seven default stages.
    private static async Task<IResult> ResetAsync(
        ResetAssetLifecycleRequest? request,
        string? clientId,
        IAssetLifecycleStageRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var clientKey = ClientKey(request?.ClientId ?? clientId);
        var stages = AssetLifecycleDefaults.Create(clientKey, request?.UpdatedBy);

        await repository.ReplaceAllAsync(clientKey, stages, cancellationToken);
        await eventLogger.LogAsync(EntityType, clientKey ?? "default", "Asset Lifecycle Configuration", EventAction.Updated, cancellationToken);

        var saved = await repository.GetAllAsync(clientKey, cancellationToken);
        return Results.Ok(saved.Select(stage => AssetLifecycleStageResponse.FromEntity(stage, saved)));
    }

    private static async Task<IResult> GetStageByIdAsync(
        string id,
        IAssetLifecycleStageRepository repository,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(new { message = "Invalid lifecycle stage id." });
        }

        var stage = await repository.GetByIdAsync(id, cancellationToken);
        if (stage is null)
        {
            return Results.NotFound();
        }

        var all = await repository.GetAllAsync(stage.ClientId, cancellationToken);
        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);
        return Results.Ok(AssetLifecycleStageResponse.FromEntity(stage, all, assetCounts));
    }

    private static async Task<IResult> CreateStageAsync(
        SaveAssetLifecycleStageRequest request,
        IAssetLifecycleStageRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var clientKey = ClientKey(request.ClientId);
        var all = await LoadOrSeedAsync(clientKey, repository, cancellationToken);
        var stage = new AssetLifecycleStageDefinition
        {
            ClientId = clientKey,
            CreatedBy = request.UpdatedBy,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
        request.ApplyTo(stage);

        var conflict = CheckAgainstOthers(stage, all);
        if (conflict is not null)
        {
            return conflict;
        }

        stage = await repository.CreateAsync(stage, cancellationToken);
        await eventLogger.LogAsync(EntityType, stage.Id, stage.Name, EventAction.Created, cancellationToken);

        return Results.Created(
            $"/api/master-data/asset-lifecycle-stages/{stage.Id}",
            AssetLifecycleStageResponse.FromEntity(stage, [.. all, stage]));
    }

    private static async Task<IResult> UpdateStageAsync(
        string id,
        SaveAssetLifecycleStageRequest request,
        IAssetLifecycleStageRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(new { message = "Invalid lifecycle stage id." });
        }

        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var stage = await repository.GetByIdAsync(id, cancellationToken);
        if (stage is null)
        {
            return Results.NotFound();
        }

        var oldCode = stage.Code;
        var oldName = stage.Name;
        request.ApplyTo(stage);
        stage.UpdatedBy = request.UpdatedBy;
        stage.UpdatedAt = DateTime.UtcNow;

        var all = await repository.GetAllAsync(stage.ClientId, cancellationToken);
        var conflict = CheckAgainstOthers(stage, all);
        if (conflict is not null)
        {
            return conflict;
        }

        // A stage registered assets are in cannot be renamed: they keep the stage by name.
        if (!string.Equals(oldName, stage.Name, StringComparison.OrdinalIgnoreCase))
        {
            var assets = (await repository.CountRegisteredAssetsAsync(cancellationToken)).GetValueOrDefault(oldName);
            if (assets > 0)
            {
                return Results.Conflict(new { message = $"{assets} registered asset(s) are in {oldName}; it cannot be renamed." });
            }
        }

        // Making a stage terminal ends it: other stages may still move into it, but it moves nowhere.
        await repository.UpdateAsync(stage.Id!, stage, cancellationToken);

        if (oldCode != stage.Code)
        {
            await repository.ReplaceNextStageCodeAsync(stage.ClientId, oldCode, stage.Code, cancellationToken);
        }

        await eventLogger.LogAsync(EntityType, stage.Id, stage.Name, EventAction.Updated, cancellationToken);

        var saved = await repository.GetAllAsync(stage.ClientId, cancellationToken);
        return Results.Ok(AssetLifecycleStageResponse.FromEntity(saved.First(candidate => candidate.Id == stage.Id), saved));
    }

    private static async Task<IResult> DeleteStageAsync(
        string id,
        IAssetLifecycleStageRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(new { message = "Invalid lifecycle stage id." });
        }

        var stage = await repository.GetByIdAsync(id, cancellationToken);
        if (stage is null)
        {
            return Results.NotFound();
        }

        var assets = (await repository.CountRegisteredAssetsAsync(cancellationToken)).GetValueOrDefault(stage.Name);
        if (assets > 0)
        {
            return Results.Conflict(new { message = $"{assets} registered asset(s) are in {stage.Name}. Move them or set the stage Inactive instead." });
        }

        var all = await repository.GetAllAsync(stage.ClientId, cancellationToken);
        var stranded = all
            .Where(other => other.Id != stage.Id && !other.IsTerminal && other.NextStages.Count == 1 && other.NextStages[0] == stage.Code)
            .Select(other => other.Name)
            .ToList();

        if (stranded.Count > 0)
        {
            return Results.Conflict(new
            {
                message = $"{string.Join(", ", stranded)} can only move to {stage.Name}. Give them another next stage first."
            });
        }

        var deleted = await repository.DeleteAsync(id, cancellationToken);
        if (!deleted)
        {
            return Results.NotFound();
        }

        await repository.ReplaceNextStageCodeAsync(stage.ClientId, stage.Code, null, cancellationToken);
        await eventLogger.LogAsync(EntityType, stage.Id, stage.Name, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Code, name and sequence are unique among the client's stages, and next stages must exist.</summary>
    private static IResult? CheckAgainstOthers(AssetLifecycleStageDefinition stage, IReadOnlyCollection<AssetLifecycleStageDefinition> all)
    {
        var others = all.Where(other => other.Id != stage.Id).ToList();

        if (others.Any(other => other.Code == stage.Code))
        {
            return Results.Conflict(new { message = $"A lifecycle stage with code '{stage.Code}' already exists." });
        }

        if (others.Any(other => string.Equals(other.Name, stage.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Conflict(new { message = $"A lifecycle stage named '{stage.Name}' already exists." });
        }

        if (others.FirstOrDefault(other => other.Sequence == stage.Sequence) is { } sameSequence)
        {
            return Results.Conflict(new { message = $"Sequence {stage.Sequence} is already used by {sameSequence.Name}." });
        }

        var unknown = stage.NextStages.Where(code => others.All(other => other.Code != code)).ToList();
        if (unknown.Count > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["NextStages"] = [$"Unknown lifecycle stage(s): {string.Join(", ", unknown)}"]
            });
        }

        return null;
    }

    private static async Task<IReadOnlyList<AssetLifecycleStageDefinition>> LoadOrSeedAsync(
        string? clientId,
        IAssetLifecycleStageRepository repository,
        CancellationToken cancellationToken)
    {
        var clientKey = ClientKey(clientId);
        var stages = await repository.GetAllAsync(clientKey, cancellationToken);
        if (stages.Count > 0)
        {
            return stages;
        }

        await repository.ReplaceAllAsync(clientKey, AssetLifecycleDefaults.Create(clientKey, null), cancellationToken);
        return await repository.GetAllAsync(clientKey, cancellationToken);
    }

    private static AssetLifecycleStageDefinition? Find(IEnumerable<AssetLifecycleStageDefinition> stages, string value)
    {
        var code = LifecycleStageCodes.Normalize(value);
        return stages.FirstOrDefault(stage => stage.Code == code)
            ?? stages.FirstOrDefault(stage => string.Equals(stage.Name, value.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsActive(AssetLifecycleStageDefinition stage) =>
        string.Equals(stage.Status, MasterDataStatuses.Active, StringComparison.OrdinalIgnoreCase);

    private static string? ClientKey(string? clientId) => string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
}
