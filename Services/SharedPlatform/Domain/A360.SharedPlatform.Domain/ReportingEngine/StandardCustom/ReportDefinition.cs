using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.StandardCustom;

/// <summary>
/// A report: which data source it reads, which fields it shows, how it filters, groups, totals and sorts, and the
/// parameters people fill in when they run it. Standard reports are built in (shared by every client, read-only);
/// custom reports are built by people, private to their owner or shared with the client.
/// </summary>
public sealed class ReportDefinition : BaseEntity, IReportCatalogItem
{
    /// <summary>STD-001 for standard reports, RPT-0001 (Numbering Engine) for custom ones.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Free grouping in the report list, e.g. "Movement &amp; Custody".</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary><see cref="ReportKinds"/>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = ReportKinds.Custom;

    /// <summary>Key of the data source (see the sources endpoint).</summary>
    [BsonElement("source")]
    public string Source { get; set; } = null!;

    /// <summary>Fields shown when the report is not grouped.</summary>
    [BsonElement("columns")]
    public List<ReportColumn> Columns { get; set; } = [];

    [BsonElement("filters")]
    public List<ReportFilter> Filters { get; set; } = [];

    [BsonElement("parameters")]
    public List<ReportParameter> Parameters { get; set; } = [];

    /// <summary>Fields to group by ("status", or a date by "requestedAt:month"); empty for a plain list.</summary>
    [BsonElement("group_by")]
    public List<string> GroupBy { get; set; } = [];

    /// <summary>Totals per group (count, sum, average …); used with <see cref="GroupBy"/>, or alone for grand totals.</summary>
    [BsonElement("measures")]
    public List<ReportMeasure> Measures { get; set; } = [];

    [BsonElement("sort")]
    public List<ReportSort> Sort { get; set; } = [];

    [BsonElement("row_limit")]
    public int RowLimit { get; set; } = 1000;

    /// <summary>How the report is drawn by default (and the default for a dashboard widget).</summary>
    [BsonElement("chart")]
    public ReportChart? Chart { get; set; }

    /// <summary><see cref="ReportVisibility"/>.</summary>
    [BsonElement("visibility")]
    public string Visibility { get; set; } = ReportVisibility.Private;

    [BsonElement("owner")]
    public string? Owner { get; set; }

    /// <summary>The owner's keys in lower case (user id, sign-in name, email …).</summary>
    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    /// <summary>For a copy, the code of the report it was copied from.</summary>
    [BsonElement("copied_from")]
    public string? CopiedFrom { get; set; }

    [BsonElement("revision")]
    public long Revision { get; set; }
}

/// <summary>What reports and dashboards share: a code, standard or custom, an owner and sharing.</summary>
public interface IReportCatalogItem
{
    string Id { get; set; }
    string? ClientId { get; set; }
    string Code { get; set; }
    string Name { get; set; }
    string Kind { get; set; }
    string Visibility { get; set; }
    string? Owner { get; set; }
    List<string> OwnerKeys { get; set; }
    long Revision { get; set; }
}

public sealed class ReportColumn
{
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>Heading; the field's label when empty.</summary>
    [BsonElement("label")]
    public string? Label { get; set; }
}

/// <summary>
/// A condition on a field. The value is fixed, or comes from a parameter (<see cref="Parameter"/>) when the report is
/// run; a parameter left empty drops the filter (unless the parameter is required).
/// </summary>
public sealed class ReportFilter
{
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary><see cref="ReportOperators"/>.</summary>
    [BsonElement("operator")]
    public string Operator { get; set; } = ReportOperators.Equal;

    [BsonElement("value")]
    public string? Value { get; set; }

    /// <summary>Second value of "between"; several values of "in" / "notIn" go in <see cref="Values"/>.</summary>
    [BsonElement("value_to")]
    public string? ValueTo { get; set; }

    [BsonElement("values")]
    public List<string>? Values { get; set; }

    [BsonElement("parameter")]
    public string? Parameter { get; set; }
}

public sealed class ReportParameter
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("label")]
    public string? Label { get; set; }

    /// <summary><see cref="ReportFieldTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = ReportFieldTypes.Text;

    [BsonElement("required")]
    public bool Required { get; set; }

    [BsonElement("default")]
    public string? Default { get; set; }

    /// <summary>Choices offered (any value is still accepted for text).</summary>
    [BsonElement("options")]
    public List<string>? Options { get; set; }
}

public sealed class ReportMeasure
{
    /// <summary>Name of the result column; made from the function and field when empty ("count", "sum_occurrences").</summary>
    [BsonElement("key")]
    public string? Key { get; set; }

    /// <summary><see cref="ReportFunctions"/>.</summary>
    [BsonElement("function")]
    public string Function { get; set; } = ReportFunctions.Count;

