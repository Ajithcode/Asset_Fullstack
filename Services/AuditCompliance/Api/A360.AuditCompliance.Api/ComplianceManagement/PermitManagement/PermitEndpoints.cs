using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.ComplianceManagement.CompliancePermit>;

namespace A360.AuditCompliance.Api.ComplianceManagement.PermitManagement;

/// <summary>The permit form. Title, Type, Asset, Location, From, To and Risk are needed.</summary>
/// <param name="From">yyyy-MM-ddTHH:mm, the time at the site.</param>
public sealed record PermitRequest(
    string? Title, string? Type, string? Asset, string? Location, string? Contractor, string? From, string? To, string? Risk, string? Description, string? Safety, string? WorkOrder);

/// <param name="Decision">approve, hold or reject.</param>
public sealed record PermitDecisionRequest(string? Decision, string? Note);

public sealed record TickRequest(bool? Done);

public sealed record ConditionRequest(string? Text);

/// <param name="Tab">requests, queue or expiring, as the screen's tabs; all permits when left out.</param>
public sealed record PermitFilter(string? Search, string? Type, string? Status, string? Location, string? Site, string? Tab);

public static class PermitRules
{
    public const string Active = "Active";
    public const string Pending = "Pending Approval";
    public const string Expiring = "Expiring";
    public const string Expired = "Expired";
    public const string OnHold = "On Hold";
    public const string Closed = "Closed";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public static readonly string[] Statuses = [Active, Pending, Expiring, Expired, OnHold, Closed];
    public static readonly string[] Risks = ["High", "Medium", "Low"];
    public static readonly string[] Checks =
        ["Risk assessment completed", "Method statement approved", "Required certifications verified", "Safety briefing and induction completed", "All conditions and controls in place"];

    public static readonly string[] Approvers = ["Area Supervisor", "Safety Officer", "Plant Manager"];

    /// <summary>What a new permit of each type starts with.</summary>
    public static readonly Dictionary<string, string[]> Conditions = new()
    {
        ["Hot Work"] = ["Fire watch present during and 60 min after work", "Combustibles removed within 11 m", "Gas test before start and every 2 hours", "Fire extinguisher at work point"],
        ["Confined Space"] = ["Atmosphere tested (O₂, LEL, H₂S)", "Standby attendant at entry point", "Rescue plan and tripod in place", "Forced ventilation running"],
        ["Height Work"] = ["Full body harness with double lanyard", "Scaffold inspected and tagged", "Exclusion zone below work area", "Wind speed below 38 km/h"],
        ["Electrical"] = ["Lock-out / tag-out applied", "Absence of voltage verified", "Insulated tools and arc-flash PPE", "Authorised person supervising"],
        ["Excavation"] = ["Underground services scanned", "Shoring / battering in place", "Barricades and signage", "Spoil kept 1 m from edge"],
        ["Lifting"] = ["Lift plan approved", "Crane and rigging certified", "Banksman assigned", "Load path cleared of personnel"]
    };

    public static readonly Dictionary<string, string> Safety = new()
    {
        ["Hot Work"] = "Fire watch, PPE, gas test", ["Confined Space"] = "Gas monitor, standby man, ventilation", ["Height Work"] = "Harness, scaffold tag, exclusion zone",
        ["Electrical"] = "LOTO, insulated tools, arc-flash PPE", ["Excavation"] = "Service scan, shoring, barricades", ["Lifting"] = "Lift plan, banksman, certified rigging"
    };

    public static readonly string[] Types = [.. Conditions.Keys];

    public static string StatusOf(CompliancePermit p, DateTime now) =>
        p.Status != Active ? p.Status ?? Pending : p.To < now ? Expired : (p.To.Date - now.Date).Days <= 30 ? Expiring : Active;

    public static bool IsApproved(CompliancePermit p) => p.Approvals.Count > 0 && p.Approvals.TrueForAll(a => a.State == Approved);
}

