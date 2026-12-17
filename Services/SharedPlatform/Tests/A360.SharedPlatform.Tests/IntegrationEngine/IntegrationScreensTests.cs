using System.Text.Json.Nodes;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.IntegrationEngine.FakeSystem;
using static A360.SharedPlatform.Tests.IntegrationEngine.IntegrationEngineHarness;

namespace A360.SharedPlatform.Tests.IntegrationEngine;

/// <summary>Screen rules without a database: schedules, retry policies, filters, catalogue paths and documents.</summary>
public sealed class IntegrationScreenRuleTests
{
    [Fact]
    public void Schedule_labels_are_read_and_daily_runs_follow_the_time_zone()
    {
        int? Interval(string label) => SyncSchedule.TryParse(label, out var minutes, out _) ? minutes : -1;
        Assert.Equal([15, 60, 360, null, -1], new[] { "Every 15 min", "Hourly", "Every 6 hours", "Manual", "Weekly on Mondays" }.Select(Interval));
        Assert.True(SyncSchedule.TryParse("Daily (01:00)", out var none, out var at));
        Assert.Equal((null, "01:00"), (none, at));

        var job = new SyncJob { DailyAt = "01:00", ScheduleTimeZone = "Asia/Kolkata" };
        Assert.Equal("Daily (01:00)", SyncSchedule.Label(job));
        // 08:00 UTC is 13:30 in India: the next 01:00 there is 19:30 UTC the same day.
        Assert.Equal(new DateTime(2026, 12, 1, 19, 30, 0, DateTimeKind.Utc), SyncSchedule.Next(job, T0));
        Assert.Equal(T0.AddMinutes(30), SyncSchedule.Next(new SyncJob { IntervalMinutes = 30 }, T0));
        Assert.Equal(["Every 30 min", "Hourly", "Every 6 hours", "Manual"],
            new int?[] { 30, 60, 360, null }.Select(m => SyncSchedule.Label(new SyncJob { IntervalMinutes = m })));
    }

    [Fact]
    public void Retry_policies_and_filters_read_as_the_form_says()
    {
        Assert.True(SyncRetryPolicy.TryParse("3 Retries (5 min, 15 min, 30 min)", out var attempts, out var delays));
        Assert.Equal(3, attempts);
        Assert.Equal([5, 15, 30], delays);
        Assert.Equal("3 Retries (5 min, 15 min, 30 min)", SyncRetryPolicy.Label(attempts, delays));
        Assert.Equal(30, SyncRetryPolicy.Delay([5, 15, 30], 5));   // past the list: the last wait
        Assert.True(SyncRetryPolicy.TryParse("No Retry", out var zero, out _) && zero == 0);
        Assert.False(SyncRetryPolicy.TryParse("whenever", out _, out _));

        var record = JsonNode.Parse("""{"department":"Ops","site":"PLANT-1","email":""}""")!.AsObject();
        SyncFilter F(string field, string op, string? value = null) => new() { Field = field, Operator = op, Value = value };
        Assert.True(SyncFilters.Matches(record, [F("department", SyncFilterOperators.In, "ops, Finance"), F("site", SyncFilterOperators.StartsWith, "PLANT"), F("email", SyncFilterOperators.Missing)]));
        Assert.False(SyncFilters.Matches(record, [F("department", SyncFilterOperators.IsNot, "OPS")]));

        var errors = new IntegrationErrors();
        SyncFilters.Check([F("a.$b", SyncFilterOperators.Is, "x"), F("site", "Around", "x"), F("site", SyncFilterOperators.Is)], errors, "Filters");
        Assert.Equal(3, errors["Filters"].Length);
    }

    [Fact]
    public void Catalogue_paths_are_checked_filled_and_matched()
    {
        Assert.True(ApiPaths.IsValid("/api/v1/assets/{id}"));
        Assert.All(["api/v1/x", "/api/v1/x y", "/api/../admin", "/api/v1/x?y=1", "/api/{a b}", "/api//x"], p => Assert.False(ApiPaths.IsValid(p)));
        var (filled, missing) = ApiPaths.Fill("/api/v1/assets/{id}", new Dictionary<string, string> { ["id"] = "AS/1" }, new Dictionary<string, string>());
        Assert.Equal(("/api/v1/assets/AS%2F1", 0), (filled, missing.Count));
        Assert.Equal(["id"], ApiPaths.Fill("/api/v1/assets/{id}", null, new Dictionary<string, string>()).Missing);
        Assert.True(ApiPaths.Matches("/api/v1/assets/{id}", "/API/v1/assets/AS-10045?expand=1"));
        Assert.False(ApiPaths.Matches("/api/v1/assets/{id}", "/api/v1/assets/AS-1/history"));
        Assert.False(ApiPaths.Matches("/api/v1.0/x", "/api/v1-0/x"));   // the dot is a dot
    }

