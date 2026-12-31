using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.AuditCompliance.Api.AssetAudit.PhysicalVerification;

/// <param name="Id">The asset's id, tag or key in the campaign.</param>
public sealed record CheckInResult(string? Id, string? Status, string? Remarks, List<AuditEvidence>? Evidence, string? FoundLocation, string? FoundLocationId, string? FoundCondition, double? FoundQty, string? VarianceType, DateTime? VerifiedOn)
{
    public VerificationInput Input() => new(Status, Remarks, Evidence, FoundLocation, FoundLocationId, FoundCondition, FoundQty, VarianceType, VerifiedOn);
}

public sealed record CheckInRequest(List<CheckInResult?>? Results);

public sealed record BulkVerifyRequest(List<string>? Ids);

/// <summary>An asset found on site that the register doesn't have.</summary>
public sealed record ExtraRequest(string? Name, string? Category, string? AssetType, string? Tag, string? Serial, string? Location, string? LocationId, string? Condition, double? Qty, string? Remarks, List<AuditEvidence>? Evidence);

public sealed record VerificationResponse(
    string Key, string Id, string? Tag, string Name, string? Category, string? AssetType, string? Location, string? Serial, string? AssignedTo, string Status, DateTime? VerifiedOn, string? VerifiedBy,
    string? Remarks, IReadOnlyList<AuditEvidence> Evidence, string? FoundLocation, string? FoundCondition, double? FoundQty, string? Variance, string? ApprovalStatus, bool InRegister);

public sealed record VerificationFilter(string? Tab, string? Search, string? Location, string? Status);

public static class PhysicalVerificationEndpoints
{
    public static void MapPhysicalVerification(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/verification").WithTags("Asset Audit › Physical Verification");
        group.MapGet("/campaigns", CampaignsAsync);
        group.MapGet("/{code}/assets", ListAsync);
        group.MapGet("/{code}/summary", SummaryAsync);
        group.MapGet("/{code}/lookup", LookupAsync);
        group.MapGet("/{code}/locations", LocationsAsync);
        group.MapGet("/{code}/export", ExportAsync).LogsExport(CampaignService.EntityType, "Physical verification");
        group.MapPut("/{code}/assets/{id}/result", RecordAsync);
        group.MapPost("/{code}/assets/bulk-verify", BulkVerifyAsync);
        group.MapPost("/{code}/extras", AddExtraAsync);
        group.MapPut("/{code}/extras/{key}", UpdateExtraAsync);
        group.MapDelete("/{code}/extras/{key}", RemoveExtraAsync);
        group.MapPost("/{code}/check-out", CheckOutAsync);
        group.MapPost("/{code}/check-in", CheckInAsync);
    }

    private static VerificationResponse Response(CampaignAsset a) => new(
        a.Key, a.RegistrationId ?? a.Key, a.AssetTag, a.Name, a.Category, a.AssetType, a.System?.Location ?? a.Audit?.Location, a.Serial, a.AssignedTo, a.AuditStatus, a.VerifiedOn, a.VerifiedBy, a.Remarks, a.Evidence,
        a.Audit?.Location, a.Audit?.Condition, a.Audit?.Qty, a.Variance, a.ApprovalStatus, !a.IsExtra);

    /// <summary>Started campaigns that aren't closed, for the campaign picker.</summary>
    private static async Task<object> CampaignsAsync(CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var open = (await service.ListAsync(cancellationToken)).Where(c => c.StartedAt is not null && c.ClosureState != ClosureStates.Closed).ToList();
        var counts = await rows.CountAsync([.. open.Select(c => c.Id)], cancellationToken);
        return open.OrderBy(c => c.Status == CampaignStatuses.Completed).ThenBy(c => c.End).Select(c =>
        {
            var count = counts.GetValueOrDefault(c.Id) ?? CampaignCounts.None;
            return new { c.Code, c.Name, Status = service.StatusOf(c), Start = AuditText.Day(c.Start), End = AuditText.Day(c.End), c.Locations, count.Total, count.Checked, c.CheckedOutBy, c.CheckedOutAt };
        }).ToList();
    }

