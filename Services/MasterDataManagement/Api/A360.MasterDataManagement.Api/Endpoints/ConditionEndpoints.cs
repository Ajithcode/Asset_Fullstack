using ConditionEntity = A360.MasterDataManagement.Domain.Entities.Condition;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ConditionEndpoints
{
    public static RouteGroupBuilder MapConditionEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/conditions")
            .WithTags("Conditions");

        group.MapGet("", GetConditionsAsync)
            .WithName("GetConditions");

        group.MapGet("/summary", GetConditionSummaryAsync)
            .WithName("GetConditionSummary");

        group.MapGet("/{id}", GetConditionByIdAsync)
            .WithName("GetConditionById");

        group.MapPost("", CreateConditionAsync)
            .WithName("CreateCondition");

        group.MapPut("/{id}", UpdateConditionAsync)
            .WithName("UpdateCondition");

        group.MapPatch("/{id}/status", UpdateConditionStatusAsync)
            .WithName("UpdateConditionStatus");

        group.MapPost("/{id}/duplicate", DuplicateConditionAsync)
            .WithName("DuplicateCondition");

        group.MapDelete("/{id}", DeleteConditionAsync)
            .WithName("DeleteCondition");

        return group;
    }

    private static async Task<IResult> GetConditionsAsync(
        string? search,
        string? status,
        string? type,
        bool? defaultCondition,
        string? clientId,
        IConditionRepository repository,
        CancellationToken cancellationToken)
    {
        var conditions = await repository.SearchAsync(
            new ConditionFilter(search, status, type, defaultCondition, clientId),
            cancellationToken);

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);

        return Results.Ok(
            conditions.Select(x => ConditionResponse.FromEntity(x, assetCounts)));
    }

    private static async Task<IResult> GetConditionByIdAsync(
        string id,
        IConditionRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid condition id." });
        }

        var condition = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (condition is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Condition",
            condition.Id,
            condition.ConditionName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(ConditionResponse.FromEntity(condition, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> CreateConditionAsync(
        CreateConditionRequest request,
        IConditionRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var condition = request.ToEntity();
        condition.Status = AssetMasterSectionValidation.NormalizeStatus(condition.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByCodeAsync(
            condition.Code,
            condition.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A condition with code '{condition.Code}' already exists." });
        }

        condition = await repository.CreateAsync(
            condition,
            cancellationToken);

        if (condition.DefaultCondition)
        {
            await repository.ClearDefaultAsync(
                condition.ClientId,
                condition.Id,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Condition",
            condition.Id,
            condition.ConditionName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/conditions/{condition.Id}",
            ConditionResponse.FromEntity(condition, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> UpdateConditionAsync(
        string id,
        UpdateConditionRequest request,
        IConditionRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid condition id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var condition = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (condition is null)
        {
            return Results.NotFound();
        }

        request.ApplyTo(condition);
        condition.Status = AssetMasterSectionValidation.NormalizeStatus(condition.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByCodeAsync(
            condition.Code,
            condition.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A condition with code '{condition.Code}' already exists." });
        }

        var updated = await repository.UpdateAsync(
            id,
            condition,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (condition.DefaultCondition)
        {
            await repository.ClearDefaultAsync(
                condition.ClientId,
                id,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Condition",
            condition.Id,
            condition.ConditionName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ConditionResponse.FromEntity(condition, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> UpdateConditionStatusAsync(
        string id,
        UpdateConditionStatusRequest request,
        IConditionRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid condition id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var condition = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (condition is null)
        {
            return Results.NotFound();
        }

        condition.Status = AssetMasterSectionValidation.NormalizeStatus(request.Status!);
        condition.UpdatedBy = request.UpdatedBy;
        condition.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            condition,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Condition",
            condition.Id,
            condition.ConditionName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ConditionResponse.FromEntity(condition, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> DeleteConditionAsync(
        string id,
        IConditionRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid condition id." });
        }

        var condition = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (condition is null)
        {
            return Results.NotFound();
        }

        var assets = (await repository.CountRegisteredAssetsAsync(cancellationToken)).GetValueOrDefault(condition.ConditionName);
        if (assets > 0)
        {
            return Results.Conflict(
                new { message = $"{assets} registered asset(s) use this condition. Change them or set it Inactive instead." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Condition",
            condition.Id,
            condition.ConditionName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    // The cards above the list.
    private static async Task<IResult> GetConditionSummaryAsync(
        string? clientId,
        IConditionRepository repository,
        CancellationToken cancellationToken)
    {
        var (total, active, defaults) = await repository.CountAsync(clientId, cancellationToken);
        var conditionNames = (await repository.SearchAsync(new ConditionFilter(null, null, null, null, clientId), cancellationToken))
            .Select(x => x.ConditionName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inUse = (await repository.CountRegisteredAssetsAsync(cancellationToken)).Count(pair => pair.Value > 0
            && conditionNames.Contains(pair.Key));

        return Results.Ok(new ConditionSummaryResponse(total, active, total - active, inUse, defaults));
    }

    // Copies the condition with its tabs; the copy is never the default.
    private static async Task<IResult> DuplicateConditionAsync(
        string id,
        DuplicateConditionRequest? request,
        IConditionRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid condition id." });
        }

        request ??= new DuplicateConditionRequest(null, null, null);
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var source = await repository.GetByIdAsync(id, cancellationToken);

        if (source is null)
        {
            return Results.NotFound();
        }

        var code = request.Code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            code = $"{source.Code}-COPY";
            for (var n = 2; await repository.GetByCodeAsync(code, source.ClientId, cancellationToken) is not null; n++)
            {
                code = $"{source.Code}-COPY{n}";
            }
        }
        else if (await repository.GetByCodeAsync(code, source.ClientId, cancellationToken) is not null)
        {
            return Results.Conflict(
                new { message = $"A condition with code '{code}' already exists." });
        }

        var copy = new ConditionEntity
        {
            ConditionName = string.IsNullOrWhiteSpace(request.ConditionName) ? $"Copy of {source.ConditionName}" : request.ConditionName.Trim(),
            Code = code,
            Description = source.Description,
            Type = source.Type,
            Color = source.Color,
            HealthScore = source.HealthScore,
            Visual = ConditionVisualDto.FromEntity(source.Visual)?.ToEntity(),
            UsageRules = ConditionUsageRulesDto.FromEntity(source.UsageRules)?.ToEntity(),
            Settings = ConditionSettingsDto.FromEntity(source.Settings)?.ToEntity(),
            DefaultCondition = false,
            ImageUrl = source.ImageUrl,
            Icon = source.Icon,
            Characteristics = source.Characteristics,
            CanMoveFrom = [.. source.CanMoveFrom],
            CanMoveTo = [.. source.CanMoveTo],
            TriggerCriteria = source.TriggerCriteria,
            AutoUpdate = source.AutoUpdate,
            NotifyOwner = source.NotifyOwner,
            Status = source.Status,
            CreatedBy = request.CreatedBy,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(
            "Condition",
            copy.Id,
            copy.ConditionName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/conditions/{copy.Id}",
            ConditionResponse.FromEntity(copy));
    }
}
