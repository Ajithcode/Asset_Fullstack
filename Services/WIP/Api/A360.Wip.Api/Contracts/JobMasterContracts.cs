using System.Globalization;
using A360.Wip.Domain.Entities;
using JobMasterEntity = A360.Wip.Domain.Entities.JobMaster;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Job Master (Template). Durations (EstimatedDuration, SlaTarget) travel as "HH:mm" text, the
// format of the screen's "00:00 hrs" inputs (hours may exceed 24, e.g. "36:30"); they are stored
// as minutes. Version is server-owned.
// ---------------------------------------------------------------------------------------------

public sealed record JobTemplateTaskDto(
    int? Sequence,
    string? TaskMasterId,
    string? TaskName,
    string? Description,
    int? EstimatedDurationMinutes,
    bool? IsMandatory,
    string? ChecklistMasterId,
    List<JobTemplateChecklistItemDto>? Checklist);

public sealed record JobTemplateChecklistItemDto(int? Sequence, string? Item, string? ResponseType, bool? IsMandatory);

public sealed record JobTemplateResourceDto(
    string? ResourceMasterId,
    string? ResourceName,
    string? ResourceType,
    double? Quantity,
    double? EstimatedHours);

public sealed record JobTemplateMaterialDto(
    string? MaterialId,
    string? MaterialCode,
    string? MaterialName,
    double? Quantity,
    string? Unit,
    double? UnitCost);

public sealed record JobTemplateKpiDto(string? KpiMasterId, string? KpiName, double? TargetValue, string? Unit);

public sealed record JobTemplatePermitDto(string? PermitMasterId, string? PermitName, bool? IsMandatory);

public sealed record JobTemplateInstructionDto(int? Sequence, string? Title, string? Content);

public sealed record JobTemplateAttachmentDto(string? FileName, string? FileUrl);

public sealed record JobTemplateApproverDto(int? Level, string? ApproverId, string? ApproverName, string? Role);

public sealed record JobTemplateVersionEntryDto(string Version, string? Status, string? ChangedBy, DateTime ChangedAt, string? Notes);

