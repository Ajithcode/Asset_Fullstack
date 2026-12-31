using System.Collections.Concurrent;
using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Driver;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <summary>What the four submodules share: finding campaigns, their life cycle and saving changes.</summary>
public sealed class CampaignService(
    AuditCallerAccessor callers, AuditCampaignRepository campaigns, CampaignAssetRepository rows, AuditFindingRepository findings,
    AssetAuditSettingsRepository settings, RegisterSource source, INumberingService numbering, IEventLogger log, TimeProvider clock)
{
    public const string EntityType = "AuditCampaign";
    private RegisterSnapshot? _register;

    public AuditCaller Caller => callers.Caller;

    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public string StatusOf(AuditCampaign campaign) =>
        campaign.Status == CampaignStatuses.InProgress && campaign.End.Date < Now.Date ? CampaignStatuses.Overdue : campaign.Status ?? CampaignStatuses.Draft;

    public static double ProgressOf(AuditCampaign campaign, CampaignCounts counts) => campaign.Status switch
    {
        CampaignStatuses.Completed => 100,
        CampaignStatuses.InProgress => counts.Progress,
        _ => 0
    };

    public Task<IReadOnlyList<AuditCampaign>> ListAsync(CancellationToken cancellationToken) => campaigns.ListAsync(Caller.ClientId, cancellationToken);

    public async Task<AuditCampaign> GetAsync(string code, CancellationToken cancellationToken) =>
        await campaigns.GetByCodeAsync(code, Caller.ClientId, cancellationToken) ?? throw AuditProblem.NotFound($"There is no campaign {code}.");

    /// <summary>The campaign's assets the caller may see.</summary>
    public async Task<List<CampaignAsset>> AssetsAsync(AuditCampaign campaign, CancellationToken cancellationToken) =>
        [.. (await rows.GetAsync(campaign.Id, cancellationToken)).Where(Caller.Sees)];

    public Task<AssetAuditSettings> SettingsAsync(CancellationToken cancellationToken) => settings.GetAsync(Caller.ClientId, cancellationToken);

    public async Task<RegisterSnapshot> RegisterAsync(CancellationToken cancellationToken) =>
        _register ??= new RegisterSnapshot(await source.AssetsAsync(Caller.ClientId, cancellationToken));

    public async Task<CampaignCounts> CountAsync(AuditCampaign campaign, CancellationToken cancellationToken) =>
        (await rows.CountAsync([campaign.Id], cancellationToken)).GetValueOrDefault(campaign.Id) ?? CampaignCounts.None;

    /// <summary>Completing, rejecting and closing concern every asset, so a caller who only sees some of them can't.</summary>
    public void NeedWholeCampaign()
    {
        if (Caller.IsLimited) throw AuditProblem.Forbidden("Your role only covers some sites or categories. Someone with access to all of them has to do this.");
    }

    public async Task CreateAsync(AuditCampaign campaign, bool start, CancellationToken cancellationToken)
    {
        var year = Now.Year;
        campaign.Id = MongoObjectId.Create();
        campaign.ClientId = Caller.ClientId;
        campaign.TenantId = Caller.TenantId;
        campaign.CreatedBy = Caller.UserName;
        campaign.CreatedAt = Now;

        // The counter of the audits in Assets, whose numbers look the same: a number is only ever used once.
        campaign.Code = (await numbering.NextAsync(AuditComplianceServiceCollectionExtensions.ServiceName, EntityType,
            new NumberingDefault($"asset-audit-{year}", n => $"AUD-{year}-{n:D3}"), Caller.ClientId, cancellationToken)).ToUpperInvariant();
        var added = start ? await CoveredAsync(campaign, cancellationToken) : [];
        if (start) Start(campaign);
        await campaigns.CreateAsync(campaign, cancellationToken);
        try
        {
            await rows.AddAsync(added, cancellationToken);
        }
        catch
        {
            campaign.IsDeleted = true;
            await campaigns.SaveAsync(campaign, CancellationToken.None);
            await rows.RemoveAllAsync(campaign.Id, CancellationToken.None);
            throw;
        }

        await LogAsync(campaign, EventAction.Created, start ? $"Started with {AuditText.Count(added.Count, "asset")}" : null, cancellationToken);
    }

    /// <summary>Takes the assets in scope from the register as they are now and opens the campaign for verification.</summary>
    public async Task StartAsync(AuditCampaign campaign, CancellationToken cancellationToken)
    {
        if (campaign.Status is not (CampaignStatuses.Draft or CampaignStatuses.Planned)) throw AuditProblem.Conflict($"{campaign.Code} has already been started.");
        var added = await CoveredAsync(campaign, cancellationToken);

        // Left by a start that was cut off; one that is running now keeps its assets.
        if ((await rows.GetAsync(campaign.Id, cancellationToken)) is { Count: > 0 } left && left.All(a => a.CreatedAt < Now.AddMinutes(-5)))
        {
            await rows.RemoveAllAsync(campaign.Id, cancellationToken);
        }

        try
        {
            await rows.AddAsync(added, cancellationToken);
        }
        catch (MongoBulkWriteException)
        {
            throw AuditProblem.Conflict($"{campaign.Code} is being started by somebody else. Reload in a moment.");
        }

        Start(campaign);
        try
        {
            await SaveAsync(campaign, cancellationToken);
        }
        catch
        {
            await rows.RemoveAllAsync(campaign.Id, CancellationToken.None);
            throw;
        }

        await LogAsync(campaign, EventAction.Updated, $"Started with {AuditText.Count(added.Count, "asset")}", cancellationToken);
    }

    private void Start(AuditCampaign campaign)
    {
        campaign.Status = CampaignStatuses.InProgress;
        campaign.StartedAt = Now;
    }

    private async Task<List<CampaignAsset>> CoveredAsync(AuditCampaign campaign, CancellationToken cancellationToken)
    {
        var covered = (await RegisterAsync(cancellationToken)).Assets
            .Where(a => a.Status?.ToLowerInvariant() is not ("disposed" or "retired") && ScopeMatcher.Covers(campaign.Scope, campaign.Locations, a)).ToList();
        if (covered.Count == 0)
        {
            throw AuditProblem.Invalid("Scope", $"No registered asset matches the scope \"{campaign.Scope}\" at \"{campaign.Locations}\". Use the category and site names of the asset register, or \"All Assets\" and \"All Locations\".");
        }

        return [.. covered.Select((a, i) => new CampaignAsset
        {
            CampaignId = campaign.Id, Key = $"R-{i + 1:D4}", RegistrationId = a.RegistrationId, AssetTag = a.Tag, ScanCodes = [.. a.ScanCodes], Name = a.Name,
            Category = a.Category, AssetType = a.AssetType, Serial = a.Serial, AssignedTo = a.AssignedTo, AssignedToUserId = a.AssignedToUserId,
            SiteId = a.Location.SiteId, SiteName = a.Location.SiteName, ClientId = campaign.ClientId, TenantId = campaign.TenantId, CreatedBy = Caller.UserName, CreatedAt = Now,
            System = new SystemRecord { Qty = a.Quantity, Location = a.Location.Label, LocationId = a.Location.Id, Condition = a.Condition, Status = a.Status, Owner = a.Owner }
        })];
    }

    /// <summary>Ends verification: works out the accuracy, raises the findings and hands the campaign to Approval / Closure.</summary>
    public async Task CompleteAsync(AuditCampaign campaign, bool acceptUnchecked, CancellationToken cancellationToken)
    {
        if (campaign.Status != CampaignStatuses.InProgress) throw AuditProblem.Conflict($"{campaign.Code} is {StatusOf(campaign).ToLowerInvariant()}; only a campaign in progress can be completed.");
        if (campaign.CheckedOutBy is not null) throw AuditProblem.Conflict($"{campaign.Code} is checked out by {campaign.CheckedOutBy}. Check it in first.");
        var counts = await CountAsync(campaign, cancellationToken);
        if (counts.Total > counts.Checked && !acceptUnchecked)
        {
            throw AuditProblem.Conflict($"{AuditText.Count(counts.Total - counts.Checked, "asset has", "assets have")} not been checked yet. Check them first, or send acceptUnchecked to complete anyway.");
        }

        campaign.Status = CampaignStatuses.Completed;
        campaign.CompletedAt = Now;
        campaign.Accuracy = counts.Accuracy;
        await SaveAsync(campaign, cancellationToken);
        await RaiseFindingsAsync(campaign, counts, cancellationToken);
        await LogAsync(campaign, EventAction.Updated, $"Completed: {counts.Checked} of {counts.Total} checked, accuracy {(counts.Accuracy is { } a ? $"{a:0.#}%" : "unknown")}", cancellationToken);
    }

    /// <summary>After results were recorded: keeps a completed campaign's accuracy right and applies "Auto-close at 100%".</summary>
    public async Task AfterCheckAsync(AuditCampaign campaign, CancellationToken cancellationToken)
    {
        var counts = await CountAsync(campaign, cancellationToken);
        if (campaign.Status == CampaignStatuses.Completed)
        {
            if (campaign.Accuracy == counts.Accuracy) return;
            campaign.Accuracy = counts.Accuracy;
            await SaveAsync(campaign, cancellationToken);
        }
        else if (counts.Total > 0 && counts.Checked == counts.Total && campaign.CheckedOutBy is null && (await SettingsAsync(cancellationToken)).AutoClose)
        {
            await CompleteAsync(campaign, false, cancellationToken);
        }
    }

    private async Task RaiseFindingsAsync(AuditCampaign campaign, CampaignCounts counts, CancellationToken cancellationToken)
    {
        var extras = (await rows.GetAsync(campaign.Id, cancellationToken)).Count(a => a.IsExtra);
        var target = 100 - (await SettingsAsync(cancellationToken)).Tolerance;
        var raised = (await findings.OfCampaignAsync(campaign.Id, cancellationToken)).Select(f => f.Source).ToHashSet();
        async Task Raise(bool needed, string cause, string severity, string finding, string action)
        {
            if (needed && !raised.Contains(cause)) await AddFindingAsync(campaign, finding, severity, action, campaign.Owner, Now.Date.AddDays(14), cause, cancellationToken);
        }

        await Raise(counts.NotFound > 0, "not-found", "High", $"{AuditText.Count(counts.NotFound, "asset")} not found", "Search again, then mark as missing");
        await Raise(counts.Variance > 0, "variance", "Medium", $"{AuditText.Count(counts.Variance, "asset differs", "assets differ")} from the register", "Reconcile with the register");
        await Raise(extras > 0, "not-in-system", "Medium", $"{AuditText.Count(extras, "asset")} found that the register doesn't have", "Add to the register");
        await Raise(counts.Accuracy < target, "accuracy", "High", $"Accuracy {counts.Accuracy:0.#}% is below the {target:0.#}% allowed", "Find out why and plan a re-audit");
    }

    public async Task<AuditFinding> AddFindingAsync(AuditCampaign campaign, string text, string severity, string? action, string? owner, DateTime due, string? cause, CancellationToken cancellationToken)
    {
        var finding = new AuditFinding
        {
            Number = (await numbering.NextAsync(AuditComplianceServiceCollectionExtensions.ServiceName, "AuditFinding", new NumberingDefault("audit-finding", n => $"FND-{n:D4}"), campaign.ClientId, cancellationToken)).ToUpperInvariant(),
            CampaignId = campaign.Id, CampaignCode = campaign.Code, Finding = text, Severity = severity, Action = action, Owner = owner, Due = due, Source = cause,
            Status = FindingStatuses.Open, ClientId = campaign.ClientId, TenantId = campaign.TenantId, CreatedBy = Caller.UserName, CreatedAt = Now
        };
        await findings.CreateAsync(finding, cancellationToken);
        await log.LogAsync("AuditFinding", finding.Id, finding.Number, EventAction.Created, cancellationToken);
        return finding;
    }

    public async Task SaveAsync(AuditCampaign campaign, CancellationToken cancellationToken)
    {
        campaign.UpdatedBy = Caller.UserName;
        campaign.UpdatedAt = Now;
        if (!await campaigns.SaveAsync(campaign, cancellationToken)) throw AuditProblem.Changed();
    }

    public Task LogAsync(AuditCampaign campaign, string action, string? details, CancellationToken cancellationToken) =>
        log.LogDetailedAsync(EntityType, campaign.Id, $"{campaign.Code} {campaign.Name}", action, details, cancellationToken);

    /// <summary>Does something to many assets, a few at a time; what fails is reported per asset and doesn't stop the rest.</summary>
    public static async Task<BulkResult> ForEachAsync(IReadOnlyCollection<CampaignAsset> assets, Func<CampaignAsset, Task<string?>> work, CancellationToken cancellationToken)
    {
        var (done, failed, notes) = (new ConcurrentBag<string>(), new ConcurrentBag<BulkMessage>(), new ConcurrentBag<BulkMessage>());
        await Parallel.ForEachAsync(assets, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (asset, _) =>
        {
            try
            {
                if (await work(asset) is { } note) notes.Add(new BulkMessage(asset.Id, RegisterUpdater.Label(asset), note));
                done.Add(asset.Id);
            }
            catch (AuditProblem problem)
            {
                failed.Add(new BulkMessage(asset.Id, RegisterUpdater.Label(asset), problem.Message));
            }
        });
        return new BulkResult(done.Count, [.. failed.OrderBy(f => f.Asset)], [.. notes.OrderBy(n => n.Asset)]);
    }
}

public sealed record BulkMessage(string Id, string Asset, string Message);

/// <param name="Notes">Done, but with something left to do by hand.</param>
public sealed record BulkResult(int Done, IReadOnlyList<BulkMessage> Failed, IReadOnlyList<BulkMessage> Notes);
