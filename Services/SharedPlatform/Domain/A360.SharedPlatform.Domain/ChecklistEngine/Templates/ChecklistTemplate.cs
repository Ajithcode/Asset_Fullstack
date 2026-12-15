using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ChecklistEngine.Templates;

/// <summary>
/// A checklist template: sections of items plus scoring rules. The draft can change freely; publishing copies it into a
/// numbered, read-only <see cref="ChecklistTemplateVersion"/> that new checklists use. Status: Draft, Published or
/// Archived (no new checklists).
/// </summary>
public sealed class ChecklistTemplate : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>e.g. "Pre-use", "Handover", "Safety".</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary>Modules it is meant for; empty = any module.</summary>
    [BsonElement("modules")]
    public List<string> Modules { get; set; } = [];

    /// <summary>Asset categories it is meant for; empty = any.</summary>
    [BsonElement("asset_categories")]
    public List<string> AssetCategories { get; set; } = [];

    /// <summary>Free tags the search box also matches.</summary>
    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>What the checklist is filled in for: Asset, Location, Work Order …; see ChecklistEngineSettings.ApplicableTo.</summary>
    [BsonElement("applicable_to")]
    public string? ApplicableTo { get; set; }

    /// <summary>SLA / Frequency: how often it is done (Daily, Weekly, … On Demand).</summary>
    [BsonElement("frequency")]
    public string? Frequency { get; set; }

    /// <summary>Version label of the draft, e.g. "v1.0"; publishing gives it to the new version (or the next minor one when taken).</summary>
    [BsonElement("version_label")]
    public string? VersionLabel { get; set; }

    /// <summary>Number of Items planned when the template was created (the draft's real count is shown once it has items).</summary>
    [BsonElement("planned_item_count")]
    public int? PlannedItemCount { get; set; }

    /// <summary>The live version's label (e.g. "v2.1").</summary>
    [BsonElement("published_version_label")]
    public string? PublishedVersionLabel { get; set; }

    [BsonElement("draft")]
    public ChecklistTemplateContent Draft { get; set; } = new();

    [BsonElement("draft_updated_at")]
    public DateTime? DraftUpdatedAt { get; set; }

    [BsonElement("published_version")]
    public int? PublishedVersion { get; set; }

    [BsonElement("latest_version")]
    public int LatestVersion { get; set; }

    [BsonElement("published_at")]
    public DateTime? PublishedAt { get; set; }

    [BsonElement("published_by")]
    public string? PublishedBy { get; set; }

    [BsonIgnore]
    public bool HasUnpublishedChanges => PublishedAt is null || (DraftUpdatedAt is { } updated && updated > PublishedAt);
}

public sealed class ChecklistTemplateContent
{
    [BsonElement("sections")]
    public List<ChecklistSection> Sections { get; set; } = [];

    [BsonElement("settings")]
    public ChecklistSettings Settings { get; set; } = new();

    public IEnumerable<(ChecklistSection Section, ChecklistTemplateItem Item)> AllItems() =>
        Sections.SelectMany(section => section.Items.Select(item => (section, item)));
}

public sealed class ChecklistSection
{
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("items")]
    public List<ChecklistTemplateItem> Items { get; set; } = [];
}

/// <summary>An item on a template: a copy of a library item (<see cref="LibraryItemId"/>) or one written for this template only.</summary>
public sealed class ChecklistTemplateItem
{
    /// <summary>Unique within the template; answers refer to it.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("library_item_id")]
    public string? LibraryItemId { get; set; }

    [BsonElement("library_item_code")]
    public string? LibraryItemCode { get; set; }

    /// <summary>The library item's revision this copy was taken from.</summary>
    [BsonElement("library_revision")]
    public int? LibraryRevision { get; set; }

    [BsonElement("definition")]
    public ChecklistItems.ChecklistItemDefinition? Definition { get; set; }
}

public sealed class ChecklistSettings
{
    /// <summary>None (pass when nothing failed) or Weighted (pass when the score reaches <see cref="PassPercent"/>).</summary>
    [BsonElement("scoring_method")]
    public string ScoringMethod { get; set; } = ChecklistScoringMethods.None;

    [BsonElement("pass_percent")]
    public double PassPercent { get; set; } = 80;

    /// <summary>Any failed critical item fails the checklist, even with a passing score.</summary>
    [BsonElement("critical_failure_fails")]
    public bool CriticalFailureFails { get; set; } = true;

    /// <summary>The person completing it signs off.</summary>
    [BsonElement("signature_required")]
    public bool SignatureRequired { get; set; }
}

/// <summary>A published, never-changed copy of a template; a checklist keeps the version it started on.</summary>
public sealed class ChecklistTemplateVersion : BaseEntity
{
    [BsonElement("template_id")]
    public string TemplateId { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("version")]
    public int Version { get; set; }

    /// <summary>e.g. "v2.1".</summary>
    [BsonElement("label")]
    public string? Label { get; set; }

    [BsonElement("content")]
    public ChecklistTemplateContent Content { get; set; } = new();

    [BsonElement("notes")]
    public string? Notes { get; set; }

    [BsonElement("published_by")]
    public string? PublishedBy { get; set; }

    [BsonElement("published_at")]
    public DateTime PublishedAt { get; set; }
}

public static class ChecklistScoringMethods
{
    public const string None = "None";
    public const string Weighted = "Weighted";

    public static readonly string[] All = [None, Weighted];
}

public static class ChecklistTemplateStatus
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";

    /// <summary>How the screens name the statuses: Draft, Active (published), Inactive (archived).</summary>
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] ScreenStatuses = [Draft, Active, Inactive];

    public static string ScreenName(string? status) => status switch
    {
        Published => Active,
        Archived => Inactive,
        _ => Draft
    };

    /// <summary>The stored status for a screen or stored name; null when unknown.</summary>
    public static string? Stored(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "draft" => Draft,
        "active" or "published" => Published,
        "inactive" or "archived" => Archived,
        _ => null
    };
}