/// <summary>Body of create and update. On create a blank TemplateCode is given the next JOB-TMP-NNN code.</summary>
public sealed record SaveJobMasterRequest(
    // General: Template Details
    string? TemplateCode,
    string? TemplateName,
    string? Category,
    string? OperationType,
    string? LinkedAssetTypeId,
    string? LinkedAssetType,
    string? JobType,
    string? Description,
    List<string>? Tags,

    // General: Planning & Execution
    string? EstimatedDuration,
    string? SlaTarget,
    string? Priority,
    string? Recurrence,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Status,
    bool? UseAsWorkOrderTemplate,
    bool? AllowAdHocTasks,
    bool? CaptureActuals,

    // Tasks & Checklist
    List<JobTemplateTaskDto>? Tasks,

    // Resources
    List<JobTemplateResourceDto>? Resources,

    // Materials (BOM)
    List<JobTemplateMaterialDto>? Materials,

    // SLA & KPIs
    string? SlaMasterId,
    List<JobTemplateKpiDto>? Kpis,

    // Permits & Compliance
    List<JobTemplatePermitDto>? Permits,
    List<string>? SafetyRequirements,
    string? ComplianceNotes,

    // Instructions
    List<JobTemplateInstructionDto>? Instructions,
    List<JobTemplateAttachmentDto>? Attachments,

    // Approvals & Version
    bool? RequiresApproval,
    List<JobTemplateApproverDto>? Approvers,
    string? VersionNotes,

    // Used only when the caller has no signed-in client / user (direct service calls)
    string? ClientId,
    string? TenantId,
    string? UserName)
{
    /// <summary>Copies every editable field onto the template. Code, status, version and audit fields are set by the endpoint.</summary>
    public void ApplyTo(JobMasterEntity template)
    {
        template.TemplateName = TemplateName!.Trim();
        template.Category = Clean(Category);
        template.OperationType = Clean(OperationType);
        template.LinkedAssetTypeId = Clean(LinkedAssetTypeId);
        template.LinkedAssetType = Clean(LinkedAssetType);
        template.JobType = JobTemplateJobTypes.Normalize(JobType) ?? JobTemplateJobTypes.Standard;
        template.Description = Clean(Description);
        template.Tags = (Tags ?? [])
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        template.EstimatedDurationMinutes = JobDuration.TryParse(EstimatedDuration, out var duration) ? duration : 0;
        template.SlaTargetMinutes = JobDuration.TryParse(SlaTarget, out var sla) ? sla : 0;
        template.Priority = JobTemplatePriorities.Normalize(Priority) ?? "Medium";
        template.Recurrence = Clean(Recurrence) ?? "Non-Recurring";
        template.EffectiveFrom = EffectiveFrom;
        template.EffectiveTo = EffectiveTo;
        template.UseAsWorkOrderTemplate = UseAsWorkOrderTemplate ?? true;
        template.AllowAdHocTasks = AllowAdHocTasks ?? false;
        template.CaptureActuals = CaptureActuals ?? false;

        template.Tasks = (Tasks ?? [])
            .Select((task, index) => new JobTemplateTask
            {
                Sequence = task.Sequence ?? index + 1,
                TaskMasterId = Clean(task.TaskMasterId),
                TaskName = task.TaskName!.Trim(),
                Description = Clean(task.Description),
                EstimatedDurationMinutes = task.EstimatedDurationMinutes,
                IsMandatory = task.IsMandatory ?? true,
                ChecklistMasterId = Clean(task.ChecklistMasterId),
                Checklist = (task.Checklist ?? [])
                    .Select((item, itemIndex) => new JobTemplateChecklistItem
                    {
                        Sequence = item.Sequence ?? itemIndex + 1,
                        Item = item.Item!.Trim(),
                        ResponseType = Clean(item.ResponseType),
                        IsMandatory = item.IsMandatory ?? false
                    })
                    .OrderBy(item => item.Sequence)
                    .ToList()
            })
            .OrderBy(task => task.Sequence)
            .ToList();

        template.Resources = (Resources ?? [])
            .Select(resource => new JobTemplateResource
            {
                ResourceMasterId = Clean(resource.ResourceMasterId),
                ResourceName = resource.ResourceName!.Trim(),
                ResourceType = Clean(resource.ResourceType),
                Quantity = resource.Quantity ?? 1,
                EstimatedHours = resource.EstimatedHours
            })
            .ToList();

        template.Materials = (Materials ?? [])
            .Select(material => new JobTemplateMaterial
            {
                MaterialId = Clean(material.MaterialId),
                MaterialCode = Clean(material.MaterialCode),
                MaterialName = material.MaterialName!.Trim(),
                Quantity = material.Quantity ?? 0,
                Unit = Clean(material.Unit),
                UnitCost = material.UnitCost
            })
            .ToList();

        template.SlaMasterId = Clean(SlaMasterId);
        template.Kpis = (Kpis ?? [])
            .Select(kpi => new JobTemplateKpi
            {
                KpiMasterId = Clean(kpi.KpiMasterId),
                KpiName = kpi.KpiName!.Trim(),
                TargetValue = kpi.TargetValue,
                Unit = Clean(kpi.Unit)
            })
            .ToList();

        template.Permits = (Permits ?? [])
            .Select(permit => new JobTemplatePermit
            {
                PermitMasterId = Clean(permit.PermitMasterId),
                PermitName = permit.PermitName!.Trim(),
                IsMandatory = permit.IsMandatory ?? true
            })
            .ToList();
        template.SafetyRequirements = (SafetyRequirements ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .ToList();
        template.ComplianceNotes = Clean(ComplianceNotes);

        template.Instructions = (Instructions ?? [])
            .Select((instruction, index) => new JobTemplateInstruction
            {
                Sequence = instruction.Sequence ?? index + 1,
                Title = Clean(instruction.Title),
                Content = instruction.Content!.Trim()
            })
            .OrderBy(instruction => instruction.Sequence)
            .ToList();
        template.Attachments = (Attachments ?? [])
            .Select(attachment => new JobTemplateAttachment
            {
                FileName = attachment.FileName!.Trim(),
                FileUrl = attachment.FileUrl!.Trim()
            })
            .ToList();

        template.RequiresApproval = RequiresApproval ?? false;
        template.Approvers = (Approvers ?? [])
            .Select((approver, index) => new JobTemplateApprover
            {
                Level = approver.Level ?? index + 1,
                ApproverId = Clean(approver.ApproverId),
                ApproverName = Clean(approver.ApproverName),
                Role = Clean(approver.Role)
            })
            .OrderBy(approver => approver.Level)
            .ToList();
        template.VersionNotes = Clean(VersionNotes);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record UpdateJobMasterStatusRequest(string? Status, string? Notes, string? UserName);

public sealed record DuplicateJobMasterRequest(string? TemplateCode, string? TemplateName, string? UserName);

public sealed record BulkDeleteJobMastersRequest(List<string>? Ids, string? UserName);

/// <summary>One row of the Job Master (Template) grid.</summary>
public sealed record JobMasterListItemResponse(
    string Id,
    string TemplateCode,
    string TemplateName,
    string? Category,
    string? OperationType,
    string? LinkedAssetTypeId,
    string? LinkedAssetType,
    string JobType,
    string EstimatedDuration,
    double EstimatedDurationHours,
    string SlaTarget,
    double SlaTargetHours,
    string Priority,
    string Version,
    string? Status,
    int TaskCount,
    int ResourceCount,
    int MaterialCount,
    DateTime? CreatedAt,
    DateTime? UpdatedAt)
{
    public static JobMasterListItemResponse FromEntity(JobMasterEntity template) => new(
        template.Id,
        template.TemplateCode,
        template.TemplateName,
        template.Category,
        template.OperationType,
        template.LinkedAssetTypeId,
        template.LinkedAssetType,
        template.JobType,
        JobDuration.Format(template.EstimatedDurationMinutes),
        JobDuration.Hours(template.EstimatedDurationMinutes),
        JobDuration.Format(template.SlaTargetMinutes),
        JobDuration.Hours(template.SlaTargetMinutes),
        template.Priority,
        template.Version,
        template.Status,
        template.Tasks.Count,
        template.Resources.Count,
        template.Materials.Count,
        template.CreatedAt,
        template.UpdatedAt);
}

public sealed record JobMasterPageResponse(
    IReadOnlyList<JobMasterListItemResponse> Items,
    long TotalCount,
    int Page,
    int PageSize);

/// <summary>The right-hand Template Summary panel of the form.</summary>
public sealed record JobTemplateSummaryPanel(
    int TaskCount,
    int ChecklistItemCount,
    int ResourceCount,
    int MaterialCount,
    string SlaTarget,
    string Approvals,
    DateTime? LastUpdated);

/// <summary>A whole template, for the edit form.</summary>
public sealed record JobMasterResponse(
    string Id,
    string TemplateCode,
    string TemplateName,
    string? Category,
    string? OperationType,
    string? LinkedAssetTypeId,
    string? LinkedAssetType,
    string JobType,
    string? Description,
    IReadOnlyList<string> Tags,
    string EstimatedDuration,
    int EstimatedDurationMinutes,
    string SlaTarget,
    int SlaTargetMinutes,
    string Priority,
    string Recurrence,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Status,
    string Version,
    bool UseAsWorkOrderTemplate,
    bool AllowAdHocTasks,
    bool CaptureActuals,
    IReadOnlyList<JobTemplateTaskDto> Tasks,
    IReadOnlyList<JobTemplateResourceDto> Resources,
    IReadOnlyList<JobTemplateMaterialDto> Materials,
    string? SlaMasterId,
    IReadOnlyList<JobTemplateKpiDto> Kpis,
    IReadOnlyList<JobTemplatePermitDto> Permits,
    IReadOnlyList<string> SafetyRequirements,
    string? ComplianceNotes,
    IReadOnlyList<JobTemplateInstructionDto> Instructions,
    IReadOnlyList<JobTemplateAttachmentDto> Attachments,
    bool RequiresApproval,
    IReadOnlyList<JobTemplateApproverDto> Approvers,
    string? VersionNotes,
    IReadOnlyList<JobTemplateVersionEntryDto> VersionHistory,
    JobTemplateSummaryPanel Summary,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static JobMasterResponse FromEntity(JobMasterEntity t) => new(
        t.Id,
        t.TemplateCode,
        t.TemplateName,
        t.Category,
        t.OperationType,
        t.LinkedAssetTypeId,
        t.LinkedAssetType,
        t.JobType,
        t.Description,
        t.Tags,
        JobDuration.Format(t.EstimatedDurationMinutes),
        t.EstimatedDurationMinutes,
        JobDuration.Format(t.SlaTargetMinutes),
        t.SlaTargetMinutes,
        t.Priority,
        t.Recurrence,
        t.EffectiveFrom,
        t.EffectiveTo,
        t.Status,
        t.Version,
        t.UseAsWorkOrderTemplate,
        t.AllowAdHocTasks,
        t.CaptureActuals,
        t.Tasks.Select(task => new JobTemplateTaskDto(
            task.Sequence,
            task.TaskMasterId,
            task.TaskName,
            task.Description,
            task.EstimatedDurationMinutes,
            task.IsMandatory,
            task.ChecklistMasterId,
            task.Checklist
                .Select(item => new JobTemplateChecklistItemDto(item.Sequence, item.Item, item.ResponseType, item.IsMandatory))
                .ToList())).ToList(),
        t.Resources.Select(r => new JobTemplateResourceDto(r.ResourceMasterId, r.ResourceName, r.ResourceType, r.Quantity, r.EstimatedHours)).ToList(),
        t.Materials.Select(m => new JobTemplateMaterialDto(m.MaterialId, m.MaterialCode, m.MaterialName, m.Quantity, m.Unit, m.UnitCost)).ToList(),
        t.SlaMasterId,
        t.Kpis.Select(k => new JobTemplateKpiDto(k.KpiMasterId, k.KpiName, k.TargetValue, k.Unit)).ToList(),
        t.Permits.Select(p => new JobTemplatePermitDto(p.PermitMasterId, p.PermitName, p.IsMandatory)).ToList(),
        t.SafetyRequirements,
        t.ComplianceNotes,
        t.Instructions.Select(i => new JobTemplateInstructionDto(i.Sequence, i.Title, i.Content)).ToList(),
        t.Attachments.Select(a => new JobTemplateAttachmentDto(a.FileName, a.FileUrl)).ToList(),
        t.RequiresApproval,
        t.Approvers.Select(a => new JobTemplateApproverDto(a.Level, a.ApproverId, a.ApproverName, a.Role)).ToList(),
        t.VersionNotes,
        t.VersionHistory.Select(v => new JobTemplateVersionEntryDto(v.Version, v.Status, v.ChangedBy, v.ChangedAt, v.Notes)).ToList(),
        new JobTemplateSummaryPanel(
            t.Tasks.Count,
            t.Tasks.Sum(task => task.Checklist.Count),
            t.Resources.Count,
            t.Materials.Count,
            $"{JobDuration.Format(t.SlaTargetMinutes)} h",
            t.RequiresApproval ? $"{t.Approvers.Count} level(s)" : "Not required",
            t.UpdatedAt ?? t.CreatedAt),
        t.ClientId,
        t.TenantId,
        t.CreatedBy,
        t.CreatedAt,
        t.UpdatedBy,
        t.UpdatedAt);
}

/// <summary>"HH:mm" duration text, as the template form enters it.</summary>
public static class JobDuration
{
    public static bool TryParse(string? text, out int minutes)
    {
        minutes = 0;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Trim().Split(':');

        if (parts.Length == 1)
        {
            // Plain hours, e.g. "4" or "1.5"
            if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var hours) && hours >= 0)
            {
                minutes = (int)Math.Round(hours * 60);
                return true;
            }

            return false;
        }

        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && m is >= 0 and < 60)
        {
            minutes = h * 60 + m;
            return true;
        }

        return false;
    }

    public static string Format(int minutes) =>
        $"{minutes / 60:D2}:{minutes % 60:D2}";

    public static double Hours(int minutes) => Math.Round(minutes / 60.0, 2);
}
