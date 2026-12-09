using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using A360.Security;
using Microsoft.IdentityModel.Tokens;

namespace A360.MovementCustody.Tests.SharedServices;

public sealed class SecurityTests
{
    [Theory]
    [InlineData("POST", "/api/asset-movements", "create")]
    [InlineData("POST", "/api/asset-movements/1/approve", "approve")]
    [InlineData("POST", "/api/reservations/1/reject", "approve")]
    [InlineData("POST", "/api/reservations/availability/check", "create")]
    [InlineData("POST", "/api/assets/search", "view")]
    [InlineData("POST", "/api/assets/bulk-export", "view")]
    [InlineData("PUT", "/api/asset-movements/1", "edit")]
    [InlineData("DELETE", "/api/asset-movements/1", "delete")]
    [InlineData("GET", "/api/asset-movements", null)]
    public void Actions_are_derived_the_same_way_by_gateway_and_services(string method, string path, string? expected) =>
        Assert.Equal(expected, A360Actions.Of(method, path));

    [Fact]
    public void Scope_limits_sites_and_categories_but_full_access_and_empty_lists_do_not()
    {
        var limited = new CallerAccess("a@x", false, [], ["Store Keeper"], new CallerScope(["SITE-1"], ["Tools"]));
        Assert.True(limited.AllowsSite("site-1"));
        Assert.False(limited.AllowsSite("SITE-2"));
        Assert.False(limited.AllowsSite(null));
        Assert.True(limited.AllowsCategory("Tools"));
        Assert.False(limited.AllowsCategory("Vehicles"));

        var sitesOnly = limited with { Scope = new CallerScope(["SITE-1"], []) };
        Assert.True(sitesOnly.AllowsCategory("Vehicles"));

        var admin = limited with { FullAccess = true };
        Assert.True(admin.AllowsSite("SITE-2"));
        Assert.True(admin.HasRole("Asset Manager"));
        Assert.True(limited.HasRole("store keeper"));
        Assert.False(limited.HasRole("Asset Manager"));
    }

    private static readonly JwtSettings Jwt = new()
    {
        Issuer = "A360.UserAccount", Audience = "A360.Api", SigningKey = new string('k', 48)
    };

    [Fact]
    public void Service_token_is_valid_for_the_platform_carries_the_service_claim_and_is_reused()
    {
        var issuer = new ServiceTokenIssuer(Jwt, "MovementCustody");
        var token = issuer.GetToken();

        var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer = Jwt.Issuer,
            ValidAudience = Jwt.Audience,
            IssuerSigningKey = Jwt.CreateSigningKey(),
            NameClaimType = A360ClaimTypes.UserName
        }, out _);

        Assert.Equal("MovementCustody", principal.FindFirst(A360ClaimTypes.Service)?.Value);
        Assert.Equal("system (MovementCustody)", principal.Identity!.Name);
        Assert.Same(token, issuer.GetToken());
    }

    [Fact]
    public void Service_token_is_renewed_before_it_expires()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var issuer = new ServiceTokenIssuer(Jwt, "MovementCustody", clock);
        var first = issuer.GetToken();

        clock.Advance(ServiceTokenIssuer.Lifetime - TimeSpan.FromSeconds(30));

        Assert.NotEqual(first, issuer.GetToken());
    }

    [Fact]
    public async Task Service_authorization_forwards_the_users_token_else_sends_the_service_token()
    {
        var issuer = new ServiceTokenIssuer(Jwt, "MovementCustody");
        var accessor = new Microsoft.AspNetCore.Http.HttpContextAccessor();
        var capture = new CaptureHandler();
        var handler = new A360ServiceAuthorizationHandler(accessor, issuer) { InnerHandler = capture };
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://workflows/") };

        await client.GetAsync("x");
        Assert.Equal(issuer.GetToken(), capture.Last!.Parameter);

        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer user-token";
        accessor.HttpContext = context;
        await client.GetAsync("x");
        Assert.Equal("user-token", capture.Last!.Parameter);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public System.Net.Http.Headers.AuthenticationHeaderValue? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request.Headers.Authorization;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        }
    }
}

public sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
