using System.Text.Json.Serialization;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Certification Type screen.</summary>
public abstract record CertificationTypeScreenFields : ScreenFields
{
    public string? IssuingBody { get => Get<string?>(); set => Set(value); }

    public string? StandardCode { get => Get<string?>(); set => Set(value); }

    public List<string>? RequiredDocuments { get => Get<List<string>?>(); set => Set(value); }

    public bool? InspectionRequired { get => Get<bool?>(); set => Set(value); }

    public bool? BlockWhenExpired { get => Get<bool?>(); set => Set(value); }

    public bool? NotifyOwner { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Text(errors, nameof(IssuingBody), IssuingBody, "Issuing body");
        Text(errors, nameof(StandardCode), StandardCode, "Standard", 50);
        Texts(errors, nameof(RequiredDocuments), RequiredDocuments, "documents");
    }

    internal void Apply(CertificationType e)
    {
        if (Has(nameof(IssuingBody)))
        {
            (e.Requirements ??= new()).IssuingAuthority = AssetMasterText.TrimOrNull(IssuingBody);
        }

        if (Has(nameof(StandardCode)))
        {
            e.StandardCode = AssetMasterText.TrimOrNull(StandardCode);
        }

        if (Has(nameof(RequiredDocuments)))
        {
            (e.Requirements ??= new()).RequiredDocuments = AssetMasterText.CleanOptions(RequiredDocuments);
        }

        if (Has(nameof(InspectionRequired)))
        {
            e.InspectionRequired = InspectionRequired ?? false;
        }

        if (Has(nameof(BlockWhenExpired)))
        {
            (e.Settings ??= new()).BlockWhenExpired = BlockWhenExpired ?? false;
        }

        if (Has(nameof(NotifyOwner)))
        {
            e.NotifyOwner = NotifyOwner ?? false;
        }
    }

    internal void Fill(CertificationType e)
    {
        IssuingBody = e.Requirements?.IssuingAuthority;
        StandardCode = e.StandardCode;
        RequiredDocuments = e.Requirements?.RequiredDocuments ?? [];
        InspectionRequired = e.InspectionRequired;
        BlockWhenExpired = e.Settings?.BlockWhenExpired ?? false;
        NotifyOwner = e.NotifyOwner;
    }
}

/// <summary>Permit Type screen.</summary>
public abstract record PermitTypeScreenFields : ScreenFields
{
    public int? ApprovalLevels { get => Get<int?>(); set => Set(value); }

    public List<string>? ApproverRoles { get => Get<List<string>?>(); set => Set(value); }

    public int? MaxExtensionDays { get => Get<int?>(); set => Set(value); }

    public bool? IsolationRequired { get => Get<bool?>(); set => Set(value); }

    public bool? GasTestRequired { get => Get<bool?>(); set => Set(value); }

    public bool? CloseOutInspection { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Texts(errors, nameof(ApproverRoles), ApproverRoles, "approver roles");
        AssetMasterSectionValidation.Range(errors, nameof(ApprovalLevels), ApprovalLevels, 0, 10, "Approval levels");
        NotNegative(errors, nameof(MaxExtensionDays), MaxExtensionDays, "Maximum extension");
    }

    internal void Apply(PermitType e)
    {
        if (Has(nameof(ApprovalLevels)))
        {
            e.ApprovalLevels = ApprovalLevels;
        }

        if (Has(nameof(MaxExtensionDays)))
        {
            e.MaxExtensionDays = MaxExtensionDays;
            (e.Workflow ??= new()).AllowExtension = MaxExtensionDays is > 0;
        }

        if (Has(nameof(IsolationRequired)))
        {
            (e.Workflow ??= new()).RequiresIsolation = IsolationRequired ?? false;
        }

        if (Has(nameof(GasTestRequired)))
        {
            (e.Workflow ??= new()).RequiresGasTest = GasTestRequired ?? false;
        }

        if (Has(nameof(CloseOutInspection)))
        {
            e.CloseOutInspection = CloseOutInspection ?? false;
        }

        if (Has(nameof(ApproverRoles)))
        {
            var workflow = e.Workflow ??= new();
            workflow.ApprovalSteps = AssetMasterText.CleanOptions(ApproverRoles)
                .Select((role, index) => new PermitApprovalStep
                {
                    Order = index + 1,
                    Role = MaintenanceChoices.MatchOrText(ComplianceChoices.ApproverRoles, role)!
                })
                .ToList();
            workflow.RequiresApproval = workflow.ApprovalSteps.Count > 0 || ApprovalLevels is > 0;
        }
    }

