namespace A360.Dashboard.Api.Scope;

/// <summary>How the dashboards read a work order's status and type.</summary>
public static class WorkOrderRules
{
    public const string Preventive = "preventive";
    public const string Other = "other";

    /// <summary>The work types in display order; the first three are always shown.</summary>
    public static readonly (string Key, string Name)[] Types =
        [(Preventive, "Preventive (PM)"), ("corrective", "Corrective (CM)"), ("predictive", "Predictive"), ("inspection", "Inspection"), ("service", "Service"), (Other, "Other")];

    public const int TypesAlwaysShown = 3;

    public static bool IsCompleted(string? status) => Is(status, "Completed", "Closed");

    public static bool IsCancelled(string? status) => Is(status, "Cancelled", "Canceled", "Rejected");

    public static bool IsFinished(string? status) => IsCompleted(status) || IsCancelled(status);

    /// <summary>Finished by its due date, or during that day.</summary>
    public static bool IsOnTime(DateTime due, DateTime finished) => finished.Date <= due.Date;

    public static string TypeOf(string? type)
    {
        var text = type?.Trim().ToLowerInvariant() ?? string.Empty;
        if (text.Contains("prevent") || text == "pm") return Preventive;
        if (text.Contains("predict")) return "predictive";
        if (text.Contains("correct") || text.Contains("breakdown") || text.Contains("emergency") || text.Contains("repair") || text == "cm") return "corrective";
        if (text.Contains("inspect")) return "inspection";
        return text.Contains("service") ? "service" : Other;
    }

    public static string NameOf(string typeKey) => Types.First(t => t.Key == typeKey).Name;

    private static bool Is(string? value, params string[] options) =>
        value is not null && options.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
