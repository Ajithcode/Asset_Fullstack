using System.Text.RegularExpressions;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.AuditCompliance.Api.AssetAudit.AuditCampaigns;

/// <summary>The campaign form. Everything but Name, Scope, Locations, Start and End may be left out.</summary>
public sealed record CampaignRequest(string? Name, string? Type, string? Scope, string? Locations, string? Start, string? End, string? Status, string? Owner, string? Notes, string? Approvers);

public sealed record CompleteRequest(bool? AcceptUnchecked);

public sealed record FindingRequest(string? Campaign, string? Finding, string? Severity, string? Action, string? Owner, string? Due);

public sealed record FindingStatusRequest(string? Status);

/// <summary>Only what is sent is changed.</summary>
public sealed record SettingsRequest(bool? Reminders, bool? PhotoEvidence, bool? AutoClose, double? Tolerance, bool? RequireRemarks, bool? NotifyOwners, bool? AutoAdjust);

public sealed record CampaignFilter(string? Search, string? Status, string? Location, string? Category, string? Period, string? From, string? To, string? Site);

public sealed record CampaignResponse(
    string Id, string Code, string Name, string Type, string Scope, string Locations, string Start, string End, double Progress, string Status, string? Owner,
    double? Accuracy, string? Notes, string? Approvers, int TotalAssets, int CheckedAssets, string ClosureState, string? CheckedOutBy);

public sealed record FindingResponse(string Id, string Campaign, string Finding, string Severity, string? Action, string? Owner, string Due, string Status);

public sealed record SettingsResponse(bool Reminders, bool PhotoEvidence, bool AutoClose, double Tolerance, bool RequireRemarks, bool NotifyOwners, bool AutoAdjust)
{
    public static SettingsResponse Of(AssetAuditSettings s) => new(s.Reminders, s.PhotoEvidence, s.AutoClose, s.Tolerance, s.RequireRemarks, s.NotifyOwners, s.AutoAdjust);
}

public static class AuditCampaignEndpoints
{
    private static readonly string[] Types = ["Physical Audit", "Stock Audit", "Condition Audit", "Compliance Audit", "Cycle Count"];
    private static readonly string[] Periods = ["This Year", "This Quarter", "This Month", "All Time"];

    private static readonly object[] Templates =
    [
        new { Name = "Annual Asset Verification", Type = "Physical Audit", Scope = "IT, Office, AV", Days = 7, Description = "Tag scan and condition check of all tagged assets at a site." },
        new { Name = "Quarterly Stock Audit", Type = "Stock Audit", Scope = "Spares & Consumables", Days = 5, Description = "Count of store items against the inventory ledger." },
        new { Name = "Critical Equipment Condition Audit", Type = "Condition Audit", Scope = "Plant & Operations Assets", Days = 5, Description = "Condition rating and photo evidence for critical equipment." },
        new { Name = "ISO 55001 Compliance Audit", Type = "Compliance Audit", Scope = "All Assets (Selected)", Days = 10, Description = "Checks asset records and lifecycle evidence against ISO 55001." },
        new { Name = "Monthly Cycle Count", Type = "Cycle Count", Scope = "Spares", Days = 3, Description = "Rolling count of high-value spare parts." }
    ];

    public static void MapAuditCampaigns(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/campaigns").WithTags("Asset Audit › Audit Campaign");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", OptionsAsync);
        group.MapGet("/templates", () => Templates);
        group.MapGet("/tasks", TasksAsync);
        group.MapGet("/export", ExportAsync).LogsExport(CampaignService.EntityType, "Audit campaigns");
        group.MapGet("/reports/accuracy", AccuracyAsync);
        group.MapGet("/reports/accuracy/export", ExportAccuracyAsync).LogsExport(CampaignService.EntityType, "Audit accuracy report");
        group.MapPost("", CreateAsync);
        group.MapGet("/{code}", async (string code, CampaignService service, CancellationToken token) => await ResponseAsync(await service.GetAsync(code, token), service, token));
        group.MapPut("/{code}", UpdateAsync);
        group.MapDelete("/{code}", DeleteAsync);
        group.MapPost("/{code}/duplicate", DuplicateAsync);
        group.MapPost("/{code}/plan", PlanAsync);
        group.MapPost("/{code}/start", StartAsync);
        group.MapPost("/{code}/complete", CompleteAsync);

