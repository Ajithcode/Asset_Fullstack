using A360.Wip.Domain.Entities;
using ProcessMasterEntity = A360.Wip.Domain.Entities.ProcessMaster;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Process Master. Est. Duration and SLA Target are sent in hours (the dialog's numbers, e.g. 1.5);
// they are stored as minutes and returned in hours, minutes and "HH:mm".
// ---------------------------------------------------------------------------------------------

/// <summary>Body of create and update. On create a blank ProcessCode gets the next PRC-NNN and a blank Version gets v1.0.</summary>
public sealed record SaveProcessMasterRequest(
    string? ProcessCode,
    string? ProcessName,
    string? Category,
    string? OperationType,
    string? LinkedAssetTypeId,
    string? LinkedAssetType,
    double? EstimatedDurationHours,
    double? SlaTargetHours,
    string? Version,
    string? Description,
    string? Status,
    string? ClientId,
    string? TenantId,
    string? UserName)
{
    /// <summary>Minutes from hours; 0 when not sent, null when negative.</summary>
    public static int? ToMinutes(double? hours) =>
        hours is null ? 0 : hours >= 0 ? (int)Math.Round(hours.Value * 60) : null;

    public void ApplyTo(ProcessMasterEntity process)
    {
        process.ProcessName = ProcessName!.Trim();
        process.Category = Clean(Category) ?? "Production";
        process.OperationType = Clean(OperationType) ?? "Operation";
        process.LinkedAssetTypeId = Clean(LinkedAssetTypeId);
        process.LinkedAssetType = Clean(LinkedAssetType) ?? ProcessMasterDefaults.AnyAsset;
        process.EstimatedDurationMinutes = ToMinutes(EstimatedDurationHours) ?? 0;
        process.SlaTargetMinutes = ToMinutes(SlaTargetHours) ?? 0;
        process.Description = Clean(Description);
        process.Version = NormalizeVersion(Version) ?? process.Version;
    }

    /// <summary>"2.1" or "v2.1" → "v2.1"; null when blank.</summary>
    public static string? NormalizeVersion(string? value)
    {
        var text = Clean(value);

        if (text is null)
        {
            return null;
        }

        return text.StartsWith('v') || text.StartsWith('V') ? "v" + text[1..].Trim() : "v" + text;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record UpdateProcessMasterStatusRequest(string? Status, string? UserName);

public sealed record DuplicateProcessMasterRequest(string? ProcessCode, string? ProcessName, string? UserName);

public sealed record BulkDeleteProcessMastersRequest(List<string>? Ids, string? UserName);

public sealed record ProcessMasterResponse(
    string Id,
    string ProcessCode,
    string ProcessName,
    string Category,
    string OperationType,
    string? LinkedAssetTypeId,
    string LinkedAssetType,
    double EstimatedDurationHours,
    int EstimatedDurationMinutes,
    string EstimatedDuration,
    double SlaTargetHours,
    int SlaTargetMinutes,
    string SlaTarget,
    int StageCount,
    string Version,
    string? Description,
    string? Status,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static ProcessMasterResponse FromEntity(ProcessMasterEntity p) => new(
        p.Id,
        p.ProcessCode,
        p.ProcessName,
        p.Category,
        p.OperationType,
        p.LinkedAssetTypeId,
        p.LinkedAssetType,
        JobDuration.Hours(p.EstimatedDurationMinutes),
        p.EstimatedDurationMinutes,
        JobDuration.Format(p.EstimatedDurationMinutes),
        JobDuration.Hours(p.SlaTargetMinutes),
        p.SlaTargetMinutes,
        JobDuration.Format(p.SlaTargetMinutes),
        p.StageCount,
        p.Version,
        p.Description,
        p.Status,
        p.ClientId,
        p.TenantId,
        p.CreatedBy,
        p.CreatedAt,
        p.UpdatedBy,
        p.UpdatedAt);
}

public sealed record ProcessMasterPageResponse(IReadOnlyList<ProcessMasterResponse> Items, long TotalCount, int Page, int PageSize);
