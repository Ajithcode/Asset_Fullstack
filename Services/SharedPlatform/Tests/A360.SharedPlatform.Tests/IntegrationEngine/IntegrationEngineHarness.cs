using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.WorkflowEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.IntegrationEngine;

/// <summary>A request the fake system received.</summary>
public sealed record SeenRequest(string Method, Uri Uri, Dictionary<string, string> Headers, string? Body)
{
    public JsonNode? Json => IntegrationJson.TryParse(Body);
}

/// <summary>An outside system that answers with whatever the test says, and remembers every request.</summary>
public sealed class FakeSystem : HttpMessageHandler, IHttpClientFactory
{
    public ConcurrentQueue<SeenRequest> Requests { get; } = new();

    public Func<SeenRequest, HttpResponseMessage> Answer { get; set; } = _ => Json(200, new JsonObject());

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var seen = new SeenRequest(request.Method.Method, request.RequestUri!, headers, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
        Requests.Enqueue(seen);
        return Answer(seen);
    }

    public static HttpResponseMessage Json(int status, JsonNode body) =>
        new((HttpStatusCode)status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    public List<SeenRequest> To(string pathPart) => Requests.Where(r => r.Uri.AbsolutePath.Contains(pathPart, StringComparison.Ordinal)).ToList();
}

/// <summary>The Integration Engine over a fresh database, a fake outside system and a clock the test moves.</summary>
public sealed class IntegrationEngineHarness
{
    public const string Client = "acme";
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required IntegrationEngineSettings Settings { get; init; }
    public required IntegrationSecrets Secrets { get; init; }
    public required FakeSystem Fake { get; init; }
    public required IntegrationSystemRepository Systems { get; init; }
    public required IntegrationEndpointRepository Endpoints { get; init; }
    public required IntegrationApiKeyRepository Keys { get; init; }
    public required IntegrationCallLogRepository Logs { get; init; }
    public required ErpConnectorRepository Connectors { get; init; }
    public required ErpPostingRepository Postings { get; init; }
    public required SyncJobRepository Jobs { get; init; }
    public required SyncRecordRepository Records { get; init; }
    public required SyncRunRepository Runs { get; init; }
    public required IntegrationHttp Http { get; init; }
    public required IntegrationHealthMonitor Health { get; init; }
    public required ErpPostingService Erp { get; init; }
    public required SyncService Sync { get; init; }
    public required SyncInboundService Inbound { get; init; }
    public required IntegrationActivity Activity { get; init; }
    public required ApiCatalogueRepository Catalogue { get; init; }
    public required ApiConsumerRepository Consumers { get; init; }
    public required ApiUsageRepository Usage { get; init; }
    public required IntegrationOptionsRepository Options { get; init; }
    public required IntegrationBroker Broker { get; init; }

    public static async Task<IntegrationEngineHarness> CreateAsync(MongoFixture mongo, IHttpClientFactory? transport = null, IntegrationEngineSettings? settings = null)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        settings ??= new IntegrationEngineSettings { RetryDelayMilliseconds = 0, AlertRoles = ["Integration Admin"] };
        var secrets = new IntegrationSecrets(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var fake = new FakeSystem();
        var systems = new IntegrationSystemRepository(database);
        var endpoints = new IntegrationEndpointRepository(database);
        var keys = new IntegrationApiKeyRepository(database);
        var logs = new IntegrationCallLogRepository(database);
        var connectors = new ErpConnectorRepository(database);
        var postings = new ErpPostingRepository(database);
        var jobs = new SyncJobRepository(database);
        var records = new SyncRecordRepository(database);
        var runs = new SyncRunRepository(database);
        var catalogue = new ApiCatalogueRepository(database);
        var consumers = new ApiConsumerRepository(database);
        var usage = new ApiUsageRepository(database);
        var options = new IntegrationOptionsRepository(database);
        foreach (IMongoIndexConfigurator configurator in new IMongoIndexConfigurator[] { systems, endpoints, keys, logs, connectors, postings, jobs, records, runs, catalogue, consumers, usage, options })
        {
            await configurator.CreateIndexesAsync();
        }

        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        var numbers = new IntegrationNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var notifier = new IntegrationNotifier(new MongoOutbox(database, "SharedPlatform", clock), settings);
        var http = new IntegrationHttp(transport ?? fake, secrets, logs, endpoints, settings, clock, options);
        var sync = new SyncService(jobs, records, runs, systems, endpoints, http, numbers, notifier, settings, clock, options);
        var erp = new ErpPostingService(connectors, postings, systems, endpoints, http, numbers, notifier, settings, clock);
        return new IntegrationEngineHarness
        {
            Database = database, Clock = clock, Settings = settings, Secrets = secrets, Fake = fake, Systems = systems, Endpoints = endpoints, Keys = keys, Logs = logs,
            Connectors = connectors, Postings = postings, Jobs = jobs, Records = records, Runs = runs, Http = http,
            Health = new IntegrationHealthMonitor(systems, http, notifier, settings, clock),
            Erp = erp, Options = options, Broker = new IntegrationBroker(database, connectors, postings, erp, jobs, records, sync, notifier, settings, clock),
            Sync = sync,
            Inbound = new SyncInboundService(keys, jobs, sync, logs, settings, clock),
            Activity = new IntegrationActivity(jobs, runs, connectors, postings), Catalogue = catalogue, Consumers = consumers, Usage = usage
        };
    }