        var findings = module.MapGroup("/findings").WithTags("Asset Audit › Audit Campaign");
        findings.MapGet("", FindingsAsync);
        findings.MapPost("", AddFindingAsync);
        findings.MapPut("/{number}/status", SetFindingStatusAsync);

        var settings = module.MapGroup("/settings").WithTags("Asset Audit › Settings");
        settings.MapGet("", async (CampaignService service, CancellationToken token) => SettingsResponse.Of(await service.SettingsAsync(token)));
        settings.MapPut("", SaveSettingsAsync);
    }

    private static CampaignResponse Response(AuditCampaign c, CampaignCounts counts, CampaignService service) => new(
        c.Id, c.Code, c.Name, c.Type, c.Scope, c.Locations, AuditText.Day(c.Start), AuditText.Day(c.End), CampaignService.ProgressOf(c, counts), service.StatusOf(c), c.Owner,
        c.Accuracy, c.Notes, c.Approvers, counts.Total, counts.Checked, c.ClosureState, c.CheckedOutBy);

    private static async Task<CampaignResponse> ResponseAsync(AuditCampaign campaign, CampaignService service, CancellationToken cancellationToken) =>
        Response(campaign, await service.CountAsync(campaign, cancellationToken), service);

    private static async Task<List<CampaignResponse>> FilterAsync(CampaignFilter filter, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var from = AuditText.Date(filter.From, "from", errors);
        var to = AuditText.Date(filter.To, "to", errors);
        var today = service.Now.Date;
        var (first, end) = AuditText.Wanted(filter.Period) is not { } period ? ((DateTime?)null, (DateTime?)null) : AuditText.Option(Periods, period) switch
        {
            "This Year" => (new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 1)),
            "This Quarter" => Span(new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1), 3),
            "This Month" => Span(new DateTime(today.Year, today.Month, 1), 1),
            "All Time" => (null, null),
            _ => Unknown()
        };
        if (errors.Count > 0) throw AuditProblem.Invalid(errors);

        (DateTime?, DateTime?) Span(DateTime start, int months) => (start, start.AddMonths(months));
        (DateTime?, DateTime?) Unknown()
        {
            errors["period"] = [$"Period must be one of {string.Join(", ", Periods)}"];
            return (null, null);
        }

        var search = AuditText.Clean(filter.Search);
        var status = AuditText.Wanted(filter.Status);
        var category = AuditText.Wanted(filter.Category);
        bool At(AuditCampaign c, string? place) => place is null || ScopeMatcher.IsAllLocations(place) || ScopeMatcher.IsAllLocations(c.Locations) || c.Locations.Contains(place, StringComparison.OrdinalIgnoreCase);
        var found = (await service.ListAsync(cancellationToken)).Where(c =>
            (search is null || c.Code.Contains(search, StringComparison.OrdinalIgnoreCase) || c.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            && (status is null || AuditText.Same(service.StatusOf(c), status))
            && At(c, AuditText.Wanted(filter.Location)) && At(c, AuditText.Wanted(filter.Site))
            && (category is null || ScopeMatcher.IsAllAssets(category) || ScopeMatcher.IsAllAssets(c.Scope) || c.Scope.Contains(category, StringComparison.OrdinalIgnoreCase))
            && (first is null || c.Start >= first) && (end is null || c.Start < end)
            && (from is null || c.Start >= from) && (to is null || c.Start < to.Value.AddDays(1))).ToList();
        var counts = await rows.CountAsync([.. found.Select(c => c.Id)], cancellationToken);
        return [.. found.Select(c => Response(c, counts.GetValueOrDefault(c.Id) ?? CampaignCounts.None, service))];
    }

    private static async Task<object> ListAsync([AsParameters] CampaignFilter filter, int? page, int? pageSize, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var found = await FilterAsync(filter, service, rows, cancellationToken);
        var (shown, current, size) = AuditText.Page(found, page, pageSize, 5);
        return new { Rows = shown, Total = found.Count, Page = current, PageSize = size };
    }

    private static async Task<object> SummaryAsync([AsParameters] CampaignFilter filter, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var found = await FilterAsync(filter, service, rows, cancellationToken);
        var counted = found.Where(c => c.Status != CampaignStatuses.Draft).ToList();
        int With(string status) => counted.Count(c => c.Status == status);
        var known = counted.Where(c => c.Accuracy is not null).Select(c => c.Accuracy!.Value).ToList();
        return new
        {
            Total = counted.Count, Active = With(CampaignStatuses.InProgress), Completed = With(CampaignStatuses.Completed), Overdue = With(CampaignStatuses.Overdue),
            Planned = With(CampaignStatuses.Planned), Draft = found.Count - counted.Count, Accuracy = known.Count > 0 ? Math.Round(known.Average(), 1) : (double?)null,
            ByStatus = CampaignStatuses.All.Where(s => s != CampaignStatuses.Draft).Select(s => new { Status = s, Count = With(s) }),
            ByType = Types.Select(t => new { Type = t, Count = counted.Count(c => c.Type == t) }),
            Upcoming = found.Where(c => c.Status is CampaignStatuses.Planned or CampaignStatuses.Draft).OrderBy(c => c.Start, StringComparer.Ordinal).Take(10)
        };
    }

    private static async Task<object> OptionsAsync(CampaignService service, RegisterSource source, CancellationToken cancellationToken)
    {
        var assets = (await service.RegisterAsync(cancellationToken)).Assets;
        static IEnumerable<string> Names(IEnumerable<string?> names) => names.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        return new
        {
            Types, Statuses = CampaignStatuses.All, Periods, FindingStatuses.Severities, Categories = Names(assets.Select(a => a.Category)), Locations = Names(assets.Select(a => a.Location.SiteName)),
            Owners = await source.UsersAsync(service.Caller.ClientId, cancellationToken)
        };
    }

    /// <summary>One task per site of every open campaign, with the site's own progress.</summary>
    private static async Task<object> TasksAsync(string? search, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var open = (await service.ListAsync(cancellationToken)).Where(c => c.Status is CampaignStatuses.Planned or CampaignStatuses.InProgress).ToList();
        var bySite = await rows.CountBySiteAsync([.. open.Select(c => c.Id)], cancellationToken);
        var access = service.Caller.Access;
        var tasks = open.SelectMany(c =>
        {
            var sites = bySite[c.Id].Select(s => (Name: s.Site ?? "No site", Progress: s.Counts.Progress)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (sites.Count == 0) sites = [.. c.Locations.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => (l, 0d))];
            return sites.Select((s, i) => new
            {
                Id = $"TSK-{Regex.Replace(c.Code, "^AUD-", "")}-{i + 1:D2}", Campaign = c.Code, CampaignName = c.Name, Task = $"Verify {c.Scope} at {s.Name}", Location = s.Name,
                Assignee = c.Owner, Due = AuditText.Day(c.End), s.Progress, Status = s.Progress >= 100 ? CampaignStatuses.Completed : service.StatusOf(c)
            });
        }).Where(t => !service.Caller.IsLimited || ScopeMatcher.IsAllLocations(t.Location) || access.AllowsSite(t.Location));
        var text = AuditText.Clean(search);
        return tasks.Where(t => text is null || new[] { t.Id, t.Campaign, t.CampaignName, t.Task, t.Assignee }.Any(v => v?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)).ToList();
    }

    /// <param name="codes">Comma-separated: only these campaigns (the ticked ones); otherwise the filtered list.</param>
    private static async Task<IResult> ExportAsync([AsParameters] CampaignFilter filter, string? codes, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var wanted = AuditText.Set(codes);
        var found = await FilterAsync(wanted.Count > 0 ? new CampaignFilter(null, null, null, null, null, null, null, null) : filter, service, rows, cancellationToken);
        return AuditText.Csv("audit-campaigns", ["Campaign Code", "Campaign Name", "Audit Type", "Asset Scope", "Locations", "Start Date", "End Date", "Progress %", "Status", "Owner"],
            found.Where(c => wanted.Count == 0 || wanted.Contains(c.Code)).Select(c => new object?[] { c.Code, c.Name, c.Type, c.Scope, c.Locations, c.Start, c.End, c.Progress, c.Status, c.Owner }));
    }

    private static async Task<List<AuditCampaign>> CompletedAsync(CampaignService service, CancellationToken cancellationToken) =>
        [.. (await service.ListAsync(cancellationToken)).Where(c => c.Status == CampaignStatuses.Completed).OrderByDescending(c => c.End)];

    private static async Task<object> AccuracyAsync(CampaignService service, CancellationToken cancellationToken)
    {
        var completed = (await CompletedAsync(service, cancellationToken)).Select(c => new { c.Code, c.Name, c.Type, End = AuditText.Day(c.End), c.Accuracy }).ToList();
        return new { Chart = completed.Where(c => c.Accuracy is not null).Take(8).Reverse(), Completed = completed };
    }

    private static async Task<IResult> ExportAccuracyAsync(CampaignService service, CancellationToken cancellationToken) =>
        AuditText.Csv("audit-accuracy-report", ["Campaign Code", "Campaign Name", "Audit Type", "End Date", "Accuracy %"],
            (await CompletedAsync(service, cancellationToken)).Select(c => new object?[] { c.Code, c.Name, c.Type, AuditText.Day(c.End), c.Accuracy }));

    /// <summary>Puts the form on the campaign and returns the status it asks for.</summary>
    private static string? Apply(CampaignRequest request, AuditCampaign campaign)
    {
        var errors = new Dictionary<string, string[]>();
        string Required(string? value, string field, string label)
        {
            var text = AuditText.Clean(value);
            if (text is null) errors[field] = [$"{label} is required"];
            else if (text.Length > AuditText.MaxText) errors[field] = [$"{label} can be at most {AuditText.MaxText} characters"];
            return text ?? "";
        }

        string? Optional(string? value, string field, int max)
        {
            var text = AuditText.Clean(value);
            if (text?.Length > max) errors[field] = [$"{field} can be at most {max} characters"];
            return text;
        }

        campaign.Name = Required(request.Name, "Name", "Campaign name");
        campaign.Scope = Required(request.Scope, "Scope", "Asset scope");
        campaign.Locations = Required(request.Locations, "Locations", "Locations");
        var type = AuditText.Clean(request.Type) is null ? Types[0] : AuditText.Option(Types, request.Type);
        if (type is null) errors["Type"] = [$"Type must be one of {string.Join(", ", Types)}"];
        campaign.Type = type ?? "";
        campaign.Owner = Optional(request.Owner, "Owner", 200);
        campaign.Approvers = Optional(request.Approvers, "Approvers", AuditText.MaxText) ?? campaign.Approvers;
        campaign.Notes = Optional(request.Notes, "Notes", AuditText.MaxNotes);
        var start = AuditText.Date(request.Start, "Start", errors);
        var end = AuditText.Date(request.End, "End", errors);
        if (start is null) errors.TryAdd("Start", ["Start date is required"]);
        if (end is null) errors.TryAdd("End", ["End date is required"]);
        if (end < start) errors["End"] = ["End date must be on or after the start date"];
        var status = AuditText.Clean(request.Status) is null ? null : AuditText.Option(CampaignStatuses.All, request.Status);
        if (status is null && AuditText.Clean(request.Status) is not null) errors["Status"] = [$"Status must be one of {string.Join(", ", CampaignStatuses.All)}"];
        if (errors.Count > 0) throw AuditProblem.Invalid(errors);
        campaign.Start = start!.Value;
        campaign.End = end!.Value;

        // "Overdue" is only how a campaign in progress is shown.
        return status == CampaignStatuses.Overdue ? CampaignStatuses.InProgress : status;
    }

    private static async Task<IResult> CreateAsync(CampaignRequest request, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = new AuditCampaign();
        var status = Apply(request, campaign) ?? CampaignStatuses.Planned;
        if (status == CampaignStatuses.Completed) throw AuditProblem.Invalid("Status", "A new campaign can't be completed yet");
        campaign.Status = status;
        await service.CreateAsync(campaign, status == CampaignStatuses.InProgress, cancellationToken);
        return Results.Created($"{AssetAuditModule.Route}/campaigns/{campaign.Code}", await ResponseAsync(campaign, service, cancellationToken));
    }

    private static async Task<CampaignResponse> UpdateAsync(string code, CampaignRequest request, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.ClosureState == ClosureStates.Closed) throw AuditProblem.Conflict($"{campaign.Code} is closed and can't be changed.");
        var (before, scope, locations) = (campaign.Status, campaign.Scope, campaign.Locations);
        var status = Apply(request, campaign) ?? before;
        var started = campaign.StartedAt is not null;
        if (started && (!AuditText.Same(scope, campaign.Scope) || !AuditText.Same(locations, campaign.Locations)))
        {
            throw AuditProblem.Conflict($"{campaign.Code} has started, so its scope and locations can't be changed any more. Duplicate it to audit something else.");
        }

        if (status != before && (started ? status != CampaignStatuses.Completed || before != CampaignStatuses.InProgress : status == CampaignStatuses.Completed))
        {
            throw AuditProblem.Conflict($"A campaign that is {before?.ToLowerInvariant()} can't be set to {status!.ToLowerInvariant()}.");
        }

        if (status != before && status == CampaignStatuses.InProgress)
        {
            await service.StartAsync(campaign, cancellationToken);
        }
        else if (status != before && status == CampaignStatuses.Completed)
        {
            service.NeedWholeCampaign();
            await service.CompleteAsync(campaign, false, cancellationToken);
        }
        else
        {
            campaign.Status = status;
            await service.SaveAsync(campaign, cancellationToken);
            await service.LogAsync(campaign, EventAction.Updated, null, cancellationToken);
        }

        return await ResponseAsync(campaign, service, cancellationToken);
    }

    private static async Task<IResult> DeleteAsync(string code, CampaignService service, CampaignAssetRepository rows, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.ClosureState == ClosureStates.Closed || (await rows.CheckedAsync([campaign.Id], cancellationToken)).Count > 0)
        {
            throw AuditProblem.Conflict($"{campaign.Code} has audit results, which have to be kept. It can't be deleted.");
        }

        campaign.IsDeleted = true;
        await service.SaveAsync(campaign, cancellationToken);
        await rows.RemoveAllAsync(campaign.Id, cancellationToken);
        await service.LogAsync(campaign, EventAction.Deleted, null, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> DuplicateAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var from = await service.GetAsync(code, cancellationToken);
        const string suffix = " (Copy)";
        var copy = new AuditCampaign
        {
            Name = from.Name[..Math.Min(from.Name.Length, AuditText.MaxText - suffix.Length)] + suffix, Type = from.Type, Scope = from.Scope, Locations = from.Locations,
            Start = from.Start, End = from.End, Owner = from.Owner, Approvers = from.Approvers, Notes = from.Notes, Status = CampaignStatuses.Draft
        };
        await service.CreateAsync(copy, false, cancellationToken);
        return Results.Created($"{AssetAuditModule.Route}/campaigns/{copy.Code}", await ResponseAsync(copy, service, cancellationToken));
    }

    private static async Task<CampaignResponse> PlanAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        if (campaign.Status != CampaignStatuses.Draft) throw AuditProblem.Conflict($"Only a draft can be planned; {campaign.Code} is {service.StatusOf(campaign).ToLowerInvariant()}.");
        campaign.Status = CampaignStatuses.Planned;
        await service.SaveAsync(campaign, cancellationToken);
        await service.LogAsync(campaign, EventAction.Updated, "Planned", cancellationToken);
        return await ResponseAsync(campaign, service, cancellationToken);
    }

    private static async Task<CampaignResponse> StartAsync(string code, CampaignService service, CancellationToken cancellationToken)
    {
        var campaign = await service.GetAsync(code, cancellationToken);
        await service.StartAsync(campaign, cancellationToken);
        return await ResponseAsync(campaign, service, cancellationToken);
    }

    private static async Task<CampaignResponse> CompleteAsync(string code, CompleteRequest? request, CampaignService service, CancellationToken cancellationToken)
    {
        service.NeedWholeCampaign();
        var campaign = await service.GetAsync(code, cancellationToken);
        await service.CompleteAsync(campaign, request?.AcceptUnchecked == true, cancellationToken);
        return await ResponseAsync(campaign, service, cancellationToken);
    }

    private static FindingResponse Response(AuditFinding f) => new(f.Number, f.CampaignCode, f.Finding, f.Severity, f.Action, f.Owner, AuditText.Day(f.Due), f.Status ?? FindingStatuses.Open);

    private static async Task<object> FindingsAsync(string? search, string? status, string? campaign, CampaignService service, AuditFindingRepository findings, CancellationToken cancellationToken)
    {
        var (text, wanted, code) = (AuditText.Clean(search), AuditText.Wanted(status), AuditText.Wanted(campaign));
        return (await findings.ListAsync(service.Caller.ClientId, cancellationToken)).Select(Response)
            .Where(f => (wanted is null || AuditText.Same(f.Status, wanted)) && (code is null || AuditText.Same(f.Campaign, code))
                && (text is null || new[] { f.Id, f.Campaign, f.Finding, f.Action, f.Owner }.Any(v => v?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))).ToList();
    }

    private static async Task<IResult> AddFindingAsync(FindingRequest request, CampaignService service, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var text = AuditText.Clean(request.Finding);
        if (text is null || text.Length > AuditText.MaxText) errors["Finding"] = [$"Describe the finding (at most {AuditText.MaxText} characters)"];
        var severity = AuditText.Option(FindingStatuses.Severities, request.Severity ?? "Medium");
        if (severity is null) errors["Severity"] = ["Severity must be High, Medium or Low"];
        if (AuditText.Clean(request.Action)?.Length > AuditText.MaxText) errors["Action"] = [$"Action can be at most {AuditText.MaxText} characters"];
        if (AuditText.Clean(request.Owner)?.Length > 200) errors["Owner"] = ["Owner can be at most 200 characters"];
        var due = AuditText.Date(request.Due, "Due", errors);
        if (due is null) errors.TryAdd("Due", ["Due date is required"]);
        if (AuditText.Clean(request.Campaign) is null) errors["Campaign"] = ["Campaign is required"];
        if (errors.Count > 0) throw AuditProblem.Invalid(errors);
        var campaign = await service.GetAsync(request.Campaign!, cancellationToken);
        var finding = await service.AddFindingAsync(campaign, text!, severity!, AuditText.Clean(request.Action), AuditText.Clean(request.Owner), due!.Value, null, cancellationToken);
        return Results.Created($"{AssetAuditModule.Route}/findings", Response(finding));
    }

    private static async Task<FindingResponse> SetFindingStatusAsync(
        string number, FindingStatusRequest request, CampaignService service, AuditFindingRepository findings, IEventLogger log, CancellationToken cancellationToken)
    {
        var status = AuditText.Option(FindingStatuses.All, request.Status) ?? throw AuditProblem.Invalid("Status", $"Status must be one of {string.Join(", ", FindingStatuses.All)}");
        var finding = await findings.GetByNumberAsync(number, service.Caller.ClientId, cancellationToken) ?? throw AuditProblem.NotFound($"There is no finding {number}.");
        finding.Status = status;
        finding.UpdatedBy = service.Caller.UserName;
        finding.UpdatedAt = service.Now;
        if (!await findings.SaveAsync(finding, cancellationToken)) throw AuditProblem.Changed();
        await log.LogDetailedAsync("AuditFinding", finding.Id, finding.Number, EventAction.Updated, status, cancellationToken);
        return Response(finding);
    }

    private static async Task<SettingsResponse> SaveSettingsAsync(
        SettingsRequest request, CampaignService service, AssetAuditSettingsRepository repository, IEventLogger log, CancellationToken cancellationToken)
    {
        if (request.Tolerance is < 0 or > 10 or double.NaN) throw AuditProblem.Invalid("Tolerance", "Tolerance must be between 0 and 10 %");

        // These two loosen the approval itself, so whoever may only edit can't change them.
        if (request.RequireRemarks is not null || request.AutoAdjust is not null) service.Caller.Need(A360Actions.Approve);
        var settings = await service.SettingsAsync(cancellationToken);
        settings.Reminders = request.Reminders ?? settings.Reminders;
        settings.PhotoEvidence = request.PhotoEvidence ?? settings.PhotoEvidence;
        settings.AutoClose = request.AutoClose ?? settings.AutoClose;
        settings.Tolerance = request.Tolerance ?? settings.Tolerance;
        settings.RequireRemarks = request.RequireRemarks ?? settings.RequireRemarks;
        settings.NotifyOwners = request.NotifyOwners ?? settings.NotifyOwners;
        settings.AutoAdjust = request.AutoAdjust ?? settings.AutoAdjust;
        (settings.UpdatedBy, settings.UpdatedAt) = (service.Caller.UserName, service.Now);
        if (!await repository.SaveForAsync(settings, service.Caller.ClientId, cancellationToken)) throw AuditProblem.Changed();
        await log.LogAsync("AssetAuditSettings", settings.Id, "Asset audit settings", EventAction.Updated, cancellationToken);
        return SettingsResponse.Of(settings);
    }
}
