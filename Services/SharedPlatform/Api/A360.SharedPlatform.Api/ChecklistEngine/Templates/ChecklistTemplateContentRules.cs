namespace A360.SharedPlatform.Api.ChecklistEngine.Templates;

/// <param name="Severity">Error (publishing is refused) or Warning.</param>
public sealed record ChecklistTemplateIssue(string Severity, string? ItemKey, string Message)
{
    public const string Error = "Error";
    public const string Warning = "Warning";
}

/// <summary>
/// Builds and checks a template's content: section / item keys are filled in when missing, library items are copied in
/// (their definition, code and revision), and every item must have a valid definition before the template is published.
/// </summary>
public static class ChecklistTemplateContentRules
{
    public const int MaxItems = 500;

    /// <summary>
    /// Fills in keys, normalizes definitions and copies library items that have no definition yet (or all of them when
    /// <paramref name="refreshLibraryItems"/>). Returns problems that stop saving (unknown or inactive library items).
    /// </summary>
    public static async Task<List<string>> ComposeAsync(
        ChecklistTemplateContent content, ChecklistItemRepository library, string? clientId, bool refreshLibraryItems, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        content.Sections ??= [];
        content.Settings ??= new ChecklistSettings();
        content.Settings.ScoringMethod = ChecklistScoringMethods.All.FirstOrDefault(m => m.Equals(content.Settings.ScoringMethod?.Trim(), StringComparison.OrdinalIgnoreCase))
                                         ?? content.Settings.ScoringMethod?.Trim() ?? ChecklistScoringMethods.None;

        var ids = content.Sections.SelectMany(s => s.Items ?? []).Select(i => i.LibraryItemId).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id!);
        var libraryItems = (await library.GetManyAsync(ids, clientId, cancellationToken)).ToDictionary(i => i.Id);

        var itemNumber = 0;
        for (var s = 0; s < content.Sections.Count; s++)
        {
            var section = content.Sections[s];
            section.Key = string.IsNullOrWhiteSpace(section.Key) ? $"s{s + 1}" : section.Key.Trim();
            section.Title = section.Title?.Trim()!;
            section.Items ??= [];
            foreach (var item in section.Items)
            {
                itemNumber++;
                item.LibraryItemId = string.IsNullOrWhiteSpace(item.LibraryItemId) ? null : item.LibraryItemId.Trim();
                if (item.LibraryItemId is not null)
                {
                    if (!libraryItems.TryGetValue(item.LibraryItemId, out var source))
                    {
                        errors.Add($"Library item {item.LibraryItemCode ?? item.LibraryItemId} doesn't exist.");
                        continue;
                    }

                    if (item.Definition is null || refreshLibraryItems)
                    {
                        if (source.Status == ChecklistItemStatus.Inactive)
                        {
                            errors.Add($"Library item {source.Code} is inactive.");
                            continue;
                        }

                        item.Definition = Copy(source.Definition);
                        item.LibraryRevision = source.Revision;
                    }

                    item.LibraryItemCode = source.Code;
                }
                else
                {
                    item.LibraryItemCode = null;
                    item.LibraryRevision = null;
                }

                item.Key = string.IsNullOrWhiteSpace(item.Key) ? item.LibraryItemCode?.ToLowerInvariant() ?? $"item-{itemNumber}" : item.Key.Trim();
                if (item.Definition is not null)
                {
                    ChecklistItemRules.Normalize(item.Definition);
                }
            }
        }

        return errors;
    }

    public static IReadOnlyList<ChecklistTemplateIssue> Validate(ChecklistTemplateContent content)
    {
        var issues = new List<ChecklistTemplateIssue>();
        void Error(string? key, string message) => issues.Add(new(ChecklistTemplateIssue.Error, key, message));

        if (content.Sections.Count == 0 || !content.Sections.Any(s => s.Items.Count > 0))
        {
            Error(null, "Add at least one section with one item.");
        }

        var count = content.Sections.Sum(s => s.Items.Count);
        if (count > MaxItems) Error(null, $"A template can have at most {MaxItems} items.");

        var sectionKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var itemKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in content.Sections)
        {
            if (!sectionKeys.Add(section.Key)) Error(null, $"Section key \"{section.Key}\" is used more than once.");
            if (string.IsNullOrWhiteSpace(section.Title)) Error(null, $"Section {section.Key} needs a title.");
            if (section.Items.Count == 0) issues.Add(new(ChecklistTemplateIssue.Warning, null, $"Section \"{section.Title}\" has no items."));
            foreach (var item in section.Items)
            {
                if (!itemKeys.Add(item.Key)) Error(item.Key, $"Item key \"{item.Key}\" is used more than once.");
                foreach (var problem in ChecklistItemRules.Validate(item.Definition))
                {
                    Error(item.Key, problem);
                }
            }
        }

        var settings = content.Settings;
        if (!ChecklistScoringMethods.All.Contains(settings.ScoringMethod)) Error(null, $"Scoring method must be {string.Join(" or ", ChecklistScoringMethods.All)}.");
        if (settings.PassPercent is < 0 or > 100) Error(null, "Pass percent must be between 0 and 100.");
        if (settings.ScoringMethod == ChecklistScoringMethods.Weighted
            && !content.AllItems().Any(x => x.Item.Definition is { } d && ChecklistResponseTypes.CanFail(d.ResponseType) && d.Weight > 0))
            Error(null, "Weighted scoring needs at least one item that can fail and has a weight.");
        return issues;
    }

    /// <summary>A deep copy (through BSON), so templates and checklists never share an object with the library.</summary>
    public static T Copy<T>(T value) =>
        MongoDB.Bson.Serialization.BsonSerializer.Deserialize<T>(MongoDB.Bson.BsonExtensionMethods.ToBson(value));
}
