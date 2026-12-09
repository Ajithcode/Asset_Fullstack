using A360.Administration.Api.Contracts;
using A360.Administration.Api.Validation;
using A360.Administration.Domain.Entities;
using A360.Administration.Repository.Repositories;
using A360.Domain.Entities;
using A360.Domain.Policies;
using A360.Repository.Activity;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Administration.Api.Endpoints;

/// <summary>
/// Movement &amp; Custody policies: movement, custody, check-out, reservation and location freshness rules, set for the
/// company, a site, an asset category or one asset. The most specific level wins, field by field.
/// </summary>
public static class MovementCustodyPolicyEndpoints
{
    private const string EntityType = "MovementCustodyPolicy";

    public static RouteGroupBuilder MapMovementCustodyPolicyEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/administration/policies").WithTags("Movement & Custody Policies");

        group.MapGet("", GetPoliciesAsync).WithName("GetMovementCustodyPolicies");
        group.MapGet("/options", GetOptions).WithName("GetMovementCustodyPolicyOptions");
        group.MapGet("/resolve", ResolveAsync).WithName("ResolveMovementCustodyPolicy");
        group.MapGet("/{policyId}", GetPolicyAsync).WithName("GetMovementCustodyPolicy");
        group.MapPost("", CreatePolicyAsync).WithName("CreateMovementCustodyPolicy");
        group.MapPut("/{policyId}", UpdatePolicyAsync).WithName("UpdateMovementCustodyPolicy");
        group.MapDelete("/{policyId}", DeletePolicyAsync).WithName("DeleteMovementCustodyPolicy");

