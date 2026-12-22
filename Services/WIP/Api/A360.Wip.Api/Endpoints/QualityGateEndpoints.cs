using System.Globalization;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record GateCheckInput(string? Parameter, string? Spec, string? Kind, double? Min, double? Max, string? Unit, string? Source, string? DefectCode);

public sealed record SaveQualityGateRequest(string? GateCode, string? GateName, string? Stage, string? Station, string? WorkCenterCode, List<string>? ReworkRoute, List<GateCheckInput>? Checks);

public sealed record SaveDefectCodeRequest(string? Code, string? Name, string? Category);

public sealed record CreateInspectionRequest(string? GateCode, string? JobOrderId, string? WipItemNo, string? Product = null, double? Quantity = null, string? Uom = null,
    string? Inspector = null, DateTime? ArrivedAt = null);

/// <summary>One checklist value: by index (0-based) or parameter name; Measured for numeric checks, Visual (Pass / Fail) for visual ones.</summary>
public sealed record CheckValueInput(int? Index, string? Parameter, string? Measured, string? Visual);

public sealed record InspectionProgressRequest(List<CheckValueInput>? Checks, List<string>? Evidence, string? Inspector);

public sealed record NcrInput(string? DefectCode, string? Severity, string? RootCause, string? Disposition, double? Quantity, string? WorkCenterCode);

public sealed record InspectionDecisionRequest(string? Decision, string? Inspector, string? Remarks, List<CheckValueInput>? Checks = null, List<string>? Evidence = null, NcrInput? Ncr = null);

public sealed record CloseNcrRequest(string? Remarks);

public sealed record ReinspectRequest(bool? Pass, string? Inspector, string? Remarks);

/// <summary>
/// WIP / Operations › Quality Gate &amp; Rework (/api/quality-gates): quality gates on process stages with their
/// checklists; the gate queue (items waiting at / inspected at a gate); checklist evaluation (numeric checks against
/// spec limits, visual OK / NOK); decisions Pass / Fail / Hold / Conditional Pass; a Fail raises an NCR and, when
/// dispositioned to Rework, a rework order along the gate's rework route ending in re-inspection (escalated after the
/// third failure). Also the defect Pareto and first-pass yield by gate. WIP items' quality status follows the decisions.
/// </summary>
public static class QualityGateEndpoints
{
    public const string Root = "/api/quality-gates";
    public const double FpyTarget = 95;
    public static readonly string[] ResultValues = ["Pending", "Pass", "Fail", "Hold", "Conditional Pass"];
    public static readonly string[] Decisions = ["Pass", "Fail", "Hold", "Conditional Pass"];
    public static readonly string[] Severities = ["Minor", "Major", "Critical"];
    public static readonly string[] RootCauses = ["Man", "Machine", "Method", "Material", "Measurement", "Environment"];
    public static readonly string[] Dispositions = ["Rework", "Scrap", "Use-as-is", "Return to supplier"];
    public static readonly string[] ReworkStatuses = ["Open", "In Progress", "Awaiting Re-inspection", "Closed", "Escalated"];
    public static readonly string[] CheckKinds = ["Numeric", "Visual"];
    public const int EscalateAfter = 3;

    public static IEndpointRouteBuilder MapQualityGateEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup(Root).WithTags("QualityGates");
        g.MapGet("/summary", SummaryAsync).WithName("GetQualityGateSummary");
        g.MapGet("/form-options", FormOptionsAsync).WithName("GetQualityGateFormOptions");
        g.MapGet("/fpy", FpyAsync).WithName("GetFirstPassYield");
        g.MapGet("/pareto", ParetoAsync).WithName("GetDefectPareto");

        g.MapGet("/gates", GatesAsync).WithName("GetQualityGates");
        g.MapGet("/gates/{id}", GetGateAsync).WithName("GetQualityGate");
        g.MapPost("/gates", CreateGateAsync).WithName("CreateQualityGate");
        g.MapPut("/gates/{id}", UpdateGateAsync).WithName("UpdateQualityGate");
        g.MapDelete("/gates/{id}", DeleteGateAsync).WithName("DeleteQualityGate");

        g.MapGet("/defect-codes", DefectCodesAsync).WithName("GetDefectCodes");
        g.MapPost("/defect-codes", CreateDefectAsync).WithName("CreateDefectCode");
        g.MapPut("/defect-codes/{id}", UpdateDefectAsync).WithName("UpdateDefectCode");
        g.MapDelete("/defect-codes/{id}", DeleteDefectAsync).WithName("DeleteDefectCode");

        g.MapGet("/inspections", InspectionsAsync).WithName("GetGateInspections");
        g.MapGet("/inspections/{id}", GetInspectionAsync).WithName("GetGateInspection");
        g.MapPost("/inspections", CreateInspectionAsync).WithName("CreateGateInspection");
        g.MapPut("/inspections/{id}/progress", SaveProgressAsync).WithName("SaveGateInspectionProgress");
        g.MapPost("/inspections/{id}/decision", DecideAsync).WithName("DecideGateInspection");
        g.MapDelete("/inspections/{id}", DeleteInspectionAsync).WithName("DeleteGateInspection");

        g.MapGet("/ncrs", NcrsAsync).WithName("GetNcrs");
        g.MapGet("/ncrs/{id}", GetNcrAsync).WithName("GetNcr");
        g.MapPost("/ncrs/{id}/close", CloseNcrAsync).WithName("CloseNcr");

