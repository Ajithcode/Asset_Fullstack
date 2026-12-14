using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Exceptions;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Movement &amp; Custody Exceptions: raised from other modules' signals (exit gates, geofences, tracking, audits, the
/// exception scan) or by people, then worked Detected → Investigating → Assigned → Corrective Action → Resolved →
/// Closed, or Dismissed. The rules are in <see cref="MovementCustodyExceptionService"/>.
/// </summary>
public static class MovementCustodyExceptionEndpoints
{
    public static RouteGroupBuilder MapMovementCustodyExceptionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/movement-custody-exceptions")
            .WithTags("MovementCustodyExceptions");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IMovementCustodyExceptionRepository, MovementCustodyException>());

        group.MapGet("", ListAsync).WithName("GetMovementCustodyExceptions");
        group.MapGet("/options", (string? clientId, MovementCustodyExceptionService service, CancellationToken ct) => service.OptionsAsync(clientId, ct))
            .WithName("GetMovementCustodyExceptionOptions");
        group.MapGet("/summary", (string? siteId, string? clientId, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.SummaryAsync(siteId, clientId, ct)).WithName("GetMovementCustodyExceptionSummary");
        group.MapGet("/triggers", (string? siteId, string? severity, string? clientId, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.TriggersAsync(siteId, severity, clientId, ct)).WithName("GetMovementCustodyExceptionTriggers");
        group.MapPost("/scan", (MovementCustodyExceptionService service, CancellationToken ct) => service.ScanAsync(ct))
            .WithName("ScanMovementCustodyExceptions");
        group.MapGet("/{id}", (string id, MovementCustodyExceptionService service, CancellationToken ct) => service.GetAsync(id, ct))
            .WithName("GetMovementCustodyExceptionById");
        group.MapPost("", (CreateExceptionRequest request, MovementCustodyExceptionService service, CancellationToken ct) => service.CreateAsync(request, ct))
            .WithName("CreateMovementCustodyException");
        group.MapPut("/{id}", (string id, UpdateExceptionRequest request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct)).WithName("UpdateMovementCustodyException");
        group.MapDelete("/{id}", (string id, MovementCustodyExceptionService service, CancellationToken ct) => service.DeleteAsync(id, ct))
            .WithName("DeleteMovementCustodyException");

        group.MapPost("/{id}/investigate", (string id, ExceptionDecisionRequest? request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.InvestigateAsync(id, request, ct)).WithName("InvestigateMovementCustodyException");
        // Earlier name of /investigate.
        group.MapPost("/{id}/acknowledge", (string id, ExceptionDecisionRequest? request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.InvestigateAsync(id, request, ct)).WithName("AcknowledgeMovementCustodyException");
        group.MapPost("/{id}/assign", (string id, AssignExceptionRequest request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.AssignAsync(id, request, ct)).WithName("AssignMovementCustodyException");
        group.MapPost("/{id}/corrective-action", (string id, CorrectiveActionRequest request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.CorrectiveActionAsync(id, request, ct)).WithName("CorrectMovementCustodyException");
        group.MapPost("/{id}/resolve", (string id, ExceptionDecisionRequest? request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.ResolveAsync(id, request, ct)).WithName("ResolveMovementCustodyException");
        group.MapPost("/{id}/close", (string id, ExceptionDecisionRequest? request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.CloseAsync(id, request, ct)).WithName("CloseMovementCustodyException");
        group.MapPost("/{id}/dismiss", (string id, ExceptionDecisionRequest? request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.DismissAsync(id, request, ct)).WithName("DismissMovementCustodyException");
        group.MapPost("/{id}/reopen", (string id, ExceptionDecisionRequest? request, MovementCustodyExceptionService service, CancellationToken ct) =>
            service.ReopenAsync(id, request, ct)).WithName("ReopenMovementCustodyException");
        return group;
    }

    /// <param name="status">"open" / "All Open" (default), a stage (several joined by ","), "finished" or "all".</param>
    /// <param name="type">An exception type (chip); several joined by ",".</param>
    private static Task<IResult> ListAsync(
        string? status, string? type, string? severity, string? siteId, string? assetId, string? search, int? limit, string? clientId,
        MovementCustodyExceptionService service, CancellationToken cancellationToken) =>
        service.ListAsync(new MovementCustodyExceptionFilter(status, type, assetId, clientId, severity, siteId, search, limit ?? 1000), cancellationToken);
}