    internal void Fill(PermitType e)
    {
        var roles = (e.Workflow?.ApprovalSteps ?? []).OrderBy(step => step.Order).Select(step => step.Role).ToList();

        ApprovalLevels = e.ApprovalLevels ?? roles.Count;
        ApproverRoles = roles;
        MaxExtensionDays = e.MaxExtensionDays;
        IsolationRequired = e.Workflow?.RequiresIsolation ?? false;
        GasTestRequired = e.Workflow?.RequiresGasTest ?? false;
        CloseOutInspection = e.CloseOutInspection;
    }
}

/// <summary>Standard screen.</summary>
public abstract record StandardScreenFields : ScreenFields
{
    public string? Title { get => Get<string?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? PublishedOn { get => Get<DateTime?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? NextReview { get => Get<DateTime?>(); set => Set(value); }

    public string? Url { get => Get<string?>(); set => Set(value); }

    public bool? Mandatory { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Text(errors, nameof(Title), Title, "Title", 500);
        AssetMasterSectionValidation.Url(errors, nameof(Url), Url, "Reference link");
    }

    internal void Apply(Standard e)
    {
        if (Has(nameof(Title)))
        {
            e.Title = AssetMasterText.TrimOrNull(Title);
        }

        if (Has(nameof(PublishedOn)))
        {
            (e.Details ??= new()).PublishedDate = PublishedOn;
        }

        if (Has(nameof(NextReview)))
        {
            (e.Details ??= new()).ReviewDate = NextReview;
        }

        if (Has(nameof(Url)))
        {
            (e.Details ??= new()).ReferenceUrl = AssetMasterText.TrimOrNull(Url);
        }

        if (Has(nameof(Mandatory)))
        {
            e.Mandatory = Mandatory ?? false;
        }
    }

    internal void Fill(Standard e)
    {
        Title = e.Title;
        PublishedOn = e.Details?.PublishedDate;
        NextReview = e.Details?.ReviewDate;
        Url = e.Details?.ReferenceUrl;
        Mandatory = e.Mandatory;
    }
}

/// <summary>Regulation screen.</summary>
public abstract record RegulationScreenFields : ScreenFields
{
    public List<string>? AssetCategories { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? StandardCodes { get => Get<List<string>?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? EffectiveDate { get => Get<DateTime?>(); set => Set(value); }

    public int? ReviewMonths { get => Get<int?>(); set => Set(value); }

    public string? Penalties { get => Get<string?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Texts(errors, nameof(AssetCategories), AssetCategories, "asset categories");
        Texts(errors, nameof(StandardCodes), StandardCodes, "standards");
        Text(errors, nameof(Penalties), Penalties, "Penalties", 2000);
        NotNegative(errors, nameof(ReviewMonths), ReviewMonths, "Review interval");
    }

    internal void Apply(Regulation e)
    {
        if (Has(nameof(AssetCategories)))
        {
            e.AssetCategories = AssetMasterText.CleanOptions(AssetCategories);
        }

        if (Has(nameof(StandardCodes)))
        {
            e.StandardCodes = AssetMasterText.CleanOptions(StandardCodes);
        }

        if (Has(nameof(EffectiveDate)))
        {
            (e.Scope ??= new()).EffectiveDate = EffectiveDate;
        }

        if (Has(nameof(ReviewMonths)))
        {
            e.ReviewMonths = ReviewMonths;
        }

        if (Has(nameof(Penalties)))
        {
            (e.Scope ??= new()).PenaltyNotes = AssetMasterText.TrimOrNull(Penalties);
        }
    }

    internal void Fill(Regulation e)
    {
        AssetCategories = e.AssetCategories ?? [];
        StandardCodes = e.StandardCodes ?? [];
        EffectiveDate = e.Scope?.EffectiveDate;
        ReviewMonths = e.ReviewMonths;
        Penalties = e.Scope?.PenaltyNotes;
    }
}
