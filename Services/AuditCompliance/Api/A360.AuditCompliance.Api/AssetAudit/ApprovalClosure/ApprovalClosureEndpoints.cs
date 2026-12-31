using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.AuditCompliance.Api.AssetAudit.ApprovalClosure;

public sealed record DecisionRequest(List<string>? Ids, string? Status, string? Remarks);

public sealed record ProposedActionRequest(string? Action);

public sealed record ClosureRequest(string? Remarks);

public sealed record ApprovalFilter(string? Tab, string? Search, string? Variance, string? Status, string? Location, string? Category);

public sealed record ApprovalCard(
    string Id, string Name, string Type, string Start, string End, string? PreparedBy, string? Approvers, int TotalAssets, int Matched, int Variance, int NotFound, int FoundNotInSystem, int NotChecked,
    int Pending, int Approved, int Rework, int Rejected, string State, string? Remarks, string? ClosedBy, DateTime? ClosedOn);

public sealed record ApprovalRow(
    string Id, string AssetId, string? Tag, string Name, string? AssetType, string Variance, string Remark, string Action, IReadOnlyList<string> Actions, string Status, string? Category, string? Location,
    string? Resolution, string? DecidedBy, DateTime? DecidedOn, string? RegisterState, string? RegisterMessage);

/// <param name="Register">What became of the register updates; null when the settings leave the register alone.</param>
public sealed record ClosureResponse(ApprovalCard Campaign, BulkResult? Register);

public static class ApprovalClosureEndpoints
{
    public static void MapApprovalClosure(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/approvals").WithTags("Asset Audit › Approval / Closure");
        group.MapGet("", OpenAsync);
        group.MapGet("/closed", ClosedAsync);
        group.MapGet("/actions", () => ApprovalRules.Actions);
        group.MapGet("/{code}", async (string code, CampaignService service, CancellationToken token) => await CardAsync(await service.GetAsync(code, token), service, token));
        group.MapGet("/{code}/items", ItemsAsync);
        group.MapGet("/{code}/export", ExportAsync).LogsExport(CampaignService.EntityType, "Audit approval");
        group.MapPut("/{code}/items/{id}/action", SetActionAsync);
        group.MapPost("/{code}/items/decision", DecideAsync);
        group.MapPost("/{code}/approve", ApproveAsync);
        group.MapPost("/{code}/reject", RejectAsync);
        group.MapPost("/{code}/resubmit", ResubmitAsync);
        group.MapPost("/{code}/register-updates/approve", RetryRegisterAsync);
    }

    private static ApprovalCard Card(AuditCampaign c, IReadOnlyCollection<CampaignAsset> assets)
    {
        int Recon(string status) => assets.Count(a => a.ReconStatus == status);
        int Approval(string status) => assets.Count(a => a.ApprovalStatus == status);
        return new ApprovalCard(c.Code, c.Name, c.Type, AuditText.Day(c.Start), AuditText.Day(c.End), c.Owner ?? c.CreatedBy, c.Approvers, assets.Count, Recon(ReconStatuses.Matched), Recon(ReconStatuses.Variance),
            Recon(ReconStatuses.NotFound), Recon(ReconStatuses.FoundExtra), assets.Count(a => a.AuditStatus == AuditStatuses.NotChecked), Approval(ApprovalStatuses.Pending), Approval(ApprovalStatuses.Approved),
            Approval(ApprovalStatuses.Rework), Approval(ApprovalStatuses.Rejected), c.ClosureState, c.ClosureRemarks, c.ClosedBy, c.ClosedAt);
    }

    private static async Task<ApprovalCard> CardAsync(AuditCampaign campaign, CampaignService service, CancellationToken cancellationToken) =>
        Card(campaign, await service.AssetsAsync(campaign, cancellationToken));

    private static ApprovalRow Row(CampaignAsset a) => new(
        a.Id, a.RegistrationId ?? a.Key, a.AssetTag, a.Name, a.AssetType, ApprovalRules.TypeOf(a), ApprovalRules.Remark(a), a.ProposedAction ?? ApprovalRules.ActionsFor(a)[0], ApprovalRules.ActionsFor(a),
        a.ApprovalStatus!, a.Category, a.System?.Location ?? a.Audit?.Location, a.Resolution, a.DecidedBy, a.DecidedOn, a.Register?.State, a.Register?.Message);

    /// <summary>Completed campaigns that aren't closed.</summary>
    private static async Task<object> OpenAsync(CampaignService service, CancellationToken cancellationToken)
    {
        var cards = new List<ApprovalCard>();
        foreach (var campaign in (await service.ListAsync(cancellationToken)).Where(c => c.Status == CampaignStatuses.Completed && c.ClosureState != ClosureStates.Closed).OrderBy(c => c.CompletedAt))
        {
            cards.Add(await CardAsync(campaign, service, cancellationToken));
        }

        return cards;
    }

