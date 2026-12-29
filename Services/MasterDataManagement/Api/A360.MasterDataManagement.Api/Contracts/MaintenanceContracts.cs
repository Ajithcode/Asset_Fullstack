using System.Text.RegularExpressions;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

// Choices and second tabs of the Maintenance masters (Master Data > Maintenance).

public static class MaintenanceChoices
{
    // Colour swatches on the Maintenance Type form.
    public static readonly string[] TypeColors =
        ["#1E88E5", "#E53935", "#8E24AA", "#039BE5", "#43A047", "#00897B", "#FB8C00", "#FDD835", "#D81B60", "#757575"];

    // Colour swatches on the Priority / Severity form.
    public static readonly string[] LevelColors = ["#E53935", "#FB8C00", "#FDD835", "#43A047", "#1E88E5", "#8E24AA"];

    public static readonly string[] Planning = ["Planned", "Unplanned"];

    public static readonly string[] FailureCategories =
    [
        "Electrical", "Mechanical", "Instrumentation", "Hydraulic", "Pneumatic", "Structural", "Software",
        "Operational", "Environmental", "General"
    ];

    public static readonly string[] DetectionMethods =
        ["Visual Inspection", "Operator Report", "Sensor / Alarm", "Condition Monitoring", "Scheduled Inspection"];

    public static readonly string[] ChecklistTypes =
        ["Inspection", "Maintenance", "Safety", "Audit", "Pre-Use", "Commissioning"];

    public static readonly string[] ChecklistCategories =
    [
        "HVAC", "Power Systems", "Electrical", "Fire Safety", "Elevators", "Plumbing", "Safety", "Fleet",
        "IT & Network", "Building", "General"
    ];

    public static readonly string[] ResponseTypes =
        ["Yes / No", PassFail, "Pass / Fail / N/A", "Number", "Reading", "Text", "Multiple Choice", "Photo", "Signature", "Date"];

    public const string PassFail = "Pass / Fail";

    public static readonly string[] UsageAreas =
        ["Work Orders", "Issues", "Preventive Maintenance", "Service Requests", "Inspections", "Work Requests", "Incidents", "Preventive Schedules"];

    public static readonly string[] EscalationTargets = ["Supervisor", "Manager", "Head of Department", "Administrator"];

    /// <summary>The first matching choice in its standard spelling, else the trimmed text (free entry allowed).</summary>
    public static string? MatchOrText(string[] options, string? value) =>
        PeopleOptions.Match(options, value) ?? AssetMasterText.TrimOrNull(value);

    private static readonly Regex TimePattern = new(
        @"^\s*(\d+(?:\.\d+)?)\s*(m|min|mins|minute|minutes|h|hr|hrs|hour|hours|d|day|days|w|wk|week|weeks)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"30 min", "4 hours", "1.5 hrs", "3 days" or "1 week" in minutes; null when it cannot be read.</summary>
    public static int? ToMinutes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = TimePattern.Match(text);

        if (!match.Success)
        {
            return null;
        }

        var amount = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var unit = char.ToLowerInvariant(match.Groups[2].Value[0]);
        var minutes = unit switch
        {
            'm' => amount,
            'h' => amount * 60,
            'd' => amount * 60 * 24,
            _ => amount * 60 * 24 * 7
        };

        return (int)Math.Round(minutes);
    }
}

// ---- Maintenance Type: Settings ----

public sealed record MaintenanceTypeSettingsDto(
    string? Planning,
    MasterDataReferenceDto? DefaultPriority,
    bool? AllowInPmSchedules,
    bool RequiresApproval,
    bool RequiresFailureCode,
    bool RequiresChecklist,
    bool RequiresAssetDowntime,
    int? DisplayOrder,
    bool IsDefault)
{
    public MaintenanceTypeSettings ToEntity()
    {
        return new MaintenanceTypeSettings
        {
            Planning = PeopleOptions.Match(MaintenanceChoices.Planning, Planning) ?? "Planned",
            DefaultPriority = AssetMasterText.ReferenceOrNull(DefaultPriority),
            AllowInPmSchedules = AllowInPmSchedules ?? true,
            RequiresApproval = RequiresApproval,
            RequiresFailureCode = RequiresFailureCode,
            RequiresChecklist = RequiresChecklist,
            RequiresAssetDowntime = RequiresAssetDowntime,
            DisplayOrder = DisplayOrder,
            IsDefault = IsDefault
        };
    }

    public static MaintenanceTypeSettingsDto? FromEntity(MaintenanceTypeSettings? entity)
    {
        return entity is null
            ? null
            : new MaintenanceTypeSettingsDto(entity.Planning, AssetMasterText.ReferenceDtoOrNull(entity.DefaultPriority),
                entity.AllowInPmSchedules, entity.RequiresApproval, entity.RequiresFailureCode, entity.RequiresChecklist,
                entity.RequiresAssetDowntime, entity.DisplayOrder, entity.IsDefault);
    }
}