public static class PermitEndpoints
{
    private const string InHouse = "In-house Team";

    public static void MapPermitManagement(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/permits").WithTags("Compliance Management › Permit Management");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            PermitRules.Types, PermitRules.Statuses, Risks = PermitRules.Risks, ComplianceChecks = PermitRules.Checks, TypeConditions = PermitRules.Conditions, TypeSafety = PermitRules.Safety,
            Contractors = (await store.ListAsync(token)).Select(p => p.Contractor).Append(InHouse).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase), Places = await store.Register.PlacesAsync(token)
        });
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Permits");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Permits");
        group.MapPost("", async (PermitRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{ComplianceManagementModule.Route}/permits/{added.Id}", Detail(added, store));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => Detail(await store.GetAsync(key, token), store));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/status", SetStatusAsync);
        group.MapPost("/{key}/decision", DecideAsync);
        group.MapPut("/{key}/renew", RenewAsync);
        group.MapPut("/{key}/checks/{index:int}", TickCheckAsync);
        group.MapPost("/{key}/conditions", AddConditionAsync);
        group.MapPut("/{key}/conditions/{index:int}", TickConditionAsync);
        group.MapDelete<CompliancePermit>();
        group.MapDocuments<CompliancePermit>();
    }

    private static object Show(CompliancePermit p, ComplianceClock clock) => new
    {
        Key = p.Id, Id = p.Code, Title = p.Name, p.Type, p.Asset, p.Location, Site = p.SiteName, From = ComplianceClock.Minute(p.From), To = ComplianceClock.Minute(p.To), DaysLeft = clock.DaysTo(p.To),
        Status = PermitRules.StatusOf(p, clock.Now), p.Contractor, p.IssuedBy, p.Description, p.Risk, p.Safety, p.WorkOrder
    };

    private static object Detail(CompliancePermit p, Store store) => new
    {
        Permit = Show(p, store.Clock), p.Checks, p.Conditions, Approvals = p.Approvals.Select(a => new { a.Role, a.Name, a.State, Date = a.Date is { } on ? AuditText.Day(on) : null }),
        Documents = store.FilesOf(p), History = store.HistoryOf(p)
    };

    private static bool At(CompliancePermit p, string? site) => ComplianceText.Is(site, p.SiteName) || AuditText.Same(p.SiteId, site) || AuditText.Same(site, ComplianceText.AllSites);

    private static async Task<List<CompliancePermit>> FilterAsync(PermitFilter filter, Store store, CancellationToken cancellationToken)
    {
        string[]? tab = AuditText.Clean(filter.Tab)?.ToLowerInvariant() switch
        {
            null or "permits" => null,
            "requests" => [PermitRules.Pending, PermitRules.OnHold],
            "queue" => [PermitRules.Pending],
            "expiring" => [PermitRules.Expiring, PermitRules.Expired],
            _ => throw AuditProblem.Invalid("tab", "Tab must be one of permits, requests, queue, expiring")
        };
        return [.. (await store.ListAsync(cancellationToken)).Where(p =>
        {
            var status = PermitRules.StatusOf(p, store.Clock.Now);
            return (tab is null || tab.Contains(status)) && ComplianceText.Is(filter.Type, p.Type) && ComplianceText.Is(filter.Status, status) && ComplianceText.Is(filter.Location, p.Location) && At(p, filter.Site)
                && ComplianceText.Has(filter.Search, p.Code, p.Name, p.Asset, p.Location, p.Contractor);
        })];
    }

    private static async Task<object> ListAsync([AsParameters] PermitFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await FilterAsync(filter, store, cancellationToken), page, pageSize, p => Show(p, store.Clock));

    /// <summary>The figures above the list, and the Permit Types and Reports tabs. "Active" counts the expiring ones too.</summary>
    private static async Task<object> SummaryAsync(string? site, Store store, CancellationToken cancellationToken)
    {
        var rows = (await store.ListAsync(cancellationToken)).Where(p => At(p, site)).Select(p => (p.Type, Status: PermitRules.StatusOf(p, store.Clock.Now))).ToList();
        object Of(params string[] statuses) => new { Count = rows.Count(r => statuses.Contains(r.Status)), Share = ComplianceText.Share(rows.Count(r => statuses.Contains(r.Status)), rows.Count) };
        return new
        {
            Total = rows.Count, Active = Of(PermitRules.Active, PermitRules.Expiring), PendingApproval = Of(PermitRules.Pending), Expiring = Of(PermitRules.Expiring), Expired = Of(PermitRules.Expired), OnHold = Of(PermitRules.OnHold),
            ByStatus = PermitRules.Statuses.Select(s => new { Name = s, Value = rows.Count(r => r.Status == s) }),
            ByType = PermitRules.Types.Select(t => new
            {
                Type = t, Total = rows.Count(r => r.Type == t), Active = rows.Count(r => r.Type == t && (r.Status is PermitRules.Active or PermitRules.Expiring)), Conditions = PermitRules.Conditions[t].Length
            })
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] PermitFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("permits", ["Permit No.", "Permit Title", "Permit Type", "Asset", "Location", "Contractor", "Valid From", "Valid To", "Status", "Risk", "Work Description", "Safety Measures", "Work Order"],
            ComplianceText.Ticked(await FilterAsync(filter, store, cancellationToken), codes, p => p.Code).Select(p => new object?[]
            {
                p.Code, p.Name, p.Type, p.Asset, p.Location, p.Contractor, ComplianceClock.Minute(p.From), ComplianceClock.Minute(p.To), PermitRules.StatusOf(p, store.Clock.Now), p.Risk, p.Description, p.Safety, p.WorkOrder
            }));

    /// <summary>A new permit waits for approval; nothing on its checklist is taken as done.</summary>
    private static async Task<CompliancePermit> CreateAsync(PermitRequest request, Store store, CancellationToken cancellationToken)
    {
        var permit = new CompliancePermit { Status = PermitRules.Pending };
        await ApplyAsync(request, permit, store, cancellationToken);
        permit.Checks = [.. PermitRules.Checks.Select(_ => false)];
        permit.Conditions = [.. PermitRules.Conditions[permit.Type].Select(c => new PermitCondition { Text = c })];
        permit.Approvals =
        [
            new PermitApproval { Role = "Requested by", Name = store.Caller.UserName, State = PermitRules.Approved, Date = store.Clock.Today }, .. PermitRules.Approvers.Select(role => new PermitApproval { Role = role })
        ];
        var year = store.Clock.Today.Year;
        await store.AddAsync(permit, await store.NumberAsync($"compliance-permit-{year}", $"PER-{year}-", 4, cancellationToken), "Permit request raised", cancellationToken);
        return permit;
    }

    private static async Task<object> UpdateAsync(string key, PermitRequest request, Store store, CancellationToken cancellationToken)
    {
        var permit = await store.ForChangeAsync(key, cancellationToken);
        await ApplyAsync(request, permit, store, cancellationToken);
        return await SavedAsync(permit, "Permit details updated", store, cancellationToken);
    }

    private static async Task<object> SavedAsync(CompliancePermit permit, string text, Store store, CancellationToken cancellationToken, string? action = null)
    {
        await store.SaveAsync(permit, text, cancellationToken, action);
        return Detail(permit, store);
    }

    private static async Task ApplyAsync(PermitRequest request, CompliancePermit p, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        p.Type = form.Pick(request.Type, "Type", "Permit type", PermitRules.Types);
        p.Risk = form.Pick(request.Risk, "Risk", "Risk level", PermitRules.Risks);
        p.Name = form.Need(request.Title, "Title", "Title");
        p.Asset = form.Need(request.Asset, "Asset", "Asset", 200);
        p.Location = form.Need(request.Location, "Location", "Location", 300);
        p.Contractor = form.Text(request.Contractor, "Contractor", "Contractor", 200) ?? InHouse;
        p.Description = form.Text(request.Description, "Description", "Work description", AuditText.MaxNotes);
        p.Safety = form.Text(request.Safety, "Safety", "Safety measures");
        p.WorkOrder = form.Text(request.WorkOrder, "WorkOrder", "Work order", 100);
        var from = form.NeedMoment(request.From, "From", "Valid from", store.Clock);
        var to = form.NeedMoment(request.To, "To", "Valid to", store.Clock);
        if (from != default && to != default && to <= from) form.Error("To", "End must be after start");
        form.Check();
        if (p.From != from || p.To != to) p.Days = Math.Max(1, (to.Date - from.Date).Days);
        (p.From, p.To) = (from, to);
        await store.PlaceAsync(p, p.Location, "Location", p.Asset, cancellationToken);
    }

    /// <summary>Put on hold, resume ("Active") or close. Approving goes through the decision, so a permit resumed before it was approved waits for approval again.</summary>
    private static async Task<object> SetStatusAsync(string key, StatusRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", [PermitRules.OnHold, PermitRules.Active, PermitRules.Closed]);
        form.Check();
        var permit = await store.ForChangeAsync(key, cancellationToken);
        if (permit.Status == PermitRules.Closed) throw AuditProblem.Conflict($"{permit.Code} is closed.");
        if (permit.Status == status) throw AuditProblem.Conflict($"{permit.Code} is {status.ToLowerInvariant()} already.");
        if (status == PermitRules.Active && permit.Status != PermitRules.OnHold) throw AuditProblem.Conflict($"{permit.Code} has to be approved first.");
        permit.Status = status == PermitRules.Active && !PermitRules.IsApproved(permit) ? PermitRules.Pending : status;
        return await SavedAsync(permit, status switch { PermitRules.OnHold => "Permit put on hold", PermitRules.Closed => "Permit closed", _ => "Permit resumed" }, store, cancellationToken);
    }

    /// <summary>One decision covers every approval that is still open, as on the screen.</summary>
    private static async Task<object> DecideAsync(string key, PermitDecisionRequest request, Store store, CancellationToken cancellationToken)
    {
        store.Caller.Need(A360Actions.Approve);
        var form = new Form();
        var decision = form.Pick(request.Decision, "Decision", "Decision", ["approve", "hold", "reject"]);
        var note = form.Text(request.Note, "Note", "Comments");
        form.Check();
        var permit = await store.ForChangeAsync(key, cancellationToken);
        if (permit.Status == PermitRules.Closed) throw AuditProblem.Conflict($"{permit.Code} is closed.");
        var suffix = note is null ? "" : $": {note}";
        if (decision == "hold")
        {
            if (permit.Status == PermitRules.OnHold) throw AuditProblem.Conflict($"{permit.Code} is on hold already.");
            permit.Status = PermitRules.OnHold;
            return await SavedAsync(permit, "Permit put on hold" + suffix, store, cancellationToken);
        }

        if (permit.Status == PermitRules.Active) throw AuditProblem.Conflict($"{permit.Code} has been approved already.");
        if (decision == "approve" && permit.To < store.Clock.Now) throw AuditProblem.Conflict($"{permit.Code} ended on {ComplianceClock.Minute(permit.To).Replace('T', ' ')}. Change its dates first.");
        foreach (var open in permit.Approvals.Where(a => a.State == "Pending"))
        {
            (open.State, open.Name, open.Date) = (decision == "approve" ? PermitRules.Approved : PermitRules.Rejected, store.Caller.UserName, store.Clock.Today);
        }

        // Refused after it had been approved and put on hold: it may not be renewed as an approved one.
        if (decision == "reject" && PermitRules.IsApproved(permit)) (permit.Approvals[^1].State, permit.Approvals[^1].Name, permit.Approvals[^1].Date) = (PermitRules.Rejected, store.Caller.UserName, store.Clock.Today);
        permit.Status = decision == "approve" ? PermitRules.Active : PermitRules.Closed;
        if (decision == "approve") permit.IssuedBy = store.Caller.UserName;
        return decision == "approve"
            ? await SavedAsync(permit, "Permit approved" + suffix, store, cancellationToken, EventAction.Approved)
            : await SavedAsync(permit, "Permit rejected" + suffix, store, cancellationToken, EventAction.Rejected);
    }

    /// <summary>Valid for the same number of days again, from its end or from today when that has passed.</summary>
    private static async Task<object> RenewAsync(string key, Store store, CancellationToken cancellationToken)
    {
        var permit = await store.ForChangeAsync(key, cancellationToken);
        if (!PermitRules.IsApproved(permit)) throw AuditProblem.Conflict($"{permit.Code} hasn't been approved, so it can't be renewed.");
        if (permit.Status == PermitRules.OnHold) throw AuditProblem.Conflict($"{permit.Code} is on hold. Resume it first.");
        var start = permit.To.Date < store.Clock.Today ? store.Clock.Today : permit.To.Date;
        permit.To = start.AddDays(permit.Days) + permit.To.TimeOfDay;
        permit.Status = PermitRules.Active;
        return await SavedAsync(permit, $"Permit renewed until {AuditText.Day(permit.To)}", store, cancellationToken);
    }

    private static async Task<object> TickCheckAsync(string key, int index, TickRequest request, Store store, CancellationToken cancellationToken)
    {
        var permit = await store.ForChangeAsync(key, cancellationToken);
        if (index < 0 || index >= permit.Checks.Count) throw AuditProblem.NotFound("There is no such check.");
        permit.Checks[index] = request.Done ?? throw AuditProblem.Invalid("Done", "Send done as true or false");
        return await SavedAsync(permit, $"{(permit.Checks[index] ? "Confirmed" : "Reopened")}: {PermitRules.Checks[index]}", store, cancellationToken);
    }

    private static async Task<object> TickConditionAsync(string key, int index, TickRequest request, Store store, CancellationToken cancellationToken)
    {
        var permit = await store.ForChangeAsync(key, cancellationToken);
        if (index < 0 || index >= permit.Conditions.Count) throw AuditProblem.NotFound("There is no such condition.");
        var condition = permit.Conditions[index];
        condition.Done = request.Done ?? throw AuditProblem.Invalid("Done", "Send done as true or false");
        return await SavedAsync(permit, $"{(condition.Done ? "Met" : "Reopened")}: {condition.Text}", store, cancellationToken);
    }

    private static async Task<object> AddConditionAsync(string key, ConditionRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var text = form.Need(request.Text, "Text", "Condition");
        form.Check();
        var permit = await store.ForChangeAsync(key, cancellationToken);
        if (permit.Conditions.Count >= 100) throw AuditProblem.Conflict("A permit can have at most 100 conditions.");
        permit.Conditions.Add(new PermitCondition { Text = text });
        return await SavedAsync(permit, $"Condition added: {text}", store, cancellationToken);
    }

    /// <summary>Every row becomes a new request for approval, whatever status the file gives it.</summary>
    private static async Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        await ComplianceText.ImportAsync(file, async row =>
        {
            if (row["Permit No."] is { } number && await store.TakenAsync(number, null, cancellationToken)) throw AuditProblem.Conflict($"{number} already exists");
            await CreateAsync(new PermitRequest(row["Permit Title", "Title"], row["Permit Type", "Type"], row["Asset"], row["Location", "Site / Location"], row["Contractor"], ComplianceText.ImportMoment(row["Valid From"]),
                ComplianceText.ImportMoment(row["Valid To"]), row["Risk", "Risk Level"], row["Work Description", "Description"], row["Safety Measures", "Safety"], row["Work Order", "Linked Work Order"]), store, cancellationToken);
        });
}
