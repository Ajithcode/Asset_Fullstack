namespace A360.MovementCustody.Integration.Administration;

/// <summary>One entry of a Movement &amp; Custody pick list, as Master Data Management holds it.</summary>
public sealed record MasterListItem(
    string Code,
    string Name,
    string? Description,
    IReadOnlyList<string> AppliesTo,
    bool RequiresRemarks,
    bool OffSite,
    bool IsDefault);

public enum MasterList
{
    MovementTypes,
    CustodyTypes,
    ReasonCodes
}

/// <summary>
/// Read-only port to the Movement &amp; Custody pick lists owned by Master Data Management. When a list has no
/// entries yet the built-in values are returned, so forms keep working before Master Data is set up.
/// </summary>
public interface IMasterListProvider
{
    /// <summary>Active entries for the client (and shared ones), in list order. For reason codes, only those for <paramref name="use"/> when given.</summary>
    Task<IReadOnlyList<MasterListItem>> GetAsync(MasterList list, string? clientId, string? use = null, CancellationToken cancellationToken = default);

    /// <summary>The entry whose code or name matches <paramref name="value"/>, ignoring case; null when it is not in the list.</summary>
    Task<MasterListItem?> FindAsync(MasterList list, string? value, string? clientId, CancellationToken cancellationToken = default);
}