// ---- Work Type: Additional Details ----

public sealed record WorkTypeDetailsDto(
    List<MasterDataReferenceDto>? RequiredSkills,
    int? TechniciansRequired,
    MasterDataReferenceDto? DefaultPriority,
    MasterDataReferenceDto? DefaultTaskTemplate,
    MasterDataReferenceDto? DefaultChecklist,
    decimal? EstimatedCost,
    bool IsBillable,
    bool RequiresShutdown,
    bool RequiresPermit,
    string? SafetyInstructions)
{
    public WorkTypeDetails ToEntity()
    {
        return new WorkTypeDetails
        {
            RequiredSkills = PeopleContractText.References(RequiredSkills),
            TechniciansRequired = TechniciansRequired,
            DefaultPriority = AssetMasterText.ReferenceOrNull(DefaultPriority),
            DefaultTaskTemplate = AssetMasterText.ReferenceOrNull(DefaultTaskTemplate),
            DefaultChecklist = AssetMasterText.ReferenceOrNull(DefaultChecklist),
            EstimatedCost = EstimatedCost,
            IsBillable = IsBillable,
            RequiresShutdown = RequiresShutdown,
            RequiresPermit = RequiresPermit,
            SafetyInstructions = AssetMasterText.TrimOrNull(SafetyInstructions)
        };
    }

    public static WorkTypeDetailsDto? FromEntity(WorkTypeDetails? entity)
    {
        return entity is null
            ? null
            : new WorkTypeDetailsDto(
                PeopleContractText.ReferenceDtos(entity.RequiredSkills),
                entity.TechniciansRequired,
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultPriority),
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultTaskTemplate),
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultChecklist),
                entity.EstimatedCost,
                entity.IsBillable,
                entity.RequiresShutdown,
                entity.RequiresPermit,
                entity.SafetyInstructions);
    }
}

// ---- Failure Code: Classification ----

public sealed record FailureCodeClassificationDto(
    List<MasterDataReferenceDto>? AssetTypes,
    string? FailureMode,
    string? DetectionMethod,
    List<string>? PossibleCauses,
    List<string>? RecommendedActions,
    MasterDataReferenceDto? DefaultPriority,
    MasterDataReferenceDto? DefaultWorkType,
    bool RequiresShutdown,
    bool IsSafetyRelated)
{
    public FailureCodeClassification ToEntity()
    {
        return new FailureCodeClassification
        {
            AssetTypes = PeopleContractText.References(AssetTypes),
            FailureMode = AssetMasterText.TrimOrNull(FailureMode),
            DetectionMethod = MaintenanceChoices.MatchOrText(MaintenanceChoices.DetectionMethods, DetectionMethod),
            PossibleCauses = AssetMasterText.CleanOptions(PossibleCauses),
            RecommendedActions = AssetMasterText.CleanOptions(RecommendedActions),
            DefaultPriority = AssetMasterText.ReferenceOrNull(DefaultPriority),
            DefaultWorkType = AssetMasterText.ReferenceOrNull(DefaultWorkType),
            RequiresShutdown = RequiresShutdown,
            IsSafetyRelated = IsSafetyRelated
        };
    }

    public static FailureCodeClassificationDto? FromEntity(FailureCodeClassification? entity)
    {
        return entity is null
            ? null
            : new FailureCodeClassificationDto(
                PeopleContractText.ReferenceDtos(entity.AssetTypes),
                entity.FailureMode,
                entity.DetectionMethod,
                entity.PossibleCauses,
                entity.RecommendedActions,
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultPriority),
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultWorkType),
                entity.RequiresShutdown,
                entity.IsSafetyRelated);
    }
}

