using A360.MasterDataManagement.Domain.ValueObjects;
using CertificationTypeEntity = A360.MasterDataManagement.Domain.Entities.CertificationType;

namespace A360.MasterDataManagement.Api.Contracts;

public static class CertificationApplicability
{
    public static readonly string[] All = ["Asset", "Vendor", "People"];

    /// <summary>Returns the matching value in its standard spelling, or null when it is not one of <see cref="All"/>.</summary>
    public static string? Normalize(string? value)
    {
        return All.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Keeps the known values, in standard spelling and <see cref="All"/> order, without repeats.</summary>
    public static List<string> NormalizeAll(IEnumerable<string>? values)
    {
        var given = (values ?? []).Select(Normalize).ToHashSet();

        return All.Where(given.Contains).ToList();
    }
}

/// <summary>Dropdown choices for the Certification Type form; Category and Verification Method also take typed values.</summary>
public static class CertificationTypeChoices
{
    public static readonly string[] Categories =
    [
        "Management System", "Environmental", "Health & Safety", "Quality", "Calibration", "Safety",
        "Electrical", "Regulatory", "Statutory", "Personnel", "Training", "Other"
    ];

    public static readonly string[] VerificationMethods = ["Audit", "Inspection", "Test", "Exam", "Document Review", "Training"];

    public static readonly string[] NotifyRoles = ["Holder", "Manager", "Compliance Officer", "Vendor Contact"];