    private static ApiCatalogueEntry[] Apis() =>
    [
        new()
        {
            Code = "CAT-001", Name = "Get Asset Details", Module = "Asset360", Method = "GET", Path = "/api/v1/assets/{id}", Auth = ApiCatalogueAuth.OAuth2, Version = "v1.0",
            Status = ApiCatalogueStatus.Active, SampleValues = new() { ["id"] = "AS-10045" }, SampleResponse = """{"assetCode":"AS-10045"}"""
        },
        new()
        {
            Code = "CAT-002", Name = "Create Work Order", Module = "Asset360", Method = "POST", Path = "/api/v1/workorders", Auth = ApiCatalogueAuth.ApiKey, Version = "v1.0",
            Status = ApiCatalogueStatus.Deprecated, SampleRequest = """{"title":"Fix pump","urgent":true}"""
        }
    ];

    [Fact]
    public void Examples_openapi_and_postman_describe_the_catalogue()
    {
        var (curl, response) = ApiCatalogueDocs.Example(Apis()[0], "https://api.asset360.com", "curl");
        Assert.Equal("curl -X GET \\\n  \"https://api.asset360.com/api/v1/assets/AS-10045\" \\\n  -H \"Authorization: Bearer <access_token>\" \\\n  -H \"Accept: application/json\"", curl);
        Assert.Contains("\"assetCode\": \"AS-10045\"", response);
        var (python, _) = ApiCatalogueDocs.Example(Apis()[1], null, "python");
        Assert.Contains("\"X-API-Key\": \"<api_key>\"", python);
        Assert.Contains("\"urgent\": True", python);

        var openApi = ApiCatalogueDocs.OpenApi(Apis(), "https://api.asset360.com", "Asset360 API");
        var (operations, problems) = ApiCatalogueDocs.ReadOpenApi(JsonNode.Parse(openApi.ToJsonString()), 100);
        Assert.Empty(problems);
        Assert.Equal([("GET", "/api/v1/assets/{id}", ApiCatalogueAuth.OAuth2, false, "v1.0"), ("POST", "/api/v1/workorders", ApiCatalogueAuth.ApiKey, true, "v1.0")],
            operations.Select(o => (o.Method, o.Path, o.Auth, o.Deprecated, o.Version)).OrderBy(o => o.Path));
        Assert.Contains("Fix pump", operations.Single(o => o.Method == "POST").SampleRequest);

        var postman = ApiCatalogueDocs.Postman(Apis(), "https://api.asset360.com", "Asset360 API");
        var requests = postman["item"]![0]!["item"]!.AsArray();
        Assert.Equal("{{baseUrl}}/api/v1/assets/:id", requests.Single(r => r!["name"]!.GetValue<string>() == "Get Asset Details")!["request"]!["url"]!["raw"]!.GetValue<string>());
    }

    [Fact]
    public void Bi_directional_jobs_send_with_the_mapping_turned_round()
    {
        var job = new SyncJob
        {
            Direction = IntegrationDirections.BiDirectional, KeyField = "employeeCode",
            Fields =
            [
                new() { Source = "EMPID", Target = "employeeCode", Transform = IntegrationTransforms.Trim, Required = true },
                new() { Source = "NAME", Target = "fullName", Transform = IntegrationTransforms.Upper },
                new() { Target = "source", Transform = IntegrationTransforms.Constant, Value = "HR" }
            ]
        };
        Assert.Equal([("employeeCode", "EMPID", IntegrationTransforms.Trim), ("fullName", "NAME", IntegrationTransforms.None)],
            SyncJobSetup.SendFields(job).Select(f => (f.Source!, f.Target, f.Transform)));
        Assert.Equal([("employeeCode", true), ("fullName", false), ("source", false)], SyncJobSetup.StageFields(job).Select(f => (f.Target, f.Required)));
        Assert.Equal(["the API changed Asset360 records are sent to"], SyncJobSetup.Missing(job));
    }
}

