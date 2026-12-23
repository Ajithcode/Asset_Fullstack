using System.Globalization;

namespace A360.SharedPlatform.Api.DocumentEngine.Governance;

/// <summary>The settings in force for a client: its own, within what the service is configured for.</summary>
public sealed record EffectiveDocumentSettings(
    int MaxFileSizeMb, IReadOnlyList<string> Extensions, bool KeepHistory, bool ApprovalRequired, int? DefaultRetentionYears)
{
    public long MaxBytes => MaxFileSizeMb * 1024L * 1024L;
}

/// <summary>What the retention policies ask for now, and in the next 30 days.</summary>
/// <param name="Held">Documents of a type on legal hold.</param>
/// <param name="Skipped">Due, but linked to records (deleting) or checked out.</param>
public sealed record RetentionFigures(
    long Archived, int DueToArchive, int DueToDelete, int DueForReview, int ArchiveWithin30Days, int Held, int Skipped);

public sealed record RetentionRun(int Archived, int Deleted, int Reviews, int Skipped, IReadOnlyList<string> Problems);

/// <summary>
/// The rules the client set for its documents: metadata fields and the search index, retention with legal hold, and the
/// engine's settings. Document Storage and Version Control ask it before they store, publish or delete.
/// </summary>
public sealed class DocumentGovernanceService(
    DocumentMetadataFieldRepository fields, DocumentRetentionRepository retention, DocumentOptionsRepository options, PlatformDocumentRepository documents,
    DocumentEngineSettings settings)
{
    private readonly Dictionary<string, EffectiveDocumentSettings> _settings = [];
    private readonly Dictionary<string, IReadOnlyList<DocumentRetentionPolicy>> _policies = [];

    // ---------- settings ----------

    public async Task<EffectiveDocumentSettings> SettingsAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (_settings.TryGetValue(clientId ?? "", out var known)) return known;
        return _settings[clientId ?? ""] = Effective(await options.GetAsync(clientId, cancellationToken));
    }

    /// <summary>The client's choices can't go beyond the configuration (which may have changed since).</summary>
    public EffectiveDocumentSettings Effective(DocumentEngineOptions? own)
    {
        var allowed = settings.AllowedExtensions.Select(e => e.ToLowerInvariant()).Distinct().ToList();
        var chosen = own?.Extensions is { } mine ? allowed.Intersect(mine).ToList() : allowed;
        return new EffectiveDocumentSettings(Math.Clamp(own?.MaxFileSizeMb ?? settings.MaxFileSizeMb, 1, Math.Max(1, settings.MaxFileSizeMb)), chosen,
            own?.KeepHistory ?? true, own?.ApprovalRequired ?? true, own?.DefaultRetentionYears);
    }

    public void Forget() { _settings.Clear(); _policies.Clear(); }

    // ---------- metadata ----------

    /// <summary>Checks the values given for the client's fields (by name or id); with <paramref name="requireAll"/> the required ones must be there.</summary>
    public async Task<List<DocumentMetadataValue>> CheckAsync(
        string? clientId, IReadOnlyDictionary<string, string?> values, IReadOnlyList<DocumentMetadataValue> current, string? folderPath, string? documentType, bool requireAll,
        CancellationToken cancellationToken)
    {
        var all = await fields.ListAsync(clientId, cancellationToken);
        var kept = current.ToDictionary(v => v.FieldId);
        foreach (var (key, given) in values)
        {
            var field = all.FirstOrDefault(f => f.Id == key || f.Name.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase))
                        ?? throw PlatformException.Invalid($"There is no metadata field {key}");
            if (DocumentText.Clean(given, 1000) is not { } value) kept.Remove(field.Id);
            else kept[field.Id] = new DocumentMetadataValue { FieldId = field.Id, Name = field.Name, Value = Check(field, value) };
        }

        if (requireAll && all.FirstOrDefault(f => f.Required && f.AppliesTo(folderPath, documentType) && !kept.ContainsKey(f.Id)) is { } missing)
        {
            throw PlatformException.Invalid($"{missing.Name} is required");
        }

        return all.Where(f => kept.ContainsKey(f.Id)).Select(f => kept[f.Id]).ToList();
    }

    private static string Check(DocumentMetadataField field, string value)
    {
        switch (field.Type)
        {
            case DocumentMetadataTypes.Number:
                return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                    ? number.ToString(CultureInfo.InvariantCulture) : throw PlatformException.Invalid($"{field.Name} is a number");
            case DocumentMetadataTypes.Date:
                return DateTime.TryParseExact(value.Length > 10 ? value[..10] : value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : throw PlatformException.Invalid($"{field.Name} is a date (yyyy-MM-dd)");
            case DocumentMetadataTypes.Boolean:
                return value.ToLowerInvariant() switch
                {
                    "yes" or "true" => "Yes", "no" or "false" => "No", _ => throw PlatformException.Invalid($"{field.Name} is Yes or No")
                };
            default:
                return value.Length <= 200 ? value : throw PlatformException.Invalid($"{field.Name} is at most 200 characters");
        }
    }

    /// <summary>Puts the values on the document and works out what the search finds it by.</summary>
    public async Task IndexAsync(PlatformDocument document, List<DocumentMetadataValue> values, CancellationToken cancellationToken)
    {
        document.Metadata = values;
        document.IndexText = TextOf(await fields.ListAsync(document.ClientId, cancellationToken))(values);
        document.IndexedAt = DateTime.UtcNow;
    }

    public async Task<long> ReindexAsync(string? clientId, CancellationToken cancellationToken) =>
        await documents.ReindexAsync(clientId, TextOf(await fields.ListAsync(clientId, cancellationToken)), DateTime.UtcNow, cancellationToken);

    private static Func<IReadOnlyList<DocumentMetadataValue>, string?> TextOf(IReadOnlyList<DocumentMetadataField> all)
    {
        var indexed = all.Where(f => f.Indexed).Select(f => f.Id).ToHashSet();
        return values => values.Where(v => indexed.Contains(v.FieldId)).Select(v => v.Value).ToList() is { Count: > 0 } found ? string.Join("\n", found) : null;
    }

    // ---------- retention ----------

    private async Task<IReadOnlyList<DocumentRetentionPolicy>> ActiveAsync(string? clientId, CancellationToken cancellationToken) =>
        _policies.TryGetValue(clientId ?? "", out var known)
            ? known
            : _policies[clientId ?? ""] = (await retention.ListAsync(clientId, cancellationToken)).Where(p => p.Status == DocumentRetentionStatus.Active).ToList();

    /// <summary>The policy of the type, else the one for any type.</summary>
    public static DocumentRetentionPolicy? PolicyFor(string? documentType, IReadOnlyList<DocumentRetentionPolicy> active) =>
        active.FirstOrDefault(p => documentType is not null && p.DocumentType.Equals(documentType.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? active.FirstOrDefault(p => p.DocumentType == DocumentRetentionActions.AnyType);

    /// <summary>Refuses while the document's type is on legal hold.</summary>
    public async Task RequireNoHoldAsync(PlatformDocument document, CancellationToken cancellationToken)
    {
        if (PolicyFor(document.Category, await ActiveAsync(document.ClientId, cancellationToken)) is { LegalHold: true } policy)
        {
            throw PlatformException.Conflict($"{document.Code} is under legal hold (retention policy {policy.Name}) and can't be deleted");
        }
    }

    public sealed record Due(DocumentAge Document, string Action, DocumentRetentionPolicy? Policy, bool Blocked);

    /// <summary>What is due by <paramref name="at"/>; documents on hold, or already dealt with, are left out.</summary>
    public async Task<(IReadOnlyList<Due> Due, int Held, long Archived)> DueAsync(string? clientId, DateTime at, CancellationToken cancellationToken)
    {
        var active = await ActiveAsync(clientId, cancellationToken);
        var years = (await SettingsAsync(clientId, cancellationToken)).DefaultRetentionYears;
        var due = new List<Due>();
        int held = 0, archived = 0;
        foreach (var document in await documents.AgesAsync(clientId, cancellationToken))
        {
            if (document.Status == PlatformDocumentStatus.Archived) archived++;
            var policy = PolicyFor(document.Category, active);
            if (policy?.LegalHold == true) { held++; continue; }
            if ((policy?.Years ?? years) is not { } keep || document.CreatedAt is not { } created || created.AddYears(keep) > at) continue;
            var action = policy?.After ?? DocumentRetentionActions.Archive;
            if (action == DocumentRetentionActions.Archive && document.Status == PlatformDocumentStatus.Archived) continue;
            if (action == DocumentRetentionActions.Review && document.ReviewPolicyId == policy!.Id) continue;
            due.Add(new Due(document, action, policy, document.CheckedOutBy is not null || (action == DocumentRetentionActions.Delete && document.LinkCount > 0)));
        }

        return (due, held, archived);
    }

    public async Task<RetentionFigures> FiguresAsync(string? clientId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var (due, held, archived) = await DueAsync(clientId, now, cancellationToken);
        var (soon, _, _) = await DueAsync(clientId, now.AddDays(30), cancellationToken);
        int Count(IReadOnlyList<Due> list, string action) => list.Count(d => d.Action == action && !d.Blocked);
        return new RetentionFigures(archived, Count(due, DocumentRetentionActions.Archive), Count(due, DocumentRetentionActions.Delete),
            Count(due, DocumentRetentionActions.Review), Count(soon, DocumentRetentionActions.Archive), held, due.Count(d => d.Blocked));
    }
}
