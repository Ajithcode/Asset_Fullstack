using A360.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace A360.ApiGateway.Middlewares;

/// <summary>
/// Requires a valid bearer token for every request passing through the gateway, except the public
/// endpoints needed to check health and browse swagger.
/// </summary>
public sealed class GatewayAuthenticationMiddleware
{
    // Sign-up and sign-in happen before the caller has a token.
    private static readonly string[] PublicAuthPaths =
    [
        "/api/auth/roles",
        "/api/auth/register",
        "/api/auth/login",
        "/api/auth/verify-otp",
        "/api/auth/verify-totp",
        "/api/auth/refresh",
        "/api/auth/logout",
        // IoT devices push data with their connection key (X-IoT-Key), checked by the IoT Engine itself.
        "/api/iot-engine/ingest",
        "/api/iot-engine/ingest/raw",
        // Outside systems push sync records with an Integration Engine API key (X-Integration-Key), checked by the engine itself.
        "/api/integration-engine/inbound",
        // People open their invitation or password reset link before they have a sign-in; the single-use token is checked by the RBAC & Security Engine.
        "/api/rbac-engine/invitations/verify",
        "/api/rbac-engine/invitations/accept",
        "/api/rbac-engine/password-resets/verify",
        "/api/rbac-engine/password-resets/use",
        // Invited people open their link before they have an account; the invitation token secures these
        "/api/invitations/validate",
        "/api/invitations/accept"
    ];

    // Path prefixes open without a sign-in: other systems read reports with a report API key, checked by the Reporting Engine itself.
    private static readonly string[] PublicPrefixes = ["/api/reporting-engine/external"];

    private readonly RequestDelegate _next;

    public GatewayAuthenticationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Service tokens are for calls between services inside the platform; they are never accepted from outside.
        if (context.User.FindFirst(A360ClaimTypes.Service) is not null)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Service tokens cannot be used through the API gateway." });
            return;
        }

        if (HttpMethods.IsOptions(context.Request.Method)
            || IsPublicPath(context.Request.Path)
            || IsUploadedFile(context.Request)
            || context.User.Identity?.IsAuthenticated == true)
        {
            await _next(context);
            return;
        }

        await context.ChallengeAsync(JwtBearerDefaults.AuthenticationScheme);
    }

    // Files saved by the Media service (random file names under /uploads/<category>/) are read by <img> / download
    // links, which can't send a bearer token. Only reading is public; uploading still needs a signed-in user.
    private static bool IsUploadedFile(HttpRequest request)
    {
        return (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && request.Path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPublicPath(PathString path)
    {
        var value = (path.Value ?? string.Empty).TrimEnd('/');

        if (PublicAuthPaths.Contains(value, StringComparer.OrdinalIgnoreCase)
            || PublicPrefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var segments = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        // Gateway's own swagger UI, merged document and health/info endpoints.
        if (segments[0] is "swagger" or "openapi" or "gateway")
        {
            return true;
        }

        // Downstream service swagger documents and health checks, e.g. /project/swagger/v1/swagger.json, /project/health.
        return segments.Length >= 2
            && !string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(segments[1], "swagger", StringComparison.OrdinalIgnoreCase)
                || (segments.Length == 2 && string.Equals(segments[1], "health", StringComparison.OrdinalIgnoreCase)));
    }
}
