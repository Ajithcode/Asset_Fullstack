using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.ComplianceManagement.RenewalItem>;

namespace A360.AuditCompliance.Api.ComplianceManagement.ExpiryRenewal;

/// <summary>The item form. Everything but Kind and CertNo is needed; the id can't be changed afterwards.</summary>
public sealed record RenewalItemRequest(
    string? Id, string? Name, string? Kind, string? ExpiryType, string? Category, string? Location, string? Authority, string? CertNo, string? IssueDate, string? Expiry);

/// <param name="Action">request, progress, approved or completed.</param>
/// <param name="NewExpiry">For "completed": the new expiry date; a year on when left out.</param>
/// <param name="Cost">For "completed": in INR.</param>
public sealed record RenewalStepRequest(string? Action, string? NewExpiry, double? Cost, string? Note);

public sealed record InRenewalRequest(bool? InRenewal);

public sealed record BulkRenewRequest(List<string>? Ids);

/// <summary>Only what is sent is changed.</summary>
/// <param name="Alerts">Four switches: expiry reminder, auto-create renewal request, notify owner and team, escalate when overdue.</param>
public sealed record RenewalSettingsRequest(int? LeadTime, bool? AutoRenewal, string? Frequency, string? Team, List<bool>? Alerts);

/// <param name="Tab">soon (up to 30 days), d90 (31 to 90), expired, renewal or valid; all items when left out.</param>
public sealed record RenewalFilter(string? Search, string? Type, string? Category, string? Location, string? Site, string? Tab);

public static class RenewalRules
{
    public static readonly string[] Steps = ["Request", "In Progress", "Approved", "Completed"];
    public static readonly string[] Frequencies = ["30, 15, 7 Days", "60, 30, 15, 7 Days", "30, 7, 1 Days", "15, 7 Days"];

    /// <summary>expired, soon, d90, valid or renewal: the list's tabs.</summary>
    public static string BucketOf(RenewalItem i, DateTime today) =>
        i.InRenewal ? "renewal" : (i.Expiry - today).Days switch { < 0 => "expired", <= 30 => "soon", <= 90 => "d90", _ => "valid" };

    public static string LabelOf(string bucket) => bucket switch { "soon" => "Expiring Soon", "expired" => "Expired", "renewal" => "In Renewal", _ => "Valid" };

    /// <summary>Dates of stages reached before stay; going back drops the later ones.</summary>
    public static void SetStage(RenewalItem i, int stage, DateTime today)
    {
        i.Stage = stage;
        i.StageDates = [.. i.StageDates.Take(stage)];
        while (i.StageDates.Count < stage + 1) i.StageDates.Add(today);
    }

    /// <summary>A year (365 days) after the expiry, or after today when it has expired.</summary>
    public static DateTime NextExpiry(RenewalItem i, DateTime today) => (i.Expiry < today ? today : i.Expiry).AddDays(365);
}

public static class RenewalEndpoints
{
    private static readonly string[] Types = ["Safety Certificate", "AMC Contract", "Inspection", "Statutory Permit", "Certification", "Calibration", "Insurance", "Warranty"];
    private static readonly string[] Categories = ["Fire & Safety", "HVAC", "Material Handling", "Mechanical", "PPE", "Medical", "Electrical", "Fleet", "Facilities"];
    private static readonly (string Kind, string Label)[] KindLabels =
    [
        ("extinguisher", "Fire Extinguisher"), ("hvac", "HVAC"), ("forklift", "Forklift"), ("compressor", "Compressor"), ("harness", "PPE / Harness"),
        ("firstaid", "First Aid / Medical"), ("generator", "Generator"), ("vehicle", "Vehicle"), ("lift", "Lift"), ("meter", "Gauge / Meter"), ("building", "Building / Other")
    ];
    private static readonly string[] Kinds = [.. KindLabels.Select(k => k.Kind)];
    private static readonly string[] Authorities = ["Fire & Emergency Services", "Municipality", "Third-party Inspector", "OEM Service Partner", "Accredited Lab", "Insurance Provider"];
    private static readonly string[] Teams = ["Facilities & Compliance", "HSE Team", "Maintenance Planning", "Procurement"];

