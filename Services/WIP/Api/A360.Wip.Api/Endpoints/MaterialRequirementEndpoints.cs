using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record SaveBomLineRequest(
    string? MaterialCode,
    double? QtyPerUnit,
    string? Description = null,
    string? MaterialId = null,
    string? Uom = null,
    string? Category = null,
    int? Level = null,
    string? ParentLineId = null,
    double? ScrapPercent = null,
    double? OnHand = null,
    double? Reserved = null,
    double? Issued = null,
    double? Consumed = null,
    string? Warehouse = null,
    string? Bin = null,
    string? Stage = null,
    string? AlternateCode = null,
    string? AlternateDescription = null,
    double? AlternateOnHand = null,
    string? AlternateWarehouse = null,
    string? AlternateBin = null,
    string? AlternateNote = null,
    string? PurchaseOrder = null,
    DateTime? PurchaseOrderEta = null,
    string? Supplier = null,
    string? BomRevision = null,
    int? Sequence = null);

public sealed record IssueRequestLineInput(string? BomLineId, double? Quantity, string? BatchNo = null);

/// <summary>Optional body of /issue-requests/{id}/issue: the batch the warehouse picked per line.</summary>
public sealed record IssueMaterialRequestBody(List<IssueRequestLineInput>? Lines = null);

public sealed record CreateIssueRequestRequest(
    string? JobOrderId,
    string? Stage,
    string? DeliverTo,
    DateTime? NeededBy,
    string? Priority,
    string? Remarks,
    List<IssueRequestLineInput>? Lines);

public sealed record BomRow(
    string Id, int Sequence, int Level, string? ParentLineId, bool HasChildren, string MaterialCode, string? Description, string? Uom, string? Category,
    double QtyPerUnit, double ScrapPercent, double Required, double OnHand, double Reserved, double Issued, double Consumed, double Shortage, double CoverPercent,
    string Status, string? Warehouse, string? Bin, string? Stage, string? AlternateCode, string? AlternateDescription, string? AlternateNote, double AlternateOnHand,
    string? SubstitutedFrom, string? PurchaseOrder, DateTime? PurchaseOrderEta, string? Supplier, string? PurchaseRequisition, string? IssueRequestNo,
    bool CanReserve, bool CanSubstitute, bool CanRaisePurchaseRequisition, IReadOnlyList<string> Actions);

/// <summary>
/// WIP / Operations › Material Requirements / BOM (/api/material-requirements): each job's multi-level bill of
/// materials with required quantity (qty per unit × parent qty × (1 + scrap %)), on-hand, reserved, issued, consumed
/// and shortage; material need per process stage; shortages with expected receipts; Reserve Stock, alternate
/// substitution, purchase requisitions and material issue requests (MIR) to the warehouse. A job without BOM lines
/// gets them from its Materials (Job Master BOM) the first time it is opened.
/// </summary>
public static class MaterialRequirementEndpoints
{
    public const string Root = "/api/material-requirements";
    public static readonly string[] LineStatuses = ["Fully Available", "Partial", "Shortage", "Issued"];
    public static readonly string[] Categories = ["Electronic Component", "PCB / Substrate", "Sub-assembly", "Raw Material", "Consumable", "Mechanical", "Packaging"];
    public static readonly string[] Priorities = ["Normal", "Urgent"];
    public static readonly string[] RequestStatuses = ["Sent", "Issued", "Cancelled"];
    private static readonly string[] Discrete = ["pcs", "set", "roll", "nos", "no", "ea", "each", "kit", "unit", "units", "box"];

    public static IEndpointRouteBuilder MapMaterialRequirementEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup(Root).WithTags("MaterialRequirements");
        g.MapGet("/summary", SummaryAsync).WithName("GetMaterialRequirementSummary");
        g.MapGet("/form-options", FormOptionsAsync).WithName("GetMaterialRequirementFormOptions");
        g.MapGet("/jobs", JobsAsync).WithName("GetMaterialRequirementJobs");
        g.MapGet("/jobs/{jobId}", JobBomAsync).WithName("GetJobBom");
        g.MapPost("/jobs/{jobId}/sync-bom", SyncBomAsync).WithName("SyncJobBom");
        g.MapPost("/jobs/{jobId}/lines", CreateLineAsync).WithName("CreateBomLine");
        g.MapPost("/jobs/{jobId}/reserve-all", ReserveAllAsync).WithName("ReserveJobMaterials");
        g.MapGet("/jobs/{jobId}/issue-request-draft", DraftAsync).WithName("GetIssueRequestDraft");
        g.MapGet("/shortages", ShortagesAsync).WithName("GetMaterialShortages");

        g.MapGet("/lines/{id}", GetLineAsync).WithName("GetBomLine");
        g.MapPut("/lines/{id}", UpdateLineAsync).WithName("UpdateBomLine");
        g.MapDelete("/lines/{id}", DeleteLineAsync).WithName("DeleteBomLine");
        g.MapPost("/lines/{id}/reserve", ReserveLineAsync).WithName("ReserveBomLine");
        g.MapPost("/lines/{id}/substitute", SubstituteAsync).WithName("SubstituteBomLine");
        g.MapPost("/lines/{id}/purchase-requisition", RaisePrAsync).WithName("RaiseBomLinePurchaseRequisition");

