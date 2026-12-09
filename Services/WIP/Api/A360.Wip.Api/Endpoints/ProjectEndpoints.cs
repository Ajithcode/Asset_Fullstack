using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;

namespace A360.Wip.Api.Endpoints;

public sealed record SaveProjectRequest(
    string? ProjectName, string? Description, string? SiteId, string? SiteName, string? Manager,
    DateTime? StartDate, DateTime? EndDate, string? Status, string? ClientId);

public sealed record ProjectResponse(
    string Id, string ProjectCode, string ProjectName, string? Description, string? SiteId, string? SiteName, string? Manager,
    DateTime? StartDate, DateTime? EndDate, string? Status, DateTime? CreatedAt, string? CreatedBy)
{
    public static ProjectResponse FromEntity(Project x) => new(x.Id, x.ProjectCode, x.ProjectName, x.Description, x.SiteId, x.SiteName,
        x.Manager, x.StartDate, x.EndDate, x.Status, x.CreatedAt, x.CreatedBy);
}

/// <summary>Projects: group jobs and the assets allocated to them.</summary>
public static class ProjectEndpoints
{
    public const string Module = "WIP / Operations";
    public static readonly string[] Statuses = ["Planned", "Active", "On Hold", "Completed", "Cancelled"];

    public static RouteGroupBuilder MapProjectEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/projects").WithTags("Projects");
        group.MapGet("", GetAllAsync).WithName("GetProjects");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetProjectById");
        group.MapPost("", CreateAsync).WithName("CreateProject");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateProject");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteProject");
        return group;
    }

    private static Dictionary<string, string[]> Validate(SaveProjectRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.ProjectName)) errors["ProjectName"] = ["ProjectName is required"];
        if (request.StartDate is { } start && request.EndDate is { } end && end < start) errors["EndDate"] = ["EndDate cannot be before StartDate"];
        if (request.Status is not null && !Statuses.Contains(request.Status.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["Status"] = [$"Status must be one of {string.Join(", ", Statuses)}"];
        }

        return errors;
    }

    private static void Apply(Project project, SaveProjectRequest request)
    {
        project.ProjectName = request.ProjectName!.Trim();
        project.Description = request.Description?.Trim();
        project.SiteId = request.SiteId?.Trim();
        project.SiteName = request.SiteName?.Trim();
        project.Manager = request.Manager?.Trim();
        project.StartDate = request.StartDate;
        project.EndDate = request.EndDate;
        project.Status = Statuses.FirstOrDefault(s => s.Equals(request.Status?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? project.Status ?? "Planned";
    }

    private static async Task<IResult> GetAllAsync(IProjectRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var clientId = currentUser.GetCurrentUser()?.ClientId;
        return Results.Ok((await repository.GetAllAsync(cancellationToken))
            .Where(x => !x.IsDeleted && (string.IsNullOrEmpty(clientId) || x.ClientId is null || x.ClientId == clientId))
            .OrderByDescending(x => x.CreatedAt).Select(ProjectResponse.FromEntity));
    }

    private static async Task<IResult> GetByIdAsync(string id, IProjectRepository repository, CancellationToken cancellationToken) =>
        await LoadAsync(id, repository, cancellationToken) is { } project ? Results.Ok(ProjectResponse.FromEntity(project)) : Results.NotFound();

    private static async Task<IResult> CreateAsync(
        SaveProjectRequest request, IProjectRepository repository, INumberingService numbering, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId is { Length: > 0 } own ? own : request.ClientId;
        var project = new Project
        {
            ProjectCode = await numbering.NextAsync(Module, "Project", new NumberingDefault("wip_project_number", n => $"PRJ-{n:0000}"), clientId, cancellationToken),
            ClientId = clientId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = user?.UserName
        };
        Apply(project, request);
        project = await repository.CreateAsync(project, cancellationToken);
        await eventLogger.LogAsync("Project", project.Id, project.ProjectCode, EventAction.Created, cancellationToken);
        return Results.Created($"/api/projects/{project.Id}", ProjectResponse.FromEntity(project));
    }

    private static async Task<IResult> UpdateAsync(
        string id, SaveProjectRequest request, IProjectRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var project = await LoadAsync(id, repository, cancellationToken);
        if (project is null)
        {
            return Results.NotFound();
        }

        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        Apply(project, request);
        project.UpdatedAt = DateTime.UtcNow;
        project.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        await repository.UpdateAsync(project.Id, project, cancellationToken);
        await eventLogger.LogAsync("Project", project.Id, project.ProjectCode, EventAction.Updated, cancellationToken);
        return Results.Ok(ProjectResponse.FromEntity(project));
    }

    private static async Task<IResult> DeleteAsync(
        string id, IProjectRepository repository, IWipAssetAllocationRepository allocations, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var project = await LoadAsync(id, repository, cancellationToken);
        if (project is null)
        {
            return Results.NotFound();
        }

        if ((await allocations.SearchAsync(new WipAllocationFilter(null, null, project.ProjectCode, WipAllocationStatus.Active, null), cancellationToken)).Count > 0)
        {
            return Results.Conflict(new { message = "Release the project's asset allocations first." });
        }

        project.IsDeleted = true;
        project.UpdatedAt = DateTime.UtcNow;
        await repository.UpdateAsync(project.Id, project, cancellationToken);
        await eventLogger.LogAsync("Project", project.Id, project.ProjectCode, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<Project?> LoadAsync(string id, IProjectRepository repository, CancellationToken cancellationToken) =>
        MongoObjectId.IsValid(id) && await repository.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } project ? project : null;
}