    public Task<IntegrationSystem> SystemAsync(string authType = IntegrationAuthTypes.ApiKey, string secret = "s3cr3t-key-9f2a", string baseUrl = "https://erp.example.test/api",
        string code = "SAP") => Systems.CreateAsync(new IntegrationSystem
    {
        Code = code, Name = "SAP S/4HANA", Category = IntegrationCategories.Erp, BaseUrl = baseUrl, AuthType = authType, AuthUserName = "a360-client",
        ApiKeyHeader = authType == IntegrationAuthTypes.ApiKey ? "X-API-Key" : null, TokenUrl = "https://login.example.test/oauth/token",
        SecretProtected = authType == IntegrationAuthTypes.None ? null : Secrets.Protect(secret), Headers = new() { ["X-Tenant"] = "acme" }, HealthPath = "/health",
        Status = IntegrationSystemStatus.Active, ClientId = Client, UpdatedAt = T0
    });

    public Task<IntegrationEndpoint> EndpointAsync(IntegrationSystem system, string code, string method, string path, string? itemsPath = null,
        Dictionary<string, string>? query = null, int maxRetries = 2) => Endpoints.CreateAsync(new IntegrationEndpoint
    {
        Code = code, Name = code, SystemId = system.Id, SystemCode = system.Code, Method = method, Path = path, ItemsPath = itemsPath, Query = query ?? [],
        MaxRetries = maxRetries, Status = IntegrationEndpointStatus.Active, ClientId = Client
    });

    /// <summary>ERP connector posting asset capitalisations to POST /assets/{assetCode}; the ERP number comes back in d.AssetNumber.</summary>
    public async Task<ErpConnector> ConnectorAsync(IntegrationSystem system, int maxAttempts = 3)
    {
        await EndpointAsync(system, "SAP-ASSET-CREATE", IntegrationMethods.Post, "/assets/{assetCode}", maxRetries: 0);
        return await Connectors.CreateAsync(new ErpConnector
        {
            Code = "SAP-PROD", Name = "SAP production", SystemId = system.Id, SystemCode = system.Code, ErpType = ErpTypes.SapS4Hana, CompanyCode = "1000", Currency = "EUR",
            MaxAttempts = maxAttempts, Status = ErpConnectorStatus.Active, ClientId = Client,
            Documents =
            [
                new ErpDocumentMapping
                {
                    DocumentType = ErpDocumentTypes.AssetCapitalization, EndpointCode = "SAP-ASSET-CREATE", ResultNumberPath = "d.AssetNumber",
                    Fields =
                    [
                        new() { Source = "assetCode", Target = "Asset.ExternalId", Transform = IntegrationTransforms.Upper, Required = true },
                        new() { Source = "cost", Target = "Asset.AcquisitionValue", Transform = IntegrationTransforms.Number, Required = true },
                        new() { Source = "capitalisedOn", Target = "Asset.CapitalizationDate", Transform = IntegrationTransforms.Date, Value = "yyyy-MM-dd" },
                        new() { Source = "connector.companyCode", Target = "CompanyCode" },
                        new() { Source = "connector.currency", Target = "Currency" }
                    ]
                }
            ]
        });
    }

    public Task<(ErpPosting Posting, bool Created)> SubmitAsync(string assetCode = "pmp-001", bool postNow = false, string? cost = "1250.50") =>
        Erp.SubmitAsync(new SubmitErpPostingRequest("SAP-PROD", "AssetCapitalization",
            new JsonObject { ["assetCode"] = assetCode, ["cost"] = cost, ["capitalisedOn"] = "2026-11-30T10:00:00Z" },
            "Asset Management", "Asset", $"id-{assetCode}", assetCode.ToUpperInvariant(), null, postNow), Client, null, "ada", default);

    /// <summary>Inbound vendors job over GET /vendors (list in data.items).</summary>
    public async Task<SyncJob> VendorJobAsync(IntegrationSystem system, string mode = SyncModes.Full, bool deleteMissing = false, int? interval = null)
    {
        await EndpointAsync(system, "SAP-VENDORS", IntegrationMethods.Get, "/vendors", itemsPath: "data.items");
        return await Jobs.CreateAsync(new SyncJob
        {
            Code = "VENDORS", Name = "Vendors from SAP", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Inbound, Entity = "Vendors",
            EndpointCode = "SAP-VENDORS", KeyField = "code", Mode = mode, DeleteMissing = deleteMissing, IntervalMinutes = interval, NextRunAt = interval is null ? null : T0,
            WatermarkField = mode == SyncModes.Incremental ? "changedAt" : null, WatermarkParam = mode == SyncModes.Incremental ? "changedSince" : null,
            Status = SyncJobStatus.Active, ClientId = Client,
            Fields =
            [
                new() { Source = "LIFNR", Target = "code", Transform = IntegrationTransforms.Trim, Required = true },
                new() { Source = "NAME1", Target = "name", Transform = IntegrationTransforms.Trim },
                new() { Source = "LAND1", Target = "address.country", Transform = IntegrationTransforms.Upper },
                new() { Source = "CHANGED", Target = "changedAt", Transform = IntegrationTransforms.Date }
            ]
        });
    }

    public static JsonObject Vendors(params (string Code, string Name, string Changed)[] vendors) => new()
    {
        ["data"] = new JsonObject
        {
            ["items"] = new JsonArray(vendors.Select(v => (JsonNode)new JsonObject { ["LIFNR"] = $" {v.Code} ", ["NAME1"] = v.Name, ["LAND1"] = "de", ["CHANGED"] = v.Changed }).ToArray())
        }
    };

    public async Task<List<OutboxMessage>> OutboxAsync(string type) =>
        await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == type).ToListAsync();

    public async Task<List<IntegrationCallLog>> CallsAsync(string? reference = null) =>
        [.. (await Logs.SearchAsync(new IntegrationCallLogQuery(Client, Reference: reference, Limit: 1000))).OrderBy(l => l.At).ThenBy(l => l.Attempt)];
}
