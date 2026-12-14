using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Transfers;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Temporary Asset Transfer: short-term loans with a linked Movement Request. The rules and the checks against the
/// other modules are in <see cref="TemporaryTransferService"/>; approval happens on the Movement Request
/// (/api/asset-movements/{movementId}/approve or the Workflows inbox) and the transfer follows it.
/// </summary>
public static class TemporaryTransferEndpoints
{
    private const int DefaultOptionLimit = 50;
    private const int MaxOptionLimit = 200;

    public static RouteGroupBuilder MapTemporaryTransferEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/temporary-transfers")
            .WithTags("Temporary Asset Transfer");

        group.MapGet("", ListAsync).WithName("GetTemporaryTransfers");
        group.MapGet("/options", GetOptions).WithName("GetTemporaryTransferOptions");
        group.MapGet("/summary", (string? clientId, TemporaryTransferService service, CancellationToken ct) => service.SummaryAsync(clientId, ct))
            .WithName("GetTemporaryTransferSummary");
        group.MapGet("/assets/{assetId}/source", GetAssetSourceAsync).WithName("GetTemporaryTransferAssetSource");
        group.MapGet("/options/destinations", GetDestinationsAsync).WithName("GetTemporaryTransferDestinations");
        group.MapGet("/options/borrowers", GetBorrowersAsync).WithName("GetTemporaryTransferBorrowers");
        group.MapGet("/{id}", (string id, TemporaryTransferService service, CancellationToken ct) => service.GetAsync(id, ct))
            .WithName("GetTemporaryTransferById");
        group.MapPost("", (TemporaryTransferRequest request, TemporaryTransferService service, CancellationToken ct) =>
            service.CreateAsync(request, ct)).WithName("CreateTemporaryTransfer");
        group.MapPut("/{id}", (string id, TemporaryTransferRequest request, TemporaryTransferService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct)).WithName("UpdateTemporaryTransfer");
        group.MapDelete("/{id}", (string id, TemporaryTransferService service, CancellationToken ct) => service.DeleteAsync(id, ct))
            .WithName("DeleteTemporaryTransfer");

        group.MapPost("/{id}/issue", (string id, IssueTransferRequest? request, TemporaryTransferService service, CancellationToken ct) =>
            service.IssueAsync(id, request, ct)).WithName("IssueTemporaryTransfer");
        group.MapPost("/{id}/initiate-return", (string id, InitiateReturnRequest? request, TemporaryTransferService service, CancellationToken ct) =>
            service.InitiateReturnAsync(id, request, ct)).WithName("InitiateTemporaryTransferReturn");
        group.MapPost("/{id}/return", (string id, ReturnTransferRequest? request, TemporaryTransferService service, CancellationToken ct) =>
            service.ReturnAsync(id, request, ct)).WithName("ReturnTemporaryTransfer");
        group.MapPost("/{id}/cancel", (string id, CancelTransferRequest? request, TemporaryTransferService service, CancellationToken ct) =>
            service.CancelAsync(id, request, ct)).WithName("CancelTemporaryTransfer");
        group.MapPost("/{id}/extension", (string id, ExtensionRequest request, TemporaryTransferService service, CancellationToken ct) =>
            service.RequestExtensionAsync(id, request, ct)).WithName("RequestTemporaryTransferExtension");
        group.MapPost("/{id}/extension/approve", (string id, ExtensionDecisionRequest? request, TemporaryTransferService service, CancellationToken ct) =>
            service.DecideExtensionAsync(id, true, request, ct)).WithName("ApproveTemporaryTransferExtension");
        group.MapPost("/{id}/extension/reject", (string id, ExtensionDecisionRequest? request, TemporaryTransferService service, CancellationToken ct) =>
            service.DecideExtensionAsync(id, false, request, ct)).WithName("RejectTemporaryTransferExtension");

