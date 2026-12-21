using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs of the Technician, Skill, Team and Shift forms (Master Data > People).

/// <summary>Technician form, Employment tab.</summary>
public class TechnicianEmployment
{
    // The technician's own record in Employee, when they are on the payroll.
    [BsonElement("employee")]
    public MasterDataReference? Employee { get; set; }

    // Full-Time, Part-Time, Contract, Third-Party.
    [BsonElement("employment_type")]
    public string? EmploymentType { get; set; }

    // The contractor or service company, for Contract / Third-Party technicians.
    [BsonElement("contractor_company")]
    public string? ContractorCompany { get; set; }

    [BsonElement("date_of_joining")]
    public DateTime? DateOfJoining { get; set; }

    // Points at an employee in this service.
    [BsonElement("supervisor")]
    public MasterDataReference? Supervisor { get; set; }

    [BsonElement("department")]
    public MasterDataReference? Department { get; set; }

    [BsonElement("site")]
    public MasterDataReference? Site { get; set; }

    [BsonElement("location")]
    public MasterDataReference? Location { get; set; }

    [BsonElement("shift")]
    public MasterDataReference? Shift { get; set; }

    [BsonElement("experience_years")]
    public double? ExperienceYears { get; set; }

    [BsonElement("hourly_rate")]
    public decimal? HourlyRate { get; set; }

    [BsonElement("overtime_rate")]
    public decimal? OvertimeRate { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }
}

/// <summary>Technician form, Settings tab.</summary>
public class TechnicianSettings
{
    // Can be picked when work orders are assigned.
    [BsonElement("available_for_assignment")]
    public bool AvailableForAssignment { get; set; } = true;

    // Most open work orders at once; null = no limit.
    [BsonElement("max_open_work_orders")]
    public int? MaxOpenWorkOrders { get; set; }

    [BsonElement("mobile_app_access")]
    public bool MobileAppAccess { get; set; } = true;

    [BsonElement("can_close_work_orders")]
    public bool CanCloseWorkOrders { get; set; } = true;

    // A supervisor signs off before the technician's work orders are closed.
    [BsonElement("requires_approval_to_close")]
    public bool RequiresApprovalToClose { get; set; }

    [BsonElement("email_notifications")]
    public bool EmailNotifications { get; set; } = true;

    [BsonElement("sms_notifications")]
    public bool SmsNotifications { get; set; }

    [BsonElement("push_notifications")]
    public bool PushNotifications { get; set; } = true;
}

/// <summary>Skill form, Proficiency Levels tab: one rung, e.g. "Advanced".</summary>
public class SkillProficiencyLevel
{
    [BsonElement("level")]
    public string Level { get; set; } = string.Empty;

    // 1 = lowest. Levels are kept in rank order.
    [BsonElement("rank")]
    public int Rank { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("min_experience_years")]
    public double? MinExperienceYears { get; set; }
}

/// <summary>Skill form, Settings tab.</summary>
public class SkillSettings
{
    [BsonElement("requires_certification")]
    public bool RequiresCertification { get; set; }

    // Only kept when RequiresCertification is on.
    [BsonElement("certification_type")]
    public MasterDataReference? CertificationType { get; set; }

    [BsonElement("assessment_required")]
    public bool AssessmentRequired { get; set; }

    // How often holders are re-assessed; null = never.
    [BsonElement("reassessment_months")]
    public int? ReassessmentMonths { get; set; }

    // Used to match technicians to work orders.
    [BsonElement("use_for_work_order_assignment")]
    public bool UseForWorkOrderAssignment { get; set; } = true;

    [BsonElement("show_on_mobile")]
    public bool ShowOnMobile { get; set; } = true;
}

/// <summary>Team form, Roles &amp; Responsibilities tab: a role inside the team and who fills it.</summary>
public class TeamRole
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    [BsonElement("role_name")]
    public string RoleName { get; set; } = string.Empty;

    [BsonElement("responsibilities")]
    public string? Responsibilities { get; set; }

    // Technicians of this team who fill the role.
    [BsonElement("members")]
    public List<MasterDataReference> Members { get; set; } = [];
}

/// <summary>Team form, Settings tab.</summary>
public class TeamSettings
{
    [BsonElement("shift")]
    public MasterDataReference? Shift { get; set; }

    [BsonElement("site")]
    public MasterDataReference? Site { get; set; }

    [BsonElement("location")]
    public MasterDataReference? Location { get; set; }

    [BsonElement("auto_assign_work_orders")]
    public bool AutoAssignWorkOrders { get; set; }

    // Manual, Round Robin, Least Workload, Skill Based.
    [BsonElement("assignment_method")]
    public string? AssignmentMethod { get; set; }

    [BsonElement("max_open_work_orders")]
    public int? MaxOpenWorkOrders { get; set; }

    [BsonElement("team_email")]
    public string? TeamEmail { get; set; }

    [BsonElement("notify_members_on_assignment")]
    public bool NotifyMembersOnAssignment { get; set; } = true;
}

/// <summary>Shift form, Breaks tab.</summary>
public class ShiftBreak
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    // "HH:mm", inside the shift.
    [BsonElement("start_time")]
    public string StartTime { get; set; } = string.Empty;

    [BsonElement("end_time")]
    public string EndTime { get; set; } = string.Empty;

    // Minutes, worked out from the times.
    [BsonElement("duration")]
    public int Duration { get; set; }

    [BsonElement("paid")]
    public bool Paid { get; set; }
}

/// <summary>Shift form, Assignments tab: who works this shift.</summary>
public class ShiftAssignments
{
    [BsonElement("sites")]
    public List<MasterDataReference> Sites { get; set; } = [];

    [BsonElement("teams")]
    public List<MasterDataReference> Teams { get; set; } = [];

    [BsonElement("technicians")]
    public List<MasterDataReference> Technicians { get; set; } = [];

    [BsonElement("employees")]
    public List<MasterDataReference> Employees { get; set; } = [];
}

/// <summary>Shift form, Settings tab.</summary>
public class ShiftSettings
{
    [BsonElement("allow_overtime")]
    public bool AllowOvertime { get; set; }

    [BsonElement("max_overtime_minutes")]
    public int? MaxOvertimeMinutes { get; set; }

    [BsonElement("requires_check_in")]
    public bool RequiresCheckIn { get; set; }

    // Minutes after the start a check-in still counts as on time.
    [BsonElement("grace_period_minutes")]
    public int? GracePeriodMinutes { get; set; }

    [BsonElement("notify_before_start_minutes")]
    public int? NotifyBeforeStartMinutes { get; set; }

    // The shift new people are put on when none is picked; one per client.
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }
}
