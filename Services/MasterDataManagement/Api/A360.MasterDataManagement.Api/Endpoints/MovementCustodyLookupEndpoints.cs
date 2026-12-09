using A360.Domain.Entities;
using A360.Domain.MasterData;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.MasterDataManagement.Api.Endpoints;

public sealed record SaveMovementCustodyLookupRequest(
    string? Name,
    string? Code,
    string? Description,
    int? SortOrder,
    List<string>? AppliesTo,
    bool? RequiresRemarks,
    bool? OffSite,
    bool? IsDefault,
    string? Status,
    string? ClientId,
    string? TenantId);

public sealed record MovementCustodyLookupResponse(
    string Id,
    string Name,
    string Code,
    string? Description,
    int SortOrder,
    IReadOnlyList<string> AppliesTo,
    bool RequiresRemarks,
    bool OffSite,
    bool IsDefault,
    string? Status,
    string? ClientId,
    DateTime? CreatedAt,
    DateTime? UpdatedAt)
{
    public static MovementCustodyLookupResponse FromEntity(MovementCustodyLookup item) => new(
        item.Id, item.Name, item.Code, item.Description, item.SortOrder, item.AppliesTo, item.RequiresRemarks,
        item.OffSite, item.IsDefault, item.Status, item.ClientId, item.CreatedAt, item.UpdatedAt);
}

/// <summary>
/// The Movement &amp; Custody pick lists: /api/master-data/movement-types, /custody-types and /reason-codes.
/// Same routes and rules for each; reason codes also carry the uses they apply to.
/// </summary>
public static class MovementCustodyLookupEndpoints
{
    public static IEndpointRouteBuilder MapMovementCustodyLookupEndpoints(this IEndpointRouteBuilder routes)
    {
        Map<MovementTypeRepository>(routes, "movement-types", "Movement Types", "MovementType", reasons: false);
        Map<CustodyTypeRepository>(routes, "custody-types", "Custody Types", "CustodyType", reasons: false);
        Map<ReasonCodeRepository>(routes, "reason-codes", "Reason Codes", "ReasonCode", reasons: true);
        return routes;
    }