        g.MapGet("/rework-orders", ReworksAsync).WithName("GetReworkOrders");
        g.MapGet("/rework-orders/{id}", GetReworkAsync).WithName("GetReworkOrder");
        g.MapPost("/rework-orders/{id}/advance", AdvanceAsync).WithName("AdvanceReworkOrder");
        g.MapPost("/rework-orders/{id}/reinspect", ReinspectAsync).WithName("ReinspectReworkOrder");
        return routes;
    }

    // ------------------------------------------------------------------ evaluation

    /// <summary>Pending, Pass or Fail for one checklist line.</summary>
    public static string Evaluate(GateCheck c)
    {
        if (Same(c.Kind, "Visual")) return Clean(c.Visual) is { } v && OneOf(["Pass", "Fail"], v) is { } r ? r : "Pending";
        var raw = Clean(c.Measured);
        if (raw is null || !double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return "Pending";
        if (c.Min is { } min && value < min) return "Fail";
        if (c.Max is { } max && value > max) return "Fail";
        return "Pass";
    }

    private static double WaitMinutes(GateInspection i, DateTime now) =>
        Math.Round(Math.Max(0, ((i.Result is "Pending" or "Hold" ? now : i.DecidedAt ?? i.ArrivedAt) - i.ArrivedAt).TotalMinutes));

    private static object InspectionRow(GateInspection i, QualityGate? gate, DateTime now)
    {
        var ev = i.Checks.Select(Evaluate).ToList();
        return new
        {
            id = i.Id, inspectionNo = i.InspectionNo, gateCode = i.GateCode, gateName = gate?.GateName, stage = gate?.Stage, station = gate?.Station,
            workCenterCode = gate?.WorkCenterCode, jobOrderId = i.JobOrderId, jobOrderNo = i.JobOrderNo, wipItemNo = i.WipItemNo, product = i.Product, quantity = i.Quantity,
            uom = i.Uom, inspector = i.Inspector, arrivedAt = i.ArrivedAt, waitMinutes = WaitMinutes(i, now), result = i.Result, qualityStatus = i.QualityStatus,
            checksDone = ev.Count(e => e != "Pending"), checksTotal = ev.Count, checksFailed = ev.Count(e => e == "Fail"), ncrNo = i.NcrNo,
            evidenceCount = i.Evidence.Count, decidedAt = i.DecidedAt, isReinspection = i.IsReinspection, editable = i.Result is "Pending" or "Hold"
        };
    }

    private static object InspectionDetail(GateInspection i, QualityGate? gate, DateTime now)
    {
        var checks = i.Checks.Select((c, n) => new
        {
            index = n, c.Parameter, c.Spec, c.Kind, c.Min, c.Max, c.Unit, c.Source, c.DefectCode, c.Measured, c.Visual, evaluation = Evaluate(c)
        }).ToList();
        return new
        {
            inspection = InspectionRow(i, gate, now),
            checks,
            evidence = i.Evidence,
            remarks = i.Remarks,
            decidedBy = i.DecidedBy,
            suggestedDefectCode = checks.FirstOrDefault(c => c.evaluation == "Fail")?.DefectCode,
            reworkRoute = gate?.ReworkRoute ?? []
        };
    }

    // ------------------------------------------------------------------ summary and analytics

    private static (DateTime From, DateTime To) Period(DateTime? from, DateTime? to)
    {
        var end = to is { } t ? Utc(t).Date.AddDays(1) : DateTime.UtcNow.Date.AddDays(1);
        var start = from is { } f ? Utc(f).Date : end.AddDays(-30);
        return (DateTime.SpecifyKind(start, DateTimeKind.Utc), DateTime.SpecifyKind(end, DateTimeKind.Utc));
    }

    private static IEnumerable<object> Fpy(IReadOnlyList<QualityGate> gates, IReadOnlyList<GateInspection> inspections, DateTime from, DateTime to) =>
        gates.OrderBy(g => g.GateCode).Select(g =>
        {
            var decided = inspections.Where(i => Same(i.GateCode, g.GateCode) && !i.IsReinspection && i.Result is not ("Pending" or "Hold")
                && i.DecidedAt >= from && i.DecidedAt < to).ToList();
            var firstPass = decided.Count(i => i.Result == "Pass");
            return new
            {
                gateCode = g.GateCode, gateName = g.GateName, stage = g.Stage, inspected = decided.Count, firstPass, failed = decided.Count(i => i.Result == "Fail"),
                fpy = decided.Count == 0 ? 0 : Math.Round(firstPass * 100.0 / decided.Count, 1), target = FpyTarget
            };
        });

    private static async Task<IResult> FpyAsync(IWipStore<QualityGate> gates, IWipStore<GateInspection> inspections, ICurrentUserAccessor user, CancellationToken ct,
        DateTime? from = null, DateTime? to = null)
    {
        var (start, end) = Period(from, to);
        return Results.Ok(new { from = start, to = end, target = FpyTarget, items = Fpy(await AllAsync(gates, user, ct), await AllAsync(inspections, user, ct), start, end) });
    }

    private static async Task<IResult> ParetoAsync(IWipStore<NonConformance> ncrs, IWipStore<DefectCode> defects, ICurrentUserAccessor user, CancellationToken ct,
        DateTime? from = null, DateTime? to = null)
    {
        var (start, end) = Period(from, to);
        var codes = await AllAsync(defects, user, ct);
        var counts = (await AllAsync(ncrs, user, ct)).Where(n => n.RaisedAt >= start && n.RaisedAt < end)
            .GroupBy(n => n.DefectCode, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var bars = codes.Select(c => (c.Code, c.Name, Count: counts.GetValueOrDefault(c.Code)))
            .Concat(counts.Keys.Where(k => !codes.Any(c => Same(c.Code, k))).Select(k => (Code: k, Name: k, Count: counts[k])))
            .OrderByDescending(b => b.Count).ThenBy(b => b.Code).ToList();
        var total = Math.Max(1, bars.Sum(b => b.Count));
        var running = 0;
        return Results.Ok(new
        {
            from = start,
            to = end,
            total = bars.Sum(b => b.Count),
            items = bars.Select(b => { running += b.Count; return new { code = b.Code, name = b.Name, count = b.Count, cumulativePercent = Math.Round(running * 100.0 / total) }; })
        });
    }

    private static async Task<IResult> SummaryAsync(IWipStore<QualityGate> gates, IWipStore<GateInspection> inspections, IWipStore<NonConformance> ncrs, IWipStore<ReworkOrder> reworks,
        ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, DateTime? to = null)
    {
        var (start, end) = Period(from, to);
        var all = await AllAsync(inspections, user, ct);
        var ncrRows = await AllAsync(ncrs, user, ct);
        var decided = all.Where(i => !i.IsReinspection && i.Result is not ("Pending" or "Hold") && i.DecidedAt >= start && i.DecidedAt < end).ToList();
        return Results.Ok(new
        {
            from = start,
            to = end,
            pendingInspections = all.Count(i => i.Result == "Pending"),
            firstPassYield = decided.Count == 0 ? 0 : Math.Round(decided.Count(i => i.Result == "Pass") * 100.0 / decided.Count, 1),
            failRate = decided.Count == 0 ? 0 : Math.Round(decided.Count(i => i.Result == "Fail") * 100.0 / decided.Count, 1),
            fpyTarget = FpyTarget,
            onHold = all.Count(i => i.Result == "Hold" || i.QualityStatus == WipQualityStatuses.Quarantine),
            openNcrs = ncrRows.Count(n => n.NcrStatus == "Open"),
            openRework = (await AllAsync(reworks, user, ct)).Count(r => r.ReworkStatus != "Closed"),
            scrapQuantity = ncrRows.Where(n => n.Disposition == "Scrap" && n.RaisedAt >= start && n.RaisedAt < end).Sum(n => n.Quantity),
            gates = (await AllAsync(gates, user, ct)).Count
        });
    }

    private static async Task<IResult> FormOptionsAsync(IWipStore<QualityGate> gates, IWipStore<DefectCode> defects, IWipStore<GateInspection> inspections, IWipStore<JobOrder> jobs,
        IWipStore<WorkCenter> centers, ICurrentUserAccessor user, CancellationToken ct)
    {
        var used = (await AllAsync(inspections, user, ct)).Select(i => i.JobOrderNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Results.Ok(new
        {
            gates = (await AllAsync(gates, user, ct)).OrderBy(g => g.GateCode).Select(g => new { id = g.Id, code = g.GateCode, name = g.GateName, g.Stage, g.Station, g.WorkCenterCode }),
            defectCodes = (await AllAsync(defects, user, ct)).OrderBy(d => d.Code).Select(d => new { id = d.Id, d.Code, d.Name, d.Category }),
            jobs = (await AllAsync(jobs, user, ct))
                .Where(j => used.Contains(j.JobOrderNo) || !JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(j.Status) ?? JobOrderStatuses.NotStarted))
                .OrderBy(j => j.JobOrderNo).Select(j => new { id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName }),
            workCenters = (await AllAsync(centers, user, ct)).OrderBy(w => w.WorkCenterCode).Select(w => new { id = w.Id, code = w.WorkCenterCode, name = w.WorkCenterName }),
            results = ResultValues,
            decisions = Decisions,
            severities = Severities,
            rootCauses = RootCauses,
            dispositions = Dispositions,
            reworkStatuses = ReworkStatuses,
            checkKinds = CheckKinds,
            fpyTarget = FpyTarget
        });
    }

    // ------------------------------------------------------------------ gates

    private static async Task<IResult> GatesAsync(IWipStore<QualityGate> gates, ICurrentUserAccessor user, CancellationToken ct, string? workCenter = null, string? search = null) =>
        Results.Ok((await AllAsync(gates, user, ct))
            .Where(g => Clean(workCenter) is null || Same(g.WorkCenterCode, workCenter))
            .Where(g => Matches(search, g.GateCode, g.GateName, g.Stage, g.Station))
            .OrderBy(g => g.GateCode).ToList());

    private static async Task<IResult> GetGateAsync(string id, IWipStore<QualityGate> gates, ICurrentUserAccessor user, CancellationToken ct) =>
        await ScopedAsync(gates, id, user, ct) is { } g ? Results.Ok(g) : NotFound("Quality gate");

    private static async Task<IResult> CreateGateAsync(SaveQualityGateRequest request, IWipStore<QualityGate> gates, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var gate = Stamp(new QualityGate(), user);
        if (await ApplyGateAsync(gate, request, gates, user, ct) is { } error) return error;
        await gates.CreateAsync(gate, ct);
        await log.LogAsync("QualityGate", gate.Id, gate.GateCode, EventAction.Created, ct);
        return Results.Created($"{Root}/gates/{gate.Id}", gate);
    }

    private static async Task<IResult> UpdateGateAsync(string id, SaveQualityGateRequest request, IWipStore<QualityGate> gates, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var gate = await ScopedAsync(gates, id, user, ct);
        if (gate is null) return NotFound("Quality gate");
        if (await ApplyGateAsync(gate, request, gates, user, ct) is { } error) return error;
        await gates.UpdateAsync(gate.Id, Touch(gate, user), ct);
        await log.LogAsync("QualityGate", gate.Id, gate.GateCode, EventAction.Updated, ct);
        return Results.Ok(gate);
    }

    private static async Task<IResult> DeleteGateAsync(string id, IWipStore<QualityGate> gates, IWipStore<GateInspection> inspections, IEventLogger log, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var gate = await ScopedAsync(gates, id, user, ct);
        if (gate is null) return NotFound("Quality gate");
        if ((await AllAsync(inspections, user, ct)).Any(i => Same(i.GateCode, gate.GateCode) && i.Result is "Pending" or "Hold"))
            return Conflict($"{gate.GateCode} has items waiting for inspection.");
        await SoftDeleteAsync(gates, gate, user, ct);
        await log.LogAsync("QualityGate", gate.Id, gate.GateCode, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    private static async Task<IResult?> ApplyGateAsync(QualityGate gate, SaveQualityGateRequest r, IWipStore<QualityGate> gates, ICurrentUserAccessor user, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var code = Clean(r.GateCode)?.ToUpperInvariant();
        if (code is null) errors["GateCode"] = ["Gate code is required."];
        else if ((await AllAsync(gates, user, ct)).Any(g => g.Id != gate.Id && Same(g.GateCode, code))) errors["GateCode"] = [$"{code} already exists."];
        if (Clean(r.GateName) is null) errors["GateName"] = ["Gate name is required."];
        var checks = new List<GateCheck>();
        foreach (var (c, n) in (r.Checks ?? []).Select((c, n) => (c, n)))
        {
            var kind = OneOf(CheckKinds, c.Kind ?? "Numeric");
            if (Clean(c.Parameter) is null || kind is null) { errors["Checks"] = [$"Check {n + 1}: parameter and kind (Numeric / Visual) are required."]; break; }
            if (kind == "Numeric" && c.Min is null && c.Max is null) { errors["Checks"] = [$"{c.Parameter}: give a min and / or max limit."]; break; }
            if (c.Min is { } lo && c.Max is { } hi && lo > hi) { errors["Checks"] = [$"{c.Parameter}: min is above max."]; break; }
            checks.Add(new GateCheck
            {
                Parameter = Clean(c.Parameter)!, Spec = Clean(c.Spec), Kind = kind, Min = kind == "Numeric" ? c.Min : null, Max = kind == "Numeric" ? c.Max : null,
                Unit = Clean(c.Unit), Source = Clean(c.Source), DefectCode = Clean(c.DefectCode)?.ToUpperInvariant()
            });
        }

        if (errors.Count > 0) return Invalid(errors);
        gate.GateCode = code!;
        gate.GateName = Clean(r.GateName)!;
        (gate.Stage, gate.Station, gate.WorkCenterCode) = (Clean(r.Stage), Clean(r.Station), Clean(r.WorkCenterCode)?.ToUpperInvariant());
        gate.ReworkRoute = (r.ReworkRoute ?? []).Select(Clean).OfType<string>().ToList();
        if (gate.ReworkRoute.Count == 0 || !gate.ReworkRoute[^1].StartsWith("Re-inspect", StringComparison.OrdinalIgnoreCase))
            gate.ReworkRoute.Add($"Re-inspect {gate.GateCode}");
        gate.Checks = checks;
        return null;
    }

    // ------------------------------------------------------------------ defect codes

    private static async Task<IResult> DefectCodesAsync(IWipStore<DefectCode> defects, ICurrentUserAccessor user, CancellationToken ct) =>
        Results.Ok((await AllAsync(defects, user, ct)).OrderBy(d => d.Code).ToList());

    private static async Task<IResult> CreateDefectAsync(SaveDefectCodeRequest request, IWipStore<DefectCode> defects, ICurrentUserAccessor user, CancellationToken ct)
    {
        var defect = Stamp(new DefectCode(), user);
        if (await ApplyDefectAsync(defect, request, defects, user, ct) is { } error) return error;
        await defects.CreateAsync(defect, ct);
        return Results.Created($"{Root}/defect-codes/{defect.Id}", defect);
    }

    private static async Task<IResult> UpdateDefectAsync(string id, SaveDefectCodeRequest request, IWipStore<DefectCode> defects, ICurrentUserAccessor user, CancellationToken ct)
    {
        var defect = await ScopedAsync(defects, id, user, ct);
        if (defect is null) return NotFound("Defect code");
        if (await ApplyDefectAsync(defect, request, defects, user, ct) is { } error) return error;
        await defects.UpdateAsync(defect.Id, Touch(defect, user), ct);
        return Results.Ok(defect);
    }

    private static async Task<IResult> DeleteDefectAsync(string id, IWipStore<DefectCode> defects, ICurrentUserAccessor user, CancellationToken ct)
    {
        var defect = await ScopedAsync(defects, id, user, ct);
        if (defect is null) return NotFound("Defect code");
        await SoftDeleteAsync(defects, defect, user, ct);
        return Results.NoContent();
    }

    private static async Task<IResult?> ApplyDefectAsync(DefectCode d, SaveDefectCodeRequest r, IWipStore<DefectCode> defects, ICurrentUserAccessor user, CancellationToken ct)
    {
        var code = Clean(r.Code)?.ToUpperInvariant();
        if (code is null || Clean(r.Name) is null) return Invalid("Code", "Code and name are required.");
        if ((await AllAsync(defects, user, ct)).Any(x => x.Id != d.Id && Same(x.Code, code))) return Invalid("Code", $"{code} already exists.");
        (d.Code, d.Name, d.Category) = (code, Clean(r.Name)!, Clean(r.Category));
        return null;
    }

    // ------------------------------------------------------------------ inspections

    private static async Task<IResult> InspectionsAsync(IWipStore<GateInspection> inspections, IWipStore<QualityGate> gates, ICurrentUserAccessor user, CancellationToken ct,
        string? jobOrderNo = null, string? workCenter = null, string? gate = null, string? result = null, string? search = null, int? page = null, int? pageSize = null)
    {
        var gateRows = (await AllAsync(gates, user, ct)).ToDictionary(g => g.GateCode, StringComparer.OrdinalIgnoreCase);
        var order = new Dictionary<string, int> { ["Pending"] = 0, ["Hold"] = 1, ["Fail"] = 2, ["Conditional Pass"] = 3, ["Pass"] = 4 };
        var now = DateTime.UtcNow;
        var rows = (await AllAsync(inspections, user, ct))
            .Where(i => Clean(jobOrderNo) is null || Same(i.JobOrderNo, jobOrderNo) || i.JobOrderId == jobOrderNo)
            .Where(i => Clean(workCenter) is null || Same(gateRows.GetValueOrDefault(i.GateCode)?.WorkCenterCode, workCenter))
            .Where(i => Clean(gate) is null || Same(i.GateCode, gate))
            .Where(i => Clean(result) is null || Same(result, "All") || Same(i.Result, result))
            .Where(i => Matches(search, i.InspectionNo, i.WipItemNo, i.JobOrderNo, i.GateCode, gateRows.GetValueOrDefault(i.GateCode)?.GateName, i.Inspector, i.Product))
            .OrderBy(i => order.GetValueOrDefault(i.Result, 9)).ThenByDescending(i => WaitMinutes(i, now))
            .Select(i => InspectionRow(i, gateRows.GetValueOrDefault(i.GateCode), now))
            .ToList();
        return Results.Ok(Page(rows, page, pageSize, 50));
    }

    private static async Task<IResult> GetInspectionAsync(string id, IWipStore<GateInspection> inspections, IWipStore<QualityGate> gates, ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(inspections, id, user, ct);
        if (i is null) return NotFound("Inspection");
        return Results.Ok(InspectionDetail(i, await GateAsync(gates, i.GateCode, user, ct), DateTime.UtcNow));
    }

    private static async Task<QualityGate?> GateAsync(IWipStore<QualityGate> gates, string? code, ICurrentUserAccessor user, CancellationToken ct) =>
        Clean(code) is { } c ? await gates.FirstOrDefaultAsync(gates.Scope(Client(user)) & gates.Filter.Eq(x => x.GateCode, c.ToUpperInvariant()), cancellationToken: ct) : null;

    private static async Task<WipItem?> ItemAsync(IWipStore<WipItem> items, string? itemNo, ICurrentUserAccessor user, CancellationToken ct) =>
        Clean(itemNo) is { } no ? await items.FirstOrDefaultAsync(items.Scope(Client(user)) & items.Filter.Eq(x => x.WipItemNo, no), cancellationToken: ct) : null;

    /// <summary>An item arrives at a gate: a Pending inspection with the gate's checklist.</summary>
    private static async Task<IResult> CreateInspectionAsync(CreateInspectionRequest request, IWipStore<GateInspection> inspections, IWipStore<QualityGate> gates,
        IWipStore<JobOrder> jobs, IWipStore<WipItem> items, ICurrentUserAccessor user, CancellationToken ct)
    {
        var gate = await GateAsync(gates, request.GateCode, user, ct);
        if (gate is null) return Invalid("GateCode", "Quality gate not found.");
        var item = await ItemAsync(items, request.WipItemNo, user, ct);
        var job = await JobAsync(jobs, request.JobOrderId ?? item?.JobOrderId ?? item?.JobOrderNo, Client(user), ct);
        if (job is null) return Invalid("JobOrderId", "Job order not found.");
        if (Clean(request.WipItemNo) is { } no && (await AllAsync(inspections, user, ct)).Any(i => Same(i.WipItemNo, no) && Same(i.GateCode, gate.GateCode) && i.Result is "Pending" or "Hold"))
            return Conflict($"{no} is already waiting at {gate.GateCode}.");
        if (request.Quantity is <= 0) return Invalid("Quantity", "Quantity must be more than zero.");

        var inspection = Stamp(new GateInspection
        {
            InspectionNo = await inspections.NextNumberAsync(Client(user), "inspection_no", $"QI-{DateTime.UtcNow.Year}-", 4, ct),
            GateCode = gate.GateCode, JobOrderId = job.Id, JobOrderNo = job.JobOrderNo, WipItemNo = item?.WipItemNo ?? Clean(request.WipItemNo),
            Product = Clean(request.Product) ?? item?.ItemCode ?? job.ProductCode ?? job.ProductName, Quantity = request.Quantity ?? item?.Quantity ?? 1,
            Uom = Clean(request.Uom) ?? item?.Uom ?? job.Uom ?? "pcs", Inspector = Clean(request.Inspector), ArrivedAt = Utc(request.ArrivedAt) ?? DateTime.UtcNow,
            Checks = gate.Checks.Select(Copy).ToList()
        }, user);
        await inspections.CreateAsync(inspection, ct);
        return Results.Created($"{Root}/inspections/{inspection.Id}", InspectionDetail(inspection, gate, DateTime.UtcNow));
    }

    private static GateCheck Copy(GateCheck c) => new()
    {
        Parameter = c.Parameter, Spec = c.Spec, Kind = c.Kind, Min = c.Min, Max = c.Max, Unit = c.Unit, Source = c.Source, DefectCode = c.DefectCode
    };

    private static string? ApplyValues(GateInspection i, IEnumerable<CheckValueInput>? values)
    {
        foreach (var v in values ?? [])
        {
            var check = v.Index is { } n && n >= 0 && n < i.Checks.Count ? i.Checks[n] : i.Checks.FirstOrDefault(c => Same(c.Parameter, v.Parameter));
            if (check is null) return $"Checklist line {(v.Index?.ToString() ?? v.Parameter)} not found.";
            if (Same(check.Kind, "Visual"))
            {
                var visual = Clean(v.Visual) is { } x ? OneOf(["Pass", "Fail"], x) ?? (Same(x, "OK") ? "Pass" : Same(x, "NOK") ? "Fail" : null) : "";
                if (visual is null) return $"{check.Parameter}: use Pass / Fail (OK / NOK).";
                check.Visual = visual.Length == 0 ? null : visual;
            }
            else
            {
                var raw = Clean(v.Measured);
                if (raw is not null && !double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return $"{check.Parameter}: '{raw}' is not a number.";
                check.Measured = raw;
            }
        }

        return null;
    }

    private static async Task<IResult> SaveProgressAsync(string id, InspectionProgressRequest request, IWipStore<GateInspection> inspections, IWipStore<QualityGate> gates,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(inspections, id, user, ct);
        if (i is null) return NotFound("Inspection");
        if (i.Result is not ("Pending" or "Hold")) return Conflict($"{i.InspectionNo} is decided ({i.Result}).");
        if (ApplyValues(i, request.Checks) is { } error) return Invalid("Checks", error);
        if (request.Evidence is not null) i.Evidence = request.Evidence.Select(Clean).OfType<string>().Distinct().ToList();
        i.Inspector = Clean(request.Inspector) ?? i.Inspector;
        await inspections.UpdateAsync(i.Id, Touch(i, user), ct);
        return Results.Ok(InspectionDetail(i, await GateAsync(gates, i.GateCode, user, ct), DateTime.UtcNow));
    }

    /// <summary>Pass / Fail / Hold / Conditional Pass. Fail raises an NCR; with disposition Rework also a rework order.</summary>
    private static async Task<IResult> DecideAsync(string id, InspectionDecisionRequest request, IWipStore<GateInspection> inspections, IWipStore<QualityGate> gates,
        IWipStore<NonConformance> ncrs, IWipStore<ReworkOrder> reworks, IWipStore<DefectCode> defects, IWipStore<WipItem> items, IEventLogger log, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var i = await ScopedAsync(inspections, id, user, ct);
        if (i is null) return NotFound("Inspection");
        if (i.Result is not ("Pending" or "Hold")) return Conflict($"{i.InspectionNo} is already decided ({i.Result}).");
        if (ApplyValues(i, request.Checks) is { } valueError) return Invalid("Checks", valueError);
        if (request.Evidence is not null) i.Evidence = request.Evidence.Select(Clean).OfType<string>().Distinct().ToList();

        var decision = OneOf(Decisions, request.Decision);
        var inspector = Clean(request.Inspector) ?? i.Inspector;
        var remarks = Clean(request.Remarks);
        var ev = i.Checks.Select(Evaluate).ToList();
        string? error = decision switch
        {
            null => "Choose a decision: Pass, Fail, Hold or Conditional Pass.",
            _ when inspector is null => "Inspector is required.",
            "Pass" when ev.Any(e => e == "Pending") => "Pass needs every checklist line evaluated.",
            "Pass" when ev.Any(e => e == "Fail") => "Pass is not allowed with failed lines – use Fail or Conditional Pass.",
            "Hold" or "Conditional Pass" when remarks is null => $"{decision} needs remarks (reason / deviation).",
            "Fail" when Clean(request.Ncr?.DefectCode) is null => "Select a defect code for the NCR.",
            "Fail" when request.Ncr?.Quantity is not > 0 => "NCR quantity must be greater than 0.",
            _ => null
        };
        if (error is not null) return Invalid("Decision", error);

        var gate = await GateAsync(gates, i.GateCode, user, ct);
        var now = DateTime.UtcNow;
        var quality = decision == "Hold" ? WipQualityStatuses.Quarantine : WipQualityStatuses.Passed;
        NonConformance? ncr = null;
        ReworkOrder? rework = null;

        if (decision == "Fail")
        {
            var n = request.Ncr!;
            var disposition = OneOf(Dispositions, n.Disposition ?? "Rework");
            var severity = OneOf(Severities, n.Severity ?? "Major");
            var root = Clean(n.RootCause) is { } rc ? OneOf(RootCauses, rc) : null;
            if (disposition is null || severity is null || (Clean(n.RootCause) is not null && root is null))
                return Invalid("Ncr", "Check the NCR severity, root cause and disposition.");
            var defectCode = Clean(n.DefectCode)!.ToUpperInvariant();
            if (!(await AllAsync(defects, user, ct)).Any(d => Same(d.Code, defectCode))) return Invalid("Ncr", $"Defect code {defectCode} not found.");

            ncr = Stamp(new NonConformance
            {
                NcrNo = await ncrs.NextNumberAsync(Client(user), "ncr_no", $"NCR-{now.Year}-", 4, ct), InspectionNo = i.InspectionNo, JobOrderNo = i.JobOrderNo,
                WipItemNo = i.WipItemNo, GateCode = i.GateCode, DefectCode = defectCode, Severity = severity, RootCause = root, Disposition = disposition,
                Quantity = n.Quantity!.Value, Uom = i.Uom, NcrStatus = disposition == "Rework" ? "Open" : "Closed", RaisedAt = now, RaisedBy = inspector,
                ClosedAt = disposition == "Rework" ? null : now, Remarks = remarks
            }, user);
            await ncrs.CreateAsync(ncr, ct);
            quality = disposition switch
            {
                "Rework" => WipQualityStatuses.Rework,
                "Use-as-is" => WipQualityStatuses.Passed,
                "Scrap" => WipQualityStatuses.Scrapped,
                _ => WipQualityStatuses.Failed
            };

            if (disposition == "Rework")
            {
                var previous = (await AllAsync(reworks, user, ct)).Count(r => i.WipItemNo is not null && Same(r.WipItemNo, i.WipItemNo));
                rework = Stamp(new ReworkOrder
                {
                    ReworkNo = await reworks.NextNumberAsync(Client(user), "rework_no", $"RW-{now.Year}-", 3, ct), WipItemNo = i.WipItemNo, JobOrderNo = i.JobOrderNo,
                    NcrNo = ncr.NcrNo, GateCode = i.GateCode, Reason = remarks is null ? defectCode : $"{defectCode} – {remarks}",
                    Steps = gate?.ReworkRoute.Count > 0 ? [.. gate.ReworkRoute] : [$"Repair", $"Re-inspect {i.GateCode}"],
                    WorkCenterCode = Clean(n.WorkCenterCode)?.ToUpperInvariant() ?? gate?.WorkCenterCode, ReworkCount = previous + 1
                }, user);
                await reworks.CreateAsync(rework, ct);
            }
        }

        (i.Result, i.QualityStatus, i.Inspector, i.Remarks, i.DecidedAt, i.DecidedBy, i.NcrNo) = (decision!, quality, inspector, remarks, now, UserName(user), ncr?.NcrNo);
        await inspections.UpdateAsync(i.Id, Touch(i, user), ct);
        await SetItemQualityAsync(items, i.WipItemNo, quality, rework is not null, user, ct);
        await log.LogDetailedAsync("GateInspection", i.Id, i.InspectionNo, EventAction.Updated, $"{decision}{(ncr is null ? "" : $" · {ncr.NcrNo}")}{(rework is null ? "" : $" · {rework.ReworkNo}")}", ct);

        return Results.Ok(new
        {
            inspection = InspectionDetail(i, gate, now),
            ncr,
            reworkOrder = rework,
            message = $"{i.WipItemNo ?? i.JobOrderNo} at {i.GateCode}: {decision}{(ncr is null ? "" : $" · {ncr.NcrNo} raised")}" +
                      (rework is not null ? $" · rework order {rework.ReworkNo} sent to {rework.WorkCenterCode}" : ncr is not null ? $" · disposition {ncr.Disposition}" : "") + "."
        });
    }

    private static async Task SetItemQualityAsync(IWipStore<WipItem> items, string? itemNo, string quality, bool rework, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (await ItemAsync(items, itemNo, user, ct) is not { } item) return;
        item.QualityStatus = quality;
        if (rework) item.ReworkCount++;
        await items.UpdateAsync(item.Id, Touch(item, user), ct);
    }

    private static async Task<IResult> DeleteInspectionAsync(string id, IWipStore<GateInspection> inspections, ICurrentUserAccessor user, CancellationToken ct)
    {
        var i = await ScopedAsync(inspections, id, user, ct);
        if (i is null) return NotFound("Inspection");
        if (i.Result != "Pending") return Conflict($"{i.InspectionNo} is decided ({i.Result}); it is kept.");
        await SoftDeleteAsync(inspections, i, user, ct);
        return Results.NoContent();
    }

    // ------------------------------------------------------------------ NCRs

    private static async Task<IResult> NcrsAsync(IWipStore<NonConformance> ncrs, ICurrentUserAccessor user, CancellationToken ct, string? status = null, string? gate = null,
        string? disposition = null, string? search = null, int? page = null, int? pageSize = null)
    {
        var rows = (await AllAsync(ncrs, user, ct))
            .Where(n => Clean(status) is null || Same(status, "All") || Same(n.NcrStatus, status))
            .Where(n => Clean(gate) is null || Same(n.GateCode, gate))
            .Where(n => Clean(disposition) is null || Same(n.Disposition, disposition))
            .Where(n => Matches(search, n.NcrNo, n.WipItemNo, n.JobOrderNo, n.DefectCode, n.InspectionNo))
            .OrderByDescending(n => n.RaisedAt).ToList();
        return Results.Ok(Page(rows, page, pageSize, 50));
    }

    private static async Task<IResult> GetNcrAsync(string id, IWipStore<NonConformance> ncrs, ICurrentUserAccessor user, CancellationToken ct) =>
        await ScopedAsync(ncrs, id, user, ct) is { } n ? Results.Ok(n) : NotFound("NCR");

    private static async Task<IResult> CloseNcrAsync(string id, CloseNcrRequest request, IWipStore<NonConformance> ncrs, IWipStore<ReworkOrder> reworks, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var n = await ScopedAsync(ncrs, id, user, ct);
        if (n is null) return NotFound("NCR");
        if (n.NcrStatus == "Closed") return Conflict($"{n.NcrNo} is already closed.");
        if ((await AllAsync(reworks, user, ct)).FirstOrDefault(r => r.NcrNo == n.NcrNo && r.ReworkStatus != "Closed") is { } open)
            return Conflict($"{open.ReworkNo} is still {open.ReworkStatus}; close it by re-inspection.");
        (n.NcrStatus, n.ClosedAt, n.Remarks) = ("Closed", DateTime.UtcNow, Clean(request.Remarks) ?? n.Remarks);
        await ncrs.UpdateAsync(n.Id, Touch(n, user), ct);
        return Results.Ok(n);
    }

    // ------------------------------------------------------------------ rework

    private static object ReworkRow(ReworkOrder r) => new
    {
        id = r.Id, reworkNo = r.ReworkNo, wipItemNo = r.WipItemNo, jobOrderNo = r.JobOrderNo, ncrNo = r.NcrNo, gateCode = r.GateCode, reason = r.Reason, steps = r.Steps,
        currentStep = r.CurrentStep, currentStepName = r.CurrentStep < r.Steps.Count ? r.Steps[r.CurrentStep] : null, workCenterCode = r.WorkCenterCode, status = r.ReworkStatus,
        reinspection = r.Reinspection, reworkCount = r.ReworkCount, canAdvance = r.ReworkStatus is "Open" or "In Progress" && r.CurrentStep < r.Steps.Count - 1,
        canReinspect = r.ReworkStatus == "Awaiting Re-inspection"
    };

    private static async Task<IResult> ReworksAsync(IWipStore<ReworkOrder> reworks, ICurrentUserAccessor user, CancellationToken ct, bool openOnly = true, string? status = null,
        string? workCenter = null, string? search = null)
    {
        var rows = (await AllAsync(reworks, user, ct))
            .Where(r => !openOnly || r.ReworkStatus != "Closed")
            .Where(r => Clean(status) is null || Same(status, "All") || Same(r.ReworkStatus, status))
            .Where(r => Clean(workCenter) is null || Same(r.WorkCenterCode, workCenter))
            .Where(r => Matches(search, r.ReworkNo, r.WipItemNo, r.JobOrderNo, r.NcrNo, r.Reason))
            .OrderByDescending(r => r.CreatedAt)
            .Select(ReworkRow).ToList();
        return Results.Ok(new { items = rows, total = rows.Count });
    }

    private static async Task<IResult> GetReworkAsync(string id, IWipStore<ReworkOrder> reworks, ICurrentUserAccessor user, CancellationToken ct) =>
        await ScopedAsync(reworks, id, user, ct) is { } r ? Results.Ok(ReworkRow(r)) : NotFound("Rework order");

    /// <summary>Current route step done: move to the next; the last step is re-inspection.</summary>
    private static async Task<IResult> AdvanceAsync(string id, IWipStore<ReworkOrder> reworks, ICurrentUserAccessor user, CancellationToken ct)
    {
        var r = await ScopedAsync(reworks, id, user, ct);
        if (r is null) return NotFound("Rework order");
        if (r.ReworkStatus is "Closed" or "Escalated" or "Awaiting Re-inspection") return Conflict($"{r.ReworkNo} is {r.ReworkStatus}.");
        var done = r.Steps.ElementAtOrDefault(r.CurrentStep);
        var last = Math.Max(0, r.Steps.Count - 1);
        r.CurrentStep = Math.Min(last, r.CurrentStep + 1);
        r.ReworkStatus = r.CurrentStep == last ? "Awaiting Re-inspection" : "In Progress";
        await reworks.UpdateAsync(r.Id, Touch(r, user), ct);
        return Results.Ok(new { reworkOrder = ReworkRow(r), message = $"{r.ReworkNo}: {done} done – next {r.Steps.ElementAtOrDefault(r.CurrentStep)}." });
    }

    /// <summary>Re-inspection result: Pass closes the rework order and its NCR; Fail sends the item back to step 1 (escalated after the third time).</summary>
    private static async Task<IResult> ReinspectAsync(string id, ReinspectRequest request, IWipStore<ReworkOrder> reworks, IWipStore<NonConformance> ncrs,
        IWipStore<GateInspection> inspections, IWipStore<WipItem> items, ICurrentUserAccessor user, CancellationToken ct)
    {
        var r = await ScopedAsync(reworks, id, user, ct);
        if (r is null) return NotFound("Rework order");
        if (r.ReworkStatus != "Awaiting Re-inspection") return Conflict($"{r.ReworkNo} is {r.ReworkStatus}; finish the rework route first.");
        if (request.Pass is not { } pass) return Invalid("Pass", "Give the re-inspection result (pass true / false).");
        var now = DateTime.UtcNow;

        // Re-inspections are recorded but do not count towards first-pass yield.
        await inspections.CreateAsync(Stamp(new GateInspection
        {
            InspectionNo = await inspections.NextNumberAsync(Client(user), "inspection_no", $"QI-{now.Year}-", 4, ct), GateCode = r.GateCode, JobOrderNo = r.JobOrderNo ?? "",
            WipItemNo = r.WipItemNo, Inspector = Clean(request.Inspector) ?? UserName(user), ArrivedAt = now, DecidedAt = now, DecidedBy = UserName(user),
            Result = pass ? "Pass" : "Fail", QualityStatus = pass ? WipQualityStatuses.Passed : WipQualityStatuses.Rework, Remarks = Clean(request.Remarks),
            NcrNo = r.NcrNo, IsReinspection = true
        }, user), ct);

        string message;
        if (pass)
        {
            (r.CurrentStep, r.ReworkStatus, r.Reinspection) = (r.Steps.Count, "Closed", "Pass");
            if (Clean(r.NcrNo) is { } no && await ncrs.FirstOrDefaultAsync(ncrs.Scope(Client(user)) & ncrs.Filter.Eq(x => x.NcrNo, no), cancellationToken: ct) is { } ncr)
            {
                (ncr.NcrStatus, ncr.ClosedAt) = ("Closed", now);
                await ncrs.UpdateAsync(ncr.Id, Touch(ncr, user), ct);
            }

            foreach (var i in (await AllAsync(inspections, user, ct)).Where(i => !i.IsReinspection && r.WipItemNo is not null && Same(i.WipItemNo, r.WipItemNo) && Same(i.GateCode, r.GateCode)))
            {
                i.QualityStatus = WipQualityStatuses.Passed;
                await inspections.UpdateAsync(i.Id, Touch(i, user), ct);
            }

            await SetItemQualityAsync(items, r.WipItemNo, WipQualityStatuses.Passed, false, user, ct);
            message = $"{r.WipItemNo} passed re-inspection at {r.GateCode} – {r.ReworkNo} closed, {r.NcrNo} closed.";
        }
        else
        {
            r.ReworkCount++;
            var escalate = r.ReworkCount >= EscalateAfter;
            (r.CurrentStep, r.Reinspection, r.ReworkStatus) = (0, "Fail", escalate ? "Escalated" : "In Progress");
            await SetItemQualityAsync(items, r.WipItemNo, WipQualityStatuses.Rework, true, user, ct);
            message = escalate
                ? $"{r.WipItemNo} failed re-inspection {r.ReworkCount - 1}× – {r.ReworkNo} escalated to Quality Engineering (consider scrap)."
                : $"{r.WipItemNo} failed re-inspection – back to step 1, rework count {r.ReworkCount}.";
        }

        await reworks.UpdateAsync(r.Id, Touch(r, user), ct);
        return Results.Ok(new { reworkOrder = ReworkRow(r), message });
    }
}
