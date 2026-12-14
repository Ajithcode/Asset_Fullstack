using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.ErpIntegration;

public sealed record ErpPostingActionRequest(string? Reason);

/// <summary>
/// ERP Integration › Postings: documents sent to the ERP (modules submit them; each is posted once per idempotency key),
/// their tries, answers and ERP numbers; send now, retry failed, cancel. Submitting needs create (services always may).
/// </summary>
public static class ErpPostingEndpoints
{
    public static void MapErpPostingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/erp/postings").WithTags("Integration Engine · ERP Integration");
        group.MapGet("", SearchAsync).WithName("GetErpPostings");
        group.MapGet("/options", () => Results.Ok(new { Statuses = ErpPostingStatus.All, DocumentTypes = ErpDocumentTypes.Standard })).WithName("GetErpPostingOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetErpPostingSummary");
        group.MapGet("/{id}", GetAsync).WithName("GetErpPosting");
        group.MapPost("", SubmitAsync).WithName("SubmitErpPosting");
        group.MapPost("/{id}/post-now", PostNowAsync).WithName("PostErpPostingNow");
        group.MapPost("/{id}/retry", RetryAsync).WithName("RetryErpPosting");
        group.MapPost("/{id}/cancel", CancelAsync).WithName("CancelErpPosting");
    }

    private static Task<IResult> SearchAsync(
        string? connectorId, string? status, string? documentType, string? sourceModule, string? sourceRecordId, string? search, DateTime? from, DateTime? to, int? limit,
        HttpContext context, ErpPostingRepository postings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await postings.SearchAsync(new ErpPostingQuery(caller.ClientId, connectorId, status, documentType, sourceModule, sourceRecordId, search,
                from?.ToUniversalTime(), to?.ToUniversalTime(), limit ?? 200), cancellationToken)), A360Actions.View);

    private static Task<IResult> SummaryAsync(
        string? connectorId, HttpContext context, ErpPostingRepository postings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await postings.CountByStatusAsync(caller.ClientId, connectorId, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, ErpPostingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var posting = await service.GetAsync(id, caller.ClientId, cancellationToken);
            return Results.Ok(new { Posting = posting, Payload = IntegrationJson.TryParse(posting.PayloadJson), Request = IntegrationJson.TryParse(posting.RequestJson) });
        }, A360Actions.View);

    /// <summary>Takes a document for posting: 201 when new, 200 with the earlier posting when its idempotency key was seen.</summary>
    private static Task<IResult> SubmitAsync(
        SubmitErpPostingRequest request, HttpContext context, ErpPostingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (posting, created) = await service.SubmitAsync(request, caller.ClientId, caller.TenantId, caller.Actor.Name, cancellationToken);
            return created ? Results.Created($"/api/integration-engine/erp/postings/{posting.Id}", posting) : Results.Ok(posting);
        }, A360Actions.Create);

    private static Task<IResult> PostNowAsync(
        string id, HttpContext context, ErpPostingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.PostNowAsync(id, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    private static Task<IResult> RetryAsync(
        string id, HttpContext context, ErpPostingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.RetryAsync(id, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    private static Task<IResult> CancelAsync(
        string id, ErpPostingActionRequest? request, HttpContext context, ErpPostingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.CancelAsync(id, request?.Reason, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);
}
