using System.Text.Json.Nodes;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.IntegrationEngine.FakeSystem;
using static A360.SharedPlatform.Tests.IntegrationEngine.IntegrationEngineHarness;

namespace A360.SharedPlatform.Tests.IntegrationEngine;

/// <summary>What the screens added to the rules: value maps, formulas, more schedules, filters in words, waits between tries.</summary>
public sealed class IntegrationSectionRuleTests
{
    private static IntegrationFieldMapping F(string? s, string t, string x, string? v = null, bool required = false) => new() { Source = s, Target = t, Transform = x, Value = v, Required = required };

    [Fact]
    public void Value_maps_code_maps_and_formulas_change_values()
    {
        var source = JsonNode.Parse("""{"st":"in service","code":"A","first":"Ann","last":"Lee","qty":"3","price":"2.50","zero":0}""");
        var good = IntegrationMapper.Map(source,
        [
            F("st", "status", IntegrationTransforms.ValueMap, "In Service=ACTIVE; Retired=INACTIVE"), F("code", "kept", IntegrationTransforms.ValueMap, "B=Beta"),
            F("code", "code", IntegrationTransforms.CodeMap, "A=1; B=2"), F("code", "other", IntegrationTransforms.CodeMap, "B=2; *=9"),
            F(null, "name", IntegrationTransforms.Formula, "{first} {last}"), F("qty", "total", IntegrationTransforms.Formula, "=({value} + 1) * {price} - -2"),
            F(null, "none", IntegrationTransforms.Formula, "{nobody}")
        ]);
        Assert.Empty(good.Errors);
        Assert.Equal("""{"status":"ACTIVE","kept":"A","code":"1","other":"9","name":"Ann Lee","total":12.00}""", good.Output.ToJsonString());

        var bad = IntegrationMapper.Map(source, [F("code", "c", IntegrationTransforms.CodeMap, "B=2"), F(null, "d", IntegrationTransforms.Formula, "={qty} / {zero}"), F("code", "l", IntegrationTransforms.Lookup, "JOB.name")]);
        Assert.Equal(["c: \"A\" isn't in the code map", "d: the formula divides by zero", "l: Lookups work in sync jobs only"], bad.Errors);
    }

    [Fact]
    public void Maps_formulas_and_lookups_are_checked_when_saved()
    {
        var errors = new IntegrationErrors();
        IntegrationMapper.Check([F("a", "a", IntegrationTransforms.ValueMap, "x; y=1"), F(null, "b", IntegrationTransforms.Formula, "={a} +"), F(null, "c", IntegrationTransforms.Formula, "no field"),
            F("d", "d", IntegrationTransforms.Lookup, "VENDORS"), F("e", "e", IntegrationTransforms.Lookup, "VENDORS.name")], errors, "Fields", lookups: true);
        Assert.Equal(4, errors["Fields"].Length);
        var postings = new IntegrationErrors();
        IntegrationMapper.Check([F("e", "e", IntegrationTransforms.Lookup, "VENDORS.name")], postings, "Fields");
        Assert.Single(postings["Fields"]);

        // Sent back out, a value map reads backwards; formulas stay behind.
        var job = new SyncJob
        {
            Direction = IntegrationDirections.BiDirectional, KeyField = "id",
            Fields = [F("ID", "id", IntegrationTransforms.None), F("ST", "status", IntegrationTransforms.ValueMap, "A=Active; I=Inactive; *=Other"), F(null, "label", IntegrationTransforms.Formula, "{ID}!")]
        };
        Assert.Equal([("ID", (string?)null), ("ST", "Active=A; Inactive=I")], SyncJobSetup.SendFields(job).Select(f => (f.Target, f.Value)));
    }

