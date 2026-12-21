using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class StandardEndpoints
{
    public static RouteGroupBuilder MapStandardEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/standards")
            .WithTags("Standards");

        group.MapGet("", GetStandardsAsync)
            .WithName("GetStandards");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new NextComplianceCodeResponse(ComplianceReferences.NextInSeries(
                    await InventoryReferences.CodesAsync(database, StandardRepository.CollectionName, "code", clientId, cancellationToken), "STD-001"))))
            .WithName("GetNextStandardCode");

        // Typed values already in use are offered after the standard ones.
        group.MapGet("/options", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new StandardOptionsResponse(
                    ComplianceChoices.WithInUse(ComplianceChoices.StandardOrganizations, await MaintenanceReferences.InUseValuesAsync(database, StandardRepository.CollectionName, "organization", clientId, cancellationToken)),
                    ComplianceChoices.WithInUse(ComplianceChoices.StandardCategories, await MaintenanceReferences.InUseValuesAsync(database, StandardRepository.CollectionName, "category", clientId, cancellationToken)),
                    [MasterDataStatuses.Active, MasterDataStatuses.Inactive])))
            .WithName("GetStandardOptions");

        group.MapGet("/{id}", GetStandardByIdAsync)
            .WithName("GetStandardById");

        group.MapPost("", CreateStandardAsync)
            .WithName("CreateStandard");

        group.MapPut("/{id}", UpdateStandardAsync)
            .WithName("UpdateStandard");

        group.MapPatch("/{id}/status", UpdateStandardStatusAsync)
            .WithName("UpdateStandardStatus");

        group.MapDelete("/{id}", DeleteStandardAsync)
            .WithName("DeleteStandard");

        return group;
    }

    private static async Task<IResult> GetStandardsAsync(
        string? search,
        string? status,
        string? organization,
        string? category,
        string? clientId,
        IStandardRepository repository,
        CancellationToken cancellationToken)
    {
        var standards = await repository.SearchAsync(
            new StandardFilter(search, status, organization, category, clientId),
            cancellationToken);

        return Results.Ok(
            standards.Select(StandardResponse.FromEntity));
    }

    private static async Task<IResult> GetStandardByIdAsync(
        string id,
        IStandardRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid standard id." });
        }

        var standard = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (standard is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Standard",
            standard.Id,
            standard.StandardName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(StandardResponse.FromEntity(standard));
    }

    private static async Task<IResult> CreateStandardAsync(
        CreateStandardRequest request,
        IStandardRepository repository,
        [AsParameters] ComplianceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var standard = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            standard.Code,
            standard.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A standard with code '{standard.Code}' already exists." });
        }

        var complianceError = await ComplianceReferences.ResolveStandardAsync(standard, lookups, cancellationToken);

        if (complianceError is not null)
        {
            return complianceError;
        }

        standard = await repository.CreateAsync(
            standard,
            cancellationToken);

        await eventLogger.LogAsync(
            "Standard",
            standard.Id,
            standard.StandardName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/standards/{standard.Id}",
            StandardResponse.FromEntity(standard));
    }

    private static async Task<IResult> UpdateStandardAsync(
        string id,
        UpdateStandardRequest request,
        IStandardRepository repository,
        [AsParameters] ComplianceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid standard id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var standard = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (standard is null)
        {
            return Results.NotFound();
        }

        var previousName = standard.StandardName;

        request.ApplyTo(standard);

        var existing = await repository.GetByCodeAsync(
            standard.Code,
            standard.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A standard with code '{standard.Code}' already exists." });
        }

        var complianceError = await ComplianceReferences.ResolveStandardAsync(standard, lookups, cancellationToken);

        if (complianceError is not null)
        {
            return complianceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            standard,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != standard.StandardName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, [.. ComplianceReferences.StandardUses, ComplianceReferences.SupersedesUse], id, standard.StandardName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "Standard",
            standard.Id,
            standard.StandardName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(StandardResponse.FromEntity(standard));
    }

    private static async Task<IResult> UpdateStandardStatusAsync(
        string id,
        UpdateStandardStatusRequest request,
        IStandardRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid standard id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var standard = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (standard is null)
        {
            return Results.NotFound();
        }

        standard.Status = PeopleContractText.ActiveInactive(request.Status!);
        standard.UpdatedBy = request.UpdatedBy;
        standard.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            standard,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Standard",
            standard.Id,
            standard.StandardName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(StandardResponse.FromEntity(standard));
    }

    private static async Task<IResult> DeleteStandardAsync(
        string id,
        IStandardRepository repository,
        [AsParameters] ComplianceLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid standard id." });
        }

        var standard = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (standard is null)
        {
            return Results.NotFound();
        }

        // Other compliance records only list it, so it is taken off them.
        await ComplianceReferences.RemoveAsync(lookups.Database, [.. ComplianceReferences.StandardUses, ComplianceReferences.SupersedesUse], id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Standard",
            standard.Id,
            standard.StandardName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
