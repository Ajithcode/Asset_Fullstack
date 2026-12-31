using System.Globalization;
using A360.AuditCompliance.Api.AssetAudit.PhysicalVerification;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.AuditCompliance.Api.AssetAudit.Reconciliation;

/// <param name="Campaign">Only this campaign; without it every campaign that isn't closed.</param>
public sealed record ReconFilter(string? Campaign, string? Tab, string? Status, string? Location, string? Category, string? Search);

/// <param name="Action">Update System, Create New Asset, Mark as Missing or Keep as Is; without it the usual one for each asset's status.</param>
public sealed record ResolveRequest(string? Action, string? Remarks);

public sealed record BulkResolveRequest(List<string>? Ids, string? Action, string? Remarks);

public sealed record AutoReconcileRequest(string? Campaign);

public sealed record SystemSide(double Qty, string? Location, string? Condition, string? Status, string? Owner);

public sealed record AuditSide(double Qty, string? Location, string? Condition, string? VerifiedBy, DateTime? VerifiedOn);

public sealed record ReconResponse(
    string Id, string Key, string Campaign, string? AssetId, string? Tag, string Name, string? Category, string? AssetType, SystemSide? System, AuditSide? Audit, string Status, string? Variance,
    string? Resolution, string? Remarks, string? ReconciledBy, DateTime? ReconciledOn, string? RegisterState, string? RegisterMessage, string DefaultAction, IReadOnlyList<string> AllowedActions);

public static class ReconciliationEndpoints
{
    private const string AutoRemark = "Auto-reconciled: location updated from audit record.";

