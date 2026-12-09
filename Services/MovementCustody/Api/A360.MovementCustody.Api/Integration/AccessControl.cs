using System.Collections;
using System.Reflection;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.MovementCustody.Api.Integration;

/// <summary>The assets a request touches that are outside the caller's sites or categories.</summary>
public sealed record AccessDenial(IReadOnlyList<string> Assets, string Message);

/// <summary>
/// Site and category scope (Administration › User Management): a user limited to some sites or categories may only
/// transact on assets there. Role permissions per action are checked earlier by the access guard; approver roles by
/// <see cref="ApproverRoles"/>.
/// </summary>
public sealed class AssetAccessScope(ICallerAccessProvider accessProvider, IAssetCatalog assets, IHttpContextAccessor httpContextAccessor)
{
    public async Task<AccessDenial?> CheckAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken)
    {
        if (assetIds.Count == 0 || httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated != true)
        {
            return null; // background jobs act for the system
        }

        var caller = await accessProvider.GetAsync(cancellationToken)
            ?? throw new SourceModuleUnavailableException(SourceModules.Administration, "check your access");
        if (caller.FullAccess || caller.Scope is null)
        {
            return null;
        }

        var found = await assets.GetManyAsync(assetIds, cancellationToken);
        var denied = found.Values
            .Where(asset => !caller.AllowsSite(asset.SiteId) || !caller.AllowsCategory(asset.Category))
            .DistinctBy(asset => asset.Id)
            .Select(asset => asset.Code)
            .ToList();

        return denied.Count == 0
            ? null
            : new AccessDenial(denied, $"You may not act on {string.Join(", ", denied)}: outside your sites or asset categories.");
    }
}

/// <summary>Finds the asset ids in a request body or a stored record: AssetId, AssetIds, and those of Assets / Items / Requests.</summary>
public static class AssetReferences
{
    // Request → list → item → list → item (bulk requests nest two lists deep).
    private const int MaxDepth = 6;

    public static HashSet<string> From(IEnumerable<object?> values)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            Collect(value, ids, 0);
        }

        return ids;
    }

    private static bool IsOwn(Type type) =>
        type.Namespace is { } ns && (ns.StartsWith("A360.MovementCustody.Api.Contracts", StringComparison.Ordinal)
                                     || ns.StartsWith("A360.MovementCustody.Domain", StringComparison.Ordinal));

    private static void Collect(object? value, HashSet<string> ids, int depth)
    {
        if (value is null || depth > MaxDepth || value is string)
        {
            return;
        }

        if (value is IEnumerable list)
        {
            foreach (var item in list)
            {
                Collect(item, ids, depth + 1);
            }

            return;
        }

        var type = value.GetType();
        if (!IsOwn(type))
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var propertyValue = property.GetValue(value);
            switch (property.Name)
            {
                case "AssetId" when propertyValue is string id && !string.IsNullOrWhiteSpace(id):
                    ids.Add(id.Trim());
                    break;
                case "AssetIds" when propertyValue is IEnumerable<string> assetIds:
                    foreach (var id in assetIds.Where(id => !string.IsNullOrWhiteSpace(id)))
                    {
                        ids.Add(id.Trim());
                    }

                    break;
                case "Assets" or "Items" or "Requests":
                    Collect(propertyValue, ids, depth + 1);
                    break;
            }
        }
    }
}

/// <summary>
/// Refuses a write (403) when it touches an asset outside the caller's sites or categories. Looks at the request body
/// and, for /{id} routes, at the stored record (a check-in or approval names no asset in its body).
/// </summary>
public sealed class AssetScopeFilter(Func<IServiceProvider, string, CancellationToken, Task<object?>>? load, string routeKey = "id") : IEndpointFilter
{
    /// <summary>For a group whose /{id} is a record of <typeparamref name="TEntity"/>.</summary>
    public static AssetScopeFilter For<TRepository, TEntity>()
        where TRepository : IMongoRepository<TEntity>
        where TEntity : A360.Domain.Entities.BaseEntity =>
        new(async (services, id, cancellationToken) => MongoObjectId.IsValid(id)
            ? await services.GetRequiredService<TRepository>().GetByIdAsync(id, cancellationToken)
            : null);

    /// <summary>For routes whose <paramref name="routeKey"/> is itself an asset id (e.g. /current-locations/{assetId}).</summary>
    public static AssetScopeFilter ForAssetRoute(string routeKey = "assetId") => new(null, routeKey);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method))
        {
            return await next(context);
        }

        var ids = AssetReferences.From(context.Arguments);
        if (http.Request.RouteValues.TryGetValue(routeKey, out var routeValue) && routeValue is string key && key.Length > 0)
        {
            if (load is null)
            {
                ids.Add(key);
            }
            else if (await load(http.RequestServices, key, http.RequestAborted) is { } record)
            {
                ids.UnionWith(AssetReferences.From([record]));
            }
        }

        var denial = await http.RequestServices.GetRequiredService<AssetAccessScope>().CheckAsync(ids, http.RequestAborted);
        return denial is null
            ? await next(context)
            : Results.Json(new { message = denial.Message, assets = denial.Assets }, statusCode: StatusCodes.Status403Forbidden);
    }
}

/// <summary>An approval level that names a role may only be decided by someone holding that role (or full access).</summary>
public static class ApproverRoles
{
    public static async Task<string?> RefusalAsync(
        string? role, string? namedUser, ICallerAccessProvider accessProvider, ApprovalTaskSyncSettings settings, CancellationToken cancellationToken)
    {
        if (!settings.EnforceApproverRoles || string.IsNullOrWhiteSpace(role) || namedUser is not null)
        {
            return null;
        }

        var caller = await accessProvider.GetAsync(cancellationToken)
            ?? throw new SourceModuleUnavailableException(SourceModules.Administration, "check your roles");
        return caller.HasRole(role) ? null : $"This approval level is for the {role} role, which you do not hold";
    }

    public static Task<string?> RefusalAsync(
        MovementApprovalStep? step, ICallerAccessProvider accessProvider, ApprovalTaskSyncSettings settings, CancellationToken cancellationToken) =>
        RefusalAsync(step?.Role, step?.UserName, accessProvider, settings, cancellationToken);
}