    [Fact]
    public void Real_time_weekly_and_monthly_schedules()
    {
        SyncJob Of(string label)
        {
            var p = SyncSchedule.Parse(label)!;
            return new SyncJob { IntervalMinutes = p.IntervalMinutes, DailyAt = p.DailyAt, WeeklyOn = p.WeeklyOn, MonthlyOn = p.MonthlyOn, RealTime = p.RealTime };
        }

        Assert.All(SyncSchedule.Presets, p => Assert.Equal(p, SyncSchedule.Label(Of(p))));
        Assert.Equal("Monthly (day 1 03:00)", SyncSchedule.Label(Of("Monthly")));
        Assert.All(["Weekly on Mondays", "Weekly (Sun 25:00)", "Monthly (day 32 01:00)", "Fortnightly"], l => Assert.Null(SyncSchedule.Parse(l)));
        Assert.Equal(T0.AddMinutes(1), SyncSchedule.Next(Of("Real-time"), T0));
        // 1 December 2026 is a Tuesday.
        Assert.Equal(new DateTime(2026, 12, 6, 2, 0, 0, DateTimeKind.Utc), SyncSchedule.Next(Of("Weekly (Sun 02:00)"), T0));
        Assert.Equal(new DateTime(2026, 12, 8, 7, 0, 0, DateTimeKind.Utc), SyncSchedule.Next(Of("Weekly (Tue 07:00)"), T0));
        Assert.Equal(new DateTime(2027, 1, 1, 3, 0, 0, DateTimeKind.Utc), SyncSchedule.Next(Of("Monthly"), T0));
        Assert.Equal(new DateTime(2027, 2, 28, 1, 0, 0, DateTimeKind.Utc), SyncSchedule.Next(Of("Monthly (day 31 01:00)"), new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(["Real-time", "Scheduled", "Event-based"], new[] { "Real-time", "Hourly", "Manual" }.Select(l => SyncSchedule.Trigger(Of(l))));
    }

    [Fact]
    public void Filters_are_written_in_words()
    {
        var data = IntegrationDataObjects.Find("Employee");
        var errors = new IntegrationErrors();
        var filters = SyncFilters.Parse("Department ≠ Contractors and status in (Active, On Leave) AND Email is set", data, errors, "Filters");
        Assert.Empty(errors);
        Assert.Equal([("department", SyncFilterOperators.IsNot, "Contractors"), ("status", SyncFilterOperators.In, "Active, On Leave"), ("email", SyncFilterOperators.Exists, (string?)null)],
            filters.Select(f => (f.Field, f.Operator, f.Value)));
        Assert.Equal("Department ≠ Contractors and Status in (Active, On Leave) and Email is set", SyncFilters.Readable(filters, data));
        Assert.Equal(filters.Select(f => (f.Field, f.Operator, f.Value)), SyncFilters.Parse(SyncFilters.Readable(filters, data), data, errors, "Filters").Select(f => (f.Field, f.Operator, f.Value)));
        Assert.Empty(SyncFilters.Parse("None", data, errors, "Filters"));
        SyncFilters.Parse("whatever", data, errors, "Filters");
        Assert.Single(errors["Filters"]);
    }

    [Fact]
    public void Tries_wait_as_the_settings_say_and_settings_are_checked()
    {
        double[] Waits(string backoff) => [.. new[] { 1, 2, 3, 9 }.Select(n => IntegrationHttp.RetryWait(backoff, 500, n).TotalMilliseconds)];
        Assert.Equal([500, 500, 500, 500], Waits(IntegrationBackoffs.Fixed));
        Assert.Equal([500, 1000, 1500, 4500], Waits(IntegrationBackoffs.Linear));
        Assert.Equal([500, 1000, 2000, 30_000], Waits(IntegrationBackoffs.Exponential));

        var bad = Assert.Throws<IntegrationValidationException>(() => IntegrationSectionEndpoints.Apply(new IntegrationOptions(),
            new SaveIntegrationOptionsRequest("Moon", 0, 11, "Never", 0, "nobody", null, null, null)));
        Assert.Equal(["AlertEmail", "Backoff", "Environment", "RateLimit", "Retries", "TimeoutSec"], bad.Errors.Keys.Order());
        var options = new IntegrationOptions { AlertEmail = "ops@example.com" };
        IntegrationSectionEndpoints.Apply(options, new SaveIntegrationOptionsRequest("staging", 45, null, null, null, "", false, null, null));
        Assert.Equal(("Staging", 45, 3, (string?)null, false, true), (options.Environment, options.TimeoutSeconds, options.Retries, options.AlertEmail, options.AuditLogging, options.DeadLetter));
    }

    [Fact]
    public void Monitoring_lists_every_day()
    {
        var today = T0.Date;
        var view = SyncScreenEndpoints.Monitoring([new SyncRunDay(today.AddDays(-1), 4, 3, 1, 0, 2, 200, 10, 30), new SyncRunDay(today, 1, 1, 0, 0, 0, 0, 0, 10)], today, 7);
        Assert.Equal((5L, 200L, 190L, 10L, 95d, 5d, 2L, 8d), (view.Runs, view.Records, view.Successful, view.Failed, view.SuccessfulPercent, view.FailedPercent, view.Retries, view.AverageSeconds));
        Assert.Equal(7, view.Points.Count);
        Assert.Equal((95d, 100d, (double?)null), (view.Points[5].SuccessRate, view.Points[6].SuccessRate, view.Points[0].SuccessRate));
    }

    [Fact]
    public void Alert_emails_say_when_it_is_not_production()
    {
        var alert = new IntegrationAlert("e1", "t", "High", "SAP is unreachable", "No answer", "SAP", "/x", [], Client, null, T0);
        var (live, test) = (IntegrationNotificationEngineHandler.EmailOf(alert, "ops@example.com", "Production"), IntegrationNotificationEngineHandler.EmailOf(alert, "ops@example.com", "Staging"));
        Assert.Equal((null, "[Staging] "), (live.Prefix, test.Prefix));
        Assert.Equal(("e1:alert-email", "ops@example.com"), (live.Key, live.Addresses.Single()));
    }
}

[Collection(MongoCollection.Name)]
public sealed class IntegrationSectionsTests(MongoFixture mongo)
{
    private static JsonObject People(string id, string name, string changed) => new() { ["items"] = new JsonArray(new JsonObject { ["EMPID"] = id, ["NAME"] = name, ["CHG"] = changed }) };

    private static JsonNode Ann(string name) => JsonNode.Parse($$"""{"employeeCode":"E1","fullName":"{{name}}"}""")!;

    private static async Task<(IntegrationEngineHarness Engine, SyncJob Job)> TwoWayAsync(MongoFixture mongo, string rule)
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.EndpointAsync(system, "HR-LIST", IntegrationMethods.Get, "/employees", itemsPath: "items");
        await engine.EndpointAsync(system, "HR-PUT", IntegrationMethods.Put, "/employees/{EMPID}", maxRetries: 0);
        var job = new SyncJob { Code = "EMP", Status = SyncJobStatus.Active, ClientId = Client };
        await SyncJobEndpoints.ApplyAsync(job, new SaveSyncJobRequest(null, "Employees", null, system.Id, IntegrationDirections.BiDirectional, null, "HR-LIST", "employeeCode",
            [
                new() { Source = "EMPID", Target = "employeeCode", Required = true }, new() { Source = "NAME", Target = "fullName" }, new() { Source = "CHG", Target = "changedOn" }
            ], null, rule == "Latest Update Wins" ? "changedOn" : null, null, null, null, null, null, null, "HR-PUT", RecordType: "Employee", ConflictRule: rule),
            engine.Jobs, engine.Systems, engine.Endpoints, Client, T0, default);
        return (engine, await engine.Jobs.CreateAsync(job));
    }

    private static async Task<(string Name, string? Status)> E1Async(IntegrationEngineHarness engine, SyncJob job)
    {
        var record = (await engine.Records.GetAsync(job.Id, "E1"))!;
        return (IntegrationJson.FromBson(record.Data)["fullName"]!.GetValue<string>(), record.OutboundStatus);
    }

    [Fact]
    public async Task The_latest_update_wins()
    {
        var (engine, job) = await TwoWayAsync(mongo, "Latest Update Wins");
        Assert.Equal((SyncConflictRules.LatestUpdate, "changedOn"), (job.ConflictRule, job.WatermarkField));
        var people = People("E1", "Ann", "2026-11-01T00:00:00Z");
        engine.Fake.Answer = r => r.Method == "GET" ? Json(200, people) : Json(200, new JsonObject());
        await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);

        engine.Clock.Now = T0.AddHours(1);
        await engine.Sync.StageAsync(job, [Ann("Ann Lee")], default);
        people = People("E1", "Ann Old", "2026-12-01T08:30:00Z");   // changed there before our change at 09:00
        var ours = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((1, 1), (ours.Conflicts, ours.Sent));
        Assert.Equal(("Ann Lee", SyncOutboundStatus.Sent), await E1Async(engine, job));

        await engine.Sync.StageAsync(job, [Ann("Ann Again")], default);
        people = People("E1", "Ann New", "2026-12-01T09:30:00Z");
        var theirs = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((1, 0), (theirs.Conflicts, theirs.Sent));
        Assert.Equal(("Ann New", (string?)null), await E1Async(engine, job));
    }

