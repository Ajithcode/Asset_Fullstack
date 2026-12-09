using A360.Administration.Domain.Entities;
using A360.Domain.Policies;
using A360.Security;

namespace A360.Administration.Api.Contracts;

/// <summary>Create or replace a Movement &amp; Custody policy. Rule fields not used by the policy type are ignored.</summary>
public sealed record SaveMovementCustodyPolicyRequest(
    string? PolicyName,
    string? PolicyType,
    string? ScopeLevel,
    string? ScopeId,
    string? ScopeName,
    MovementCustodyPolicyRules? Rules,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Description,
    string? Status,
    string? ClientId,
    string? TenantId)
{
    public MovementCustodyPolicy ToEntity(CurrentUser? user) => ApplyTo(new MovementCustodyPolicy
    {
        PolicyId = Guid.NewGuid().ToString(),
        CreatedBy = user?.UserName,
        CreatedAt = DateTime.UtcNow,
        ClientId = Clean(ClientId) ?? user?.ClientId,
        TenantId = Clean(TenantId) ?? user?.TenantId
    }, user, isNew: true);

    public MovementCustodyPolicy ApplyTo(MovementCustodyPolicy policy, CurrentUser? user, bool isNew = false)
    {
        var type = MovementCustodyPolicyTypes.Normalize(PolicyType)!;
        var level = PolicyScopeLevels.Normalize(ScopeLevel) ?? PolicyScopeLevels.Company;

        policy.PolicyName = PolicyName!.Trim();
        policy.PolicyType = type;
        policy.ScopeLevel = level;
        policy.ScopeId = level == PolicyScopeLevels.Company ? null : Clean(ScopeId);
        policy.ScopeName = level == PolicyScopeLevels.Company ? null : Clean(ScopeName);
        policy.Rules = OnlyFieldsOf(type, Rules ?? new MovementCustodyPolicyRules());
        policy.EffectiveFrom = EffectiveFrom?.ToUniversalTime();
        policy.EffectiveTo = EffectiveTo?.ToUniversalTime();
        policy.Description = Clean(Description);
        policy.Status = Clean(Status) ?? "Active";
        if (!isNew)
        {
            policy.UpdatedBy = user?.UserName;
            policy.UpdatedAt = DateTime.UtcNow;
        }

        return policy;
    }

    /// <summary>Keeps only the rule fields the policy type uses, so a policy never carries rules of another type.</summary>
    private static MovementCustodyPolicyRules OnlyFieldsOf(string type, MovementCustodyPolicyRules rules)
    {
        var allowed = MovementCustodyPolicyTypes.Fields[type];
        var result = new MovementCustodyPolicyRules();
        foreach (var property in typeof(MovementCustodyPolicyRules).GetProperties().Where(property => allowed.Contains(property.Name)))
        {
            property.SetValue(result, property.GetValue(rules));
        }

        result.ApprovalLevels = result.ApprovalLevels?
            .Where(level => !string.IsNullOrWhiteSpace(level.Role))
            .Select(level => { level.Role = level.Role.Trim(); return level; })
            .ToList();
        return result;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record MovementCustodyPolicyResponse(
    string PolicyId,
    string PolicyName,
    string PolicyType,
    string ScopeLevel,
    string? ScopeId,
    string? ScopeName,
    MovementCustodyPolicyRules Rules,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo,
    string? Description,
    string? Status,
    string? ClientId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static MovementCustodyPolicyResponse FromEntity(MovementCustodyPolicy policy) => new(
        policy.PolicyId, policy.PolicyName, policy.PolicyType, policy.ScopeLevel, policy.ScopeId, policy.ScopeName,
        policy.Rules, policy.EffectiveFrom, policy.EffectiveTo, policy.Description, policy.Status, policy.ClientId,
        policy.CreatedBy, policy.CreatedAt, policy.UpdatedBy, policy.UpdatedAt);
}

/// <summary>Values for the policy form: types, the rule fields of each type, and scope levels (least specific first).</summary>
public sealed record MovementCustodyPolicyOptionsResponse(
    IReadOnlyList<string> PolicyTypes,
    IReadOnlyDictionary<string, string[]> FieldsByType,
    IReadOnlyList<string> ScopeLevels,
    IReadOnlyList<string> Statuses);

/// <summary>The effective policy for a subject, and which policy each value came from.</summary>
public sealed record ResolvedMovementCustodyPolicyResponse(
    string PolicyType,
    string? SiteId,
    string? Category,
    string? AssetId,
    MovementCustodyPolicyRules Rules,
    IReadOnlyDictionary<string, PolicySource> Sources,
    IReadOnlyList<PolicySource> Applied);
