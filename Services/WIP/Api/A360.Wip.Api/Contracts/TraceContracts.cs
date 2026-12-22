using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// New Trace / Edit. Job Order is JobOrderId or JobOrderNo. On create Batch / Lot No., Product, Job Order and Quantity
/// are required; on edit a field left null keeps its value and "" clears it. Inputs, SerialNumbers and Events, when
/// sent, replace the current lists.
/// </summary>
public sealed record SaveTraceRequest(
    string? TraceType = null,
    string? BatchNo = null,
    string? Product = null,
    string? JobOrderId = null,
    string? JobOrderNo = null,
    string? Process = null,
    double? Quantity = null,
    string? Unit = null,
    string? ProductionRecordId = null,
    string? Equipment = null,
    string? Operator = null,
    string? Location = null,
    DateTime? ProducedAt = null,
    string? QualityResult = null,
    List<TraceInputRequest>? Inputs = null,
    List<string>? SerialNumbers = null,
    List<TraceEventRequest>? Events = null,
    string? Remarks = null,
    string? UserName = null)
{
    public string? RequestedJob => Clean(JobOrderId) ?? Clean(JobOrderNo);

    public Dictionary<string, string[]> Validate(bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if ((isCreate || BatchNo is not null) && Clean(BatchNo) is null)
        {
            errors["BatchNo"] = ["Batch / Lot No. is required."];
        }

        if ((isCreate || Product is not null) && Clean(Product) is null)
        {
            errors["Product"] = ["Product is required."];
        }

        if (isCreate && RequestedJob is null)
        {
            errors["JobOrderId"] = ["Job Order is required."];
        }

        if (isCreate && Quantity is null)
        {
            errors["Quantity"] = ["Quantity is required."];
        }
        else if (Quantity is <= 0)
        {
            errors["Quantity"] = ["Quantity must be more than 0."];
        }

        if (!string.IsNullOrWhiteSpace(TraceType) && TraceDefaults.NormalizeType(TraceType) is null)
        {
            errors["TraceType"] = [$"Trace Type must be one of: {string.Join(", ", TraceDefaults.Types)}."];
        }

        if (!string.IsNullOrWhiteSpace(QualityResult) && TraceDefaults.NormalizeQuality(QualityResult) is null)
        {
            errors["QualityResult"] = ["Quality result must be Pass, Fail or Pending."];
        }

        if (Inputs?.Any(i => Clean(i.MaterialName) is null || i.Quantity is < 0) == true)
        {
            errors["Inputs"] = ["Each input needs a material name and a quantity of 0 or more."];
        }

        if (Events?.Any(e => Clean(e.Step) is null) == true)
        {
            errors["Events"] = ["Each event needs a step."];
        }

        return errors;
    }

    public void ApplyTo(TraceRecord t, string? userName)
    {
        if (TraceDefaults.NormalizeType(TraceType) is { } type)
        {
            t.TraceType = type;
        }

        if (Clean(BatchNo) is { } batch)
        {
            t.BatchNo = batch;
        }

        if (Clean(Product) is { } product)
        {
            t.Product = product;
        }

        if (Process is not null)
        {
            t.Process = Clean(Process);
        }

        if (Quantity is { } qty)
        {
            t.Quantity = qty;
        }

        if (Clean(Unit) is { } unit)
        {
            t.Unit = unit;
        }

        if (ProductionRecordId is not null)
        {
            t.ProductionRecordId = Clean(ProductionRecordId);
        }

        if (Equipment is not null)
        {
            t.Equipment = Clean(Equipment);
        }

        if (Operator is not null)
        {
            t.Operator = Clean(Operator);
        }

        if (Location is not null)
        {
            t.Location = Clean(Location);
        }

        if (ProducedAt is { } at)
        {
            t.ProducedAt = at;
        }

        if (QualityResult is not null)
        {
            t.QualityResult = TraceDefaults.NormalizeQuality(QualityResult);
        }

        if (Inputs is not null)
        {
            t.Inputs = Inputs.Select((i, n) => new TraceInput
            {
                Sequence = n + 1,
                MaterialCode = Clean(i.MaterialCode),
                MaterialName = i.MaterialName!.Trim(),
                LotNo = Clean(i.LotNo),
                Quantity = i.Quantity ?? 0,
                Uom = Clean(i.Uom),
                Supplier = Clean(i.Supplier),
                SourceTraceId = Clean(i.SourceTraceId)
            }).ToList();
        }

        if (SerialNumbers is not null)
        {
            t.SerialNumbers = SerialNumbers.Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (Events is not null)
        {
            t.Events = Events.Select(e => e.ToEvent(userName)).OrderBy(e => e.At).ToList();
            Renumber(t.Events);
        }

        if (Remarks is not null)
        {
            t.Remarks = Clean(Remarks);
        }
    }

    public static void Renumber(List<TraceEvent> events)
    {
        for (var i = 0; i < events.Count; i++)
        {
            events[i].Sequence = i + 1;
        }
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record TraceInputRequest(
    string? MaterialName,
    string? MaterialCode = null,
    string? LotNo = null,
    double? Quantity = null,
    string? Uom = null,
    string? Supplier = null,
    string? SourceTraceId = null);

public sealed record TraceEventRequest(string? Step, DateTime? At = null, string? By = null, string? Location = null, string? Equipment = null, string? Notes = null)
{
    public TraceEvent ToEvent(string? userName) => new()
    {
        Step = Step!.Trim(),
        At = At ?? DateTime.UtcNow,
        By = SaveTraceRequest.Clean(By) ?? userName,
        Location = SaveTraceRequest.Clean(Location),
        Equipment = SaveTraceRequest.Clean(Equipment),
        Notes = SaveTraceRequest.Clean(Notes)
    };
}

public sealed record RaiseTraceExceptionRequest(string? Description, string? UserName = null);

public sealed record ResolveTraceExceptionRequest(string? Resolution, string? UserName = null);

public sealed record DuplicateTraceRequest(string? BatchNo = null, string? UserName = null);

public sealed record TraceQualityCheckRequest(string? Name, string? Result = null, DateTime? At = null, string? By = null, string? Remarks = null, string? UserName = null);

/// <summary>Document metadata (the file is uploaded to the Media service).</summary>
public sealed record TraceDocumentRequest(string? Name = null, string? FileName = null, string? Url = null, string? Type = null, long? Size = null);

/// <summary>Status menu: Complete, Partial or Exception (Exception also raises an exception with the reason). Auto / empty clears the override.</summary>
public sealed record TraceStatusRequest(string? Status, string? Reason = null, string? UserName = null);

public sealed record TraceDispatchRequest(string? Ref, string? Name = null, double? Qty = null, DateTime? At = null, string? UserName = null);

/// <summary>The coverage strip: each part captured or not, and the share captured.</summary>
public sealed record TraceCoverage(bool Materials, bool Process, bool Quality, bool Output, bool Documents, double Percent)
{
    public static TraceCoverage Of(TraceRecord t)
    {
        var c = TraceDefaults.Coverage(t);
        return new TraceCoverage(c["materials"], c["process"], c["quality"], c["output"], c["documents"], Math.Round(100.0 * c.Values.Count(v => v) / c.Count, 1));
    }
}

public sealed record BulkDeleteTracesRequest(List<string>? Ids, string? UserName = null);

public sealed record TracePageResponse(IReadOnlyList<TraceResponse> Items, long Total, int Page, int PageSize);

/// <summary>The cards: Batches, Traceable (Complete) and its %, Exceptions (open), Lineage Capture (average checkpoint coverage).</summary>
public sealed record TraceSummaryResponse(long Batches, long Traceable, double? TraceablePercent, long Partial, long Exceptions, double? LineageCapture);

public sealed record TraceResponse(
    string Id,
    string TraceId,
    string TraceType,
    string BatchNo,
    string Product,
    string? JobOrderId,
    string? JobOrderNo,
    string? JobName,
    string? Process,
    double Quantity,
    string Unit,
    string QuantityLabel,
    string? ProductionRecordId,
    string? Equipment,
    string? Operator,
    string? Location,
    DateTime? ProducedAt,
    string? QualityResult,
    IReadOnlyList<TraceInput> Inputs,
    IReadOnlyList<string> SerialNumbers,
    IReadOnlyList<TraceEvent> Events,
    IReadOnlyList<TraceException> Exceptions,
    int OpenExceptions,
    IReadOnlyDictionary<string, bool> Checkpoints,
    double LineageCapture,
    string TraceabilityStatus,
    string? Remarks,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    IReadOnlyList<TraceQualityCheck>? QualityChecks = null,
    IReadOnlyList<TraceDocument>? Documents = null,
    IReadOnlyList<TraceDispatch>? Dispatches = null,
    TraceCoverage? Coverage = null,
    string? StatusOverride = null,
    string? StatusOverrideReason = null)
{
    public static TraceResponse From(TraceRecord t) => new(
        t.Id,
        t.TraceId,
        t.TraceType,
        t.BatchNo,
        t.Product,
        t.JobId,
        t.JobOrderNo,
        t.JobName,
        t.Process,
        t.Quantity,
        t.Unit,
        $"{t.Quantity.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture)} {t.Unit}",
        t.ProductionRecordId,
        t.Equipment,
        t.Operator,
        t.Location,
        t.ProducedAt,
        t.QualityResult,
        t.Inputs,
        t.SerialNumbers,
        t.Events,
        t.Exceptions,
        t.Exceptions.Count(e => e.ResolvedAt is null),
        TraceDefaults.Captured(t),
        TraceDefaults.CapturePercent(t),
        TraceDefaults.StatusOf(t),
        t.Remarks,
        t.CreatedBy,
        t.CreatedAt,
        t.UpdatedBy,
        t.UpdatedAt,
        t.QualityChecks,
        t.Documents,
        t.Dispatches,
        TraceCoverage.Of(t),
        t.StatusOverride,
        t.StatusOverrideReason);
}

/// <summary>A node of the genealogy: a lot, the trace behind it (null for a bought-in lot) and the lots it came from / went into.</summary>
public sealed record LineageNode(
    string? TraceId,
    string? Id,
    string LotNo,
    string? Product,
    double? Quantity,
    string? Status,
    IReadOnlyList<LineageNode> Children,
    string? Detail = null);
