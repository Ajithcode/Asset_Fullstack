using System.Text.Json.Serialization;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Employee screen. Skills are sent and returned as names; SkillDetails in the response has the rest.</summary>
public abstract record EmployeeScreenFields : ScreenFields
{
    // The access role that means "cannot sign in".
    private const string NoAccess = "No access";

    public string? Photo { get => Get<string?>(); set => Set(value); }

    public string? EmploymentType { get => Get<string?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? JoiningDate { get => Get<DateTime?>(); set => Set(value); }

    public string? Site { get => Get<string?>(); set => Set(value); }

    public MasterDataReferenceDto? ReportingManager { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public string? CostCenter { get => Get<string?>(); set => Set(value); }

    public string? AlternatePhone { get => Get<string?>(); set => Set(value); }

    public string? EmergencyContactName { get => Get<string?>(); set => Set(value); }

    public string? EmergencyContactPhone { get => Get<string?>(); set => Set(value); }

    public string? Address { get => Get<string?>(); set => Set(value); }

    public string? Nationality { get => Get<string?>(); set => Set(value); }

    public string? AccessRole { get => Get<string?>(); set => Set(value); }

    public bool? CanApprove { get => Get<bool?>(); set => Set(value); }

    public bool? NotifyEmail { get => Get<bool?>(); set => Set(value); }

    public bool? NotifySms { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Photo), Photo);
        InventoryValidation.Choice(errors, nameof(EmploymentType), EmploymentType, EmployeeOptions.EmploymentTypes, "Employment type");
        AssetMasterSectionValidation.Reference(errors, nameof(ReportingManager), ReportingManager, "Reporting manager", required: false);
        Text(errors, nameof(CostCenter), CostCenter, "Cost center");
        Text(errors, nameof(AlternatePhone), AlternatePhone, "Alternate phone", 40);
        Text(errors, nameof(EmergencyContactName), EmergencyContactName, "Emergency contact name");
        Text(errors, nameof(EmergencyContactPhone), EmergencyContactPhone, "Emergency contact phone", 40);
        Text(errors, nameof(Address), Address, "Address", 1000);
        Text(errors, nameof(Nationality), Nationality, "Nationality", 100);
        Text(errors, nameof(AccessRole), AccessRole, "Access role", 150);
    }

    internal void Apply(Employee e)
    {
        if (Has(nameof(Photo)))
        {
            e.PhotoUrl = AssetMasterText.TrimOrNull(Photo);
        }

        if (Has(nameof(EmploymentType)))
        {
            (e.Employment ??= new()).EmploymentType = PeopleOptions.Match(EmployeeOptions.EmploymentTypes, EmploymentType);
        }

        if (Has(nameof(JoiningDate)))
        {
            (e.Employment ??= new()).DateOfJoining = JoiningDate;
        }

        if (Has(nameof(Site)))
        {
            (e.Employment ??= new()).Site = ScreenText.Named(Site, e.Employment.Site);
        }

        if (Has(nameof(ReportingManager)))
        {
            (e.Employment ??= new()).ReportingManager = AssetMasterText.ReferenceOrNull(ReportingManager);
        }

        if (Has(nameof(CostCenter)))
        {
            (e.Employment ??= new()).CostCenter = AssetMasterText.TrimOrNull(CostCenter);
        }

        if (Has(nameof(AlternatePhone)))
        {
            (e.Contact ??= new()).AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone);
        }

        if (Has(nameof(EmergencyContactName)))
        {
            (e.Contact ??= new()).EmergencyContactName = AssetMasterText.TrimOrNull(EmergencyContactName);
        }

        if (Has(nameof(EmergencyContactPhone)))
        {
            (e.Contact ??= new()).EmergencyContactPhone = AssetMasterText.TrimOrNull(EmergencyContactPhone);
        }

        if (Has(nameof(Address)))
        {
            (e.Contact ??= new()).AddressLine1 = AssetMasterText.TrimOrNull(Address);
        }

        if (Has(nameof(Nationality)))
        {
            e.Nationality = AssetMasterText.TrimOrNull(Nationality);
        }

        if (Has(nameof(CanApprove)))
        {
            (e.AccessSettings ??= new()).CanApproveRequests = CanApprove ?? false;
        }

        if (Has(nameof(NotifyEmail)))
        {
            (e.AccessSettings ??= new()).EmailNotifications = NotifyEmail ?? false;
        }

        if (Has(nameof(NotifySms)))
        {
            (e.AccessSettings ??= new()).SmsNotifications = NotifySms ?? false;
        }

