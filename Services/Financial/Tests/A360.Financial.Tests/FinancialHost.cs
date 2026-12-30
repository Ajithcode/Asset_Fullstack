using System.Net.Http.Json;
using System.Text.Json;
using A360.Financial.Api.IoC;
using A360.Financial.Api.Middlewares;
using A360.Financial.Api.Endpoints;
using A360.Financial.Api.Reports;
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
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Financial.Tests;

public sealed class FakeMailer : IFinancialReportMailer
{
    public List<(IReadOnlyCollection<string> To, string Subject, ReportFile File)> Sent { get; } = [];

    public bool Broken { get; set; }

    public string? Problem => null;

    public Task SendAsync(IReadOnlyCollection<string> recipients, string subject, string text, ReportFile file, CancellationToken cancellationToken)
    {
        if (Broken) throw new InvalidOperationException("mail server down");
        Sent.Add((recipients, subject, file));
        return Task.CompletedTask;
    }
}

/// <summary>X-Test-User names the caller: "user|client|access", where access is full, view-edit (can't approve), or a site name.</summary>
internal sealed class HeaderCaller(IHttpContextAccessor accessor) : ICurrentUserAccessor, ICallerAccessProvider
{
    private string[] Parts => accessor.HttpContext?.Request.Headers["X-Test-User"].ToString().Split('|') is { Length: 3 } parts ? parts : [];

    public CurrentUser? GetCurrentUser() => Parts is { Length: 3 } p ? new CurrentUser(p[0], p[0], p[0], p[1], "t-" + p[1]) : null;

    public Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default)
    {
        List<ModuleAccess> modules = [new("Financial", ["view", "create", "edit", "delete"])];
        return Task.FromResult(Parts is not { Length: 3 } p ? null : p[2] switch
        {
            "full" => new CallerAccess(null, true, []),
            "view-edit" => new CallerAccess(null, false, modules),
            "create" => new CallerAccess(null, false, [new("Financial", ["create"])]),
            var site => new CallerAccess(null, false, modules, Scope: new CallerScope([site], []))
        });
    }
}

/// <summary>The service's own registrations on a throw-away MongoDB: once with the endpoints only, once with the full pipeline.</summary>
public sealed class FinancialHost : IAsyncLifetime
{
    private IMongoRunner _mongo = null!;
    private WebApplication _app = null!;
    private WebApplication _guarded = null!;

    public FakeMailer Mailer { get; } = new();

    public IServiceProvider Services => _app.Services;

    public IMongoDatabase Database { get; private set; } = null!;

    public HttpClient Guarded { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _mongo = MongoRunner.Run(new MongoRunnerOptions { UseSingleNodeReplicaSet = true });
        Database = new MongoClient(_mongo.ConnectionString).GetDatabase("financial_test");
        await InsertAsync();
        _app = Build();
        _app.MapFinancialSettingsEndpoints();
        _app.MapFinancialReportEndpoints();
        _app.MapRegisterEndpoints();
        _guarded = Build();
        _guarded.UseFinancialApiMiddlewares();
        await _app.StartAsync();
        await _guarded.StartAsync();
        Guarded = Client(_guarded, null);
    }

    public async Task DisposeAsync()
    {
        await Task.WhenAll(_app.StopAsync(), _guarded.StopAsync());
        _mongo.Dispose();
    }

    public HttpClient As(string user) => Client(_app, user);

