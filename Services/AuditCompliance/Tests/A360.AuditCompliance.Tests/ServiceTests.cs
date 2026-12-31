using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Api.Middlewares;
using A360.Security;
using EphemeralMongo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace A360.AuditCompliance.Tests;

internal sealed class FakeAccess : ICallerAccessProvider
{
    public CallerAccess? Access { get; set; }

    public Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(Access);
}

/// <summary>The service's own registrations and pipeline on a throw-away MongoDB.</summary>
public sealed class ServiceTests : IAsyncLifetime
{
    private const string Key = "a-signing-key-that-is-only-used-by-these-tests-0123456789";

    private readonly FakeAccess _access = new();
    private IMongoRunner _mongo = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _mongo = MongoRunner.Run(new MongoRunnerOptions { UseSingleNodeReplicaSet = true });
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Test", ContentRootPath = Path.GetTempPath() });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = _mongo.ConnectionString, ["MongoDb:DatabaseName"] = "audit_compliance_test",
            ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test", ["Jwt:SigningKey"] = Key, ["Swagger:Enabled"] = "true"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuditComplianceApiServices(builder.Configuration);
        builder.Services.AddSingleton<ICallerAccessProvider>(_access);
        _app = builder.Build();
        _app.UseAuditComplianceApiMiddlewares();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        _mongo.Dispose();
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/swagger/v1/swagger.json")]
    public async Task Is_open_without_signing_in(string path) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(path)).StatusCode);

    [Fact]
    public async Task Api_needs_a_signed_in_user() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/audit-compliance/anything")).StatusCode);

    // Nothing is mapped there yet, so a request the guard lets through ends in 404.
    [Theory]
    [InlineData("Compliance", "create", HttpStatusCode.NotFound)]
    [InlineData("Compliance", "view", HttpStatusCode.Forbidden)]
    [InlineData("Financial", "create", HttpStatusCode.Forbidden)]
    public async Task Writes_need_the_Compliance_permission(string module, string action, HttpStatusCode expected)
    {
        _access.Access = new CallerAccess(null, false, [new ModuleAccess(module, [action])]);
        var token = new JwtSecurityToken("test", "test", [new Claim("sub", "u1")], expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256));
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));

        Assert.Equal(expected, (await _client.PostAsJsonAsync("/api/audit-compliance/anything", new { })).StatusCode);
    }
}
