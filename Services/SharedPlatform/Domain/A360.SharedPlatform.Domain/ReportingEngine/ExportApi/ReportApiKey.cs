using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.ExportApi;

/// <summary>
/// A key another system (Power BI, a data warehouse …) uses to read reports and dashboards through
/// /api/reporting-engine/external/v1 without signing in. Only its SHA-256 hash is kept; the key is shown once. It sees
/// only standard and shared reports of its client, with the permissions its creator had when it was made, never more.
/// Status (BaseEntity): Active or Revoked.
/// </summary>
public sealed class ReportApiKey : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary><see cref="ReportApiScopes"/>.</summary>
    [BsonElement("scopes")]
    public List<string> Scopes { get; set; } = [];

    [BsonElement("key_hash")]
    public string KeyHash { get; set; } = null!;

    /// <summary>The first characters of the key, to recognise it in lists.</summary>
    [BsonElement("key_prefix")]
    public string KeyPrefix { get; set; } = null!;

    [BsonElement("issued_at")]
    public DateTime IssuedAt { get; set; }

    [BsonElement("expires_at")]
    public DateTime? ExpiresAt { get; set; }

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    [BsonElement("access")]
    public ReportAccessSnapshot Access { get; set; } = new();

    [BsonElement("last_used_at")]
    public DateTime? LastUsedAt { get; set; }

    [BsonElement("last_used_ip")]
    public string? LastUsedIp { get; set; }

    [BsonElement("uses")]
    public long Uses { get; set; }

    [BsonElement("revoked_at")]
    public DateTime? RevokedAt { get; set; }

    [BsonElement("revoked_by")]
    public string? RevokedBy { get; set; }
}

public static class ReportApiScopes
{
    public const string ReportsRead = "reports:read";
    public const string DashboardsRead = "dashboards:read";
    public const string ReportsExport = "reports:export";
    public static readonly string[] All = [ReportsRead, DashboardsRead, ReportsExport];

    /// <summary>The choices of the Scope list, and what each grants.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Labels = new Dictionary<string, string[]>
    {
        ["Reports: Read"] = [ReportsRead],
        ["Dashboards: Read"] = [DashboardsRead],
        ["Reports & Dashboards: Read"] = [ReportsRead, DashboardsRead],
        ["Reports: Read & Export"] = [ReportsRead, ReportsExport],
        ["Full Read & Export"] = [ReportsRead, DashboardsRead, ReportsExport]
    };

    /// <summary>A label or scope names to scopes; null when unknown.</summary>
    public static List<string>? Parse(IEnumerable<string>? values)
    {
        var scopes = new List<string>();
        foreach (var raw in values ?? [])
        {
            var value = raw?.Trim() ?? "";
            if (Labels.FirstOrDefault(l => l.Key.Equals(value, StringComparison.OrdinalIgnoreCase)) is { Key: not null } label) scopes.AddRange(label.Value);
            else if (All.FirstOrDefault(s => s.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } scope) scopes.Add(scope);
            else return null;
        }

        return scopes.Distinct().ToList();
    }

    public static string Label(IReadOnlyCollection<string> scopes) =>
        Labels.FirstOrDefault(l => l.Value.Length == scopes.Count && l.Value.All(scopes.Contains)).Key ?? string.Join(", ", scopes);
}

public static class ReportApiKeyStatus
{
    public const string Active = "Active";
    public const string Revoked = "Revoked";
}

/// <summary>A generated export file kept for "Download history" (until it expires).</summary>
public sealed class ReportFile : BaseEntity
{
    [BsonElement("export_id")]
    public string ExportId { get; set; } = null!;

    [BsonElement("data")]
    public byte[] Data { get; set; } = [];

    [BsonElement("expires_at")]
    public DateTime ExpiresAt { get; set; }
}
