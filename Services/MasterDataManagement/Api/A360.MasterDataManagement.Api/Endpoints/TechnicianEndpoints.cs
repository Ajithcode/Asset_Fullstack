using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;
using TechnicianEntity = A360.MasterDataManagement.Domain.Entities.Technician;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class TechnicianEndpoints
{
    public static RouteGroupBuilder MapTechnicianEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/technicians")
            .WithTags("Technicians");

        group.MapGet("", GetTechniciansAsync)
            .WithName("GetTechnicians");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-id", GetNextTechnicianIdAsync)
            .WithName("GetNextTechnicianId");

        group.MapGet("/options", GetTechnicianOptions)
            .WithName("GetTechnicianOptions");

        group.MapGet("/{id}", GetTechnicianByIdAsync)
            .WithName("GetTechnicianById");

        group.MapPost("", CreateTechnicianAsync)
            .WithName("CreateTechnician");

        group.MapPut("/{id}", UpdateTechnicianAsync)
            .WithName("UpdateTechnician");

        group.MapPatch("/{id}/status", UpdateTechnicianStatusAsync)
            .WithName("UpdateTechnicianStatus");

        group.MapDelete("/{id}", DeleteTechnicianAsync)
            .WithName("DeleteTechnician");

        return group;
    }

    private static async Task<IResult> GetTechniciansAsync(
        string? search,
        string? status,
        string? primarySkill,
        string? assignedTeamId,
        string? skillId,
        string? clientId,
        ITechnicianRepository repository,
        CancellationToken cancellationToken)
    {
        var technicians = await repository.SearchAsync(
            new TechnicianFilter(search, status, primarySkill, assignedTeamId, clientId, skillId),
            cancellationToken);

        return Results.Ok(
            technicians.Select(TechnicianResponse.FromEntity));
    }

    // The technician number to pre-fill on a new technician, e.g. TECH012 -> TECH013.
    private static async Task<IResult> GetNextTechnicianIdAsync(
        string? clientId,
        ITechnicianRepository repository,
        CancellationToken cancellationToken)
    {
        var technicianIds = await repository.GetTechnicianIdsAsync(clientId, cancellationToken);

        return Results.Ok(new NextTechnicianIdResponse(PeopleReferences.NextNumber(technicianIds, "TECH-0001")));
    }

    // Choices for the dropdowns of the technician form.
    private static IResult GetTechnicianOptions()
    {
        return Results.Ok(new TechnicianOptionsResponse(
            TechnicianOptions.Statuses,
            TechnicianOptions.EmploymentTypes,
            PeopleOptions.ProficiencyLevels));
    }

    private static async Task<IResult> GetTechnicianByIdAsync(
        string id,
        ITechnicianRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid technician id." });
        }

        var technician = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (technician is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Technician",
            technician.Id,
            technician.TechnicianName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(TechnicianResponse.FromEntity(technician));
    }

    private static async Task<IResult> CreateTechnicianAsync(
        CreateTechnicianRequest request,
        ITechnicianRepository repository,
        [AsParameters] TechnicianLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var technician = request.ToEntity();

        var existing = await repository.GetByTechnicianIdAsync(
            technician.TechnicianId,
            technician.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A technician with technician id '{technician.TechnicianId}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            technician,
            lookups,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        technician = await repository.CreateAsync(
            technician,
            cancellationToken);

        await eventLogger.LogAsync(
            "Technician",
            technician.Id,
            technician.TechnicianName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/technicians/{technician.Id}",
            TechnicianResponse.FromEntity(technician));
    }

    private static async Task<IResult> UpdateTechnicianAsync(
        string id,
        UpdateTechnicianRequest request,
        ITechnicianRepository repository,
        [AsParameters] TechnicianLookups lookups,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid technician id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var technician = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (technician is null)
        {
            return Results.NotFound();
        }

        var previousName = technician.TechnicianName;

        request.ApplyTo(technician);

        var existing = await repository.GetByTechnicianIdAsync(
            technician.TechnicianId,
            technician.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A technician with technician id '{technician.TechnicianId}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            technician,
            lookups,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            technician,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != technician.TechnicianName)
        {
            await lookups.Teams.UpdateTeamLeaderNameAsync(
                id,
                technician.TechnicianName,
                cancellationToken);

            await PeopleReferenceUsage.RenameInListAsync(database, TeamRepository.CollectionName, "roles.$[].members", null, id, technician.TechnicianName, cancellationToken);
            await PeopleReferenceUsage.RenameInListAsync(database, ShiftRepository.CollectionName, "assignments.technicians", null, id, technician.TechnicianName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "Technician",
            technician.Id,
            technician.TechnicianName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(TechnicianResponse.FromEntity(technician));
    }

    private static async Task<IResult> UpdateTechnicianStatusAsync(
        string id,
        UpdateTechnicianStatusRequest request,
        ITechnicianRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid technician id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var technician = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (technician is null)
        {
            return Results.NotFound();
        }

        technician.Status = PeopleOptions.Match(TechnicianOptions.Statuses, request.Status)!;
        technician.UpdatedBy = request.UpdatedBy;
        technician.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            technician,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Technician",
            technician.Id,
            technician.TechnicianName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(TechnicianResponse.FromEntity(technician));
    }

    private static async Task<IResult> DeleteTechnicianAsync(
        string id,
        ITechnicianRepository repository,
        ITeamRepository teams,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid technician id." });
        }

        var technician = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (technician is null)
        {
            return Results.NotFound();
        }

        if (await teams.AnyWithTeamLeaderAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This technician leads a team. Choose another team leader first." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        // Take the technician off team roles and shift rosters.
        await PeopleReferenceUsage.RemoveFromListAsync(database, TeamRepository.CollectionName, "roles.$[].members", null, id, cancellationToken);
        await PeopleReferenceUsage.RemoveFromListAsync(database, ShiftRepository.CollectionName, "assignments.technicians", null, id, cancellationToken);

        await eventLogger.LogAsync(
            "Technician",
            technician.Id,
            technician.TechnicianName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Checks every picked record exists and copies its current name onto the technician. A primary skill
    /// picked by id takes the skill's name.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        TechnicianEntity technician,
        TechnicianLookups lookups,
        CancellationToken cancellationToken)
    {
        await ScreenLinks.PrimarySkillAsync(lookups.Database, technician, cancellationToken);
        await ScreenLinks.SkillsAsync(lookups.Database, technician.ClientId, technician.Skills.Select(skill => skill.Skill), cancellationToken);
        await ScreenLinks.CertificationsAsync(lookups.Database, technician.ClientId, technician.Certifications, cancellationToken);

        var error = await MasterDataReferenceResolver.ResolveTeamAsync(technician.AssignedTeam, lookups.Teams, cancellationToken);

        if (error is not null)
        {
            return error;
        }

        if (technician.PrimarySkillId is { } primarySkillId)
        {
            var skill = await lookups.Skills.GetByIdAsync(primarySkillId, cancellationToken);

            if (skill is null)
            {
                return Results.BadRequest(
                    new { message = $"Skill '{primarySkillId}' was not found." });
            }

            technician.PrimarySkill = skill.SkillName;
        }

        error = await PeopleReferences.ResolveSkillsAsync(technician.Skills, lookups.Skills, cancellationToken)
            ?? await PeopleReferences.ResolveCertificationsAsync(technician.Certifications, lookups.CertificationTypes, cancellationToken);

        if (error is not null || technician.Employment is not { } employment)
        {
            return error;
        }

        return await MasterDataReferenceResolver.ResolveEmployeeAsync(employment.Employee, lookups.Employees, cancellationToken)
            ?? await MasterDataReferenceResolver.ResolveEmployeeAsync(employment.Supervisor, lookups.Employees, cancellationToken)
            ?? await MasterDataReferenceResolver.ResolveDepartmentAsync(employment.Department, lookups.Departments, cancellationToken)
            ?? await MasterDataReferenceResolver.ResolveSiteAsync(employment.Site, lookups.Sites, cancellationToken)
            ?? await PeopleReferences.ResolveAsync(employment.Location, "Location", lookups.Locations.GetByIdAsync, location => location.LocationName, cancellationToken)
            ?? await PeopleReferences.ResolveAsync(employment.Shift, "Shift", lookups.Shifts.GetByIdAsync, shift => shift.ShiftName, cancellationToken);
    }
}

/// <summary>The masters a technician's form picks from.</summary>
public sealed record TechnicianLookups(
    ITeamRepository Teams,
    ISkillRepository Skills,
    ICertificationTypeRepository CertificationTypes,
    IEmployeeRepository Employees,
    IDepartmentRepository Departments,
    ISiteRepository Sites,
    ILocationRepository Locations,
    IShiftRepository Shifts,
    IMongoDatabase Database);
