using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using A360.Asset.Api.IoC;
using A360.Asset.Api.Middlewares;
using A360.Asset.Domain.Entities;
using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Api.Middlewares;
using A360.Repository.Repositories;
using A360.Security;
using EphemeralMongo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.AssetAudit;

/// <summary>Access by the signed-in user's name.</summary>
internal sealed class AccessByUser(IHttpContextAccessor http) : ICallerAccessProvider
{
    private static readonly string[] All = ["view", "create", "edit", "delete", "approve"];
    private static ModuleAccess On(string module, params string[] actions) => new(module, [.. actions]);

    public Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(http.HttpContext?.User.FindFirst("sub")?.Value switch
    {
        "auditor" => new CallerAccess(null, false, [On("Compliance", "view", "create", "edit")]),
        "outsider" => new CallerAccess(null, false, [On("Assets", All)]),
        "south" => new CallerAccess(null, false, [On("Compliance", All)], null, new CallerScope(["SITE-S"], null)),
        "no-assets" => new CallerAccess(null, false, [On("Compliance", All), On("Assets", "view")]),
        null => null,
        _ => new CallerAccess(null, true, [])
    });
}

/// <summary>The Audit &amp; Compliance API and the real Asset API on a throw-away database.</summary>
public sealed class AuditHost : IAsyncLifetime
{
    private const string Key = "a-signing-key-that-is-only-used-by-these-tests-0123456789";
    private const string Base = "/api/audit-compliance/asset-audit/";

    // One server for the whole run, a database of its own for every test.
    private static readonly Lazy<IMongoRunner> Mongo = new(() =>
    {
        var runner = MongoRunner.Run(new MongoRunnerOptions { UseSingleNodeReplicaSet = true });
        AppDomain.CurrentDomain.ProcessExit += (_, _) => runner.Dispose();
        return runner;
    });

    private readonly string _database = "audit_" + Guid.NewGuid().ToString("N");
    private WebApplication _assets = null!, _audit = null!;
    private HttpClient _client = null!;

    public IMongoDatabase Db { get; private set; } = null!;

    public IServiceProvider Services => _audit.Services;

    public async Task InitializeAsync()
    {
        Db = new MongoClient(Mongo.Value.ConnectionString).GetDatabase(_database);
        _assets = Build(b => b.Services.AddAssetApiServices(b.Configuration), app => app.UseAssetApiMiddlewares());
        await _assets.StartAsync();
        _audit = Build(b => b.Services.AddAuditComplianceApiServices(b.Configuration), app => app.UseAuditComplianceApiMiddlewares());
        using (var scope = _audit.Services.CreateScope())
        {
            foreach (var indexes in scope.ServiceProvider.GetServices<IMongoIndexConfigurator>()) await indexes.CreateIndexesAsync();
        }

        await _audit.StartAsync();
        _client = new HttpClient { BaseAddress = Address(_audit) };

        await Db.GetCollection<BsonDocument>("user_management_users").InsertOneAsync(new BsonDocument { { "username", "meera" }, { "name", "Meera Nair" }, { "status", "Active" } });
        await Db.GetCollection<AssetRegistration>("AssetRegistration").InsertManyAsync(
        [
            Asset("AST-1", "Laptop 1", "IT Equipment", "N", "Hall"), Asset("AST-2", "Laptop 2", "IT Equipment", "N", "Hall"), Asset("AST-3", "Desk", "Office Furniture", "N", "Store"),
            Asset("AST-4", "Pump", "Plant", "S", "Yard"), Asset("AST-5", "Drill", "Plant", "S", "Yard"), Asset("AST-6", "Old pump", "Plant", "S", "Yard", "Disposed")
        ]);
    }

