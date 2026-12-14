using A360.Security;
using A360.Repository.Activity;
using A360.Domain.Entities;

namespace A360.SharedPlatform.Api.DocumentEngine.AccessControl;

public sealed record SetDocumentAccessRequest(string? Visibility, List<GrantRequest>? Grants);

public sealed record SetDocumentOwnerRequest(string? User, bool? KeepPreviousOwner);

/// <summary>Access Control: who may see and change a document, its owner, and its activity (managers only).</summary>
public static class AccessControlEndpoints
{
    private const string Entity = "DocumentAccess";

    public static void MapAccessControlEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/document-engine/documents/{id}").WithTags("Document Engine · Access Control");
        group.MapGet("/access", (string id, HttpContext c, DocumentAccessService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.GetAsync(id, caller, t)))).WithName("GetDocumentAccess");
        group.MapPut("/access",
            (string id, SetDocumentAccessRequest request, HttpContext c, DocumentAccessService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller =>
                {
                    var view = await s.SetAsync(id, new SetDocumentAccessCommand(request.Visibility, request.Grants), caller, t);
                    await log.LogAsync(Entity, view.DocumentId, $"{view.Code} access: {view.Visibility}", EventAction.Updated, t);
                    return Results.Ok(view);
                })).WithName("SetDocumentAccess");
        group.MapPut("/owner",
            (string id, SetDocumentOwnerRequest request, HttpContext c, DocumentAccessService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller =>
                {
                    var view = await s.SetOwnerAsync(id, request.User, request.KeepPreviousOwner ?? true, caller, t);
                    await log.LogAsync(Entity, view.DocumentId, $"{view.Code} owner: {view.Owner}", EventAction.Updated, t);
                    return Results.Ok(view);
                })).WithName("SetDocumentOwner");
        group.MapGet("/activity",
            (string id, string? action, int? limit, HttpContext c, DocumentAccessService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.ActivityAsync(id, action, limit, caller, t)))).WithName("GetDocumentActivity");
    }
}