    public static void MapExpiryRenewal(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/renewals").WithTags("Compliance Management › Expiry & Renewal");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            Types, Categories, Kinds, KindOptions = KindLabels.Select(k => new { k.Kind, k.Label }), Authorities, Teams, RenewalRules.Frequencies, RenewalRules.Steps, Places = await store.Register.PlacesAsync(token)
        });
        group.MapGet("/history", HistoryAsync);
        group.MapGet("/history/export", ExportHistoryAsync).LogsExport(Store.EntityType, "Renewal history");
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Expiry and renewal items");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Expiry and renewal items");
        group.MapGet("/settings", async (Store store, CancellationToken token) => Settings(await store.SettingsAsync(token)));
        group.MapPut("/settings", SaveSettingsAsync);
        group.MapPut("/bulk-renew", BulkRenewAsync);
        group.MapPost("", async (RenewalItemRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{ComplianceManagementModule.Route}/renewals/{added.Id}", Detail(added, store));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => Detail(await store.GetAsync(key, token), store));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/renewal", StepAsync);
        group.MapPut("/{key}/in-renewal", SetInRenewalAsync);
        group.MapDelete<RenewalItem>();
        group.MapDocuments<RenewalItem>();
    }

    private static object Show(RenewalItem i, DateTime today)
    {
        var bucket = RenewalRules.BucketOf(i, today);
        return new
        {
            Key = i.Id, Id = i.Code, i.Name, i.Kind, i.ExpiryType, i.Category, i.Location, Site = i.SiteName, i.Authority, i.CertNo, IssueDate = AuditText.Day(i.IssueDate), Expiry = AuditText.Day(i.Expiry),
            DaysLeft = (i.Expiry - today).Days, Bucket = bucket, Status = RenewalRules.LabelOf(bucket), i.InRenewal, i.Stage, StageDates = i.StageDates.Select(AuditText.Day)
        };
    }

    private static object Detail(RenewalItem i, Store store) => new { Item = Show(i, store.Clock.Today), Docs = store.FilesOf(i), History = store.HistoryOf(i) };

    private static bool At(RenewalItem i, string? site) => ComplianceText.Is(site, i.SiteName) || AuditText.Same(i.SiteId, site) || AuditText.Same(site, ComplianceText.AllSites);

    private static async Task<List<RenewalItem>> FilterAsync(RenewalFilter filter, Store store, CancellationToken cancellationToken)
    {
        var tab = AuditText.Wanted(filter.Tab)?.ToLowerInvariant();
        if (tab is not (null or "soon" or "d90" or "expired" or "renewal" or "valid")) throw AuditProblem.Invalid("tab", "Tab must be one of all, soon, d90, expired, renewal, valid");
        return [.. (await store.ListAsync(cancellationToken)).Where(i => (tab is null || RenewalRules.BucketOf(i, store.Clock.Today) == tab) && ComplianceText.Is(filter.Type, i.ExpiryType)
            && ComplianceText.Is(filter.Category, i.Category) && ComplianceText.Is(filter.Location, i.Location) && At(i, filter.Site) && ComplianceText.Has(filter.Search, i.Code, i.Name, i.ExpiryType, i.CertNo, i.Authority))];
    }

    private static async Task<object> ListAsync([AsParameters] RenewalFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await FilterAsync(filter, store, cancellationToken), page, pageSize, i => Show(i, store.Clock.Today));

    private static async Task<object> SummaryAsync(string? site, Store store, CancellationToken cancellationToken)
    {
        var buckets = (await store.ListAsync(cancellationToken)).Where(i => At(i, site)).Select(i => RenewalRules.BucketOf(i, store.Clock.Today)).ToList();
        object Of(string bucket) => new { Count = buckets.Count(b => b == bucket), Share = ComplianceText.Share(buckets.Count(b => b == bucket), buckets.Count) };
        return new { Total = buckets.Count, Valid = Of("valid"), Soon = Of("soon"), D90 = Of("d90"), Expired = Of("expired"), Renewal = Of("renewal") };
    }

    /// <summary>Finished renewals, the last first; those of removed items stay. An item can have several, so each has a key of its own.</summary>
    private static async Task<List<(string Key, string Id, RenewalRecord Renewal)>> HistoryRowsAsync(string? search, string? type, string? site, Store store, CancellationToken cancellationToken) =>
        [.. (await store.ListWithDeletedAsync(cancellationToken)).Where(i => At(i, site)).SelectMany(i => i.Renewals.Select(r => (Key: $"{i.Id}-{r.CompletedAt.Ticks}", Id: i.Code, r)))
            .Where(x => ComplianceText.Is(type, x.r.ExpiryType) && ComplianceText.Has(search, x.Id, x.r.Name, x.r.ExpiryType)).OrderByDescending(x => x.r.CompletedAt)];

    private static async Task<object> HistoryAsync(string? search, string? type, string? site, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await HistoryRowsAsync(search, type, site, store, cancellationToken), page, pageSize, x => new
        {
            x.Key, x.Id, x.Renewal.Name, x.Renewal.ExpiryType, OldExpiry = AuditText.Day(x.Renewal.OldExpiry), NewExpiry = AuditText.Day(x.Renewal.NewExpiry), Completed = AuditText.Day(x.Renewal.Completed),
            By = x.Renewal.Team, CompletedBy = x.Renewal.By, x.Renewal.Cost
        });

    private static async Task<IResult> ExportHistoryAsync(string? search, string? type, string? site, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("renewal-history", ["Asset ID", "Asset", "Expiry Type", "Previous Expiry", "New Expiry", "Completed", "Team", "Cost (INR)"],
            ComplianceText.Ticked(await HistoryRowsAsync(search, type, site, store, cancellationToken), codes, x => x.Key).Select(x => new object?[] { x.Id, x.Renewal.Name, x.Renewal.ExpiryType, x.Renewal.OldExpiry, x.Renewal.NewExpiry, x.Renewal.Completed, x.Renewal.Team, x.Renewal.Cost }));

    private static async Task<IResult> ExportAsync([AsParameters] RenewalFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("expiry-renewal", ["Asset ID", "Asset / Item", "Expiry Type", "Category", "Location", "Issuing Authority", "Certificate No.", "Issue Date", "Current Expiry", "Days Left", "Status"],
            ComplianceText.Ticked(await FilterAsync(filter, store, cancellationToken), codes, i => i.Code, i => i.Id).Select(i => new object?[]
            {
                i.Code, i.Name, i.ExpiryType, i.Category, i.Location, i.Authority, i.CertNo, i.IssueDate, i.Expiry, store.Clock.DaysTo(i.Expiry), RenewalRules.LabelOf(RenewalRules.BucketOf(i, store.Clock.Today))
            }));

    private static async Task<RenewalItem> CreateAsync(RenewalItemRequest request, Store store, CancellationToken cancellationToken)
    {
        var item = new RenewalItem { Status = "Active" };
        var form = new Form();
        var id = form.Need(request.Id, "Id", "Asset ID", 100);
        if (id.Length > 0 && await store.TakenAsync(id, null, cancellationToken)) form.Error("Id", "This asset ID is already tracked");
        await ApplyAsync(request, item, id, form, store, cancellationToken);
        await store.AddAsync(item, id.ToUpperInvariant(), "Item registered for expiry tracking", cancellationToken);
        return item;
    }

    private static async Task<object> UpdateAsync(string key, RenewalItemRequest request, Store store, CancellationToken cancellationToken)
    {
        var item = await store.ForChangeAsync(key, cancellationToken);
        await ApplyAsync(request, item, item.Code, new Form(), store, cancellationToken);
        return await SavedAsync(item, "Item details updated", store, cancellationToken);
    }

    private static async Task<object> SavedAsync(RenewalItem item, string text, Store store, CancellationToken cancellationToken)
    {
        await store.SaveAsync(item, text, cancellationToken);
        return Detail(item, store);
    }

    private static async Task ApplyAsync(RenewalItemRequest request, RenewalItem i, string assetId, Form form, Store store, CancellationToken cancellationToken)
    {
        i.Name = form.Need(request.Name, "Name", "Name");
        i.Kind = form.Pick(request.Kind, "Kind", "Asset kind", Kinds, "building");
        i.ExpiryType = form.Pick(request.ExpiryType, "ExpiryType", "Expiry type", Types);
        i.Category = form.Pick(request.Category, "Category", "Category", Categories);
        i.Location = form.Need(request.Location, "Location", "Location", 300);
        i.Authority = form.Need(request.Authority, "Authority", "Authority", 200);
        i.CertNo = form.Text(request.CertNo, "CertNo", "Certificate / document no.", 100);
        i.IssueDate = form.NeedDay(request.IssueDate, "IssueDate", "Issue date");
        i.Expiry = form.NeedDay(request.Expiry, "Expiry", "Expiry date");
        if (i.IssueDate != default && i.Expiry != default && i.Expiry < i.IssueDate) form.Error("Expiry", "Expiry must be after the issue date");
        form.Check();
        await store.PlaceAsync(i, i.Location, "Location", assetId, cancellationToken);
    }

    /// <summary>Moves the renewal to a stage, or finishes it with a new expiry date.</summary>
    private static async Task<object> StepAsync(string key, RenewalStepRequest request, Store store, CancellationToken cancellationToken)
    {
        var today = store.Clock.Today;
        var form = new Form();
        var action = form.Pick(request.Action, "Action", "Action", ["request", "progress", "approved", "completed"]);
        var note = form.Text(request.Note, "Note", "Notes");
        var expiry = form.Day(request.NewExpiry, "NewExpiry");
        if (action == "completed" && expiry <= today) form.Error("NewExpiry", $"Pick a date after {AuditText.Day(today)}");
        if (request.Cost is < 0 or > 1_000_000_000_000 or double.NaN) form.Error("Cost", "Give a cost of 0 or more");
        form.Check();
        var item = await store.ForChangeAsync(key, cancellationToken);
        if (action != "completed")
        {
            var stage = action switch { "request" => 0, "progress" => 1, _ => 2 };
            RenewalRules.SetStage(item, stage, today);
            return await SavedAsync(item, (stage switch { 0 => "Renewal requested", 1 => "Renewal in progress", _ => "Renewal approved" }) + (note is null ? "" : $": {note}"), store, cancellationToken);
        }

        var until = expiry ?? RenewalRules.NextExpiry(item, today);
        item.Renewals.Insert(0, new RenewalRecord
        {
            Name = item.Name, ExpiryType = item.ExpiryType, OldExpiry = item.Expiry, NewExpiry = until, Completed = today, CompletedAt = store.Clock.UtcNow, Cost = request.Cost, By = store.Caller.UserName,
            Team = (await store.SettingsAsync(cancellationToken)).Team
        });
        (item.Expiry, item.IssueDate, item.Stage, item.StageDates, item.InRenewal) = (until, today, -1, [], false);
        return await SavedAsync(item, $"Renewal completed – new expiry {AuditText.Day(until)}{(note is null ? "" : $" ({note})")}", store, cancellationToken);
    }

    private static void MoveToRenewal(RenewalItem item, DateTime today)
    {
        item.InRenewal = true;
        if (item.Stage < 0) RenewalRules.SetStage(item, 0, today);
    }

    private static async Task<object> SetInRenewalAsync(string key, InRenewalRequest request, Store store, CancellationToken cancellationToken)
    {
        var on = request.InRenewal ?? throw AuditProblem.Invalid("InRenewal", "Send inRenewal as true or false");
        var item = await store.ForChangeAsync(key, cancellationToken);
        if (on) MoveToRenewal(item, store.Clock.Today);
        else item.InRenewal = false;
        return await SavedAsync(item, on ? "Moved to renewal" : "Removed from renewal", store, cancellationToken);
    }

    private static async Task<object> BulkRenewAsync(BulkRenewRequest request, Store store, CancellationToken cancellationToken)
    {
        var ids = (request.Ids ?? []).Select(AuditText.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) throw AuditProblem.Invalid("Ids", "Select items in the list to renew them together");
        if (ids.Count > 5000) throw AuditProblem.Invalid("Ids", "At most 5000 items at a time");
        var (done, failed) = (0, new List<object>());
        foreach (var id in ids)
        {
            try
            {
                var item = await store.ForChangeAsync(id, cancellationToken);
                MoveToRenewal(item, store.Clock.Today);
                await store.SaveAsync(item, "Bulk renewal requested", cancellationToken);
                done++;
            }
            catch (AuditProblem problem)
            {
                failed.Add(new { Id = id, problem.Message });
            }
        }

        return new { Done = done, Failed = failed };
    }

    private static Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        ComplianceText.ImportAsync(file, row => CreateAsync(new RenewalItemRequest(row["Asset ID", "Id"], row["Asset / Item", "Name"], row["Kind", "Asset Kind"], row["Expiry Type"], row["Category"], row["Location"],
            row["Issuing Authority", "Authority"], row["Certificate No.", "Certificate / Document No."], ComplianceText.ImportDay(row["Issue Date"]), ComplianceText.ImportDay(row["Current Expiry", "Expiry Date", "Expiry"])), store, cancellationToken));

    private static object Settings(ComplianceSettings s) => new { s.LeadTime, s.AutoRenewal, s.Frequency, s.Team, s.Alerts };

    private static async Task<object> SaveSettingsAsync(RenewalSettingsRequest request, Store store, CancellationToken cancellationToken) =>
        Settings(await store.SaveSettingsAsync((s, form) =>
        {
            if (request.LeadTime is < 1 or > 365) form.Error("LeadTime", "Lead time must be 1 to 365 days");
            s.LeadTime = request.LeadTime ?? s.LeadTime;
            s.AutoRenewal = request.AutoRenewal ?? s.AutoRenewal;
            s.Frequency = form.Pick(request.Frequency, "Frequency", "Reminder frequency", RenewalRules.Frequencies, s.Frequency);
            s.Team = form.Text(request.Team, "Team", "Responsible team", 200) ?? s.Team;
            if (request.Alerts is { Count: not 4 }) form.Error("Alerts", "Send all four alert switches");
            s.Alerts = request.Alerts ?? s.Alerts;
        }, cancellationToken));
}