    public static void MapReconciliation(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/reconciliation").WithTags("Asset Audit › Reconciliation");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/export", ExportAsync).LogsExport(CampaignService.EntityType, "Audit reconciliation");
        group.MapGet("/report", ReportAsync).LogsExport(CampaignService.EntityType, "Audit report");
        group.MapGet("/{id}", async (string id, CampaignService service, CampaignAssetRepository rows, CancellationToken token) =>
        {
            var (campaign, asset) = (await FindAsync([id], service, rows, token))[0];
            return Response(asset, campaign);
        });
        group.MapPost("/{id}/resolve", ResolveAsync);
        group.MapPost("/resolve", BulkResolveAsync);
        group.MapPost("/auto", AutoAsync);
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(CampaignService.EntityType, "Audit results");
    }

    private static ReconResponse Response(CampaignAsset a, AuditCampaign campaign) => new(
        a.Id, a.Key, campaign.Code, a.RegistrationId, a.AssetTag, a.Name, a.Category, a.AssetType,
        a.System is { } s ? new SystemSide(s.Qty, s.Location, s.Condition, s.Status, s.Owner) : null,
        a.Audit is { } r ? new AuditSide(r.Qty, r.Location, r.Condition, a.VerifiedBy, a.VerifiedOn) : null,
        a.ReconStatus!, a.Variance, a.Resolution, a.ReconRemarks ?? a.Remarks, a.ReconciledBy, a.ReconciledOn, a.Register?.State, a.Register?.Message, DefaultFor(a), AllowedFor(a));

    private static string DefaultFor(CampaignAsset a) => a.ReconStatus switch
    {
        ReconStatuses.Variance => ReconActions.UpdateSystem,
        ReconStatuses.NotFound => ReconActions.MarkMissing,
        ReconStatuses.FoundExtra => ReconActions.CreateAsset,
        _ => ReconActions.KeepAsIs
    };

    private static List<string> AllowedFor(CampaignAsset a)
    {
        var allowed = new List<string>();
        if (a.System is not null && a.ReconStatus != ReconStatuses.NotFound) allowed.Add(ReconActions.UpdateSystem);
        if (a.System is null) allowed.Add(ReconActions.CreateAsset);
        if (a.System is not null) allowed.Add(ReconActions.MarkMissing);
        allowed.Add(ReconActions.KeepAsIs);
        return allowed;
    }

    private static bool IsPending(CampaignAsset a) => a.Resolution is null && a.ReconStatus != ReconStatuses.Matched;

    /// <summary>The checked assets of the campaign, or of all open ones, that the caller may see.</summary>
    private static async Task<List<(AuditCampaign Campaign, CampaignAsset Asset)>> CheckedAsync(string? code, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        List<AuditCampaign> campaigns = AuditText.Wanted(code) is { } one
            ? [await service.GetAsync(one, cancellationToken)]
            : [.. (await service.ListAsync(cancellationToken)).Where(c => c.StartedAt is not null && c.ClosureState != ClosureStates.Closed)];
        var byId = campaigns.ToDictionary(c => c.Id);
        return [.. (await rows.CheckedAsync(byId.Keys, cancellationToken)).Where(service.Caller.Sees).Select(a => (byId[a.CampaignId], a))
            .OrderBy(x => x.Item1.Code, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.a.IsExtra).ThenBy(x => x.a.Key, StringComparer.Ordinal)];
    }

    private static bool Matches(CampaignAsset a, string? wanted) => wanted?.ToLowerInvariant() switch
    {
        null => true,
        "pending" or "pending reconciliation" => IsPending(a),
        "reconciled" => a.Resolution is not null,
        "found" => a.ReconStatus == ReconStatuses.FoundExtra,
        _ => AuditText.Same(a.ReconStatus, wanted)
    };

    private static async Task<List<ReconResponse>> FilterAsync(ReconFilter filter, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var (location, category, search) = (AuditText.Wanted(filter.Location), AuditText.Wanted(filter.Category), AuditText.Clean(filter.Search));
        return [.. (await CheckedAsync(filter.Campaign, service, rows, cancellationToken))
            .Where(x => Matches(x.Asset, AuditText.Wanted(filter.Tab)) && Matches(x.Asset, AuditText.Wanted(filter.Status)))
            .Where(x => location is null || new[] { x.Asset.SiteName, x.Asset.System?.Location, x.Asset.Audit?.Location }.Any(l => l?.Contains(location, StringComparison.OrdinalIgnoreCase) == true))
            .Where(x => category is null || AuditText.Same(x.Asset.Category, category))
            .Where(x => search is null || new[] { x.Asset.RegistrationId, x.Asset.AssetTag, x.Asset.Key, x.Asset.Name, x.Asset.Serial }.Any(v => v?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .Select(x => Response(x.Asset, x.Campaign))];
    }

    private static async Task<object> ListAsync([AsParameters] ReconFilter filter, int? page, int? pageSize, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var found = await FilterAsync(filter, service, rows, cancellationToken);
        var (shown, current, size) = AuditText.Page(found, page, pageSize, 10);
        return new { Rows = shown, Total = found.Count, Page = current, PageSize = size };
    }

    private sealed record Measure(string Name, int Count, double Share);

    private static async Task<List<Measure>> MeasuresAsync(string? campaign, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var assets = (await CheckedAsync(campaign, service, rows, cancellationToken)).Select(x => x.Asset).ToList();
        Measure Of(string name, int count) => new(name, count, assets.Count == 0 ? 0 : Math.Round(100.0 * count / assets.Count, 1));
        return
        [
            Of("Total Audited Assets", assets.Count), .. ReconStatuses.All.Select(s => Of(s, assets.Count(a => a.ReconStatus == s))),
            Of("Reconciled", assets.Count(a => a.Resolution is not null)), Of("Pending Reconciliation", assets.Count(IsPending))
        ];
    }

    private static async Task<object> SummaryAsync(string? campaign, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken) =>
        await MeasuresAsync(campaign, service, rows, cancellationToken);

    private static async Task<IResult> ReportAsync(string? campaign, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken) =>
        AuditText.Csv("audit-report", ["Measure", "Count", "Share"], (await MeasuresAsync(campaign, service, rows, cancellationToken))
            .Select(m => new object?[] { m.Name, m.Count, m.Share.ToString("0.#", CultureInfo.InvariantCulture) + "%" }));

    private static async Task<IResult> ExportAsync([AsParameters] ReconFilter filter, string? codes, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var wanted = AuditText.Set(codes);
        return AuditText.Csv("reconciliation", ["Asset ID", "Asset Name", "Category", "System Qty", "System Location", "Audit Qty", "Audit Location", "Status", "Variance", "Resolution", "Remarks"],
            (await FilterAsync(filter, service, rows, cancellationToken)).Where(r => wanted.Count == 0 || wanted.Contains(r.Id)).Select(r => new object?[]
                { r.AssetId, r.Name, r.Category, r.System?.Qty, r.System?.Location, r.Audit?.Qty, r.Audit?.Location, r.Status, r.Variance, r.Resolution, r.Remarks }));
    }

    /// <summary>The rows with their campaigns; an id that isn't there (or not visible) ends the request.</summary>
    private static async Task<List<(AuditCampaign Campaign, CampaignAsset Asset)>> FindAsync(IReadOnlyCollection<string> ids, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var campaigns = (await service.ListAsync(cancellationToken)).ToDictionary(c => c.Id);
        var found = (await rows.ByIdsAsync(ids, cancellationToken)).Where(a => a.ReconStatus is not null && campaigns.ContainsKey(a.CampaignId) && service.Caller.Sees(a)).ToDictionary(a => a.Id);
        return [.. ids.Distinct().Select(id => found.TryGetValue(id, out var asset) ? (campaigns[asset.CampaignId], asset) : throw AuditProblem.NotFound($"There is no checked asset {id}."))];
    }

    /// <summary>Carries the action out; returns what is left to do by hand, if anything.</summary>
    private static async Task<string?> ResolveOneAsync(
        AuditCampaign campaign, CampaignAsset asset, string? requested, string? remarks, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var action = requested ?? DefaultFor(asset);
        if (campaign.ClosureState == ClosureStates.Closed) throw AuditProblem.Conflict($"{campaign.Code} is closed.");
        if (asset.ApprovalStatus is ApprovalStatuses.Approved or ApprovalStatuses.Rejected or ApprovalStatuses.Rework) throw AuditProblem.Conflict($"{RegisterUpdater.Label(asset)} has already been decided on in Approval / Closure ({asset.ApprovalStatus}).");
        if (!AllowedFor(asset).Contains(action)) throw AuditProblem.Conflict($"\"{action}\" isn't possible for an asset that is {asset.ReconStatus}.");
        if (asset.Resolution is { } done && asset.Register is { State: RegisterStates.Applied or RegisterStates.Applying }) throw AuditProblem.Conflict($"{RegisterUpdater.Label(asset)} has already been reconciled ({done}) and the register was changed.");
        void Resolve(CampaignAsset a)
        {
            a.Resolution = action;
            a.ReconRemarks = remarks;
            (a.ReconciledBy, a.ReconciledOn) = (service.Caller.UserName, service.Now);
            if (a.ApprovalStatus is not null) a.ProposedAction = ApprovalRules.ProposalFor(a, action);
            VerificationRules.Touch(a, service.Caller.UserName, service.Now);
        }

        if (action == ReconActions.KeepAsIs)
        {
            if (updater.IsBusy(asset)) throw AuditProblem.Conflict($"{RegisterUpdater.Label(asset)} is being updated in the register right now. Try again in a moment.");
            Resolve(asset);
            asset.Register = null;
            if (!await rows.SaveAsync(asset, cancellationToken)) throw AuditProblem.Changed();
            return null;
        }

        var update = await updater.ApplyAsync(campaign.Code, asset, action, await service.RegisterAsync(cancellationToken), Resolve, cancellationToken);
        if (update.State == RegisterStates.Failed) throw AuditProblem.Conflict($"The register wasn't changed: {update.Message}");
        return update.Message;
    }

    private static (string? Action, string? Remarks) Read(string? action, string? remarks, CampaignService service)
    {
        service.Caller.Need(A360Actions.Edit);
        var chosen = AuditText.Clean(action) is null ? null : AuditText.Option(ReconActions.All, action) ?? throw AuditProblem.Invalid("Action", $"Action must be one of {string.Join(", ", ReconActions.All)}");
        var text = AuditText.Clean(remarks);
        return text?.Length > AuditText.MaxText ? throw AuditProblem.Invalid("Remarks", $"Remarks can be at most {AuditText.MaxText} characters") : (chosen, text);
    }

    private static async Task<ReconResponse> ResolveAsync(
        string id, ResolveRequest? request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, IEventLogger log, CancellationToken cancellationToken)
    {
        var (action, remarks) = Read(request?.Action, request?.Remarks, service);
        var (campaign, asset) = (await FindAsync([id], service, rows, cancellationToken))[0];
        await ResolveOneAsync(campaign, asset, action, remarks, service, updater, rows, cancellationToken);
        await log.LogDetailedAsync("AuditResult", asset.Id, $"{campaign.Code} {RegisterUpdater.Label(asset)}", EventAction.Updated, $"Reconciled: {asset.Resolution}", cancellationToken);
        return Response(asset, campaign);
    }

    private static async Task<BulkResult> ResolveManyAsync(
        List<(AuditCampaign Campaign, CampaignAsset Asset)> chosen, string? action, string? remarks, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        // Read before the parallel part, which shares it.
        if (chosen.Count > 0) await service.RegisterAsync(cancellationToken);
        var campaigns = chosen.ToDictionary(x => x.Asset.Id, x => x.Campaign);
        var result = await CampaignService.ForEachAsync([.. chosen.Select(x => x.Asset)],
            asset => ResolveOneAsync(campaigns[asset.Id], asset, action, remarks, service, updater, rows, cancellationToken), cancellationToken);
        foreach (var group in chosen.GroupBy(x => x.Campaign.Id))
        {
            await service.LogAsync(group.First().Campaign, EventAction.Updated, $"Reconciled {AuditText.Count(group.Count(x => result.Failed.All(f => f.Id != x.Asset.Id)), "asset")}", cancellationToken);
        }

        return result;
    }

    private static async Task<BulkResult> BulkResolveAsync(BulkResolveRequest request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var (action, remarks) = Read(request.Action, request.Remarks, service);
        if (request.Ids is not { Count: > 0 and <= 1000 } ids) throw AuditProblem.Invalid("Ids", "Choose 1 to 1000 assets");
        return await ResolveManyAsync(await FindAsync(ids, service, rows, cancellationToken), action, remarks, service, updater, rows, cancellationToken);
    }

    /// <summary>Updates the register's location for everything that is only at another place.</summary>
    private static async Task<BulkResult> AutoAsync(AutoReconcileRequest? request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        service.Caller.Need(A360Actions.Edit);
        var moved = (await CheckedAsync(request?.Campaign, service, rows, cancellationToken))
            .Where(x => IsPending(x.Asset) && x.Asset.Variance == VerificationRules.LocationMismatch && x.Asset.ApprovalStatus is ApprovalStatuses.Pending && x.Campaign.ClosureState != ClosureStates.Closed
                && AuditText.Same(x.Asset.System?.Condition, x.Asset.Audit?.Condition)).ToList();
        return await ResolveManyAsync(moved, ReconActions.UpdateSystem, AutoRemark, service, updater, rows, cancellationToken);
    }

    /// <summary>The campaign asked for, else the one in the file's Campaign column, else the only one in progress.</summary>
    private static async Task<AuditCampaign> TargetAsync(string? asked, IReadOnlyList<AuditFileRow> lines, CampaignService service, CancellationToken cancellationToken)
    {
        if (asked is null)
        {
            var named = lines.Select(l => AuditText.Clean(l["Campaign", "Campaign Code"])).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (named.Count > 1) throw AuditProblem.Invalid("campaign", $"The file holds results of {named.Count} campaigns; import one campaign at a time");
            asked = named.SingleOrDefault();
        }

        if (asked is not null) return await service.GetAsync(asked, cancellationToken);
        var open = (await service.ListAsync(cancellationToken)).Where(c => c.Status == CampaignStatuses.InProgress).Take(2).ToList();
        return open.Count == 1 ? open[0] : throw AuditProblem.Invalid("campaign", open.Count == 0
            ? "There is no campaign in progress to import results for" : "Several campaigns are in progress: add a Campaign column with the campaign code to the file");
    }

    /// <summary>
    /// Records audit results from a file. An asset is found by Asset ID, tag or serial number; one the register doesn't
    /// have is added as found. Without a Status column the status follows from the place, condition and quantity.
    /// </summary>
    private static async Task<object> ImportAsync(
        IFormFile? file, string? campaign, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0) throw AuditProblem.Invalid("File", "Choose a file");
        if (file.Length > AuditFile.MaxBytes) throw AuditProblem.Invalid("File", "The file can be at most 10 MB");
        await using var content = file.OpenReadStream();
        var lines = AuditFile.Read(file.FileName, content);
        var target = await TargetAsync(AuditText.Clean(campaign), lines, service, cancellationToken);
        PhysicalVerificationEndpoints.NeedOpen(target, service);
        var register = await service.RegisterAsync(cancellationToken);
        var assets = await service.AssetsAsync(target, cancellationToken);
        var (updated, created, failed) = (0, 0, new List<object>());
        foreach (var line in lines)
        {
            var id = line["Asset ID", "Id", "Asset Tag", "Tag"];
            var serial = line["Serial No.", "Serial", "Serial Number"];
            try
            {
                var place = line["Audit Location", "Found Location"];
                var condition = line["Audit Condition", "Found Condition", "Condition"];
                var remarks = line["Remarks", "Audit Remarks"];
                double? qty = line["Audit Qty", "Found Qty", "Audit Quantity"] is not { } number ? null
                    : double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw AuditProblem.Invalid("Audit Qty", $"\"{number}\" isn't a quantity");
                if (id is null && serial is null && line["Asset Name", "Name"] is null) throw AuditProblem.Invalid("Asset ID", "The row has no asset id, serial number or name");
                bool Is(string? a, string? b, string? c, string? s) => id is not null ? new[] { a, b, c }.Any(v => AuditText.Same(v, id)) : serial is not null && AuditText.Same(s, serial);
                if (assets.FirstOrDefault(a => !a.IsExtra && Is(a.RegistrationId, a.AssetTag, a.Key, a.Serial)) is { } asset)
                {
                    var status = line["Audit Status", "Status"] switch
                    {
                        null => qty == 0 ? AuditStatuses.NotFound : null,
                        { } text when AuditText.Same(text, ReconStatuses.Matched) => AuditStatuses.Verified,
                        { } text => text
                    };
                    var input = new VerificationInput(status, null, null, place, null, condition, qty);
                    status ??= VerificationRules.Compare(asset, input, register.Places).Difference is null ? AuditStatuses.Verified : AuditStatuses.Variance;
                    if (AuditText.Same(status, AuditStatuses.NotChecked)) continue;
                    if (remarks is null && !AuditText.Same(status, AuditStatuses.Verified)) remarks = $"Imported from {file.FileName}"[..Math.Min(14 + file.FileName.Length, AuditText.MaxText)];

                    // A file can't carry photos, so the photo rule doesn't apply here.
                    await PhysicalVerificationEndpoints.SaveResultAsync(target, asset, input with { Status = status, Remarks = remarks }, register.Places, false, service, updater, rows, cancellationToken);
                    updated++;
                }
                else if (register.Assets.FirstOrDefault(a => Is(a.RegistrationId, a.Tag, null, a.Serial)) is { } outside)
                {
                    throw AuditProblem.Conflict($"{outside.RegistrationId} is in the register, but not part of {target.Code}.");
                }
                else
                {
                    // The id is kept as the tag: the register gives its own when the asset is added.
                    if (assets.Any(a => a.IsExtra && Is(a.RegistrationId, a.AssetTag, a.Key, a.Serial))) throw AuditProblem.Conflict($"{id ?? serial} has already been added to this campaign as a found asset.");
                    var request = new ExtraRequest(line["Asset Name", "Name"], line["Category"], line["Asset Type"], id, serial, place ?? line["Location"], null, condition, qty, remarks ?? $"Imported from {file.FileName}", null);
                    assets.Add(await PhysicalVerificationEndpoints.InsertExtraAsync(target, request, service, rows, cancellationToken));
                    created++;
                }
            }
            catch (AuditProblem problem)
            {
                failed.Add(new { Row = line.Line, Asset = id ?? serial, problem.Message });
            }
        }

        await service.LogAsync(target, EventAction.Updated, $"Imported {file.FileName}: {updated} updated, {created} found assets added, {failed.Count} refused", cancellationToken);
        await service.AfterCheckAsync(target, cancellationToken);
        return new { Updated = updated, Created = created, Failed = failed.Count, Errors = failed };
    }
}
