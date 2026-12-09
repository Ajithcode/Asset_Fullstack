using A360.Domain.Entities;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

public sealed record MovementCustodyExceptionResponse(
    string Id,
    string ExceptionNumber,
    string ExceptionType,
    string Severity,
    string Status,
    string AssetId,
    string? AssetCode,
    string? AssetName,
    string Title,
    string? Details,
    string SourceModule,
    string? SourceReference,
    string? Location,
    DateTime DetectedAt,
    DateTime LastDetectedAt,
    int Occurrences,
    string? RelatedMovementId,
    string? AcknowledgedBy,
    DateTime? AcknowledgedAt,
    string? ResolvedBy,
    DateTime? ResolvedAt,
    string? Resolution)
{
    public static MovementCustodyExceptionResponse FromEntity(MovementCustodyException e) => new(
        e.Id, e.ExceptionNumber, e.ExceptionType, e.Severity, e.Status ?? MovementCustodyExceptionStatus.Open, e.AssetId, e.AssetCode,
        e.AssetName, e.Title, e.Details, e.SourceModule, e.SourceReference, e.Location, e.DetectedAt, e.LastDetectedAt,
        e.Occurrences, e.RelatedMovementId, e.AcknowledgedBy, e.AcknowledgedAt, e.ResolvedBy, e.ResolvedAt, e.Resolution);
}

public sealed record MovementCustodyExceptionSummary(int Open, int Acknowledged, int Resolved, IReadOnlyDictionary<string, int> OpenByType);

public sealed record ExceptionDecisionRequest(string? Remarks);

/// <summary>
/// Movement &amp; Custody exceptions: raised from other modules' signals (exit gates, geofences, lost tracking, audits),
/// acknowledged and resolved by people. Resolving needs a reason, recorded in the audit log.
/// </summary>
public static class MovementCustodyExceptionEndpoints
{
    private const string EntityName = "MovementCustodyException";
    private const int ResolutionMaxLength = 500;

    public static RouteGroupBuilder MapMovementCustodyExceptionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/movement-custody-exceptions")
            .WithTags("MovementCustodyExceptions");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IMovementCustodyExceptionRepository, MovementCustodyException>());

        group.MapGet("", GetAsync).WithName("GetMovementCustodyExceptions");
        group.MapGet("/options", () => Results.Ok(new
        {
            Types = MovementCustodyExceptionType.All,
            Statuses = MovementCustodyExceptionStatus.All
        })).WithName("GetMovementCustodyExceptionOptions");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetMovementCustodyExceptionSummary");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetMovementCustodyExceptionById");
        group.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeMovementCustodyException");
        group.MapPost("/{id}/resolve", ResolveAsync).WithName("ResolveMovementCustodyException");
        return group;
    }

    private static async Task<IResult> GetAsync(
        string? status, string? type, string? assetId, string? clientId,
        IMovementCustodyExceptionRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.SearchAsync(
                new MovementCustodyExceptionFilter(status, type, assetId, ClientScope(currentUser, clientId)), cancellationToken))
            .Select(MovementCustodyExceptionResponse.FromEntity));

    private static async Task<IResult> GetSummaryAsync(
        string? clientId, IMovementCustodyExceptionRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var all = await repository.SearchAsync(new MovementCustodyExceptionFilter(null, null, null, ClientScope(currentUser, clientId)), cancellationToken);
        int Count(string status) => all.Count(e => e.Status == status);
        return Results.Ok(new MovementCustodyExceptionSummary(
            Count(MovementCustodyExceptionStatus.Open),
            Count(MovementCustodyExceptionStatus.Acknowledged),
            Count(MovementCustodyExceptionStatus.Resolved),
            all.Where(e => e.Status == MovementCustodyExceptionStatus.Open)
                .GroupBy(e => e.ExceptionType).ToDictionary(g => g.Key, g => g.Count())));
    }

    private static async Task<IResult> GetByIdAsync(
        string id, IMovementCustodyExceptionRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, repository, currentUser, cancellationToken);
        return exception is null ? Results.NotFound() : Results.Ok(MovementCustodyExceptionResponse.FromEntity(exception));
    }

    private static async Task<IResult> AcknowledgeAsync(
        string id, ExceptionDecisionRequest? request, IMovementCustodyExceptionRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (exception is null)
        {
            return Results.NotFound();
        }

        if (exception.Status != MovementCustodyExceptionStatus.Open)
        {
            return Conflict("Status", $"Only an open exception can be acknowledged; this one is {exception.Status}");
        }

        exception.Status = MovementCustodyExceptionStatus.Acknowledged;
        exception.AcknowledgedBy = Actor(currentUser);
        exception.AcknowledgedAt = DateTime.UtcNow;
        Stamp(exception, currentUser);
        await repository.UpdateAsync(exception.Id, exception, cancellationToken);
        await eventLogger.LogWithReasonAsync(EntityName, exception.Id, $"{exception.ExceptionNumber}: Acknowledged", EventAction.Updated,
            Text.Clean(request?.Remarks), cancellationToken: cancellationToken);

        return Results.Ok(MovementCustodyExceptionResponse.FromEntity(exception));
    }

    private static async Task<IResult> ResolveAsync(
        string id, ExceptionDecisionRequest? request, IMovementCustodyExceptionRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var resolution = Text.Clean(request?.Remarks);
        if (resolution is null || resolution.Length > ResolutionMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Remarks"] = [resolution is null ? "Say how the exception was resolved" : $"At most {ResolutionMaxLength} characters"]
            });
        }

        var exception = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (exception is null)
        {
            return Results.NotFound();
        }

        if (exception.Status == MovementCustodyExceptionStatus.Resolved)
        {
            return Conflict("Status", "The exception is already resolved");
        }

        exception.Status = MovementCustodyExceptionStatus.Resolved;
        exception.Active = false; // the same signal later opens a new exception
        exception.ResolvedBy = Actor(currentUser);
        exception.ResolvedAt = DateTime.UtcNow;
        exception.Resolution = resolution;
        Stamp(exception, currentUser);
        await repository.UpdateAsync(exception.Id, exception, cancellationToken);
        await eventLogger.LogWithReasonAsync(EntityName, exception.Id, $"{exception.ExceptionNumber}: Resolved", EventAction.Updated,
            resolution, cancellationToken: cancellationToken);

        return Results.Ok(MovementCustodyExceptionResponse.FromEntity(exception));
    }

    private static async Task<MovementCustodyException?> LoadAsync(
        string id, IMovementCustodyExceptionRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return null;
        }

        var exception = await repository.GetByIdAsync(id, cancellationToken);
        return Visible(exception, currentUser) ? exception : null;
    }
}