        if (Has(nameof(AccessRole)))
        {
            var access = e.AccessSettings ??= new();
            access.Role = ScreenText.Named(AccessRole, access.Role);
            access.SystemAccess = access.Role is { } role && !ScreenText.Same(role.Name, NoAccess);
        }
    }

    internal void Fill(Employee e)
    {
        var access = e.AccessSettings ?? new EmployeeAccessSettings();

        Photo = e.PhotoUrl;
        EmploymentType = e.Employment?.EmploymentType;
        JoiningDate = e.Employment?.DateOfJoining;
        Site = e.Employment?.Site?.Name;
        ReportingManager = AssetMasterText.ReferenceDtoOrNull(e.Employment?.ReportingManager);
        CostCenter = e.Employment?.CostCenter;
        AlternatePhone = e.Contact?.AlternatePhone;
        EmergencyContactName = e.Contact?.EmergencyContactName;
        EmergencyContactPhone = e.Contact?.EmergencyContactPhone;
        Address = e.Contact?.AddressLine1;
        Nationality = e.Nationality;
        AccessRole = access.Role?.Name;
        CanApprove = access.CanApproveRequests;
        NotifyEmail = access.EmailNotifications;
        NotifySms = access.SmsNotifications;
    }
}

/// <summary>Technician screen.</summary>
public abstract record TechnicianScreenFields : ScreenFields
{
    public string? Photo { get => Get<string?>(); set => Set(value); }

    public string? SkillLevel { get => Get<string?>(); set => Set(value); }

    public List<string>? SecondarySkills { get => Get<List<string>?>(); set => Set(value); }

    public MasterDataReferenceDto? Employee { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public string? Source { get => Get<string?>(); set => Set(value); }

    public string? EmploymentType { get => Get<string?>(); set => Set(value); }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? JoiningDate { get => Get<DateTime?>(); set => Set(value); }

    public decimal? HourlyRate { get => Get<decimal?>(); set => Set(value); }

    public string? EmergencyContactName { get => Get<string?>(); set => Set(value); }

    public string? EmergencyContactPhone { get => Get<string?>(); set => Set(value); }

    public string? Address { get => Get<string?>(); set => Set(value); }

    public bool? AvailableForDispatch { get => Get<bool?>(); set => Set(value); }

    public bool? MobileAppAccess { get => Get<bool?>(); set => Set(value); }

    public int? MaxOpenWorkOrders { get => Get<int?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Photo), Photo);
        InventoryValidation.Choice(errors, nameof(EmploymentType), EmploymentType, TechnicianOptions.EmploymentTypes, "Employment type");
        AssetMasterSectionValidation.Reference(errors, nameof(Employee), Employee, "Employee record", required: false);
        Text(errors, nameof(SkillLevel), SkillLevel, "Skill level", 50);
        Text(errors, nameof(Source), Source, "Source", 50);
        Texts(errors, nameof(SecondarySkills), SecondarySkills, "skills");
        Text(errors, nameof(EmergencyContactName), EmergencyContactName, "Emergency contact name");
        Text(errors, nameof(EmergencyContactPhone), EmergencyContactPhone, "Emergency contact phone", 40);
        Text(errors, nameof(Address), Address, "Address", 1000);
        NotNegative(errors, nameof(HourlyRate), (double?)HourlyRate, "Hourly rate");
        AssetMasterSectionValidation.Range(errors, nameof(MaxOpenWorkOrders), MaxOpenWorkOrders, 0, 500, "Maximum open work orders");
    }

    internal void Apply(Technician e)
    {
        if (Has(nameof(Photo)))
        {
            e.PhotoUrl = AssetMasterText.TrimOrNull(Photo);
        }

        if (Has(nameof(SkillLevel)))
        {
            e.SkillLevel = AssetMasterText.TrimOrNull(SkillLevel);
        }

        if (Has(nameof(SecondarySkills)))
        {
            e.Skills = PersonSkillDto.Named(SecondarySkills, e.Skills);
        }

        if (Has(nameof(Employee)))
        {
            (e.Employment ??= new()).Employee = AssetMasterText.ReferenceOrNull(Employee);
        }

        if (Has(nameof(Source)))
        {
            e.Source = AssetMasterText.TrimOrNull(Source);
        }

        if (Has(nameof(EmploymentType)))
        {
            (e.Employment ??= new()).EmploymentType = PeopleOptions.Match(TechnicianOptions.EmploymentTypes, EmploymentType);
        }

        if (Has(nameof(JoiningDate)))
        {
            (e.Employment ??= new()).DateOfJoining = JoiningDate;
        }

        if (Has(nameof(HourlyRate)))
        {
            (e.Employment ??= new()).HourlyRate = HourlyRate;
        }

        if (Has(nameof(EmergencyContactName)))
        {
            (e.Contact ??= new()).EmergencyContactName = AssetMasterText.TrimOrNull(EmergencyContactName);
        }

        if (Has(nameof(EmergencyContactPhone)))
        {
            (e.Contact ??= new()).EmergencyContactPhone = AssetMasterText.TrimOrNull(EmergencyContactPhone);
        }

        if (Has(nameof(Address)))
        {
            (e.Contact ??= new()).AddressLine1 = AssetMasterText.TrimOrNull(Address);
        }

        if (Has(nameof(AvailableForDispatch)))
        {
            (e.Settings ??= new()).AvailableForAssignment = AvailableForDispatch ?? false;
        }

        if (Has(nameof(MobileAppAccess)))
        {
            (e.Settings ??= new()).MobileAppAccess = MobileAppAccess ?? false;
        }

        if (Has(nameof(MaxOpenWorkOrders)))
        {
            (e.Settings ??= new()).MaxOpenWorkOrders = MaxOpenWorkOrders;
        }
    }

    internal void Fill(Technician e)
    {
        var settings = e.Settings ?? new TechnicianSettings();

        Photo = e.PhotoUrl;
        SkillLevel = e.SkillLevel;
        SecondarySkills = (e.Skills ?? []).Select(skill => skill.Skill.Name).ToList();
        Employee = AssetMasterText.ReferenceDtoOrNull(e.Employment?.Employee);
        Source = e.Source;
        EmploymentType = e.Employment?.EmploymentType;
        JoiningDate = e.Employment?.DateOfJoining;
        HourlyRate = e.Employment?.HourlyRate;
        EmergencyContactName = e.Contact?.EmergencyContactName;
        EmergencyContactPhone = e.Contact?.EmergencyContactPhone;
        Address = e.Contact?.AddressLine1;
        AvailableForDispatch = settings.AvailableForAssignment;
        MobileAppAccess = settings.MobileAppAccess;
        MaxOpenWorkOrders = settings.MaxOpenWorkOrders;
    }
}