// ---- Task Template: Tasks ----

/// <summary>Tasks keep the order they are sent in; Sequence in the response is 1, 2, 3...</summary>
public sealed record TaskTemplateTaskDto(
    string? Id,
    int? Sequence,
    string? Name,
    string? Description,
    int? EstimatedMinutes,
    MasterDataReferenceDto? RequiredSkill,
    MasterDataReferenceDto? Checklist,
    bool? IsMandatory,
    bool RequiresPhoto,
    string? SafetyNote)
{
    /// <summary>The screens' names for EstimatedMinutes and IsMandatory.</summary>
    public int? DurationMinutes { get => EstimatedMinutes; init { EstimatedMinutes ??= value; FromScreen = true; } }

    public bool? IsRequired { get => IsMandatory; init { IsMandatory ??= value; FromScreen = true; } }

    private bool FromScreen { get; init; }

    public static List<TaskTemplateTask> ToEntities(IEnumerable<TaskTemplateTaskDto?>? tasks, IEnumerable<TaskTemplateTask>? existing = null)
    {
        var stored = (existing ?? []).ToList();
        var knownIds = stored.Select(task => task.Id).OfType<string>().ToHashSet();

        return (tasks ?? [])
            .Where(task => task is not null && !string.IsNullOrWhiteSpace(task.Name))
            .Select(task =>
            {
                var known = task!.FromScreen && string.IsNullOrWhiteSpace(task.Id) ? ScreenText.Take(stored, task.Name, entry => entry.Name) : null;

                return known is null ? task : task with
                {
                    Id = known.Id,
                    Description = task.Description ?? known.Description,
                    RequiredSkill = task.RequiredSkill ?? AssetMasterText.ReferenceDtoOrNull(known.RequiredSkill),
                    Checklist = task.Checklist ?? AssetMasterText.ReferenceDtoOrNull(known.Checklist),
                    RequiresPhoto = known.RequiresPhoto,
                    SafetyNote = task.SafetyNote ?? known.SafetyNote
                };
            })
            .Select(task => new TaskTemplateTask
            {
                Id = AssetMasterText.KeepOrNewId(task.Id, knownIds),
                Name = task.Name!.Trim(),
                Description = AssetMasterText.TrimOrNull(task.Description),
                EstimatedMinutes = task.EstimatedMinutes,
                RequiredSkill = AssetMasterText.ReferenceOrNull(task.RequiredSkill),
                Checklist = AssetMasterText.ReferenceOrNull(task.Checklist),
                IsMandatory = task.IsMandatory ?? true,
                RequiresPhoto = task.RequiresPhoto,
                SafetyNote = AssetMasterText.TrimOrNull(task.SafetyNote)
            })
            .ToList();
    }

    public static List<TaskTemplateTaskDto> FromEntities(IEnumerable<TaskTemplateTask>? tasks)
    {
        return (tasks ?? [])
            .Select((task, index) => new TaskTemplateTaskDto(
                task.Id,
                index + 1,
                task.Name,
                task.Description,
                task.EstimatedMinutes,
                AssetMasterText.ReferenceDtoOrNull(task.RequiredSkill),
                AssetMasterText.ReferenceDtoOrNull(task.Checklist),
                task.IsMandatory,
                task.RequiresPhoto,
                task.SafetyNote))
            .ToList();
    }
}

// ---- Checklist: Checklist Items ----