    public const int DefaultValidityMonths = 12;
    public const int DefaultRenewalReminderDays = 30;
}

public sealed record CertificationTypeRequirementsDto(
    string? IssuingAuthority,
    bool AccreditationRequired,
    bool DocumentRequired,
    List<string>? RequiredDocuments,
    string? VerificationMethod,
    List<MasterDataReferenceDto>? Prerequisites,
    double? TrainingHours,
    double? MinimumExperienceYears,
    bool IsMandatory,
    string? RequirementNotes)
{
    public CertificationTypeRequirements ToEntity() => new()
    {
        IssuingAuthority = AssetMasterText.TrimOrNull(IssuingAuthority),
        AccreditationRequired = AccreditationRequired,
        DocumentRequired = DocumentRequired,
        RequiredDocuments = AssetMasterText.CleanOptions(RequiredDocuments),
        VerificationMethod = MaintenanceChoices.MatchOrText(CertificationTypeChoices.VerificationMethods, VerificationMethod),
        Prerequisites = PeopleContractText.References(Prerequisites),
        TrainingHours = TrainingHours,
        MinimumExperienceYears = MinimumExperienceYears,
        IsMandatory = IsMandatory,
        RequirementNotes = AssetMasterText.TrimOrNull(RequirementNotes)
    };

    public static CertificationTypeRequirementsDto? FromEntity(CertificationTypeRequirements? entity) => entity is null ? null : new(
        entity.IssuingAuthority, entity.AccreditationRequired, entity.DocumentRequired, entity.RequiredDocuments,
        entity.VerificationMethod, PeopleContractText.ReferenceDtos(entity.Prerequisites), entity.TrainingHours,
        entity.MinimumExperienceYears, entity.IsMandatory, entity.RequirementNotes);
}

public sealed record CertificationTypeSettingsDto(
    bool RenewalRequired,
    bool SendRenewalReminders,
    List<string>? Notify,
    int? GracePeriodDays,
    bool BlockWhenExpired,
    bool RequiresApproval,
    int? DisplayOrder,
    string? Notes)
{
    public CertificationTypeSettings ToEntity() => new()
    {
        RenewalRequired = RenewalRequired,
        SendRenewalReminders = SendRenewalReminders,
        Notify = CertificationTypeChoices.NotifyRoles.Where(role => Notify?.Any(given => string.Equals(given?.Trim(), role, StringComparison.OrdinalIgnoreCase)) == true).ToList(),
        GracePeriodDays = GracePeriodDays,
        BlockWhenExpired = BlockWhenExpired,
        RequiresApproval = RequiresApproval,
        DisplayOrder = DisplayOrder,
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static CertificationTypeSettingsDto? FromEntity(CertificationTypeSettings? entity) => entity is null ? null : new(
        entity.RenewalRequired, entity.SendRenewalReminders, entity.Notify, entity.GracePeriodDays,
        entity.BlockWhenExpired, entity.RequiresApproval, entity.DisplayOrder, entity.Notes);
}

/// <summary>
/// Validity and reminder default to 12 months and 30 days, as the form prefills them.
/// On update, a tab left out (null) is kept as it is.
/// </summary>
public sealed record CreateCertificationTypeRequest(
    string? CertificationTypeName,
    string? Code,
    string? Category,
    List<string>? ApplicableTo,
    int? ValidityMonths,
    int? RenewalReminderDays,
    string? Description,
    string? Status,
    CertificationTypeRequirementsDto? Requirements,
    CertificationTypeSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : CertificationTypeScreenFields
{
    public CertificationTypeEntity ToEntity()
    {
        var certificationType = new CertificationTypeEntity
        {
            CertificationTypeName = CertificationTypeName!.Trim(),
            Code = Code!.Trim(),
            Category = MaintenanceChoices.MatchOrText(CertificationTypeChoices.Categories, Category)!,
            ApplicableTo = CertificationApplicability.NormalizeAll(ApplicableTo),
            ValidityMonths = ValidityMonths ?? CertificationTypeChoices.DefaultValidityMonths,
            RenewalReminderDays = RenewalReminderDays ?? CertificationTypeChoices.DefaultRenewalReminderDays,
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Requirements = (Requirements ?? new CertificationTypeRequirementsDto(null, false, true, null, null, null, null, null, false, null)).ToEntity(),
            Settings = (Settings ?? new CertificationTypeSettingsDto(true, true, null, null, false, false, null, null)).ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(certificationType);

        return certificationType;
    }
}

public sealed record UpdateCertificationTypeRequest(
    string? CertificationTypeName,
    string? Code,
    string? Category,
    List<string>? ApplicableTo,
    int? ValidityMonths,
    int? RenewalReminderDays,
    string? Description,
    string? Status,
    CertificationTypeRequirementsDto? Requirements,
    CertificationTypeSettingsDto? Settings,
    string? UpdatedBy) : CertificationTypeScreenFields
{
    public void ApplyTo(CertificationTypeEntity certificationType)
    {
        certificationType.CertificationTypeName = CertificationTypeName!.Trim();
        certificationType.Code = Code!.Trim();
        certificationType.Category = MaintenanceChoices.MatchOrText(CertificationTypeChoices.Categories, Category)!;
        certificationType.ApplicableTo = CertificationApplicability.NormalizeAll(ApplicableTo);
        certificationType.ValidityMonths = ValidityMonths;
        certificationType.RenewalReminderDays = RenewalReminderDays;
        certificationType.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        if (Requirements is not null)
        {
            certificationType.Requirements = Requirements.ToEntity();
        }

        if (Settings is not null)
        {
            certificationType.Settings = Settings.ToEntity();
        }

        certificationType.UpdatedBy = UpdatedBy;
        certificationType.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            certificationType.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(certificationType);
    }
}

public sealed record UpdateCertificationTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextCertificationTypeCodeResponse(string Code);

public sealed record CertificationTypeOptionsResponse(
    IReadOnlyCollection<string> Categories,
    string[] ApplicableTo,
    string[] VerificationMethods,
    string[] NotifyRoles,
    string[] Statuses,
    int DefaultValidityMonths,
    int DefaultRenewalReminderDays);

/// <summary>HolderCount: employees, technicians and service providers holding a certificate of this type (filled in for one record).</summary>
public sealed record CertificationTypeResponse(
    string Id,
    string CertificationTypeName,
    string Code,
    string Category,
    IReadOnlyList<string> ApplicableTo,
    int? ValidityMonths,
    int? RenewalReminderDays,
    string? Description,
    CertificationTypeRequirementsDto? Requirements,
    CertificationTypeSettingsDto? Settings,
    int? HolderCount,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : CertificationTypeScreenFields
{
    public static CertificationTypeResponse FromEntity(CertificationTypeEntity certificationType) =>
        FromEntity(certificationType, null);

    public static CertificationTypeResponse FromEntity(CertificationTypeEntity certificationType, int? holderCount)
    {
        var response = new CertificationTypeResponse(
            certificationType.Id ?? string.Empty,
            certificationType.CertificationTypeName ?? string.Empty,
            certificationType.Code ?? string.Empty,
            certificationType.Category ?? string.Empty,
            certificationType.ApplicableTo ?? [],
            certificationType.ValidityMonths,
            certificationType.RenewalReminderDays,
            certificationType.Description,
            CertificationTypeRequirementsDto.FromEntity(certificationType.Requirements),
            CertificationTypeSettingsDto.FromEntity(certificationType.Settings),
            holderCount,
            certificationType.CreatedBy,
            certificationType.CreatedAt,
            certificationType.UpdatedBy,
            certificationType.UpdatedAt,
            certificationType.ClientId,
            certificationType.TenantId,
            certificationType.Status,
            certificationType.IsDeleted
        );

        response.Fill(certificationType);

        return response;
    }
}