[Collection(MongoCollection.Name)]
public sealed class IntegrationScreensTests(MongoFixture mongo)
{
    private static SaveSyncJobRequest Job(string name, string systemId, string direction, string? endpoint = null, string? key = null, List<IntegrationFieldMapping>? fields = null) =>
        new(null, name, null, systemId, direction, null, endpoint, key, fields, null, null, null, null, null, null, null, null);

    [Fact]
    public async Task A_flow_from_the_form_waits_for_its_mapping_then_runs()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = new SyncJob { Code = "FLOW-1", Status = SyncJobStatus.Active, ClientId = Client };
        await SyncJobEndpoints.ApplyAsync(job, Job("Sync Assets (Master)", system.Id, IntegrationDirections.Outbound) with { Entity = "Asset Master", Schedule = "Hourly" },
            engine.Jobs, engine.Systems, engine.Endpoints, Client, T0, default);

        Assert.Equal(("Asset Master", "Asset", "Asset360", 60, (DateTime?)null), (job.Entity, job.RecordType, job.TargetModule, job.IntervalMinutes, job.NextRunAt));
        Assert.Equal(["the field mapping", "the key field", "the API each record is sent to"], SyncJobSetup.Missing(job));
        job = await engine.Jobs.CreateAsync(job);
        var refused = await Assert.ThrowsAsync<PlatformException>(() => engine.Sync.RunNowAsync(job.Id, Client, "ada", default));
        Assert.Equal(409, refused.StatusCode);
        Assert.Equal(0, await engine.Sync.RunDueAsync(5, default));

        await engine.EndpointAsync(system, "SAP-ASSET-PUT", IntegrationMethods.Put, "/assets/{ANLN1}", maxRetries: 0);
        await SyncJobEndpoints.ApplyAsync(job, SyncJobEndpoints.RequestFrom(job) with
        {
            EndpointCode = "SAP-ASSET-PUT", KeyField = "ANLN1",
            Fields = [new() { Source = "assetCode", Target = "ANLN1", Required = true }, new() { Source = "assetName", Target = "TXT50" }]
        }, engine.Jobs, engine.Systems, engine.Endpoints, Client, T0.AddMinutes(1), default);
        Assert.Equal((true, T0.AddMinutes(1)), (SyncJobSetup.Ready(job), job.NextRunAt));   // ready now: scheduled from now
        await engine.Jobs.UpdateAsync(job.Id, job);

