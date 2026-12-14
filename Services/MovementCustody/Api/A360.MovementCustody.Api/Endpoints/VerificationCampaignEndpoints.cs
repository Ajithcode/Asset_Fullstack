using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Verification;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Asset Verification: physical verification campaigns of a site and its zones. The rules, and the checks against
/// Master Data, Administration and Assets, are in <see cref="VerificationCampaignService"/>.
/// </summary>
public static class VerificationCampaignEndpoints
{
    private const int DefaultOptionLimit = 100;
    private const int MaxOptionLimit = 500;

    public static RouteGroupBuilder MapVerificationCampaignEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-verifications")
            .WithTags("Asset Verification");

        group.MapGet("", ListAsync).WithName("GetVerificationCampaigns");
        group.MapGet("/options", GetOptions).WithName("GetVerificationOptions");
        group.MapGet("/options/sites", GetSitesAsync).WithName("GetVerificationSites");
        group.MapGet("/options/sites/{siteId}/zones", GetZonesAsync).WithName("GetVerificationZones");
        group.MapGet("/options/owners", GetOwnersAsync).WithName("GetVerificationOwners");
        group.MapGet("/expected", GetExpectedAsync).WithName("GetVerificationExpectedAssets");
        group.MapGet("/{id}", (string id, VerificationCampaignService service, CancellationToken ct) => service.GetAsync(id, ct))
            .WithName("GetVerificationCampaignById");
        group.MapPost("", (VerificationCampaignRequest request, VerificationCampaignService service, CancellationToken ct) =>
            service.CreateAsync(request, ct)).WithName("CreateVerificationCampaign");
        group.MapPut("/{id}", (string id, VerificationCampaignRequest request, VerificationCampaignService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct)).WithName("UpdateVerificationCampaign");
        group.MapDelete("/{id}", (string id, VerificationCampaignService service, CancellationToken ct) => service.DeleteAsync(id, ct))
            .WithName("DeleteVerificationCampaign");

        return group;
    }

    /// <param name="status">Planned, In Progress, Completed or Cancelled.</param>
    /// <param name="siteId">Site _id or code.</param>
    /// <param name="ownerId">Owner's user id.</param>
    /// <param name="from">Campaigns still running on or after this date.</param>
    /// <param name="to">Campaigns starting on or before this date.</param>
    private static Task<IResult> ListAsync(
        string? search,
        string? status,
        string? siteId,
        string? scope,
        string? ownerId,
        DateTime? from,
        DateTime? to,
        string? clientId,
        VerificationCampaignService service,
        CancellationToken cancellationToken) =>
        service.ListAsync(new VerificationCampaignFilter(search, status, siteId, scope, ownerId, from, to, clientId), cancellationToken);

    private static IResult GetOptions() => Results.Ok(new VerificationOptionsResponse(
        VerificationScopes.All,
        VerificationScanMethods.All,
        VerificationCampaignStatus.All,
        VerificationScopes.CycleCount,
        [VerificationScanMethods.Barcode]));

    /// <summary>The Site list, from Master Data.</summary>
    private static async Task<IResult> GetSitesAsync(
        string? search, int? limit, string? clientId, VerificationCampaignService service, CancellationToken cancellationToken)
    {
        var sites = await service.Sources.GetSitesAsync(search, ClientScope(service.CurrentUser, clientId), Limit(limit), cancellationToken);
        return Results.Ok(sites.Select(site => new VerificationSiteOption(site.Id, site.Code, site.Name, site.City)).ToList());
    }

    /// <summary>The Zones checkboxes: the site's zones from Master Data, with the assets in each from Assets.</summary>
    private static async Task<IResult> GetZonesAsync(
        string siteId, string? clientId, VerificationCampaignService service, CancellationToken cancellationToken)
    {
        var scope = ClientScope(service.CurrentUser, clientId);
        var site = await service.Sources.GetSiteAsync(siteId, scope, cancellationToken);
        if (site is null)
        {
            return Results.NotFound(new { message = $"Site '{siteId}' was not found in Master Data." });
        }

        var zones = await service.Sources.GetZonesAsync(site, scope, cancellationToken);
        return Results.Ok(zones
            .Select(zone => new VerificationZoneOption(zone.Id, zone.Code, zone.Name, $"{site.Name} › {zone.Name}",
                zone.BuildingName, zone.FloorName, zone.AssetCount))
            .ToList());
    }

    /// <summary>The Owner list: active users from Administration › User Management.</summary>
    private static async Task<IResult> GetOwnersAsync(
        string? search, int? limit, string? clientId, VerificationCampaignService service, CancellationToken cancellationToken)
    {
        var owners = await service.Sources.GetOwnersAsync(search, ClientScope(service.CurrentUser, clientId), Limit(limit), cancellationToken);
        return Results.Ok(owners
            .Select(user => new VerificationOwnerOption(user.UserId, user.Name, user.UserName, user.Email, user.Department, user.JobTitle))
            .ToList());
    }

    /// <summary>"N assets expected" for the chosen site and zones (zoneIds repeated or comma separated), before saving.</summary>
    private static Task<IResult> GetExpectedAsync(
        string? siteId, string[]? zoneIds, string? clientId, VerificationCampaignService service, CancellationToken cancellationToken) =>
        service.ExpectedAsync(
            siteId,
            (zoneIds ?? []).SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList(),
            clientId,
            cancellationToken);

    private static int Limit(int? limit) => Math.Clamp(limit ?? DefaultOptionLimit, 1, MaxOptionLimit);
}
