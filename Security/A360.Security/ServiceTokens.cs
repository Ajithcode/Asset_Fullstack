using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace A360.Security;

/// <summary>
/// Short-lived tokens a service uses when it calls another service with no user behind the call (background workers,
/// outbound sends). Signed with the platform key and marked with the <c>svc</c> claim; the API gateway refuses them,
/// so they work only between services.
/// </summary>
public interface IServiceTokenIssuer
{
    string ServiceName { get; }

    /// <summary>A token valid for a few minutes; reused until shortly before it expires.</summary>
    string GetToken();
}

public sealed class ServiceTokenIssuer(JwtSettings settings, string serviceName, TimeProvider? clock = null) : IServiceTokenIssuer
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly JwtSecurityTokenHandler _handler = new();
    private readonly object _gate = new();
    private (string Token, DateTime RenewAt)? _current;

    public string ServiceName { get; } = serviceName;

    /// <summary>The user name a service token carries, e.g. "system (MovementCustody)".</summary>
    public static string ActorOf(string serviceName) => $"system ({serviceName})";

    public string GetToken()
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        lock (_gate)
        {
            if (_current is { } current && current.RenewAt > now)
            {
                return current.Token;
            }

            var token = _handler.WriteToken(new JwtSecurityToken(
                issuer: settings.Issuer,
                audience: settings.Audience,
                claims:
                [
                    new Claim(A360ClaimTypes.Subject, $"svc:{ServiceName}"),
                    new Claim(A360ClaimTypes.UserName, ActorOf(ServiceName)),
                    new Claim(A360ClaimTypes.Role, "System"),
                    new Claim(A360ClaimTypes.Service, ServiceName),
                    new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
                ],
                notBefore: now.AddSeconds(-5),
                expires: now.Add(Lifetime),
                signingCredentials: new SigningCredentials(settings.CreateSigningKey(), SecurityAlgorithms.HmacSha256)));

            _current = (token, now.Add(Lifetime - TimeSpan.FromMinutes(1)));
            return token;
        }
    }
}

/// <summary>
/// For HttpClients that call other A360 services: passes on the signed-in user's token when there is one (so the
/// callee applies the user's permissions), otherwise the service token.
/// </summary>
public sealed class A360ServiceAuthorizationHandler(IHttpContextAccessor httpContextAccessor, IServiceTokenIssuer issuer) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null)
        {
            var user = httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
            request.Headers.Authorization = !string.IsNullOrWhiteSpace(user)
                ? AuthenticationHeaderValue.Parse(user)
                : new AuthenticationHeaderValue("Bearer", issuer.GetToken());
        }

        return base.SendAsync(request, cancellationToken);
    }
}

public static class ServiceTokenServiceCollectionExtensions
{
    /// <summary>Lets this service sign its own calls as <paramref name="serviceName"/>. Needs AddA360JwtAuthentication first.</summary>
    public static IServiceCollection AddA360ServiceTokens(this IServiceCollection services, string serviceName)
    {
        services.AddSingleton<IServiceTokenIssuer>(provider => new ServiceTokenIssuer(provider.GetRequiredService<JwtSettings>(), serviceName));
        services.AddTransient<A360ServiceAuthorizationHandler>();
        return services;
    }

    /// <summary>Adds the user-or-service token to an HttpClient that calls another A360 service.</summary>
    public static IHttpClientBuilder AddA360ServiceAuthorization(this IHttpClientBuilder builder) =>
        builder.AddHttpMessageHandler<A360ServiceAuthorizationHandler>();
}
