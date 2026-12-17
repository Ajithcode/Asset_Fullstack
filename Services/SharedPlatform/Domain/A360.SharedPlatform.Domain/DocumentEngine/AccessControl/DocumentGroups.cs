using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.DocumentEngine.AccessControl;

/// <summary>A member of a user group: a user, or every user with a role.</summary>
public sealed class DocumentGroupMember
{
    /// <summary>User or Role (<see cref="DocumentGrantTypes"/>).</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    [BsonElement("principal")]
    public string Principal { get; set; } = null!;

    [BsonElement("name")]
    public string? Name { get; set; }

    /// <summary>"user:{key}" for each key the user is known by, or "role:{name}"; lower case.</summary>
    [BsonElement("keys")]
    public List<string> Keys { get; set; } = [];
}

/// <summary>One column of the permission matrix: what the group may do in a scope (all documents, or a folder and below).</summary>
public sealed class DocumentGroupPermission
{
    /// <summary>"all" or a folder id.</summary>
    [BsonElement("scope")]
    public string Scope { get; set; } = null!;

    [BsonElement("scope_name")]
    public string ScopeName { get; set; } = null!;

    [BsonElement("actions")]
    public List<string> Actions { get; set; } = [];
}

/// <summary>
/// A user group of the Document Engine (Access Control › User Groups): members and a permission matrix. Group rights add
/// to what module permissions give, on documents shared with Everyone; Restricted documents stay with their owner and
/// grants. Status (BaseEntity) Active / Inactive (gives nothing).
/// </summary>
public sealed class DocumentUserGroup : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("members")]
    public List<DocumentGroupMember> Members { get; set; } = [];

    /// <summary>Every member key, for finding a person's groups.</summary>
    [BsonElement("member_keys")]
    public List<string> MemberKeys { get; set; } = [];

    [BsonElement("permissions")]
    public List<DocumentGroupPermission> Permissions { get; set; } = [];
}

/// <summary>What a scope of the matrix lets one do.</summary>
public static class DocumentPermissions
{
    public const string View = "View";
    public const string Upload = "Upload";
    public const string Edit = "Edit";
    public const string Approve = "Approve";
    public const string Delete = "Delete";
    public const string ManagePermissions = "ManagePermissions";

    public static readonly string[] All = [View, Upload, Edit, Approve, Delete, ManagePermissions];

    /// <summary>The document access level the actions give: Delete / Manage Permissions → Manage, Edit → Edit, the rest → View.</summary>
    public static string LevelOf(IEnumerable<string> actions)
    {
        var set = actions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return set.Count == 0 ? DocumentAccessLevels.None
            : set.Contains(Delete) || set.Contains(ManagePermissions) ? DocumentAccessLevels.Manage
            : set.Contains(Edit) ? DocumentAccessLevels.Edit
            : DocumentAccessLevels.View;
    }

    /// <summary>A permission from its key ("Edit") or its screen label ("Edit / Update", "Edit/Update", "Read"); null when unknown.</summary>
    public static string? Parse(string? value)
    {
        var text = new string((value ?? "").Where(char.IsLetter).ToArray());
        return All.FirstOrDefault(p => p.Equals(text, StringComparison.OrdinalIgnoreCase))
               ?? All.FirstOrDefault(p => new string(Label(p).Where(char.IsLetter).ToArray()).Equals(text, StringComparison.OrdinalIgnoreCase))
               ?? (text.ToLowerInvariant() switch { "read" => View, "update" => Edit, "reject" => Approve, "manage" => ManagePermissions, _ => null });
    }

    public static string Label(string action) => action switch
    {
        View => "View / Read", Upload => "Upload", Edit => "Edit / Update", Approve => "Approve / Reject", Delete => "Delete",
        ManagePermissions => "Manage Permissions", _ => action
    };
}

/// <summary>One item a policy covers: a folder (and below), a document type, a module (documents linked to its records), a user or a user group (documents they own), or a tag.</summary>
public sealed class DocumentPolicyScope
{
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    [BsonElement("value")]
    public string Value { get; set; } = null!;

    [BsonElement("label")]
    public string Label { get; set; } = null!;

    /// <summary>For User scopes: the owner keys matched ("user:…").</summary>
    [BsonElement("keys")]
    public List<string> Keys { get; set; } = [];
}

/// <summary>
/// An access policy (Access Control › Access Policy): gives a group's members the policy's permissions on the documents
/// its scope covers. Status Active / Inactive.
/// </summary>
public sealed class DocumentPolicy : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>"Applies To": the group.</summary>
    [BsonElement("group_id")]
    public string GroupId { get; set; } = null!;

    [BsonElement("group_name")]
    public string GroupName { get; set; } = null!;

    /// <summary>Folder / Document Type, Module, User / Group or Metadata (<see cref="DocumentPolicyScopeTypes"/>).</summary>
    [BsonElement("scope_type")]
    public string ScopeType { get; set; } = null!;

    [BsonElement("scopes")]
    public List<DocumentPolicyScope> Scopes { get; set; } = [];

    [BsonElement("permissions")]
    public List<string> Permissions { get; set; } = [];
}

public static class DocumentPolicyScopeTypes
{
    public const string FolderOrType = "Folder / Document Type";
    public const string Module = "Module";
    public const string UserOrGroup = "User / Group";
    public const string Metadata = "Metadata";

    public static readonly string[] All = [FolderOrType, Module, UserOrGroup, Metadata];

    /// <summary>The item types each scope type takes.</summary>
    public static string[] ItemTypes(string scopeType) => scopeType switch
    {
        FolderOrType => [DocumentScopeItems.Folder, DocumentScopeItems.DocumentType],
        Module => [DocumentScopeItems.Module],
        UserOrGroup => [DocumentScopeItems.User, DocumentScopeItems.Group],
        _ => [DocumentScopeItems.Tag, DocumentScopeItems.DocumentType]
    };
}

public static class DocumentScopeItems
{
    public const string Folder = "Folder";
    public const string DocumentType = "DocumentType";
    public const string Module = "Module";
    public const string User = "User";
    public const string Group = "Group";
    public const string Tag = "Tag";
}

public static class DocumentGroupStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
