using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Maintenance Type screen.</summary>
public abstract record MaintenanceTypeScreenFields : ScreenFields
{
    public bool? Planned { get => Get<bool?>(); set => Set(value); }

    public bool? ApprovalRequired { get => Get<bool?>(); set => Set(value); }

    public bool? CountsAsDowntime { get => Get<bool?>(); set => Set(value); }

    public string? DefaultPriority { get => Get<string?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors) =>
        Text(errors, nameof(DefaultPriority), DefaultPriority, "Default priority", 150);

    internal void Apply(MaintenanceType e)
    {
        if (Has(nameof(Planned)))
        {
            (e.Settings ??= new()).Planning = Planned == false ? "Unplanned" : "Planned";
        }

        if (Has(nameof(ApprovalRequired)))
        {
            (e.Settings ??= new()).RequiresApproval = ApprovalRequired ?? false;
        }

        if (Has(nameof(CountsAsDowntime)))
        {
            (e.Settings ??= new()).RequiresAssetDowntime = CountsAsDowntime ?? false;
        }

        if (Has(nameof(DefaultPriority)))
        {
            (e.Settings ??= new()).DefaultPriority = ScreenText.Named(DefaultPriority, e.Settings.DefaultPriority);
        }
    }

    internal void Fill(MaintenanceType e)
    {
        var settings = e.Settings ?? new MaintenanceTypeSettings();

        Planned = settings.Planning != "Unplanned";
        ApprovalRequired = settings.RequiresApproval;
        CountsAsDowntime = settings.RequiresAssetDowntime;
        DefaultPriority = settings.DefaultPriority?.Name;
    }
}

/// <summary>Work Type screen.</summary>
public abstract record WorkTypeScreenFields : ScreenFields
{
    public string? DefaultPriority { get => Get<string?>(); set => Set(value); }

    public string? RequiredSkill { get => Get<string?>(); set => Set(value); }

    public string? ChecklistCode { get => Get<string?>(); set => Set(value); }

    public bool? PermitRequired { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Text(errors, nameof(DefaultPriority), DefaultPriority, "Default priority", 150);
        Text(errors, nameof(RequiredSkill), RequiredSkill, "Required skill", 150);
        Text(errors, nameof(ChecklistCode), ChecklistCode, "Checklist", 50);
    }

    internal void Apply(WorkType e)
    {
        if (Has(nameof(DefaultPriority)))
        {
            (e.Details ??= new()).DefaultPriority = ScreenText.Named(DefaultPriority, e.Details.DefaultPriority);
        }

        if (Has(nameof(ChecklistCode)))
        {
            e.ChecklistCode = AssetMasterText.TrimOrNull(ChecklistCode);
        }

        if (Has(nameof(PermitRequired)))
        {
            (e.Details ??= new()).RequiresPermit = PermitRequired ?? false;
        }

        if (Has(nameof(RequiredSkill)))
        {
            // The screen shows the first skill; further ones stay unless the skill is cleared.
            var skills = (e.Details ??= new()).RequiredSkills;
            var picked = ScreenText.Named(RequiredSkill, skills.FirstOrDefault(skill => ScreenText.Same(skill.Name, RequiredSkill)));
            e.Details.RequiredSkills = picked is null ? [] : [picked, .. skills.Skip(1).Where(skill => !ScreenText.Same(skill.Name, picked.Name))];
        }
    }

    internal void Fill(WorkType e)
    {
        DefaultPriority = e.Details?.DefaultPriority?.Name;
        RequiredSkill = e.Details?.RequiredSkills.FirstOrDefault()?.Name;
        ChecklistCode = e.ChecklistCode;
        PermitRequired = e.Details?.RequiresPermit ?? false;
    }
}

/// <summary>Failure Code screen.</summary>
public abstract record FailureCodeScreenFields : ScreenFields
{
    public List<string>? AssetCategories { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? Causes { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? Actions { get => Get<List<string>?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Texts(errors, nameof(AssetCategories), AssetCategories, "asset categories");
        Texts(errors, nameof(Causes), Causes, "causes");
        Texts(errors, nameof(Actions), Actions, "actions");
    }

    internal void Apply(FailureCode e)
    {
        if (Has(nameof(AssetCategories)))
        {
            e.AssetCategories = AssetMasterText.CleanOptions(AssetCategories);
        }

        if (Has(nameof(Causes)))
        {
            (e.Classification ??= new()).PossibleCauses = AssetMasterText.CleanOptions(Causes);
        }

        if (Has(nameof(Actions)))
        {
            (e.Classification ??= new()).RecommendedActions = AssetMasterText.CleanOptions(Actions);
        }
    }

    internal void Fill(FailureCode e)
    {
        AssetCategories = e.AssetCategories ?? [];
        Causes = e.Classification?.PossibleCauses ?? [];
        Actions = e.Classification?.RecommendedActions ?? [];
    }
}

/// <summary>Priority and Severity screen.</summary>
public abstract record PrioritySeverityScreenFields : ScreenFields
{
    public List<string>? AppliesTo { get => Get<List<string>?>(); set => Set(value); }

    public double? EscalateAfterHours { get => Get<double?>(); set => Set(value); }

    public bool? NotifyManager { get => Get<bool?>(); set => Set(value); }

    protected virtual string? ResponseTimeText => null;

    protected override void Check(Dictionary<string, string[]> errors)
    {
        // The screen takes the response time as free text; it is turned into minutes when it can be read.
        errors.Remove("ResponseTime");
        Text(errors, "ResponseTime", ResponseTimeText, "Response time", 200);
        Texts(errors, nameof(AppliesTo), AppliesTo, "places");

        if (EscalateAfterHours is <= 0 or > 8760)
        {
            errors[nameof(EscalateAfterHours)] = ["Escalate after must be between 1 and 8760 hours"];
        }
    }

    internal void Apply(PrioritySeverity e)
    {
        if (Has(nameof(AppliesTo)))
        {
            (e.Rules ??= new()).AppliesTo = AssetMasterText.CleanOptions(AppliesTo).Select(area => MaintenanceChoices.MatchOrText(MaintenanceChoices.UsageAreas, area)!).ToList();
        }

        if (Has(nameof(EscalateAfterHours)))
        {
            (e.Rules ??= new()).EscalateAfterHours = EscalateAfterHours;
            e.Rules.EscalationEnabled = EscalateAfterHours is not null;
        }

        if (Has(nameof(NotifyManager)))
        {
            e.NotifyManager = NotifyManager ?? false;
        }
    }

    internal void Fill(PrioritySeverity e)
    {
        AppliesTo = e.Rules?.AppliesTo ?? [];
        EscalateAfterHours = e.Rules?.EscalateAfterHours;
        NotifyManager = e.NotifyManager;
    }
}
