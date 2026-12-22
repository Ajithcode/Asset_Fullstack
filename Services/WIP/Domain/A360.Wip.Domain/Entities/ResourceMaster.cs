using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A WIP resource (e.g. RES-001 Ahmed Khan): a Person, Equipment, Tool or Facility that jobs and stages use.
/// Status is Active or Inactive; Availability is Available, On Job, In Use, On Leave, In Maintenance or Unavailable.
/// People and equipment are linked to their master records (employee / asset) by id only.
/// </summary>
[BsonIgnoreExtraElements]
public class ResourceMaster : BaseEntity
{
    /// <summary>RES-NNN.</summary>
    [BsonElement("resource_id")]
    public string ResourceId { get; set; } = null!;

    [BsonElement("resource_name")]
    public string ResourceName { get; set; } = null!;

    /// <summary>Person, Equipment, Tool or Facility.</summary>
    [BsonElement("resource_type")]
    public string? ResourceType { get; set; }

    /// <summary>e.g. Technician, Supervisor, Material Handling, Inspection Tool, Production.</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary>The grid's Role / Skill, e.g. Maintenance Technician, Forklift Operator, Calibration.</summary>
    [BsonElement("role_skill")]
    public string? RoleSkill { get; set; }

    /// <summary>Further skills or certifications held.</summary>
    [BsonElement("skill_set")]
    public List<string> SkillSet { get; set; } = [];

    [BsonElement("department_id")]
    public string? DepartmentId { get; set; }

    [BsonElement("department_name")]
    public string? DepartmentName { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    [BsonElement("availability_status")]
    public string? AvailabilityStatus { get; set; }

    /// <summary>0–100.</summary>
    [BsonElement("utilization_percent")]
    public double UtilizationPercent { get; set; }

    /// <summary>Hourly Rate (AED).</summary>
    [BsonElement("cost_per_hour")]
    public double? CostPerHour { get; set; }

    /// <summary>The linked employee, for a Person.</summary>
    [BsonElement("employee_id")]
    public string? EmployeeId { get; set; }

    /// <summary>The linked asset, for Equipment, a Tool or a Facility.</summary>
    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("contact_number")]
    public string? ContactNumber { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("shift_id")]
    public string? ShiftId { get; set; }

    [BsonElement("certification_details")]
    public string? CertificationDetails { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // ---- Planning (execution engine): allocations check capacity, skills and certification against these ----

    /// <summary>Skill an operator needs to use this equipment (e.g. Forklift Operator); not a skill of the equipment.</summary>
    [BsonElement("required_operator_skill")]
    public string? RequiredOperatorSkill { get; set; }

    /// <summary>How many allocations may overlap (default 1).</summary>
    [BsonElement("capacity")]
    public double? Capacity { get; set; }

    [BsonElement("available_hours_per_day")]
    public double? AvailableHoursPerDay { get; set; }

    [BsonElement("calendar_id")]
    public string? CalendarId { get; set; }

    [BsonElement("work_center_id")]
    public string? WorkCenterId { get; set; }

    [BsonElement("certification_expiry")]
    public DateTime? CertificationExpiry { get; set; }

    [BsonElement("substitute_resource_ids")]
    public List<string> SubstituteResourceIds { get; set; } = [];

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    [BsonElement("reporting_to_id")]
    public string? ReportingToId { get; set; }

    [BsonElement("reporting_to_name")]
    public string? ReportingToName { get; set; }

    /// <summary>Internal or External (contractor / hired).</summary>
    [BsonElement("cost_type")]
    public string? CostType { get; set; }

    [BsonElement("overtime_rate")]
    public double? OvertimeRate { get; set; }

    [BsonElement("cost_center")]
    public string? CostCenter { get; set; }

    [BsonElement("certifications")]
    public List<ResourceCertification> Certifications { get; set; } = [];
}

/// <summary>A certification / licence held by a resource; its status (Valid / Expiring / Expired) is worked out from ValidUntil.</summary>
[BsonIgnoreExtraElements]
public class ResourceCertification
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("number")]
    public string? Number { get; set; }

    [BsonElement("valid_until")]
    public DateTime? ValidUntil { get; set; }

    public const int ExpiringDays = 30;

    public static readonly string[] CostTypes = ["Internal", "External"];

    public string StatusAt(DateTime now) =>
        ValidUntil is not { } until ? "Valid" : until < now ? "Expired" : until <= now.AddDays(ExpiringDays) ? "Expiring" : "Valid";
}

public static class ResourceTypes
{
    public const string Person = "Person";
    public const string Equipment = "Equipment";
    public const string Tool = "Tool";
    public const string Facility = "Facility";

    public static readonly string[] All = [Person, Equipment, Tool, Facility];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(t => string.Equals(t, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The categories the Add dialog offers per type (values in use are added to these).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Categories = new Dictionary<string, string[]>
    {
        [Person] = ["Technician", "Operator", "Supervisor", "Inspector", "Engineer"],
        [Equipment] = ["Material Handling", "Production Machine", "Lifting", "Vehicle"],
        [Tool] = ["Inspection Tool", "Hand Tool", "Power Tool", "Measuring Tool"],
        [Facility] = ["Production", "Storage", "Laboratory", "Workshop"]
    };

    /// <summary>The category the dialog pre-selects for a type.</summary>
    public static string DefaultCategory(string type) => type switch
    {
        Equipment => "Material Handling",
        Tool => "Inspection Tool",
        Facility => "Production",
        _ => "Technician"
    };
}

public static class ResourceAvailability
{
    public const string Available = "Available";
    public const string OnJob = "On Job";
    public const string InUse = "In Use";
    public const string OnLeave = "On Leave";
    public const string InMaintenance = "In Maintenance";
    public const string Unavailable = "Unavailable";

    public static readonly string[] All = [Available, OnJob, InUse, OnLeave, InMaintenance, Unavailable];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class ResourceStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class ResourceDefaults
{
    public const string IdPrefix = "RES-";

    public static readonly string[] Departments = ["Operations", "Maintenance", "Quality", "Production", "Logistics"];
}