        return group;
    }

    /// <param name="status">A status, Overdue, or Extension Requested.</param>
    /// <param name="siteId">Transfers from or to this site.</param>
    /// <param name="assetId">Asset _id, registration id or tag.</param>
    private static Task<IResult> ListAsync(
        string? search,
        string? status,
        string? transferType,
        string? siteId,
        string? assetId,
        string? clientId,
        TemporaryTransferService service,
        CancellationToken cancellationToken) =>
        service.ListAsync(new TemporaryTransferFilter(search, status, transferType, siteId, assetId, clientId), cancellationToken);

    private static IResult GetOptions(TemporaryTransferService service) => Results.Ok(new TemporaryTransferOptionsResponse(
        TemporaryTransferTypes.All,
        TransferDestinationTypes.All,
        TransferBorrowerTypes.All,
        [.. TemporaryTransferStatus.All, TemporaryTransferStatus.Overdue],
        TemporaryTransferService.Conditions,
        TemporaryTransferTypes.All.ToDictionary(type => type, service.Settings.MovementTypeFor),
        service.Settings.GatePassByDefaultFor,
        service.Settings.MaxDurationDays));

    /// <summary>Once an asset is picked: its details, "From" (current location) and whether it is free for the dates.</summary>
    private static Task<IResult> GetAssetSourceAsync(
        string assetId, DateTime? startDate, DateTime? expectedReturnDate, string? transferType,
        TemporaryTransferService service, CancellationToken cancellationToken) =>
        service.AssetSourceAsync(assetId, startDate, expectedReturnDate, transferType, cancellationToken);

    /// <summary>
    /// The "To" list: sites (Master Data), departments (Master Data), projects (WIP) or external parties
    /// (suppliers in Master Data). For sites, pass siteId to get its zones as "Site › Zone".
    /// </summary>
    /// <param name="type">Site, Department, Project or External Party.</param>
    private static async Task<IResult> GetDestinationsAsync(
        string? type, string? search, string? siteId, int? limit, string? clientId,
        TemporaryTransferService service, CancellationToken cancellationToken)
    {
        var scope = ClientScope(service.CurrentUser, clientId);
        var take = Math.Clamp(limit ?? DefaultOptionLimit, 1, MaxOptionLimit);
        var kind = TransferDestinationTypes.All.FirstOrDefault(item => string.Equals(item, type?.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? TransferDestinationTypes.Site;

        if (kind == TransferDestinationTypes.Site)
        {
            if (!string.IsNullOrWhiteSpace(siteId))
            {
                var site = await service.Places.GetSiteAsync(siteId, scope, cancellationToken);
                if (site is null)
                {
                    return Results.NotFound(new { message = $"Site '{siteId}' was not found in Master Data." });
                }

                var zones = await service.Places.GetZonesAsync(site, scope, cancellationToken);
                return Results.Ok(zones
                    .Where(zone => string.IsNullOrWhiteSpace(search) || zone.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Take(take)
                    .Select(zone => new TransferDestinationOption(kind, zone.Id, zone.Code, zone.Name, $"{site.Name} › {zone.Name}", site.Name, null))
                    .ToList());
            }

            var sites = await service.Places.GetSitesAsync(search, scope, take, cancellationToken);
            return Results.Ok(sites.Select(site => new TransferDestinationOption(kind, site.Id, site.Code, site.Name, site.Name, site.Name, null)).ToList());
        }

        var parties = await service.Parties.SearchAsync(kind, search, scope, take, cancellationToken);
        return Results.Ok(parties
            .Select(party => new TransferDestinationOption(kind, party.Id, party.Code, party.Name,
                kind == TransferDestinationTypes.ExternalParty && party.Category is not null ? $"{party.Name} ({party.Category})" : party.Name,
                party.SiteName, party.Status))
            .ToList());
    }

    /// <summary>The Borrower / Custodian list: active users from User Management.</summary>
    private static async Task<IResult> GetBorrowersAsync(
        string? search, int? limit, string? clientId, TemporaryTransferService service, CancellationToken cancellationToken)
    {
        var users = await service.Places.GetOwnersAsync(search, ClientScope(service.CurrentUser, clientId),
            Math.Clamp(limit ?? DefaultOptionLimit, 1, MaxOptionLimit), cancellationToken);
        return Results.Ok(users.Select(user => new TransferBorrowerOption(user.UserId, user.Name, user.Department, user.Email, user.JobTitle)).ToList());
    }
}
