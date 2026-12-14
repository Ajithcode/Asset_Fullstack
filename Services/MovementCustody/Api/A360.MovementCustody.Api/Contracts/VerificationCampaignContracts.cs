using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>
/// Schedule Verification Campaign (POST) and edit (PUT). On PUT every field is sent again, as shown on the form.
/// </summary>
/// <param name="SiteId">Site _id or code (Master Data).</param>
/// <param name="ZoneIds">Zones of the site (_id or code); empty or missing means the whole site.</param>
/// <param name="OwnerId">User id, username or email (Administration › User Management).</param>
/// <param name="Status">PUT only: Planned, In Progress, Completed or Cancelled. Missing keeps the current status.</param>
/// <param name="CancelReason">Required when the status becomes Cancelled.</param>
public sealed record VerificationCampaignRequest(
    string? CampaignName,
    string? SiteId,
    string? Scope,
    List<string>? ZoneIds,
    List<string>? ScanMethods,
    DateTime? StartDate,
    DateTime? EndDate,
    string? OwnerId,
    string? Notes,
    string? Status = null,
    string? CancelReason = null,
    string? ClientId = null);

public sealed record VerificationCampaignResponse(
    string Id,
    string CampaignNumber,
    string CampaignName,
    string Status,
    string SiteId,
    string? SiteCode,
    string SiteName,
    string Scope,
    List<VerificationZone> Zones,
    bool WholeSite,
    List<string> ScanMethods,
    DateTime StartDate,
    DateTime EndDate,
    VerificationOwner Owner,
    string? Notes,
    int ExpectedAssets,
    DateTime? ExpectedCountedAt,
    int VerifiedAssets,
    int MissingAssets,
    int UnexpectedAssets,
    int ProgressPercent,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    DateTime? CancelledAt,
    string? CancelReason,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static VerificationCampaignResponse FromEntity(VerificationCampaign c) => new(
        c.Id, c.CampaignNumber, c.CampaignName, c.Status ?? VerificationCampaignStatus.Planned, c.SiteId, c.SiteCode, c.SiteName,
        c.Scope, c.Zones, c.Zones.Count == 0, c.ScanMethods, c.StartDate, c.EndDate, c.Owner, c.Notes,
        c.ExpectedAssets, c.ExpectedCountedAt, c.VerifiedAssets, c.MissingAssets, c.UnexpectedAssets,
        c.ExpectedAssets <= 0 ? 0 : (int)Math.Min(100, Math.Round(100.0 * c.VerifiedAssets / c.ExpectedAssets)),
        c.StartedAt, c.CompletedAt, c.CancelledAt, c.CancelReason, c.CreatedBy, c.CreatedAt, c.UpdatedBy, c.UpdatedAt);
}

public sealed record VerificationOptionsResponse(
    IReadOnlyList<string> Scopes,
    IReadOnlyList<string> ScanMethods,
    IReadOnlyList<string> Statuses,
    string DefaultScope,
    IReadOnlyList<string> DefaultScanMethods);

/// <summary>A site for the Site list, from Master Data.</summary>
public sealed record VerificationSiteOption(string Id, string? Code, string Name, string? City);

/// <summary>A zone for the Zones checkboxes: "Riverside Plant › Zone A (9)".</summary>
public sealed record VerificationZoneOption(
    string Id, string? Code, string Name, string Label, string? BuildingName, string? FloorName, int AssetCount);

/// <summary>An active user for the Owner list, from Administration.</summary>
public sealed record VerificationOwnerOption(string UserId, string Name, string? UserName, string? Email, string? Department, string? JobTitle);

/// <summary>"0 assets expected": the registered assets in the site, or in the chosen zones.</summary>
public sealed record VerificationExpectedResponse(string SiteId, string SiteName, IReadOnlyList<string> ZoneIds, bool WholeSite, int ExpectedAssets);