        return group;
    }

    private static async Task<IResult> GetPoliciesAsync(
        string? policyType,
        string? scopeLevel,
        string? scopeId,
        string? status,
        string? search,
        string? clientId,
        IMovementCustodyPolicyRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var policies = await repository.SearchAsync(
            new MovementCustodyPolicyFilter(policyType, scopeLevel, scopeId, status, search, clientId ?? currentUser.GetCurrentUser()?.ClientId),
            cancellationToken);
        return Results.Ok(policies.Select(MovementCustodyPolicyResponse.FromEntity));
    }

    private static IResult GetOptions() => Results.Ok(new MovementCustodyPolicyOptionsResponse(
        MovementCustodyPolicyTypes.All, MovementCustodyPolicyTypes.Fields, PolicyScopeLevels.All,
        MovementCustodyPolicyValidationExtensions.Statuses));

    /// <summary>
    /// The effective policy of a type. Give siteId / category directly, or an assetId and they are read from the
    /// asset's registration (location site, classification category).
    /// </summary>
    private static async Task<IResult> ResolveAsync(
        string? type,
        string? siteId,
        string? category,
        string? categoryId,
        string? assetId,
        string? clientId,
        DateTime? at,
        IMovementCustodyPolicyRepository repository,
        IMongoDatabase database,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var policyType = MovementCustodyPolicyTypes.Normalize(type);
        if (policyType is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["type"] = [$"type must be one of: {string.Join(", ", MovementCustodyPolicyTypes.All)}"]
            });
        }

        var keys = new List<string>();
        if (!string.IsNullOrWhiteSpace(assetId))
        {
            var asset = await FindAssetAsync(database, assetId.Trim(), cancellationToken);
            if (asset is null)
            {
                return Results.NotFound(new { message = $"Asset '{assetId}' was not found" });
            }

            keys.AddRange(asset.Value.Keys);
            siteId ??= asset.Value.SiteId;
            category ??= asset.Value.Category;
        }

        var candidates = await repository.GetEffectiveAsync(policyType, clientId ?? currentUser.GetCurrentUser()?.ClientId,
            at?.ToUniversalTime() ?? DateTime.UtcNow, cancellationToken);
        var resolved = MovementCustodyPolicyResolver.Resolve(policyType, candidates.Select(ToCandidate),
            new PolicySubject(siteId, category, categoryId, keys));

        return Results.Ok(new ResolvedMovementCustodyPolicyResponse(
            policyType, siteId, category, assetId, resolved.Rules, resolved.Sources, resolved.Applied));
    }

    private static async Task<IResult> GetPolicyAsync(string policyId, IMovementCustodyPolicyRepository repository, CancellationToken cancellationToken)
    {
        var policy = await repository.GetByPolicyIdAsync(policyId, cancellationToken);
        return policy is null ? NotFound(policyId) : Results.Ok(MovementCustodyPolicyResponse.FromEntity(policy));
    }

    private static async Task<IResult> CreatePolicyAsync(
        SaveMovementCustodyPolicyRequest request,
        IMovementCustodyPolicyRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var policy = request.ToEntity(currentUser.GetCurrentUser());
        if (await OverlapProblemAsync(policy, null, repository, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        policy = await repository.CreateAsync(policy, cancellationToken);
        await eventLogger.LogAsync(EntityType, policy.Id, Label(policy), EventAction.Created, cancellationToken);
        return Results.Created($"/api/administration/policies/{policy.PolicyId}", MovementCustodyPolicyResponse.FromEntity(policy));
    }

    private static async Task<IResult> UpdatePolicyAsync(
        string policyId,
        SaveMovementCustodyPolicyRequest request,
        IMovementCustodyPolicyRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var policy = await repository.GetByPolicyIdAsync(policyId, cancellationToken);
        if (policy is null)
        {
            return NotFound(policyId);
        }

        request.ApplyTo(policy, currentUser.GetCurrentUser());
        if (await OverlapProblemAsync(policy, policyId, repository, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        if (!await repository.UpdateAsync(policy.Id, policy, cancellationToken))
        {
            return NotFound(policyId);
        }

        await eventLogger.LogAsync(EntityType, policy.Id, Label(policy), EventAction.Updated, cancellationToken);
        return Results.Ok(MovementCustodyPolicyResponse.FromEntity(policy));
    }

    // Soft delete, so the history of which policy applied when stays available.
    private static async Task<IResult> DeletePolicyAsync(
        string policyId,
        IMovementCustodyPolicyRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var policy = await repository.GetByPolicyIdAsync(policyId, cancellationToken);
        if (policy is null)
        {
            return NotFound(policyId);
        }

        policy.IsDeleted = true;
        policy.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        policy.UpdatedAt = DateTime.UtcNow;
        await repository.UpdateAsync(policy.Id, policy, cancellationToken);
        await eventLogger.LogAsync(EntityType, policy.Id, Label(policy), EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    /// <summary>Two active policies of one type for the same scope and overlapping periods would make the result depend on order.</summary>
    private static async Task<IResult?> OverlapProblemAsync(
        MovementCustodyPolicy policy, string? excludePolicyId, IMovementCustodyPolicyRepository repository, CancellationToken cancellationToken)
    {
        if (!string.Equals(policy.Status, MovementCustodyPolicyRepository.ActiveStatus, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var other = await repository.FindOverlapAsync(policy, excludePolicyId, cancellationToken);
        return other is null
            ? null
            : Results.Conflict(new
            {
                message = $"'{other.PolicyName}' is already the active {policy.PolicyType} policy for this {policy.ScopeLevel.ToLowerInvariant()} in that period; end it or make this one inactive"
            });
    }

    internal static PolicyCandidate ToCandidate(MovementCustodyPolicy policy) =>
        new(policy.PolicyId, policy.PolicyName, policy.ScopeLevel, policy.ScopeId, policy.ScopeName, policy.EffectiveFrom, policy.Rules);

    /// <summary>Reads the asset's ids, site and category from the Assets module's registration (read only).</summary>
    private static async Task<(List<string> Keys, string? SiteId, string? Category)?> FindAssetAsync(
        IMongoDatabase database, string assetId, CancellationToken cancellationToken)
    {
        var filter = Builders<BsonDocument>.Filter;
        var byId = ObjectId.TryParse(assetId, out var objectId)
            ? filter.Or(filter.Eq("_id", objectId), filter.Eq("asset_registration_id", assetId), filter.Eq("basic_information.asset_tag", assetId))
            : filter.Or(filter.Eq("asset_registration_id", assetId), filter.Eq("basic_information.asset_tag", assetId));
        var document = await database.GetCollection<BsonDocument>("AssetRegistration")
            .Find(filter.Ne("is_deleted", true) & byId)
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }

        static string? Text(BsonValue? value) => value is { IsString: true } && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;
        static BsonDocument Sub(BsonDocument doc, string name) => doc.TryGetValue(name, out var v) && v.IsBsonDocument ? v.AsBsonDocument : new BsonDocument();

        var basic = Sub(document, "basic_information");
        var location = Sub(Sub(document, "location_assignment"), "location");
        var keys = new[] { document["_id"].ToString(), Text(document.GetValue("asset_registration_id", BsonNull.Value)),
                Text(basic.GetValue("asset_tag", BsonNull.Value)) }
            .Where(key => key is not null).Select(key => key!).ToList();

        return (keys, Text(location.GetValue("site_id", BsonNull.Value)),
            Text(Sub(document, "classification").GetValue("category", BsonNull.Value)));
    }

    private static string Label(MovementCustodyPolicy policy) =>
        $"{policy.PolicyName} ({policy.PolicyType}, {policy.ScopeLevel}{(policy.ScopeName is null ? string.Empty : $": {policy.ScopeName}")})";

    private static IResult NotFound(string policyId) =>
        Results.NotFound(new { message = $"Policy '{policyId}' was not found" });
}
