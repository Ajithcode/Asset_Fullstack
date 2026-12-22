using A360.Wip.Domain.Entities;
using MaterialConsumptionEntity = A360.Wip.Domain.Entities.MaterialConsumption;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Material Consumption. The Record Consumption dialog sends one material (MaterialName / Quantity /
// UnitCost); the record page can send several as Lines instead. Costs are in AED.
// ---------------------------------------------------------------------------------------------

public sealed record MaterialConsumptionLineDto(
    string? MaterialId,
    string? MaterialCode,
    string? MaterialName,
    double? Quantity,
    string? Uom,
    double? UnitCost,
    string? BatchNo,
    int? Sequence = null,
    double? LineCost = null,
    double? PlannedQuantity = null,
    string? Remarks = null,
    double? InventoryAfter = null);

/// <summary>
/// Body of create and update. Lines, when sent, replace every material; otherwise the single Material* fields
/// make one line. On update, a field left null keeps its value ("" clears it).
/// </summary>
public sealed record SaveMaterialConsumptionRequest(
    string? JobOrderId,
    string? ProcessMasterId,
    string? ProcessName,
    string? StageId,
    string? StageName,
    string? LocationId,
    string? LocationName,
    string? ConsumedById,
    string? ConsumedByName,
    string? IssueType,
    string? MaterialId,
    string? MaterialCode,
    string? MaterialName,
    double? Quantity,
    string? Uom,
    double? UnitCost,
    List<MaterialConsumptionLineDto>? Lines,
    DateTime? ConsumedOn,
    string? Remarks,
    string? TaskId,
    string? ClientId,
    string? TenantId,
    string? UserName)
{
    /// <summary>The materials this request sets, or null when it sends none (update keeps the current ones).</summary>
    public IReadOnlyList<MaterialConsumptionLineDto>? RequestedLines()
    {
        if (Lines is not null)
        {
            return Lines;
        }

        if (string.IsNullOrWhiteSpace(MaterialName) && string.IsNullOrWhiteSpace(MaterialId))
        {
            return null;
        }

        return [new MaterialConsumptionLineDto(MaterialId, MaterialCode, MaterialName, Quantity ?? 1, Uom, UnitCost ?? 0, null)];
    }

    public void ApplyTo(MaterialConsumptionEntity record)
    {
        if (ProcessMasterId is not null) record.ProcessMasterId = Clean(ProcessMasterId);
        if (ProcessName is not null) record.ProcessName = Clean(ProcessName);
        if (StageId is not null) record.StageId = Clean(StageId);
        if (StageName is not null) record.StageName = Clean(StageName);
        if (LocationId is not null) record.LocationId = Clean(LocationId);
        if (LocationName is not null) record.LocationName = Clean(LocationName);
        if (ConsumedById is not null) record.ConsumedById = Clean(ConsumedById);
        if (ConsumedByName is not null) record.ConsumedByName = Clean(ConsumedByName);
        if (TaskId is not null) record.TaskId = Clean(TaskId);
        if (Remarks is not null) record.Remarks = Clean(Remarks);
        if (ConsumedOn is not null) record.ConsumedOn = ConsumedOn.Value.ToUniversalTime();
        record.IssueType = MaterialConsumptionDefaults.IssueTypes
            .FirstOrDefault(t => string.Equals(t, IssueType?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? record.IssueType;

        if (RequestedLines() is { } lines)
        {
            record.Lines = lines
                .Select(l => new MaterialConsumptionLine
                {
                    MaterialId = Clean(l.MaterialId),
                    MaterialCode = Clean(l.MaterialCode),
                    MaterialName = (Clean(l.MaterialName) ?? Clean(l.MaterialCode) ?? Clean(l.MaterialId))!,
                    Quantity = l.Quantity ?? 0,
                    Uom = Clean(l.Uom),
                    UnitCost = l.UnitCost ?? 0,
                    BatchNo = Clean(l.BatchNo),
                    PlannedQuantity = l.PlannedQuantity,
                    Remarks = Clean(l.Remarks)
                })
                .ToList();
        }
    }

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record RejectMaterialConsumptionRequest(string? Reason, string? UserName);

public sealed record PostMaterialConsumptionRequest(string? UserName, string? Remarks = null);

/// <summary>Body of /approve, /issue and /reopen (Reason for reopen).</summary>
public sealed record MaterialConsumptionActionRequest(string? Remarks = null, string? Reason = null, string? UserName = null);

/// <summary>Reverse a posted record. Lines: which materials and how much (all lines, full quantity, when omitted).</summary>
public sealed record ReverseMaterialConsumptionRequest(string? Reason, List<ReverseMaterialConsumptionLine>? Lines = null, string? UserName = null);

/// <summary>Sequence (or MaterialCode) of the posted line, and the quantity to return (the full line when null).</summary>
public sealed record ReverseMaterialConsumptionLine(int? Sequence, string? MaterialCode, double? Quantity);

public sealed record MaterialConsumptionWorkflowStep(string Step, bool Done, DateTime? At, string? By);

public sealed record BulkDeleteMaterialConsumptionsRequest(List<string>? Ids, string? UserName);

/// <summary>A record. JobOrderLabel is e.g. "JO-000784 – Conveyor Changeover"; ProcessStageLabel e.g. "Production / Execute Work".</summary>
public sealed record MaterialConsumptionResponse(
    string Id,
    string? ConsumptionRef,
    string? JobOrderId,
    string? JobOrderNo,
    string? JobOrderName,
    string? JobOrderLabel,
    string? ProcessMasterId,
    string? ProcessName,
    string? StageId,
    string? StageName,
    string? ProcessStageLabel,
    string? LocationId,
    string? LocationName,
    string? AssetId,
    string? AssetName,
    string? ConsumedById,
    string? ConsumedByName,
    string IssueType,
    DateTime? ConsumedOn,
    string? Remarks,
    int MaterialCount,
    IReadOnlyList<MaterialConsumptionLineDto> Lines,
    double TotalQuantity,
    double TotalCost,
    string Currency,
    string? Status,
    string? PostedBy,
    DateTime? PostedAt,
    string? RejectedBy,
    DateTime? RejectedAt,
    string? RejectionReason,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ApprovedBy = null,
    DateTime? ApprovedAt = null,
    string? IssuedBy = null,
    DateTime? IssuedAt = null,
    IReadOnlyList<MaterialConsumptionWorkflowStep>? Workflow = null,
    string? ReversedById = null,
    DateTime? ReversedAt = null,
    string? ReversalReason = null,
    string? ReversalOfId = null,
    string? ProductName = null,
    double? PlannedOutputQty = null,
    string? PlannedOutputUom = null,
    double? PlannedCost = null,
    double? CostVariance = null,
    double? CostVariancePercent = null)
{
    /// <summary>With the job: product, planned output, and planned cost (BOM qty x unit cost) with the variance against it.</summary>
    public static MaterialConsumptionResponse FromEntity(MaterialConsumptionEntity m, JobOrder? job)
    {
        var r = FromEntity(m);
        if (job is null) return r;

        double? planned = null;
        foreach (var line in m.Lines)
        {
            var bom = job.Materials.FirstOrDefault(x => (line.MaterialId is not null && x.MaterialId == line.MaterialId)
                || (line.MaterialCode is not null && string.Equals(x.MaterialCode, line.MaterialCode, StringComparison.OrdinalIgnoreCase)));
            var qty = line.PlannedQuantity ?? (bom is null ? null : bom.Quantity * Math.Max(1, job.PlannedQuantity ?? 1));
            if (qty is null) continue;
            planned = (planned ?? 0) + qty.Value * (bom?.UnitCost ?? line.UnitCost);
        }

        planned = planned is null ? null : Math.Round(planned.Value, 2);
        var variance = planned is null ? (double?)null : Math.Round(m.TotalCost - planned.Value, 2);

        return r with
        {
            ProductName = job.ProductName ?? job.JobName,
            PlannedOutputQty = job.PlannedQuantity,
            PlannedOutputUom = job.Uom,
            PlannedCost = planned,
            CostVariance = variance,
            CostVariancePercent = planned is > 0 ? Math.Round(100 * variance!.Value / planned.Value, 2) : null
        };
    }

    public static MaterialConsumptionResponse FromEntity(MaterialConsumptionEntity m) => new(
        m.Id,
        m.ConsumptionRef,
        m.JobId,
        m.JobOrderNo,
        m.JobOrderName,
        m.JobOrderNo is null ? null : m.JobOrderName is null ? m.JobOrderNo : $"{m.JobOrderNo} – {m.JobOrderName}",
        m.ProcessMasterId,
        m.ProcessName,
        m.StageId,
        m.StageName,
        string.Join(" / ", new[] { m.ProcessName, m.StageName }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } label ? label : null,
        m.LocationId,
        m.LocationName,
        m.AssetId,
        m.AssetName,
        m.ConsumedById,
        m.ConsumedByName,
        m.IssueType,
        m.ConsumedOn ?? m.CreatedAt,
        m.Remarks,
        m.Lines.Count,
        m.Lines.Select(l => new MaterialConsumptionLineDto(l.MaterialId, l.MaterialCode, l.MaterialName, l.Quantity, l.Uom, l.UnitCost, l.BatchNo, l.Sequence, l.LineCost,
            l.PlannedQuantity, l.Remarks, l.InventoryAfter)).ToList(),
        m.TotalQuantity,
        m.TotalCost,
        m.Currency,
        m.Status,
        m.PostedBy,
        m.PostedAt,
        m.RejectedBy,
        m.RejectedAt,
        m.RejectionReason,
        m.ClientId,
        m.TenantId,
        m.CreatedBy,
        m.CreatedAt,
        m.UpdatedBy,
        m.UpdatedAt,
        m.ApprovedBy,
        m.ApprovedAt,
        m.IssuedBy,
        m.IssuedAt,
        [
            new("Requested", true, m.CreatedAt, m.CreatedBy),
            new("Approved", m.ApprovedAt is not null || m.Status == MaterialConsumptionStatuses.Posted, m.ApprovedAt, m.ApprovedBy),
            new("Issued", m.IssuedAt is not null || m.Status == MaterialConsumptionStatuses.Posted, m.IssuedAt, m.IssuedBy),
            new("Posted", m.Status == MaterialConsumptionStatuses.Posted, m.PostedAt, m.PostedBy)
        ],
        m.ReversedById,
        m.ReversedAt,
        m.ReversalReason,
        m.ReversalOfId);
}

public sealed record MaterialConsumptionPageResponse(IReadOnlyList<MaterialConsumptionResponse> Items, long TotalCount, int Page, int PageSize);
