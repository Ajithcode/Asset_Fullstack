using CriticalityEntity = A360.MasterDataManagement.Domain.Entities.Criticality;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class CriticalityEndpoints
{
    public static RouteGroupBuilder MapCriticalityEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/criticalities")
            .WithTags("Criticalities")
            .RequireCriticalityConfigure();

        group.MapGet("", GetCriticalitiesAsync)
            .WithName("GetCriticalities");

        // Literal routes before /{id}
        group.MapGet("/ranges/check", CheckRangesAsync)
            .WithName("CheckCriticalityRanges");

        group.MapPut("/ranges", SaveRangesAsync)
            .WithName("SaveCriticalityRanges");

        group.MapGet("/summary", GetCriticalitySummaryAsync)
            .WithName("GetCriticalitySummary");

        group.MapGet("/{id}", GetCriticalityByIdAsync)
            .WithName("GetCriticalityById");

        group.MapPost("", CreateCriticalityAsync)
            .WithName("CreateCriticality");

        group.MapPut("/{id}", UpdateCriticalityAsync)
            .WithName("UpdateCriticality");

        group.MapPatch("/{id}/status", UpdateCriticalityStatusAsync)
            .WithName("UpdateCriticalityStatus");

        group.MapPost("/{id}/duplicate", DuplicateCriticalityAsync)
            .WithName("DuplicateCriticality");

        group.MapDelete("/{id}", DeleteCriticalityAsync)
            .WithName("DeleteCriticality");

        return group;
    }

    private static async Task<IResult> GetCriticalitiesAsync(
        string? search,
        string? status,
        string? riskLevel,
        string? maintenancePriority,
        bool? defaultCriticality,
        string? clientId,
        ICriticalityRepository repository,
        CancellationToken cancellationToken)
    {
        var criticalities = await repository.SearchAsync(
            new CriticalityFilter(search, status, riskLevel, maintenancePriority, defaultCriticality, clientId),
            cancellationToken);

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);

        return Results.Ok(
            criticalities.Select(x => CriticalityResponse.FromEntity(x, assetCounts)));
    }

    private static async Task<IResult> GetCriticalityByIdAsync(
        string id,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid criticality id." });
        }

        var criticality = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (criticality is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Criticality",
            criticality.Id,
            criticality.CriticalityName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(CriticalityResponse.FromEntity(criticality, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> CreateCriticalityAsync(
        CreateCriticalityRequest request,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var criticality = request.ToEntity();
        criticality.Status = AssetMasterSectionValidation.NormalizeStatus(criticality.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByCodeAsync(
            criticality.Code,
            criticality.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A criticality with code '{criticality.Code}' already exists." });
        }

        var bandError = await CheckScoreBandAsync(criticality, repository, cancellationToken);

        if (bandError is not null)
        {
            return bandError;
        }

        var rangeErrors = await RangeErrorsAsync(repository, criticality, cancellationToken);

        if (rangeErrors.Count > 0)
        {
            return Results.ValidationProblem(rangeErrors);
        }

        criticality = await repository.CreateAsync(
            criticality,
            cancellationToken);

        if (criticality.DefaultCriticality)
        {
            await repository.ClearDefaultAsync(
                criticality.ClientId,
                criticality.Id,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Criticality",
            criticality.Id,
            criticality.CriticalityName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/criticalities/{criticality.Id}",
            CriticalityResponse.FromEntity(criticality, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> UpdateCriticalityAsync(
        string id,
        UpdateCriticalityRequest request,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid criticality id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var criticality = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (criticality is null)
        {
            return Results.NotFound();
        }

        request.ApplyTo(criticality);
        criticality.Status = AssetMasterSectionValidation.NormalizeStatus(criticality.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByCodeAsync(
            criticality.Code,
            criticality.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A criticality with code '{criticality.Code}' already exists." });
        }

        var bandError = await CheckScoreBandAsync(criticality, repository, cancellationToken);

        if (bandError is not null)
        {
            return bandError;
        }

        var rangeErrors = await RangeErrorsAsync(repository, criticality, cancellationToken);

        if (rangeErrors.Count > 0)
        {
            return Results.ValidationProblem(rangeErrors);
        }

        var updated = await repository.UpdateAsync(
            id,
            criticality,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (criticality.DefaultCriticality)
        {
            await repository.ClearDefaultAsync(
                criticality.ClientId,
                id,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Criticality",
            criticality.Id,
            criticality.CriticalityName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(CriticalityResponse.FromEntity(criticality, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> UpdateCriticalityStatusAsync(
        string id,
        UpdateCriticalityStatusRequest request,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid criticality id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var criticality = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (criticality is null)
        {
            return Results.NotFound();
        }

        criticality.Status = AssetMasterSectionValidation.NormalizeStatus(request.Status!);
        criticality.UpdatedBy = request.UpdatedBy;
        criticality.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            criticality,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Criticality",
            criticality.Id,
            criticality.CriticalityName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(CriticalityResponse.FromEntity(criticality, await repository.CountRegisteredAssetsAsync(cancellationToken)));
    }

    private static async Task<IResult> DeleteCriticalityAsync(
        string id,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid criticality id." });
        }

        var criticality = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (criticality is null)
        {
            return Results.NotFound();
        }

        var assets = (await repository.CountRegisteredAssetsAsync(cancellationToken)).GetValueOrDefault(criticality.CriticalityName);
        if (assets > 0)
        {
            return Results.Conflict(
                new { message = $"{assets} registered asset(s) use this criticality. Change them or set it Inactive instead." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Criticality",
            criticality.Id,
            criticality.CriticalityName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    // The cards above the list.
    private static async Task<IResult> GetCriticalitySummaryAsync(
        string? clientId,
        ICriticalityRepository repository,
        CancellationToken cancellationToken)
    {
        var (total, active, defaults) = await repository.CountAsync(clientId, cancellationToken);

        return Results.Ok(new CriticalitySummaryResponse(total, active, total - active, defaults));
    }

    // Copies the criticality with its tabs; the copy is never the default.
    private static async Task<IResult> DuplicateCriticalityAsync(
        string id,
        DuplicateCriticalityRequest? request,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid criticality id." });
        }

        request ??= new DuplicateCriticalityRequest(null, null, null);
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
                new { message = $"A criticality with code '{code}' already exists." });
        }

        var copy = new CriticalityEntity
        {
            CriticalityName = string.IsNullOrWhiteSpace(request.CriticalityName) ? $"Copy of {source.CriticalityName}" : request.CriticalityName.Trim(),
            Code = code,
            Description = source.Description,
            Color = source.Color,
            RiskLevel = source.RiskLevel,
            MaintenancePriority = source.MaintenancePriority,
            RiskImpact = CriticalityRiskImpactDto.FromEntity(source.RiskImpact)?.ToEntity(),
            Maintenance = CriticalityMaintenanceDto.FromEntity(source.Maintenance)?.ToEntity(),
            Settings = CriticalitySettingsDto.FromEntity(source.Settings)?.ToEntity(),
            DefaultCriticality = false,
            ImageUrl = source.ImageUrl,
            Icon = source.Icon,
            ConditionMonitoring = source.ConditionMonitoring,
            RootCauseRequired = source.RootCauseRequired,
            Status = source.Status,
            CreatedBy = request.CreatedBy,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(
            "Criticality",
            copy.Id,
            copy.CriticalityName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/criticalities/{copy.Id}",
            CriticalityResponse.FromEntity(copy));
    }

    /// <summary>
    /// A level's score band (Risk &amp; Impact tab) must not overlap another active level's, so every assessment score
    /// maps to one level. Bands are inclusive at both ends; touching ends (e.g. 0-40 and 40-60) count as overlapping.
    /// </summary>
    private static async Task<IResult?> CheckScoreBandAsync(
        CriticalityEntity criticality,
        ICriticalityRepository repository,
        CancellationToken cancellationToken)
    {
        if (criticality.RiskImpact?.MinScore is not { } min || criticality.RiskImpact.MaxScore is not { } max
            || !string.Equals(criticality.Status, MasterDataStatuses.Active, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var others = await repository.SearchAsync(
            new CriticalityFilter(null, MasterDataStatuses.Active, null, null, null, criticality.ClientId),
            cancellationToken);

        var clash = others.FirstOrDefault(other =>
            other.Id != criticality.Id
            && other.RiskImpact?.MinScore is { } otherMin
            && other.RiskImpact.MaxScore is { } otherMax
            && min <= otherMax && otherMin <= max);

        return clash is null
            ? null
            : Results.Conflict(new
            {
                message = $"Score band {min}-{max} overlaps '{clash.CriticalityName}' ({clash.RiskImpact!.MinScore}-{clash.RiskImpact.MaxScore})."
            });
    }

    // A level (MinScore/MaxScore) may not overlap the other active levels of its client. Gaps are only checked when the
    // whole set is saved (ranges/check and PUT ranges), since a set is built one level at a time.
    private static async Task<Dictionary<string, string[]>> RangeErrorsAsync(
        ICriticalityRepository repository,
        CriticalityEntity level,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();

        if ((level.MinScore is null) != (level.MaxScore is null))
        {
            errors["MinScore"] = ["Enter both the minimum and the maximum score, or neither."];
            return errors;
        }

        if (level.MinScore is null || !CriticalityRanges.IsActive(level))
        {
            return errors;
        }

        var others = (await repository.SearchAsync(new CriticalityFilter(null, null, null, null, null, level.ClientId), cancellationToken))
            .Where(other => other.Id != level.Id);
        var problems = CriticalityRanges.Check(others.Append(level), requireFullCoverage: false);

        if (problems.Count > 0)
        {
            errors["MinScore"] = [.. problems];
        }

        return errors;
    }

    // Do the active level ranges of the client cover 20-100 without overlap or gaps?
    private static async Task<IResult> CheckRangesAsync(
        string? clientId,
        ICriticalityRepository repository,
        CancellationToken cancellationToken)
    {
        var levels = await repository.SearchAsync(new CriticalityFilter(null, null, null, null, null, clientId), cancellationToken);
        var problems = CriticalityRanges.Check(levels, requireFullCoverage: true);

        return Results.Ok(new { valid = problems.Count == 0, problems });
    }

    // Saves the ranges, colours and order of several levels at once; the whole set must cover 20-100 without overlap or gaps.
    private static async Task<IResult> SaveRangesAsync(
        SaveCriticalityRangesRequest request,
        ICriticalityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.Levels is null || request.Levels.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Levels"] = ["Levels are required"] });
        }

        var all = (await repository.SearchAsync(new CriticalityFilter(null, null, null, null, null, request.ClientId), cancellationToken)).ToList();
        var byId = all.ToDictionary(level => level.Id);
        var colorPattern = new System.Text.RegularExpressions.Regex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$");
        var errors = new Dictionary<string, string[]>();

        foreach (var item in request.Levels)
        {
            if (item.Id is null || !byId.TryGetValue(item.Id, out var level))
            {
                errors["Levels"] = [$"Level '{item.Id}' was not found."];
                continue;
            }

            if (item.MinScore is null || item.MaxScore is null)
            {
                errors[level.CriticalityName] = ["Enter the minimum and the maximum score."];
                continue;
            }

            if (!string.IsNullOrWhiteSpace(item.Color) && !colorPattern.IsMatch(item.Color.Trim()))
            {
                errors[level.CriticalityName] = ["Color must be a hex colour such as #C62828"];
                continue;
            }

            level.MinScore = item.MinScore;
            level.MaxScore = item.MaxScore;
            level.DisplayOrder = item.DisplayOrder ?? level.DisplayOrder;
            level.Color = string.IsNullOrWhiteSpace(item.Color) ? level.Color : item.Color.Trim().ToUpperInvariant();
            level.UpdatedBy = request.UpdatedBy;
            level.UpdatedAt = DateTime.UtcNow;
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var problems = CriticalityRanges.Check(all, requireFullCoverage: true);

        if (problems.Count > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ranges"] = [.. problems] });
        }

        foreach (var item in request.Levels)
        {
            var level = byId[item.Id!];
            await repository.UpdateAsync(level.Id, level, cancellationToken);
            await eventLogger.LogAsync("Criticality", level.Id, level.CriticalityName, EventAction.Updated, cancellationToken);
        }

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);

        return Results.Ok(all.Where(level => request.Levels.Any(item => item.Id == level.Id))
            .Select(level => CriticalityResponse.FromEntity(level, assetCounts)));
    }
}

/// <summary>Only users with Assets Approve (AssetCriticality configure) may change the criticality levels; reading needs no extra check.</summary>
public static class CriticalityConfigureFilter
{
    public static RouteGroupBuilder RequireCriticalityConfigure(this RouteGroupBuilder group)
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;

            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
            {
                return await next(context);
            }

            var granted = await http.RequestServices.GetRequiredService<ICriticalityPermissionService>().GetAsync(http.RequestAborted);

            if (granted is null)
            {
                return Results.Json(new { message = "Your permissions could not be checked. Try again in a moment." }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return granted.Contains(AssetCriticalityPermissions.Configure)
                ? await next(context)
                : Results.Json(new { message = "Only users who can approve in Assets may change the criticality levels." }, statusCode: StatusCodes.Status403Forbidden);
        });

        return group;
    }
}
