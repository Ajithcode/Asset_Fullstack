using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.StandardCustom;

/// <summary>
/// A report template ("Save as Template" in the report builder, the Report Templates tab): a report's design without
/// its own code, used to start new reports. Standard templates are built in; custom ones follow the report sharing rules.
/// </summary>
public sealed class ReportTemplate : BaseEntity, IReportCatalogItem
{
    /// <summary>STD-TPL-001 for standard templates, TPL-001 (Numbering Engine) for custom ones.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("kind")]
    public string Kind { get; set; } = ReportKinds.Custom;

    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("report_type")]
    public string? ReportType { get; set; }

    [BsonElement("source")]
    public string Source { get; set; } = null!;

    [BsonElement("columns")]
    public List<ReportColumn> Columns { get; set; } = [];

    [BsonElement("filters")]
    public List<ReportFilter> Filters { get; set; } = [];

    [BsonElement("parameters")]
    public List<ReportParameter> Parameters { get; set; } = [];

    [BsonElement("group_by")]
    public List<string> GroupBy { get; set; } = [];

    [BsonElement("measures")]
    public List<ReportMeasure> Measures { get; set; } = [];

    [BsonElement("sort")]
    public List<ReportSort> Sort { get; set; } = [];

    [BsonElement("row_limit")]
    public int RowLimit { get; set; } = 1000;

    [BsonElement("chart")]
    public ReportChart? Chart { get; set; }

    [BsonElement("visibility")]
    public string Visibility { get; set; } = ReportVisibility.Private;

    [BsonElement("team_roles")]
    public List<string> TeamRoles { get; set; } = [];

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    /// <summary>Reports made from the template.</summary>
    [BsonElement("use_count")]
    public long UseCount { get; set; }

    [BsonElement("revision")]
    public long Revision { get; set; }
}