/// <summary>Items keep the order they are sent in; Sequence in the response is 1, 2, 3...</summary>
public sealed record ChecklistItemDto(
    string? Id,
    int? Sequence,
    string? Name,
    string? Description,
    string? Section,
    string? ResponseType,
    List<string>? Options,
    string? Unit,
    double? MinValue,
    double? MaxValue,
    bool? IsMandatory,
    bool RequiresPhotoOnFail,
    bool RequiresCommentOnFail)
{
    /// <summary>The screens' name for IsMandatory.</summary>
    public bool? IsRequired { get => IsMandatory; init { IsMandatory ??= value; FromScreen = true; } }

    private bool FromScreen { get; init; }

    public static List<ChecklistItem> ToEntities(IEnumerable<ChecklistItemDto?>? items, IEnumerable<ChecklistItem>? existing = null)
    {
        var stored = (existing ?? []).ToList();
        var knownIds = stored.Select(item => item.Id).OfType<string>().ToHashSet();

        return (items ?? [])
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Name))
            .Select(item =>
            {
                var known = item!.FromScreen && string.IsNullOrWhiteSpace(item.Id) ? ScreenText.Take(stored, item.Name, entry => entry.Name) : null;

                return known is null ? item : item with
                {
                    Id = known.Id,
                    Description = item.Description ?? known.Description,
                    Section = item.Section ?? known.Section,
                    Options = item.Options ?? known.Options,
                    Unit = item.Unit ?? known.Unit,
                    MinValue = item.MinValue ?? known.MinValue,
                    MaxValue = item.MaxValue ?? known.MaxValue,
                    RequiresPhotoOnFail = known.RequiresPhotoOnFail,
                    RequiresCommentOnFail = known.RequiresCommentOnFail
                };
            })
            .Select(item =>
            {
                var responseType = PeopleOptions.Match(MaintenanceChoices.ResponseTypes, item.ResponseType) ?? MaintenanceChoices.PassFail;
                var isReading = responseType == "Reading";

                return new ChecklistItem
                {
                    Id = AssetMasterText.KeepOrNewId(item.Id, knownIds),
                    Name = item.Name!.Trim(),
                    Description = AssetMasterText.TrimOrNull(item.Description),
                    Section = AssetMasterText.TrimOrNull(item.Section),
                    ResponseType = responseType,
                    Options = responseType == "Multiple Choice" ? AssetMasterText.CleanOptions(item.Options) : [],
                    Unit = isReading ? AssetMasterText.TrimOrNull(item.Unit) : null,
                    MinValue = isReading ? item.MinValue : null,
                    MaxValue = isReading ? item.MaxValue : null,
                    IsMandatory = item.IsMandatory ?? true,
                    RequiresPhotoOnFail = item.RequiresPhotoOnFail,
                    RequiresCommentOnFail = item.RequiresCommentOnFail
                };
            })
            .ToList();
    }

    public static List<ChecklistItemDto> FromEntities(IEnumerable<ChecklistItem>? items)
    {
        return (items ?? [])
            .Select((item, index) => new ChecklistItemDto(
                item.Id,
                index + 1,
                item.Name,
                item.Description,
                item.Section,
                // Records saved with the earlier spelling ("Pass/Fail") are shown in the listed one.
                MaintenanceChoices.MatchOrText(MaintenanceChoices.ResponseTypes, item.ResponseType),
                item.Options,
                item.Unit,
                item.MinValue,
                item.MaxValue,
                item.IsMandatory,
                item.RequiresPhotoOnFail,
                item.RequiresCommentOnFail))
            .ToList();
    }
}

// ---- Priority / Severity: Usage Rules ----

public sealed record PrioritySeverityRulesDto(
    int? Level,
    List<string>? AppliesTo,
    string? ResolutionTime,
    bool EscalationEnabled,
    double? EscalateAfterHours,
    string? EscalateTo,
    bool NotifyOnCreate,
    bool RequiresApproval,
    bool IsDefault)
{
    public PrioritySeverityRules ToEntity()
    {
        return new PrioritySeverityRules
        {
            Level = Level,
            AppliesTo = AssetMasterText.CleanOptions(AppliesTo)
                .Select(area => PeopleOptions.Match(MaintenanceChoices.UsageAreas, area) ?? area)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            ResolutionTime = AssetMasterText.TrimOrNull(ResolutionTime),
            EscalationEnabled = EscalationEnabled,
            EscalateAfterHours = EscalationEnabled ? EscalateAfterHours : null,
            EscalateTo = EscalationEnabled ? MaintenanceChoices.MatchOrText(MaintenanceChoices.EscalationTargets, EscalateTo) : null,
            NotifyOnCreate = NotifyOnCreate,
            RequiresApproval = RequiresApproval,
            IsDefault = IsDefault
        };
    }

    public static PrioritySeverityRulesDto? FromEntity(PrioritySeverityRules? entity)
    {
        return entity is null
            ? null
            : new PrioritySeverityRulesDto(entity.Level, entity.AppliesTo, entity.ResolutionTime, entity.EscalationEnabled,
                entity.EscalateAfterHours, entity.EscalateTo, entity.NotifyOnCreate, entity.RequiresApproval, entity.IsDefault);
    }
}
