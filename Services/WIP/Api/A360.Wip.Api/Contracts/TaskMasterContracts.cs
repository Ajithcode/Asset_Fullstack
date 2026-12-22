using System.Text.RegularExpressions;
using A360.Wip.Domain.Entities;
using TaskMasterEntity = A360.Wip.Domain.Entities.TaskMaster;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Task Master (task library). Est. Time is sent as EstimatedHours (the dialog's number, e.g. 0.5)
// or EstimatedTime ("HH:mm"); it is stored as minutes and returned in both forms.
// ---------------------------------------------------------------------------------------------

/// <summary>Body of create and update. On create a blank TaskCode gets the next TSK-NNN.</summary>
public sealed record SaveTaskMasterRequest(
    string? TaskCode,
    string? TaskName,
    string? Category,
    string? TaskType,
    string? LinkedAssetTypeId,
    string? LinkedAssetType,
    string? Criticality,
    double? EstimatedHours,
    string? EstimatedTime,
    string? SkillRole,
    string? Description,
    string? Status,
    string? ChecklistMasterId,
    List<JobTemplateChecklistItemDto>? Checklist,
    string? ClientId,
    string? TenantId,
    string? UserName,
    List<string>? Tags = null,
    string? Frequency = null,
    int? TeamSize = null,
    bool? RequiresDowntime = null,
    bool? CaptureOutput = null,
    bool? RequirePhotoEvidence = null,
    bool? RequiresApproval = null,
    bool? PermitRequired = null,
    string? ReferenceDocument = null,
    string? WorkAid = null,
    string? SlaTarget = null,
    double? SlaTargetHours = null,
    List<TaskEscalationDto>? Escalations = null,
    List<string>? Instructions = null,
    List<string>? Ppe = null)
{
    /// <summary>SLA minutes from SlaTarget ("HH:mm") when given, else from SlaTargetHours; null when not sent; -1 when invalid.</summary>
    public int? SlaTargetMinutes()
    {
        if (!string.IsNullOrWhiteSpace(SlaTarget))
        {
            return JobDuration.TryParse(SlaTarget, out var minutes) ? minutes : -1;
        }

        return SlaTargetHours is { } hours ? hours >= 0 ? (int)Math.Round(hours * 60) : -1 : null;
    }

    /// <summary>Minutes from EstimatedTime when given, else from EstimatedHours; null when neither parses.</summary>
    public int? EstimatedMinutes()
    {
        if (!string.IsNullOrWhiteSpace(EstimatedTime))
        {
            return JobDuration.TryParse(EstimatedTime, out var minutes) ? minutes : null;
        }

        return EstimatedHours is { } hours and >= 0 ? (int)Math.Round(hours * 60) : EstimatedHours is null ? 0 : null;
    }

    public void ApplyTo(TaskMasterEntity task)
    {
        task.TaskName = TaskName!.Trim();
        task.Category = Clean(Category) ?? "Maintenance";
        task.TaskType = Clean(TaskType) ?? "Regular";
        task.LinkedAssetTypeId = Clean(LinkedAssetTypeId);
        task.LinkedAssetType = Clean(LinkedAssetType) ?? TaskMasterDefaults.AnyAsset;
        task.Criticality = TaskMasterDefaults.NormalizeCriticality(Criticality) ?? "Medium";
        task.CriticalityRank = TaskMasterDefaults.RankOf(task.Criticality);
        task.EstimatedMinutes = EstimatedMinutes() ?? 0;
        task.SkillRole = Clean(SkillRole);
        task.Description = Clean(Description);
        task.ChecklistMasterId = Clean(ChecklistMasterId);
        task.Checklist = (Checklist ?? [])
            .Select((item, index) => new JobTemplateChecklistItem
            {
                Sequence = item.Sequence ?? index + 1,
                Item = item.Item!.Trim(),
                ResponseType = Clean(item.ResponseType),
                IsMandatory = item.IsMandatory ?? false
            })
            .OrderBy(item => item.Sequence)
            .ToList();

        // Detail tabs: a field left out keeps its stored value (the entity's defaults on create).
        if (Tags is not null) task.Tags = Distinct(Tags);
        task.Frequency = TaskMasterDefaults.NormalizeFrequency(Frequency) ?? task.Frequency;
        if (TeamSize is { } teamSize) task.TeamSize = teamSize;
        if (RequiresDowntime is { } downtime) task.RequiresDowntime = downtime;
        if (CaptureOutput is { } output) task.CaptureOutput = output;
        if (RequirePhotoEvidence is { } photo) task.RequirePhotoEvidence = photo;
        if (RequiresApproval is { } approval) task.RequiresApproval = approval;
        if (PermitRequired is { } permit) task.PermitRequired = permit;
        if (ReferenceDocument is not null) task.ReferenceDocument = Clean(ReferenceDocument);
        if (WorkAid is not null) task.WorkAid = Clean(WorkAid);
        if (SlaTargetMinutes() is { } sla and >= 0) task.SlaTargetMinutes = sla;

        if (Escalations is not null)
        {
            task.Escalations = Escalations
                .Where(e => e is not null)
                .Select((e, index) => e.ToEntity(index + 1))
                .OrderBy(e => e.Level)
                .ToList();
        }

        if (Instructions is not null)
        {
            task.Instructions = Instructions.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).ToList();
        }

        if (Ppe is not null)
        {
            task.Ppe = Ppe.Select(TaskMasterDefaults.NormalizePpe).OfType<string>().Distinct().ToList();
        }
    }

    private static List<string> Distinct(IEnumerable<string> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// One escalation step. Send AfterMinutes + EscalateTo, or just Text as the screen shows it
/// ("+15 mins to Team Lead", "+1 hr to Operations Manager"), which is parsed into them.
/// </summary>
public sealed record TaskEscalationDto(int? Level, int? AfterMinutes, string? EscalateTo, string? Text = null)
{
    private static readonly Regex Pattern = new(
        @"^\+?\s*(?<n>\d+(?:\.\d+)?)\s*(?<unit>m|min|mins|minute|minutes|h|hr|hrs|hour|hours)\s*(?:to\s+(?<to>.+))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static TaskEscalationDto FromEntity(TaskEscalation e) => new(e.Level, e.AfterMinutes, e.EscalateTo, e.Text ?? TextOf(e.AfterMinutes, e.EscalateTo));

    public TaskEscalation ToEntity(int defaultLevel)
    {
        var after = AfterMinutes;
        var to = string.IsNullOrWhiteSpace(EscalateTo) ? null : EscalateTo.Trim();
        var text = string.IsNullOrWhiteSpace(Text) ? null : Text.Trim();

        if (text is not null && Pattern.Match(text) is { Success: true } match)
        {
            var n = double.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            after ??= (int)Math.Round(match.Groups["unit"].Value.StartsWith('h') || match.Groups["unit"].Value.StartsWith('H') ? n * 60 : n);
            to ??= match.Groups["to"].Success ? match.Groups["to"].Value.Trim() : null;
        }

        return new TaskEscalation
        {
            Level = Level ?? defaultLevel,
            AfterMinutes = after,
            EscalateTo = to,
            Text = text ?? TextOf(after, to)
        };
    }

    /// <summary>"+15 mins to Team Lead".</summary>
    public static string? TextOf(int? afterMinutes, string? escalateTo) =>
        afterMinutes is null && escalateTo is null ? null
        : $"+{afterMinutes ?? 0} mins{(escalateTo is null ? string.Empty : $" to {escalateTo}")}";
}

public sealed record UpdateTaskMasterStatusRequest(string? Status, string? UserName);

public sealed record DuplicateTaskMasterRequest(string? TaskCode, string? TaskName, string? UserName);

public sealed record BulkDeleteTaskMastersRequest(List<string>? Ids, string? UserName);

public sealed record TaskMasterResponse(
    string Id,
    string TaskCode,
    string TaskName,
    string Category,
    string TaskType,
    string? LinkedAssetTypeId,
    string LinkedAssetType,
    string Criticality,
    string EstimatedTime,
    double EstimatedHours,
    int EstimatedMinutes,
    string? SkillRole,
    string? Description,
    string? Status,
    string? ChecklistMasterId,
    IReadOnlyList<JobTemplateChecklistItemDto> Checklist,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string Frequency { get; init; } = TaskMasterDefaults.AsPerSchedule;
    public int TeamSize { get; init; } = 1;
    public bool RequiresDowntime { get; init; }
    public bool CaptureOutput { get; init; }
    public bool RequirePhotoEvidence { get; init; }
    public bool RequiresApproval { get; init; }
    public bool PermitRequired { get; init; }
    public string? ReferenceDocument { get; init; }
    public string? WorkAid { get; init; }
    public string SlaTarget { get; init; } = "00:00";
    public double SlaTargetHours { get; init; }
    public int SlaTargetMinutes { get; init; }
    public IReadOnlyList<TaskEscalationDto> Escalations { get; init; } = [];
    public IReadOnlyList<string> Instructions { get; init; } = [];
    public IReadOnlyList<string> Ppe { get; init; } = [];

    public static TaskMasterResponse FromEntity(TaskMasterEntity t) => new(
        t.Id,
        t.TaskCode,
        t.TaskName,
        t.Category,
        t.TaskType,
        t.LinkedAssetTypeId,
        t.LinkedAssetType,
        t.Criticality,
        JobDuration.Format(t.EstimatedMinutes),
        JobDuration.Hours(t.EstimatedMinutes),
        t.EstimatedMinutes,
        t.SkillRole,
        t.Description,
        t.Status,
        t.ChecklistMasterId,
        t.Checklist.Select(c => new JobTemplateChecklistItemDto(c.Sequence, c.Item, c.ResponseType, c.IsMandatory)).ToList(),
        t.ClientId,
        t.TenantId,
        t.CreatedBy,
        t.CreatedAt,
        t.UpdatedBy,
        t.UpdatedAt)
    {
        Tags = t.Tags,
        Frequency = t.Frequency,
        TeamSize = t.TeamSize,
        RequiresDowntime = t.RequiresDowntime,
        CaptureOutput = t.CaptureOutput,
        RequirePhotoEvidence = t.RequirePhotoEvidence,
        RequiresApproval = t.RequiresApproval,
        PermitRequired = t.PermitRequired,
        ReferenceDocument = t.ReferenceDocument,
        WorkAid = t.WorkAid,
        SlaTarget = JobDuration.Format(t.SlaTargetMinutes),
        SlaTargetHours = JobDuration.Hours(t.SlaTargetMinutes),
        SlaTargetMinutes = t.SlaTargetMinutes,
        Escalations = t.Escalations.Select(TaskEscalationDto.FromEntity).ToList(),
        Instructions = t.Instructions,
        Ppe = t.Ppe
    };
}

public sealed record TaskMasterPageResponse(IReadOnlyList<TaskMasterResponse> Items, long TotalCount, int Page, int PageSize);
