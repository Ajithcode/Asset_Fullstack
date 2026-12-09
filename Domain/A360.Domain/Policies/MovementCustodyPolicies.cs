using System.Reflection;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Domain.Policies;

/// <summary>
/// Shared contract for Movement &amp; Custody policies. Administration owns and edits them (collection
/// <see cref="CollectionName"/>); Movement &amp; Custody only reads them. Both resolve with <see cref="MovementCustodyPolicyResolver"/>,
/// so the Administration "resolve" API and the rules enforced when saving always agree.
/// </summary>
public static class MovementCustodyPolicyTypes
{
    public const string CollectionName = "movement_custody_policies";

    public const string Movement = "Movement";
    public const string Custody = "Custody";
    public const string CheckOut = "Check-Out";
    public const string Reservation = "Reservation";
    public const string LocationFreshness = "Location Freshness";

    public static readonly string[] All = [Movement, Custody, CheckOut, Reservation, LocationFreshness];

    /// <summary>The rule fields each policy type uses (property names of <see cref="MovementCustodyPolicyRules"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Fields = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        [Movement] = [nameof(MovementCustodyPolicyRules.Allowed), nameof(MovementCustodyPolicyRules.ApprovalLevels),
            nameof(MovementCustodyPolicyRules.RequiresGatePass), nameof(MovementCustodyPolicyRules.AllowedMovementTypes),
            nameof(MovementCustodyPolicyRules.MaxTransitHours)],
        [Custody] = [nameof(MovementCustodyPolicyRules.MaxCustodyDays), nameof(MovementCustodyPolicyRules.AcknowledgementHours),
            nameof(MovementCustodyPolicyRules.AllowedCustodianTypes), nameof(MovementCustodyPolicyRules.OverdueGraceMinutes)],
        [CheckOut] = [nameof(MovementCustodyPolicyRules.Allowed), nameof(MovementCustodyPolicyRules.MaxDurationHours),
            nameof(MovementCustodyPolicyRules.RequiresApproval), nameof(MovementCustodyPolicyRules.OverdueGraceMinutes),
            nameof(MovementCustodyPolicyRules.AllowedCustodianTypes)],
        [Reservation] = [nameof(MovementCustodyPolicyRules.Allowed), nameof(MovementCustodyPolicyRules.MaxDurationHours),
            nameof(MovementCustodyPolicyRules.MaxAdvanceDays), nameof(MovementCustodyPolicyRules.RequireConfirmation),
            nameof(MovementCustodyPolicyRules.ApprovalLevels)],
        [LocationFreshness] = [nameof(MovementCustodyPolicyRules.FreshnessHours), nameof(MovementCustodyPolicyRules.MovingWithinMinutes)]
    };

    public static string? Normalize(string? type) =>
        All.FirstOrDefault(value => string.Equals(value, type?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Where a policy applies. A more specific level overrides a less specific one, field by field.</summary>
public static class PolicyScopeLevels
{
    public const string Company = "Company";
    public const string Site = "Site";
    public const string Category = "Category";
    public const string Asset = "Asset";

    /// <summary>Least specific first.</summary>
    public static readonly string[] All = [Company, Site, Category, Asset];

    public static int Rank(string? level) => Array.FindIndex(All, value => string.Equals(value, level, StringComparison.OrdinalIgnoreCase));

    public static string? Normalize(string? level) =>
        All.FirstOrDefault(value => string.Equals(value, level?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The rule values of one policy. Every field is optional: a null field is not set at this level and is inherited
/// from a less specific policy (or the service's built-in default).
/// </summary>
[BsonIgnoreExtraElements]
public sealed class MovementCustodyPolicyRules
{
    /// <summary>Movement / Check-Out / Reservation: false forbids the transaction for the scope (e.g. a category not reservable).</summary>
    [BsonElement("allowed")]
    public bool? Allowed { get; set; }

    [BsonElement("approval_levels")]
    public List<PolicyApprovalLevel>? ApprovalLevels { get; set; }

    [BsonElement("requires_gate_pass")]
    public bool? RequiresGatePass { get; set; }

    /// <summary>Codes or names from the Movement Type master; empty or null means any.</summary>
    [BsonElement("allowed_movement_types")]
    public List<string>? AllowedMovementTypes { get; set; }

    [BsonElement("max_transit_hours")]
    public int? MaxTransitHours { get; set; }

    [BsonElement("max_custody_days")]
    public int? MaxCustodyDays { get; set; }

    [BsonElement("acknowledgement_hours")]
    public int? AcknowledgementHours { get; set; }

    /// <summary>Employee, Department, Vendor, Other.</summary>
    [BsonElement("allowed_custodian_types")]
    public List<string>? AllowedCustodianTypes { get; set; }

    [BsonElement("max_duration_hours")]
    public double? MaxDurationHours { get; set; }

    [BsonElement("requires_approval")]
    public bool? RequiresApproval { get; set; }

    [BsonElement("overdue_grace_minutes")]
    public int? OverdueGraceMinutes { get; set; }

    [BsonElement("max_advance_days")]
    public int? MaxAdvanceDays { get; set; }

    [BsonElement("require_confirmation")]
    public bool? RequireConfirmation { get; set; }

    [BsonElement("freshness_hours")]
    public double? FreshnessHours { get; set; }

    [BsonElement("moving_within_minutes")]
    public int? MovingWithinMinutes { get; set; }

    internal static readonly PropertyInfo[] Properties = typeof(MovementCustodyPolicyRules).GetProperties();
}

public sealed class PolicyApprovalLevel
{
    [BsonElement("role")]
    public string Role { get; set; } = string.Empty;

    [BsonElement("optional")]
    public bool Optional { get; set; }

    [BsonElement("required_when_hours_over")]
    public double? RequiredWhenHoursOver { get; set; }

    [BsonElement("required_when_assets_over")]
    public int? RequiredWhenAssetsOver { get; set; }
}

/// <summary>One stored policy, as the resolver needs it.</summary>
/// <param name="ScopeId">Site id, category id, asset id; null for Company.</param>
/// <param name="ScopeName">Site / category name; a category also matches by name.</param>
public sealed record PolicyCandidate(
    string PolicyId,
    string PolicyName,
    string ScopeLevel,
    string? ScopeId,
    string? ScopeName,
    DateTime? EffectiveFrom,
    MovementCustodyPolicyRules Rules);

/// <summary>What a policy is resolved for.</summary>
/// <param name="AssetKeys">Every id of the asset (_id, registration id, tag): an Asset policy may name any of them.</param>
public sealed record PolicySubject(string? SiteId, string? Category, string? CategoryId, IReadOnlyCollection<string>? AssetKeys)
{
    public static readonly PolicySubject Company = new(null, null, null, null);
}

/// <summary>The policy a field's value came from.</summary>
public sealed record PolicySource(string PolicyId, string PolicyName, string ScopeLevel);

/// <summary>The effective rules for one subject, with the source of each field that is set.</summary>
public sealed record ResolvedPolicy(
    string PolicyType,
    MovementCustodyPolicyRules Rules,
    IReadOnlyDictionary<string, PolicySource> Sources,
    IReadOnlyList<PolicySource> Applied);

public static class MovementCustodyPolicyResolver
{
    /// <summary>
    /// Merges the matching active policies from Company to Asset: for each field the most specific policy that sets
    /// it wins; within one level the most recently effective one wins.
    /// </summary>
    public static ResolvedPolicy Resolve(string policyType, IEnumerable<PolicyCandidate> candidates, PolicySubject subject)
    {
        var matching = candidates
            .Where(candidate => Matches(candidate, subject))
            .OrderBy(candidate => PolicyScopeLevels.Rank(candidate.ScopeLevel))
            .ThenBy(candidate => candidate.EffectiveFrom ?? DateTime.MinValue)
            .ToList();

        var rules = new MovementCustodyPolicyRules();
        var sources = new Dictionary<string, PolicySource>(StringComparer.Ordinal);
        var applied = new List<PolicySource>();

        foreach (var candidate in matching)
        {
            var source = new PolicySource(candidate.PolicyId, candidate.PolicyName, candidate.ScopeLevel);
            applied.Add(source);
            foreach (var property in MovementCustodyPolicyRules.Properties)
            {
                var value = property.GetValue(candidate.Rules);
                if (value is null || value is System.Collections.ICollection { Count: 0 })
                {
                    continue;
                }

                property.SetValue(rules, value);
                sources[property.Name] = source;
            }
        }

        return new ResolvedPolicy(policyType, rules, sources, applied);
    }

    private static bool Matches(PolicyCandidate candidate, PolicySubject subject) =>
        PolicyScopeLevels.Normalize(candidate.ScopeLevel) switch
        {
            PolicyScopeLevels.Company => true,
            PolicyScopeLevels.Site => Same(candidate.ScopeId, subject.SiteId),
            PolicyScopeLevels.Category => Same(candidate.ScopeId, subject.CategoryId) || Same(candidate.ScopeId, subject.Category)
                                          || Same(candidate.ScopeName, subject.Category),
            PolicyScopeLevels.Asset => subject.AssetKeys?.Any(key => Same(candidate.ScopeId, key)) == true,
            _ => false
        };

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