    private static List<VerificationResponse> Filter(IEnumerable<CampaignAsset> assets, VerificationFilter filter)
    {
        var tab = AuditText.Clean(filter.Tab)?.ToLowerInvariant() switch
        {
            null or "all" or "verification" => null,
            "exceptions" => AuditStatuses.Variance,
            "not-found" or "notfound" or "not found" => AuditStatuses.NotFound,
            _ => throw AuditProblem.Invalid("tab", "Tab must be verification, exceptions or not-found")
        };
        var (search, location, status) = (AuditText.Clean(filter.Search), AuditText.Wanted(filter.Location), AuditText.Wanted(filter.Status));
        return [.. assets.Where(a => tab is null || a.AuditStatus == tab).Where(a => status is null || AuditText.Same(a.AuditStatus, status))
            .Where(a => location is null || AuditText.Same(a.SiteName, location) || (a.System?.Location ?? a.Audit?.Location)?.Contains(location, StringComparison.OrdinalIgnoreCase) == true)
            .Where(a => search is null || new[] { a.RegistrationId, a.AssetTag, a.Key, a.Name, a.Serial }.Any(v => v?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .Select(Response)];
    }

    private static async Task<object> ListAsync(string code, [AsParameters] VerificationFilter filter, int? page, int? pageSize, CampaignService service, CancellationToken cancellationToken)
    {
        var assets = await service.AssetsAsync(await service.GetAsync(code, cancellationToken), cancellationToken);
        var found = Filter(assets, filter);
        var (shown, current, size) = AuditText.Page(found, page, pageSize, 10);
        return new { Rows = shown, Total = found.Count, Page = current, PageSize = size };
    }

    private static async Task<object> SummaryAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        var all = await service.AssetsAsync(campaign, cancellationToken);
        var assets = all.Where(a => !a.IsExtra).ToList();
        var counts = CampaignCounts.Of(assets.GroupBy(a => a.AuditStatus).Select(g => (g.Key, g.Count())));
        return new
        {
            Campaign = campaign.Code, campaign.Name, Status = service.StatusOf(campaign), campaign.CheckedOutBy, counts.Total, counts.Checked, counts.Progress, counts.Accuracy, FoundNotInSystem = all.Count - assets.Count,
            ByStatus = AuditStatuses.All.Select(s => (Status: s, Count: assets.Count(a => a.AuditStatus == s))).Select(s => new { s.Status, s.Count, Share = counts.Total == 0 ? 0 : Math.Round(100.0 * s.Count / counts.Total, 1) }),
            ByLocation = assets.GroupBy(a => a.SiteName ?? "No site").OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => new
            {
                Location = g.Key, Verified = g.Count(a => a.AuditStatus == AuditStatuses.Verified),
                Exceptions = g.Count(a => a.AuditStatus is AuditStatuses.Variance or AuditStatuses.NotFound), NotChecked = g.Count(a => a.AuditStatus == AuditStatuses.NotChecked)
            })
        };
    }

    private static bool Is(CampaignAsset a, string text) =>
        new[] { a.RegistrationId, a.AssetTag, a.Key, a.Serial, a.Id }.Concat(a.ScanCodes).Any(v => AuditText.Same(v, text));

    /// <summary>Finds the asset with this id, tag, serial number or scanned code.</summary>
    private static async Task<VerificationResponse> LookupAsync(string code, string? q, CampaignService service, CancellationToken cancellationToken)
    {
        var text = AuditText.Clean(q) ?? throw AuditProblem.Invalid("q", "Scan or type an asset id or serial number");
        var assets = await service.AssetsAsync(await service.GetAsync(code, cancellationToken), cancellationToken);
        if (assets.FirstOrDefault(a => Is(a, text)) is { } found) return Response(found);
        throw AuditProblem.NotFound(Registered(await service.RegisterAsync(cancellationToken), text) is null
            ? $"No asset has the id, tag or serial number {text}." : $"{text} is in the asset register, but not part of this campaign.");
    }

