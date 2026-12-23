using A360.Domain.Entities;
using A360.SharedPlatform.Domain.ReportingEngine.StandardCustom;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.Dashboard;

/// <summary>
/// A dashboard: a grid of widgets, each showing a report (standard or custom) as a KPI, chart or table. Standard
/// dashboards are built in; custom ones belong to their owner and may be shared with the client.
/// </summary>
public sealed class ReportDashboard : BaseEntity, IReportCatalogItem
{
    /// <summary>STD-DSH-001 for standard dashboards, DSH-001 (Numbering Engine) for custom ones.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary><see cref="ReportKinds"/>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = ReportKinds.Custom;

    /// <summary>The module the dashboard is about; null for "All Modules".</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("team_roles")]
    public List<string> TeamRoles { get; set; } = [];

    /// <summary>Roles that may also change it (Access &amp; Sharing › Edit), among those who see it.</summary>
    [BsonElement("edit_roles")]
    public List<string> EditRoles { get; set; } = [];

    [BsonElement("widgets")]
    public List<DashboardWidget> Widgets { get; set; } = [];

    /// <summary>Values given to every widget's report parameters of the same name (a widget's own values win).</summary>
    [BsonElement("parameters")]
    public Dictionary<string, string> Parameters { get; set; } = [];

    /// <summary>Seconds between automatic refreshes in the browser; 0 for none.</summary>
    [BsonElement("refresh_seconds")]
    public int RefreshSeconds { get; set; }

    /// <summary><see cref="ReportVisibility"/>.</summary>
    [BsonElement("visibility")]
    public string Visibility { get; set; } = ReportVisibility.Private;

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; }
}

public sealed class DashboardWidget
{
    /// <summary>Unique in the dashboard ("w1").</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("title")]
    public string? Title { get; set; }

    /// <summary><see cref="ReportChartTypes"/>; the report's own chart when empty.</summary>
    [BsonElement("type")]
    public string? Type { get; set; }

    /// <summary>The report shown, by code (STD-001, RPT-0004); none for a KPI table.</summary>
    [BsonElement("report_code")]
    public string? ReportCode { get; set; }

    /// <summary>The Widget Library entry it was added from (code).</summary>
    [BsonElement("library_code")]
    public string? LibraryCode { get; set; }

    /// <summary>For a KPI table: the KPIs shown (codes), in order.</summary>
    [BsonElement("kpi_codes")]
    public List<string> KpiCodes { get; set; } = [];

    /// <summary>Fixed parameter values for this widget.</summary>
    [BsonElement("parameters")]
    public Dictionary<string, string> Parameters { get; set; } = [];

    /// <summary>For a KPI: the measure shown (the first one when empty).</summary>
    [BsonElement("measure")]
    public string? Measure { get; set; }

    /// <summary>Rows drawn at most (top N); the report's limit when 0.</summary>
    [BsonElement("max_rows")]
    public int MaxRows { get; set; }

    /// <summary>Grid position and size, in columns of a 12-column grid and rows.</summary>
    [BsonElement("x")]
    public int X { get; set; }

    [BsonElement("y")]
    public int Y { get; set; }

    [BsonElement("w")]
    public int W { get; set; } = 4;

    [BsonElement("h")]
    public int H { get; set; } = 3;
}
