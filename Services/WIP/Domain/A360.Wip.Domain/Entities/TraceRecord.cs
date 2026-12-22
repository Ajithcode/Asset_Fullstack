using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A trace (e.g. TRC-2026-0058) of a batch / lot (BATCH-0148, Air Filter Unit, JO-000783, Assembly, 2,340 units) and its
/// lineage: the input lots it was made from (each may point at the trace of that lot, giving the genealogy), serial
/// numbers, process events, the line / equipment and operator, the quality result and any exceptions.
/// Traceability Status is worked out: Exception while an exception is open or quality failed, Complete when every
/// lineage checkpoint is captured, Partial otherwise.
/// </summary>
[BsonIgnoreExtraElements]
public class TraceRecord : BaseEntity
{
    /// <summary>TRC-YYYY-NNNN.</summary>
    [BsonElement("trace_id")]
    public string TraceId { get; set; } = null!;

    /// <summary>Batch Trace, Lot Trace, Serial Trace, Material Trace.</summary>
    [BsonElement("trace_type")]
    public string TraceType { get; set; } = TraceDefaults.DefaultType;

    [BsonElement("batch_no")]
    public string BatchNo { get; set; } = null!;

    [BsonElement("product")]
    public string Product { get; set; } = null!;

    [BsonElement("job_id")]
    public string? JobId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("job_name")]
    public string? JobName { get; set; }

    [BsonElement("process")]
    public string? Process { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("unit")]
    public string Unit { get; set; } = "Units";

    [BsonElement("production_record_id")]
    public string? ProductionRecordId { get; set; }

    /// <summary>Line / equipment the batch ran on.</summary>
    [BsonElement("equipment")]
    public string? Equipment { get; set; }

    [BsonElement("operator")]
    public string? Operator { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("produced_at")]
    public DateTime? ProducedAt { get; set; }

    /// <summary>Pass, Fail or Pending; null until inspected.</summary>
    [BsonElement("quality_result")]
    public string? QualityResult { get; set; }

    [BsonElement("inputs")]
    public List<TraceInput> Inputs { get; set; } = [];

    [BsonElement("serial_numbers")]
    public List<string> SerialNumbers { get; set; } = [];

    [BsonElement("events")]
    public List<TraceEvent> Events { get; set; } = [];

    [BsonElement("exceptions")]
    public List<TraceException> Exceptions { get; set; } = [];

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    [BsonElement("quality_checks")]
    public List<TraceQualityCheck> QualityChecks { get; set; } = [];

    [BsonElement("documents")]
    public List<TraceDocument> Documents { get; set; } = [];

    /// <summary>Where the batch went (shipments, downstream use outside WIP); shown in the forward lineage.</summary>
    [BsonElement("dispatches")]
    public List<TraceDispatch> Dispatches { get; set; } = [];

    /// <summary>Complete, Partial or Exception set from the status menu; null = worked out (see TraceDefaults.StatusOf).</summary>
    [BsonElement("status_override")]
    public string? StatusOverride { get; set; }

    [BsonElement("status_override_reason")]
    public string? StatusOverrideReason { get; set; }

    [BsonElement("status_override_by")]
    public string? StatusOverrideBy { get; set; }

    [BsonElement("status_override_at")]
    public DateTime? StatusOverrideAt { get; set; }
}

[BsonIgnoreExtraElements]
public class TraceQualityCheck
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Pass, Fail or Pending.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = "Pending";

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

/// <summary>A compliance document (certificate, inspection report); the file is stored by the Media service.</summary>
[BsonIgnoreExtraElements]
public class TraceDocument
{
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("url")]
    public string? Url { get; set; }

    /// <summary>e.g. Certificate, Inspection Report, COA, Other.</summary>
    [BsonElement("type")]
    public string? Type { get; set; }

    [BsonElement("size")]
    public long? Size { get; set; }

    [BsonElement("uploaded_by")]
    public string? UploadedBy { get; set; }

    [BsonElement("uploaded_at")]
    public DateTime UploadedAt { get; set; }
}

[BsonIgnoreExtraElements]
public class TraceDispatch
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    /// <summary>Shipment / delivery / downstream reference, e.g. SHP-2201.</summary>
    [BsonElement("ref")]
    public string Ref { get; set; } = null!;

    [BsonElement("name")]
    public string? Name { get; set; }

    [BsonElement("qty")]
    public double Qty { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }
}

[BsonIgnoreExtraElements]
public class TraceInput
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("material_code")]
    public string? MaterialCode { get; set; }

    [BsonElement("material_name")]
    public string MaterialName { get; set; } = null!;

    [BsonElement("lot_no")]
    public string? LotNo { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("supplier")]
    public string? Supplier { get; set; }

    /// <summary>The trace of the input lot, when it was made here (links the genealogy).</summary>
    [BsonElement("source_trace_id")]
    public string? SourceTraceId { get; set; }
}

