using A360.Inspection.Domain.Entities;
using InspectionPlanEntity = A360.Inspection.Domain.Entities.InspectionPlan;

namespace A360.Inspection.Api.Contracts;

/// <summary>Editable fields shared by the create and update requests for InspectionPlan.</summary>
public abstract record InspectionPlanFields
{
    public string? PlanName { get; init; }

    public string? InspectionTypeName { get; init; }

    public string? Category { get; init; }

    public string? Frequency { get; init; }

    public int? AssetCount { get; init; }

    public string? NextDueDate { get; init; }

    public string? InspectorName { get; init; }

    public string? ChecklistCode { get; init; }

    public string? ChecklistName { get; init; }

    public int? LeadTimeDays { get; init; }

    public bool? AutoGenerate { get; init; }

    public bool? IsActive { get; init; }

    public string? InspectionTypeCode { get; init; }

    /// <summary>Start Date (yyyy-MM-dd): the first due date.</summary>
    public string? StartDate { get; init; }

    /// <summary>End Date (optional, yyyy-MM-dd).</summary>
    public string? EndDate { get; init; }

    /// <summary>Applicable Assets: Asset (by asset / asset group), Location (by location / facility), Department (by organization / department) or Custom.</summary>
    public string? ScopeType { get; init; }

    public List<PlanScopeItem>? ScopeItems { get; init; }

    /// <summary>Assign To (a user or team); the same as InspectorName.</summary>
    public string? AssignTo { get; init; }

    public string? Status { get; init; }

    protected void ApplyFields(InspectionPlanEntity plan)
    {
        plan.PlanName = PlanName ?? plan.PlanName;
        // The screens pick the type by name and send the old code back: a new name with an unchanged code means another type.
        if (InspectionTypeName is not null && InspectionTypeName != plan.InspectionTypeName
            && (InspectionTypeCode is null || InspectionTypeCode == plan.InspectionTypeCode))
        {
            plan.InspectionTypeCode = string.Empty;
        }
        else
        {
            plan.InspectionTypeCode = InspectionTypeCode ?? plan.InspectionTypeCode;
        }

        plan.InspectionTypeName = InspectionTypeName ?? plan.InspectionTypeName;
        plan.Category = Category ?? plan.Category;
        plan.Frequency = InspectionScreenValues.Frequency(Frequency) ?? Frequency ?? plan.Frequency;
        plan.AssetCount = AssetCount ?? plan.AssetCount;
        plan.NextDueDate = NextDueDate;
        plan.InspectorName = InspectorName ?? plan.InspectorName;
        plan.ChecklistName = ChecklistName ?? (ChecklistCode is not null && ChecklistCode != plan.ChecklistCode ? string.Empty : plan.ChecklistName);
        plan.ChecklistCode = ChecklistCode ?? plan.ChecklistCode;
        plan.LeadTimeDays = LeadTimeDays ?? plan.LeadTimeDays;
        plan.AutoGenerate = AutoGenerate ?? plan.AutoGenerate;
        plan.IsActive = IsActive ?? plan.IsActive;
        plan.StartDate = StartDate ?? plan.StartDate;
        plan.EndDate = EndDate ?? plan.EndDate;
        plan.ScopeType = InspectionScreenValues.Scope(ScopeType) ?? plan.ScopeType;
        if (ScopeItems is not null)
        {
            plan.ScopeItems = ScopeItems.Where(i => !string.IsNullOrWhiteSpace(i.Code) || !string.IsNullOrWhiteSpace(i.Name)).ToList();
            if (AssetCount is null) plan.AssetCount = plan.ScopeItems.Count;
        }

        plan.InspectorName = AssignTo ?? plan.InspectorName;
        if (IsActive is { } active && Status is null) plan.Status = active ? "Active" : "Inactive";
        plan.NextDueDate = NextDueDate ?? PlanSchedule.NextDue(plan, DateTime.UtcNow.Date) ?? plan.NextDueDate;
    }
}

