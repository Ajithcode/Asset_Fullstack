using System.Security.Claims;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.MyTasks;
using A360.Security;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>
/// Dashboard › My Tasks / Approvals, always of the signed-in person. One call returns every widget; the View All lists are
/// separate. Lives under /api/dashboards so the gateway's existing dashboard route forwards it.
/// </summary>
public static class MyTasksEndpoints
{
    private static readonly string[] States = [MyTasksService.Overdue, MyTasksService.InProgress, MyTasksService.Open];

    public static RouteGroupBuilder MapMyTasksEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/dashboards/my-tasks-approvals").WithTags("My Tasks / Approvals Dashboard");

        group.MapGet("", GetAsync)
            .WithName("GetMyTasksDashboard")
            .WithSummary("Every widget of My Tasks / Approvals for the signed-in person.")
            .Produces<MyTasksResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized);

        group.MapGet("/filters", GetFiltersAsync)
            .WithName("GetMyTasksDashboardFilters")
            .WithSummary("The options of the Organization, Site and period dropdowns.")
            .Produces<MyTasksFiltersResponse>();

        group.MapGet("/tasks", GetTasksAsync)
            .WithName("GetMyTasksDashboardTasks")
            .WithSummary("My Tasks, View All and the module tabs: module is a name from byModule; state = Overdue, In Progress or Open.")
            .Produces<DashboardPage<MyTaskRow>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized);

        group.MapGet("/approvals", GetApprovalsAsync)
            .WithName("GetMyTasksDashboardApprovals")
            .WithSummary("My Approvals, View All. Approve or reject with the calls in each row's decision.")
            .Produces<DashboardPage<MyApprovalRow>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized);

        return group;
    }

    private static async Task<IResult> GetFiltersAsync(MyTasksService service, ICurrentUserAccessor user, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetFiltersAsync(user.GetCurrentUser()?.ClientId, cancellationToken));

    private static async Task<IResult> GetAsync(
        [AsParameters] MyTasksQuery query, MyTasksService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (CallerOf(user, principal) is not { } caller) return Results.Unauthorized();
        if (query.Validate() is { } invalid) return Results.ValidationProblem(invalid);

        var (dashboard, errors) = await service.GetAsync(caller, query, cancellationToken);
        return errors is not null ? Results.ValidationProblem(errors) : Results.Ok(dashboard);
    }

    private static async Task<IResult> GetTasksAsync(
        [AsParameters] MyTasksQuery query, MyTasksService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken,
        string? module = null, string? state = null, int page = 1, int pageSize = 20)
    {
        var wanted = AssetOverviewQuery.Clean(state);
        return wanted is not null && !States.Contains(wanted, StringComparer.OrdinalIgnoreCase)
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["state"] = [$"state must be one of: {string.Join(", ", States)}."] })
            : await ListAsync(query, user, principal, page, pageSize, caller => service.GetTasksAsync(caller, query, AssetOverviewQuery.Clean(module), wanted, cancellationToken));
    }

    private static Task<IResult> GetApprovalsAsync(
        [AsParameters] MyTasksQuery query, MyTasksService service, ICurrentUserAccessor user, ClaimsPrincipal principal, CancellationToken cancellationToken,
        int page = 1, int pageSize = 20) =>
        ListAsync(query, user, principal, page, pageSize, caller => service.GetApprovalsAsync(caller, query, cancellationToken));

    private static async Task<IResult> ListAsync<T>(
        MyTasksQuery query, ICurrentUserAccessor user, ClaimsPrincipal principal, int page, int pageSize,
        Func<MyTasksCaller, Task<(List<T>? Rows, Dictionary<string, string[]>? Errors)>> load)
    {
        if (CallerOf(user, principal) is not { } caller) return Results.Unauthorized();
        if (query.Validate() is { } invalid) return Results.ValidationProblem(invalid);

        return await DashboardLists.PageAsync(query.Filter(DateTime.UtcNow), "all", ["all"], page, pageSize, _ => load(caller));
    }

    private static MyTasksCaller? CallerOf(ICurrentUserAccessor accessor, ClaimsPrincipal principal) =>
        accessor.GetCurrentUser() is { } user
            ? new MyTasksCaller(
                user.ClientId, user.Id, user.UserId, user.UserName, principal.FindFirst(A360ClaimTypes.Email)?.Value,
                principal.FindAll(A360ClaimTypes.Role).Select(c => c.Value).ToList())
            : null;
}
