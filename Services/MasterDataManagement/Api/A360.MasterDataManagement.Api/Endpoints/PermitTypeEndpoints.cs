using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class PermitTypeEndpoints
{
    public static RouteGroupBuilder MapPermitTypeEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/permit-types")
            .WithTags("PermitTypes");

        group.MapGet("", GetPermitTypesAsync)
            .WithName("GetPermitTypes");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new NextComplianceCodeResponse(ComplianceReferences.NextInSeries(
                    await InventoryReferences.CodesAsync(database, PermitTypeRepository.CollectionName, "code", clientId, cancellationToken), "PER-001"))))
            .WithName("GetNextPermitTypeCode");

        // Typed values already in use are offered after the standard ones.
        group.MapGet("/options", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new PermitTypeOptionsResponse(
                    ComplianceChoices.WithInUse(ComplianceChoices.PermitCategories, await MaintenanceReferences.InUseValuesAsync(database, PermitTypeRepository.CollectionName, "category", clientId, cancellationToken)),
                    ComplianceChoices.ApproverRoles, ComplianceChoices.Ppe, [MasterDataStatuses.Active, MasterDataStatuses.Inactive], ComplianceChoices.DefaultPermitValidDays)))
            .WithName("GetPermitTypeOptions");

        group.MapGet("/{id}", GetPermitTypeByIdAsync)
            .WithName("GetPermitTypeById");

        group.MapPost("", CreatePermitTypeAsync)
            .WithName("CreatePermitType");

        group.MapPut("/{id}", UpdatePermitTypeAsync)
            .WithName("UpdatePermitType");

        group.MapPatch("/{id}/status", UpdatePermitTypeStatusAsync)
            .WithName("UpdatePermitTypeStatus");

        group.MapDelete("/{id}", DeletePermitTypeAsync)
            .WithName("DeletePermitType");

        return group;
    }

    private static async Task<IResult> GetPermitTypesAsync(
        string? search,
        string? status,
        string? category,
        string? clientId,
        IPermitTypeRepository repository,
        CancellationToken cancellationToken)
    {
        var permitTypes = await repository.SearchAsync(
            new PermitTypeFilter(search, status, category, clientId),
            cancellationToken);

        return Results.Ok(
            permitTypes.Select(PermitTypeResponse.FromEntity));
    }

    private static async Task<IResult> GetPermitTypeByIdAsync(
        string id,
        IPermitTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid permit type id." });
        }

        var permitType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (permitType is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "PermitType",
            permitType.Id,
            permitType.PermitTypeName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(PermitTypeResponse.FromEntity(permitType));
    }

    private static async Task<IResult> CreatePermitTypeAsync(
        CreatePermitTypeRequest request,
        IPermitTypeRepository repository,
        [AsParameters] ComplianceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var permitType = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            permitType.Code,
            permitType.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A permit type with code '{permitType.Code}' already exists." });
        }

        var complianceError = await ComplianceReferences.ResolvePermitTypeAsync(permitType, lookups, cancellationToken);

        if (complianceError is not null)
        {
            return complianceError;
        }

        permitType = await repository.CreateAsync(
            permitType,
            cancellationToken);

        await eventLogger.LogAsync(
            "PermitType",
            permitType.Id,
            permitType.PermitTypeName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/permit-types/{permitType.Id}",
            PermitTypeResponse.FromEntity(permitType));
    }

    private static async Task<IResult> UpdatePermitTypeAsync(
        string id,
        UpdatePermitTypeRequest request,
        IPermitTypeRepository repository,
        [AsParameters] ComplianceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid permit type id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var permitType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (permitType is null)
        {
            return Results.NotFound();
        }

        var previousName = permitType.PermitTypeName;

        request.ApplyTo(permitType);

        var existing = await repository.GetByCodeAsync(
            permitType.Code,
            permitType.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A permit type with code '{permitType.Code}' already exists." });
        }

        var complianceError = await ComplianceReferences.ResolvePermitTypeAsync(permitType, lookups, cancellationToken);

        if (complianceError is not null)
        {
            return complianceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            permitType,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != permitType.PermitTypeName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, [.. ComplianceReferences.PermitTypeUses], id, permitType.PermitTypeName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "PermitType",
            permitType.Id,
            permitType.PermitTypeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(PermitTypeResponse.FromEntity(permitType));
    }

    private static async Task<IResult> UpdatePermitTypeStatusAsync(
        string id,
        UpdatePermitTypeStatusRequest request,
        IPermitTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid permit type id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var permitType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (permitType is null)
        {
            return Results.NotFound();
        }

        permitType.Status = PeopleContractText.ActiveInactive(request.Status!);
        permitType.UpdatedBy = request.UpdatedBy;
        permitType.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            permitType,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "PermitType",
            permitType.Id,
            permitType.PermitTypeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(PermitTypeResponse.FromEntity(permitType));
    }

    private static async Task<IResult> DeletePermitTypeAsync(
        string id,
        IPermitTypeRepository repository,
        [AsParameters] ComplianceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid permit type id." });
        }

        var permitType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (permitType is null)
        {
            return Results.NotFound();
        }

        // Other compliance records only list it, so it is taken off them.
        await ComplianceReferences.RemoveAsync(lookups.Database, [.. ComplianceReferences.PermitTypeUses], id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "PermitType",
            permitType.Id,
            permitType.PermitTypeName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
