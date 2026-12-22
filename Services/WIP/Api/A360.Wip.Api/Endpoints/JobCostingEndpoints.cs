using System.Globalization;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record SaveJobCostRequest(string? Period, double? PercentComplete, double? CompletedQuantity, double? QualityAllowance, double? Committed,
    string? OverheadBasis, double? OverheadStandardRate, double? OverheadActualRate, string? OverheadPool, string? Currency);

public sealed record SaveCostLineRequest(string? Element, string? Reference, string? Description, string? UomOrRole, string? Stage, double? PerUnit, double? StandardPrice,
    double? ActualQuantity, double? ActualPrice);

public sealed record SaveCostLossRequest(string? Kind, string? Reference, string? Stage, double? Quantity, double? Cost, string? Reason);

/// <summary>
/// WIP / Operations › Job Costing (/api/job-costing): estimated vs actual cost of each job order by element (Material,
/// Labour, Machine, Overhead, Rework &amp; Scrap) and by process stage; EAC, variance (price vs usage / efficiency),
/// cost per unit, cost of poor quality, cost trend. Recalculate rebuilds the automatic lines from posted Material
/// Consumption, resource allocations (labour / machine hours) and scrap NCRs, keeping manual lines; Lock freezes the
/// actuals and Post to ERP books a locked job cost. Standards are per unit of the job's output: estimate = standard ×
/// planned qty, standard for work done = standard × equivalent units (planned qty × % complete).
/// </summary>
public static class JobCostingEndpoints
{
    public const string Root = "/api/job-costing";
    public static readonly string[] Elements = ["Material", "Labour", "Machine", "Overhead", "Rework & Scrap"];
    public static readonly string[] LineElements = ["Material", "Labour", "Machine"];
    public static readonly string[] CostStatuses = ["Open", "Locked", "Posted"];
    public static readonly string[] Bands = ["Under", "On budget", "Over"];
    public static readonly string[] OverheadBases = ["Labour hours", "Machine hours"];
    public static readonly string[] LossKinds = ["Rework", "Scrap"];
    public const double BandPercent = 5;

    public static IEndpointRouteBuilder MapJobCostingEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup(Root).WithTags("JobCosting");
        g.MapGet("", ListAsync).WithName("GetJobCosts");
        g.MapGet("/summary", SummaryAsync).WithName("GetJobCostSummary");
        g.MapGet("/form-options", FormOptionsAsync).WithName("GetJobCostFormOptions");
        g.MapGet("/export", ExportAsync).WithName("ExportJobCosts");
        g.MapPost("/recalculate", RecalculateAllAsync).WithName("RecalculateJobCosts");

        g.MapGet("/{jobId}", GetAsync).WithName("GetJobCost");
        g.MapPost("/{jobId}", CreateAsync).WithName("CreateJobCost");
        g.MapPut("/{jobId}", UpdateAsync).WithName("UpdateJobCost");
        g.MapDelete("/{jobId}", DeleteAsync).WithName("DeleteJobCost");
        g.MapPost("/{jobId}/recalculate", RecalculateAsync).WithName("RecalculateJobCost");
        g.MapPost("/{jobId}/lock", LockAsync).WithName("LockJobCost");
        g.MapPost("/{jobId}/unlock", UnlockAsync).WithName("UnlockJobCost");
        g.MapPost("/{jobId}/post-erp", PostErpAsync).WithName("PostJobCostToErp");

