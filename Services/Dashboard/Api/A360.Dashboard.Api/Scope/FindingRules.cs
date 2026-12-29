namespace A360.Dashboard.Api.Scope;

/// <summary>How the dashboards read a finding, as the Inspection service does.</summary>
public static class FindingRules
{
    public const string Critical = "Critical";
    public const string Major = "Major";
    public const string Minor = "Minor";
    public const string Trivial = "Trivial";

    /// <summary>The severity levels with the older words that mean the same.</summary>
    private static readonly (string Name, string[] Words)[] Severities =
        [(Critical, ["Critical"]), (Major, ["Major", "High"]), (Minor, ["Minor", "Medium", "Moderate"]), (Trivial, ["Trivial", "Low", "Cosmetic"])];

    public static string SeverityOf(string? severity) => Severities.FirstOrDefault(s => Is(severity, s.Words)).Name ?? severity ?? "Unspecified";

    public static bool IsClosed(string? status) => Is(status, "Closed", "Resolved", "Verified", "Verified & Closed");

    public static bool IsPendingVerification(string? status) => Is(status, "Pending Verification", "PendingVerification");

    public static bool IsInProgress(string? status) => Is(status, "In Progress", "InProgress", "In-Progress");

    private static bool Is(string? value, params string[] options) =>
        value is not null && options.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}
