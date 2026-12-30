using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Financial.Domain.Entities;

/// <summary>A generated report, with its file, as it was at the time.</summary>
[BsonIgnoreExtraElements]
public sealed class FinancialReportRun : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("slug")]
    public string Slug { get; set; } = string.Empty;

    [BsonElement("period")]
    public string Period { get; set; } = string.Empty;

    [BsonElement("format")]
    public string Format { get; set; } = string.Empty;

    [BsonElement("record_count")]
    public int RecordCount { get; set; }

    /// <summary>The sites the figures were limited to; empty = all sites.</summary>
    [BsonElement("sites")]
    public List<string> Sites { get; set; } = [];

    [BsonElement("schedule_id")]
    public string? ScheduleId { get; set; }

    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    /// <summary>Why a scheduled report was not made or sent. Status is Completed, Sent or Failed.</summary>
    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("file_name")]
    public string? FileName { get; set; }

    [BsonElement("content_type")]
    public string? ContentType { get; set; }

    [BsonElement("content")]
    public byte[]? Content { get; set; }

    /// <summary>The headings and first rows of the report, for a look without opening the file.</summary>
    [BsonElement("preview_columns")]
    public List<string> PreviewColumns { get; set; } = [];

    [BsonElement("preview_rows")]
    public List<List<string>> PreviewRows { get; set; } = [];
}

[BsonIgnoreExtraElements]
public sealed class FinancialReportSchedule : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("slug")]
    public string Slug { get; set; } = string.Empty;

    /// <summary>Daily, Weekly, Monthly or Quarterly.</summary>
    [BsonElement("frequency")]
    public string Frequency { get; set; } = string.Empty;

    [BsonElement("format")]
    public string Format { get; set; } = string.Empty;

    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    /// <summary>First run; later runs are counted from it.</summary>
    [BsonElement("start")]
    public DateTime Start { get; set; }

    [BsonElement("next_run")]
    public DateTime NextRun { get; set; }

    [BsonElement("site")]
    public string? Site { get; set; }

    /// <summary>What the person who made the schedule may see, so its reports never show more. Null = no limit.</summary>
    [BsonElement("allowed_sites")]
    public List<string>? AllowedSites { get; set; }

    [BsonElement("allowed_categories")]
    public List<string>? AllowedCategories { get; set; }
}