        g.MapPost("/{jobId}/lines", AddLineAsync).WithName("AddJobCostLine");
        g.MapPut("/{jobId}/lines/{lineId}", UpdateLineAsync).WithName("UpdateJobCostLine");
        g.MapDelete("/{jobId}/lines/{lineId}", DeleteLineAsync).WithName("DeleteJobCostLine");
        g.MapPost("/{jobId}/losses", AddLossAsync).WithName("AddJobCostLoss");
        g.MapPut("/{jobId}/losses/{lossId}", UpdateLossAsync).WithName("UpdateJobCostLoss");
        g.MapDelete("/{jobId}/losses/{lossId}", DeleteLossAsync).WithName("DeleteJobCostLoss");
        return routes;
    }

    // ------------------------------------------------------------------ calculation

    /// <summary>Cost figures of a line or element.</summary>
    public sealed record Calc(double Budget, double Std, double Actual, double Price, double Usage, double Remaining, double StdQty)
    {
        public static Calc Sum(IEnumerable<Calc> list)
        {
            var l = list.ToList();
            return new(l.Sum(x => x.Budget), l.Sum(x => x.Std), l.Sum(x => x.Actual), l.Sum(x => x.Price), l.Sum(x => x.Usage), l.Sum(x => x.Remaining), l.Sum(x => x.StdQty));
        }

        public object View() => new { budget = R2(Budget), standard = R2(Std), actual = R2(Actual), priceVariance = R2(Price), usageVariance = R2(Usage), remaining = R2(Remaining), standardQuantity = Math.Round(StdQty, 4) };
    }

    private static Calc LineCalc(JobCostLine l, double planned, double eq, bool done)
    {
        var material = l.Element == "Material";
        var stdQty = l.PerUnit * eq;
        double remQty = 0;
        if (!done)
        {
            if (material) remQty = Math.Max(0, l.PerUnit * planned - l.ActualQuantity);
            else
            {
                var eff = stdQty > 0 && l.ActualQuantity > 0 ? Math.Clamp(l.ActualQuantity / stdQty, 0.8, 1.5) : 1;
                remQty = l.PerUnit * (planned - eq) * eff;
            }
        }

        return new Calc(l.PerUnit * planned * l.StandardPrice, stdQty * l.StandardPrice, l.ActualQuantity * l.ActualPrice, (l.ActualPrice - l.StandardPrice) * l.ActualQuantity,
            (l.ActualQuantity - stdQty) * l.StandardPrice, remQty * (l.ActualQuantity > 0 ? l.ActualPrice : l.StandardPrice), stdQty);
    }

    public sealed class JobCalc
    {
        public required JobCostSheet Sheet { get; init; }
        public required JobOrder Job { get; init; }
        public double Planned { get; init; }
        public double PercentComplete { get; init; }
        public double Equivalent { get; init; }
        public Calc Total { get; init; } = null!;
        public double Eac { get; init; }
        public double Variance { get; init; }
        public double VariancePercent { get; init; }
        public string Band { get; init; } = "On budget";
        public double? CostPerUnit { get; init; }
        public double StandardCostPerUnit { get; init; }
        public double CostOfPoorQuality { get; init; }
        public required Dictionary<string, Calc> ElementCalcs { get; init; }
        public required List<(JobCostLine Line, Calc Calc)> Lines { get; init; }
        public required List<(string Stage, double Std, double Actual)> Stages { get; init; }
        public double OverheadBaseHours { get; init; }
        public double OverheadStandardBaseHours { get; init; }
    }

    public static JobCalc Compute(JobCostSheet c, JobOrder job)
    {
        var planned = job.PlannedQuantity is { } q && q > 0 ? q : 1;
        var pct = Math.Clamp(c.PercentComplete ?? job.ProgressPercentage, 0, 100);
        var eq = planned * pct / 100;
        var done = pct >= 100;
        var lines = c.Lines.Select(l => (Line: l, Calc: LineCalc(l, planned, eq, done))).ToList();
        List<(JobCostLine Line, Calc Calc)> Of(string el) => lines.Where(x => x.Line.Element == el).ToList();

        var oh = c.Overhead;
        var basis = Of(oh.Basis == "Labour hours" ? "Labour" : "Machine");
        var stdBasePerUnit = basis.Sum(b => b.Line.PerUnit);
        var baseHours = basis.Sum(b => b.Line.ActualQuantity);
        var remBase = basis.Sum(b => b.Calc.Remaining > 0 ? b.Calc.Remaining / (b.Line.ActualQuantity > 0 ? b.Line.ActualPrice : b.Line.StandardPrice is > 0 and var p ? p : 1) : 0);
        var ohCalc = new Calc(stdBasePerUnit * planned * oh.StandardRate, stdBasePerUnit * eq * oh.StandardRate, baseHours * oh.ActualRate,
            (oh.ActualRate - oh.StandardRate) * baseHours, (baseHours - stdBasePerUnit * eq) * oh.StandardRate, remBase * oh.ActualRate, stdBasePerUnit * eq);

        var lossCost = c.Losses.Sum(x => x.Cost);
        var allowStd = c.QualityAllowance * pct / 100;
        var qCalc = new Calc(c.QualityAllowance, allowStd, lossCost, 0, lossCost - allowStd, done ? 0 : c.QualityAllowance - allowStd, 0);

        var parts = new Dictionary<string, Calc>
        {
            ["Material"] = Calc.Sum(Of("Material").Select(x => x.Calc)),
            ["Labour"] = Calc.Sum(Of("Labour").Select(x => x.Calc)),
            ["Machine"] = Calc.Sum(Of("Machine").Select(x => x.Calc)),
            ["Overhead"] = ohCalc,
            ["Rework & Scrap"] = qCalc
        };
        var all = Calc.Sum(parts.Values);
        var eac = all.Actual + all.Remaining;
        var variance = eac - all.Budget;
        var variancePct = all.Budget != 0 ? variance / all.Budget * 100 : 0;

        var stages = new Dictionary<string, (double Std, double Actual)>(StringComparer.OrdinalIgnoreCase);
        void Add(string? stage, double std, double actual)
        {
            var key = Clean(stage) ?? "Unassigned";
            var s = stages.GetValueOrDefault(key);
            stages[key] = (s.Std + std, s.Actual + actual);
        }

        foreach (var (l, k) in lines) Add(l.Stage, k.Std, k.Actual);
        var baseStd = basis.Sum(b => b.Calc.StdQty);
        foreach (var (l, k) in basis) Add(l.Stage, baseStd > 0 ? ohCalc.Std * k.StdQty / baseStd : 0, baseHours > 0 ? ohCalc.Actual * l.ActualQuantity / baseHours : 0);
        foreach (var x in c.Losses) Add(x.Stage, 0, x.Cost);
        if (allowStd > 0) Add("Quality allowance (all stages)", allowStd, 0);

        return new JobCalc
        {
            Sheet = c, Job = job, Planned = planned, PercentComplete = pct, Equivalent = eq, Total = all, Eac = eac, Variance = variance, VariancePercent = variancePct,
            Band = variancePct > BandPercent ? "Over" : variancePct < -BandPercent ? "Under" : "On budget", CostPerUnit = eq > 0 ? all.Actual / eq : null,
            StandardCostPerUnit = all.Budget / planned, CostOfPoorQuality = lossCost, ElementCalcs = parts, Lines = lines,
            Stages = stages.Select(s => (s.Key, s.Value.Std, s.Value.Actual)).ToList(), OverheadBaseHours = baseHours, OverheadStandardBaseHours = stdBasePerUnit * eq
        };
    }

    private static object Row(JobCalc x) => new
    {
        jobOrderId = x.Job.Id,
        jobOrderNo = x.Job.JobOrderNo,
        jobName = x.Job.JobName,
        templateCode = x.Job.TemplateCode,
        templateName = x.Job.TemplateName,
        product = x.Job.ProductName ?? x.Job.ProductCode,
        workCenterId = x.Job.WorkCenterId,
        jobStatus = JobOrderStatuses.Normalize(x.Job.Status) ?? x.Job.Status,
        externalRef = x.Job.ExternalOrderNo,
        plannedQuantity = x.Planned,
        completedQuantity = x.Sheet.CompletedQuantity ?? x.Job.GoodQuantity,
        uom = x.Job.Uom,
        percentComplete = Math.Round(x.PercentComplete, 1),
        equivalentUnits = Math.Round(x.Equivalent, 2),
        estimated = R2(x.Total.Budget),
        standardForWorkDone = R2(x.Total.Std),
        actualToDate = R2(x.Total.Actual),
        committed = R2(x.Sheet.Committed),
        remaining = R2(x.Total.Remaining),
        eac = R2(x.Eac),
        variance = R2(x.Variance),
        variancePercent = Math.Round(x.VariancePercent, 1),
        band = x.Band,
        costPerUnit = x.CostPerUnit is { } cpu ? R2(cpu) : (double?)null,
        standardCostPerUnit = R2(x.StandardCostPerUnit),
        costOfPoorQuality = R2(x.CostOfPoorQuality),
        period = x.Sheet.Period,
        status = x.Sheet.CostStatus,
        lastCalculatedAt = x.Sheet.LastCalculatedAt,
        erpDocument = x.Sheet.ErpDocument,
        currency = x.Sheet.Currency,
        actions = x.Sheet.CostStatus switch
        {
            "Open" => new[] { "Breakdown", "Recalculate", "Lock" },
            "Locked" => ["Breakdown", "Unlock", "Post to ERP"],
            _ => ["Breakdown"]
        }
    };

    private static object Detail(JobCalc x, IReadOnlyList<object> trend)
    {
        object LineView(JobCostLine l, Calc k) => new
        {
            lineId = l.LineId, element = l.Element, reference = l.Reference, description = l.Description, uomOrRole = l.UomOrRole, stage = l.Stage, perUnit = l.PerUnit,
            standardPrice = l.StandardPrice, actualQuantity = l.ActualQuantity, actualPrice = l.ActualPrice, source = l.LineSource, cost = R2(k.Actual),
            standard = R2(k.Std), variance = R2(k.Actual - k.Std), priceVariance = R2(k.Price), usageVariance = R2(k.Usage), remaining = R2(k.Remaining),
            standardQuantity = Math.Round(k.StdQty, 4)
        };

        return new
        {
            job = Row(x),
            elements = Elements.Select(el =>
            {
                var k = x.ElementCalcs[el];
                return new { element = el, estimate = R2(k.Budget), standard = R2(k.Std), actual = R2(k.Actual), variance = R2(k.Actual - k.Std), eac = R2(k.Actual + k.Remaining), priceVariance = R2(k.Price), usageVariance = R2(k.Usage) };
            }),
            stages = x.Stages.Select(s => new
            {
                stage = s.Stage, standard = R2(s.Std), actual = R2(s.Actual), variance = R2(s.Actual - s.Std),
                shareOfActual = x.Total.Actual > 0 ? Math.Round(s.Actual / x.Total.Actual * 100, 1) : 0
            }),
            overhead = new
            {
                x.Sheet.Overhead.Basis, x.Sheet.Overhead.Pool, standardRate = x.Sheet.Overhead.StandardRate, actualRate = x.Sheet.Overhead.ActualRate,
                baseHours = Math.Round(x.OverheadBaseHours, 2), standardBaseHours = Math.Round(x.OverheadStandardBaseHours, 2), calc = x.ElementCalcs["Overhead"].View()
            },
            materials = x.Lines.Where(l => l.Line.Element == "Material").Select(l => LineView(l.Line, l.Calc)),
            labour = x.Lines.Where(l => l.Line.Element == "Labour").Select(l => LineView(l.Line, l.Calc)),
            machines = x.Lines.Where(l => l.Line.Element == "Machine").Select(l => LineView(l.Line, l.Calc)),
            losses = x.Sheet.Losses.Select(l => new { lossId = l.LossId, l.Kind, l.Reference, l.Stage, l.Quantity, cost = R2(l.Cost), l.Reason, source = l.LineSource }),
            qualityAllowance = R2(x.Sheet.QualityAllowance),
            variance = new
            {
                price = R2(Calc.Sum(x.ElementCalcs.Values).Price),
                usage = R2(Calc.Sum(x.ElementCalcs.Values).Usage),
                byElement = Elements.Select(el => new { element = el, price = R2(x.ElementCalcs[el].Price), usage = R2(x.ElementCalcs[el].Usage) })
            },
            trend
        };
    }

    // ------------------------------------------------------------------ loading

    private static async Task<List<JobCalc>> CalcsAsync(IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var rows = await AllAsync(sheets, user, ct);
        var jobRows = (await jobs.FindAsync(jobs.Scope(Client(user)) & jobs.Filter.In(x => x.Id, rows.Select(r => r.JobOrderId)), cancellationToken: ct)).ToDictionary(j => j.Id);
        return rows.Where(r => jobRows.ContainsKey(r.JobOrderId)).Select(r => Compute(r, jobRows[r.JobOrderId])).ToList();
    }

    private static async Task<(JobCostSheet? Sheet, JobOrder? Job)> SheetAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var job = await JobAsync(jobs, jobId, Client(user), ct);
        if (job is null) return (null, null);
        var sheet = await sheets.FirstOrDefaultAsync(sheets.Scope(Client(user)) & sheets.Filter.Eq(x => x.JobOrderId, job.Id), cancellationToken: ct);
        return (sheet, job);
    }

    private static IEnumerable<JobCalc> Filter(IEnumerable<JobCalc> rows, string? status, string? band, string? workCenter, string? search) =>
        rows.Where(r => Clean(status) is null || Same(status, "All") || Same(r.Sheet.CostStatus, status))
            .Where(r => Clean(band) is null || Same(band, "All") || Same(r.Band, band))
            .Where(r => Clean(workCenter) is null || Same(r.Job.WorkCenterId, workCenter))
            .Where(r => Matches(search, r.Job.JobOrderNo, r.Job.JobName, r.Job.ProductName, r.Job.ProductCode, r.Job.TemplateName))
            .OrderBy(r => r.Job.JobOrderNo);

    private static object Kpis(IReadOnlyList<JobCalc> rows)
    {
        var est = rows.Sum(r => r.Total.Budget);
        var eac = rows.Sum(r => r.Eac);
        var withUnits = rows.Where(r => r.CostPerUnit is not null).ToList();
        return new
        {
            jobs = rows.Count,
            actualToDate = R2(rows.Sum(r => r.Total.Actual)),
            estimated = R2(est),
            eac = R2(eac),
            variance = R2(eac - est),
            variancePercent = est != 0 ? Math.Round((eac - est) / est * 100, 1) : 0,
            averageCostPerUnit = withUnits.Count > 0 ? R2(withUnits.Average(r => r.CostPerUnit!.Value)) : 0,
            averageStandardCostPerUnit = withUnits.Count > 0 ? R2(withUnits.Average(r => r.StandardCostPerUnit)) : 0,
            overBudget = rows.Count(r => r.Band == "Over"),
            costOfPoorQuality = R2(rows.Sum(r => r.CostOfPoorQuality)),
            rework = R2(rows.Sum(r => r.Sheet.Losses.Where(l => l.Kind == "Rework").Sum(l => l.Cost))),
            scrap = R2(rows.Sum(r => r.Sheet.Losses.Where(l => l.Kind == "Scrap").Sum(l => l.Cost))),
            committed = R2(rows.Sum(r => r.Sheet.Committed)),
            open = rows.Count(r => r.Sheet.CostStatus == "Open"),
            locked = rows.Count(r => r.Sheet.CostStatus == "Locked"),
            posted = rows.Count(r => r.Sheet.CostStatus == "Posted"),
            lastCalculatedAt = rows.Max(r => r.Sheet.LastCalculatedAt)
        };
    }

    // ------------------------------------------------------------------ views

    private static async Task<IResult> ListAsync(IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct, string? status = null,
        string? band = null, string? workCenter = null, string? search = null, int? page = null, int? pageSize = null)
    {
        var rows = Filter(await CalcsAsync(sheets, jobs, user, ct), status, band, workCenter, search).ToList();
        return Results.Ok(new { kpis = Kpis(rows), page = Page(rows.Select(Row).ToList(), page, pageSize) });
    }

    private static async Task<IResult> SummaryAsync(IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct, string? workCenter = null)
    {
        var rows = Filter(await CalcsAsync(sheets, jobs, user, ct), null, null, workCenter, null).ToList();
        return Results.Ok(new
        {
            kpis = Kpis(rows),
            byElement = Elements.Select(el => new
            {
                element = el,
                estimate = R2(rows.Sum(r => r.ElementCalcs[el].Budget)),
                actual = R2(rows.Sum(r => r.ElementCalcs[el].Actual)),
                eac = R2(rows.Sum(r => r.ElementCalcs[el].Actual + r.ElementCalcs[el].Remaining))
            }),
            byBand = Bands.ToDictionary(b => b, b => rows.Count(r => r.Band == b))
        });
    }

    private static async Task<IResult> FormOptionsAsync(IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, ICurrentUserAccessor user, CancellationToken ct)
    {
        var costed = (await AllAsync(sheets, user, ct)).Select(s => s.JobOrderId).ToHashSet();
        return Results.Ok(new
        {
            jobsWithoutCost = (await AllAsync(jobs, user, ct)).Where(j => !costed.Contains(j.Id) && JobOrderStatuses.Normalize(j.Status) != JobOrderStatuses.Cancelled)
                .OrderBy(j => j.JobOrderNo).Select(j => new { id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName }),
            workCenters = (await AllAsync(centers, user, ct)).OrderBy(w => w.WorkCenterCode).Select(w => new { id = w.Id, code = w.WorkCenterCode, name = w.WorkCenterName }),
            statuses = CostStatuses,
            bands = Bands,
            elements = Elements,
            lineElements = LineElements,
            overheadBases = OverheadBases,
            lossKinds = LossKinds,
            bandPercent = BandPercent
        });
    }

    private static async Task<IResult> GetAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IWipStore<MaterialConsumption> consumptions,
        IWipStore<ResourceAllocation> allocations, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null) return NotFound("Job order");
        if (sheet is null) return NotFound($"Job cost of {job.JobOrderNo}");
        var calc = Compute(sheet, job);
        return Results.Ok(Detail(calc, await TrendAsync(calc, consumptions, allocations, ct)));
    }

    /// <summary>Cumulative actual by day (posted consumption and booked hours, other lines at the last calculation) against the linear budget.</summary>
    private static async Task<List<object>> TrendAsync(JobCalc x, IWipStore<MaterialConsumption> consumptions, IWipStore<ResourceAllocation> allocations, CancellationToken ct)
    {
        var job = x.Job;
        var entries = new List<(DateTime Day, double Cost)>();
        foreach (var c in await consumptions.FindAsync(consumptions.Filter.Eq(m => m.JobId, job.Id) & consumptions.Filter.Ne(m => m.IsDeleted, true), cancellationToken: ct))
            if (Same(c.Status, MaterialConsumptionStatuses.Posted)) entries.Add(((c.ConsumedOn ?? c.CreatedAt ?? DateTime.UtcNow).Date, c.Lines.Sum(l => l.LineCost)));
        foreach (var a in await allocations.FindAsync(allocations.Filter.Eq(m => m.JobOrderId, job.Id) & allocations.Filter.Ne(m => m.IsDeleted, true), cancellationToken: ct))
            if (Hours(a) is { } h && h > 0) entries.Add(((a.ActualStart ?? a.PlannedStart).Date, h * (a.HourlyCost ?? 0)));

        var start = (job.ActualStartDate ?? job.PlannedStartDate ?? entries.Select(e => (DateTime?)e.Day).Min() ?? x.Sheet.CreatedAt ?? DateTime.UtcNow).Date;
        var plannedEnd = (job.PlannedEndDate ?? start.AddDays(1)).Date;
        var end = new[] { DateTime.UtcNow.Date, plannedEnd, entries.Select(e => e.Day).DefaultIfEmpty(start).Max() }.Max();
        if ((end - start).TotalDays > 120) start = end.AddDays(-120);
        var tracked = entries.Sum(e => e.Cost);
        var untracked = Math.Max(0, x.Total.Actual - tracked);
        var span = Math.Max(1, (plannedEnd - start).TotalDays + 1);
        var points = new List<object>();
        double running = 0;
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            running += entries.Where(e => e.Day == d).Sum(e => e.Cost);
            var isLast = d == end;
            points.Add(new
            {
                date = DateTime.SpecifyKind(d, DateTimeKind.Utc),
                actual = R2(running + (isLast ? untracked : 0)),
                budget = R2(x.Total.Budget * Math.Min(1, ((d - start).TotalDays + 1) / span))
            });
        }

        return points;
    }

    private static double? Hours(ResourceAllocation a) =>
        a.ProductiveHours ?? (a.ActualStart is { } s && a.ActualEnd is { } e && e > s ? (e - s).TotalHours : null);

    private static async Task<IResult> ExportAsync(IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct, string? status = null,
        string? band = null, string? workCenter = null, string? search = null)
    {
        var rows = Filter(await CalcsAsync(sheets, jobs, user, ct), status, band, workCenter, search).ToList();
        return WipEndpointHelpers.CsvFile("job-costing",
            "Job,Job Name,Product / Template,Qty Planned,Qty Done,Estimated,Actual to Date,Committed,Remaining,EAC,Variance,Variance %,Cost / Unit,% Complete,Band,Status,Period,ERP Document",
            rows.Select(r => new[]
            {
                Cell(r.Job.JobOrderNo), Cell(r.Job.JobName), Cell(r.Job.ProductName ?? r.Job.TemplateName), Cell(r.Planned), Cell(r.Sheet.CompletedQuantity ?? r.Job.GoodQuantity),
                Cell(R2(r.Total.Budget)), Cell(R2(r.Total.Actual)), Cell(R2(r.Sheet.Committed)), Cell(R2(r.Total.Remaining)), Cell(R2(r.Eac)), Cell(R2(r.Variance)),
                Cell(Math.Round(r.VariancePercent, 1)), Cell(r.CostPerUnit is { } c ? R2(c) : null), Cell(Math.Round(r.PercentComplete, 1)), Cell(r.Band),
                Cell(r.Sheet.CostStatus), Cell(r.Sheet.Period), Cell(r.Sheet.ErpDocument)
            }));
    }

    // ------------------------------------------------------------------ sheet

    private static async Task<IResult> CreateAsync(string jobId, SaveJobCostRequest? request, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs,
        IWipStore<MaterialConsumption> consumptions, IWipStore<ResourceAllocation> allocations, IWipStore<ResourceMaster> resources, IWipStore<NonConformance> ncrs,
        IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (existing, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null) return NotFound("Job order");
        if (existing is not null) return Conflict($"{job.JobOrderNo} already has a job cost.");

        var sheet = NewSheet(job, user);
        if (request is not null && Apply(sheet, request) is { } error) return error;
        await RebuildAsync(sheet, job, consumptions, allocations, resources, ncrs, user, ct);
        await sheets.CreateAsync(sheet, ct);
        await log.LogAsync("JobCostSheet", sheet.Id, job.JobOrderNo, EventAction.Created, ct);
        var calc = Compute(sheet, job);
        return Results.Created($"{Root}/{job.Id}", Detail(calc, await TrendAsync(calc, consumptions, allocations, ct)));
    }

    private static JobCostSheet NewSheet(JobOrder job, ICurrentUserAccessor user)
    {
        var sheet = Stamp(new JobCostSheet
        {
            JobOrderId = job.Id, JobOrderNo = job.JobOrderNo,
            Period = (job.PlannedStartDate ?? DateTime.UtcNow).ToString("MMM yyyy", CultureInfo.InvariantCulture),
            Overhead = new JobOverheadRule { Basis = "Labour hours" }
        }, user);
        sheet.ClientId = job.ClientId;
        sheet.TenantId = job.TenantId;
        return sheet;
    }

    private static async Task<IResult> UpdateAsync(string jobId, SaveJobCostRequest request, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs,
        IWipStore<MaterialConsumption> consumptions, IWipStore<ResourceAllocation> allocations, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null || sheet is null) return NotFound("Job cost");
        if (sheet.CostStatus != "Open") return Conflict($"The job cost of {job.JobOrderNo} is {sheet.CostStatus}; unlock it first.");
        if (Apply(sheet, request) is { } error) return error;
        await sheets.UpdateAsync(sheet.Id, Touch(sheet, user), ct);
        var calc = Compute(sheet, job);
        return Results.Ok(Detail(calc, await TrendAsync(calc, consumptions, allocations, ct)));
    }

    private static IResult? Apply(JobCostSheet s, SaveJobCostRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        if (r.PercentComplete is < 0 or > 100) errors["PercentComplete"] = ["% complete must be between 0 and 100."];
        foreach (var (name, value) in new[] { ("CompletedQuantity", r.CompletedQuantity), ("QualityAllowance", r.QualityAllowance), ("Committed", r.Committed),
                     ("OverheadStandardRate", r.OverheadStandardRate), ("OverheadActualRate", r.OverheadActualRate) })
            if (value is < 0) errors[name] = [$"{name} cannot be negative."];
        var basis = Clean(r.OverheadBasis) is { } b ? OneOf(OverheadBases, b) : s.Overhead.Basis;
        if (basis is null) errors["OverheadBasis"] = ["Overhead basis must be Labour hours or Machine hours."];
        if (errors.Count > 0) return Invalid(errors);

        s.Period = Clean(r.Period) ?? s.Period;
        s.PercentComplete = r.PercentComplete ?? s.PercentComplete;
        s.CompletedQuantity = r.CompletedQuantity ?? s.CompletedQuantity;
        s.QualityAllowance = r.QualityAllowance ?? s.QualityAllowance;
        s.Committed = r.Committed ?? s.Committed;
        s.Currency = Clean(r.Currency)?.ToUpperInvariant() ?? s.Currency;
        s.Overhead.Basis = basis!;
        s.Overhead.StandardRate = r.OverheadStandardRate ?? s.Overhead.StandardRate;
        s.Overhead.ActualRate = r.OverheadActualRate ?? r.OverheadStandardRate ?? s.Overhead.ActualRate;
        s.Overhead.Pool = Clean(r.OverheadPool) ?? s.Overhead.Pool;
        return null;
    }

    private static async Task<IResult> DeleteAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null || sheet is null) return NotFound("Job cost");
        if (sheet.CostStatus == "Posted") return Conflict($"The job cost of {job.JobOrderNo} is posted to ERP ({sheet.ErpDocument}); it is kept.");
        await SoftDeleteAsync(sheets, sheet, user, ct);
        await log.LogAsync("JobCostSheet", sheet.Id, job.JobOrderNo, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ------------------------------------------------------------------ recalculation

    /// <summary>Replaces the automatic lines with figures from posted consumption, resource allocations and scrap NCRs.</summary>
    private static async Task RebuildAsync(JobCostSheet sheet, JobOrder job, IWipStore<MaterialConsumption> consumptions, IWipStore<ResourceAllocation> allocations,
        IWipStore<ResourceMaster> resources, IWipStore<NonConformance> ncrs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var planned = job.PlannedQuantity is { } q && q > 0 ? q : 1;
        var manual = sheet.Lines.Where(l => l.LineSource != "Auto").ToList();
        var lines = new List<JobCostLine>();

        // Material: standards from the job's BOM, actuals from posted Material Consumption.
        var posted = (await consumptions.FindAsync(consumptions.Filter.Eq(m => m.JobId, job.Id) & consumptions.Filter.Ne(m => m.IsDeleted, true), cancellationToken: ct))
            .Where(c => Same(c.Status, MaterialConsumptionStatuses.Posted)).ToList();
        var used = posted.SelectMany(c => c.Lines.Select(l => (Record: c, Line: l)))
            .GroupBy(x => Clean(x.Line.MaterialCode) ?? x.Line.MaterialName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var m in job.Materials)
        {
            var code = Clean(m.MaterialCode) ?? m.MaterialName;
            if (manual.Any(l => l.Element == "Material" && Same(l.Reference, code))) continue;
            var actual = used.GetValueOrDefault(code) ?? [];
            used.Remove(code);
            var qty = actual.Sum(a => a.Line.Quantity);
            var cost = actual.Sum(a => a.Line.LineCost);
            lines.Add(new JobCostLine
            {
                Element = "Material", Reference = code, Description = m.MaterialName, UomOrRole = m.Unit, Stage = actual.Select(a => a.Record.StageName).FirstOrDefault(s => s is not null),
                PerUnit = m.Quantity, StandardPrice = m.UnitCost ?? (qty > 0 ? cost / qty : 0), ActualQuantity = R2(qty), ActualPrice = qty > 0 ? Math.Round(cost / qty, 4) : 0,
                LineSource = "Auto"
            });
        }

        foreach (var (code, actual) in used.Where(u => !manual.Any(l => l.Element == "Material" && Same(l.Reference, u.Key))))
        {
            var qty = actual.Sum(a => a.Line.Quantity);
            var cost = actual.Sum(a => a.Line.LineCost);
            lines.Add(new JobCostLine
            {
                Element = "Material", Reference = code, Description = actual[0].Line.MaterialName, UomOrRole = actual[0].Line.Uom, Stage = actual[0].Record.StageName,
                PerUnit = 0, StandardPrice = qty > 0 ? cost / qty : 0, ActualQuantity = R2(qty), ActualPrice = qty > 0 ? Math.Round(cost / qty, 4) : 0, LineSource = "Auto"
            });
        }

        // Labour and machine: standards from the job's resources, actual hours × rate from the allocations.
        var resourceRows = (await AllAsync(resources, user, ct)).ToDictionary(r => r.Id);
        var booked = (await allocations.FindAsync(allocations.Filter.Eq(a => a.JobOrderId, job.Id) & allocations.Filter.Ne(a => a.IsDeleted, true), cancellationToken: ct))
            .GroupBy(a => a.ResourceMasterId).ToDictionary(g => g.Key, g => g.ToList());
        string ElementOf(string? resourceId, string? kind) =>
            (resourceId is not null && resourceRows.TryGetValue(resourceId, out var r) ? r.ResourceType : kind) == ResourceTypes.Person ? "Labour" : "Machine";

        var resourceIds = job.Resources.Select(r => r.ResourceMasterId).OfType<string>().Concat(booked.Keys).Distinct().ToList();
        foreach (var id in resourceIds)
        {
            var standard = job.Resources.FirstOrDefault(r => r.ResourceMasterId == id);
            var master = resourceRows.GetValueOrDefault(id);
            var element = ElementOf(id, booked.GetValueOrDefault(id)?.FirstOrDefault()?.ResourceKind);
            var reference = master?.ResourceId ?? id;
            if (manual.Any(l => l.Element == element && Same(l.Reference, reference))) continue;
            var rows = booked.GetValueOrDefault(id) ?? [];
            var hours = rows.Sum(a => Hours(a) ?? 0);
            var cost = rows.Sum(a => (Hours(a) ?? 0) * (a.HourlyCost ?? master?.CostPerHour ?? 0));
            var stdRate = master?.CostPerHour ?? (hours > 0 ? cost / hours : 0);
            lines.Add(new JobCostLine
            {
                Element = element, Reference = reference, Description = master?.ResourceName ?? standard?.ResourceName ?? rows.FirstOrDefault()?.ResourceName,
                UomOrRole = master?.RoleSkill ?? standard?.ResourceType, Stage = rows.Select(a => a.StageNo).FirstOrDefault(s => s is not null) is { } st ? $"Stage {st}" : null,
                PerUnit = standard?.EstimatedHours is { } est ? est * Math.Max(1, standard.Quantity) / planned : 0, StandardPrice = stdRate, ActualQuantity = R2(hours),
                ActualPrice = hours > 0 ? Math.Round(cost / hours, 4) : 0, LineSource = "Auto"
            });
        }

        // Scrap NCRs at the standard material cost of a unit.
        var materialPerUnit = lines.Concat(manual).Where(l => l.Element == "Material").Sum(l => l.PerUnit * l.StandardPrice);
        var losses = sheet.Losses.Where(l => l.LineSource != "Auto").ToList();
        foreach (var n in (await AllAsync(ncrs, user, ct)).Where(n => Same(n.JobOrderNo, job.JobOrderNo) && n.Disposition == "Scrap"))
        {
            losses.Add(new JobCostLoss
            {
                Kind = "Scrap", Reference = n.WipItemNo ?? n.NcrNo, Stage = n.GateCode, Quantity = n.Quantity, Cost = R2(n.Quantity * materialPerUnit),
                Reason = $"{n.NcrNo} {n.DefectCode}", LineSource = "Auto"
            });
        }

        sheet.Lines = [.. lines, .. manual];
        sheet.Losses = losses;
        sheet.CompletedQuantity ??= job.GoodQuantity > 0 ? job.GoodQuantity : null;
        sheet.LastCalculatedAt = DateTime.UtcNow;
    }

    private static async Task<IResult> RecalculateAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IWipStore<MaterialConsumption> consumptions,
        IWipStore<ResourceAllocation> allocations, IWipStore<ResourceMaster> resources, IWipStore<NonConformance> ncrs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null || sheet is null) return NotFound("Job cost");
        if (sheet.CostStatus != "Open") return Conflict($"The job cost of {job.JobOrderNo} is {sheet.CostStatus}; its actuals are frozen.");
        await RebuildAsync(sheet, job, consumptions, allocations, resources, ncrs, user, ct);
        await sheets.UpdateAsync(sheet.Id, Touch(sheet, user), ct);
        var calc = Compute(sheet, job);
        return Results.Ok(Detail(calc, await TrendAsync(calc, consumptions, allocations, ct)));
    }

    /// <summary>Recalculates every open job cost and opens one for each started job that has none. Locked / posted ones are skipped.</summary>
    private static async Task<IResult> RecalculateAllAsync(IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IWipStore<MaterialConsumption> consumptions,
        IWipStore<ResourceAllocation> allocations, IWipStore<ResourceMaster> resources, IWipStore<NonConformance> ncrs, ICurrentUserAccessor user, CancellationToken ct)
    {
        var existing = await AllAsync(sheets, user, ct);
        var jobRows = (await AllAsync(jobs, user, ct)).ToDictionary(j => j.Id);
        int updated = 0, created = 0, skipped = 0;
        foreach (var sheet in existing)
        {
            if (sheet.CostStatus != "Open" || !jobRows.TryGetValue(sheet.JobOrderId, out var job)) { skipped++; continue; }
            await RebuildAsync(sheet, job, consumptions, allocations, resources, ncrs, user, ct);
            await sheets.UpdateAsync(sheet.Id, Touch(sheet, user), ct);
            updated++;
        }

        var costed = existing.Select(s => s.JobOrderId).ToHashSet();
        foreach (var job in jobRows.Values.Where(j => !costed.Contains(j.Id)
                     && JobOrderStatuses.Normalize(j.Status) is JobOrderStatuses.InProgress or JobOrderStatuses.OnHold or JobOrderStatuses.Completed))
        {
            var sheet = NewSheet(job, user);
            await RebuildAsync(sheet, job, consumptions, allocations, resources, ncrs, user, ct);
            await sheets.CreateAsync(sheet, ct);
            created++;
        }

        return Results.Ok(new
        {
            recalculated = updated, created, skipped, at = DateTime.UtcNow,
            message = $"Recalculated {updated} open job(s){(created > 0 ? $" and opened {created} new job cost(s)" : "")} from Material Consumption, labour bookings and machine run hours. Locked / posted jobs were skipped."
        });
    }

    // ------------------------------------------------------------------ lock / post

    private static async Task<IResult> LockAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct) =>
        await SetStatusAsync(jobId, "Open", "Locked", sheets, jobs, log, user, ct);

    private static async Task<IResult> UnlockAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct) =>
        await SetStatusAsync(jobId, "Locked", "Open", sheets, jobs, log, user, ct);

    private static async Task<IResult> SetStatusAsync(string jobId, string from, string to, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IEventLogger log,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null || sheet is null) return NotFound("Job cost");
        if (sheet.CostStatus != from) return Conflict($"The job cost of {job.JobOrderNo} is {sheet.CostStatus}.");
        sheet.CostStatus = to;
        await sheets.UpdateAsync(sheet.Id, Touch(sheet, user), ct);
        await log.LogDetailedAsync("JobCostSheet", sheet.Id, job.JobOrderNo, EventAction.Updated, to, ct);
        var calc = Compute(sheet, job);
        return Results.Ok(new
        {
            job = Row(calc),
            message = to == "Locked" ? $"{job.JobOrderNo} job cost locked and closed – actuals are frozen at {R2(calc.Total.Actual)} {sheet.Currency}." : $"{job.JobOrderNo} job cost reopened."
        });
    }

    private static async Task<IResult> PostErpAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null || sheet is null) return NotFound("Job cost");
        if (sheet.CostStatus != "Locked") return Conflict($"Lock / close the job cost of {job.JobOrderNo} before posting to ERP.");
        sheet.ErpDocument = await sheets.NextNumberAsync(Client(user), "erp_document", $"ERP-JV-{DateTime.UtcNow:yy}-", 5, ct);
        (sheet.CostStatus, sheet.PostedAt) = ("Posted", DateTime.UtcNow);
        await sheets.UpdateAsync(sheet.Id, Touch(sheet, user), ct);
        await log.LogDetailedAsync("JobCostSheet", sheet.Id, job.JobOrderNo, EventAction.Updated, $"Posted {sheet.ErpDocument}", ct);
        var calc = Compute(sheet, job);
        return Results.Ok(new
        {
            job = Row(calc),
            erpDocument = sheet.ErpDocument,
            message = $"{job.JobOrderNo} posted to ERP as {sheet.ErpDocument} – {R2(calc.Total.Actual)} {sheet.Currency} WIP cost (variance {R2(calc.Variance):+0.##;-0.##;0})."
        });
    }

    // ------------------------------------------------------------------ manual lines

    private static async Task<IResult> EditAsync(string jobId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct,
        Func<JobCostSheet, IResult?> change, int status = 200)
    {
        var (sheet, job) = await SheetAsync(jobId, sheets, jobs, user, ct);
        if (job is null || sheet is null) return NotFound("Job cost");
        if (sheet.CostStatus != "Open") return Conflict($"The job cost of {job.JobOrderNo} is {sheet.CostStatus}; unlock it first.");
        if (change(sheet) is { } error) return error;
        await sheets.UpdateAsync(sheet.Id, Touch(sheet, user), ct);
        var body = Detail(Compute(sheet, job), []);
        return status == 201 ? Results.Created($"{Root}/{job.Id}", body) : Results.Ok(body);
    }

    private static IResult? ApplyLine(JobCostLine l, SaveCostLineRequest r)
    {
        var element = OneOf(LineElements, r.Element ?? l.Element);
        var errors = new Dictionary<string, string[]>();
        if (element is null) errors["Element"] = ["Element must be Material, Labour or Machine."];
        if (Clean(r.Reference) is null) errors["Reference"] = ["Item / operator / asset is required."];
        foreach (var (name, value) in new[] { ("PerUnit", r.PerUnit), ("StandardPrice", r.StandardPrice), ("ActualQuantity", r.ActualQuantity), ("ActualPrice", r.ActualPrice) })
            if (value is < 0) errors[name] = [$"{name} cannot be negative."];
        if (errors.Count > 0) return Invalid(errors);
        (l.Element, l.Reference, l.Description, l.UomOrRole, l.Stage) = (element!, Clean(r.Reference)!, Clean(r.Description), Clean(r.UomOrRole), Clean(r.Stage));
        (l.PerUnit, l.StandardPrice, l.ActualQuantity, l.ActualPrice) = (r.PerUnit ?? 0, r.StandardPrice ?? 0, r.ActualQuantity ?? 0, r.ActualPrice ?? r.StandardPrice ?? 0);
        l.LineSource = "Manual";
        return null;
    }

    private static Task<IResult> AddLineAsync(string jobId, SaveCostLineRequest request, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user,
        CancellationToken ct) =>
        EditAsync(jobId, sheets, jobs, user, ct, s =>
        {
            var line = new JobCostLine();
            if (ApplyLine(line, request) is { } error) return error;
            s.Lines.Add(line);
            return null;
        }, 201);

    private static Task<IResult> UpdateLineAsync(string jobId, string lineId, SaveCostLineRequest request, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs,
        ICurrentUserAccessor user, CancellationToken ct) =>
        EditAsync(jobId, sheets, jobs, user, ct, s => s.Lines.FirstOrDefault(l => l.LineId == lineId) is { } line ? ApplyLine(line, request) : NotFound("Cost line"));

    private static Task<IResult> DeleteLineAsync(string jobId, string lineId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct) =>
        EditAsync(jobId, sheets, jobs, user, ct, s => s.Lines.RemoveAll(l => l.LineId == lineId) > 0 ? null : NotFound("Cost line"));

    private static IResult? ApplyLoss(JobCostLoss l, SaveCostLossRequest r)
    {
        var kind = OneOf(LossKinds, r.Kind ?? l.Kind);
        if (kind is null) return Invalid("Kind", "Kind must be Rework or Scrap.");
        if (r.Cost is not >= 0 || r.Quantity is < 0) return Invalid("Cost", "Give the cost (and quantity) of the loss.");
        (l.Kind, l.Reference, l.Stage, l.Quantity, l.Cost, l.Reason, l.LineSource) = (kind, Clean(r.Reference), Clean(r.Stage), r.Quantity ?? 0, r.Cost!.Value, Clean(r.Reason), "Manual");
        return null;
    }

    private static Task<IResult> AddLossAsync(string jobId, SaveCostLossRequest request, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user,
        CancellationToken ct) =>
        EditAsync(jobId, sheets, jobs, user, ct, s =>
        {
            var loss = new JobCostLoss();
            if (ApplyLoss(loss, request) is { } error) return error;
            s.Losses.Add(loss);
            return null;
        }, 201);

    private static Task<IResult> UpdateLossAsync(string jobId, string lossId, SaveCostLossRequest request, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs,
        ICurrentUserAccessor user, CancellationToken ct) =>
        EditAsync(jobId, sheets, jobs, user, ct, s => s.Losses.FirstOrDefault(l => l.LossId == lossId) is { } loss ? ApplyLoss(loss, request) : NotFound("Loss"));

    private static Task<IResult> DeleteLossAsync(string jobId, string lossId, IWipStore<JobCostSheet> sheets, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct) =>
        EditAsync(jobId, sheets, jobs, user, ct, s => s.Losses.RemoveAll(l => l.LossId == lossId) > 0 ? null : NotFound("Loss"));
}
