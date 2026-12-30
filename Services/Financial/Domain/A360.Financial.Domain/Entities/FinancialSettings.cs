using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Financial.Domain.Entities;

/// <summary>
/// Rates no other module keeps. Nothing is assumed: while a rate is missing, the figures that need it stay empty.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class FinancialSettings : BaseEntity
{
    /// <summary>Currency every figure is reported in; null uses the service's Financial:Currency setting.</summary>
    [BsonElement("currency")]
    public string? Currency { get; set; }

    /// <summary>Units of the reporting currency for one unit of the other currency, by currency code.</summary>
    [BsonElement("exchange_rates")]
    public Dictionary<string, decimal> ExchangeRates { get; set; } = [];

    /// <summary>Price of one kWh / litre, in the reporting currency, by energy source.</summary>
    [BsonElement("energy_rates")]
    public Dictionary<string, decimal> EnergyRates { get; set; } = [];

    /// <summary>kg CO2e per kWh / litre, by energy source.</summary>
    [BsonElement("emission_factors")]
    public Dictionary<string, decimal> EmissionFactors { get; set; } = [];

    /// <summary>Cost of one hour of downtime, in the reporting currency, by asset criticality.</summary>
    [BsonElement("downtime_cost_per_hour")]
    public Dictionary<string, decimal> DowntimeCostPerHour { get; set; } = [];

    /// <summary>Yearly growth used to project OPEX for years without a budget.</summary>
    [BsonElement("opex_growth_percent")]
    public decimal OpexGrowthPercent { get; set; }

    /// <summary>Added to the purchase cost to estimate a replacement.</summary>
    [BsonElement("replacement_uplift_percent")]
    public decimal ReplacementUpliftPercent { get; set; }
}