/// <summary>Skill screen. Related roles are sent and returned as names; RelatedRoleDetails has the ids.</summary>
public abstract record SkillScreenFields : ScreenFields
{
    public List<string>? Levels { get => Get<List<string>?>(); set => Set(value); }

    public bool? CertificationRequired { get => Get<bool?>(); set => Set(value); }

    public int? CertificationValidityMonths { get => Get<int?>(); set => Set(value); }

    public bool? AssessmentRequired { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Texts(errors, nameof(Levels), Levels, "levels");
        NotNegative(errors, nameof(CertificationValidityMonths), CertificationValidityMonths, "Certification validity");
    }

    internal void Apply(Skill e)
    {
        if (Has(nameof(CertificationRequired)))
        {
            (e.Settings ??= new()).RequiresCertification = CertificationRequired ?? false;
        }

        if (Has(nameof(CertificationValidityMonths)))
        {
            e.CertificationValidityMonths = CertificationValidityMonths;
        }

        if (Has(nameof(AssessmentRequired)))
        {
            (e.Settings ??= new()).AssessmentRequired = AssessmentRequired ?? false;
        }

        if (Has(nameof(Levels)))
        {
            // A level that is still there keeps its description and experience, which the screen does not show.
            e.ProficiencyLevels = AssetMasterText.CleanOptions(Levels)
                .Select((name, index) =>
                {
                    var known = e.ProficiencyLevels?.FirstOrDefault(level => ScreenText.Same(level.Level, name));

                    return new SkillProficiencyLevel
                    {
                        Level = name,
                        Rank = index + 1,
                        Description = known?.Description,
                        MinExperienceYears = known?.MinExperienceYears
                    };
                })
                .ToList();
        }
    }

    internal void Fill(Skill e)
    {
        Levels = (e.ProficiencyLevels ?? []).OrderBy(level => level.Rank).Select(level => level.Level).ToList();
        CertificationRequired = e.Settings?.RequiresCertification ?? false;
        CertificationValidityMonths = e.CertificationValidityMonths;
        AssessmentRequired = e.Settings?.AssessmentRequired ?? false;
    }
}

public static class TeamStatuses
{
    public const string OnLeave = "On Leave";

    public static readonly string[] All = [MasterDataStatuses.Active, OnLeave, MasterDataStatuses.Inactive];

    /// <summary>The listed spelling of a status; anything else counts as Active, as before.</summary>
    public static string Normalize(string status) => PeopleOptions.Match(All, status) ?? MasterDataStatuses.Active;

