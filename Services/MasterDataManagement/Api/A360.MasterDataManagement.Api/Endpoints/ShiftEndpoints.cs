using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;
using ShiftEntity = A360.MasterDataManagement.Domain.Entities.Shift;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ShiftEndpoints
{
    public static RouteGroupBuilder MapShiftEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/shifts")
            .WithTags("Shifts");

        group.MapGet("", GetShiftsAsync)
            .WithName("GetShifts");

        // Registered before "/{id}" so the word is not read as a record id.
        group.MapGet("/options", GetShiftOptions)
            .WithName("GetShiftOptions");

        group.MapGet("/{id}", GetShiftByIdAsync)
            .WithName("GetShiftById");

        group.MapPost("", CreateShiftAsync)
            .WithName("CreateShift");

        group.MapPut("/{id}", UpdateShiftAsync)
            .WithName("UpdateShift");

        group.MapPatch("/{id}/status", UpdateShiftStatusAsync)
            .WithName("UpdateShiftStatus");

        group.MapDelete("/{id}", DeleteShiftAsync)
            .WithName("DeleteShift");

        return group;
    }

    private static async Task<IResult> GetShiftsAsync(
        string? search,
        string? status,
        string? shiftTime,
        string? workingDay,
        string? shiftType,
        string? clientId,
        IShiftRepository repository,
        CancellationToken cancellationToken)
    {
        // Days are stored as full names, so "mon" or "monday" is turned into "Monday" first.
        string? day = null;

        if (!string.IsNullOrWhiteSpace(workingDay))
        {
            if (!ShiftTimes.TryParseDay(workingDay, out var parsed))
            {
                return Results.BadRequest(
                    new { message = $"Unknown working day '{workingDay}'." });
            }

            day = parsed.ToString();
        }

        var shifts = await repository.SearchAsync(
            new ShiftFilter(search, status, shiftTime, day, clientId, PeopleOptions.Match(ShiftOptions.ShiftTypes, shiftType) ?? shiftType),
            cancellationToken);

        return Results.Ok(
            shifts.Select(ShiftResponse.FromEntity));
    }

    // Choices for the shift form: types, the colour swatches and the week.
    private static IResult GetShiftOptions()
    {
        return Results.Ok(new ShiftOptionsResponse(
            ShiftOptions.ShiftTypes,
            ShiftOptions.Colors,
            ShiftTimes.NormalizeDays(Enum.GetNames<DayOfWeek>()).ToArray(),
            [MasterDataStatuses.Active, MasterDataStatuses.Inactive]));
    }

    private static async Task<IResult> GetShiftByIdAsync(
        string id,
        IShiftRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid shift id." });
        }

        var shift = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (shift is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Shift",
            shift.Id,
            shift.ShiftName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(ShiftResponse.FromEntity(shift));
    }

    private static async Task<IResult> CreateShiftAsync(
        CreateShiftRequest request,
        IShiftRepository repository,
        [AsParameters] ShiftAssignmentLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var shift = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            shift.Code,
            shift.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A shift with code '{shift.Code}' already exists." });
        }

        var referenceError = await ResolveAssignmentsAsync(shift, lookups, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        shift = await repository.CreateAsync(
            shift,
            cancellationToken);

        if (shift.Settings?.IsDefault == true)
        {
            await repository.ClearDefaultAsync(shift.ClientId, shift.Id, cancellationToken);
        }

        await eventLogger.LogAsync(
            "Shift",
            shift.Id,
            shift.ShiftName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/shifts/{shift.Id}",
            ShiftResponse.FromEntity(shift));
    }

    private static async Task<IResult> UpdateShiftAsync(
        string id,
        UpdateShiftRequest request,
        IShiftRepository repository,
        [AsParameters] ShiftAssignmentLookups lookups,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid shift id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var shift = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (shift is null)
        {
            return Results.NotFound();
        }

        var previousName = shift.ShiftName;

        request.ApplyTo(shift);

        var existing = await repository.GetByCodeAsync(
            shift.Code,
            shift.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A shift with code '{shift.Code}' already exists." });
        }

        var referenceError = await ResolveAssignmentsAsync(shift, lookups, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            shift,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (shift.Settings?.IsDefault == true)
        {
            await repository.ClearDefaultAsync(shift.ClientId, id, cancellationToken);
        }

        if (previousName != shift.ShiftName)
        {
            foreach (var (collection, path) in ShiftReferencePaths)
            {
                await PeopleReferenceUsage.RenameAsync(database, collection, path, id, shift.ShiftName, cancellationToken);
            }
        }

        await eventLogger.LogAsync(
            "Shift",
            shift.Id,
            shift.ShiftName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ShiftResponse.FromEntity(shift));
    }

    private static async Task<IResult> UpdateShiftStatusAsync(
        string id,
        UpdateShiftStatusRequest request,
        IShiftRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid shift id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var shift = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (shift is null)
        {
            return Results.NotFound();
        }

        shift.Status = PeopleContractText.ActiveInactive(request.Status!);
        shift.UpdatedBy = request.UpdatedBy;
        shift.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            shift,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Shift",
            shift.Id,
            shift.ShiftName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ShiftResponse.FromEntity(shift));
    }

    private static async Task<IResult> DeleteShiftAsync(
        string id,
        IShiftRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid shift id." });
        }

        var shift = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (shift is null)
        {
            return Results.NotFound();
        }

        foreach (var (collection, path) in ShiftReferencePaths)
        {
            if (await PeopleReferenceUsage.AnyAsync(database, collection, path, id, cancellationToken))
            {
                var who = collection == EmployeeRepository.CollectionName ? "Employees"
                    : collection == TechnicianRepository.CollectionName ? "Technicians"
                    : "Teams";

                return Results.Conflict(
                    new { message = $"{who} still work this shift. Move them to another shift first, or set the shift to Inactive." });
            }
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Shift",
            shift.Id,
            shift.ShiftName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    // Where people and teams point at their shift.
    private static readonly (string Collection, string Path)[] ShiftReferencePaths =
    [
        (EmployeeRepository.CollectionName, "employment.shift"),
        (TechnicianRepository.CollectionName, "employment.shift"),
        (TeamRepository.CollectionName, "settings.shift")
    ];

    /// <summary>Every assigned site, team, technician and employee must exist; their current names are copied on.</summary>
    private static async Task<IResult?> ResolveAssignmentsAsync(
        ShiftEntity shift,
        ShiftAssignmentLookups lookups,
        CancellationToken cancellationToken)
    {
        if (shift.Assignments is not { } assignments)
        {
            return null;
        }

        return await MasterDataReferenceResolver.ResolveSitesAsync(assignments.Sites, lookups.Sites, cancellationToken)
            ?? await PeopleReferences.ResolveAllAsync(assignments.Teams, "Team", lookups.Teams.GetByIdAsync, team => team.TeamName, cancellationToken)
            ?? await PeopleReferences.ResolveAllAsync(assignments.Technicians, "Technician", lookups.Technicians.GetByIdAsync, technician => technician.TechnicianName, cancellationToken)
            ?? await PeopleReferences.ResolveAllAsync(assignments.Employees, "Employee", lookups.Employees.GetByIdAsync, employee => employee.EmployeeName, cancellationToken);
    }
}

/// <summary>The masters the shift form's Assignments tab picks from.</summary>
public sealed record ShiftAssignmentLookups(
    ISiteRepository Sites,
    ITeamRepository Teams,
    ITechnicianRepository Technicians,
    IEmployeeRepository Employees);
