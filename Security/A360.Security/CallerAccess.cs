using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace A360.Security;

/// <summary>A module the caller may open, with the actions their roles allow on it (view, create, edit, delete, approve, export).</summary>
public sealed record ModuleAccess(string Module, List<string>? Actions);

/// <summary>Where the caller may act. An empty or missing list does not restrict.</summary>
public sealed record CallerScope(List<string>? Sites, List<string>? Categories)
{
    public bool AllowsSite(string? siteId) =>
        Sites is not { Count: > 0 } || (siteId is not null && Sites.Contains(siteId.Trim(), StringComparer.OrdinalIgnoreCase));

    public bool AllowsCategory(string? category) =>
        Categories is not { Count: > 0 } || (category is not null && Categories.Contains(category.Trim(), StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// The caller's permissions, from Administration (GET /api/users/me): roles, module actions and site / category scope.
/// A service token gets <see cref="System"/>.
/// </summary>
public sealed record CallerAccess(
    string? Email,
    bool FullAccess,
    List<ModuleAccess>? Modules,
    List<string>? Roles = null,
    CallerScope? Scope = null,
    string? Service = null)
{
    public bool IsService => Service is not null;

    public static CallerAccess System(string service) => new(null, true, [], ["System"], null, service);

    public bool Allows(string module, string action)
    {
        if (module.Equals(AssetCriticalityPermissions.Module, StringComparison.OrdinalIgnoreCase))
        {
            // Any criticality write permission passes here; the endpoint checks the exact one.
            var configured = (Modules ?? []).FirstOrDefault(m => string.Equals(m.Module, module, StringComparison.OrdinalIgnoreCase));
            var granted = AssetCriticalityPermissions.Resolve(FullAccess, configured?.Actions, Roles);
            return action.Equals("view", StringComparison.OrdinalIgnoreCase)
                ? granted.Contains(AssetCriticalityPermissions.View)
                : AssetCriticalityPermissions.Writes.Any(granted.Contains);
        }

        return FullAccess
            || (Modules ?? []).Any(m => string.Equals(m.Module, module, StringComparison.OrdinalIgnoreCase)
                && (m.Actions ?? []).Contains(action, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Full access (administrator, service) holds every role.</summary>
    public bool HasRole(string? role) =>
        FullAccess || string.IsNullOrWhiteSpace(role) || (Roles ?? []).Contains(role.Trim(), StringComparer.OrdinalIgnoreCase);

    public bool AllowsSite(string? siteId) => FullAccess || Scope is null || Scope.AllowsSite(siteId);

    public bool AllowsCategory(string? category) => FullAccess || Scope is null || Scope.AllowsCategory(category);
}

/// <summary>The current request's caller access: fetched once per request (and cached a minute per token).</summary>
public interface ICallerAccessProvider
{
    /// <summary>Null when nobody is signed in or Administration cannot be reached.</summary>
    Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default);
}

public sealed class HttpCallerAccessProvider(
    IHttpContextAccessor httpContextAccessor,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    ILogger<HttpCallerAccessProvider> logger) : ICallerAccessProvider
{
    public const string ItemKey = "A360.CallerAccess";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default)
    {
        var context = httpContextAccessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        if (context.Items.TryGetValue(ItemKey, out var known) && known is CallerAccess knownAccess)
        {
            return knownAccess;
        }

        CallerAccess? access;
        if (context.User.FindFirst(A360ClaimTypes.Service)?.Value is { Length: > 0 } service)
        {
            access = CallerAccess.System(service);
        }
        else
        {
            access = await FetchAsync(context.Request.Headers.Authorization.ToString(), cancellationToken);
        }

        if (access is not null)
        {
            context.Items[ItemKey] = access;
        }

        return access;
    }

    private async Task<CallerAccess?> FetchAsync(string authorization, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(authorization))
        {
            return null;
        }

        var key = "a360-access:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(authorization)));
        if (cache.TryGetValue(key, out CallerAccess? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var client = httpClientFactory.CreateClient(A360AccessGuardExtensions.AdministrationClientName);
            using var message = new HttpRequestMessage(HttpMethod.Get, "api/users/me");
            message.Headers.Authorization = AuthenticationHeaderValue.Parse(authorization);
            using var response = await client.SendAsync(message, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("GET /api/users/me returned {Status}.", (int)response.StatusCode);
                return null;
            }

            var access = await response.Content.ReadFromJsonAsync<CallerAccess>(Json, cancellationToken);
            if (access is not null)
            {
                cache.Set(key, access, CacheFor);
            }

            return access;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException or FormatException)
        {
            logger.LogWarning(exception, "Could not read the caller's access.");
            return null;
        }
    }
}