    public static void Validate(Dictionary<string, string[]> errors, string? status, bool required = false)
    {
        AssetMasterSectionValidation.Status(errors, status, required);

        if (PeopleOptions.Match(All, status) is not null)
        {
            errors.Remove("Status");
        }
        else if (!string.IsNullOrWhiteSpace(status))
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", All)}"];
        }
    }
}

/// <summary>Team screen. Members are technicians; EmployeeMembers are employees without a technician record.</summary>
public abstract record TeamScreenFields : ScreenFields
{
    public List<MasterDataReferenceDto>? EmployeeMembers { get => Get<List<MasterDataReferenceDto>?>(); set => Set(value); }

    public MasterDataReferenceDto? Shift { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public List<string>? Responsibilities { get => Get<List<string>?>(); set => Set(value); }

    public bool? NotifyLeader { get => Get<bool?>(); set => Set(value); }

    public bool? AutoAssign { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        MaintenanceValidation.PickedList(errors, nameof(EmployeeMembers), EmployeeMembers, "employee");
        AssetMasterSectionValidation.Reference(errors, nameof(Shift), Shift, "Shift", required: false);
        Texts(errors, nameof(Responsibilities), Responsibilities, "responsibilities");
    }

    internal void Apply(Team e)
    {
        if (Has(nameof(EmployeeMembers)))
        {
            e.EmployeeMembers = PeopleContractText.References(EmployeeMembers);
        }

        if (Has(nameof(Shift)))
        {
            (e.Settings ??= new()).Shift = AssetMasterText.ReferenceOrNull(Shift);
        }

        if (Has(nameof(Responsibilities)))
        {
            e.Responsibilities = AssetMasterText.CleanOptions(Responsibilities);
        }

        if (Has(nameof(NotifyLeader)))
        {
            e.NotifyLeader = NotifyLeader ?? false;
        }

        if (Has(nameof(AutoAssign)))
        {
            (e.Settings ??= new()).AutoAssignWorkOrders = AutoAssign ?? false;
        }
    }

    internal void Fill(Team e)
    {
        EmployeeMembers = PeopleContractText.ReferenceDtos(e.EmployeeMembers);
        Shift = AssetMasterText.ReferenceDtoOrNull(e.Settings?.Shift);
        Responsibilities = e.Responsibilities ?? [];
        NotifyLeader = e.NotifyLeader;
        AutoAssign = e.Settings?.AutoAssignWorkOrders ?? false;
    }
}

/// <summary>Shift screen.</summary>
public abstract record ShiftScreenFields : ScreenFields
{
    public int? GraceMinutes { get => Get<int?>(); set => Set(value); }

    public string? RotationPattern { get => Get<string?>(); set => Set(value); }

    public bool? OvertimeAllowed { get => Get<bool?>(); set => Set(value); }

    public bool? NightAllowance { get => Get<bool?>(); set => Set(value); }

    public bool? AttendanceRequired { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        // The screen describes the rotation in words, so days on and off are not asked for.
        errors.Remove("RotationDaysOn");
        errors.Remove("RotationDaysOff");
        AssetMasterSectionValidation.Range(errors, nameof(GraceMinutes), GraceMinutes, 0, 1440, "Grace period (minutes)");
        Text(errors, nameof(RotationPattern), RotationPattern, "Rotation pattern", 500);
    }

    internal void Apply(Shift e)
    {
        if (Has(nameof(GraceMinutes)))
        {
            (e.Settings ??= new()).GracePeriodMinutes = GraceMinutes;
        }

        if (Has(nameof(RotationPattern)))
        {
            e.RotationPattern = AssetMasterText.TrimOrNull(RotationPattern);
        }

        if (Has(nameof(OvertimeAllowed)))
        {
            (e.Settings ??= new()).AllowOvertime = OvertimeAllowed ?? false;
        }

        if (Has(nameof(NightAllowance)))
        {
            e.NightAllowance = NightAllowance ?? false;
        }

        if (Has(nameof(AttendanceRequired)))
        {
            (e.Settings ??= new()).RequiresCheckIn = AttendanceRequired ?? false;
        }
    }

    internal void Fill(Shift e)
    {
        GraceMinutes = e.Settings?.GracePeriodMinutes;
        RotationPattern = e.RotationPattern;
        OvertimeAllowed = e.Settings?.AllowOvertime ?? false;
        NightAllowance = e.NightAllowance;
        AttendanceRequired = e.Settings?.RequiresCheckIn ?? false;
    }
}