        await engine.Sync.StageAsync(job, [JsonNode.Parse("""{"assetCode":"PMP-1","assetName":"Pump"}""")], default);
        engine.Fake.Answer = _ => Json(200, new JsonObject());
        Assert.Equal(1, (await engine.Sync.RunNowAsync(job.Id, Client, "ada", default)).Sent);
        Assert.Equal("""{"ANLN1":"PMP-1","TXT50":"Pump"}""", engine.Fake.To("/assets/PMP-1").Single().Body);
    }

    private static JsonObject Employees(params (string Id, string Name, string Dept)[] people) => new()
    {
        ["items"] = new JsonArray(people.Select(p => (JsonNode)new JsonObject { ["EMPID"] = p.Id, ["NAME"] = p.Name, ["DEPT"] = p.Dept }).ToArray())
    };

    [Fact]
    public async Task Bi_directional_sync_filters_settles_conflicts_by_the_rule_and_sends_asset360_changes()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.EndpointAsync(system, "HR-LIST", IntegrationMethods.Get, "/employees", itemsPath: "items");
        await engine.EndpointAsync(system, "HR-PUT", IntegrationMethods.Put, "/employees/{EMPID}", maxRetries: 0);
        var job = new SyncJob { Code = "EMP", Status = SyncJobStatus.Active, ClientId = Client };
        await SyncJobEndpoints.ApplyAsync(job, Job("Employee Master Sync", system.Id, IntegrationDirections.BiDirectional, "HR-LIST", "employeeCode",
        [
            new() { Source = "EMPID", Target = "employeeCode", Transform = IntegrationTransforms.Trim, Required = true },
            new() { Source = "NAME", Target = "fullName" }, new() { Source = "DEPT", Target = "department" }
        ]) with
        {
            OutboundEndpointCode = "HR-PUT", RecordType = "Employee", ConflictRule = "Source of Truth – SAP",
            Filters = [new() { Field = "department", Operator = SyncFilterOperators.IsNot, Value = "Contractors" }]
        }, engine.Jobs, engine.Systems, engine.Endpoints, Client, T0, default);
        Assert.Equal(("Employee Master", "People360", SyncConflictRules.SourceSystem), (job.Entity, job.TargetModule, job.ConflictRule));
        job = await engine.Jobs.CreateAsync(job);

        var people = Employees(("E1", "Ann", "Ops"), ("E2", "Bob", "Contractors"));
        engine.Fake.Answer = r => r.Method == "GET" ? Json(200, people) : Json(200, new JsonObject());
        var first = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((SyncRunStatus.Succeeded, 2, 1, 1, 0), (first.Status, first.Read, first.Created, first.Skipped, first.Sent));

        JsonNode Ann(string name) => JsonNode.Parse($$"""{"employeeCode":"E1","fullName":"{{name}}","department":"Ops"}""")!;
        Assert.Equal(1, (await engine.Sync.StageAsync(job, [Ann("Ann")], default)).Unchanged);   // as the HR system gave it: nothing to send
        Assert.Equal(1, (await engine.Sync.StageAsync(job, [Ann("Ann Lee")], default)).Updated);

        // Changed in both, the HR system wins: its value replaces the Asset360 change, which is not sent.
        people = Employees(("E1", "Ann Smith", "Ops"));
        var second = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((1, 1, 0), (second.Conflicts, second.Updated, second.Sent));
        var record = (await engine.Records.GetAsync(job.Id, "E1"))!;
        Assert.Equal(("Ann Smith", (string?)null), (IntegrationJson.FromBson(record.Data)["fullName"]!.GetValue<string>(), record.OutboundStatus));
        Assert.Empty(engine.Fake.Requests.Where(r => r.Method == "PUT"));

        // Asset360 wins: the Asset360 value stays and goes out with the HR system's field names.
        job.ConflictRule = SyncConflictRules.Asset360;
        await engine.Jobs.UpdateAsync(job.Id, job);
        await engine.Sync.StageAsync(job, [Ann("Ann Lee")], default);
        people = Employees(("E1", "Ann Smith-Jones", "Ops"));
        var third = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((1, 1), (third.Conflicts, third.Sent));
        Assert.Equal("""{"EMPID":"E1","NAME":"Ann Lee","DEPT":"Ops"}""", engine.Fake.To("/employees/E1").Single(r => r.Method == "PUT").Body);
        record = (await engine.Records.GetAsync(job.Id, "E1"))!;
        Assert.Equal(("Ann Lee", SyncOutboundStatus.Sent), (IntegrationJson.FromBson(record.Data)["fullName"]!.GetValue<string>(), record.OutboundStatus));
    }

    [Fact]
    public async Task Failed_runs_are_retried_by_the_policy_then_wait_for_the_schedule()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(system, interval: 60);
        job.RetryAttempts = 2;
        job.RetryDelaysMinutes = [5, 15];
        await engine.Jobs.UpdateAsync(job.Id, job);
        engine.Fake.Answer = _ => Json(503, new JsonObject());

        async Task<(int, DateTime?)> RunAt(DateTime at)
        {
            engine.Clock.Now = at;
            Assert.Equal(1, await engine.Sync.RunDueAsync(5, default));
            var saved = (await engine.Jobs.GetByIdAsync(job.Id))!;
            return (saved.FailedRunsInARow, saved.NextRunAt);
        }

        Assert.Equal((1, T0.AddMinutes(5)), await RunAt(T0));
        Assert.Equal((2, T0.AddMinutes(20)), await RunAt(T0.AddMinutes(5)));
        Assert.Equal(1, (await engine.Runs.RecentAsync(Client, [job.Id], 1))[0].Retry);
        Assert.Equal((3, T0.AddMinutes(80)), await RunAt(T0.AddMinutes(20)));   // retries used up: back to hourly
        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme", "2026-11-01")));
        Assert.Equal((0, T0.AddMinutes(140)), await RunAt(T0.AddMinutes(80)));
    }

    [Fact]
    public async Task The_sync_job_form_takes_its_labels()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.EndpointAsync(system, "SAP-VENDORS", IntegrationMethods.Get, "/vendors", itemsPath: "data.items");
        var job = new SyncJob { Code = "VEND", Status = SyncJobStatus.Active, ClientId = Client };
        await SyncJobEndpoints.ApplyAsync(job, Job("Vendor Sync", system.Code, IntegrationDirections.Inbound, "SAP-VENDORS", "vendorCode",
            [new() { Source = "LIFNR", Target = "vendorCode", Required = true }]) with
        {
            RecordType = "Vendor", Schedule = "Daily (01:00)", ScheduleTimeZone = "Asia/Kolkata", DataScope = "All Records",
            RetryPolicy = "3 Retries (5 min, 15 min, 30 min)", Enabled = true
        }, engine.Jobs, engine.Systems, engine.Endpoints, Client, T0, default);
        Assert.Equal((SyncModes.Full, 3, "01:00", (int?)null, new DateTime(2026, 12, 1, 19, 30, 0, DateTimeKind.Utc)),
            (job.Mode, job.RetryAttempts, job.DailyAt, job.IntervalMinutes, job.NextRunAt));

        var row = SyncScreenEndpoints.Row(job, system, T0);
        Assert.Equal(("Daily (01:00)", "Never Run", "Active", "Source of Truth – SAP S/4HANA", "3 Retries (5 min, 15 min, 30 min)", "Asset360"),
            (row.Schedule, row.LastRunStatus, row.Status, row.ConflictRule, row.RetryPolicy, row.TargetModule));

        var invalid = await Assert.ThrowsAsync<IntegrationValidationException>(() => SyncJobEndpoints.ApplyAsync(new SyncJob { ClientId = Client },
            Job("Bad", system.Id, IntegrationDirections.Inbound) with { RecordType = "Vendor", Schedule = "Fortnightly", RetryPolicy = "sometimes", DataScope = "Some" },
            engine.Jobs, engine.Systems, engine.Endpoints, Client, T0, default));
        Assert.Equal(["DataScope", "RetryPolicy", "Schedule"], invalid.Errors.Keys.Order());
    }

    [Fact]
    public async Task Third_party_systems_can_wait_for_an_address_and_show_failures()
    {
        var engine = await CreateAsync(mongo);
        var vms = new IntegrationSystem { Status = IntegrationSystemStatus.InProgress, ClientId = Client };
        await IntegrationSystemEndpoints.ApplyAsync(vms, new SaveIntegrationSystemRequest("gen", "Genetec Security Center", null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, IntegrationSystemStatus.InProgress, "Video Management (VMS)", "REST API", "Inbound", "Cameras, Events, Alarms"),
            engine.Systems, engine.Secrets, engine.Settings, Client, default);
        Assert.Equal(("GEN", IntegrationCategories.Security, (string?)null, IntegrationSystemStatus.InProgress, "Inbound"), (vms.Code, vms.Category, vms.BaseUrl, vms.Status, vms.Direction));
        vms = await engine.Systems.CreateAsync(vms);
        Assert.Equal(IntegrationSystemStatus.InProgress, IntegrationActivity.StatusOf(vms, SystemActivity.None).Status);

        var cameras = await engine.EndpointAsync(vms, "GEN-CAMERAS", IntegrationMethods.Get, "/cameras");
        var refused = await engine.Http.CallAsync(vms, cameras, null, null, null, new IntegrationCall(IntegrationTriggers.Manual, "test", Client), default);
        Assert.Equal((false, "System GEN has no address yet"), (refused.Success, refused.Error));
        Assert.Empty(engine.Fake.Requests);

        var sap = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(sap);
        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme", "2026-11-01"), ("V2", "Bolt", "2026-11-02")));
        await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        var snapshot = await engine.Activity.LoadAsync(Client, T0.AddDays(-30), default);
        Assert.Equal((T0, 2L, 1L), (snapshot.BySystem[sap.Id].LastSyncAt, snapshot.BySystem[sap.Id].Records, snapshot.BySystem[sap.Id].SucceededRuns));
        Assert.Equal(IntegrationSystemStatus.Active, IntegrationActivity.StatusOf(sap, snapshot.BySystem[sap.Id]).Status);

        sap.DownSince = T0;
        sap.LastCheckMessage = "503";
        Assert.Equal(IntegrationSystemStatus.Failed, IntegrationActivity.StatusOf(sap, snapshot.BySystem[sap.Id]).Status);
    }

    [Fact]
    public async Task Catalogue_apis_are_checked_and_usage_adds_up()
    {
        var engine = await CreateAsync(mongo);
        var api = new ApiCatalogueEntry { Status = ApiCatalogueStatus.Active, ClientId = Client };
        var save = new SaveCatalogueApiRequest(null, "Get Asset Details", "Retrieve detailed information of a specific asset.", "Asset360 – Asset Management", "get",
            "/api/v1/assets/{id}", "OAuth2 (Client Credentials / Authorization Code)", null, 1000, "v1.0", "json", null, SampleValues: new() { ["id"] = "AS-10045" },
            SampleResponse: """{"assetCode":"AS-10045"}""");
        await ApiCatalogueEndpoints.ApplyAsync(api, save, engine.Catalogue, Client, T0, default);
        Assert.Equal(("GET", ApiCatalogueAuth.OAuth2, "Client Credentials / Authorization Code", ApiDataFormats.Json), (api.Method, api.Auth, api.AuthDetail, api.DataFormat));
        api.Code = "CAT-001";
        api = await engine.Catalogue.CreateAsync(api);

        var twin = await Assert.ThrowsAsync<IntegrationValidationException>(() =>
            ApiCatalogueEndpoints.ApplyAsync(new ApiCatalogueEntry { ClientId = Client }, save, engine.Catalogue, Client, T0, default));
        Assert.Contains("already GET /api/v1/assets/{id} (v1.0)", twin.Errors["Path"][0]);
        var bad = await Assert.ThrowsAsync<IntegrationValidationException>(() => ApiCatalogueEndpoints.ApplyAsync(new ApiCatalogueEntry { ClientId = Client },
            save with { Path = "/api/v1/assets/{id} x", SampleValues = new() { ["assetId"] = "1" }, SampleResponse = "{not json", RateLimitPerMinute = 0 },
            engine.Catalogue, Client, T0, default));
        Assert.Equal(["Path", "RateLimitPerMinute", "SampleResponse", "SampleValues"], bad.Errors.Keys.Order());

        await ApiCatalogueEndpoints.ApplyAsync(api, save with { Status = "Deprecated", ReplacedBy = "Get Asset Details v2" }, engine.Catalogue, Client, T0.AddDays(1), default);
        Assert.Equal((T0.AddDays(1), "Get Asset Details v2"), (api.DeprecatedAt, api.ReplacedBy));

        await engine.Usage.AddAsync(Client, api.Id, api.Code, T0.Date, "CON-001", 100, 2, 24_500);
        await engine.Usage.AddAsync(Client, api.Id, api.Code, T0.Date, "CON-001", 50, 0, 5_000);
        await engine.Usage.AddAsync(Client, api.Id, api.Code, T0.Date.AddDays(-1), "", 10, 1, 1_000);
        var totals = await engine.Usage.TotalsAsync(Client, T0.Date.AddDays(-30), T0.Date.AddDays(1));
        Assert.Equal((160L, 3L, 190L, 98.12), (totals.Calls, totals.Failures, totals.AverageMs!.Value, totals.SuccessRate!.Value));
        Assert.Equal([10L, 150L], (await engine.Usage.DailyAsync(Client, T0.Date.AddDays(-30), T0.Date.AddDays(1))).Select(p => p.Calls));
        Assert.Equal(1, await engine.Usage.ConsumersAsync(Client, T0.Date.AddDays(-30), T0.Date.AddDays(1)));

        await engine.Consumers.CreateAsync(new ApiConsumer { Code = "CON-001", Name = "Partner portal", Status = ApiConsumerStatus.Active, ClientId = Client });
        await engine.Consumers.CreateAsync(new ApiConsumer { Code = "CON-002", Name = "Vendor app", Status = ApiConsumerStatus.Active, ClientId = Client, ApiCodes = ["CAT-777"] });
        Assert.Equal((1L, 0L, 2L), (await engine.Consumers.CountForApiAsync(Client, "CAT-001"), await engine.Consumers.CountNamingApiAsync(Client, "CAT-001"),
            await engine.Consumers.CountActiveAsync(Client)));
    }
}
