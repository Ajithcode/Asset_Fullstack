namespace A360.MovementCustody.Integration.Assets;

/// <summary>
/// Maps the Assets module's two fields onto <see cref="AssetLifecycle"/>: basic_information.status (Active … Disposed,
/// Lost) and classification.lifecycle_stage (Planned … Retired, Disposed). The most final state wins.
/// </summary>
public static class AssetLifecycleMapping
{
    private static readonly string[] DisposedValues = ["Disposed", "Scrapped", "Written Off", "Sold"];
    private static readonly string[] LostValues = ["Lost", "Stolen", "Missing"];
    private static readonly string[] RetiredValues = ["Retired", "Decommissioned"];

    public static AssetLifecycle From(string? operationalStatus, string? lifecycleStage)
    {
        if (IsAny(operationalStatus, DisposedValues) || IsAny(lifecycleStage, DisposedValues))
        {
            return AssetLifecycle.Disposed;
        }

        if (IsAny(operationalStatus, LostValues) || IsAny(lifecycleStage, LostValues))
        {
            return AssetLifecycle.Lost;
        }

        return IsAny(operationalStatus, RetiredValues) || IsAny(lifecycleStage, RetiredValues)
            ? AssetLifecycle.Retired
            : AssetLifecycle.Active;
    }

    private static bool IsAny(string? value, string[] values) =>
        value is not null && values.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