    private static RegisterAsset? Registered(RegisterSnapshot register, string text) =>
        register.Assets.FirstOrDefault(a => new[] { a.RegistrationId, a.Tag, a.Serial }.Concat(a.ScanCodes).Any(v => AuditText.Same(v, text)));

    /// <summary>The places to pick as "found at".</summary>
    private static async Task<object> LocationsAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        await service.GetAsync(code, cancellationToken);
        return (await service.RegisterAsync(cancellationToken)).Places.All.Where(l => !service.Caller.IsLimited || service.Caller.Access.AllowsSite(l.SiteId)).Select(l => new { l.Id, Name = l.Label, l.Path, Site = l.SiteName }).ToList();
    }

    private static async Task<IResult> ExportAsync(string code, [AsParameters] VerificationFilter filter, string? codes, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        var wanted = AuditText.Set(codes);
        return AuditText.Csv($"physical-verification-{campaign.Code}", ["Asset ID", "Asset Name", "Category", "Location", "Serial No.", "Assigned To", "Audit Status", "Verified On", "Verified By", "Remarks"],
            Filter(await service.AssetsAsync(campaign, cancellationToken), filter).Where(a => wanted.Count == 0 || wanted.Contains(a.Id)).Select(a => new object?[] { a.Id, a.Name, a.Category, a.Location, a.Serial, a.AssignedTo, a.Status, a.VerifiedOn, a.VerifiedBy, a.Remarks }));
    }

    /// <summary>Refuses when the campaign isn't open for verification, or somebody else has it checked out.</summary>
    internal static void NeedOpen(AuditCampaign campaign, CampaignService service)
    {
        if (campaign.StartedAt is null) throw AuditProblem.Conflict($"{campaign.Code} hasn't been started yet.");
        if (campaign.ClosureState == ClosureStates.Closed) throw AuditProblem.Conflict($"{campaign.Code} is closed.");
        if (campaign.CheckedOutBy is { } holder && !AuditText.Same(holder, service.Caller.UserName)) throw AuditProblem.Conflict($"{campaign.Code} is checked out by {holder} for offline verification.");
    }

    /// <summary>After completion only assets sent back for rework (or rejected) may be checked again.</summary>
    internal static void NeedCheckable(AuditCampaign campaign, CampaignAsset asset, RegisterUpdater updater)
    {
        if (updater.IsBusy(asset)) throw AuditProblem.Conflict($"{RegisterUpdater.Label(asset)} is being updated in the register right now. Try again in a moment.");
        if (campaign.Status == CampaignStatuses.Completed && asset.ApprovalStatus is not (ApprovalStatuses.Rework or ApprovalStatuses.Rejected))
        {
            throw AuditProblem.Conflict($"Verification of {campaign.Code} is completed; {RegisterUpdater.Label(asset)} can only be checked again when it is sent back for rework.");
        }
    }

    private static CampaignAsset Find(IEnumerable<CampaignAsset> assets, string? id) =>
        AuditText.Clean(id) is { } text && assets.FirstOrDefault(a => AuditText.Same(a.RegistrationId, text) || AuditText.Same(a.Key, text) || AuditText.Same(a.Id, text) || AuditText.Same(a.AssetTag, text)) is { } found
            ? found : throw AuditProblem.NotFound($"There is no asset {id} in this campaign.");

    /// <summary>Checks and saves one result.</summary>
    internal static async Task SaveResultAsync(
        AuditCampaign campaign, CampaignAsset asset, VerificationInput input, LocationDirectory places, bool needPhoto, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        if (asset.IsExtra) throw AuditProblem.Conflict($"{asset.Key} isn't in the register; change it as a found asset.");
        NeedCheckable(campaign, asset, updater);
        if (needPhoto && AuditText.Same(input.Status, AuditStatuses.Variance) && (input.Evidence ?? asset.Evidence).Count == 0) throw AuditProblem.Invalid("Evidence", "Add a photo: the audit settings require one for every variance");
        VerificationRules.Record(asset, input, places, service.Caller.UserName, service.Now);
        if (!await rows.SaveAsync(asset, cancellationToken)) throw AuditProblem.Changed();
    }

    private static async Task<LocationDirectory> PlacesAsync(bool needed, CampaignService service, CancellationToken cancellationToken) =>
        needed ? (await service.RegisterAsync(cancellationToken)).Places : new LocationDirectory([]);

    private static async Task<VerificationResponse> RecordAsync(
        string code, string id, VerificationInput input, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, IEventLogger log, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        NeedOpen(campaign, service);
        var asset = Find(await service.AssetsAsync(campaign, cancellationToken), id);
        var places = await PlacesAsync(AuditText.Clean(input.FoundLocation) is not null || AuditText.Clean(input.FoundLocationId) is not null, service, cancellationToken);

        // The time of the check is the server's; only an offline check-in brings its own.
        await SaveResultAsync(campaign, asset, input with { VerifiedOn = null }, places, (await service.SettingsAsync(cancellationToken)).PhotoEvidence, service, updater, rows, cancellationToken);
        await log.LogDetailedAsync("AuditResult", asset.Id, $"{campaign.Code} {RegisterUpdater.Label(asset)}", EventAction.Updated, asset.AuditStatus, cancellationToken);
        await service.AfterCheckAsync(campaign, cancellationToken);
        return Response(asset);
    }

    private static async Task<BulkResult> BulkVerifyAsync(
        string code, BulkVerifyRequest request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        if (request.Ids is not { Count: > 0 and <= 5000 } ids) throw AuditProblem.Invalid("Ids", "Choose 1 to 5000 assets");
        var campaign = await service.GetAsync(code, cancellationToken);
        NeedOpen(campaign, service);
        var assets = await service.AssetsAsync(campaign, cancellationToken);
        var chosen = ids.Select(id => Find(assets, id)).DistinctBy(a => a.Id).ToList();
        var places = new LocationDirectory([]);
        var result = await CampaignService.ForEachAsync(chosen, async asset =>
        {
            await SaveResultAsync(campaign, asset, new VerificationInput(AuditStatuses.Verified, asset.Remarks), places, false, service, updater, rows, cancellationToken);
            return null;
        }, cancellationToken);
        await service.LogAsync(campaign, EventAction.Updated, $"{AuditText.Count(result.Done, "asset")} marked as verified", cancellationToken);
        await service.AfterCheckAsync(campaign, cancellationToken);
        return result;
    }

    private static async Task ApplyAsync(ExtraRequest request, CampaignAsset asset, CampaignService service, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Short(string? value, string field, int max)
        {
            if (AuditText.Clean(value)?.Length > max) errors[field] = [$"{field} can be at most {max} characters"];
        }

        Short(request.Name, "Name", 200);
        Short(request.Category, "Category", 200);
        Short(request.AssetType, "AssetType", 200);
        Short(request.Tag, "Tag", 100);
        Short(request.Serial, "Serial", 100);
        Short(request.Location, "Location", 300);
        Short(request.Condition, "Condition", 100);
        Short(request.Remarks, "Remarks", AuditText.MaxText);
        if (AuditText.Clean(request.Name) is null) errors["Name"] = ["Name is required"];
        if (request.Qty is <= 0 or > 1_000_000 or double.NaN) errors["Qty"] = ["Give a quantity above 0"];
        VerificationRules.CheckEvidence(request.Evidence, errors);
        if (errors.Count > 0) throw AuditProblem.Invalid(errors);
        var register = await service.RegisterAsync(cancellationToken);
        foreach (var number in new[] { request.Serial, request.Tag }.Select(AuditText.Clean).OfType<string>())
        {
            if (Registered(register, number) is { } known) throw AuditProblem.Conflict($"{number} is already in the register as {known.RegistrationId} ({known.Name}).");
        }

        asset.Name = request.Name!.Trim();
        asset.Category = AuditText.Clean(request.Category);
        asset.AssetType = AuditText.Clean(request.AssetType);
        asset.AssetTag = AuditText.Clean(request.Tag);
        asset.Serial = AuditText.Clean(request.Serial);
        asset.Remarks = AuditText.Clean(request.Remarks);
        if (request.Evidence is not null) asset.Evidence = VerificationRules.Evidence(request.Evidence);
        VerificationRules.RecordExtra(asset, request.Location, null, request.Condition, request.Qty, register.Places.Find(request.LocationId, request.Location), service.Caller.UserName, service.Now);
        if (!service.Caller.Sees(asset)) throw AuditProblem.Forbidden("Your role doesn't cover that site or category.");
    }

    /// <summary>Adds an asset that isn't in the register under the campaign's next F- key.</summary>
    internal static async Task<CampaignAsset> InsertExtraAsync(AuditCampaign campaign, ExtraRequest request, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        if (campaign.Status != CampaignStatuses.InProgress) throw AuditProblem.Conflict($"Verification of {campaign.Code} is completed.");
        var asset = new CampaignAsset { CampaignId = campaign.Id, ClientId = campaign.ClientId, TenantId = campaign.TenantId, CreatedBy = service.Caller.UserName, CreatedAt = service.Now };
        await ApplyAsync(request, asset, service, cancellationToken);
        for (var attempt = 0; ; attempt++)
        {
            var existing = (await rows.GetAsync(campaign.Id, cancellationToken)).Where(a => a.IsExtra).ToList();
            if (asset.Serial is not null && existing.Any(a => AuditText.Same(a.Serial, asset.Serial))) throw AuditProblem.Conflict($"Serial number {asset.Serial} has already been added to this campaign.");
            asset.Key = $"F-{existing.Select(a => int.Parse(a.Key[2..])).DefaultIfEmpty().Max() + 1:D4}";
            try
            {
                await rows.CreateAsync(asset, cancellationToken);
                return asset;
            }
            catch (MongoDB.Driver.MongoWriteException exception) when (exception.WriteError.Category == MongoDB.Driver.ServerErrorCategory.DuplicateKey && attempt < 5)
            {
                // Somebody took the key in between: use the next one.
            }
        }
    }

    private static async Task<IResult> AddExtraAsync(string code, ExtraRequest request, CampaignService service, CampaignAssetRepository rows, IEventLogger log, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        NeedOpen(campaign, service);
        var asset = await InsertExtraAsync(campaign, request, service, rows, cancellationToken);
        await log.LogDetailedAsync("AuditResult", asset.Id, $"{campaign.Code} {asset.Key}", EventAction.Created, "Found, not in the register", cancellationToken);
        return Results.Created($"{AssetAuditModule.Route}/verification/{campaign.Code}/lookup?q={asset.Key}", Response(asset));
    }

    private static async Task<(AuditCampaign, CampaignAsset)> EditableExtraAsync(string code, string key, CampaignService service, RegisterUpdater updater, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        NeedOpen(campaign, service);
        var asset = Find(await service.AssetsAsync(campaign, cancellationToken), key);
        if (!asset.IsExtra) throw AuditProblem.Conflict($"{key} is in the register; record a result for it instead.");
        if (asset.RegistrationId is not null) throw AuditProblem.Conflict($"{asset.Key} has already been added to the register as {asset.RegistrationId}.");
        NeedCheckable(campaign, asset, updater);
        return (campaign, asset);
    }

    private static async Task<VerificationResponse> UpdateExtraAsync(
        string code, string key, ExtraRequest request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var (_, asset) = await EditableExtraAsync(code, key, service, updater, cancellationToken);
        await ApplyAsync(request, asset, service, cancellationToken);
        if (!await rows.SaveAsync(asset, cancellationToken)) throw AuditProblem.Changed();
        return Response(asset);
    }

    private static async Task<IResult> RemoveExtraAsync(
        string code, string key, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, IEventLogger log, CancellationToken cancellationToken)
    {
        var (campaign, asset) = await EditableExtraAsync(code, key, service, updater, cancellationToken);
        asset.IsDeleted = true;
        VerificationRules.Touch(asset, service.Caller.UserName, service.Now);
        if (!await rows.SaveAsync(asset, cancellationToken)) throw AuditProblem.Changed();
        await log.LogAsync("AuditResult", asset.Id, $"{campaign.Code} {asset.Key}", EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    /// <summary>Reserves the campaign for offline work and returns all its assets.</summary>
    private static async Task<object> CheckOutAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        NeedOpen(campaign, service);
        if (campaign.Status != CampaignStatuses.InProgress) throw AuditProblem.Conflict($"{campaign.Code} is completed.");
        if (campaign.CheckedOutBy is null)
        {
            (campaign.CheckedOutBy, campaign.CheckedOutAt) = (service.Caller.UserName, service.Now);
            await service.SaveAsync(campaign, cancellationToken);
            await service.LogAsync(campaign, EventAction.Updated, "Checked out for offline verification", cancellationToken);
        }

        return new { Campaign = campaign.Code, campaign.CheckedOutBy, campaign.CheckedOutAt, Assets = (await service.AssetsAsync(campaign, cancellationToken)).Select(Response) };
    }

    /// <summary>
    /// Saves the results collected offline and releases the campaign. While a result is refused the campaign stays
    /// checked out, so it can be corrected and sent again. Someone who may approve can release another's check-out.
    /// </summary>
    private static async Task<object> CheckInAsync(
        string code, CheckInRequest? request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.CheckedOutBy is not { } holder) throw AuditProblem.Conflict($"{campaign.Code} isn't checked out.");
        var results = request?.Results ?? [];
        if (results.Count > 5000) throw AuditProblem.Invalid("Results", "At most 5000 results at a time");
        if (!AuditText.Same(holder, service.Caller.UserName) && (results.Count > 0 || !service.Caller.May(A360Actions.Approve)))
        {
            throw AuditProblem.Conflict($"{campaign.Code} is checked out by {holder}, who has to check it in.");
        }

        var assets = await service.AssetsAsync(campaign, cancellationToken);
        var chosen = new Dictionary<string, (CampaignAsset Asset, CheckInResult Result)>();
        var unknown = new List<BulkMessage>();
        foreach (var result in results)
        {
            try
            {
                // The last result for an asset counts.
                var asset = Find(assets, result?.Id);
                chosen[asset.Id] = (asset, result!);
            }
            catch (AuditProblem problem)
            {
                unknown.Add(new BulkMessage(result?.Id ?? "", result?.Id ?? "", problem.Message));
            }
        }

        var places = await PlacesAsync(results.Any(r => AuditText.Clean(r?.FoundLocation) is not null || AuditText.Clean(r?.FoundLocationId) is not null), service, cancellationToken);
        var needPhoto = (await service.SettingsAsync(cancellationToken)).PhotoEvidence;
        var saved = await CampaignService.ForEachAsync([.. chosen.Values.Select(c => c.Asset)], async asset =>
        {
            await SaveResultAsync(campaign, asset, chosen[asset.Id].Result.Input(), places, needPhoto, service, updater, rows, cancellationToken);
            return null;
        }, cancellationToken);
        var failed = saved.Failed.Concat(unknown).ToList();
        if (failed.Count == 0)
        {
            (campaign.CheckedOutBy, campaign.CheckedOutAt) = (null, null);
            await service.SaveAsync(campaign, cancellationToken);
        }

        await service.LogAsync(campaign, EventAction.Updated, $"Offline results: {saved.Done} saved, {failed.Count} refused", cancellationToken);
        await service.AfterCheckAsync(campaign, cancellationToken);
        return new { saved.Done, Failed = failed, campaign.CheckedOutBy };
    }
}