        g.MapGet("/issue-requests", RequestsAsync).WithName("GetMaterialIssueRequests");
        g.MapGet("/issue-requests/{id}", GetRequestAsync).WithName("GetMaterialIssueRequest");
        g.MapPost("/issue-requests", CreateRequestAsync).WithName("CreateMaterialIssueRequest");
        g.MapPost("/issue-requests/{id}/issue", IssueRequestAsync).WithName("IssueMaterialIssueRequest");
        g.MapPost("/issue-requests/{id}/cancel", CancelRequestAsync).WithName("CancelMaterialIssueRequest");
        return routes;
    }

    // ------------------------------------------------------------------ figures

    private static double Planned(JobOrder job) => job.PlannedQuantity is { } q && q > 0 ? q : 1;

    private static double RoundRequired(double value, string? uom) =>
        Discrete.Contains((uom ?? "").Trim().ToLowerInvariant()) ? Math.Ceiling(R2(value)) : Math.Ceiling(value * 100 - 1e-6) / 100;

    /// <summary>Required quantity of every line (children use their parent's required quantity).</summary>
    private static Dictionary<string, double> Required(JobOrder job, IReadOnlyList<JobBomLine> lines)
    {
        var byId = lines.ToDictionary(l => l.Id);
        var memo = new Dictionary<string, double>();

        double Of(JobBomLine l, int depth)
        {
            if (memo.TryGetValue(l.Id, out var known)) return known;
            var parentQty = Clean(l.ParentLineId) is { } p && byId.TryGetValue(p, out var parent) && depth < 20 ? Of(parent, depth + 1) : Planned(job);
            return memo[l.Id] = RoundRequired(l.QtyPerUnit * parentQty * (1 + l.ScrapPercent / 100), l.Uom);
        }

        foreach (var l in lines) Of(l, 0);
        return memo;
    }

    private static List<BomRow> Rows(JobOrder job, IReadOnlyList<JobBomLine> lines)
    {
        var required = Required(job, lines);
        return lines.OrderBy(l => l.Sequence).Select(l =>
        {
            var req = required[l.Id];
            var covered = l.Issued + l.Reserved + l.OnHand;
            var shortage = R2(Math.Max(0, req - covered));
            var status = l.Issued >= req - 1e-9 ? "Issued" : shortage <= 0 ? "Fully Available" : covered > 0 ? "Partial" : "Shortage";
            var canReserve = l.OnHand > 0 && l.Issued + l.Reserved < req - 1e-9;
            var canSubstitute = Clean(l.AlternateCode) is not null && status != "Issued";
            var canPr = shortage > 0 && Clean(l.PurchaseRequisition) is null;
            var actions = new List<string>();
            if (canReserve) actions.Add("Reserve");
            if (canSubstitute) actions.Add("Substitute");
            if (canPr) actions.Add("Raise PR");
            if (l.Issued < req - 1e-9) actions.Add("Issue Request");
            return new BomRow(l.Id, l.Sequence, l.Level, l.ParentLineId, lines.Any(c => c.ParentLineId == l.Id), l.MaterialCode, l.Description, l.Uom, l.Category,
                l.QtyPerUnit, l.ScrapPercent, req, l.OnHand, l.Reserved, l.Issued, l.Consumed, shortage,
                req > 0 ? Math.Min(100, Math.Round((l.Issued + l.Reserved) / req * 100)) : 100, status, l.Warehouse, l.Bin, l.Stage, l.AlternateCode,
                l.AlternateDescription, l.AlternateNote, l.AlternateOnHand, l.SubstitutedFrom, l.PurchaseOrder, l.PurchaseOrderEta, l.Supplier,
                l.PurchaseRequisition, l.IssueRequestNo, canReserve, canSubstitute, canPr, actions);
        }).ToList();
    }

    private static object Kpis(IReadOnlyList<BomRow> rows, int jobs)
    {
        var n = Math.Max(1, rows.Count);
        return new
        {
            jobs,
            lines = rows.Count,
            shortages = rows.Count(r => r.Shortage > 0),
            reservedPercent = Math.Round(rows.Sum(r => r.Required > 0 ? Math.Min(1, (r.Reserved + r.Issued) / r.Required) : 1) / n * 100),
            issuedPercent = Math.Round(rows.Sum(r => r.Required > 0 ? Math.Min(1, r.Issued / r.Required) : 1) / n * 100),
            awaitingIssue = rows.Count(r => r.Reserved > 0 && r.Issued < r.Required)
        };
    }

    /// <summary>The job's stages with their scheduled start (material need-by) and station.</summary>
    private static async Task<List<(string Stage, string? Station, DateTime? Start)>> StagesAsync(JobOrder job, IReadOnlyList<JobBomLine> lines,
        IWipStore<JobStageInstance> stages, CancellationToken ct)
    {
        var routed = await stages.FindAsync(stages.Filter.Eq(x => x.JobOrderId, job.Id) & stages.Filter.Ne(x => x.IsDeleted, true), cancellationToken: ct);
        var list = routed.OrderBy(s => s.Sequence).ThenBy(s => s.StageNo)
            .Select(s => (Stage: s.StageName, Station: s.StationId, Start: s.PlannedStart ?? s.ActualStart)).ToList();
        foreach (var name in lines.Select(l => Clean(l.Stage)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!list.Any(s => SameStage(s.Stage, name))) list.Add((name, null, job.PlannedStartDate));
        }

        return list;
    }

    /// <summary>"STG-02 Assembly" matches a routed stage named "Assembly" and vice versa.</summary>
    private static bool SameStage(string? a, string? b) =>
        Same(a, b) || (Clean(a) is { } x && Clean(b) is { } y && (x.EndsWith(" " + y, StringComparison.OrdinalIgnoreCase) || y.EndsWith(" " + x, StringComparison.OrdinalIgnoreCase)));

    private static async Task<List<JobBomLine>> LinesAsync(IWipStore<JobBomLine> bom, string jobId, CancellationToken ct) =>
        await bom.FindAsync(bom.Filter.Eq(x => x.JobOrderId, jobId) & bom.Filter.Ne(x => x.IsDeleted, true), cancellationToken: ct);

    /// <summary>Creates BOM lines from the job's Materials when it has none (or adds the missing ones when forced).</summary>
    private static async Task<List<JobBomLine>> EnsureBomAsync(JobOrder job, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct, bool addMissing = false)
    {
        var lines = await LinesAsync(bom, job.Id, ct);
        if (lines.Count > 0 && !addMissing) return lines;

        var next = lines.Select(l => l.Sequence).DefaultIfEmpty(0).Max();
        var added = new List<JobBomLine>();
        foreach (var m in job.Materials)
        {
            var code = Clean(m.MaterialCode) ?? Clean(m.MaterialId) ?? Clean(m.MaterialName);
            if (code is null || lines.Any(l => Same(l.MaterialCode, code))) continue;
            added.Add(Stamp(new JobBomLine
            {
                JobOrderId = job.Id, JobOrderNo = job.JobOrderNo, Sequence = ++next, Level = 1, MaterialId = m.MaterialId, MaterialCode = code,
                Description = m.MaterialName, Uom = m.Unit, QtyPerUnit = m.Quantity
            }, user));
        }

        if (added.Count > 0)
        {
            foreach (var line in added)
            {
                line.ClientId = job.ClientId;
                line.TenantId = job.TenantId;
            }

            await bom.InsertManyAsync(added, ct);
        }

        return [.. lines, .. added];
    }

    // ------------------------------------------------------------------ views

    private static async Task<IResult> JobsAsync(IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<WorkCenter> centers, ICurrentUserAccessor user, CancellationToken ct,
        string? workCenter = null, string? search = null, bool includeClosed = false)
    {
        var (list, rows) = await ScopeAsync(jobs, bom, centers, user, workCenter, includeClosed, ct);
        var items = list.Where(j => Matches(search, j.JobOrderNo, j.JobName, j.ProductName, j.ProductCode))
            .Select(j =>
            {
                var mine = rows.Where(r => r.Job.Id == j.Id).Select(r => r.Row).ToList();
                return new
                {
                    id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName, product = j.ProductName ?? j.ProductCode, plannedQuantity = Planned(j), uom = j.Uom,
                    status = JobOrderStatuses.Normalize(j.Status) ?? j.Status, workCenterId = j.WorkCenterId, plannedStart = j.PlannedStartDate, templateCode = j.TemplateCode,
                    templateName = j.TemplateName, lines = mine.Count, shortages = mine.Count(r => r.Shortage > 0),
                    issuedPercent = mine.Count == 0 ? 0 : Math.Round(mine.Count(r => r.Status == "Issued") * 100.0 / mine.Count)
                };
            })
            .OrderBy(x => x.plannedStart ?? DateTime.MaxValue).ThenBy(x => x.jobOrderNo)
            .ToList();
        return Results.Ok(new { items, total = items.Count, kpis = Kpis(rows.Select(r => r.Row).ToList(), items.Count) });
    }

    /// <summary>Jobs in scope (open jobs with materials, optionally of one work center) and all their BOM rows.</summary>
    private static async Task<(List<JobOrder> Jobs, List<(JobOrder Job, BomRow Row, JobBomLine Line)> Rows)> ScopeAsync(IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom,
        IWipStore<WorkCenter> centers, ICurrentUserAccessor user, string? workCenter, bool includeClosed, CancellationToken ct)
    {
        var allLines = await AllAsync(bom, user, ct);
        var withLines = allLines.Select(l => l.JobOrderId).ToHashSet();
        var center = Clean(workCenter) is { } wc ? (await AllAsync(centers, user, ct)).FirstOrDefault(w => Same(w.WorkCenterCode, wc) || w.Id == wc) : null;
        var list = (await AllAsync(jobs, user, ct))
            .Where(j => withLines.Contains(j.Id) || j.Materials.Count > 0)
            .Where(j => includeClosed || !JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(j.Status) ?? JobOrderStatuses.NotStarted)
                || withLines.Contains(j.Id))
            .Where(j => Clean(workCenter) is null || (center is not null && (j.WorkCenterId == center.Id || Same(j.WorkCenterId, center.WorkCenterCode))))
            .ToList();
        var rows = new List<(JobOrder, BomRow, JobBomLine)>();
        foreach (var job in list)
        {
            var lines = allLines.Where(l => l.JobOrderId == job.Id).ToList();
            var byId = lines.ToDictionary(l => l.Id);
            rows.AddRange(Rows(job, lines).Select(r => (job, r, byId[r.Id])));
        }

        return (list, rows);
    }

    private static async Task<IResult> JobBomAsync(string jobId, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<JobStageInstance> stages, ICurrentUserAccessor user,
        CancellationToken ct, string? status = null, string? category = null, string? search = null)
    {
        var job = await JobAsync(jobs, jobId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var lines = await EnsureBomAsync(job, bom, user, ct);
        var all = Rows(job, lines);
        var filtered = all
            .Where(r => Clean(status) is null || Same(status, "All") || Same(r.Status, status))
            .Where(r => Clean(category) is null || Same(category, "All") || Same(r.Category, category))
            .Where(r => Matches(search, r.MaterialCode, r.Description, r.Stage, r.Warehouse, r.Bin, r.AlternateCode))
            .ToList();
        var now = DateTime.UtcNow;
        var stageList = await StagesAsync(job, lines, stages, ct);

        return Results.Ok(new
        {
            job = new
            {
                id = job.Id, jobOrderNo = job.JobOrderNo, jobName = job.JobName, product = job.ProductName ?? job.ProductCode, plannedQuantity = Planned(job), uom = job.Uom,
                status = JobOrderStatuses.Normalize(job.Status) ?? job.Status, scheduledStart = job.PlannedStartDate, templateCode = job.TemplateCode, templateName = job.TemplateName,
                workCenterId = job.WorkCenterId, bomRevision = lines.Select(l => l.BomRevision).FirstOrDefault(b => b is not null)
            },
            kpis = Kpis(all, 1),
            lines = filtered,
            stageNeeds = stageList.Select(s =>
            {
                var at = all.Where(r => SameStage(r.Stage, s.Stage)).ToList();
                var ready = at.Count(r => r.Status is "Issued" or "Fully Available");
                return new
                {
                    stage = s.Stage, station = s.Station, start = s.Start, lines = at.Count, ready, shortages = at.Count - ready,
                    readyPercent = at.Count == 0 ? 100 : Math.Round(ready * 100.0 / at.Count),
                    materials = at.Select(r => new { r.Id, r.MaterialCode, r.Description, r.Required, r.Status })
                };
            }),
            shortages = ShortRows(all.Where(r => r.Shortage > 0).Select(r => (job, r)), stageList, now)
        });
    }

    private static IEnumerable<object> ShortRows(IEnumerable<(JobOrder Job, BomRow Row)> rows, IReadOnlyList<(string Stage, string? Station, DateTime? Start)> stages, DateTime now) =>
        rows.Select(x =>
            {
                var needBy = stages.FirstOrDefault(s => SameStage(s.Stage, x.Row.Stage)).Start ?? x.Job.PlannedStartDate ?? now;
                var impact = x.Row.PurchaseOrderEta is { } eta ? Math.Max(0, (eta - (needBy > now ? needBy : now)).TotalMinutes) : -1;
                return new
                {
                    jobOrderId = x.Job.Id, jobOrderNo = x.Job.JobOrderNo, lineId = x.Row.Id, x.Row.MaterialCode, x.Row.Description, x.Row.Uom, x.Row.Stage, x.Row.Shortage,
                    x.Row.Required, needBy, x.Row.PurchaseOrder, x.Row.PurchaseOrderEta, x.Row.Supplier, x.Row.PurchaseRequisition, x.Row.AlternateCode,
                    delayMinutes = impact < 0 ? (double?)null : Math.Round(impact), noReceiptExpected = impact < 0, x.Row.CanSubstitute, x.Row.CanRaisePurchaseRequisition
                };
            })
            .OrderByDescending(x => x.noReceiptExpected).ThenByDescending(x => x.delayMinutes ?? 0)
            .Cast<object>();

    /// <summary>Shortages &amp; expected receipts across the jobs in scope.</summary>
    private static async Task<IResult> ShortagesAsync(IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<WorkCenter> centers, IWipStore<JobStageInstance> stages,
        ICurrentUserAccessor user, CancellationToken ct, string? workCenter = null, string? jobId = null)
    {
        var (_, rows) = await ScopeAsync(jobs, bom, centers, user, workCenter, false, ct);
        var result = new List<object>();
        foreach (var group in rows.Where(r => r.Row.Shortage > 0).GroupBy(r => r.Job.Id))
        {
            var job = group.First().Job;
            if (Clean(jobId) is { } wanted && job.Id != wanted && !Same(job.JobOrderNo, wanted)) continue;
            var stageList = await StagesAsync(job, group.Select(g => g.Line).ToList(), stages, ct);
            result.AddRange(ShortRows(group.Select(g => (job, g.Row)), stageList, DateTime.UtcNow));
        }

        return Results.Ok(new { items = result, total = result.Count });
    }

    private static async Task<IResult> SummaryAsync(IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<WorkCenter> centers, IWipStore<MaterialIssueRequest> requests,
        ICurrentUserAccessor user, CancellationToken ct, string? workCenter = null)
    {
        var (list, rows) = await ScopeAsync(jobs, bom, centers, user, workCenter, false, ct);
        var open = (await AllAsync(requests, user, ct)).Count(r => r.RequestStatus == "Sent");
        return Results.Ok(new
        {
            kpis = Kpis(rows.Select(r => r.Row).ToList(), list.Count),
            openIssueRequests = open,
            openPurchaseRequisitions = rows.Count(r => r.Row.PurchaseRequisition is not null && r.Row.Shortage > 0),
            byStatus = LineStatuses.ToDictionary(s => s, s => rows.Count(r => r.Row.Status == s))
        });
    }

    private static async Task<IResult> FormOptionsAsync(IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<WorkCenter> centers, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (list, rows) = await ScopeAsync(jobs, bom, centers, user, null, false, ct);
        return Results.Ok(new
        {
            jobs = list.OrderBy(j => j.JobOrderNo).Select(j => new { id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName }),
            workCenters = (await AllAsync(centers, user, ct)).OrderBy(w => w.WorkCenterCode).Select(w => new { id = w.Id, code = w.WorkCenterCode, name = w.WorkCenterName }),
            statuses = LineStatuses,
            categories = WipEndpointHelpers.Merge(Categories, rows.Select(r => r.Row.Category)),
            priorities = Priorities,
            requestStatuses = RequestStatuses,
            uoms = WipEndpointHelpers.Merge(["pcs", "kg", "g", "L", "m", "set", "roll", "kit"], rows.Select(r => r.Row.Uom))
        });
    }

    // ------------------------------------------------------------------ lines

    private static async Task<IResult> SyncBomAsync(string jobId, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct)
    {
        var job = await JobAsync(jobs, jobId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var before = (await LinesAsync(bom, job.Id, ct)).Count;
        var lines = await EnsureBomAsync(job, bom, user, ct, addMissing: true);
        return Results.Ok(new { added = lines.Count - before, lines = Rows(job, lines) });
    }

    private static async Task<IResult> GetLineAsync(string id, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct)
    {
        var line = await ScopedAsync(bom, id, user, ct);
        if (line is null) return NotFound("BOM line");
        return await RowResultAsync(line, jobs, bom, user, ct);
    }

    private static async Task<IResult> RowResultAsync(JobBomLine line, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct,
        int status = 200, object? extra = null)
    {
        var job = await jobs.GetScopedAsync(line.JobOrderId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var row = Rows(job, await LinesAsync(bom, job.Id, ct)).First(r => r.Id == line.Id);
        object body = extra is null ? row : new { line = row, result = extra };
        return status == 201 ? Results.Created($"{Root}/lines/{line.Id}", body) : Results.Ok(body);
    }

    private static async Task<IResult> CreateLineAsync(string jobId, SaveBomLineRequest request, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IEventLogger log,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var job = await JobAsync(jobs, jobId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var lines = await LinesAsync(bom, job.Id, ct);
        var line = Stamp(new JobBomLine { JobOrderId = job.Id, JobOrderNo = job.JobOrderNo, Sequence = lines.Select(l => l.Sequence).DefaultIfEmpty(0).Max() + 1 }, user);
        if (Apply(line, request, lines) is { } error) return error;
        await bom.CreateAsync(line, ct);
        await log.LogAsync("JobBomLine", line.Id, $"{job.JobOrderNo}/{line.MaterialCode}", EventAction.Created, ct);
        return await RowResultAsync(line, jobs, bom, user, ct, 201);
    }

    private static async Task<IResult> UpdateLineAsync(string id, SaveBomLineRequest request, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IEventLogger log,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var line = await ScopedAsync(bom, id, user, ct);
        if (line is null) return NotFound("BOM line");
        if (Apply(line, request, await LinesAsync(bom, line.JobOrderId, ct)) is { } error) return error;
        await bom.UpdateAsync(line.Id, Touch(line, user), ct);
        await log.LogAsync("JobBomLine", line.Id, $"{line.JobOrderNo}/{line.MaterialCode}", EventAction.Updated, ct);
        return await RowResultAsync(line, jobs, bom, user, ct);
    }

    private static async Task<IResult> DeleteLineAsync(string id, IWipStore<JobBomLine> bom, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var line = await ScopedAsync(bom, id, user, ct);
        if (line is null) return NotFound("BOM line");
        if ((await LinesAsync(bom, line.JobOrderId, ct)).Any(l => l.ParentLineId == line.Id)) return Conflict($"{line.MaterialCode} has child lines; delete them first.");
        if (line.Issued > 0 || line.Reserved > 0) return Conflict($"{line.MaterialCode} has stock reserved or issued; it is kept.");
        await SoftDeleteAsync(bom, line, user, ct);
        await log.LogAsync("JobBomLine", line.Id, $"{line.JobOrderNo}/{line.MaterialCode}", EventAction.Deleted, ct);
        return Results.NoContent();
    }

    private static IResult? Apply(JobBomLine l, SaveBomLineRequest r, IReadOnlyList<JobBomLine> siblings)
    {
        var errors = new Dictionary<string, string[]>();
        if (Clean(r.MaterialCode) is null) errors["MaterialCode"] = ["Material is required."];
        if (r.QtyPerUnit is not > 0) errors["QtyPerUnit"] = ["Qty per unit must be more than zero."];
        if (r.ScrapPercent is < 0 or > 100) errors["ScrapPercent"] = ["Scrap must be between 0 and 100 %."];
        foreach (var (name, value) in new[] { ("OnHand", r.OnHand), ("Reserved", r.Reserved), ("Issued", r.Issued), ("Consumed", r.Consumed), ("AlternateOnHand", r.AlternateOnHand) })
            if (value is < 0) errors[name] = [$"{name} cannot be negative."];
        JobBomLine? parent = null;
        if (Clean(r.ParentLineId) is { } pid)
        {
            parent = siblings.FirstOrDefault(s => s.Id == pid);
            if (parent is null || pid == l.Id) errors["ParentLineId"] = ["Parent line not found on this job."];
            else
            {
                // No cycles: the parent must not descend from this line.
                for (var p = parent; p is not null; p = siblings.FirstOrDefault(s => s.Id == p.ParentLineId))
                {
                    if (p.Id == l.Id) { errors["ParentLineId"] = ["A line cannot be under its own child."]; break; }
                    if (p.ParentLineId is null) break;
                }
            }
        }

        if (Clean(r.AlternateCode) is { } alt && Same(alt, r.MaterialCode)) errors["AlternateCode"] = ["The alternate must be a different material."];
        if (errors.Count > 0) return Invalid(errors);

        l.MaterialCode = Clean(r.MaterialCode)!.ToUpperInvariant();
        l.MaterialId = Clean(r.MaterialId);
        l.Description = Clean(r.Description);
        l.Uom = Clean(r.Uom);
        l.Category = Clean(r.Category);
        l.ParentLineId = parent?.Id;
        l.Level = parent is null ? Math.Max(1, r.Level ?? 1) : parent.Level + 1;
        l.QtyPerUnit = r.QtyPerUnit!.Value;
        l.ScrapPercent = r.ScrapPercent ?? 0;
        l.OnHand = r.OnHand ?? l.OnHand;
        l.Reserved = r.Reserved ?? l.Reserved;
        l.Issued = r.Issued ?? l.Issued;
        l.Consumed = r.Consumed ?? l.Consumed;
        (l.Warehouse, l.Bin, l.Stage) = (Clean(r.Warehouse), Clean(r.Bin), Clean(r.Stage));
        l.AlternateCode = Clean(r.AlternateCode)?.ToUpperInvariant();
        l.AlternateDescription = Clean(r.AlternateDescription);
        l.AlternateOnHand = r.AlternateOnHand ?? l.AlternateOnHand;
        (l.AlternateWarehouse, l.AlternateBin, l.AlternateNote) = (Clean(r.AlternateWarehouse), Clean(r.AlternateBin), Clean(r.AlternateNote));
        (l.PurchaseOrder, l.PurchaseOrderEta, l.Supplier) = (Clean(r.PurchaseOrder), Utc(r.PurchaseOrderEta), Clean(r.Supplier));
        l.BomRevision = Clean(r.BomRevision) ?? l.BomRevision;
        if (r.Sequence is > 0) l.Sequence = r.Sequence.Value;
        return null;
    }

    // ------------------------------------------------------------------ actions

    private static async Task<IResult> ReserveLineAsync(string id, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IInventoryGateway inventory, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var line = await ScopedAsync(bom, id, user, ct);
        if (line is null) return NotFound("BOM line");
        var job = await jobs.GetScopedAsync(line.JobOrderId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var row = Rows(job, await LinesAsync(bom, job.Id, ct)).First(r => r.Id == line.Id);
        var qty = R2(Math.Min(line.OnHand, row.Required - line.Issued - line.Reserved));
        if (qty <= 0) return Conflict($"Nothing to reserve for {line.MaterialCode}: no stock on hand or the requirement is already covered.");

        var posting = await ReserveAsync(line, job, qty, inventory, bom, user, ct);
        return await RowResultAsync(line, jobs, bom, user, ct, extra: new
        {
            reserved = qty, message = $"Reserved {qty} {line.Uom} of {line.MaterialCode} for {job.JobOrderNo} in {line.Warehouse} / {line.Bin}.",
            inventoryStatus = posting.Status, inventoryMessage = posting.Message
        });
    }

    private static async Task<InventoryPostingResult> ReserveAsync(JobBomLine line, JobOrder job, double qty, IInventoryGateway inventory, IWipStore<JobBomLine> bom,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        line.Reserved = R2(line.Reserved + qty);
        line.OnHand = R2(line.OnHand - qty);
        await bom.UpdateAsync(line.Id, Touch(line, user), ct);
        // The quantity is per job here, so pass it as a one-unit order line.
        var material = new JobTemplateMaterial { MaterialId = line.MaterialId, MaterialCode = line.MaterialCode, MaterialName = line.Description ?? line.MaterialCode, Quantity = qty, Unit = line.Uom };
        return await inventory.ReserveAsync(job, material, ct);
    }

    private static async Task<IResult> ReserveAllAsync(string jobId, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IInventoryGateway inventory, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var job = await JobAsync(jobs, jobId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var lines = await EnsureBomAsync(job, bom, user, ct);
        var rows = Rows(job, lines).Where(r => r.CanReserve).ToList();
        if (rows.Count == 0) return Conflict("Nothing to reserve – all available stock is already reserved or issued.");

        var done = new List<object>();
        foreach (var row in rows)
        {
            var line = lines.First(l => l.Id == row.Id);
            var qty = R2(Math.Min(line.OnHand, row.Required - line.Issued - line.Reserved));
            if (qty <= 0) continue;
            var posting = await ReserveAsync(line, job, qty, inventory, bom, user, ct);
            done.Add(new { lineId = line.Id, line.MaterialCode, reserved = qty, inventoryStatus = posting.Status });
        }

        return Results.Ok(new { message = $"Stock reserved for {done.Count} material line(s) of {job.JobOrderNo}.", reserved = done, lines = Rows(job, await LinesAsync(bom, job.Id, ct)) });
    }

    /// <summary>Swaps the line to its approved alternate (the original becomes the alternate).</summary>
    private static async Task<IResult> SubstituteAsync(string id, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var l = await ScopedAsync(bom, id, user, ct);
        if (l is null) return NotFound("BOM line");
        if (Clean(l.AlternateCode) is null) return Conflict($"{l.MaterialCode} has no approved alternate.");

        var original = (l.MaterialCode, l.Description, l.OnHand, l.Warehouse, l.Bin);
        var note = l.AlternateNote;
        (l.MaterialCode, l.Description, l.OnHand, l.Warehouse, l.Bin) = (l.AlternateCode!, l.AlternateDescription ?? l.AlternateCode, l.AlternateOnHand,
            l.AlternateWarehouse ?? l.Warehouse, l.AlternateBin ?? l.Bin);
        (l.AlternateCode, l.AlternateDescription, l.AlternateOnHand, l.AlternateWarehouse, l.AlternateBin) = original;
        l.AlternateNote = "Original material";
        l.SubstitutedFrom = original.MaterialCode;
        (l.PurchaseOrder, l.PurchaseOrderEta, l.Supplier, l.PurchaseRequisition) = (null, null, null, null);
        await bom.UpdateAsync(l.Id, Touch(l, user), ct);
        await log.LogDetailedAsync("JobBomLine", l.Id, $"{l.JobOrderNo}/{l.MaterialCode}", EventAction.Updated, $"Substituted {original.MaterialCode} with {l.MaterialCode}", ct);
        return await RowResultAsync(l, jobs, bom, user, ct, extra: new { message = $"{original.MaterialCode} substituted with alternate {l.MaterialCode} on {l.JobOrderNo}{(note is null ? "" : $" ({note})")}." });
    }

    private static async Task<IResult> RaisePrAsync(string id, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct)
    {
        var l = await ScopedAsync(bom, id, user, ct);
        if (l is null) return NotFound("BOM line");
        var job = await jobs.GetScopedAsync(l.JobOrderId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var row = Rows(job, await LinesAsync(bom, job.Id, ct)).First(r => r.Id == l.Id);
        if (row.Shortage <= 0) return Conflict($"{l.MaterialCode} has no shortage.");
        if (Clean(l.PurchaseRequisition) is { } pr) return Conflict($"{pr} is already raised for {l.MaterialCode}.");

        l.PurchaseRequisition = await bom.NextNumberAsync(Client(user), "purchase_requisition", "PR-", 5, ct);
        await bom.UpdateAsync(l.Id, Touch(l, user), ct);
        return await RowResultAsync(l, jobs, bom, user, ct, extra: new
        {
            purchaseRequisition = l.PurchaseRequisition, quantity = row.Shortage,
            message = $"Purchase requisition {l.PurchaseRequisition} raised for {row.Shortage} {l.Uom} of {l.MaterialCode} (needed for {l.Stage})."
        });
    }

    // ------------------------------------------------------------------ material issue requests

    /// <summary>The Create Material Issue Request form, pre-filled: open lines (reserved ones picked), deliver-to station and need-by of the stage.</summary>
    private static async Task<IResult> DraftAsync(string jobId, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<JobStageInstance> stages, ICurrentUserAccessor user,
        CancellationToken ct, string? lineId = null, string? stage = null)
    {
        var job = await JobAsync(jobs, jobId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        var lines = await EnsureBomAsync(job, bom, user, ct);
        var stageList = await StagesAsync(job, lines, stages, ct);
        var only = Clean(lineId) is { } lid ? lines.FirstOrDefault(l => l.Id == lid) : null;
        var stageName = Clean(stage) ?? only?.Stage;
        var picked = stageName is null ? stageList.FirstOrDefault() : stageList.FirstOrDefault(s => SameStage(s.Stage, stageName));

        return Results.Ok(new
        {
            jobOrderId = job.Id,
            jobOrderNo = job.JobOrderNo,
            stage = stageName,
            deliverTo = picked.Station,
            neededBy = picked.Start,
            priority = "Normal",
            stages = stageList.Select(s => new { s.Stage, s.Station, s.Start }),
            lines = Rows(job, lines).Where(r => r.Issued < r.Required).Select(r =>
            {
                var open = R2(r.Required - r.Issued);
                return new
                {
                    bomLineId = r.Id, r.MaterialCode, r.Description, r.Uom, open, quantity = R2(Math.Min(open, r.Reserved > 0 ? r.Reserved : open)),
                    pick = only is not null ? only.Id == r.Id : r.Reserved > 0
                };
            })
        });
    }

    private static async Task<IResult> CreateRequestAsync(CreateIssueRequestRequest request, IWipStore<JobOrder> jobs, IWipStore<JobBomLine> bom, IWipStore<MaterialIssueRequest> requests,
        IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var job = await JobAsync(jobs, request.JobOrderId, Client(user), ct);
        if (job is null) return Invalid("JobOrderId", "Job order not found.");
        var lines = await LinesAsync(bom, job.Id, ct);
        var rows = Rows(job, lines).ToDictionary(r => r.Id);
        var errors = new Dictionary<string, string[]>();
        if (Clean(request.DeliverTo) is null) errors["DeliverTo"] = ["Deliver to is required."];
        if (request.NeededBy is null) errors["NeededBy"] = ["Needed by is required."];
        var priority = OneOf(Priorities, request.Priority ?? "Normal");
        if (priority is null) errors["Priority"] = ["Priority must be Normal or Urgent."];
        var picked = (request.Lines ?? []).Where(x => Clean(x.BomLineId) is not null).ToList();
        if (picked.Count == 0) errors["Lines"] = ["Pick at least one material line."];
        foreach (var x in picked)
        {
            if (!rows.TryGetValue(x.BomLineId!, out var row)) { errors["Lines"] = [$"Line {x.BomLineId} is not on {job.JobOrderNo}."]; break; }
            var open = R2(row.Required - row.Issued);
            if (x.Quantity is not > 0 || x.Quantity > open + 1e-9) { errors["Lines"] = [$"{row.MaterialCode}: quantity must be more than 0 and at most {open}."]; break; }
        }

        if (errors.Count > 0) return Invalid(errors);

        var mir = Stamp(new MaterialIssueRequest
        {
            RequestNo = await requests.NextNumberAsync(Client(user), "request_no", "MIR-", 6, ct), JobOrderId = job.Id, JobOrderNo = job.JobOrderNo, Stage = Clean(request.Stage),
            DeliverTo = Clean(request.DeliverTo)!, NeededBy = Utc(request.NeededBy!.Value), Priority = priority!, Remarks = Clean(request.Remarks), RequestedBy = UserName(user),
            Lines = picked.Select(x => new MaterialIssueRequestLine
            {
                BomLineId = x.BomLineId!, MaterialCode = rows[x.BomLineId!].MaterialCode, Description = rows[x.BomLineId!].Description, Uom = rows[x.BomLineId!].Uom,
                Quantity = R2(x.Quantity!.Value), BatchNo = Clean(x.BatchNo)
            }).ToList()
        }, user);
        await requests.CreateAsync(mir, ct);
        foreach (var line in lines.Where(l => mir.Lines.Any(m => m.BomLineId == l.Id)))
        {
            line.IssueRequestNo = mir.RequestNo;
            await bom.UpdateAsync(line.Id, Touch(line, user), ct);
        }

        await log.LogAsync("MaterialIssueRequest", mir.Id, mir.RequestNo, EventAction.Created, ct);
        return Results.Created($"{Root}/issue-requests/{mir.Id}", new
        {
            request = mir,
            message = $"Material issue request {mir.RequestNo} sent to the warehouse – {mir.Lines.Count} line(s) for {job.JobOrderNo}, deliver to {mir.DeliverTo} by {mir.NeededBy:dd-MMM-yyyy HH:mm}."
        });
    }

    private static async Task<IResult> RequestsAsync(IWipStore<MaterialIssueRequest> requests, ICurrentUserAccessor user, CancellationToken ct, string? jobId = null,
        string? status = null, string? search = null, int? page = null, int? pageSize = null)
    {
        var rows = (await AllAsync(requests, user, ct))
            .Where(r => Clean(jobId) is null || r.JobOrderId == jobId || Same(r.JobOrderNo, jobId))
            .Where(r => Clean(status) is null || Same(status, "All") || Same(r.RequestStatus, status))
            .Where(r => Matches(search, r.RequestNo, r.JobOrderNo, r.Stage, r.DeliverTo) || r.Lines.Any(l => Matches(search, l.MaterialCode)))
            .OrderByDescending(r => r.CreatedAt)
            .ToList();
        return Results.Ok(Page(rows, page, pageSize));
    }

    private static async Task<IResult> GetRequestAsync(string id, IWipStore<MaterialIssueRequest> requests, ICurrentUserAccessor user, CancellationToken ct) =>
        await ScopedAsync(requests, id, user, ct) is { } r ? Results.Ok(r) : NotFound("Material issue request");

    /// <summary>The warehouse has issued the request: issued goes up and the reservation it used comes down.</summary>
    private static async Task<IResult> IssueRequestAsync(string id, IWipStore<MaterialIssueRequest> requests, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct,
        IssueMaterialRequestBody? request = null)
    {
        var mir = await ScopedAsync(requests, id, user, ct);
        if (mir is null) return NotFound("Material issue request");
        if (mir.RequestStatus != "Sent") return Conflict($"{mir.RequestNo} is already {mir.RequestStatus}.");
        foreach (var m in mir.Lines)
        {
            var line = await bom.GetScopedAsync(m.BomLineId, Client(user), ct);
            if (line is null) continue;
            var fromReserved = Math.Min(line.Reserved, m.Quantity);
            line.Reserved = R2(line.Reserved - fromReserved);
            line.OnHand = R2(Math.Max(0, line.OnHand - (m.Quantity - fromReserved)));
            line.Issued = R2(line.Issued + m.Quantity);
            var picked = request?.Lines?.FirstOrDefault(x => x.BomLineId == m.BomLineId && Clean(x.BatchNo) is not null);
            if (picked is not null) m.BatchNo = Clean(picked.BatchNo);
            line.IssuedBatches.Add(new IssuedBatch { BatchNo = m.BatchNo, Quantity = m.Quantity, RequestNo = mir.RequestNo, IssuedAt = DateTime.UtcNow });
            await bom.UpdateAsync(line.Id, Touch(line, user), ct);
        }

        mir.RequestStatus = "Issued";
        await requests.UpdateAsync(mir.Id, Touch(mir, user), ct);
        return Results.Ok(mir);
    }

    private static async Task<IResult> CancelRequestAsync(string id, IWipStore<MaterialIssueRequest> requests, IWipStore<JobBomLine> bom, ICurrentUserAccessor user, CancellationToken ct)
    {
        var mir = await ScopedAsync(requests, id, user, ct);
        if (mir is null) return NotFound("Material issue request");
        if (mir.RequestStatus != "Sent") return Conflict($"{mir.RequestNo} is already {mir.RequestStatus}.");
        mir.RequestStatus = "Cancelled";
        await requests.UpdateAsync(mir.Id, Touch(mir, user), ct);
        foreach (var m in mir.Lines)
        {
            if (await bom.GetScopedAsync(m.BomLineId, Client(user), ct) is { } line && line.IssueRequestNo == mir.RequestNo)
            {
                line.IssueRequestNo = null;
                await bom.UpdateAsync(line.Id, Touch(line, user), ct);
            }
        }

        return Results.Ok(mir);
    }
}
