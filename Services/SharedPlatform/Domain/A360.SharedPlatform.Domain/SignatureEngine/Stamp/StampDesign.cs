using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SignatureEngine.Stamp;

/// <summary>
/// A stamp people can put on documents and records ("APPROVED", "QC PASSED", the company seal …): its words, the line
/// under them (with {DATE} {TIME} {USER} {REFERENCE} {NUMBER}), look (shape, colour, border, tilt) and who may use it
/// (no users / roles: anyone with Shared Platform Services edit). Named StampDesign because Stamp is the namespace.
/// Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class StampDesign : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Approval, Status, Received, CompanySeal or Custom.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = StampTypes.Approval;

    [BsonElement("text")]
    public string Text { get; set; } = null!;

    [BsonElement("sub_text")]
    public string? SubText { get; set; }

    /// <summary>Text round the edge of a circular seal, e.g. the company name.</summary>
    [BsonElement("ring_text")]
    public string? RingText { get; set; }

    [BsonElement("shape")]
    public string Shape { get; set; } = StampShapes.Rectangle;

    /// <summary>#RRGGBB.</summary>
    [BsonElement("color")]
    public string Color { get; set; } = "#1E7B34";

    [BsonElement("double_border")]
    public bool DoubleBorder { get; set; }

    /// <summary>Tilt in degrees, -30 to 30.</summary>
    [BsonElement("rotation")]
    public int Rotation { get; set; }

    [BsonElement("allowed_users")]
    public List<string> AllowedUsers { get; set; } = [];

    [BsonElement("allowed_roles")]
    public List<string> AllowedRoles { get; set; } = [];

    /// <summary>"user:…" / "role:…" keys of AllowedUsers and AllowedRoles, lower case.</summary>
    [BsonElement("allowed_keys")]
    public List<string> AllowedKeys { get; set; } = [];
}

public static class StampTypes
{
    public const string Approval = "Approval";
    public const string Status = "Status";
    public const string Received = "Received";
    public const string CompanySeal = "CompanySeal";
    public const string Custom = "Custom";

    public static readonly string[] All = [Approval, Status, Received, CompanySeal, Custom];
}

public static class StampShapes
{
    public const string Rectangle = "Rectangle";
    public const string Rounded = "Rounded";
    public const string Circle = "Circle";

    public static readonly string[] All = [Rectangle, Rounded, Circle];
}

public static class StampDesignStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

/// <summary>
/// A stamp put on a subject: the words as printed (tokens filled in), where it sits (page, x, y for the viewer to draw
/// it), who put it and when, sealed like a signature. Status (BaseEntity) Valid / Revoked.
/// </summary>
public sealed class StampImpression : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("stamp_id")]
    public string StampId { get; set; } = null!;

    [BsonElement("stamp_code")]
    public string StampCode { get; set; } = null!;

    [BsonElement("stamp_name")]
    public string StampName { get; set; } = null!;

    [BsonElement("subject")]
    public SignatureSubject Subject { get; set; } = null!;

    [BsonElement("text")]
    public string Text { get; set; } = null!;

    [BsonElement("sub_text")]
    public string? SubText { get; set; }

    [BsonElement("ring_text")]
    public string? RingText { get; set; }

    // The look at the time it was applied.
    [BsonElement("shape")]
    public string Shape { get; set; } = null!;

    [BsonElement("color")]
    public string Color { get; set; } = null!;

    [BsonElement("double_border")]
    public bool DoubleBorder { get; set; }

    [BsonElement("rotation")]
    public int Rotation { get; set; }

    [BsonElement("page")]
    public int? Page { get; set; }

    /// <summary>Position on the page, 0–1 from the left / top.</summary>
    [BsonElement("x")]
    public double? X { get; set; }

    [BsonElement("y")]
    public double? Y { get; set; }

    [BsonElement("comment")]
    public string? Comment { get; set; }

    [BsonElement("applied_by")]
    public string AppliedBy { get; set; } = null!;

    [BsonElement("applied_by_keys")]
    public List<string> AppliedByKeys { get; set; } = [];

    [BsonElement("applied_at")]
    public DateTime AppliedAt { get; set; }

    [BsonElement("request_id")]
    public string? RequestId { get; set; }

    [BsonElement("seal")]
    public string Seal { get; set; } = null!;

    [BsonElement("seal_key_id")]
    public string SealKeyId { get; set; } = null!;

    [BsonElement("revoked_at")]
    public DateTime? RevokedAt { get; set; }

    [BsonElement("revoked_by")]
    public string? RevokedBy { get; set; }

    [BsonElement("revoke_reason")]
    public string? RevokeReason { get; set; }
}
