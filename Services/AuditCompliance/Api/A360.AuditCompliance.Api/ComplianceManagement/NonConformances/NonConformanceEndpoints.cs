using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.PermitManagement;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.ComplianceManagement.NonConformance>;

namespace A360.AuditCompliance.Api.ComplianceManagement.NonConformances;

/// <summary>The non-conformance form. Title, Category, Severity, Asset, Location, SourceType and Due are needed.</summary>
/// <param name="RaisedBy">The signed-in user when left out.</param>
/// <param name="Action">The corrective action; kept as it is when left out of a change.</param>
/// <param name="Kind">Which picture the screen shows.</param>
public sealed record NonConformanceRequest(
    string? Title, string? Category, string? Severity, string? Asset, string? Location, string? SourceType, string? SourceRef, string? RaisedBy, string? Due, string? Action, string? Owner, string? Kind);

public sealed record RootCauseRequest(string? Method, string? Cause, List<string?>? Factors);

/// <param name="Status">Open, In Progress or Closed; kept when left out.</param>
public sealed record CapaRequest(string? Action, string? Owner, string? Due, int? Progress, string? Status);

/// <param name="From">Raised on or after this day.</param>
/// <param name="To">Raised on or before this day.</param>
public sealed record NonConformanceFilter(string? Search, string? Category, string? Severity, string? Status, string? Location, string? Source, string? Site, string? From, string? To);

public static class NonConformanceRules
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string Overdue = "Overdue";
    public const string Closed = "Closed";
    public static readonly string[] Statuses = [Open, InProgress, Overdue, Closed];
    public static readonly string[] Settable = [Open, InProgress, Closed];
    public static readonly string[] Severities = ["High", "Medium", "Low"];
    public static readonly string[] Steps = ["Replacement completed", "Certificate / inspection updated", "Record updated in Asset360", "Verify & close NC"];

    public static string StatusOf(NonConformance n, DateTime today) => n.Status != Closed && n.Due < today ? Overdue : n.Status ?? Open;

    /// <summary>Closing ticks every step; reopening takes back the last one, "Verify &amp; close".</summary>
    public static void SetStatus(NonConformance n, string status, DateTime today)
    {
        if (status == Closed)
        {
            if (n.Status != Closed) n.ClosedOn = today;
            n.Checklist = [.. Steps.Select(_ => true)];
            n.Progress = 100;
        }
        else
        {
            n.ClosedOn = null;
            n.Checklist[^1] = false;
        }

        n.Status = status;
    }
}

public static class NonConformanceEndpoints
{
    private static readonly string[] Categories = ["Safety", "Calibration", "HSE", "Asset Control", "Regulatory", "Maintenance"];
    private static readonly string[] Sources = ["Asset Audit", "Internal Audit", "Regulatory Inspection", "Safety Walk", "Calibration Check", "Self-Report"];
    private static readonly string[] Methods = ["5 Whys", "Fishbone (Ishikawa)", "Fault Tree", "Pareto"];
    private static readonly string[] Kinds = ["extinguisher", "gauge", "signage", "tag", "permit", "maintenance", "electrical", "ppe"];

