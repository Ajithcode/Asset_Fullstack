using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class CertificationTypeEndpoints
{
    public static RouteGroupBuilder MapCertificationTypeEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/certification-types")
            .WithTags("CertificationTypes");

        group.MapGet("", GetCertificationTypesAsync)
            .WithName("GetCertificationTypes");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new NextCertificationTypeCodeResponse(ComplianceReferences.NextInSeries(
                    await InventoryReferences.CodesAsync(database, CertificationTypeRepository.CollectionName, "code", clientId, cancellationToken), "CERT-001"))))
            .WithName("GetNextCertificationTypeCode");

        // Categories: the standard list plus any typed ones already in use.
        group.MapGet("/options", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
            {
                var inUse = await MaintenanceReferences.InUseValuesAsync(database, CertificationTypeRepository.CollectionName, "category", clientId, cancellationToken);
                var categories = CertificationTypeChoices.Categories
                    .Concat(inUse.Where(value => PeopleOptions.Match(CertificationTypeChoices.Categories, value) is null))
                    .ToList();

                return Results.Ok(new CertificationTypeOptionsResponse(
                    categories, CertificationApplicability.All, CertificationTypeChoices.VerificationMethods, CertificationTypeChoices.NotifyRoles,
                    [MasterDataStatuses.Active, MasterDataStatuses.Inactive],
                    CertificationTypeChoices.DefaultValidityMonths, CertificationTypeChoices.DefaultRenewalReminderDays));
            })
            .WithName("GetCertificationTypeOptions");

        group.MapGet("/{id}", GetCertificationTypeByIdAsync)
            .WithName("GetCertificationTypeById");

        group.MapPost("", CreateCertificationTypeAsync)
            .WithName("CreateCertificationType");

        group.MapPut("/{id}", UpdateCertificationTypeAsync)
            .WithName("UpdateCertificationType");

        group.MapPatch("/{id}/status", UpdateCertificationTypeStatusAsync)
            .WithName("UpdateCertificationTypeStatus");

        group.MapDelete("/{id}", DeleteCertificationTypeAsync)
            .WithName("DeleteCertificationType");

        return group;
    }

    private static async Task<IResult> GetCertificationTypesAsync(
        string? search,
        string? status,
        string? category,
        string? applicableTo,
        string? clientId,
        ICertificationTypeRepository repository,
        CancellationToken cancellationToken)
    {
        var certificationTypes = await repository.SearchAsync(
            new CertificationTypeFilter(search, status, category, applicableTo, clientId),
            cancellationToken);

        return Results.Ok(
            certificationTypes.Select(certificationType => CertificationTypeResponse.FromEntity(certificationType)));
    }

    private static async Task<IResult> GetCertificationTypeByIdAsync(
        string id,
        ICertificationTypeRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid certification type id." });
        }

        var certificationType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (certificationType is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "CertificationType",
            certificationType.Id,
            certificationType.CertificationTypeName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(CertificationTypeResponse.FromEntity(certificationType, await CertificationTypeReferences.HolderCountAsync(database, id, cancellationToken)));
    }

    private static async Task<IResult> CreateCertificationTypeAsync(
        CreateCertificationTypeRequest request,
        ICertificationTypeRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var certificationType = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            certificationType.Code,
            certificationType.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A certification type with code '{certificationType.Code}' already exists." });
        }

        var checkError = await CertificationTypeReferences.CheckAsync(certificationType, null, repository, database, cancellationToken);

        if (checkError is not null)
        {
            return checkError;
        }

        certificationType = await repository.CreateAsync(
            certificationType,
            cancellationToken);

        await eventLogger.LogAsync(
            "CertificationType",
            certificationType.Id,
            certificationType.CertificationTypeName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/certification-types/{certificationType.Id}",
            CertificationTypeResponse.FromEntity(certificationType));
    }

    private static async Task<IResult> UpdateCertificationTypeAsync(
        string id,
        UpdateCertificationTypeRequest request,
        ICertificationTypeRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid certification type id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var certificationType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (certificationType is null)
        {
            return Results.NotFound();
        }

        var previousName = certificationType.CertificationTypeName;
        var previousApplicableTo = certificationType.ApplicableTo.ToList();

        request.ApplyTo(certificationType);

        var checkError = await CertificationTypeReferences.CheckAsync(certificationType, previousApplicableTo, repository, database, cancellationToken);

        if (checkError is not null)
        {
            return checkError;
        }

        var existing = await repository.GetByCodeAsync(
            certificationType.Code,
            certificationType.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A certification type with code '{certificationType.Code}' already exists." });
        }

        var updated = await repository.UpdateAsync(
            id,
            certificationType,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != certificationType.CertificationTypeName)
        {
            await InventoryReferences.RenameAsync(database,
                [.. CertificationTypeReferences.AllHolders, .. CertificationTypeReferences.SkillUses, CertificationTypeReferences.PrerequisiteUse, .. ComplianceReferences.CertificationTypeUses],
                id, certificationType.CertificationTypeName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "CertificationType",
            certificationType.Id,
            certificationType.CertificationTypeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(CertificationTypeResponse.FromEntity(certificationType));
    }

    private static async Task<IResult> UpdateCertificationTypeStatusAsync(
        string id,
        UpdateCertificationTypeStatusRequest request,
        ICertificationTypeRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid certification type id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var certificationType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (certificationType is null)
        {
            return Results.NotFound();
        }

        certificationType.Status = PeopleContractText.ActiveInactive(request.Status!);
        certificationType.UpdatedBy = request.UpdatedBy;
        certificationType.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            certificationType,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "CertificationType",
            certificationType.Id,
            certificationType.CertificationTypeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(CertificationTypeResponse.FromEntity(certificationType));
    }

    private static async Task<IResult> DeleteCertificationTypeAsync(
        string id,
        ICertificationTypeRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid certification type id." });
        }

        var certificationType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (certificationType is null)
        {
            return Results.NotFound();
        }

        if (await InventoryReferences.InUseAsync(database, CertificationTypeReferences.AllHolders, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Employees, technicians or service providers hold certificates of this type. Remove them first, or set the type to Inactive." });
        }

        if (await InventoryReferences.InUseAsync(database, CertificationTypeReferences.SkillUses, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Skills require this certification. Change them first, or set the type to Inactive." });
        }

        // Other types only list it as a prerequisite, so it is taken off them.
        await InventoryReferences.RemoveFromListAsync(database, CertificationTypeReferences.PrerequisiteUse, id, cancellationToken);
        await ComplianceReferences.RemoveAsync(database, ComplianceReferences.CertificationTypeUses, id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "CertificationType",
            certificationType.Id,
            certificationType.CertificationTypeName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
