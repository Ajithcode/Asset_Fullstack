using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Verification;

/// <summary>
/// Asset Verification campaigns: create, read, change and delete. Every save checks the data it refers to in the
/// module that owns it: the site and its zones (Master Data), the owner (Administration › User Management) and the
/// expected asset count (Assets). A user limited to some sites may only plan campaigns there. Planned and in-progress
/// campaigns of a site may not cover the same zone on the same days.
/// </summary>
public sealed class VerificationCampaignService(
    IVerificationCampaignRepository campaigns,
    IVerificationSourceReader sources,
    INumberingService numbering,
    ICurrentUserAccessor currentUser,
    IEventLogger? eventLogger = null,
    ICallerAccessProvider? accessProvider = null,
    IHttpContextAccessor? httpContextAccessor = null)
{
    public const string EntityName = "Asset Verification";
    public const string Module = "Movement & Custody";
    private const string SequencePrefix = "verification_campaign_number_";
    private const string NumberPrefix = "PV-";
    private const int NameMaxLength = 150;
    private const int NotesMaxLength = 1000;
    private const int ReasonMaxLength = 500;
    private const int MaxZones = 200;
    private const int MaxDurationDays = 366;

    public ICurrentUserAccessor CurrentUser { get; } = currentUser;

    public IVerificationSourceReader Sources { get; } = sources;

    // ================================================================ Reads

    public async Task<IResult> ListAsync(VerificationCampaignFilter filter, CancellationToken cancellationToken)
    {
        if (filter.From is not null && filter.To is not null && filter.To < filter.From)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = ["To must not be before From"] });
        }

        var found = await campaigns.SearchAsync(filter with { ClientId = ClientScope(CurrentUser, filter.ClientId) }, cancellationToken);
        return Results.Ok(found.Select(VerificationCampaignResponse.FromEntity).ToList());
    }

    public async Task<IResult> GetAsync(string id, CancellationToken cancellationToken)
    {
        var campaign = await FindAsync(id, cancellationToken);
        return campaign is null ? NotFound() : Results.Ok(VerificationCampaignResponse.FromEntity(campaign));
    }

    /// <summary>The assets the form would expect for the site and zones, before saving.</summary>
    public async Task<IResult> ExpectedAsync(string? siteId, IReadOnlyList<string>? zoneIds, string? clientId, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var scope = ClientScope(CurrentUser, clientId);
        var (site, zones) = await ResolveLocationAsync(siteId, zoneIds, scope, errors, cancellationToken);
        if (site is null)
        {
            return Results.ValidationProblem(errors);
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var expected = await Sources.CountAssetsAsync(site, zones, scope, cancellationToken);
        return Results.Ok(new VerificationExpectedResponse(site.Id, site.Name, zones.Select(zone => zone.Id).ToList(), zones.Count == 0, expected));
    }

    // ================================================================ Writes

    public async Task<IResult> CreateAsync(VerificationCampaignRequest request, CancellationToken cancellationToken)
    {
        var clientId = ClientScope(CurrentUser, request.ClientId);
        var errors = new Dictionary<string, string[]>();
        var today = DateTime.UtcNow.Date;
        if (request.StartDate is { } start && start.Date < today.AddDays(-1))
        {
            errors["StartDate"] = ["Start Date cannot be in the past"];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && !string.Equals(request.Status.Trim(), VerificationCampaignStatus.Planned, StringComparison.OrdinalIgnoreCase))
        {
            errors["Status"] = ["A new campaign is always Planned"];
        }

        var campaign = new VerificationCampaign { ClientId = clientId, TenantId = CurrentUser.GetCurrentUser()?.TenantId };
        var checkedRequest = await ApplyAsync(campaign, request, clientId, errors, lockLocation: false, cancellationToken);
        if (checkedRequest is not null)
        {
            return checkedRequest;
        }

        var now = DateTime.UtcNow;
        campaign.Status = VerificationCampaignStatus.Planned;
        campaign.CreatedBy = campaign.UpdatedBy = Actor(CurrentUser);
        campaign.CreatedAt = now;
        campaign.UpdatedAt = now;
        campaign.CampaignNumber = await numbering.NextAsync(Module, EntityName,
            new NumberingDefault($"{SequencePrefix}{now.Year}", next => $"{NumberPrefix}{now.Year}-{next:D4}"),
            clientId, cancellationToken);

        await campaigns.CreateAsync(campaign, cancellationToken);
        await LogAsync(campaign, "Created", cancellationToken);
        return Results.Created($"/api/asset-verifications/{campaign.Id}", VerificationCampaignResponse.FromEntity(campaign));
    }

    public async Task<IResult> UpdateAsync(string id, VerificationCampaignRequest request, CancellationToken cancellationToken)
    {
        var campaign = await FindAsync(id, cancellationToken);
        if (campaign is null)
        {
            return NotFound();
        }

        var current = campaign.Status ?? VerificationCampaignStatus.Planned;
        if (VerificationCampaignStatus.IsClosed(current))
        {
            return Conflict("Status", $"A {current.ToLowerInvariant()} campaign cannot be changed.");
        }

        var denied = await CheckSiteAccessAsync(campaign.SiteId, campaign.SiteCode, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        var errors = new Dictionary<string, string[]>();
        var target = string.IsNullOrWhiteSpace(request.Status) ? current : Canonical(request.Status, VerificationCampaignStatus.All);
        if (target is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", VerificationCampaignStatus.All)}"];
        }
        else if (!CanMove(current, target))
        {
            return Conflict("Status", $"A campaign cannot go from {current} to {target}.");
        }

        if (target == VerificationCampaignStatus.Cancelled)
        {
            if (string.IsNullOrWhiteSpace(request.CancelReason))
            {
                errors["CancelReason"] = ["A reason is required to cancel the campaign"];
            }
            else if (request.CancelReason.Trim().Length > ReasonMaxLength)
            {
                errors["CancelReason"] = [$"Reason cannot exceed {ReasonMaxLength} characters"];
            }
        }

        // Once scanning has started, where and from when the campaign runs is fixed.
        var lockLocation = current == VerificationCampaignStatus.InProgress;
        var invalid = await ApplyAsync(campaign, request, campaign.ClientId, errors, lockLocation, cancellationToken, skipOverlap: target == VerificationCampaignStatus.Cancelled);
        if (invalid is not null)
        {
            return invalid;
        }

        var now = DateTime.UtcNow;
        if (target != current)
        {
            campaign.Status = target;
            switch (target)
            {
                case VerificationCampaignStatus.InProgress:
                    campaign.StartedAt = now;
                    break;
                case VerificationCampaignStatus.Completed:
                    campaign.StartedAt ??= now;
                    campaign.CompletedAt = now;
                    break;
                case VerificationCampaignStatus.Cancelled:
                    campaign.CancelledAt = now;
                    campaign.CancelReason = request.CancelReason!.Trim();
                    break;
            }
        }

        Stamp(campaign, CurrentUser);
        await campaigns.UpdateAsync(campaign.Id, campaign, cancellationToken);
        await LogAsync(campaign, target != current ? target! : "Updated", cancellationToken);
        return Results.Ok(VerificationCampaignResponse.FromEntity(campaign));
    }

    /// <summary>Deletes a planned or cancelled campaign (soft delete). Running or completed campaigns are kept as records.</summary>
    public async Task<IResult> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var campaign = await FindAsync(id, cancellationToken);
        if (campaign is null)
        {
            return NotFound();
        }

        var status = campaign.Status ?? VerificationCampaignStatus.Planned;
        if (status is VerificationCampaignStatus.InProgress or VerificationCampaignStatus.Completed)
        {
            return Conflict("Status", status == VerificationCampaignStatus.InProgress
                ? "An in-progress campaign cannot be deleted; cancel it instead."
                : "A completed campaign cannot be deleted; it is kept as a record.");
        }

        var denied = await CheckSiteAccessAsync(campaign.SiteId, campaign.SiteCode, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        campaign.IsDeleted = true;
        Stamp(campaign, CurrentUser);
        await campaigns.UpdateAsync(campaign.Id, campaign, cancellationToken);
        await LogAsync(campaign, "Deleted", cancellationToken);
        return Results.NoContent();
    }

    // ================================================================ Checks

    /// <summary>Checks the request against the other modules and copies it onto the campaign; returns the error to send, else null.</summary>
    private async Task<IResult?> ApplyAsync(
        VerificationCampaign campaign,
        VerificationCampaignRequest request,
        string? clientId,
        Dictionary<string, string[]> errors,
        bool lockLocation,
        CancellationToken cancellationToken,
        bool skipOverlap = false)
    {
        var name = request.CampaignName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            errors["CampaignName"] = ["Campaign Name is required"];
        }
        else if (name.Length > NameMaxLength)
        {
            errors["CampaignName"] = [$"Campaign Name cannot exceed {NameMaxLength} characters"];
        }

        var scope = Canonical(request.Scope, VerificationScopes.All);
        if (scope is null)
        {
            errors["Scope"] = [string.IsNullOrWhiteSpace(request.Scope)
                ? "Scope is required"
                : $"Scope must be one of: {string.Join(", ", VerificationScopes.All)}"];
        }

        var methods = new List<string>();
        foreach (var method in request.ScanMethods ?? [])
        {
            var known = Canonical(method, VerificationScanMethods.All);
            if (known is null)
            {
                errors["ScanMethods"] = [$"Unknown scan method '{method}'. Use: {string.Join(", ", VerificationScanMethods.All)}"];
            }
            else if (!methods.Contains(known))
            {
                methods.Add(known);
            }
        }

        if (methods.Count == 0 && !errors.ContainsKey("ScanMethods"))
        {
            errors["ScanMethods"] = ["Choose at least one scan method"];
        }

        if (request.StartDate is null)
        {
            errors["StartDate"] = ["Start Date is required"];
        }

        if (request.EndDate is null)
        {
            errors["EndDate"] = ["End Date is required"];
        }
        else if (request.StartDate is not null && request.EndDate.Value.Date < request.StartDate.Value.Date)
        {
            errors["EndDate"] = ["End Date must be on or after Start Date"];
        }
        else if (request.StartDate is not null && (request.EndDate.Value.Date - request.StartDate.Value.Date).TotalDays > MaxDurationDays)
        {
            errors["EndDate"] = [$"A campaign cannot run longer than {MaxDurationDays} days"];
        }

        var notes = request.Notes?.Trim();
        if (notes?.Length > NotesMaxLength)
        {
            errors["Notes"] = [$"Notes cannot exceed {NotesMaxLength} characters"];
        }

        // Owner: must be an active user (Administration).
        VerificationUser? owner = null;
        if (string.IsNullOrWhiteSpace(request.OwnerId))
        {
            errors["OwnerId"] = ["Owner is required"];
        }
        else
        {
            owner = await Sources.GetUserAsync(request.OwnerId, clientId, cancellationToken);
            if (owner is null)
            {
                errors["OwnerId"] = [$"User '{request.OwnerId.Trim()}' was not found in User Management"];
            }
            else if (!owner.IsActive && owner.UserId != campaign.Owner.UserId)
            {
                errors["OwnerId"] = [$"{owner.Name} is {owner.Status} and cannot own a campaign"];
            }
        }

        // Site and zones: must exist in Master Data, zones on that site.
        var (site, zones) = await ResolveLocationAsync(request.SiteId, request.ZoneIds, clientId, errors, cancellationToken);

        if (lockLocation && site is not null)
        {
            var zoneIds = zones.Select(zone => zone.Id).Order(StringComparer.Ordinal);
            if (site.Id != campaign.SiteId || !zoneIds.SequenceEqual(campaign.Zones.Select(zone => zone.ZoneId).Order(StringComparer.Ordinal)))
            {
                errors["SiteId"] = ["Site and zones cannot change once the campaign is in progress"];
            }

            if (request.StartDate is { } start && start.Date != campaign.StartDate.Date)
            {
                errors["StartDate"] = ["Start Date cannot change once the campaign is in progress"];
            }
        }

        if (errors.Count > 0 || site is null)
        {
            return Results.ValidationProblem(errors);
        }

        var denied = await CheckSiteAccessAsync(site.Id, site.Code, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        var startDate = DateTime.SpecifyKind(request.StartDate!.Value.Date, DateTimeKind.Utc);
        var endDate = DateTime.SpecifyKind(request.EndDate!.Value.Date, DateTimeKind.Utc);

        if (!skipOverlap)
        {
            var clash = (await campaigns.GetActiveOverlappingAsync(site.Id, startDate, endDate, campaign.Id, clientId, cancellationToken))
                .FirstOrDefault(other => other.Zones.Count == 0 || zones.Count == 0
                                         || other.Zones.Any(zone => zones.Any(chosen => chosen.Id == zone.ZoneId)));
            if (clash is not null)
            {
                var shared = clash.Zones.Count == 0 || zones.Count == 0
                    ? "the whole site"
                    : string.Join(", ", clash.Zones.Where(zone => zones.Any(chosen => chosen.Id == zone.ZoneId)).Select(zone => zone.ZoneName));
                return Conflict("ZoneIds",
                    $"{clash.CampaignNumber} ({clash.CampaignName}) already covers {shared} from {clash.StartDate:dd MMM yyyy} to {clash.EndDate:dd MMM yyyy}.");
            }
        }

        // Expected assets are counted while the campaign is planned; once it runs, the count it started with stays.
        if (!lockLocation)
        {
            campaign.ExpectedAssets = await Sources.CountAssetsAsync(site, zones, clientId, cancellationToken);
            campaign.ExpectedCountedAt = DateTime.UtcNow;
            campaign.Zones = zones
                .Select(zone => new VerificationZone { ZoneId = zone.Id, ZoneCode = zone.Code, ZoneName = zone.Name, ExpectedAssets = zone.AssetCount })
                .ToList();
        }

        campaign.CampaignName = name!;
        campaign.SiteId = site.Id;
        campaign.SiteCode = site.Code;
        campaign.SiteName = site.Name;
        campaign.Scope = scope!;
        campaign.ScanMethods = methods;
        campaign.StartDate = startDate;
        campaign.EndDate = endDate;
        campaign.Owner = new VerificationOwner { UserId = owner!.UserId, Name = owner.Name, Department = owner.Department, Email = owner.Email };
        campaign.Notes = string.IsNullOrEmpty(notes) ? null : notes;
        return null;
    }

    private async Task<(VerificationSite? Site, List<VerificationZoneInfo> Zones)> ResolveLocationAsync(
        string? siteId, IReadOnlyList<string>? zoneIds, string? clientId, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(siteId))
        {
            errors["SiteId"] = ["Site is required"];
            return (null, []);
        }

        var site = await Sources.GetSiteAsync(siteId, clientId, cancellationToken);
        if (site is null)
        {
            errors["SiteId"] = [$"Site '{siteId.Trim()}' was not found in Master Data"];
            return (null, []);
        }

        var wanted = (zoneIds ?? []).Where(zone => !string.IsNullOrWhiteSpace(zone)).Select(zone => zone.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (wanted.Count == 0)
        {
            return (site, []);
        }

        if (wanted.Count > MaxZones)
        {
            errors["ZoneIds"] = [$"A campaign can cover at most {MaxZones} zones"];
            return (site, []);
        }

        var siteZones = await Sources.GetZonesAsync(site, clientId, cancellationToken);
        var chosen = new List<VerificationZoneInfo>();
        var unknown = new List<string>();
        foreach (var reference in wanted)
        {
            var zone = siteZones.FirstOrDefault(item => item.Id == reference
                                                        || string.Equals(item.Code, reference, StringComparison.OrdinalIgnoreCase));
            if (zone is null)
            {
                unknown.Add(reference);
            }
            else if (!chosen.Contains(zone))
            {
                chosen.Add(zone);
            }
        }

        if (unknown.Count > 0)
        {
            errors["ZoneIds"] = [$"Not zones of {site.Name}: {string.Join(", ", unknown)}"];
        }

        return (site, chosen);
    }

    /// <summary>403 when the signed-in user is limited to other sites (Administration › User Management).</summary>
    private async Task<IResult?> CheckSiteAccessAsync(string siteId, string? siteCode, CancellationToken cancellationToken)
    {
        if (accessProvider is null || httpContextAccessor?.HttpContext?.User.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var caller = await accessProvider.GetAsync(cancellationToken)
            ?? throw new SourceModuleUnavailableException(SourceModules.Administration, "check your access");
        return caller.AllowsSite(siteId) || (siteCode is not null && caller.AllowsSite(siteCode))
            ? null
            : Results.Json(new { message = "You may not plan or change verification campaigns for this site." }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static bool CanMove(string from, string to) => from == to || (from, to) switch
    {
        (VerificationCampaignStatus.Planned, VerificationCampaignStatus.InProgress) => true,
        (VerificationCampaignStatus.Planned, VerificationCampaignStatus.Cancelled) => true,
        (VerificationCampaignStatus.InProgress, VerificationCampaignStatus.Completed) => true,
        (VerificationCampaignStatus.InProgress, VerificationCampaignStatus.Cancelled) => true,
        _ => false
    };

    private static string? Canonical(string? value, IReadOnlyList<string> allowed) =>
        string.IsNullOrWhiteSpace(value) ? null : allowed.FirstOrDefault(item => string.Equals(item, value.Trim(), StringComparison.OrdinalIgnoreCase));

    private async Task<VerificationCampaign?> FindAsync(string id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id) || !MongoDB.Bson.ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var campaign = await campaigns.GetByIdAsync(id, cancellationToken);
        return Visible(campaign, CurrentUser) ? campaign : null;
    }

    private static IResult NotFound() => Results.NotFound(new { message = "Verification campaign not found." });

    private Task LogAsync(VerificationCampaign campaign, string action, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(EntityName, campaign.Id, $"{campaign.CampaignNumber} · {campaign.CampaignName}", action, cancellationToken)
        ?? Task.CompletedTask;
}
