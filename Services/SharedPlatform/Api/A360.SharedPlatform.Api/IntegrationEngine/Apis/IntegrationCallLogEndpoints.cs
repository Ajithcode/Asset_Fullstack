using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.Apis;

/// <summary>APIs › Call log: every call out to systems and in from them, with timings and short excerpts; figures per system.</summary>
public static class IntegrationCallLogEndpoints
{
    public static void MapIntegrationCallLogEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/call-logs").WithTags("Integration Engine · APIs");
        group.MapGet("", SearchAsync).WithName("GetIntegrationCallLogs");
        group.MapGet("/options", () => Results.Ok(new { Directions = IntegrationDirections.All, Triggers = IntegrationTriggers.All })).WithName("GetIntegrationCallLogOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetIntegrationCallSummary");
        group.MapGet("/{id}", GetAsync).WithName("GetIntegrationCallLog");
    }

    private static Task<IResult> SearchAsync(
        string? direction, string? system, string? api, string? trigger, string? reference, bool? success, DateTime? from, DateTime? to, int? limit, HttpContext context,
        IntegrationCallLogRepository logs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await logs.SearchAsync(new IntegrationCallLogQuery(caller.ClientId, direction, system, api, trigger, reference, success,
                from?.ToUniversalTime(), to?.ToUniversalTime(), limit ?? 200), cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IntegrationCallLogRepository logs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await logs.GetAsync(id, caller.ClientId, cancellationToken) is { } log ? Results.Ok(log) : Results.NotFound(), A360Actions.View);

    /// <summary>Calls, failures and average time per system over the last <c>hours</c> (default 24).</summary>
    private static Task<IResult> SummaryAsync(
        int? hours, HttpContext context, IntegrationCallLogRepository logs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var since = DateTime.UtcNow.AddHours(-Math.Clamp(hours ?? 24, 1, 24 * 90));
            return Results.Ok(new { Since = since, Systems = await logs.FiguresAsync(caller.ClientId, since, cancellationToken) });
        }, A360Actions.View);
}
