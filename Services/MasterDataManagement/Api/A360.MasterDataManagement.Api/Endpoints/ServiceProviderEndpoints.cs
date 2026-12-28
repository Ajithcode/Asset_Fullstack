using MongoDB.Driver;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using ServiceProviderEntity = A360.MasterDataManagement.Domain.Entities.ServiceProvider;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ServiceProviderEndpoints
{
    public static RouteGroupBuilder MapServiceProviderEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/service-providers")
            .WithTags("ServiceProviders");

        group.MapGet("", GetServiceProvidersAsync)
            .WithName("GetServiceProviders");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", GetNextServiceProviderCodeAsync)
            .WithName("GetNextServiceProviderCode");

        group.MapGet("/options", GetServiceProviderOptionsAsync)
            .WithName("GetServiceProviderOptions");

        group.MapGet("/{id}", GetServiceProviderByIdAsync)
            .WithName("GetServiceProviderById");

        group.MapPost("", CreateServiceProviderAsync)
            .WithName("CreateServiceProvider");

        group.MapPut("/{id}", UpdateServiceProviderAsync)
            .WithName("UpdateServiceProvider");

        group.MapPatch("/{id}/status", UpdateServiceProviderStatusAsync)
            .WithName("UpdateServiceProviderStatus");

        group.MapDelete("/{id}", DeleteServiceProviderAsync)
            .WithName("DeleteServiceProvider");

        return group;
    }

    private static async Task<IResult> GetServiceProvidersAsync(
        string? search,
        string? status,
        string? country,
        string? serviceType,
        string? clientId,
        IServiceProviderRepository repository,
        CancellationToken cancellationToken)
    {
        var serviceProviders = await repository.SearchAsync(
            new ServiceProviderFilter(search, status, country, serviceType, clientId),
            cancellationToken);

        return Results.Ok(
            serviceProviders.Select(ServiceProviderResponse.FromEntity));
    }

    // The code to pre-fill on a new service provider, e.g. SRV-008 -> SRV-009.
    private static async Task<IResult> GetNextServiceProviderCodeAsync(
        string? clientId,
        IServiceProviderRepository repository,
        CancellationToken cancellationToken)
    {
        var codes = await repository.GetCodesAsync(clientId, cancellationToken);

        return Results.Ok(new NextServiceProviderCodeResponse(PeopleReferences.NextNumber(codes, "SRV-001")));
    }

    // Choices for the service provider form, and the countries / service types in use for the list filters.
    private static async Task<IResult> GetServiceProviderOptionsAsync(
        string? clientId,
        IServiceProviderRepository repository,
        CancellationToken cancellationToken)
    {
        var mainTypes = await repository.GetDistinctInUseAsync("service_type", clientId, cancellationToken);
        var extraTypes = await repository.GetDistinctInUseAsync("capabilities.additional_service_types", clientId, cancellationToken);

        return Results.Ok(new ServiceProviderOptionsResponse(
            ServiceProviderChoices.ServiceTypes,
            ServiceProviderChoices.Availability,
            VendorOptions.PaymentTerms,
            VendorOptions.DocumentTypes,
            VendorOptions.ApprovalStatuses,
            VendorOptions.BadgeColors,
            [MasterDataStatuses.Active, MasterDataStatuses.Inactive],
            await repository.GetDistinctInUseAsync("country", clientId, cancellationToken),
            mainTypes.Concat(extraTypes).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()));
    }

    private static async Task<IResult> GetServiceProviderByIdAsync(
        string id,
        IServiceProviderRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid service provider id." });
        }

        var serviceProvider = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (serviceProvider is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ServiceProvider",
            serviceProvider.Id,
            serviceProvider.ServiceProviderName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(ServiceProviderResponse.FromEntity(serviceProvider));
    }

    private static async Task<IResult> CreateServiceProviderAsync(
        CreateServiceProviderRequest request,
        IServiceProviderRepository repository,
        [AsParameters] ServiceProviderLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var serviceProvider = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            serviceProvider.Code,
            serviceProvider.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A service provider with code '{serviceProvider.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(serviceProvider, lookups, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        serviceProvider = await repository.CreateAsync(
            serviceProvider,
            cancellationToken);

        await eventLogger.LogAsync(
            "ServiceProvider",
            serviceProvider.Id,
            serviceProvider.ServiceProviderName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/service-providers/{serviceProvider.Id}",
            ServiceProviderResponse.FromEntity(serviceProvider));
    }

    private static async Task<IResult> UpdateServiceProviderAsync(
        string id,
        UpdateServiceProviderRequest request,
        IServiceProviderRepository repository,
        [AsParameters] ServiceProviderLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid service provider id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var serviceProvider = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (serviceProvider is null)
        {
            return Results.NotFound();
        }

        request.ApplyTo(serviceProvider);

        var existing = await repository.GetByCodeAsync(
            serviceProvider.Code,
            serviceProvider.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A service provider with code '{serviceProvider.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(serviceProvider, lookups, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            serviceProvider,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ServiceProvider",
            serviceProvider.Id,
            serviceProvider.ServiceProviderName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ServiceProviderResponse.FromEntity(serviceProvider));
    }

    private static async Task<IResult> UpdateServiceProviderStatusAsync(
        string id,
        UpdateServiceProviderStatusRequest request,
        IServiceProviderRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid service provider id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var serviceProvider = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (serviceProvider is null)
        {
            return Results.NotFound();
        }

        serviceProvider.Status = PeopleContractText.ActiveInactive(request.Status!);
        serviceProvider.UpdatedBy = request.UpdatedBy;
        serviceProvider.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            serviceProvider,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ServiceProvider",
            serviceProvider.Id,
            serviceProvider.ServiceProviderName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ServiceProviderResponse.FromEntity(serviceProvider));
    }

    private static async Task<IResult> DeleteServiceProviderAsync(
        string id,
        IServiceProviderRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid service provider id." });
        }

        var serviceProvider = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (serviceProvider is null)
        {
            return Results.NotFound();
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ServiceProvider",
            serviceProvider.Id,
            serviceProvider.ServiceProviderName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Picked skills, asset types, sites and certification types must exist; their names are copied on.</summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        ServiceProviderEntity provider,
        ServiceProviderLookups lookups,
        CancellationToken cancellationToken)
    {
        if (provider.Capabilities is { } capabilities)
        {
            await ScreenLinks.SkillsAsync(lookups.Database, provider.ClientId, capabilities.Skills, cancellationToken);

            var error = await PeopleReferences.ResolveAllAsync(capabilities.Skills, "Skill", lookups.Skills.GetByIdAsync, skill => skill.SkillName, cancellationToken)
                ?? await PeopleReferences.ResolveAllAsync(capabilities.AssetTypes, "Asset type", lookups.AssetTypes.GetByIdAsync, type => type.AssetTypeName, cancellationToken)
                ?? await MasterDataReferenceResolver.ResolveSitesAsync(capabilities.ServiceSites, lookups.Sites, cancellationToken);

            if (error is not null)
            {
                return error;
            }
        }

        return provider.Compliance is { } compliance
            ? await PeopleReferences.ResolveCertificationsAsync(compliance.Certifications, lookups.CertificationTypes, cancellationToken)
            : null;
    }
}

/// <summary>The masters the service provider form picks from.</summary>
public sealed record ServiceProviderLookups(
    ISkillRepository Skills,
    IAssetTypeRepository AssetTypes,
    ISiteRepository Sites,
    ICertificationTypeRepository CertificationTypes,
    IMongoDatabase Database);
