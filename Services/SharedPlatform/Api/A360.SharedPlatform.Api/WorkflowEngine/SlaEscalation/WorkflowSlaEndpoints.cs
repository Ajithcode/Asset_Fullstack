using System.Text.Json;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

/// <summary>SLA &amp; Escalation: how open workflow tasks stand against their SLA, and which are at risk or overdue.</summary>
public static class WorkflowSlaEndpoints
{
    public static RouteGroupBuilder MapWorkflowSlaEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/sla").WithTags("Workflow Engine · SLA & Escalation");
        group.MapGet("/summary", SummaryAsync).WithName("GetWorkflowSlaSummary");
        group.MapGet("/tasks", TasksAsync).WithName("GetWorkflowSlaTasks");
        return group;
    }

    /// <param name="from">Start of the window for the on-time rate (default 30 days ago).</param>
    private static Task<IResult> SummaryAsync(
        DateTime? from, DateTime? to, string? definitionCode, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var end = (to ?? DateTime.UtcNow).ToUniversalTime();
            var start = (from ?? end.AddDays(-30)).ToUniversalTime();
            var counts = await tasks.CountSlaAsync(caller.ClientId, definitionCode, start, end, cancellationToken);
            return Results.Ok(new
            {
                From = start,
                To = end,
                counts.Open,
                counts.OnTrack,
                counts.AtRisk,
                counts.Breached,
                WithoutSla = counts.NoSla,
                counts.CompletedWithSla,
                counts.CompletedOnTime,
                OnTimePercent = counts.CompletedWithSla == 0 ? (double?)null : Math.Round(100.0 * counts.CompletedOnTime / counts.CompletedWithSla, 1)
            });
        }, A360Actions.View);

    /// <param name="state">AtRisk or Breached (default: both).</param>
    private static Task<IResult> TasksAsync(
        string? state, string? definitionCode, int? limit, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var states = string.IsNullOrWhiteSpace(state) ? [WorkflowSlaStates.Breached, WorkflowSlaStates.AtRisk] : new[] { state };
            var found = new List<WorkflowTask>();
            foreach (var s in states)
            {
                found.AddRange(await tasks.SearchAsync(new WorkflowTaskQuery(
                    caller.ClientId, WorkflowTaskStatus.Open, SlaState: s, DefinitionCode: definitionCode, Limit: limit ?? 200), cancellationToken));
            }

            return Results.Ok(found.OrderBy(t => t.DueAt).Select(t => WorkflowTaskResponse.From(t, caller.Actor)));
        }, A360Actions.View);
}
