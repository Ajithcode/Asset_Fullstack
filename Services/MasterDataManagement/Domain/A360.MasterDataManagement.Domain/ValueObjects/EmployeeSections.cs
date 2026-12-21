using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs of the Employee form (Master Data > People > Employee).

/// <summary>Employment tab.</summary>
public class EmployeeEmployment
{
    // e.g. Full-Time, Part-Time, Contract, Temporary, Intern.
    [BsonElement("employment_type")]
    public string? EmploymentType { get; set; }

    [BsonElement("date_of_joining")]
    public DateTime? DateOfJoining { get; set; }

    // End of probation; on or after the joining date.
    [BsonElement("confirmation_date")]
    public DateTime? ConfirmationDate { get; set; }

    // Last working day, for employees who have left or are leaving.
    [BsonElement("exit_date")]
    public DateTime? ExitDate { get; set; }

    // Points at another employee in this service.
    [BsonElement("reporting_manager")]
    public MasterDataReference? ReportingManager { get; set; }

    [BsonElement("site")]
    public MasterDataReference? Site { get; set; }

    [BsonElement("location")]
    public MasterDataReference? Location { get; set; }

    [BsonElement("shift")]
    public MasterDataReference? Shift { get; set; }

    [BsonElement("team")]
    public MasterDataReference? Team { get; set; }

    [BsonElement("grade")]
    public string? Grade { get; set; }

    [BsonElement("cost_center")]
    public string? CostCenter { get; set; }
}

/// <summary>Access &amp; Settings tab.</summary>
public class EmployeeAccessSettings
{
    // Whether the employee signs in to Asset360.
    [BsonElement("system_access")]
    public bool SystemAccess { get; set; }

    // Points at a role in this service; only kept when SystemAccess is on.
    [BsonElement("role")]
    public MasterDataReference? Role { get; set; }

    // Assets can be issued to (held in custody by) this employee.
    [BsonElement("can_hold_assets")]
    public bool CanHoldAssets { get; set; } = true;

    // Maintenance tasks and work orders can be assigned to this employee.
    [BsonElement("can_be_assigned_tasks")]
    public bool CanBeAssignedTasks { get; set; } = true;

    [BsonElement("can_approve_requests")]
    public bool CanApproveRequests { get; set; }

    // Highest amount the employee may approve; only kept when CanApproveRequests is on.
    [BsonElement("approval_limit")]
    public decimal? ApprovalLimit { get; set; }

    [BsonElement("email_notifications")]
    public bool EmailNotifications { get; set; } = true;

    [BsonElement("sms_notifications")]
    public bool SmsNotifications { get; set; }

    [BsonElement("preferred_language")]
    public string? PreferredLanguage { get; set; }

    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }
}