[BsonIgnoreExtraElements]
public class TraceEvent
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    /// <summary>e.g. Material Issued, Assembly Started, Inspection, Packed, Dispatched.</summary>
    [BsonElement("step")]
    public string Step { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("equipment")]
    public string? Equipment { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

[BsonIgnoreExtraElements]
public class TraceException
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = null!;

    [BsonElement("raised_by")]
    public string? RaisedBy { get; set; }

    [BsonElement("raised_at")]
    public DateTime RaisedAt { get; set; }

    [BsonElement("resolved_by")]
    public string? ResolvedBy { get; set; }

    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolution")]
    public string? Resolution { get; set; }
}

public static class TraceStatuses
{
    public const string Complete = "Complete";
    public const string Partial = "Partial";
    public const string Exception = "Exception";

    public static readonly string[] All = [Complete, Partial, Exception];
}

public static class TraceDefaults
{
    public const string Prefix = "TRC-";
    public const string DefaultType = "Batch Trace";
    public const string DefaultProcess = "Assembly";

    public static readonly string[] Types = ["Batch Trace", "Lot Trace", "Serial Trace", "Material Trace"];

    public static readonly string[] QualityResults = ["Pass", "Fail", "Pending"];

    public static readonly string[] DocumentTypes = ["Certificate", "Inspection Report", "Test Report", "COA", "Other"];

    public static readonly string[] QualityCheckNames = ["Visual Inspection", "Dimensional Check", "Functional Test", "Final QC"];

    /// <summary>The lineage checkpoints whose capture makes a trace Complete.</summary>
    public static readonly string[] Checkpoints = ["Job Order", "Process", "Input Materials", "Equipment / Line", "Operator", "Quality Result"];

    public static string? NormalizeType(string? value) =>
        Types.FirstOrDefault(t => string.Equals(t, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? NormalizeQuality(string? value) =>
        QualityResults.FirstOrDefault(q => string.Equals(q, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Which checkpoints are captured: job, process, inputs (each with a lot no.), equipment, operator, a Pass / Fail result.</summary>
    public static IReadOnlyDictionary<string, bool> Captured(TraceRecord t) => new Dictionary<string, bool>
    {
        ["Job Order"] = !string.IsNullOrWhiteSpace(t.JobId),
        ["Process"] = !string.IsNullOrWhiteSpace(t.Process),
        ["Input Materials"] = t.Inputs.Count > 0 && t.Inputs.All(i => !string.IsNullOrWhiteSpace(i.LotNo)),
        ["Equipment / Line"] = !string.IsNullOrWhiteSpace(t.Equipment),
        ["Operator"] = !string.IsNullOrWhiteSpace(t.Operator),
        ["Quality Result"] = t.QualityResult is "Pass" or "Fail"
    };

    /// <summary>Overall quality from the checks: Fail if any failed, Pass if all passed, else Pending; null without checks.</summary>
    public static string? QualityOf(IReadOnlyCollection<TraceQualityCheck> checks) =>
        checks.Count == 0 ? null : checks.Any(c => c.Result == "Fail") ? "Fail" : checks.All(c => c.Result == "Pass") ? "Pass" : "Pending";

    /// <summary>The screen's coverage strip.</summary>
    public static IReadOnlyDictionary<string, bool> Coverage(TraceRecord t) => new Dictionary<string, bool>
    {
        ["materials"] = t.Inputs.Count > 0 && t.Inputs.All(i => !string.IsNullOrWhiteSpace(i.LotNo)),
        ["process"] = t.Events.Count > 0,
        ["quality"] = t.QualityChecks.Count > 0 ? t.QualityChecks.All(c => c.Result is "Pass" or "Fail") : t.QualityResult is "Pass" or "Fail",
        ["output"] = t.ProducedAt is not null || !string.IsNullOrWhiteSpace(t.ProductionRecordId),
        ["documents"] = t.Documents.Count > 0
    };

    public static string StatusOf(TraceRecord t) =>
        t.StatusOverride is { } forced && TraceStatuses.All.Contains(forced) ? forced :
        t.Exceptions.Any(e => e.ResolvedAt is null) || t.QualityResult == "Fail"
            ? TraceStatuses.Exception
            : Captured(t).Values.All(v => v) ? TraceStatuses.Complete : TraceStatuses.Partial;

    public static double CapturePercent(TraceRecord t)
    {
        var captured = Captured(t);
        return Math.Round(100.0 * captured.Values.Count(v => v) / captured.Count, 1);
    }
}
