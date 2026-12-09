using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace A360.Security;

/// <summary>
/// Settings for <see cref="A360AccessGuardMiddleware"/>: which permission-matrix module this service belongs to and
/// which API paths are open without signing in.
/// </summary>
public sealed class A360AccessOptions
{
    /// <summary>Module in Administration › Role &amp; Access Control (e.g. "Assets"); null = sign-in only, no role check.</summary>
    public string? Module { get; set; }

    /// <summary>API path prefixes that need no token (e.g. "/api/auth/login").</summary>
    public string[] PublicPaths { get; set; } = [];
}

public static class A360AccessGuardExtensions
{
    public const string AdministrationClientName = "A360AccessAdministration";

    /// <summary>
    /// Registers the access guard. Each service calls this with its module so that, when the frontend calls the service
    /// directly on its own port (not through the API gateway), the same rules apply: every /api request needs a valid
    /// token, and creates / edits / deletes need the matching permission for <paramref name="module"/>.
    /// </summary>
    public static IServiceCollection AddA360AccessGuard(
        this IServiceCollection services,
        IConfiguration configuration,
        string? module,
        params string[] publicPaths)
    {
        services.AddSingleton(new A360AccessOptions { Module = module, PublicPaths = publicPaths });
        services.AddMemoryCache();
        services.AddSingleton<ICallerAccessProvider, HttpCallerAccessProvider>();
        services.AddHttpClient(AdministrationClientName, client =>
        {
            client.BaseAddress = new Uri(configuration["Services:AdministrationUrl"] ?? "http://localhost:5460/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        return services;
    }

    /// <summary>Adds the guard to the pipeline; call it right after UseAuthentication().</summary>
    public static IApplicationBuilder UseA360AccessGuard(this IApplicationBuilder app)
    {
        return app.UseMiddleware<A360AccessGuardMiddleware>();
    }
}

/// <summary>
/// Sign-in and role-based access for a service's own API. Requests without a valid bearer token get 401; a POST
/// (create; approve / reject: approve), PUT / PATCH (edit) or DELETE (delete) is let through only when the caller's roles allow that action on the
/// service's module. The caller's access comes from the Administration service (GET /api/users/me with the caller's
/// token) and is cached for a minute per token. Same rules as the API gateway's check, for calls that skip the gateway.
/// </summary>
public sealed class A360AccessGuardMiddleware(
    RequestDelegate next,
    A360AccessOptions options,
    ICallerAccessProvider accessProvider,
    ILogger<A360AccessGuardMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsOptions(request.Method)
            || !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || options.PublicPaths.Any(path => request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase)))
        {
            await next(context);
            return;
        }

        if (context.User.Identity?.IsAuthenticated != true)
        {
            await DenyAsync(context, StatusCodes.Status401Unauthorized, "Sign in to continue.");
            return;
        }

        var action = A360Actions.Of(request);
        if (options.Module is null || action is null)
        {
            await next(context);
            return;
        }

        var access = await accessProvider.GetAsync(context.RequestAborted);
        if (access is null)
        {
            await DenyAsync(context, StatusCodes.Status503ServiceUnavailable, "Your permissions could not be checked. Try again in a moment.");
            return;
        }

        // /api/asset-criticality has its own module (same rule as the gateway's route mapping).
        var module = AssetCriticalityPermissions.IsModulePath(request.Path.Value) ? AssetCriticalityPermissions.Module : options.Module;
        if (!access.Allows(module, action))
        {
            logger.LogInformation("Denied {Action} on {Module} for {User}: {Method} {Path}", action, module, access.Email, request.Method, request.Path);
            await DenyAsync(context, StatusCodes.Status403Forbidden, $"Your role doesn't allow you to {action} in {module}. Ask an administrator for access.");
            return;
        }

        await next(context);
    }

    private static Task DenyAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { message });
    }
}