    private WebApplication Build()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Test", ContentRootPath = Path.GetTempPath() });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = _mongo.ConnectionString, ["MongoDb:DatabaseName"] = "financial_test", ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test",
            ["Jwt:SigningKey"] = "a-signing-key-that-is-only-used-by-these-tests-0123456789", ["Financial:SchedulesEnabled"] = "false"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddFinancialApiServices(builder.Configuration);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<IFinancialReportMailer>(Mailer);
        builder.Services.AddSingleton<ICurrentUserAccessor, HeaderCaller>();
        builder.Services.AddSingleton<ICallerAccessProvider, HeaderCaller>();
        return builder.Build();
    }

    private static HttpClient Client(WebApplication app, string? user)
    {
        var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First() + "/api/financial/") };
        if (user is not null) client.DefaultRequestHeaders.Add("X-Test-User", user);
        return client;
    }

    /// <summary>Records as the other services store them, for c1 and a second client that must never show.</summary>
    private async Task InsertAsync()
    {
        var now = DateTime.UtcNow;
        async Task Add(string collection, string client, params BsonDocument[] rows)
        {
            foreach (var row in rows) row.AddRange(new BsonDocument { { "client_id", client }, { "is_deleted", false }, { "created_at", now } });
            await Database.GetCollection<BsonDocument>(collection).InsertManyAsync(rows);
        }

        BsonDocument Asset(string id, string tag, string name, string site, double cost) => new()
        {
            { "asset_registration_id", id }, { "basic_information", new BsonDocument { { "asset_tag", tag }, { "asset_name", name }, { "status", "Active" }, { "condition", "Good" } } },
            { "classification", new BsonDocument { { "category", "HVAC" }, { "asset_type", "Chiller" }, { "criticality", "Critical" } } },
            { "location_assignment", new BsonDocument("location", new BsonDocument { { "site_id", "S-" + site }, { "site_name", site } }) },
            { "purchase_warranty", new BsonDocument { { "documents", new BsonArray { new BsonDocument { { "file_name", "invoice.pdf" }, { "url", "/media/invoice.pdf" } } } }, { "purchase", new BsonDocument { { "total_cost", cost }, { "currency", "INR" }, { "purchase_date", now.AddDays(-730.5) }, { "purchase_order_number", "PO-1" } } } } }
        };
        await Add("master_asset_types", "c1", new BsonDocument { { "asset_type_name", "chiller" }, { "default_lifetime", 10 }, { "depreciation_method", "Straight Line" }, { "financial", new BsonDocument("salvage_value_percent", 0) } });
        await Add("AssetRegistration", "c1", Asset("AR1", "AC-001", "Chiller", "Dubai", 100_000), Asset("AR2", "AC-002", "Fan", "Sharjah", 20_000), Asset("AR3", "AC-003", "Pump", "Dubai", 5_000));
        await Add("AssetRegistration", "c2", Asset("AR9", "ZZ-9", "Foreign", "Dubai", 999_999));
        await Add("work_orders", "c1",
            new BsonDocument
            {
                { "work_order_id", "WO-1" }, { "asset_id", "AR1" }, { "asset_name", "Chiller" }, { "work_type", "Corrective" }, { "status", "Completed" }, { "actual_end_date", now.AddHours(-1) },
                { "labour", new BsonArray { new BsonDocument { { "technician", "Sam" }, { "hours", 2 }, { "hourly_rate", 100 } }, new BsonDocument { { "technician", "Kim" }, { "hours", 1 }, { "hourly_rate", 100 } } } },
                { "parts", new BsonArray { new BsonDocument { { "part_number", "P-1" }, { "part_name", "Filter" }, { "quantity", 2 }, { "unit_cost", 50 } } } }, { "additional_cost", 25 }
            },
            new BsonDocument { { "work_order_id", "WO-2" }, { "asset_id", "AR2" }, { "asset_name", "Fan" }, { "work_type", "Preventive" }, { "status", "Open" }, { "due_date", now }, { "additional_cost", 10 } },
            new BsonDocument { { "work_order_id", "WO-3" }, { "asset_id", "AR1" }, { "status", "Cancelled" }, { "due_date", now }, { "additional_cost", 9999 } });
        await Add("inventory_items", "c1", new BsonDocument { { "item_code", "P-1" }, { "item_name", "Filter" }, { "item_type", "Spare Part" }, { "unit_cost", 50 }, { "reorder_level", 1 } });
        await Add("downtime_records", "c1", new BsonDocument { { "asset_id", "AR1" }, { "asset_name", "Chiller" }, { "downtime_start", now.AddHours(-2) }, { "downtime_end", now.AddHours(-1) }, { "reason_for_downtime", "Power Issue" } });
        await Add("meter_readings", "c1", new BsonDocument { { "asset_id", "AR1" }, { "meter", "M1" }, { "value", 10 }, { "unit", "MWh" }, { "read_at", now.AddDays(-1) } },
            new BsonDocument { { "asset_id", "AR1" }, { "meter", "M1" }, { "value", 10.5 }, { "unit", "MWh" }, { "read_at", now } });
        await Add("AssetDisposalRequest", "c1", new BsonDocument
        {
            { "request_number", "DR-1" }, { "status", "Approved" }, { "currency", "INR" }, { "method", new BsonDocument { { "method", "Sale" }, { "expected_disposal_date", now.AddDays(30) } } },
            { "assets", new BsonArray { new BsonDocument { { "asset_registration_id", "AR3" }, { "estimated_value", 1500 } } } }
        });
    }
}

internal static class Http
{
    public static async Task<JsonElement> Json(this HttpClient client, string url) => await Read(await client.GetAsync(url), 200);

    public static async Task<JsonElement> Read(HttpResponseMessage response, int status)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode == status, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri}: {(int)response.StatusCode} {body}");
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    public static async Task<JsonElement> Post(this HttpClient client, string url, object body, int status = 201) => await Read(await client.PostAsJsonAsync(url, body), status);

    public static async Task<JsonElement> Put(this HttpClient client, string url, object body, int status = 200) => await Read(await client.PutAsJsonAsync(url, body), status);

    public static async Task<JsonElement> Delete(this HttpClient client, string url, int status = 204) => await Read(await client.DeleteAsync(url), status);

    public static List<string> Keys(this JsonElement screen) => screen.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("key").GetString()!).Order().ToList();
}
