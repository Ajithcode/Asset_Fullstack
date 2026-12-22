using System.Globalization;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// Add Production / Edit. Job Order is JobOrderId or JobOrderNo. On create Job Order, Product and Planned Qty are
/// required; on edit a field left null keeps its value and "" clears it. Output can be sent here or with PATCH …/output.
/// </summary>
public sealed record SaveProductionRequest(
    string? JobOrderId = null,
    string? JobOrderNo = null,
    string? Product = null,
    string? BatchNo = null,
    string? Process = null,
    string? Line = null,
    double? PlannedQty = null,
    double? ActualQty = null,
    double? RejectQty = null,
    string? Unit = null,
    DateTime? PlannedStart = null,
    DateTime? PlannedEnd = null,
    DateTime? StartedAt = null,
    DateTime? EndedAt = null,
    double? DowntimeMinutes = null,
    string? Remarks = null,
    string? UserName = null,
    string? Owner = null)
{
    public string? RequestedJob => Clean(JobOrderId) ?? Clean(JobOrderNo);

    public Dictionary<string, string[]> Validate(bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if (isCreate && RequestedJob is null)
        {
            errors["JobOrderId"] = ["Job Order is required."];
        }

        if ((isCreate || Product is not null) && Clean(Product) is null)
        {
            errors["Product"] = ["Product is required."];
        }

        if (isCreate && PlannedQty is null)
        {
            errors["PlannedQty"] = ["Planned Qty is required."];
        }
        else if (PlannedQty is <= 0)
        {
            errors["PlannedQty"] = ["Planned Qty must be more than 0."];
        }

        if (ActualQty is < 0 || RejectQty is < 0 || DowntimeMinutes is < 0)
        {
            errors["Output"] = ["Quantities and downtime cannot be negative."];
        }

        return errors;
    }

    public void ApplyTo(ProductionRecord record)
    {
        if (Clean(Product) is { } product)
        {
            record.Product = product;
        }

        if (BatchNo is not null)
        {
            record.BatchNo = Clean(BatchNo);
        }

        if (Process is not null)
        {
            record.Process = Clean(Process);
        }

        if (Line is not null)
        {
            record.Line = Clean(Line);
        }

        if (PlannedQty is { } planned)
        {
            record.PlannedQty = planned;
        }

        if (ActualQty is { } actual)
        {
            record.ActualQty = actual;
        }

        if (RejectQty is { } reject)
        {
            record.RejectQty = reject;
        }

        if (Clean(Unit) is { } unit)
        {
            record.Unit = unit;
        }

        if (PlannedStart is { } ps)
        {
            record.PlannedStart = ps;
        }

        if (PlannedEnd is { } pe)
        {
            record.PlannedEnd = pe;
        }

        if (StartedAt is { } started)
        {
            record.StartedAt = started;
        }

        if (EndedAt is { } ended)
        {
            record.EndedAt = ended;
        }

        if (DowntimeMinutes is { } downtime)
        {
            record.DowntimeMinutes = downtime;
        }

        if (Remarks is not null)
        {
            record.Remarks = Clean(Remarks);
        }

        if (Owner is not null)
        {
            record.Owner = Clean(Owner);
        }
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Record output on a run. Values replace the current ones; AddActualQty / AddRejectQty add to them instead.</summary>
public sealed record RecordOutputRequest(
    double? ActualQty = null,
    double? RejectQty = null,
    double? AddActualQty = null,
    double? AddRejectQty = null,
    double? DowntimeMinutes = null,
    string? Remarks = null,
    string? UserName = null);

/// <summary>Start (In Progress), On Hold, Completed, Cancelled or reopen. Completing can carry the final output.</summary>
public sealed record UpdateProductionStatusRequest(
    string? Status,
    double? ActualQty = null,
    double? RejectQty = null,
    DateTime? At = null,
    string? Remarks = null,
    string? UserName = null);

public sealed record BulkDeleteProductionRequest(List<string>? Ids, string? UserName = null);

/// <summary>Log rejects on a run. FromGood: re-classify good units as rejects (actual unchanged); otherwise new rejected units are added to actual.</summary>
public sealed record ProductionRejectRequest(double? Qty, string? Reason, bool? FromGood = null, string? UserName = null);

/// <summary>File metadata (the file is uploaded to the Media service).</summary>
public sealed record ProductionAttachmentRequest(string? FileName = null, string? Name = null, string? Url = null, long? Size = null, string? Kind = null);

public sealed record ProductionPageResponse(IReadOnlyList<ProductionResponse> Items, long Total, int Page, int PageSize);

/// <summary>Yield, reject rate and OEE are over the runs with output; OEE only over runs with a start and an end.</summary>
public sealed record ProductionSummaryResponse(
    long Runs,
    double PlannedOutput,
    double ActualOutput,
    double GoodOutput,
    double RejectQty,
    double? Yield,
    double? RejectRate,
    double? Attainment,
    double? Oee,
    long InProgress,
    long Completed,
    long AtRisk);

public sealed record ProductionResponse(
    string Id,
    string ProductionNo,
    string? JobOrderId,
    string? JobOrderNo,
    string? JobName,
    string Product,
    string? BatchNo,
    string? Process,
    string? Line,
    double PlannedQty,
    double ActualQty,
    double GoodQty,
    double RejectQty,
    string Unit,
    double? Yield,
    double? RejectRate,
    string RejectLabel,
    double? Attainment,
    double? Availability,
    double? Performance,
    double? Quality,
    double? Oee,
    DateTime? PlannedStart,
    DateTime? PlannedEnd,
    DateTime? StartedAt,
    DateTime? EndedAt,
    string StartEnd,
    double DowntimeMinutes,
    string Status,
    string StoredStatus,
    bool QualityRisk,
    string? Remarks,
    string? AssetId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? Owner = null,
    bool AtRiskFlag = false,
    IReadOnlyList<ProductionRejectEntry>? RejectLog = null,
    IReadOnlyList<ProductionAttachment>? Attachments = null)
{
    public static ProductionResponse From(ProductionRecord r, DateTime now)
    {
        var m = ProductionMath.Of(r, now);
        var stored = ProductionMath.StoredStatus(r);

        return new ProductionResponse(
            r.Id,
            r.ProductionNo,
            r.JobId,
            r.JobOrderNo,
            r.JobName,
            r.Product,
            r.BatchNo,
            r.Process,
            r.Line,
            r.PlannedQty,
            r.ActualQty,
            m.Good,
            r.RejectQty,
            r.Unit,
            m.Yield,
            m.RejectRate,
            m.RejectRate is { } rate ? $"{r.RejectQty.ToString("#,0.##", CultureInfo.InvariantCulture)} ({rate.ToString("0.#", CultureInfo.InvariantCulture)}%)" : r.RejectQty.ToString("#,0.##", CultureInfo.InvariantCulture),
            m.Attainment,
            m.Availability,
            m.Performance,
            m.Quality,
            m.Oee,
            r.PlannedStart,
            r.PlannedEnd,
            r.StartedAt,
            r.EndedAt,
            $"{Stamp(r.StartedAt ?? r.PlannedStart)} – {Stamp(r.EndedAt)}",
            r.DowntimeMinutes,
            (m.QualityRisk || r.AtRiskFlag) && stored != ProductionStatuses.Cancelled ? ProductionStatuses.AtRisk : stored,
            stored,
            m.QualityRisk,
            r.Remarks,
            r.AssetId,
            r.CreatedBy,
            r.CreatedAt,
            r.UpdatedBy,
            r.UpdatedAt,
            r.Owner,
            r.AtRiskFlag,
            r.RejectLog,
            r.Attachments);
    }

    private static string Stamp(DateTime? value) => value?.ToString("dd-MMM HH:mm", CultureInfo.InvariantCulture) ?? "–";
}

/// <summary>
/// Good = actual − reject. Yield = good ÷ actual; Reject Rate = reject ÷ actual; Attainment = actual ÷ planned.
/// OEE (runs with a start and an end) = Availability (run time less downtime ÷ run time, using now for a running
/// job) × Performance (actual ÷ planned, at most 100%) × Quality (yield). All in %.
/// </summary>
public static class ProductionMath
{
    public sealed record Metrics(double Good, double? Yield, double? RejectRate, double? Attainment, double? Availability, double? Performance, double? Quality, double? Oee, bool QualityRisk);

    public static string StoredStatus(ProductionRecord r) =>
        ProductionStatuses.Normalize(r.Status) is { } s && ProductionStatuses.Stored.Contains(s) ? s : ProductionStatuses.Planned;

    public static Metrics Of(ProductionRecord r, DateTime now)
    {
        var good = Math.Max(0, r.ActualQty - r.RejectQty);
        double? yield = r.ActualQty > 0 ? Pct(good / r.ActualQty) : null;
        double? rejectRate = r.ActualQty > 0 ? Pct(r.RejectQty / r.ActualQty) : null;
        double? attainment = r.PlannedQty > 0 ? Pct(r.ActualQty / r.PlannedQty) : null;

        double? availability = null, performance = null, quality = null, oee = null;
        var stored = StoredStatus(r);

        if (r.StartedAt is { } start && r.ActualQty > 0)
        {
            var end = r.EndedAt ?? (stored is ProductionStatuses.InProgress ? now : (DateTime?)null);

            if (end is { } e && e > start)
            {
                var run = (e - start).TotalMinutes;
                var a = Math.Clamp((run - r.DowntimeMinutes) / run, 0, 1);
                var p = r.PlannedQty > 0 ? Math.Min(r.ActualQty / r.PlannedQty, 1) : 1;
                var q = good / r.ActualQty;

                availability = Pct(a);
                performance = Pct(p);
                quality = Pct(q);
                oee = Pct(a * p * q);
            }
        }

        var risk = stored is ProductionStatuses.InProgress or ProductionStatuses.Completed && yield < ProductionDefaults.AtRiskYield;

        return new Metrics(good, yield, rejectRate, attainment, availability, performance, quality, oee, risk);
    }

    private static double Pct(double share) => Math.Round(share * 100, 1);
}