    /// <summary>The field totalled; none for count.</summary>
    [BsonElement("field")]
    public string? Field { get; set; }

    [BsonElement("label")]
    public string? Label { get; set; }
}

public sealed class ReportSort
{
    /// <summary>A column field, a group-by entry or a measure key.</summary>
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    [BsonElement("descending")]
    public bool Descending { get; set; }
}

public sealed class ReportChart
{
    /// <summary><see cref="ReportChartTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = ReportChartTypes.Table;

    /// <summary>The category axis (a group-by entry); the first group-by when empty.</summary>
    [BsonElement("x")]
    public string? X { get; set; }

    /// <summary>The value series (measure keys); every measure when empty.</summary>
    [BsonElement("y")]
    public List<string>? Y { get; set; }
}

public static class ReportKinds
{
    public const string Standard = "Standard";
    public const string Custom = "Custom";
    public static readonly string[] All = [Standard, Custom];
}

public static class ReportVisibility
{
    /// <summary>Only the owner (and administrators).</summary>
    public const string Private = "Private";

    /// <summary>Everyone of the client who can read the data source.</summary>
    public const string Shared = "Shared";

    public static readonly string[] All = [Private, Shared];
}

public static class ReportFieldTypes
{
    public const string Text = "Text";
    public const string Number = "Number";
    public const string Date = "Date";
    public const string Boolean = "Boolean";
    public static readonly string[] All = [Text, Number, Date, Boolean];
}

public static class ReportOperators
{
    public const string Equal = "eq";
    public const string NotEqual = "ne";
    public const string In = "in";
    public const string NotIn = "notIn";
    public const string Contains = "contains";
    public const string StartsWith = "startsWith";
    public const string GreaterThan = "gt";
    public const string GreaterOrEqual = "gte";
    public const string LessThan = "lt";
    public const string LessOrEqual = "lte";
    public const string Between = "between";
    public const string IsEmpty = "isEmpty";
    public const string IsNotEmpty = "isNotEmpty";

    /// <summary>Dates: from the start of the day N-1 days ago until now ("last 7 days" includes today).</summary>
    public const string LastDays = "lastDays";

    /// <summary>Dates: from now until the end of the day N days ahead.</summary>
    public const string NextDays = "nextDays";

    /// <summary>Dates: in the past (overdue); no value.</summary>
    public const string BeforeNow = "beforeNow";

    /// <summary>Dates: in the future; no value.</summary>
    public const string AfterNow = "afterNow";

    public static readonly string[] All =
        [Equal, NotEqual, In, NotIn, Contains, StartsWith, GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, Between, IsEmpty, IsNotEmpty, LastDays, NextDays, BeforeNow, AfterNow];

    /// <summary>Operators that take no value.</summary>
    public static readonly string[] NoValue = [IsEmpty, IsNotEmpty, BeforeNow, AfterNow];

    public static IReadOnlyList<string> For(string type) => type switch
    {
        ReportFieldTypes.Text => [Equal, NotEqual, In, NotIn, Contains, StartsWith, IsEmpty, IsNotEmpty],
        ReportFieldTypes.Number => [Equal, NotEqual, In, NotIn, GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, Between, IsEmpty, IsNotEmpty],
        ReportFieldTypes.Date => [Equal, GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, Between, LastDays, NextDays, BeforeNow, AfterNow, IsEmpty, IsNotEmpty],
        ReportFieldTypes.Boolean => [Equal, NotEqual, IsEmpty, IsNotEmpty],
        _ => []
    };
}

public static class ReportFunctions
{
    public const string Count = "count";
    public const string CountDistinct = "countDistinct";
    public const string Sum = "sum";
    public const string Average = "avg";
    public const string Min = "min";
    public const string Max = "max";
    public static readonly string[] All = [Count, CountDistinct, Sum, Average, Min, Max];
}

/// <summary>Buckets for grouping by a date: "requestedAt:month".</summary>
public static class ReportDateBuckets
{
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";
    public const string Quarter = "quarter";
    public const string Year = "year";
    public static readonly string[] All = [Day, Week, Month, Quarter, Year];
}

public static class ReportChartTypes
{
    public const string Table = "Table";
    public const string Bar = "Bar";
    public const string HorizontalBar = "HorizontalBar";
    public const string Line = "Line";
    public const string Area = "Area";
    public const string Pie = "Pie";
    public const string Donut = "Donut";
    public const string Kpi = "Kpi";
    public static readonly string[] All = [Table, Bar, HorizontalBar, Line, Area, Pie, Donut, Kpi];

    /// <summary>Charts that need a grouped report (a category axis).</summary>
    public static readonly string[] Grouped = [Bar, HorizontalBar, Line, Area, Pie, Donut];
}
