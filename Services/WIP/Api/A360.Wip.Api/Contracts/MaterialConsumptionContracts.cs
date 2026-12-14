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
    double? LineCost = null);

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
                    BatchNo = Clean(l.BatchNo)
                })
                .ToList();
        }
    }

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record RejectMaterialConsumptionRequest(string? Reason, string? UserName);

public sealed record PostMaterialConsumptionRequest(string? UserName);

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
    DateTime? UpdatedAt)
{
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
        m.Lines.Select(l => new MaterialConsumptionLineDto(l.MaterialId, l.MaterialCode, l.MaterialName, l.Quantity, l.Uom, l.UnitCost, l.BatchNo, l.Sequence, l.LineCost)).ToList(),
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
        m.UpdatedAt);
}

public sealed record MaterialConsumptionPageResponse(IReadOnlyList<MaterialConsumptionResponse> Items, long TotalCount, int Page, int PageSize);