public sealed record CreateInspectionPlanRequest : InspectionPlanFields
{
    public string? CreatedBy { get; init; }

    public string? ClientId { get; init; }

    public string? TenantId { get; init; }

    public InspectionPlanEntity ToEntity(string planCode)
    {
        var plan = new InspectionPlanEntity
        {
            PlanCode = planCode,
            Status = Status,
            CreatedBy = CreatedBy,
            CreatedAt = DateTime.UtcNow,
            ClientId = ClientId,
            TenantId = TenantId,
            IsDeleted = false
        };

        ApplyFields(plan);
        // The form has a next due date instead of a start date: the plan starts there.
        if (string.IsNullOrWhiteSpace(plan.StartDate) && PlanSchedule.Date(plan.NextDueDate) is { } first) plan.StartDate = PlanSchedule.Text(first);
        if (string.IsNullOrWhiteSpace(plan.ScopeType)) plan.ScopeType = PlanScopeTypes.Asset;
        plan.Status ??= plan.IsActive ? "Active" : "Inactive";
        return plan;
    }
}

public sealed record UpdateInspectionPlanRequest : InspectionPlanFields
{
    public string? UpdatedBy { get; init; }

    public void ApplyTo(InspectionPlanEntity plan)
    {
        ApplyFields(plan);
        plan.Status = Status ?? plan.Status;
        plan.UpdatedBy = UpdatedBy;
        plan.UpdatedAt = DateTime.UtcNow;
    }
}

public sealed record InspectionPlanResponse : AuditResponse
{
    private InspectionPlanResponse(InspectionPlanEntity plan)
        : base(plan)
    {
    }

    public string PlanCode { get; init; } = string.Empty;

    public string PlanName { get; init; } = default!;

    public string InspectionTypeName { get; init; } = default!;

    public string Category { get; init; } = default!;

    public string Frequency { get; init; } = default!;

    public int AssetCount { get; init; }

    public string? NextDueDate { get; init; }

    public string InspectorName { get; init; } = default!;

    public string ChecklistCode { get; init; } = default!;

    public string ChecklistName { get; init; } = default!;

    public int LeadTimeDays { get; init; }

    public bool AutoGenerate { get; init; }

    public bool IsActive { get; init; }

    public string InspectionTypeCode { get; init; } = default!;

    public string? StartDate { get; init; }

    public string? EndDate { get; init; }

    public string ScopeType { get; init; } = default!;

    public List<PlanScopeItem> ScopeItems { get; init; } = default!;

    /// <summary>"3 assets", "2 locations" … as the list shows it.</summary>
    public string ScopeLabel { get; init; } = default!;

    public static InspectionPlanResponse FromEntity(InspectionPlanEntity plan)
    {
        return new InspectionPlanResponse(plan)
        {
            PlanCode = plan.PlanCode,
            PlanName = plan.PlanName,
            InspectionTypeName = plan.InspectionTypeName,
            Category = plan.Category,
            Frequency = plan.Frequency,
            AssetCount = plan.AssetCount,
            NextDueDate = plan.NextDueDate,
            // Blank means nobody is assigned; the screens write "Unassigned" themselves
            InspectorName = "Unassigned".Equals(plan.InspectorName, StringComparison.OrdinalIgnoreCase) ? string.Empty : plan.InspectorName,
            ChecklistCode = plan.ChecklistCode,
            ChecklistName = plan.ChecklistName,
            LeadTimeDays = plan.LeadTimeDays,
            AutoGenerate = plan.AutoGenerate,
            IsActive = plan.IsActive,
            InspectionTypeCode = plan.InspectionTypeCode,
            StartDate = plan.StartDate,
            EndDate = plan.EndDate,
            ScopeType = plan.ScopeType,
            ScopeItems = plan.ScopeItems,
            ScopeLabel = PlanSchedule.ScopeLabel(plan)
        };
    }
}