    private static void Map<TRepository>(IEndpointRouteBuilder routes, string path, string tag, string entityType, bool reasons)
        where TRepository : MovementCustodyLookupRepository
    {
        var group = routes.MapGroup($"/api/master-data/{path}").WithTags(tag);

        group.MapGet("", async (string? search, string? status, string? appliesTo, string? clientId,
                TRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
            Results.Ok((await repository.SearchAsync(
                    new MovementCustodyLookupFilter(search, status, appliesTo, clientId ?? currentUser.GetCurrentUser()?.ClientId), cancellationToken))
                .Select(MovementCustodyLookupResponse.FromEntity)))
            .WithName($"Get{entityType}s");

        if (reasons)
        {
            group.MapGet("/uses", () => Results.Ok(MovementCustodyLookupLists.ReasonUses)).WithName("GetReasonCodeUses");
        }

        group.MapGet("/{id}", async (string id, TRepository repository, CancellationToken cancellationToken) =>
            !MongoObjectId.IsValid(id)
                ? Results.BadRequest(new { message = "Invalid id." })
                : await repository.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } item
                    ? Results.Ok(MovementCustodyLookupResponse.FromEntity(item))
                    : Results.NotFound())
            .WithName($"Get{entityType}ById");

        group.MapPost("", async (SaveMovementCustodyLookupRequest request, TRepository repository, ICurrentUserAccessor currentUser,
                IEventLogger eventLogger, CancellationToken cancellationToken) =>
            {
                var errors = Validate(request, reasons);
                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                var user = currentUser.GetCurrentUser();
                var item = Apply(request, new MovementCustodyLookup
                {
                    ClientId = Clean(request.ClientId) ?? user?.ClientId,
                    TenantId = Clean(request.TenantId) ?? user?.TenantId,
                    CreatedBy = user?.UserName,
                    CreatedAt = DateTime.UtcNow
                }, reasons);

                if (await repository.GetByCodeAsync(item.Code, item.ClientId, cancellationToken) is not null)
                {
                    return Results.Conflict(new { message = $"Code '{item.Code}' already exists." });
                }

                item = await repository.CreateAsync(item, cancellationToken);
                if (item.IsDefault)
                {
                    await repository.ClearDefaultAsync(item.ClientId, item.Id, cancellationToken);
                }

                await eventLogger.LogAsync(entityType, item.Id, item.Name, EventAction.Created, cancellationToken);
                return Results.Created($"/api/master-data/{path}/{item.Id}", MovementCustodyLookupResponse.FromEntity(item));
            })
            .WithName($"Create{entityType}");

        group.MapPut("/{id}", async (string id, SaveMovementCustodyLookupRequest request, TRepository repository,
                ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            {
                var errors = Validate(request, reasons);
                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                if (!MongoObjectId.IsValid(id) || await repository.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false } item)
                {
                    return Results.NotFound();
                }

                Apply(request, item, reasons);
                item.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
                item.UpdatedAt = DateTime.UtcNow;

                if (await repository.GetByCodeAsync(item.Code, item.ClientId, cancellationToken) is { } same && same.Id != id)
                {
                    return Results.Conflict(new { message = $"Code '{item.Code}' already exists." });
                }

                await repository.UpdateAsync(id, item, cancellationToken);
                if (item.IsDefault)
                {
                    await repository.ClearDefaultAsync(item.ClientId, item.Id, cancellationToken);
                }

                await eventLogger.LogAsync(entityType, item.Id, item.Name, EventAction.Updated, cancellationToken);
                return Results.Ok(MovementCustodyLookupResponse.FromEntity(item));
            })
            .WithName($"Update{entityType}");

        // Soft delete: Movement & Custody history keeps pointing at the code.
        group.MapDelete("/{id}", async (string id, TRepository repository, ICurrentUserAccessor currentUser,
                IEventLogger eventLogger, CancellationToken cancellationToken) =>
            {
                if (!MongoObjectId.IsValid(id) || await repository.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false } item)
                {
                    return Results.NotFound();
                }

                item.IsDeleted = true;
                item.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
                item.UpdatedAt = DateTime.UtcNow;
                await repository.UpdateAsync(id, item, cancellationToken);
                await eventLogger.LogAsync(entityType, item.Id, item.Name, EventAction.Deleted, cancellationToken);
                return Results.NoContent();
            })
            .WithName($"Delete{entityType}");
    }

    private static Dictionary<string, string[]> Validate(SaveMovementCustodyLookupRequest request, bool reasons)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors["Name"] = ["Name is required"];
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            errors["Code"] = ["Code is required"];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && request.Status.Trim() is not ("Active" or "Inactive"))
        {
            errors["Status"] = ["Status must be Active or Inactive"];
        }

        if (reasons && request.AppliesTo?.FirstOrDefault(use =>
                !MovementCustodyLookupLists.ReasonUses.Contains(use?.Trim(), StringComparer.OrdinalIgnoreCase)) is { } bad)
        {
            errors["AppliesTo"] = [$"'{bad}' is not a reason use ({string.Join(", ", MovementCustodyLookupLists.ReasonUses)})"];
        }

        return errors;
    }

    private static MovementCustodyLookup Apply(SaveMovementCustodyLookupRequest request, MovementCustodyLookup item, bool reasons)
    {
        item.Name = request.Name!.Trim();
        item.Code = request.Code!.Trim().ToUpperInvariant();
        item.Description = Clean(request.Description);
        item.SortOrder = request.SortOrder ?? 0;
        item.AppliesTo = reasons
            ? (request.AppliesTo ?? []).Select(use => MovementCustodyLookupLists.ReasonUses.First(value =>
                string.Equals(value, use.Trim(), StringComparison.OrdinalIgnoreCase))).Distinct().ToList()
            : [];
        item.RequiresRemarks = reasons && (request.RequiresRemarks ?? false);
        item.OffSite = !reasons && (request.OffSite ?? false);
        item.IsDefault = request.IsDefault ?? false;
        item.Status = Clean(request.Status) ?? MasterDataStatuses.Active;
        return item;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
