using EmployeeEntity = A360.MasterDataManagement.Domain.Entities.Employee;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class EmployeeEndpoints
{
    public static RouteGroupBuilder MapEmployeeEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/employees")
            .WithTags("Employees");

        group.MapGet("", GetEmployeesAsync)
            .WithName("GetEmployees");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-id", GetNextEmployeeIdAsync)
            .WithName("GetNextEmployeeId");

        group.MapGet("/options", GetEmployeeOptions)
            .WithName("GetEmployeeOptions");

        group.MapGet("/{id}", GetEmployeeByIdAsync)
            .WithName("GetEmployeeById");

        group.MapPost("", CreateEmployeeAsync)
            .WithName("CreateEmployee");

        group.MapPut("/{id}", UpdateEmployeeAsync)
            .WithName("UpdateEmployee");

        group.MapPatch("/{id}/status", UpdateEmployeeStatusAsync)
            .WithName("UpdateEmployeeStatus");

        group.MapDelete("/{id}", DeleteEmployeeAsync)
            .WithName("DeleteEmployee");

        return group;
    }

    private static async Task<IResult> GetEmployeesAsync(
        string? search,
        string? status,
        string? departmentId,
        string? designation,
        string? clientId,
        IEmployeeRepository repository,
        CancellationToken cancellationToken)
    {
        var employees = await repository.SearchAsync(
            new EmployeeFilter(search, status, departmentId, designation, clientId),
            cancellationToken);

        return Results.Ok(
            employees.Select(EmployeeResponse.FromEntity));
    }

    // The employee number to pre-fill on a new employee: the highest number in use plus one, in the
    // same style (e.g. EMP024 -> EMP025, EMP-0015 -> EMP-0016). EMP-0001 when there are none yet.
    private static async Task<IResult> GetNextEmployeeIdAsync(
        string? clientId,
        IEmployeeRepository repository,
        CancellationToken cancellationToken)
    {
        var employeeIds = await repository.GetEmployeeIdsAsync(clientId, cancellationToken);

        return Results.Ok(new NextEmployeeIdResponse(PeopleReferences.NextNumber(employeeIds, "EMP-0001")));
    }

    // Choices for the dropdowns of the employee form.
    private static IResult GetEmployeeOptions()
    {
        return Results.Ok(new EmployeeOptionsResponse(
            EmployeeStatuses.All,
            EmployeeOptions.EmploymentTypes,
            PeopleOptions.ProficiencyLevels));
    }

    private static async Task<IResult> GetEmployeeByIdAsync(
        string id,
        IEmployeeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid employee id." });
        }

        var employee = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (employee is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Employee",
            employee.Id,
            employee.EmployeeName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(EmployeeResponse.FromEntity(employee));
    }

    private static async Task<IResult> CreateEmployeeAsync(
        CreateEmployeeRequest request,
        IEmployeeRepository repository,
        [AsParameters] EmployeeLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var employee = request.ToEntity();

        var existing = await repository.GetByEmployeeIdAsync(
            employee.EmployeeId,
            employee.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"An employee with employee id '{employee.EmployeeId}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            employee,
            lookups,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        employee = await repository.CreateAsync(
            employee,
            cancellationToken);

        await eventLogger.LogAsync(
            "Employee",
            employee.Id,
            employee.EmployeeName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/employees/{employee.Id}",
            EmployeeResponse.FromEntity(employee));
    }

    private static async Task<IResult> UpdateEmployeeAsync(
        string id,
        UpdateEmployeeRequest request,
        IEmployeeRepository repository,
        [AsParameters] EmployeeLookups lookups,
        IWarehouseRepository warehouses,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid employee id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var employee = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (employee is null)
        {
            return Results.NotFound();
        }

        var previousName = employee.EmployeeName;

        request.ApplyTo(employee);

        var existing = await repository.GetByEmployeeIdAsync(
            employee.EmployeeId,
            employee.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"An employee with employee id '{employee.EmployeeId}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            employee,
            lookups,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            employee,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != employee.EmployeeName)
        {
            await lookups.Departments.UpdateDepartmentHeadNameAsync(
                id,
                employee.EmployeeName,
                cancellationToken);

            await repository.UpdateReportingManagerNameAsync(
                id,
                employee.EmployeeName,
                cancellationToken);

            await PeopleReferenceUsage.RenameAsync(database, TechnicianRepository.CollectionName, "employment.employee", id, employee.EmployeeName, cancellationToken);
            await PeopleReferenceUsage.RenameAsync(database, TechnicianRepository.CollectionName, "employment.supervisor", id, employee.EmployeeName, cancellationToken);
            await PeopleReferenceUsage.RenameInListAsync(database, ShiftRepository.CollectionName, "assignments.employees", null, id, employee.EmployeeName, cancellationToken);

            await PeopleReferenceUsage.RenameAsync(database, TeamRepository.CollectionName, "team_leader", id, employee.EmployeeName, cancellationToken);
            await PeopleReferenceUsage.RenameInListAsync(database, TeamRepository.CollectionName, "employee_members", null, id, employee.EmployeeName, cancellationToken);
            await PeopleReferenceUsage.RenameAsync(database, StoreRepository.CollectionName, "keeper", id, employee.EmployeeName, cancellationToken);

            await warehouses.UpdateManagerNameAsync(
                id,
                employee.EmployeeName,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Employee",
            employee.Id,
            employee.EmployeeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(EmployeeResponse.FromEntity(employee));
    }

    private static async Task<IResult> UpdateEmployeeStatusAsync(
        string id,
        UpdateEmployeeStatusRequest request,
        IEmployeeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid employee id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var employee = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (employee is null)
        {
            return Results.NotFound();
        }

        employee.Status = EmployeeStatuses.Normalize(request.Status)!;
        employee.UpdatedBy = request.UpdatedBy;
        employee.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            employee,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Employee",
            employee.Id,
            employee.EmployeeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(EmployeeResponse.FromEntity(employee));
    }

    private static async Task<IResult> DeleteEmployeeAsync(
        string id,
        IEmployeeRepository repository,
        IDepartmentRepository departments,
        IWarehouseRepository warehouses,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid employee id." });
        }

        var employee = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (employee is null)
        {
            return Results.NotFound();
        }

        if (await departments.AnyWithDepartmentHeadAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This employee is a department head. Choose another head for that department first." });
        }

        if (await warehouses.AnyWithManagerAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This employee manages a warehouse. Choose another manager for that warehouse first." });
        }

        if (await PeopleReferenceUsage.AnyAsync(database, StoreRepository.CollectionName, "keeper", id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This employee is a store keeper. Choose another keeper for that store first." });
        }

        if (await PeopleReferenceUsage.AnyAsync(database, TeamRepository.CollectionName, "team_leader", id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This employee leads a team. Choose another leader for that team first." });
        }

        if (await repository.AnyWithReportingManagerAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Other employees report to this employee. Choose another reporting manager for them first." });
        }

        if (await PeopleReferenceUsage.AnyAsync(database, TechnicianRepository.CollectionName, "employment.supervisor", id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This employee supervises technicians. Choose another supervisor for them first." });
        }

        if (await PeopleReferenceUsage.AnyAsync(database, TechnicianRepository.CollectionName, "employment.employee", id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "A technician record is linked to this employee. Unlink it first." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await PeopleReferenceUsage.RemoveFromListAsync(database, ShiftRepository.CollectionName, "assignments.employees", null, id, cancellationToken);
        await PeopleReferenceUsage.RemoveFromListAsync(database, TeamRepository.CollectionName, "employee_members", null, id, cancellationToken);

        await eventLogger.LogAsync(
            "Employee",
            employee.Id,
            employee.EmployeeName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Checks every picked record exists and copies its current name onto the employee. A certificate
    /// with an issue date but no expiry date gets one from its certification type's validity.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        EmployeeEntity employee,
        EmployeeLookups lookups,
        CancellationToken cancellationToken)
    {
        await ScreenLinks.SiteAsync(lookups.Database, employee.ClientId, employee.Employment?.Site, cancellationToken);
        await ScreenLinks.SkillsAsync(lookups.Database, employee.ClientId, employee.Skills.Select(skill => skill.Skill), cancellationToken);
        await ScreenLinks.CertificationsAsync(lookups.Database, employee.ClientId, employee.Certifications, cancellationToken);

        if (employee.Department is not null)
        {
            var error = await MasterDataReferenceResolver.ResolveDepartmentsAsync(
                [employee.Department], lookups.Departments, cancellationToken);

            if (error is not null)
            {
                return error;
            }
        }

        if (employee.Employment is { } employment)
        {
            if (employment.ReportingManager?.Id is { } managerId
                && employee.Id is not null
                && managerId == employee.Id)
            {
                return Results.BadRequest(
                    new { message = "An employee cannot be their own reporting manager." });
            }

            var error = await MasterDataReferenceResolver.ResolveEmployeeAsync(employment.ReportingManager, lookups.Employees, cancellationToken)
                ?? await MasterDataReferenceResolver.ResolveSiteAsync(employment.Site, lookups.Sites, cancellationToken)
                ?? await PeopleReferences.ResolveAsync(employment.Location, "Location", lookups.Locations.GetByIdAsync, location => location.LocationName, cancellationToken)
                ?? await PeopleReferences.ResolveAsync(employment.Shift, "Shift", lookups.Shifts.GetByIdAsync, shift => shift.ShiftName, cancellationToken)
                ?? await MasterDataReferenceResolver.ResolveTeamAsync(employment.Team, lookups.Teams, cancellationToken);

            if (error is not null)
            {
                return error;
            }
        }

        var listError = await PeopleReferences.ResolveSkillsAsync(employee.Skills, lookups.Skills, cancellationToken)
            ?? await PeopleReferences.ResolveCertificationsAsync(employee.Certifications, lookups.CertificationTypes, cancellationToken);

        if (listError is not null)
        {
            return listError;
        }

        if (employee.AccessSettings is { } access)
        {
            var error = await MasterDataReferenceResolver.ResolveRoleAsync(access.Role, lookups.Roles, cancellationToken);

            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }
}

/// <summary>The masters an employee's form picks from.</summary>
public sealed record EmployeeLookups(
    IEmployeeRepository Employees,
    IDepartmentRepository Departments,
    ISiteRepository Sites,
    ILocationRepository Locations,
    IShiftRepository Shifts,
    ITeamRepository Teams,
    ISkillRepository Skills,
    ICertificationTypeRepository CertificationTypes,
    IRoleRepository Roles,
    IMongoDatabase Database);
