using System.Net.Http.Json;
using System.Text.Json;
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
using A360.ReportAnalytics.Api.IoC;
using A360.ReportAnalytics.Api.Middlewares;
using A360.ReportAnalytics.Api.Scheduling;
using A360.Security;

namespace A360.ReportAnalytics.Tests;

public sealed class FakeMailer : IReportMailer
{
    public List<(IReadOnlyCollection<string> To, string Subject, string Body, ReportFile? File)> Sent { get; } = [];

    public string? ConfigurationProblem => null;

    public Task SendAsync(IReadOnlyCollection<string> recipients, string subject, string htmlBody, ReportFile? attachment, CancellationToken cancellationToken)
    {
        lock (Sent)
        {
            Sent.Add((recipients, subject, htmlBody, attachment));
        }

        return Task.CompletedTask;
    }
}

/// <summary>The caller is whoever X-Test-User names: "user|client|tenant".</summary>
internal sealed class HeaderUser(IHttpContextAccessor accessor) : ICurrentUserAccessor
{
    public CurrentUser? GetCurrentUser() =>
        accessor.HttpContext?.Request.Headers["X-Test-User"].ToString().Split('|') is { Length: 3 } parts ? new CurrentUser(parts[0], parts[0], parts[0], parts[1], parts[2]) : null;
}

/// <summary>The service's own registrations on a throw-away MongoDB: once with only the new endpoints, once with the full pipeline.</summary>
public sealed class AnalyticsHost : IAsyncLifetime
{
    private IMongoRunner _mongo = null!;
    private WebApplication _app = null!;
    private WebApplication _guarded = null!;

    public FakeMailer Mailer { get; } = new();

    public IServiceProvider Services => _app.Services;

    public IMongoDatabase Database { get; private set; } = null!;

    public HttpClient User { get; private set; } = null!;

    public HttpClient Colleague { get; private set; } = null!;

    public HttpClient OtherClient { get; private set; } = null!;

    public HttpClient Guarded { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _mongo = MongoRunner.Run(new MongoRunnerOptions { UseSingleNodeReplicaSet = true });
        Database = new MongoClient(_mongo.ConnectionString).GetDatabase("analytics_test");
        await SampleData.InsertAsync(Database);
        _app = Build();
        _app.MapNewAnalyticsPages();
        _guarded = Build();
        _guarded.UseReportAnalyticsApiMiddlewares();
        await Task.WhenAll(_app.StartAsync(), _guarded.StartAsync());
        (User, Colleague, OtherClient) = (Client(_app, "sara|c1|t1"), Client(_app, "omar|c1|t1"), Client(_app, "eve|c2|t2"));
        Guarded = Client(_guarded, null);
    }

    public async Task DisposeAsync()
    {
        await Task.WhenAll(_app.StopAsync(), _guarded.StopAsync());
        _mongo.Dispose();
    }

    public static async Task<JsonElement> JsonAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private WebApplication Build()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Test", ContentRootPath = Path.GetTempPath() });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MongoDb:ConnectionString"] = _mongo.ConnectionString, ["MongoDb:DatabaseName"] = "analytics_test", ["Jwt:Issuer"] = "test", ["Jwt:Audience"] = "test",
            ["Jwt:SigningKey"] = "a-signing-key-that-is-only-used-by-these-tests-0123456789"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddReportAnalyticsApiServices(builder.Configuration);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<IReportMailer>(Mailer);
        builder.Services.AddSingleton<ICurrentUserAccessor, HeaderUser>();
        return builder.Build();
    }

    private static HttpClient Client(WebApplication app, string? user)
    {
        var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()) };
        if (user is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-User", user);
        }

        return client;
    }
}

[CollectionDefinition("host")]
public sealed class HostCollection : ICollectionFixture<AnalyticsHost>;

/// <summary>One small company (c1/t1) with figures simple enough to work out by hand, and a second (c2/t2) that must never show.</summary>
internal static class SampleData
{
    public static readonly DateTime Now = DateTime.UtcNow;

    /// <summary>The last 60 days, ending today.</summary>
    public static readonly string Range = $"from={Now.AddDays(-59):yyyy-MM-dd}&to={Now:yyyy-MM-dd}";

