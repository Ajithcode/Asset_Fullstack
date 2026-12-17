using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.AccessControl;

/// <summary>Access a user or a role has to one document.</summary>
public sealed class DocumentGrant
{
    /// <summary>User or Role.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    /// <summary>The user (as given) or the role name.</summary>
    [BsonElement("principal")]
    public string Principal { get; set; } = null!;

    [BsonElement("name")]
    public string? Name { get; set; }

    /// <summary>View, Edit or Manage.</summary>
    [BsonElement("level")]
    public string Level { get; set; } = null!;

    /// <summary>"user:{key}" for every key the user is known by, or "role:{name}"; lower case.</summary>
    [BsonElement("keys")]
    public List<string> Keys { get; set; } = [];

    [BsonElement("granted_by")]
    public string GrantedBy { get; set; } = null!;

    [BsonElement("granted_at")]
    public DateTime GrantedAt { get; set; }
}

public static class DocumentGrantTypes
{
    public const string User = "User";
    public const string Role = "Role";

    public static readonly string[] All = [User, Role];
}

/// <summary>
/// None; View (see, download, see links); Edit (details, new versions, check-out, links); Manage (access, owner,
/// archive, delete, activity, and override someone else's check-out).
/// </summary>
public static class DocumentAccessLevels
{
    public const string None = "None";
    public const string View = "View";
    public const string Edit = "Edit";
    public const string Manage = "Manage";

    public static readonly string[] Grantable = [View, Edit, Manage];

    public static int Rank(string? level) => level switch { View => 1, Edit => 2, Manage => 3, _ => 0 };

    public static string Max(string a, string b) => Rank(a) >= Rank(b) ? a : b;
}

public static class DocumentVisibility
{
    public const string Everyone = "Everyone";
    public const string Restricted = "Restricted";

    public static readonly string[] All = [Everyone, Restricted];
}

/// <summary>What happened to a document and who did it (uploads, downloads, check-outs, access and link changes).</summary>
public sealed class DocumentActivity : BaseEntity
{
    [BsonElement("document_id")]
    public string DocumentId { get; set; } = null!;

    [BsonElement("document_code")]
    public string DocumentCode { get; set; } = null!;

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("version")]
    public int? Version { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("detail")]
    public string? Detail { get; set; }
}

public static class DocumentActions
{
    public const string VersionApproved = "VersionApproved";
    public const string VersionRejected = "VersionRejected";
    public const string VersionMadeCurrent = "VersionMadeCurrent";
    public const string Moved = "Moved";
    public const string Uploaded = "Uploaded";
    public const string VersionAdded = "VersionAdded";
    public const string VersionRestored = "VersionRestored";
    public const string Downloaded = "Downloaded";
    public const string DetailsChanged = "DetailsChanged";
    public const string CheckedOut = "CheckedOut";
    public const string CheckedIn = "CheckedIn";
    public const string CheckOutCancelled = "CheckOutCancelled";
    public const string AccessChanged = "AccessChanged";
    public const string OwnerChanged = "OwnerChanged";
    public const string Linked = "Linked";
    public const string Unlinked = "Unlinked";
    public const string Archived = "Archived";
    public const string Reactivated = "Reactivated";
    public const string Deleted = "Deleted";
}
