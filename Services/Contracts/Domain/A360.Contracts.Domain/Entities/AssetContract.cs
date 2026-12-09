using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Contracts.Domain.Entities;

/// <summary>
/// A lease, rental, loan, warranty, AMC or insurance contract covering one or more assets. Direction "In": the asset
/// comes from the counterparty (leased / rented / loaned in) and must go back by <see cref="ReturnDueDate"/>;
/// "Out": we provide it. Status (BaseEntity): Draft, Active, Terminated; Expired is worked out from the end date.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetContract : BaseEntity
{
    [BsonElement("contract_number")]
    public string ContractNumber { get; set; } = string.Empty;

    [BsonElement("contract_type")]
    public string ContractType { get; set; } = string.Empty;

    [BsonElement("direction")]
    public string Direction { get; set; } = ContractDirections.In;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("counterparty")]
    public string Counterparty { get; set; } = string.Empty;

    [BsonElement("counterparty_reference")]
    public string? CounterpartyReference { get; set; }

    /// <summary>Asset registration ids (AR000001); foreign ids only.</summary>
    [BsonElement("asset_ids")]
    public List<string> AssetIds { get; set; } = [];

    /// <summary>Who legally owns the assets under this contract (e.g. the lessor).</summary>
    [BsonElement("legal_owner")]
    public string? LegalOwner { get; set; }

    [BsonElement("start_date")]
    public DateTime StartDate { get; set; }

    [BsonElement("end_date")]
    public DateTime? EndDate { get; set; }

    /// <summary>Inbound contracts: when the assets must be back with the counterparty (defaults to the end date).</summary>
    [BsonElement("return_due_date")]
    public DateTime? ReturnDueDate { get; set; }

    [BsonElement("return_location")]
    public string? ReturnLocation { get; set; }

    /// <summary>Sites the assets may be used at / moved to; empty: anywhere.</summary>
    [BsonElement("allowed_site_ids")]
    public List<string> AllowedSiteIds { get; set; } = [];

    [BsonElement("cost_center_code")]
    public string? CostCenterCode { get; set; }

    [BsonElement("value")]
    public decimal? Value { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    [BsonElement("billing_frequency")]
    public string? BillingFrequency { get; set; }

    [BsonElement("notice_days")]
    public int? NoticeDays { get; set; }

    [BsonElement("terms")]
    public string? Terms { get; set; }

    [BsonElement("erp_reference")]
    public string? ErpReference { get; set; }

    [BsonElement("terminated_at")]
    public DateTime? TerminatedAt { get; set; }

    [BsonElement("terminated_by")]
    public string? TerminatedBy { get; set; }

    [BsonElement("termination_reason")]
    public string? TerminationReason { get; set; }

    /// <summary>Inbound: the date the assets must be returned by.</summary>
    public DateTime? ReturnDeadline => Direction == ContractDirections.In ? ReturnDueDate ?? EndDate : null;

    public string EffectiveStatus(DateTime now) =>
        Status == ContractStatuses.Active && EndDate is { } end && end < now ? ContractStatuses.Expired : Status ?? ContractStatuses.Draft;
}

public static class ContractTypes
{
    public static readonly string[] All = ["Lease", "Rental", "Loan", "Warranty", "AMC", "Insurance", "Service"];

    /// <summary>Types under which an inbound asset has to be returned.</summary>
    public static readonly string[] Returnable = ["Lease", "Rental", "Loan"];
}

public static class ContractDirections
{
    public const string In = "In";
    public const string Out = "Out";
}

public static class ContractStatuses
{
    public const string Draft = "Draft";
    public const string Active = "Active";
    public const string Terminated = "Terminated";
    public const string Expired = "Expired";
}