    private static async Task<object> ClosedAsync(string? from, string? to, CampaignService service, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var (first, last) = (AuditText.Date(from, "from", errors), AuditText.Date(to, "to", errors));
        if (errors.Count > 0) throw AuditProblem.Invalid(errors);
        return (await service.ListAsync(cancellationToken)).Where(c => c.ClosureState == ClosureStates.Closed && (first is null || c.ClosedAt >= first) && (last is null || c.ClosedAt < last.Value.AddDays(1)))
            .OrderByDescending(c => c.ClosedAt).Select(c => new
            {
                Id = c.Code, c.Name, Start = AuditText.Day(c.Start), End = AuditText.Day(c.End), Assets = c.ClosedAssets, Matched = c.ClosedMatched, Variances = c.ClosedVariances, ClosedOn = c.ClosedAt, c.ClosedBy
            }).ToList();
    }

    private static async Task<List<ApprovalRow>> FilterAsync(string code, ApprovalFilter filter, CampaignService service, CancellationToken cancellationToken)
    {
        var tab = AuditText.Clean(filter.Tab)?.ToLowerInvariant();
        var (variance, status, location, category, search) = (AuditText.Wanted(filter.Variance), AuditText.Wanted(filter.Status), AuditText.Wanted(filter.Location), AuditText.Wanted(filter.Category), AuditText.Clean(filter.Search));
        return [.. (await service.AssetsAsync(await service.GetAsync(code, cancellationToken), cancellationToken)).Where(a => a.ApprovalStatus is not null).Select(Row)
            .Where(r => tab switch
            {
                null or "all" => true,
                "pending" => r.Status == ApprovalStatuses.Pending,
                "approved" => r.Status == ApprovalStatuses.Approved,
                "rework" => r.Status is ApprovalStatuses.Rework or ApprovalStatuses.Rejected,
                _ => throw AuditProblem.Invalid("tab", "Tab must be all, pending, approved or rework")
            })
            .Where(r => (variance is null || AuditText.Same(r.Variance, variance)) && (status is null || AuditText.Same(r.Status, status)) && (category is null || AuditText.Same(r.Category, category))
                && (location is null || r.Location?.Contains(location, StringComparison.OrdinalIgnoreCase) == true)
                && (search is null || new[] { r.AssetId, r.Tag, r.Name, r.Remark }.Any(v => v?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)))];
    }

    private static async Task<object> ItemsAsync(string code, [AsParameters] ApprovalFilter filter, int? page, int? pageSize, CampaignService service, CancellationToken cancellationToken)
    {
        var found = await FilterAsync(code, filter, service, cancellationToken);
        var (shown, current, size) = AuditText.Page(found, page, pageSize, 10);
        return new { Rows = shown, Total = found.Count, Page = current, PageSize = size };
    }

    private static async Task<IResult> ExportAsync(string code, [AsParameters] ApprovalFilter filter, string? codes, CampaignService service, CancellationToken cancellationToken)
    {
        var wanted = AuditText.Set(codes);
        return AuditText.Csv($"audit-approval-{code.Trim().ToUpperInvariant()}", ["Asset ID", "Asset Name", "Variance Type", "Audit Remark", "Proposed Action", "Approval Status", "Category", "Location"],
            (await FilterAsync(code, filter, service, cancellationToken)).Where(r => wanted.Count == 0 || wanted.Contains(r.AssetId)).Select(r => new object?[] { r.AssetId, r.Name, r.Variance, r.Remark, r.Action, r.Status, r.Category, r.Location }));
    }