    /// <summary>A record complete enough for the Asset service to accept updates.</summary>
    public static AssetRegistration Asset(string id, string name, string category, string site, string room, string status = "Active") => new()
    {
        Id = MongoObjectId.Create(), AssetRegistrationId = id, Status = "Active",
        BasicInformation = new AssetBasicInformation { AssetName = name, AssetTag = "TAG-" + id, SerialNumber = "SN-" + id, Barcode = "BC-" + id, Status = status, Condition = "Good", Description = "Keep me" },
        Classification = new AssetClassification { Category = category, SubCategory = "Any", AssetType = "Any", Criticality = "Low", Department = "Ops", TaggingMethod = "Barcode", LifecycleStage = "In Use" },
        LocationAssignment = new AssetLocationAssignment
        {
            Location = new AssetLocation
            {
                CountryId = "IN", CountryName = "India", SiteId = "SITE-" + site, SiteName = site == "N" ? "North Plant" : "South Plant", BuildingId = "B-" + site, BuildingName = "Main", FloorId = "F-" + site, FloorName = "Ground",
                RoomId = $"{site}-{room}", RoomName = room, LocationPath = $"India > {site} > Main > Ground > {room}", Latitude = 1
            },
            Assignment = new AssetAssignment { CustodianDepartment = "Ops", AssignedToUserId = "u-ravi", AssignedToName = "Ravi" }
        },
        PurchaseWarranty = new AssetPurchaseWarranty { Purchase = new AssetPurchase { PurchaseOrderNumber = "PO", SupplierVendor = "V", Manufacturer = "M", PurchaseDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), PurchaseCost = 1, Quantity = 1 } }
    };

    private WebApplication Build(Action<WebApplicationBuilder> services, Action<WebApplication> pipeline)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Test", ContentRootPath = Path.GetTempPath() });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = Mongo.Value.ConnectionString, ["MongoDb:DatabaseName"] = _database, ["Outbox:WorkerEnabled"] = "false",
            ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test", ["Jwt:SigningKey"] = Key, ["Services:AssetUrl"] = _assets is null ? null : Address(_assets).ToString()
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        services(builder);
        builder.Services.AddSingleton<ICallerAccessProvider, AccessByUser>();
        var app = builder.Build();
        pipeline(app);
        return app;
    }

    private static Uri Address(WebApplication app) => new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _audit.StopAsync();
        await _assets.StopAsync();
        await Db.Client.DropDatabaseAsync(_database);
    }

    public async Task<HttpResponseMessage> RawAsync(HttpMethod method, string path, object? body = null, string user = "boss")
    {
        using var request = new HttpRequestMessage(method, path.StartsWith('/') ? path : Base + path) { Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body)) };
        var token = new JwtSecurityToken("test", "test", [new Claim("sub", user), new Claim("name", user)], expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return await _client.SendAsync(request);
    }

    /// <summary>Sends it, checks the status and returns the answer.</summary>
    public async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string user = "boss")
    {
        using var response = await RawAsync(method, path, body, user);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"{method} {path}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!;
    }

    public Task<JsonNode> GetAsync(string path, string user = "boss") => SendAsync(HttpMethod.Get, path, null, HttpStatusCode.OK, user);

    public Task<JsonNode> PostAsync(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string user = "boss") => SendAsync(HttpMethod.Post, path, body, expected, user);

    public Task<JsonNode> PutAsync(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string user = "boss") => SendAsync(HttpMethod.Put, path, body, expected, user);

    public static object Campaign(string scope = "All Assets", string locations = "All Locations", string status = "In Progress", string name = "Year-end audit") => new
    {
        Name = name, Scope = scope, Locations = locations, Status = status, Owner = "Meera Nair", Start = DateTime.UtcNow.ToString("yyyy-MM-dd"), End = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd")
    };

    /// <summary>Creates a campaign and returns its code.</summary>
    public async Task<string> CreateAsync(object? campaign = null) => (string)(await PostAsync("campaigns", campaign ?? Campaign(), HttpStatusCode.Created))["code"]!;

    public Task<AssetRegistration> RegisteredAsync(string id) => Db.GetCollection<AssetRegistration>("AssetRegistration").Find(a => a.AssetRegistrationId == id).SingleAsync();
}
