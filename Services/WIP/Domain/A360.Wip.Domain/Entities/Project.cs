using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>A project that groups jobs and the assets allocated to them. Status: Planned, Active, On Hold, Completed, Cancelled.</summary>
[BsonIgnoreExtraElements]
public class Project : BaseEntity
{
    [BsonElement("project_code")]
    public string ProjectCode { get; set; } = null!;

    [BsonElement("project_name")]
    public string ProjectName { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    [BsonElement("manager")]
    public string? Manager { get; set; }

    [BsonElement("start_date")]
    public DateTime? StartDate { get; set; }

    [BsonElement("end_date")]
    public DateTime? EndDate { get; set; }
}
