using A360.Domain.Policies;
using A360.MovementCustody.Integration.Assets;

namespace A360.MovementCustody.Integration.Administration;

/// <summary>The effective policies of one type for one client, loaded once and resolved per asset in memory.</summary>
public sealed class PolicySet(string policyType, IReadOnlyList<PolicyCandidate> candidates)
{
    public string PolicyType { get; } = policyType;

    public bool IsEmpty => candidates.Count == 0;

    public ResolvedPolicy Resolve(PolicySubject subject) => MovementCustodyPolicyResolver.Resolve(PolicyType, candidates, subject);

    public ResolvedPolicy For(AssetSnapshot asset) =>
        Resolve(new PolicySubject(asset.SiteId, asset.Category, null, asset.Keys));

    public ResolvedPolicy For(string? siteId, string? category, IReadOnlyCollection<string> assetKeys) =>
        Resolve(new PolicySubject(siteId, category, null, assetKeys));
}

/// <summary>
/// Read-only port to Administration's Movement &amp; Custody policies (movement, custody, check-out, reservation,
/// location freshness). A field no policy sets is left null: the caller then uses its own configured default.
/// </summary>
public interface IPolicyProvider
{
    Task<PolicySet> LoadAsync(string policyType, string? clientId, CancellationToken cancellationToken = default);
}
