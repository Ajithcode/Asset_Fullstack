using A360.Domain.Policies;

namespace A360.MovementCustody.Tests.Administration;

public sealed class PolicyResolverTests
{
    private static PolicyCandidate Candidate(string level, string? scopeId, MovementCustodyPolicyRules rules, string name, DateTime? from = null) =>
        new(name, name, level, scopeId, scopeId, from, rules);

    private static readonly PolicySubject Drill = new("SITE-1", "Tools", null, ["A1", "AR000001"]);

    [Fact]
    public void Most_specific_scope_wins_field_by_field()
    {
        var candidates = new[]
        {
            Candidate(PolicyScopeLevels.Company, null, new() { MaxDurationHours = 72, RequiresApproval = true, OverdueGraceMinutes = 30 }, "company"),
            Candidate(PolicyScopeLevels.Site, "SITE-1", new() { MaxDurationHours = 48 }, "site"),
            Candidate(PolicyScopeLevels.Category, "Tools", new() { MaxDurationHours = 24, RequiresApproval = false }, "category"),
            Candidate(PolicyScopeLevels.Asset, "AR000001", new() { MaxDurationHours = 8 }, "asset"),
            Candidate(PolicyScopeLevels.Site, "SITE-2", new() { OverdueGraceMinutes = 5 }, "other site")
        };

        var resolved = MovementCustodyPolicyResolver.Resolve(MovementCustodyPolicyTypes.CheckOut, candidates, Drill);

        Assert.Equal(8, resolved.Rules.MaxDurationHours);
        Assert.False(resolved.Rules.RequiresApproval);
        Assert.Equal(30, resolved.Rules.OverdueGraceMinutes); // only the company sets it; the other site does not apply
        Assert.Equal("asset", resolved.Sources[nameof(MovementCustodyPolicyRules.MaxDurationHours)].PolicyName);
        Assert.Equal("category", resolved.Sources[nameof(MovementCustodyPolicyRules.RequiresApproval)].PolicyName);
        Assert.DoesNotContain(resolved.Applied, source => source.PolicyName == "other site");
    }

    [Fact]
    public void Within_one_level_the_latest_effective_policy_wins()
    {
        var candidates = new[]
        {
            Candidate(PolicyScopeLevels.Company, null, new() { MaxDurationHours = 10 }, "newer", new DateTime(2026, 6, 1)),
            Candidate(PolicyScopeLevels.Company, null, new() { MaxDurationHours = 20 }, "older", new DateTime(2026, 1, 1))
        };

        var resolved = MovementCustodyPolicyResolver.Resolve(MovementCustodyPolicyTypes.CheckOut, candidates, Drill);

        Assert.Equal(10, resolved.Rules.MaxDurationHours);
    }

    [Fact]
    public void Empty_lists_do_not_override_a_less_specific_list()
    {
        var candidates = new[]
        {
            Candidate(PolicyScopeLevels.Company, null, new() { AllowedMovementTypes = ["Transfer"] }, "company"),
            Candidate(PolicyScopeLevels.Category, "Tools", new() { AllowedMovementTypes = [] }, "category")
        };

        var resolved = MovementCustodyPolicyResolver.Resolve(MovementCustodyPolicyTypes.Movement, candidates, Drill);

        Assert.Equal(["Transfer"], resolved.Rules.AllowedMovementTypes);
    }

    [Fact]
    public void No_matching_policy_leaves_every_field_unset()
    {
        var resolved = MovementCustodyPolicyResolver.Resolve(MovementCustodyPolicyTypes.CheckOut, [], Drill);

        Assert.Null(resolved.Rules.MaxDurationHours);
        Assert.Empty(resolved.Applied);
    }
}
