using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs of the Service Provider and AMC Vendor forms (Master Data > Vendor).

/// <summary>Service Provider form, Services &amp; Capabilities tab.</summary>
public class ServiceProviderCapabilities
{
    // Services beyond the main Service Type, e.g. "Calibration".
    [BsonElement("additional_service_types")]
    public List<string> AdditionalServiceTypes { get; set; } = [];

    // Points at skills in this service.
    [BsonElement("skills")]
    public List<MasterDataReference> Skills { get; set; } = [];

    // Points at asset types in this service: the kinds of asset they can service.
    [BsonElement("asset_types")]
    public List<MasterDataReference> AssetTypes { get; set; } = [];

    // Points at sites in this service where they work.
    [BsonElement("service_sites")]
    public List<MasterDataReference> ServiceSites { get; set; } = [];

    // Cities / regions they cover, as typed.
    [BsonElement("service_areas")]
    public List<string> ServiceAreas { get; set; } = [];

    [BsonElement("technician_count")]
    public int? TechnicianCount { get; set; }

    // 24x7, Business Hours, Extended Hours.
    [BsonElement("availability")]
    public string? Availability { get; set; }

    [BsonElement("emergency_support")]
    public bool EmergencySupport { get; set; }

    [BsonElement("response_time_hours")]
    public double? ResponseTimeHours { get; set; }
}

/// <summary>Service Provider form, Qualification &amp; Compliance tab.</summary>
public class ServiceProviderCompliance
{
    [BsonElement("tax_number")]
    public string? TaxNumber { get; set; }

    [BsonElement("registration_number")]
    public string? RegistrationNumber { get; set; }

    // Licences and certifications held, each of a certification type in this service.
    [BsonElement("certifications")]
    public List<PersonCertification> Certifications { get; set; } = [];

    [BsonElement("insurance_provider")]
    public string? InsuranceProvider { get; set; }

    [BsonElement("insurance_policy_number")]
    public string? InsurancePolicyNumber { get; set; }

    [BsonElement("insurance_cover_amount")]
    public decimal? InsuranceCoverAmount { get; set; }

    [BsonElement("insurance_expiry_date")]
    public DateTime? InsuranceExpiryDate { get; set; }

    // Health, safety &amp; environment approval for working on site.
    [BsonElement("hse_approved")]
    public bool HseApproved { get; set; }

    [BsonElement("background_verified")]
    public bool BackgroundVerified { get; set; }
}

/// <summary>Service Provider form, Settings tab.</summary>
public class ServiceProviderSettings
{
    [BsonElement("approval_status")]
    public string ApprovalStatus { get; set; } = "Approved";

    [BsonElement("is_preferred")]
    public bool IsPreferred { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    [BsonElement("payment_terms")]
    public string? PaymentTerms { get; set; }

    [BsonElement("hourly_rate")]
    public decimal? HourlyRate { get; set; }

    // Fixed charge for a site visit.
    [BsonElement("call_out_charge")]
    public decimal? CallOutCharge { get; set; }

    [BsonElement("requires_purchase_order")]
    public bool RequiresPurchaseOrder { get; set; } = true;

    // Can be picked when work orders are assigned to an outside party.
    [BsonElement("available_for_work_orders")]
    public bool AvailableForWorkOrders { get; set; } = true;

    [BsonElement("document_expiry_reminder_days")]
    public int? DocumentExpiryReminderDays { get; set; } = 30;

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>AMC Vendor form, Contract Details tab.</summary>
public class AmcContractDetails
{
    [BsonElement("contract_number")]
    public string? ContractNumber { get; set; }

    [BsonElement("contract_value")]
    public decimal? ContractValue { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    // Monthly, Quarterly, Half-Yearly, Yearly, One-Time.
    [BsonElement("billing_frequency")]
    public string? BillingFrequency { get; set; }

    [BsonElement("payment_terms")]
    public string? PaymentTerms { get; set; }

    [BsonElement("preventive_visits_per_year")]
    public int? PreventiveVisitsPerYear { get; set; }

    [BsonElement("includes_spare_parts")]
    public bool IncludesSpareParts { get; set; }

    [BsonElement("includes_labour")]
    public bool IncludesLabour { get; set; } = true;

    [BsonElement("auto_renew")]
    public bool AutoRenew { get; set; }

    // Days before the end date by which renewal must be decided.
    [BsonElement("renewal_notice_days")]
    public int? RenewalNoticeDays { get; set; }

    [BsonElement("scope_of_work")]
    public string? ScopeOfWork { get; set; }

    [BsonElement("exclusions")]
    public string? Exclusions { get; set; }
}

/// <summary>AMC Vendor form, Asset Coverage tab.</summary>
public class AmcAssetCoverage
{
    // Asset types beyond the main Asset Type; asset types in this service.
    [BsonElement("additional_asset_types")]
    public List<MasterDataReference> AdditionalAssetTypes { get; set; } = [];

    // Sites in this service the contract covers; empty = all sites.
    [BsonElement("sites")]
    public List<MasterDataReference> Sites { get; set; } = [];

    // Individual registered assets (Asset service) by id + tag / name, as picked.
    [BsonElement("assets")]
    public List<MasterDataReference> Assets { get; set; } = [];

    // Covers every asset of the listed types at the listed sites, not only the listed assets.
    [BsonElement("cover_all_of_type")]
    public bool CoverAllOfType { get; set; } = true;
}

/// <summary>AMC Vendor form, Service Level (SLA) tab.</summary>
public class AmcServiceLevel
{
    // 24x7, Business Hours, Extended Hours.
    [BsonElement("support_hours")]
    public string? SupportHours { get; set; }

    [BsonElement("response_time_hours")]
    public double? ResponseTimeHours { get; set; }

    [BsonElement("resolution_time_hours")]
    public double? ResolutionTimeHours { get; set; }

    // e.g. 99.5 (percent of time the covered assets must be working).
    [BsonElement("uptime_commitment_percent")]
    public double? UptimeCommitmentPercent { get; set; }

    [BsonElement("penalty_terms")]
    public string? PenaltyTerms { get; set; }

    [BsonElement("escalation_contact_name")]
    public string? EscalationContactName { get; set; }

    [BsonElement("escalation_contact_phone")]
    public string? EscalationContactPhone { get; set; }

    [BsonElement("escalation_contact_email")]
    public string? EscalationContactEmail { get; set; }
}

/// <summary>AMC Vendor form, Settings tab.</summary>
public class AmcVendorSettings
{
    [BsonElement("is_preferred")]
    public bool IsPreferred { get; set; }

    // Warn this many days before the contract ends.
    [BsonElement("contract_expiry_reminder_days")]
    public int? ContractExpiryReminderDays { get; set; } = 30;

    [BsonElement("document_expiry_reminder_days")]
    public int? DocumentExpiryReminderDays { get; set; } = 30;

    // Raise preventive maintenance work orders from the visit plan.
    [BsonElement("auto_create_preventive_work_orders")]
    public bool AutoCreatePreventiveWorkOrders { get; set; }

    [BsonElement("notify_before_visit_days")]
    public int? NotifyBeforeVisitDays { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