    [Fact]
    public async Task Conflicts_wait_for_a_person_who_keeps_either_side()
    {
        var (engine, job) = await TwoWayAsync(mongo, "Manual Review");
        var people = People("E1", "Ann", "1");
        engine.Fake.Answer = r => r.Method == "GET" ? Json(200, people) : Json(200, new JsonObject());
        await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        await engine.Sync.StageAsync(job, [Ann("Ann Lee")], default);
        people = People("E1", "Ann Smith", "2");

        var run = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((1, 0), (run.Conflicts, run.Sent));
        Assert.Equal(("Ann Lee", SyncOutboundStatus.Conflict), await E1Async(engine, job));
        Assert.Equal(0, (await engine.Sync.RunNowAsync(job.Id, Client, "ada", default)).Conflicts);   // the same one isn't counted again
        await engine.Sync.StageAsync(job, [Ann("Ann Lee-Smith")], default);
        Assert.Equal(SyncOutboundStatus.Conflict, (await E1Async(engine, job)).Status);

        var held = Assert.Single((await engine.Records.ConflictsAsync([job.Id], 10)).Items);
        await engine.Sync.ResolveAsync(job, held.Id, keepAsset360: true, default);
        Assert.Equal(1, (await engine.Sync.RunNowAsync(job.Id, Client, "ada", default)).Sent);   // the outside version was turned down: it doesn't come back
        Assert.Contains("Ann Lee-Smith", engine.Fake.To("/employees/E1").Single(r => r.Method == "PUT").Body);

        await engine.Sync.StageAsync(job, [Ann("Ann X")], default);
        people = People("E1", "Ann Y", "3");
        await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        await engine.Sync.ResolveAsync(job, held.Id, keepAsset360: false, default);
        Assert.Equal(("Ann Y", (string?)null), await E1Async(engine, job));
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() => engine.Sync.ResolveAsync(job, held.Id, false, default))).StatusCode);
    }

    [Fact]
    public async Task Lookups_read_another_jobs_records()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var vendors = await engine.VendorJobAsync(system);
        await engine.Sync.IngestAsync(vendors, [JsonNode.Parse("""{"LIFNR":"V1","NAME1":"Acme"}""")], IntegrationTriggers.Inbound, "test", default);
        var orders = await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "ORDERS", Name = "Orders", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Inbound, Entity = "Orders", KeyField = "no",
            Status = SyncJobStatus.Active, ClientId = Client,
            Fields = [new() { Source = "NO", Target = "no" }, new() { Source = "VENDOR", Target = "vendorName", Transform = IntegrationTransforms.Lookup, Value = "VENDORS.name" }]
        });
        var run = await engine.Sync.IngestAsync(orders, [JsonNode.Parse("""{"NO":"1","VENDOR":"V1"}"""), JsonNode.Parse("""{"NO":"2","VENDOR":"V9"}""")], IntegrationTriggers.Inbound, "test", default);
        Assert.Equal((1, 1), (run.Created, run.Failed));
        Assert.Contains("nothing found for \"V9\"", run.Errors[0].Message);
        Assert.Equal("Acme", IntegrationJson.FromBson((await engine.Records.GetAsync(orders.Id, "1"))!.Data)["vendorName"]!.GetValue<string>());
    }

    [Fact]
    public async Task Calls_given_as_paths_become_the_systems_apis_and_are_used_again()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.EndpointAsync(system, "KNOWN", IntegrationMethods.Put, "/assets/{ANLN1}");
        var job = await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "ASSETS", Name = "Assets", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.BiDirectional, Entity = "Asset Master", Status = SyncJobStatus.Active,
            ClientId = Client
        });
        var (read, send) = await SyncScreenEndpoints.CallsAsync(job, new SaveSyncCallsRequest(null, "assets", "d.results", "PUT", "/assets/{ANLN1}"), engine.Systems, engine.Endpoints, "ada", T0, default);
        Assert.Equal(("ASSETS-READ", "GET", "/assets", "d.results", (int?)null), (read!.Code, read.Method, read.Path, read.ItemsPath, read.MaxRetries));
        Assert.Equal("KNOWN", send!.Code);
        var again = await SyncScreenEndpoints.CallsAsync(job, new SaveSyncCallsRequest("GET", "/assets", "data", null, null), engine.Systems, engine.Endpoints, "ada", T0, default);
        Assert.Equal((read.Id, "data", null), (again.Read!.Id, again.Read.ItemsPath, again.Send));
        var bad = await Assert.ThrowsAsync<IntegrationValidationException>(() =>
            SyncScreenEndpoints.CallsAsync(job, new SaveSyncCallsRequest("GET", "https://x.test/a", null, null, null), engine.Systems, engine.Endpoints, "ada", T0, default));
        Assert.Equal(["ReadPath"], bad.Errors.Keys);
    }

    [Fact]
    public async Task Mapping_key_calls_and_change_time_are_saved_together()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "PEOPLE", Name = "People", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Inbound, Entity = "Employee Master", RecordType = "Employee",
            Mode = SyncModes.Incremental, Status = SyncJobStatus.Active, ClientId = Client
        });
        var caller = new PlatformCaller(new PlatformActor("ada", ["ada"], [], true, false), null, Client, null);
        List<SyncMappingRow> rows = [new("employeeCode", "EMPID", "None", null, true), new("changedAt", "UPD", "None", null, false)];
        Task Save(SaveSyncMappingRequest request) =>
            SyncScreenEndpoints.SaveRowsAsync(job, request.Rows!, request.KeyField, engine.Jobs, engine.Systems, engine.Endpoints, caller, new IssueExceptionEngine.NullEventLogger(), default, request);

        var calls = new SaveSyncCallsRequest("GET", "/employees", "data.items", "POST", "");
        await Assert.ThrowsAsync<IntegrationValidationException>(() => Save(new SaveSyncMappingRequest(rows, "employeeCode", calls)));   // changed records only, but no change time
        Assert.Empty((await engine.Jobs.GetByIdAsync(job.Id))!.Fields);

        job = (await engine.Jobs.GetByIdAsync(job.Id))!;
        await Save(new SaveSyncMappingRequest(rows, "employeeCode", calls, "changedAt", "since"));
        var saved = (await engine.Jobs.GetByIdAsync(job.Id))!;
        Assert.Equal(("employeeCode", "PEOPLE-READ", null, "changedAt", "since"), (saved.KeyField, saved.EndpointCode, saved.OutboundEndpointCode, saved.WatermarkField, saved.WatermarkParam));
        Assert.True(SyncJobSetup.Runnable(saved));

        // Rows alone leave the calls as they are.
        await Save(new SaveSyncMappingRequest(rows, "employeeCode"));
        Assert.Equal("PEOPLE-READ", (await engine.Jobs.GetByIdAsync(job.Id))!.EndpointCode);
    }

    [Fact]
    public async Task Sync_now_runs_what_is_ready_and_says_what_is_not()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        Assert.Contains("no sync jobs", (await Assert.ThrowsAsync<PlatformException>(() => engine.Sync.RunForSystemAsync(system.Id, "SAP", Client, "ada", default))).Message);
        await engine.VendorJobAsync(system);
        await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "NEW", Name = "Assets", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Outbound, Entity = "Asset", Status = SyncJobStatus.Active, ClientId = Client
        });
        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme", "2026-11-01")));
        var done = await engine.Sync.RunForSystemAsync(system.Id, "SAP", Client, "ada", default);
        Assert.Equal(1, Assert.Single(done.Runs).Created);
        Assert.StartsWith("Assets needs the field mapping", Assert.Single(done.NotRun));
    }

    [Fact]
    public async Task Engine_settings_decide_tries_logging_and_what_happens_to_failures()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var endpoint = await engine.EndpointAsync(system, "GET-X", IntegrationMethods.Get, "/x");
        endpoint.MaxRetries = null;
        await engine.Endpoints.UpdateAsync(endpoint.Id, endpoint);
        await engine.Options.CreateAsync(new IntegrationOptions { ClientId = Client, Retries = 1, AuditLogging = false, PayloadLogging = false, DeadLetter = false });
        engine.Fake.Answer = _ => Json(503, new JsonObject { ["why"] = "busy" });
        IntegrationCall Call(string reference) => new(IntegrationTriggers.Manual, Reference: reference, ClientId: Client);
        await engine.Http.CallAsync(system, endpoint, null, null, null, Call("bad"), default);
        var calls = await engine.CallsAsync("bad");
        Assert.Equal(2, calls.Count);   // one try and one retry
        Assert.All(calls, c => Assert.Null(c.ResponseExcerpt));
        engine.Fake.Answer = _ => Json(200, new JsonObject());
        await engine.Http.CallAsync(system, endpoint, null, null, null, Call("good"), default);
        Assert.Empty(await engine.CallsAsync("good"));

        // No dead letter queue: a refused record is tried again by every run.
        await engine.EndpointAsync(system, "PUT-X", IntegrationMethods.Put, "/x/{id}", maxRetries: 0);
        var job = await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "OUT", Name = "Out", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Outbound, Entity = "X", KeyField = "id", EndpointCode = "PUT-X",
            Status = SyncJobStatus.Active, ClientId = Client, Fields = [new() { Source = "id", Target = "id" }]
        });
        await engine.Sync.StageAsync(job, [JsonNode.Parse("""{"id":"1"}""")], default);
        engine.Fake.Answer = _ => Json(400, new JsonObject());
        Assert.Equal(1, (await engine.Sync.RunNowAsync(job.Id, Client, "ada", default)).Failed);
        Assert.Equal(SyncOutboundStatus.Pending, (await engine.Records.GetAsync(job.Id, "1"))!.OutboundStatus);
    }

    [Fact]
    public async Task The_broker_shows_and_works_the_real_queues()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.ConnectorAsync(system, maxAttempts: 1);
        engine.Fake.Answer = _ => Json(400, new JsonObject());
        await engine.SubmitAsync(postNow: true);
        await engine.EndpointAsync(system, "PUT-X", IntegrationMethods.Put, "/x/{id}", maxRetries: 0);
        var job = await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "OUT", Name = "Out", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Outbound, Entity = "X", KeyField = "id", EndpointCode = "PUT-X",
            Status = SyncJobStatus.Active, ClientId = Client, Fields = [new() { Source = "id", Target = "id" }]
        });
        Assert.Equal((2, 0), (await engine.Broker.PublishAsync($"sync:{job.Id}", JsonNode.Parse("""[{"id":"1"},{"id":"2"}]"""), Client, null, "ada", default)) is var p ? (p.Done, p.Failed) : default);
        await engine.Broker.PublishAsync(IntegrationBroker.Alerts, JsonValue.Create("hello"), Client, null, "ada", default);
        await engine.Broker.PublishAsync(IntegrationBroker.Alerts, JsonValue.Create("other client"), "globex", null, "bob", default);

        var channels = (await engine.Broker.ChannelsAsync(Client, default)).ToDictionary(c => c.Name);
        Assert.Equal(["erp.postings.sap-prod", "integration.alerts", "sync.outbound.out"], channels.Keys.Order());
        Assert.Equal(2, channels["integration.alerts"].Waiting);   // the failed posting's alert and the test
        Assert.Equal((0L, 1L, false), (channels["erp.postings.sap-prod"].Waiting, channels["erp.postings.sap-prod"].Failed, channels["erp.postings.sap-prod"].CanPublish));
        Assert.Equal((2L, 1), (channels["sync.outbound.out"].Waiting, channels["sync.outbound.out"].Consumers));

        engine.Fake.Answer = _ => Json(200, JsonNode.Parse("""{"d":{"AssetNumber":"100"}}""")!);
        var erp = channels["erp.postings.sap-prod"].Id;
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() => engine.Broker.PublishAsync(erp, new JsonObject(), Client, null, "ada", default))).StatusCode);
        Assert.Equal(1, (await engine.Broker.RetryAsync(erp, Client, "ada", default)).Done);
        Assert.Equal(1, (await engine.Broker.SendAsync(erp, Client, "ada", default)).Done);
        Assert.Equal(2, (await engine.Broker.SendAsync($"sync:{job.Id}", Client, "ada", default)).Done);
        Assert.Equal("This queue is empty.", (await Assert.ThrowsAsync<PlatformException>(() => engine.Broker.SendAsync($"sync:{job.Id}", Client, "ada", default))).Message);
        Assert.Equal(404, (await Assert.ThrowsAsync<PlatformException>(() => engine.Broker.SendAsync($"sync:{job.Id}", "globex", "bob", default))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<PlatformException>(() => engine.Broker.SendAsync("nonsense", Client, "ada", default))).StatusCode);
    }

    [Fact]
    public async Task Logs_mix_calls_and_runs_with_levels()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(system);
        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme", "2026-11-01")));
        await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        engine.Clock.Now = T0.AddMinutes(5);
        engine.Fake.Answer = _ => Json(429, new JsonObject());
        await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);

        var (rows, counts) = await IntegrationLogs.FindAsync(engine.Logs, engine.Runs, Client, null, null, null, null, 100, default);
        Assert.Equal((2L, 3L, 1L), (counts["INFO"], counts["WARN"], counts["ERROR"]));   // 3 tries answered 429, then the run failed
        Assert.Equal(6, rows.Count);
        Assert.True(rows.SequenceEqual(rows.OrderByDescending(r => r.Time).ThenBy(r => r.Id, StringComparer.Ordinal)));
        var errors = await IntegrationLogs.FindAsync(engine.Logs, engine.Runs, Client, "vendors", null, null, "ERROR", 100, default);
        Assert.StartsWith("Sync run", Assert.Single(errors.Rows).Message);
        Assert.Empty((await IntegrationLogs.FindAsync(engine.Logs, engine.Runs, "globex", null, null, null, null, 100, default)).Rows);

        var row = IntegrationConnectorRow.From(system, await engine.Logs.FiguresAsync(Client, T0.AddDays(-1)), 2);
        Assert.Equal(("Healthy", 4L, 25d), (row.Health, row.Calls24Hours, row.SuccessRate));   // too few calls to judge by
        var days = await engine.Runs.DailyAsync(Client, T0.Date);
        Assert.Equal((2L, 1L, 1L), (days.Single().Runs, days.Single().Succeeded, days.Single().Failed));
    }
}