    public static async Task InsertAsync(IMongoDatabase database)
    {
        ObjectId pump = ObjectId.GenerateNewId(), fan = ObjectId.GenerateNewId(), foreign = ObjectId.GenerateNewId();
        ObjectId item = ObjectId.GenerateNewId(), main = ObjectId.GenerateNewId(), second = ObjectId.GenerateNewId(), undone = ObjectId.GenerateNewId();

        async Task Add(string collection, params BsonDocument[] rows)
        {
            foreach (var row in rows)
            {
                row.TryAdd("_id", ObjectId.GenerateNewId());
                row.TryAdd("client_id", "c1");
                row.TryAdd("tenant_id", "t1");
                row.TryAdd("created_at", Now.AddDays(-50));
                row.TryAdd("is_deleted", false);
            }

            await database.GetCollection<BsonDocument>(collection).InsertManyAsync(rows);
        }

        BsonDocument Asset(ObjectId id, string code, string name, string type, double cost, string currency, string site) => new()
        {
            { "_id", id }, { "asset_registration_id", code }, { "basic_information", new BsonDocument { { "asset_name", name }, { "status", "Active" } } },
            { "classification", new BsonDocument { { "category", "Machinery" }, { "asset_type", type }, { "useful_life_years", 10 }, { "cost_center", "CC1" }, { "business_unit", site == "Dubai" ? "North" : "South" } } },
            { "location_assignment", new BsonDocument("location", new BsonDocument("site_name", site)) },
            { "purchase_warranty", new BsonDocument("purchase", new BsonDocument { { "total_cost", cost }, { "currency", currency }, { "purchase_date", Now.AddDays(-365.25) } }) }
        };
        var other = Asset(foreign, "AST-9", "Foreign asset", "Pump", 999999, "AED", "Dubai");
        (other["client_id"], other["tenant_id"]) = ("c2", "t2");
        // The pump's 10,000 USD is 36,725 AED; the fan's currency has no rate.
        await Add("AssetRegistration", Asset(pump, "AST-1", "=Pump", "Pump", 10000, "USD", "Dubai"), Asset(fan, "AST-2", "Fan", "Fan", 5000, "XYZ", "Sharjah"), other);
        await Add("master_sites", new BsonDocument { { "site_name", "Dubai" }, { "code", "DXB" }, { "latitude", 25.2 }, { "longitude", 55.3 } });
        await Add("cost_centers", new BsonDocument { { "code", "CC1" }, { "name", "Plant" } });
        await Add("cost_tracking_records", new BsonDocument
        {
            { "asset_id", "AST-1" }, { "labor_cost", 300 }, { "spare_parts_cost", 500 }, { "total_maintenance_cost", 1100 }, { "budget_allocation", 1000 }, { "created_at", Now.AddDays(-10) }
        });

        // Stock: +100 at 10, −40 issued, an issue of 5 undone, 20 moved to the second warehouse. On hand 60 = 600 AED.
        await Add("inventory_items", new BsonDocument { { "_id", item }, { "item_code", "IT-1" }, { "item_name", "Bearing" }, { "category", "Spare Parts" }, { "unit_cost", 10 }, { "reorder_level", 0 }, { "is_critical", true }, { "preferred_supplier", "Acme" } });
        await Add("inventory_warehouses", new BsonDocument { { "_id", main }, { "code", "W1" }, { "name", "Main" }, { "site", "Dubai" }, { "capacity_items", 80 } },
            new BsonDocument { { "_id", second }, { "code", "W2" }, { "name", "Second" }, { "site", "Sharjah" } });
        await Add("inventory_stock_balances", new BsonDocument { { "item_id", item.ToString() }, { "warehouse_id", main.ToString() }, { "quantity_on_hand", 40 }, { "quantity_reserved", 5 }, { "average_cost", 10 } },
            new BsonDocument { { "item_id", item.ToString() }, { "warehouse_id", second.ToString() }, { "quantity_on_hand", 20 }, { "average_cost", 10 } });
        await Add("inventory_reorder_levels", new BsonDocument { { "item_id", item.ToString() }, { "warehouse_id", main.ToString() }, { "reorder_level", 50 } });
        BsonDocument Move(string type, double quantity, int daysAgo, ObjectId? id = null) => new()
        {
            { "_id", id ?? ObjectId.GenerateNewId() }, { "transaction_type", type }, { "item_id", item.ToString() }, { "warehouse_id", main.ToString() }, { "quantity", quantity }, { "unit_cost", 10 },
            { "total_cost", quantity * 10 }, { "transaction_date", Now.AddDays(-daysAgo) }, { "status", "Posted" }
        };
        var transfer = Move("Transfer", 20, 3);
        transfer["to_warehouse_id"] = second.ToString();
        var reversal = Move("Reversal", 5, 4);
        reversal["reversal_of_id"] = undone.ToString();
        // Of the 40 issued, 30 went to Production on an issue form; the rest was posted straight to the ledger.
        var issued = ObjectId.GenerateNewId();
        await Add("inventory_stores", new BsonDocument { { "code", "S1" }, { "name", "Ground floor" }, { "warehouse_id", main.ToString() } });
        await Add("inventory_stock_documents", new BsonDocument
        {
            { "kind", "Issue" }, { "department", "Production" }, { "document_status", "Posted" },
            { "lines", new BsonArray { new BsonDocument("postings", new BsonArray { new BsonDocument("transaction_id", issued.ToString()) }) } }
        });
        await Add("user_management_users", new BsonDocument { { "name", "Nadia" }, { "status", "Active" } }, new BsonDocument { { "name", "Left Us" }, { "status", "Inactive" } },
            new BsonDocument { { "name", "Eve" }, { "client_id", "c2" }, { "tenant_id", "t2" } });
        await Add("inventory_transactions", Move("Receipt", 100, 40), Move("Issue", 30, 10, issued), Move("Issue", 10, 10), Move("Issue", 5, 5, undone), reversal, transfer);

        // Three inspections done (two passed), one due and not done.
        BsonDocument Inspection(string code, string? result, string category) => new()
        {
            { "inspection_code", code }, { "category", category }, { "site_name", "Dubai" }, { "due_date", Now.AddDays(-8).ToString("yyyy-MM-dd") }, { "asset_code", "AST-1" },
            { "completed_at", result is null ? BsonNull.Value : Now.AddDays(-9).ToString("yyyy-MM-ddTHH:mm:ss") }, { "overall_result", result is null ? BsonNull.Value : result }, { "status", result is null ? "Scheduled" : "Completed" }
        };
        await Add("inspections", Inspection("I-1", "Pass", "Safety"), Inspection("I-2", "Pass", "Environmental"), Inspection("I-3", "Fail", "Safety"), Inspection("I-4", null, "Safety"));
        await Add("inspection_findings", new BsonDocument
        {
            { "finding_code", "F-1" }, { "title", "Guard missing" }, { "inspection_code", "I-3" }, { "severity", "Critical" }, { "site_name", "Dubai" }, { "status", "Open" },
            { "due_date", Now.AddDays(-2).ToString("yyyy-MM-dd") }, { "corrective_action", "Fit guard" }, { "created_at", Now.AddDays(-9) }
        });
        await Add("permit_masters", new BsonDocument { { "permit_id", "P-1" }, { "permit_title", "Fire permit" }, { "valid_to", Now.AddDays(45) }, { "location_name", "Dubai" } });

        // One device reporting on 2 days, with the asset running 300 of 400 minutes.
        await Add("IoTDevice", new BsonDocument { { "device_id", "D-1" }, { "device_type", "Vibration Sensor" }, { "asset_registration_id", "AST-1" }, { "last_seen_at", Now.AddMinutes(-5) }, { "created_at", Now.AddDays(-20) } });
        await Add("TelemetryReading", new BsonDocument { { "device_id", "D-1" }, { "recorded_at", Now.AddDays(-3) } }, new BsonDocument { { "device_id", "D-1" }, { "recorded_at", Now.AddDays(-2) } });
        await Add("AssetUtilization", new BsonDocument { { "asset_registration_id", "AST-1" }, { "date", Now.AddDays(-3) }, { "running_minutes", 300 }, { "idle_minutes", 100 } });
        await Add("IoTAlert", new BsonDocument { { "alert_id", "AL-1" }, { "raised_at", Now.AddDays(-1) }, { "device_id", "D-1" }, { "asset_registration_id", "AST-1" }, { "severity", "Critical" }, { "event_type", "Vibration" }, { "status", "Open" } });

        // One prediction that came true, one false alarm, and a current high-risk one.
        await Add("predictive_maintenance_alerts",
            new BsonDocument { { "asset_id", "AST-1" }, { "asset_type", "Pump" }, { "risk_level", "High" }, { "health_score", 30 }, { "predicted_failure_date", Now.AddDays(10) }, { "confidence", 60 } },
            new BsonDocument { { "asset_id", "AST-1" }, { "asset_type", "Pump" }, { "risk_level", "High" }, { "health_score", 50 }, { "predicted_failure_date", Now.AddDays(-20) }, { "actual_failure_date", Now.AddDays(-22) } },
            new BsonDocument { { "asset_id", "AST-2" }, { "asset_type", "Fan" }, { "risk_level", "At Risk" }, { "health_score", 70 }, { "predicted_failure_date", Now.AddDays(-30) } });
        await Add("work_orders", new BsonDocument
        {
            { "work_order_id", "WO-1" }, { "asset_id", "AST-1" }, { "asset_name", "=Pump" }, { "work_type", "Corrective" }, { "priority", "High" }, { "status", "Open" }, { "due_date", Now.AddDays(-1) },
            { "labour", new BsonArray { new BsonDocument { { "hours", 2 }, { "hourly_rate", 50 } } } }, { "parts", new BsonArray { new BsonDocument { { "quantity", 3 }, { "unit_cost", 10 } } } }, { "additional_cost", 20 }
        });
    }

    private static void TryAdd(this BsonDocument document, string name, BsonValue value)
    {
        if (!document.Contains(name))
        {
            document[name] = value;
        }
    }
}
