using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NumberingEngine.AutoNumbering;

public sealed record IssueNumberRequest(
    string? Module, string? RecordType, string? Reference, Dictionary<string, string>? Context, string? DefaultPrefix, int? Count);

public sealed record PreviewNumberRequest(string? Module, string? RecordType, Dictionary<string, string>? Context);

public sealed record VoidNumberRequest(string? Reason);

/// <summary>
/// Auto Numbering: the next number for any module's record type (modules may call it instead of numbering themselves),
/// the register of numbers issued here, look-up by number or record, and voiding with a reason (a void number is never
/// given again). Shared Platform Services permissions: View to look, Create to issue, Edit to void.
/// </summary>
public static class AutoNumberingEndpoints
{
    private const string Entity = "IssuedNumber";

    public static void MapAutoNumberingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/numbering-engine/numbers").WithTags("Numbering Engine · Auto Numbering");
        group.MapGet("", SearchAsync).WithName("GetIssuedNumbers");
        group.MapGet("/options", () => Results.Ok(new { Statuses = IssuedNumberStatus.All, AutoNumberingService.MaxBatch })).WithName("GetIssuedNumberOptions");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewNextNumber");
        group.MapPost("/next", IssueAsync).WithName("IssueNextNumber");
        group.MapGet("/{id}", GetAsync).WithName("GetIssuedNumber");
        group.MapPost("/{id}/void", VoidAsync).WithName("VoidIssuedNumber");
    }

    private static Task<IResult> SearchAsync(
        string? module, string? recordType, string? status, string? reference, string? search, DateTime? from, DateTime? to, int? limit,
        HttpContext context, IssuedNumberRepository issued, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await issued.SearchAsync(
                new IssuedNumberQuery(caller.ClientId, module, recordType, status, reference, search, from, to, limit ?? 200), cancellationToken)),
            A360Actions.View);

    private static Task<IResult> PreviewAsync(
        PreviewNumberRequest request, HttpContext context, AutoNumberingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.PreviewAsync(request.Module, request.RecordType, request.Context, caller, cancellationToken)), A360Actions.View);

    /// <summary>Issues one number (or Count numbers, for imports) for the record type.</summary>
    private static Task<IResult> IssueAsync(
        IssueNumberRequest request, HttpContext context, AutoNumberingService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var count = request.Count ?? 1;
            if (count is < 1 or > AutoNumberingService.MaxBatch)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Count"] = [$"Ask for 1 to {AutoNumberingService.MaxBatch} numbers"] });
            }

            if (count > 1 && request.Reference is not null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reference"] = ["A reference names one record; leave it out when asking for several numbers"] });
            }

            var command = new IssueNumberCommand(request.Module, request.RecordType, request.Reference, request.Context, request.DefaultPrefix);
            var results = new List<IssueNumberResult>();
            for (var i = 0; i < count; i++)
            {
                results.Add(await service.IssueAsync(command, caller, cancellationToken));
            }

            var first = results[0].Issued;
            await eventLogger.LogAsync(Entity, first.Id,
                count == 1 ? $"{first.Number} for {first.Module} · {first.RecordType}" : $"{count} numbers {first.Number} … {results[^1].Issued.Number} for {first.Module} · {first.RecordType}",
                EventAction.Created, cancellationToken);

            return count == 1
                ? Results.Ok(new { first.Number, results[0].Issued, results[0].Rule, results[0].Repeated })
                : Results.Ok(new { Numbers = results.Select(r => r.Issued.Number), results[0].Rule, Repeated = results.Where(r => r.Repeated).Select(r => r.Issued.Number) });
        }, A360Actions.Create);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IssuedNumberRepository issued, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await issued.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } entry ? Results.Ok(entry) : Results.NotFound(), A360Actions.View);

    private static Task<IResult> VoidAsync(
        string id, VoidNumberRequest request, HttpContext context, AutoNumberingService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var entry = await service.VoidAsync(id, request.Reason, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, entry.Id, $"{entry.Number} void: {entry.VoidReason}", EventAction.Updated, cancellationToken);
            return Results.Ok(entry);
        }, A360Actions.Edit);
}
