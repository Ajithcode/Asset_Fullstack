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
    string? UserName,
    string? Priority = null,
    string? Recurrence = null,
    bool? IsStageBased = null,
    bool? EnforceTaskCompletion = null,
    bool? AutoCreateJobOrder = null,
    bool? RequireMaterialIssue = null,
    bool? CaptureOutput = null,
    bool? RequireQc = null,
    List<string>? Applicability = null,
    string? ApplicabilityOther = null,
    List<string>? Tags = null)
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

        // Planning & behaviour: a field left out keeps its stored value (the entity's defaults on create).
        process.Priority = JobTemplatePriorities.Normalize(Priority) ?? process.Priority;
        process.Recurrence = ProcessMasterDefaults.NormalizeRecurrence(Recurrence) ?? process.Recurrence;
        if (IsStageBased is { } stageBased) process.IsStageBased = stageBased;
        if (EnforceTaskCompletion is { } enforce) process.EnforceTaskCompletion = enforce;
        if (AutoCreateJobOrder is { } autoCreate) process.AutoCreateJobOrder = autoCreate;
        if (RequireMaterialIssue is { } material) process.RequireMaterialIssue = material;
        if (CaptureOutput is { } output) process.CaptureOutput = output;
        if (RequireQc is { } qc) process.RequireQc = qc;

        if (Applicability is not null)
        {
            process.Applicability = Applicability
                .Select(ProcessMasterDefaults.NormalizeApplicability)
                .OfType<string>()
                .Distinct()
                .OrderBy(a => Array.IndexOf(ProcessMasterDefaults.Applicability, a))
                .ToList();
        }

        if (ApplicabilityOther is not null)
        {
            process.ApplicabilityOther = Clean(ApplicabilityOther);
        }

        if (!process.Applicability.Contains("Other"))
        {
            process.ApplicabilityOther = null;
        }

        if (Tags is not null)
        {
            process.Tags = Tags
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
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
    public string Priority { get; init; } = "Medium";
    public string Recurrence { get; init; } = ProcessMasterDefaults.NonRecurring;
    public bool IsStageBased { get; init; }
    public bool EnforceTaskCompletion { get; init; }
    public bool AutoCreateJobOrder { get; init; }
    public bool RequireMaterialIssue { get; init; }
    public bool CaptureOutput { get; init; }
    public bool RequireQc { get; init; }
    public IReadOnlyList<string> Applicability { get; init; } = [];
    public string? ApplicabilityOther { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Sum of the tasks over the process's stages (set by GET /{id}).</summary>
    public int? TotalTasks { get; init; }

    /// <summary>Highest approver level over the process's stages (set by GET /{id}).</summary>
    public int? ApprovalLevels { get; init; }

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
        p.UpdatedAt)
    {
        Priority = p.Priority,
        Recurrence = p.Recurrence,
        IsStageBased = p.IsStageBased,
        EnforceTaskCompletion = p.EnforceTaskCompletion,
        AutoCreateJobOrder = p.AutoCreateJobOrder,
        RequireMaterialIssue = p.RequireMaterialIssue,
        CaptureOutput = p.CaptureOutput,
        RequireQc = p.RequireQc,
        Applicability = p.Applicability,
        ApplicabilityOther = p.ApplicabilityOther,
        Tags = p.Tags
    };
}

public sealed record ProcessMasterPageResponse(IReadOnlyList<ProcessMasterResponse> Items, long TotalCount, int Page, int PageSize);
