using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class PrioritySeverityEndpoints
{
    public static RouteGroupBuilder MapPrioritySeverityEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/priority-severities")
            .WithTags("PrioritySeverities");

        group.MapGet("", GetPrioritySeveritiesAsync)
            .WithName("GetPrioritySeverities");

        // Registered before "/{id}" so these words are not read as record ids.
        // ?type=Priority gives PR-001 style codes, ?type=Severity SV-001.
        group.MapGet("/next-code", async (string? type, string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
            {
                var kind = PrioritySeverityTypes.Normalize(type) ?? PrioritySeverityTypes.Priority;
                var codes = await MaintenanceReferences.CodesAsync(database, PrioritySeverityRepository.CollectionName, clientId, kind, cancellationToken);
                return Results.Ok(new NextPrioritySeverityCodeResponse(PeopleReferences.NextNumber(codes, PrioritySeverityTypes.FirstCode(kind))));
            })
            .WithName("GetNextPrioritySeverityCode");

        group.MapGet("/options", () => Results.Ok(new PrioritySeverityOptionsResponse(
                PrioritySeverityTypes.All,
                MaintenanceChoices.LevelColors,
                MaintenanceChoices.UsageAreas,
                MaintenanceChoices.EscalationTargets,
                [MasterDataStatuses.Active, MasterDataStatuses.Inactive])))
            .WithName("GetPrioritySeverityOptions");

        group.MapGet("/{id}", GetPrioritySeverityByIdAsync)
            .WithName("GetPrioritySeverityById");

        group.MapPost("", CreatePrioritySeverityAsync)
            .WithName("CreatePrioritySeverity");

        group.MapPut("/{id}", UpdatePrioritySeverityAsync)
            .WithName("UpdatePrioritySeverity");

        group.MapPatch("/{id}/status", UpdatePrioritySeverityStatusAsync)
            .WithName("UpdatePrioritySeverityStatus");

        group.MapDelete("/{id}", DeletePrioritySeverityAsync)
            .WithName("DeletePrioritySeverity");

        return group;
    }

    private static async Task<IResult> GetPrioritySeveritiesAsync(
        string? search,
        string? status,
        string? type,
        string? clientId,
        IPrioritySeverityRepository repository,
        CancellationToken cancellationToken)
    {
        var prioritySeverities = await repository.SearchAsync(
            new PrioritySeverityFilter(search, status, type, clientId),
            cancellationToken);

        return Results.Ok(
            prioritySeverities.Select(PrioritySeverityResponse.FromEntity));
    }

    private static async Task<IResult> GetPrioritySeverityByIdAsync(
        string id,
        IPrioritySeverityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid priority/severity id." });
        }

        var prioritySeverity = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (prioritySeverity is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "PrioritySeverity",
            prioritySeverity.Id,
            prioritySeverity.Name,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(PrioritySeverityResponse.FromEntity(prioritySeverity));
    }

    private static async Task<IResult> CreatePrioritySeverityAsync(
        CreatePrioritySeverityRequest request,
        IPrioritySeverityRepository repository,
        [AsParameters] MaintenanceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var prioritySeverity = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            prioritySeverity.Code,
            prioritySeverity.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A priority/severity with code '{prioritySeverity.Code}' already exists." });
        }

        var referenceError = await MaintenanceLookups.CheckTypeChangeAsync(prioritySeverity, lookups, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        prioritySeverity = await repository.CreateAsync(
            prioritySeverity,
            cancellationToken);

        await eventLogger.LogAsync(
            "PrioritySeverity",
            prioritySeverity.Id,
            prioritySeverity.Name,
            EventAction.Created,
            cancellationToken);

        if (prioritySeverity.Rules?.IsDefault == true)
        {
            await MaintenanceReferences.ClearOtherDefaultsAsync(lookups.Database, PrioritySeverityRepository.CollectionName, "rules.is_default", prioritySeverity.Id, prioritySeverity.ClientId, prioritySeverity.Type, cancellationToken);
        }

        return Results.Created(
            $"/api/master-data/priority-severities/{prioritySeverity.Id}",
            PrioritySeverityResponse.FromEntity(prioritySeverity));
    }

    private static async Task<IResult> UpdatePrioritySeverityAsync(
        string id,
        UpdatePrioritySeverityRequest request,
        IPrioritySeverityRepository repository,
        [AsParameters] MaintenanceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid priority/severity id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var prioritySeverity = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (prioritySeverity is null)
        {
            return Results.NotFound();
        }

        var previousName = prioritySeverity.Name;

        request.ApplyTo(prioritySeverity);

        var existing = await repository.GetByCodeAsync(
            prioritySeverity.Code,
            prioritySeverity.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A priority/severity with code '{prioritySeverity.Code}' already exists." });
        }

        var referenceError = await MaintenanceLookups.CheckTypeChangeAsync(prioritySeverity, lookups, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            prioritySeverity,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (prioritySeverity.Rules?.IsDefault == true)
        {
            await MaintenanceReferences.ClearOtherDefaultsAsync(lookups.Database, PrioritySeverityRepository.CollectionName, "rules.is_default", prioritySeverity.Id, prioritySeverity.ClientId, prioritySeverity.Type, cancellationToken);
        }

        if (previousName != prioritySeverity.Name)
        {
            await MaintenanceReferences.RenameAsync(lookups.Database, MaintenanceReferences.PriorityUses, id, prioritySeverity.Name, cancellationToken);
        }

        await eventLogger.LogAsync(
            "PrioritySeverity",
            prioritySeverity.Id,
            prioritySeverity.Name,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(PrioritySeverityResponse.FromEntity(prioritySeverity));
    }

    private static async Task<IResult> UpdatePrioritySeverityStatusAsync(
        string id,
        UpdatePrioritySeverityStatusRequest request,
        IPrioritySeverityRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid priority/severity id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var prioritySeverity = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (prioritySeverity is null)
        {
            return Results.NotFound();
        }

        prioritySeverity.Status = PeopleContractText.ActiveInactive(request.Status!);
        prioritySeverity.UpdatedBy = request.UpdatedBy;
        prioritySeverity.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            prioritySeverity,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "PrioritySeverity",
            prioritySeverity.Id,
            prioritySeverity.Name,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(PrioritySeverityResponse.FromEntity(prioritySeverity));
    }

    private static async Task<IResult> DeletePrioritySeverityAsync(
        string id,
        IPrioritySeverityRepository repository,
        [AsParameters] MaintenanceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid priority/severity id." });
        }

        var prioritySeverity = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (prioritySeverity is null)
        {
            return Results.NotFound();
        }

        if (await MaintenanceReferences.InUseAsync(lookups.Database, MaintenanceReferences.PriorityUses, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This level is the default priority of maintenance types, work types or failure codes. Change them first, or set it to Inactive." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "PrioritySeverity",
            prioritySeverity.Id,
            prioritySeverity.Name,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