    public static void MapNonConformances(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/non-conformances").WithTags("Compliance Management › Non-Conformance");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            Categories, NonConformanceRules.Severities, NonConformanceRules.Statuses, SourceTypes = Sources, RcaMethods = Methods, ClosureSteps = NonConformanceRules.Steps, Kinds,
            People = await store.Register.UsersAsync(token), Places = await store.Register.PlacesAsync(token)
        });
        group.MapGet("/corrective-actions", OpenActionsAsync);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Non-conformances");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Non-conformances");
        group.MapPost("", async (NonConformanceRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{ComplianceManagementModule.Route}/non-conformances/{added.Id}", Detail(added, store));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => Detail(await store.GetAsync(key, token), store));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/status", SetStatusAsync);
        group.MapPut("/{key}/checklist/{index:int}", TickAsync);
        group.MapPut("/{key}/root-cause", SaveRootCauseAsync);
        group.MapPut("/{key}/corrective-action", SaveActionAsync);
        group.MapDelete<NonConformance>();
        group.MapDocuments<NonConformance>();
    }

    private static object Show(NonConformance n, DateTime today) => new
    {
        Key = n.Id, Id = n.Code, Title = n.Name, Description = n.Name, n.Kind, n.Category, n.Severity, RaisedOn = ComplianceClock.Minute(n.RaisedOn), Due = AuditText.Day(n.Due), Status = NonConformanceRules.StatusOf(n, today),
        ClosedOn = n.ClosedOn is { } on ? AuditText.Day(on) : null, n.Asset, n.Location, Site = n.SiteName, n.SourceType, n.SourceRef, n.RaisedBy,
        RootCause = new { Method = n.RcaMethod, Cause = n.RcaCause, Factors = n.RcaFactors }, Capa = new { n.Action, n.Owner, Due = AuditText.Day(n.Due), n.Progress }, n.Checklist
    };

    private static object Detail(NonConformance n, Store store) => new { NonConformance = Show(n, store.Clock.Today), Attachments = store.FilesOf(n), History = store.HistoryOf(n) };

    private static async Task<List<NonConformance>> FilterAsync(NonConformanceFilter filter, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var from = form.Day(filter.From, "from");
        var to = form.Day(filter.To, "to")?.AddDays(1);
        form.Check();
        return [.. (await store.ListAsync(cancellationToken)).Where(n => ComplianceText.Is(filter.Category, n.Category) && ComplianceText.Is(filter.Severity, n.Severity)
            && ComplianceText.Is(filter.Status, NonConformanceRules.StatusOf(n, store.Clock.Today)) && ComplianceText.Is(filter.Location, n.Location) && ComplianceText.Is(filter.Source, n.SourceType)
            && (ComplianceText.Is(filter.Site, n.SiteName) || AuditText.Same(n.SiteId, filter.Site) || AuditText.Same(filter.Site, ComplianceText.AllSites))
            && (from is null || n.RaisedOn >= from) && (to is null || n.RaisedOn < to) && ComplianceText.Has(filter.Search, n.Code, n.Name, n.Asset, n.Location, n.SourceRef))];
    }

    private static async Task<object> ListAsync([AsParameters] NonConformanceFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await FilterAsync(filter, store, cancellationToken), page, pageSize, n => Show(n, store.Clock.Today));

    /// <summary>Corrective actions of whatever isn't closed.</summary>
    private static async Task<object> OpenActionsAsync([AsParameters] NonConformanceFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows([.. (await FilterAsync(filter, store, cancellationToken)).Where(n => n.Status != NonConformanceRules.Closed)], page, pageSize, n => Show(n, store.Clock.Today));

    /// <summary>The figures above the list and the category, source and trend tabs.</summary>
    private static async Task<object> SummaryAsync([AsParameters] NonConformanceFilter filter, Store store, CancellationToken cancellationToken)
    {
        var today = store.Clock.Today;
        var rows = (await FilterAsync(filter, store, cancellationToken)).Select(n => (Nc: n, Status: NonConformanceRules.StatusOf(n, today))).ToList();
        object Of(string status) => new { Count = rows.Count(r => r.Status == status), Share = ComplianceText.Share(rows.Count(r => r.Status == status), rows.Count) };
        IEnumerable<object> By(string[] names, Func<NonConformance, string> of) => names.Select(name =>
        {
            var group = rows.Where(r => of(r.Nc) == name).ToList();
            return new
            {
                Name = name, Total = group.Count, Open = group.Count(r => r.Status is NonConformanceRules.Open or NonConformanceRules.InProgress), Overdue = group.Count(r => r.Status == NonConformanceRules.Overdue),
                Closed = group.Count(r => r.Status == NonConformanceRules.Closed)
            };
        });
        var first = today.AddDays(1 - today.Day);
        return new
        {
            Total = rows.Count, Closed = Of(NonConformanceRules.Closed), InProgress = Of(NonConformanceRules.InProgress), Overdue = Of(NonConformanceRules.Overdue), Open = Of(NonConformanceRules.Open),
            ByCategory = By(Categories, n => n.Category), BySource = By(Sources, n => n.SourceType),
            BySeverity = NonConformanceRules.Severities.Select(s => new { Name = s, Value = rows.Count(r => r.Nc.Severity == s) }),
            Trend = Enumerable.Range(-5, 6).Select(i => AuditText.Day(first.AddMonths(i))[..7]).Select(m => new
            {
                Month = m, Raised = rows.Count(r => AuditText.Day(r.Nc.RaisedOn).StartsWith(m, StringComparison.Ordinal)), Closed = rows.Count(r => r.Nc.ClosedOn is { } on && AuditText.Day(on).StartsWith(m, StringComparison.Ordinal))
            }),
            ClosureRate = ComplianceText.Share(rows.Count(r => r.Status == NonConformanceRules.Closed), rows.Count)
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] NonConformanceFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("non-conformances", ["NC No.", "Description", "Category", "Severity", "Source", "Asset", "Location", "Raised On", "Due Date", "Status", "CAPA Owner", "CAPA Progress %", "Source Type", "Raised By", "Corrective Action"],
            ComplianceText.Ticked(await FilterAsync(filter, store, cancellationToken), codes, n => n.Code).Select(n => new object?[]
            {
                n.Code, n.Name, n.Category, n.Severity, n.SourceRef, n.Asset, n.Location, AuditText.Day(n.RaisedOn), n.Due, NonConformanceRules.StatusOf(n, store.Clock.Today), n.Owner, n.Progress, n.SourceType, n.RaisedBy, n.Action
            }));

    private static async Task<NonConformance> CreateAsync(NonConformanceRequest request, Store store, CancellationToken cancellationToken)
    {
        var nc = new NonConformance { Status = NonConformanceRules.Open, RaisedOn = store.Clock.Now, Checklist = [.. NonConformanceRules.Steps.Select(_ => false)] };
        await ApplyAsync(request, nc, store, cancellationToken);
        var year = store.Clock.Today.Year;
        await store.AddAsync(nc, await store.NumberAsync($"compliance-nc-{year}", $"NC-{year}-", 4, cancellationToken), $"NC raised from {nc.SourceRef}", cancellationToken);
        return nc;
    }

    private static async Task<object> UpdateAsync(string key, NonConformanceRequest request, Store store, CancellationToken cancellationToken)
    {
        var nc = await store.ForChangeAsync(key, cancellationToken);
        await ApplyAsync(request, nc, store, cancellationToken);
        return await SavedAsync(nc, "NC details updated", store, cancellationToken);
    }

    private static async Task<object> SavedAsync(NonConformance nc, string text, Store store, CancellationToken cancellationToken)
    {
        await store.SaveAsync(nc, text, cancellationToken);
        return Detail(nc, store);
    }

    private static async Task ApplyAsync(NonConformanceRequest request, NonConformance n, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        n.Name = form.Need(request.Title, "Title", "Description");
        n.Category = form.Pick(request.Category, "Category", "Category", Categories);
        n.Severity = form.Pick(request.Severity, "Severity", "Severity", NonConformanceRules.Severities);
        n.Asset = form.Need(request.Asset, "Asset", "Asset", 200);
        n.Location = form.Need(request.Location, "Location", "Location", 300);
        n.SourceType = form.Pick(request.SourceType, "SourceType", "Source", Sources);
        n.SourceRef = form.Text(request.SourceRef, "SourceRef", "Source reference", 200) ?? n.SourceType;
        n.RaisedBy = form.Text(request.RaisedBy, "RaisedBy", "Raised by", 200) ?? (n.RaisedBy.Length > 0 ? n.RaisedBy : store.Caller.UserName);
        n.Due = form.NeedDay(request.Due, "Due", "Due date");
        n.Action = form.Text(request.Action, "Action", "Corrective action", AuditText.MaxNotes) ?? n.Action;
        n.Owner = form.Text(request.Owner, "Owner", "CAPA owner", 200) ?? n.Owner;
        n.Kind = form.Pick(request.Kind, "Kind", "Kind", Kinds, n.Kind);
        form.Check();
        await store.PlaceAsync(n, n.Location, "Location", n.Asset, cancellationToken);
    }

    private static async Task<object> SetStatusAsync(string key, StatusRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", NonConformanceRules.Settable);
        form.Check();
        var nc = await store.ForChangeAsync(key, cancellationToken);
        NonConformanceRules.SetStatus(nc, status, store.Clock.Today);
        return await SavedAsync(nc, $"Status changed to {NonConformanceRules.StatusOf(nc, store.Clock.Today)}", store, cancellationToken);
    }

    /// <summary>A step of the closure checklist; the last one closes it and needs the others done.</summary>
    private static async Task<object> TickAsync(string key, int index, TickRequest request, Store store, CancellationToken cancellationToken)
    {
        var done = request.Done ?? throw AuditProblem.Invalid("Done", "Send done as true or false");
        var last = NonConformanceRules.Steps.Length - 1;
        if (index < 0 || index > last) throw AuditProblem.NotFound("There is no such step.");
        var nc = await store.ForChangeAsync(key, cancellationToken);
        if (nc.Status == NonConformanceRules.Closed) throw AuditProblem.Conflict($"{nc.Code} is already closed");
        if (index == last && done)
        {
            if (!nc.Checklist.Take(last).All(c => c)) throw AuditProblem.Conflict("Complete the other closure steps before verifying");
            NonConformanceRules.SetStatus(nc, NonConformanceRules.Closed, store.Clock.Today);
            return await SavedAsync(nc, "NC verified and closed", store, cancellationToken);
        }

        nc.Checklist[index] = done;
        nc.Progress = Math.Max(nc.Progress, (int)Math.Round(100.0 * nc.Checklist.Take(last).Count(c => c) / last));
        return await SavedAsync(nc, $"{(done ? "Completed" : "Reopened")}: {NonConformanceRules.Steps[index]}", store, cancellationToken);
    }

    private static async Task<object> SaveRootCauseAsync(string key, RootCauseRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var method = form.Pick(request.Method, "Method", "Method", Methods, Methods[0]);
        var cause = form.Need(request.Cause, "Cause", "Root cause", AuditText.MaxNotes);
        var factors = form.List(request.Factors, "Factors", "Contributing factors");
        form.Check();
        var nc = await store.ForChangeAsync(key, cancellationToken);
        (nc.RcaMethod, nc.RcaCause, nc.RcaFactors) = (method, cause, factors);
        return await SavedAsync(nc, $"Root cause recorded ({method})", store, cancellationToken);
    }

    /// <summary>The corrective action's due date is the non-conformance's as well.</summary>
    private static async Task<object> SaveActionAsync(string key, CapaRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var action = form.Need(request.Action, "Action", "Action", AuditText.MaxNotes);
        var owner = form.Need(request.Owner, "Owner", "Owner", 200);
        var due = form.NeedDay(request.Due, "Due", "Due date");
        if (request.Progress is < 0 or > 100) form.Error("Progress", "Progress must be 0 to 100");
        var status = AuditText.Clean(request.Status) is null ? null : form.Pick(request.Status, "Status", "Status", NonConformanceRules.Settable);
        form.Check();
        var nc = await store.ForChangeAsync(key, cancellationToken);
        (nc.Action, nc.Owner, nc.Due, nc.Progress) = (action, owner, due, request.Progress ?? nc.Progress);
        NonConformanceRules.SetStatus(nc, status ?? nc.Status!, store.Clock.Today);
        return await SavedAsync(nc, $"CAPA updated – {NonConformanceRules.StatusOf(nc, store.Clock.Today)} ({nc.Progress}%)", store, cancellationToken);
    }

    /// <summary>Every row is raised as new, whatever status the file gives it.</summary>
    private static async Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        await ComplianceText.ImportAsync(file, async row =>
        {
            if (row["NC No."] is { } number && await store.TakenAsync(number, null, cancellationToken)) throw AuditProblem.Conflict($"{number} already exists");
            var source = row["Source Type"] ?? AuditText.Option(Sources, row["Source"]?.Split('(')[0]);
            await CreateAsync(new NonConformanceRequest(row["Description", "Title"], row["Category"], row["Severity"], row["Asset"], row["Location"], source, row["Source Reference", "Source"], row["Raised By"],
                ComplianceText.ImportDay(row["Due Date", "Due"]), row["Corrective Action", "Action"], row["CAPA Owner", "Owner"], null), store, cancellationToken);
        });
}