    private static async Task<AuditCampaign> PendingAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.Status != CampaignStatuses.Completed) throw AuditProblem.Conflict($"{campaign.Code} is still {service.StatusOf(campaign).ToLowerInvariant()}. Complete it first.");
        return campaign.ClosureState == ClosureStates.Pending ? campaign : throw AuditProblem.Conflict($"{campaign.Code} is already {campaign.ClosureState.ToLowerInvariant()}.");
    }

    private static async Task<string?> RemarksAsync(string? remarks, CampaignService service, CancellationToken cancellationToken)
    {
        var text = AuditText.Clean(remarks);
        if (text?.Length > AuditText.MaxNotes) throw AuditProblem.Invalid("Remarks", $"Remarks can be at most {AuditText.MaxNotes} characters");
        if (text is null && (await service.SettingsAsync(cancellationToken)).RequireRemarks) throw AuditProblem.Invalid("Remarks", "Remarks are required for every decision");
        return text;
    }

    private static CampaignAsset Item(IEnumerable<CampaignAsset> assets, string id) =>
        assets.FirstOrDefault(a => a.ApprovalStatus is not null && (a.Id == id || AuditText.Same(a.RegistrationId, id) || AuditText.Same(a.Key, id))) ?? throw AuditProblem.NotFound($"There is no variance {id} in this campaign.");

    private static async Task<ApprovalRow> SetActionAsync(
        string code, string id, ProposedActionRequest request, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var asset = Item(await service.AssetsAsync(await PendingAsync(code, service, cancellationToken), cancellationToken), id);
        var action = AuditText.Option(ApprovalRules.ActionsFor(asset), request.Action) ?? throw AuditProblem.Invalid("Action", $"Action must be one of {string.Join(", ", ApprovalRules.ActionsFor(asset))}");
        if (asset.ApprovalStatus != ApprovalStatuses.Pending) throw AuditProblem.Conflict($"{RegisterUpdater.Label(asset)} is {asset.ApprovalStatus!.ToLowerInvariant()}; move it back to pending to change the action.");
        if (updater.IsBusy(asset) || asset.Register?.State == RegisterStates.Applied) throw AuditProblem.Conflict($"The register was already changed for {RegisterUpdater.Label(asset)} in Reconciliation.");
        asset.ProposedAction = action;
        VerificationRules.Touch(asset, service.Caller.UserName, service.Now);
        return await rows.SaveAsync(asset, cancellationToken) ? Row(asset) : throw AuditProblem.Changed();
    }

    /// <summary>Approve, send back for rework, reject, or move back to pending.</summary>
    private static async Task<BulkResult> DecideAsync(string code, DecisionRequest request, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        service.Caller.Need(A360Actions.Approve);
        var status = AuditText.Option(ApprovalStatuses.All, request.Status) ?? throw AuditProblem.Invalid("Status", $"Status must be one of {string.Join(", ", ApprovalStatuses.All)}");
        if (request.Ids is not { Count: > 0 and <= 5000 } ids) throw AuditProblem.Invalid("Ids", "Choose 1 to 5000 variances");
        var remarks = status == ApprovalStatuses.Pending ? AuditText.Clean(request.Remarks) : await RemarksAsync(request.Remarks, service, cancellationToken);
        var campaign = await PendingAsync(code, service, cancellationToken);
        var assets = await service.AssetsAsync(campaign, cancellationToken);
        var result = await CampaignService.ForEachAsync([.. ids.Select(id => Item(assets, id)).DistinctBy(a => a.Id)], async asset =>
        {
            asset.ApprovalStatus = status;
            var decided = status != ApprovalStatuses.Pending;
            asset.DecidedBy = decided ? service.Caller.UserName : null;
            asset.DecidedOn = decided ? service.Now : null;
            VerificationRules.Touch(asset, service.Caller.UserName, service.Now);
            return await rows.SaveAsync(asset, cancellationToken) ? null : throw AuditProblem.Changed();
        }, cancellationToken);
        var action = status switch { ApprovalStatuses.Approved => EventAction.Approved, ApprovalStatuses.Rejected => EventAction.Rejected, _ => EventAction.Updated };
        await service.LogAsync(campaign, action, $"{AuditText.Count(result.Done, "variance")}: {status}" + (remarks is null ? "" : $" · {remarks}"), cancellationToken);
        return result;
    }

    /// <summary>Approves what is still pending, closes the campaign and carries the approved actions over to the register.</summary>
    private static async Task<ClosureResponse> ApproveAsync(
        string code, ClosureRequest? request, CampaignService service, RegisterUpdater updater, AuditNotifier notifier, CampaignAssetRepository rows, ILogger<CampaignService> logger, CancellationToken cancellationToken)
    {
        service.Caller.Need(A360Actions.Approve);
        service.NeedWholeCampaign();
        var remarks = await RemarksAsync(request?.Remarks, service, cancellationToken);
        var campaign = await PendingAsync(code, service, cancellationToken);
        var assets = await service.AssetsAsync(campaign, cancellationToken);
        if (assets.Count(a => a.ApprovalStatus == ApprovalStatuses.Rework) is > 0 and var rework) throw AuditProblem.Conflict($"{AuditText.Count(rework, "variance is", "variances are")} still being reworked. Check them again, or decide on them, before closing.");
        if (assets.Any(updater.IsBusy)) throw AuditProblem.Conflict("The register is being updated for this campaign right now. Try again in a moment.");
        (campaign.ClosureState, campaign.ClosureRemarks, campaign.ClosedBy, campaign.ClosedAt) = (ClosureStates.Closed, remarks, service.Caller.UserName, service.Now);
        campaign.ClosedAssets = assets.Count;
        campaign.ClosedMatched = assets.Count(a => a.ReconStatus == ReconStatuses.Matched);
        campaign.ClosedVariances = assets.Count(a => a.ApprovalStatus is not null);

        // Closed first, so nobody can decide or close a second time while the rest is carried out.
        await service.SaveAsync(campaign, cancellationToken);
        await service.LogAsync(campaign, EventAction.Approved, "Approved and closed" + (remarks is null ? "" : $" · {remarks}"), CancellationToken.None);
        var register = await FinishClosingAsync(campaign, service, updater, rows, false, CancellationToken.None);
        var settings = await service.SettingsAsync(CancellationToken.None);
        if (settings.NotifyOwners)
        {
            try
            {
                await notifier.VariancesApprovedAsync(campaign, (await service.AssetsAsync(campaign, CancellationToken.None)).Where(a => a.ApprovalStatus == ApprovalStatuses.Approved), CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Telling the asset owners about {Campaign} failed; it is closed all the same.", campaign.Code);
            }
        }

        return new ClosureResponse(await CardAsync(campaign, service, CancellationToken.None), register);
    }

    /// <summary>Safe to repeat: what is already in the register isn't sent again.</summary>
    private static async Task<BulkResult?> FinishClosingAsync(AuditCampaign campaign, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, bool always, CancellationToken cancellationToken)
    {
        await rows.ApprovePendingAsync(campaign.Id, campaign.ClosedBy, campaign.ClosedAt ?? service.Now, cancellationToken);
        if (!always && !(await service.SettingsAsync(cancellationToken)).AutoAdjust) return null;
        var due = (await service.AssetsAsync(campaign, cancellationToken)).Where(a => a.ApprovalStatus == ApprovalStatuses.Approved && a.ProposedAction != ApprovalRules.NoAction
            && a.Register?.State is not (RegisterStates.Applied or RegisterStates.Manual)).ToList();
        if (due.Count == 0) return new BulkResult(0, [], []);
        var register = await service.RegisterAsync(cancellationToken);
        var result = await CampaignService.ForEachAsync(due, async asset =>
        {
            var update = await updater.ApplyAsync(campaign.Code, asset, asset.ProposedAction ?? ApprovalRules.ActionsFor(asset)[0], register, null, cancellationToken);
            return update.State == RegisterStates.Failed ? throw AuditProblem.Conflict(update.Message ?? "The register wasn't changed.") : update.Message;
        }, cancellationToken);
        await service.LogAsync(campaign, EventAction.Updated, $"Register: {result.Done} carried out, {result.Failed.Count} failed", cancellationToken);
        return result;
    }

    /// <summary>For a closed campaign: carries out the register updates that failed or were left out.</summary>
    private static async Task<ClosureResponse> RetryRegisterAsync(string code, CampaignService service, RegisterUpdater updater, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        service.Caller.Need(A360Actions.Approve);
        service.NeedWholeCampaign();
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.ClosureState != ClosureStates.Closed) throw AuditProblem.Conflict($"{campaign.Code} isn't closed yet.");
        var register = await FinishClosingAsync(campaign, service, updater, rows, true, CancellationToken.None);
        return new ClosureResponse(await CardAsync(campaign, service, CancellationToken.None), register);
    }

    private static async Task<ApprovalCard> RejectAsync(string code, ClosureRequest? request, CampaignService service, CancellationToken cancellationToken)
    {
        service.Caller.Need(A360Actions.Approve);
        service.NeedWholeCampaign();
        var remarks = await RemarksAsync(request?.Remarks, service, cancellationToken);
        var campaign = await PendingAsync(code, service, cancellationToken);
        (campaign.ClosureState, campaign.ClosureRemarks) = (ClosureStates.Rejected, remarks);
        await service.SaveAsync(campaign, cancellationToken);
        await service.LogAsync(campaign, EventAction.Rejected, remarks, cancellationToken);
        return await CardAsync(campaign, service, cancellationToken);
    }

    /// <summary>Puts a rejected campaign up for approval again.</summary>
    private static async Task<ApprovalCard> ResubmitAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.ClosureState != ClosureStates.Rejected) throw AuditProblem.Conflict($"Only a rejected campaign can be submitted again; {campaign.Code} is {campaign.ClosureState.ToLowerInvariant()}.");
        campaign.ClosureState = ClosureStates.Pending;
        await service.SaveAsync(campaign, cancellationToken);
        await service.LogAsync(campaign, EventAction.Submitted, null, cancellationToken);
        return await CardAsync(campaign, service, cancellationToken);
    }
}
