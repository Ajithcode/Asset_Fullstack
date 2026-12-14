using System.Net;
using A360.Domain.Notifications;
using System.Text.Json.Nodes;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using static A360.SharedPlatform.Tests.IntegrationEngine.FakeSystem;
using static A360.SharedPlatform.Tests.IntegrationEngine.IntegrationEngineHarness;

namespace A360.SharedPlatform.Tests.IntegrationEngine;

/// <summary>Field mapping, paths, hashing, the network guard, IP rules and secrets, without a database.</summary>
public sealed class IntegrationRuleTests
{
    [Fact]
    public void Mappings_transform_nest_and_report_problems()
    {
        var source = JsonNode.Parse("""{"code":" pmp-1 ","cost":"1,250.5","qty":"3","active":"Yes","on":"2026-11-30T10:15:00+02:00","lines":[{"amount":7}],"blank":""}""");
        IntegrationFieldMapping F(string? s, string t, string x, string? v = null, bool required = false) => new() { Source = s, Target = t, Transform = x, Value = v, Required = required };
        var result = IntegrationMapper.Map(source,
        [
            F("code", "asset.id", IntegrationTransforms.Upper), F("cost", "asset.value", IntegrationTransforms.Number), F("qty", "qty", IntegrationTransforms.Integer),
            F("active", "active", IntegrationTransforms.Boolean), F("on", "date", IntegrationTransforms.Date, "yyyy-MM-dd HH:mm"), F("lines.0.amount", "firstLine", IntegrationTransforms.None),
            F(null, "source", IntegrationTransforms.Constant, "A360"), F("blank", "plant", IntegrationTransforms.Default, "P100"), F("missing", "optional", IntegrationTransforms.None)
        ]);

        Assert.True(result.Ok);
        Assert.Equal("""{"asset":{"id":"PMP-1","value":1250.5},"qty":3,"active":true,"date":"2026-11-30 08:15","firstLine":7,"source":"A360","plant":"P100"}""",
            result.Output.ToJsonString());

        var bad = IntegrationMapper.Map(source, [F("code", "n", IntegrationTransforms.Number), F("qty", "q", IntegrationTransforms.Boolean), F("blank", "b", IntegrationTransforms.Trim, required: true)]);
        Assert.Equal(["n: \" pmp-1 \" isn't a number", "q: \"3\" isn't yes / no", "b is required (from blank)"], bad.Errors);
    }

    [Fact]
    public void Mapping_lists_are_checked()
    {
        var errors = new IntegrationErrors();
        IntegrationMapper.Check(
        [
            new() { Source = "a", Target = "x.$y" }, new() { Source = "a", Target = "dup" }, new() { Source = "b", Target = "dup" },
            new() { Source = "c", Target = "addr" }, new() { Source = "d", Target = "addr.city" }, new() { Target = "k", Transform = IntegrationTransforms.Constant },
            new() { Source = "e", Target = "t", Transform = "Shout" }
        ], errors, "Fields");

        Assert.Equal(5, errors["Fields"].Length);
        Assert.Contains("dup is mapped more than once", errors["Fields"]);
        Assert.Contains("addr is a value and also holds other fields", errors["Fields"]);
        Assert.Contains("k: give the constant value", errors["Fields"]);
    }

    [Fact]
    public void Placeholders_hashes_and_bson_round_trip()
    {
        var data = JsonNode.Parse("""{"asset":{"code":"A/1 B"},"n":5}""");
        var (path, missing) = IntegrationMapper.Fill("/assets/{asset.code}/lines/{n}", data);
        Assert.Equal("/assets/A%2F1%20B/lines/5", path);
        Assert.Empty(missing);
        Assert.Equal(["plant"], IntegrationMapper.Fill("/x/{plant}", data).Missing);

        Assert.Equal(IntegrationJson.Hash(JsonNode.Parse("""{"a":1,"b":{"c":2,"d":[1,2]}}""")), IntegrationJson.Hash(JsonNode.Parse("""{"b":{"d":[1,2],"c":2},"a":1}""")));
        Assert.NotEqual(IntegrationJson.Hash(JsonNode.Parse("""{"a":1}""")), IntegrationJson.Hash(JsonNode.Parse("""{"a":"1"}""")));

        var json = (JsonObject)JsonNode.Parse("""{"code":"V1","amount":12.5,"big":9007199254740993,"nested":{"ok":true},"none":null}""")!;
        Assert.Equal(IntegrationJson.Hash(json), IntegrationJson.Hash(IntegrationJson.FromBson(IntegrationJson.ToBson(json))));
    }

    [Fact]
    public void Only_public_addresses_unless_allowed()
    {
        var strict = new IntegrationEngineSettings();
        Assert.True(IntegrationNetworkGuard.AddressAllowed(IPAddress.Parse("52.10.1.1"), "erp.example.com", strict));
        foreach (var internalAddress in new[] { "127.0.0.1", "10.2.3.4", "172.20.0.1", "192.168.1.10", "100.64.0.1", "::1", "fd00::1", "::ffff:10.0.0.1" })
            Assert.False(IntegrationNetworkGuard.AddressAllowed(IPAddress.Parse(internalAddress), "x", strict), internalAddress);
        Assert.False(IntegrationNetworkGuard.AddressAllowed(IPAddress.Parse("169.254.169.254"), "x", strict));

        var onPremises = new IntegrationEngineSettings { AllowPrivateNetworks = true };
        Assert.True(IntegrationNetworkGuard.AddressAllowed(IPAddress.Parse("10.2.3.4"), "sap.corp", onPremises));
        Assert.False(IntegrationNetworkGuard.AddressAllowed(IPAddress.Parse("169.254.169.254"), "metadata", onPremises));   // cloud metadata stays out

        var listed = new IntegrationEngineSettings { AllowedHosts = ["*.corp.example", "erp.example.com"] };
        Assert.True(IntegrationNetworkGuard.AddressAllowed(IPAddress.Parse("10.2.3.4"), "sap.corp.example", listed));
        Assert.Null(IntegrationNetworkGuard.HostProblem("ERP.example.com", listed));
        Assert.NotNull(IntegrationNetworkGuard.HostProblem("evil.example.net", listed));
    }

    [Fact]
    public void Ip_rules_and_secrets()
    {
        Assert.True(IntegrationKeys.IpAllowed(IPAddress.Parse("203.0.113.7"), []));
        Assert.True(IntegrationKeys.IpAllowed(IPAddress.Parse("::ffff:203.0.113.7"), ["203.0.113.0/24"]));
        Assert.False(IntegrationKeys.IpAllowed(IPAddress.Parse("198.51.100.1"), ["203.0.113.0/24", "192.0.2.5"]));
        Assert.False(IntegrationKeys.IpAllowed(null, ["192.0.2.5"]));
        Assert.False(IntegrationKeys.IsIpRule("10.0.0.0/33"));

        var key = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)i).ToArray());
        var secrets = new IntegrationSecrets(key);
        var stored = secrets.Protect("client-secret-1234");
        Assert.StartsWith("v1:", stored);
        Assert.Equal("client-secret-1234", secrets.TryUnprotect(stored));
        Assert.Null(new IntegrationSecrets(Convert.ToBase64String(new byte[32])).TryUnprotect(stored));   // another key
        Assert.Equal("••••1234", IntegrationSecrets.Hint("client-secret-1234"));
        Assert.False(new IntegrationSecrets("").Available);
        Assert.Throws<PlatformException>(() => new IntegrationSecrets(null).Protect("x"));
    }
}

[Collection(MongoCollection.Name)]
public sealed class IntegrationEngineTests(MongoFixture mongo)
{
    [Fact]
    public async Task Calls_sign_in_fill_the_path_retry_server_errors_and_are_logged()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var endpoint = await engine.EndpointAsync(system, "GET-ASSET", IntegrationMethods.Get, "/assets/{code}", query: new() { ["plant"] = "{plant}", ["lang"] = "EN" });
        var answers = new Queue<int>([503, 503, 200]);
        engine.Fake.Answer = _ => Json(answers.Dequeue(), new JsonObject { ["id"] = 1 });

        var response = await engine.Http.CallAsync(system, endpoint, JsonNode.Parse("""{"code":"P 1","plant":"1000"}"""), null, null,
            new IntegrationCall(IntegrationTriggers.Manual, "test", Client), default);

        Assert.True(response.Success);
        Assert.Equal(3, response.Attempts);
        var request = engine.Fake.Requests.Last();
        Assert.Equal("https://erp.example.test/api/assets/P%201?plant=1000&lang=EN", request.Uri.AbsoluteUri);
        Assert.Equal(("s3cr3t-key-9f2a", "acme"), (request.Headers["X-API-Key"], request.Headers["X-Tenant"]));
        var calls = await engine.CallsAsync("test");
        Assert.Equal([(1, 503), (2, 503), (3, 200)], calls.Select(c => (c.Attempt, c.StatusCode ?? 0)));
        Assert.DoesNotContain(calls, c => (c.Url + c.RequestExcerpt + c.ResponseExcerpt).Contains("s3cr3t"));
        var counted = (await engine.Endpoints.GetByIdAsync(endpoint.Id))!;
        Assert.Equal((1L, 0L, 200), (counted.Calls, counted.Failures, counted.LastStatusCode ?? 0));

        engine.Fake.Answer = _ => Json(400, new JsonObject { ["error"] = "bad plant" });
        var refused = await engine.Http.CallAsync(system, endpoint, JsonNode.Parse("""{"code":"P1","plant":"9"}"""), null, null, new IntegrationCall("Manual", "refused", Client), default);
        Assert.Equal((false, 1, false), (refused.Success, refused.Attempts, refused.Retryable));   // 4xx isn't retried
        Assert.Contains("bad plant", refused.Error);

        var missing = await engine.Http.CallAsync(system, endpoint, JsonNode.Parse("{}"), null, null, new IntegrationCall("Manual", "missing", Client), default);
        Assert.Equal("No value for code, plant in the record", missing.Error);
    }

    [Fact]
    public async Task OAuth_tokens_are_kept_and_renewed_when_refused()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync(IntegrationAuthTypes.OAuth2, "client-secret");
        var endpoint = await engine.EndpointAsync(system, "PING", IntegrationMethods.Get, "/ping");
        var issued = 0;
        var refuseNext = false;
        engine.Fake.Answer = r =>
        {
            if (r.Uri.AbsolutePath == "/oauth/token") return Json(200, new JsonObject { ["access_token"] = $"tok-{++issued}", ["expires_in"] = 3600 });
            if (refuseNext) { refuseNext = false; return Json(401, new JsonObject()); }
            return Json(200, new JsonObject { ["ok"] = true });
        };

        var call = new IntegrationCall("Manual", "oauth", Client);
        Assert.True((await engine.Http.CallAsync(system, endpoint, null, null, null, call, default)).Success);
        Assert.True((await engine.Http.CallAsync(system, endpoint, null, null, null, call, default)).Success);
        Assert.Equal(1, issued);
        var tokenRequest = engine.Fake.To("/oauth/token").Single();
        Assert.Contains("grant_type=client_credentials", tokenRequest.Body);
        Assert.Equal("Bearer tok-1", engine.Fake.To("/ping").Last().Headers["Authorization"]);

        refuseNext = true;   // the token was revoked
        Assert.True((await engine.Http.CallAsync(system, endpoint, null, null, null, call, default)).Success);
        Assert.Equal(2, issued);
        Assert.Equal("Bearer tok-2", engine.Fake.To("/ping").Last().Headers["Authorization"]);
    }

    [Fact]
    public async Task Internal_addresses_are_refused_at_connect_time()
    {
        var settings = new IntegrationEngineSettings { RetryDelayMilliseconds = 0 };
        var guarded = new GuardedTransport(settings);
        var engine = await CreateAsync(mongo, guarded, settings);
        var system = await engine.SystemAsync(IntegrationAuthTypes.None, baseUrl: "http://127.0.0.1:9");
        var endpoint = await engine.EndpointAsync(system, "PING", IntegrationMethods.Get, "/ping", maxRetries: 3);

        var response = await engine.Http.CallAsync(system, endpoint, null, null, null, new IntegrationCall("Manual", "ssrf", Client), default);
        Assert.False(response.Success);
        Assert.Equal(1, response.Attempts);   // not retried
        Assert.Contains("private or internal network", response.Error);
    }

    [Fact]
    public async Task Erp_documents_are_mapped_posted_once_and_keep_the_erp_number()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.ConnectorAsync(system);
        engine.Fake.Answer = _ => Json(201, new JsonObject { ["d"] = new JsonObject { ["AssetNumber"] = "100000417" } });

        var (posting, created) = await engine.SubmitAsync(postNow: true);
        Assert.True(created);
        Assert.Equal((ErpPostingStatus.Posted, "100000417", 1), (posting.Status, posting.ErpDocumentNumber, posting.Attempts));
        var sent = engine.Fake.Requests.Single();
        Assert.Equal(("POST", "/api/assets/pmp-001"), (sent.Method, sent.Uri.AbsolutePath));
        Assert.Equal("""{"Asset":{"ExternalId":"PMP-001","AcquisitionValue":1250.50,"CapitalizationDate":"2026-11-30"},"CompanyCode":"1000","Currency":"EUR"}""", sent.Body);

        var (again, createdAgain) = await engine.SubmitAsync(postNow: true);   // the module sent it twice
        Assert.False(createdAgain);
        Assert.Equal(posting.Id, again.Id);
        Assert.Single(engine.Fake.Requests);

        var invalid = await Assert.ThrowsAsync<IntegrationValidationException>(() => engine.SubmitAsync("pmp-002", cost: "a lot"));
        Assert.Contains("Asset.AcquisitionValue: \"a lot\" isn't a number", invalid.Errors["Payload"]);
    }

    [Fact]
    public async Task Erp_failures_retry_with_waits_then_fail_and_tell_people()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.ConnectorAsync(system, maxAttempts: 2);
        engine.Fake.Answer = _ => Json(503, new JsonObject { ["error"] = "maintenance" });

        var (posting, _) = await engine.SubmitAsync();
        Assert.Equal(1, await engine.Erp.ProcessDueAsync(10, default));
        posting = (await engine.Postings.GetByIdAsync(posting.Id))!;
        Assert.Equal((ErpPostingStatus.Pending, 1, T0.AddMinutes(1)), (posting.Status, posting.Attempts, posting.NextAttemptAt));
        Assert.Equal(0, await engine.Erp.ProcessDueAsync(10, default));   // not yet due

        engine.Clock.Now = T0.AddMinutes(1);
        await engine.Erp.ProcessDueAsync(10, default);
        posting = (await engine.Postings.GetByIdAsync(posting.Id))!;
        Assert.Equal((ErpPostingStatus.Failed, 2), (posting.Status, posting.Attempts));
        Assert.Contains("maintenance", posting.LastError);
        Assert.Single(await engine.OutboxAsync(IntegrationNotificationEngineHandler.MessageType));
        Assert.Single(await engine.OutboxAsync(PlatformNotifications.MessageType));

        engine.Fake.Answer = _ => Json(200, new JsonObject { ["d"] = new JsonObject { ["AssetNumber"] = "77" } });
        await engine.Erp.RetryAsync(posting.Id, Client, "ada", default);
        await engine.Erp.ProcessDueAsync(10, default);
        Assert.Equal("77", (await engine.Postings.GetByIdAsync(posting.Id))!.ErpDocumentNumber);

        engine.Fake.Answer = _ => Json(422, new JsonObject { ["error"] = "cost centre closed" });
        var (refused, _) = await engine.SubmitAsync("pmp-009", postNow: true);
        Assert.Equal((ErpPostingStatus.Failed, 1), (refused.Status, refused.Attempts));   // a refusal fails at once
        await Assert.ThrowsAsync<PlatformException>(() => engine.Erp.PostNowAsync(refused.Id, Client, "ada", default));
    }

    [Fact]
    public async Task Full_pulls_keep_records_once_per_key_and_mark_removed_ones()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(system, deleteMissing: true);
        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme Pumps", "2026-11-01"), ("V2", "Bolt & Co", "2026-11-02"), ("V3", "Cranes Ltd", "2026-11-03")));

        var first = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((SyncRunStatus.Succeeded, 3, 3, 0), (first.Status, first.Read, first.Created, first.Unchanged));
        var v1 = (await engine.Records.GetAsync(job.Id, "V1"))!;
        Assert.Equal("""{"code":"V1","name":"Acme Pumps","address":{"country":"DE"},"changedAt":"2026-11-01T00:00:00Z"}""", IntegrationJson.FromBson(v1.Data).ToJsonString());

        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme Pumps", "2026-11-01"), ("V2", "Bolt & Company", "2026-11-05")));
        var second = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((1, 1, 0, 1), (second.Unchanged, second.Updated, second.Created, second.Deleted));
        Assert.Equal(2, (await engine.Records.GetAsync(job.Id, "V2"))!.Version);
        Assert.True((await engine.Records.GetAsync(job.Id, "V3"))!.Deleted);

        var saved = (await engine.Jobs.GetByIdAsync(job.Id))!;
        Assert.Equal((second.Number, SyncRunStatus.Succeeded, (DateTime?)null), (saved.LastRunNumber, saved.LastRunStatus, saved.LeaseUntil));
    }

    [Fact]
    public async Task Incremental_pulls_send_the_watermark_and_scheduled_jobs_run_when_due()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(system, SyncModes.Incremental, interval: 60);
        engine.Fake.Answer = _ => Json(200, Vendors(("V1", "Acme", "2026-11-01T09:00:00Z"), ("V2", "Bolt", "2026-11-03T12:30:00Z")));

        Assert.Equal(1, await engine.Sync.RunDueAsync(5, default));
        Assert.Equal(0, await engine.Sync.RunDueAsync(5, default));   // next run in an hour
        var saved = (await engine.Jobs.GetByIdAsync(job.Id))!;
        Assert.Equal(("2026-11-03T12:30:00Z", T0.AddMinutes(60)), (saved.Watermark, saved.NextRunAt));

        engine.Clock.Now = T0.AddMinutes(60);
        engine.Fake.Answer = _ => Json(200, Vendors(("V2", "Bolt", "2026-11-03T12:30:00Z")));
        Assert.Equal(1, await engine.Sync.RunDueAsync(5, default));
        Assert.Contains("changedSince=2026-11-03T12%3A30%3A00Z", engine.Fake.Requests.Last().Uri.Query);
    }

    [Fact]
    public async Task A_job_runs_once_at_a_time_and_failed_runs_tell_people()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(system);
        await engine.Jobs.ClaimAsync(job.Id, T0, T0.AddMinutes(10));   // another run holds it

        var busy = await Assert.ThrowsAsync<PlatformException>(() => engine.Sync.RunNowAsync(job.Id, Client, "ada", default));
        Assert.Equal(409, busy.StatusCode);

        engine.Clock.Now = T0.AddMinutes(11);   // that run vanished; its hold ran out
        engine.Fake.Answer = _ => Json(200, new JsonObject { ["unexpected"] = true });
        var run = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((SyncRunStatus.Failed, "The answer has no list at data.items."), (run.Status, run.Message));
        Assert.Single(await engine.OutboxAsync(IntegrationNotificationEngineHandler.MessageType));
    }

    [Fact]
    public async Task Systems_push_records_with_a_key_limited_to_jobs_addresses_and_time()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        var job = await engine.VendorJobAsync(system);
        var secret = IntegrationKeys.NewKey();
        var key = await engine.Keys.CreateAsync(new IntegrationApiKey
        {
            Name = "SAP PI", KeyHash = IntegrationKeys.Hash(secret), KeyPrefix = IntegrationKeys.Prefix(secret), IssuedAt = T0, ExpiresAt = T0.AddDays(30),
            JobCodes = ["VENDORS"], AllowedIps = ["203.0.113.0/24"], Status = IntegrationApiKeyStatus.Active, ClientId = Client, SystemCode = "SAP"
        });
        var records = new List<JsonNode?> { JsonNode.Parse("""{"LIFNR":"V9","NAME1":"Pushed GmbH"}"""), JsonNode.Parse("""{"NAME1":"no key"}""") };
        HttpContext From(string ip) => new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(ip) } };

        var result = await engine.Inbound.PushAsync(secret, new InboundSyncRequest("vendors", records), From("203.0.113.9"), default);
        Assert.Equal((SyncRunStatus.CompletedWithErrors, 2, 1, 1), (result.Status, result.Read, result.Created, result.Failed));
        Assert.Equal("#2", result.Errors.Single().Key);
        Assert.True(await engine.Records.GetAsync(job.Id, "V9") is not null);
        Assert.Equal(1, (await engine.Keys.GetByIdAsync(key.Id))!.Uses);

        async Task<int> Refused(string? raw, string jobCode, string ip) =>
            (await Assert.ThrowsAsync<PlatformException>(() => engine.Inbound.PushAsync(raw, new InboundSyncRequest(jobCode, records), From(ip), default))).StatusCode;
        Assert.Equal(401, await Refused("int_wrong", "VENDORS", "203.0.113.9"));
        Assert.Equal(403, await Refused(secret, "VENDORS", "198.51.100.1"));
        Assert.Equal(403, await Refused(secret, "OTHER", "203.0.113.9"));
        engine.Clock.Now = T0.AddDays(31);
        Assert.Equal(401, await Refused(secret, "VENDORS", "203.0.113.9"));   // expired

        var inbound = (await engine.CallsAsync()).Where(c => c.Direction == IntegrationDirections.Inbound).ToList();
        // An unknown key can't be tied to a client, so that call is logged without one (and isn't in this client's log).
        Assert.Equal([200, 401, 403, 403], inbound.Select(c => c.StatusCode ?? 0).Order());
        Assert.Contains(inbound, c => c.IpAddress == "198.51.100.1" && c.StatusCode == 403);
    }

    [Fact]
    public async Task Outbound_jobs_send_only_new_or_changed_records()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        await engine.EndpointAsync(system, "SAP-COSTCENTRE-PUT", IntegrationMethods.Put, "/costcentres/{id}", maxRetries: 0);
        var job = await engine.Jobs.CreateAsync(new SyncJob
        {
            Code = "CC-OUT", Name = "Cost centres to SAP", SystemId = system.Id, SystemCode = system.Code, Direction = IntegrationDirections.Outbound, Entity = "Cost centres",
            EndpointCode = "SAP-COSTCENTRE-PUT", KeyField = "id", Status = SyncJobStatus.Active, ClientId = Client,
            Fields = [new() { Source = "code", Target = "id", Required = true }, new() { Source = "name", Target = "description" }]
        });
        List<JsonNode?> Centres(string secondName) => [JsonNode.Parse("""{"code":"CC10","name":"Plant"}"""), JsonNode.Parse($$"""{"code":"CC20","name":"{{secondName}}"}""")];

        var staged = await engine.Sync.StageAsync(job, Centres("Workshop"), default);
        Assert.Equal((2, 0), (staged.Created, staged.Unchanged));
        var run = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((2, 0), (run.Sent, run.Failed));
        Assert.Equal(["/api/costcentres/CC10", "/api/costcentres/CC20"], engine.Fake.Requests.Select(r => r.Uri.AbsolutePath).Order());
        Assert.Equal("""{"id":"CC20","description":"Workshop"}""", engine.Fake.To("CC20").Single().Body);

        staged = await engine.Sync.StageAsync(job, Centres("Workshop East"), default);
        Assert.Equal((1, 1), (staged.Updated, staged.Unchanged));
        engine.Fake.Answer = _ => Json(400, new JsonObject { ["error"] = "locked" });
        run = await engine.Sync.RunNowAsync(job.Id, Client, "ada", default);
        Assert.Equal((0, 1, SyncRunStatus.CompletedWithErrors), (run.Sent, run.Failed, run.Status));
        Assert.Equal(SyncOutboundStatus.Failed, (await engine.Records.GetAsync(job.Id, "CC20"))!.OutboundStatus);

        Assert.Equal(1, await engine.Records.RequeueFailedAsync(job.Id));
        engine.Fake.Answer = _ => Json(204, new JsonObject());
        Assert.Equal(1, (await engine.Sync.RunNowAsync(job.Id, Client, "ada", default)).Sent);
        Assert.Equal(3, engine.Fake.To("CC20").Count(r => r.Method == "PUT"));
    }

    [Fact]
    public async Task Health_checks_tell_people_once_when_a_system_goes_down()
    {
        var engine = await CreateAsync(mongo);
        var system = await engine.SystemAsync();
        engine.Fake.Answer = _ => Json(500, new JsonObject());

        Assert.Equal((1, 1), await engine.Health.CheckDueAsync(default));
        Assert.Equal((0, 0), await engine.Health.CheckDueAsync(default));   // checked a moment ago
        engine.Clock.Now = T0.AddMinutes(16);
        await engine.Health.CheckDueAsync(default);
        engine.Clock.Now = T0.AddMinutes(32);
        await engine.Health.CheckDueAsync(default);

        var down = (await engine.Systems.GetByIdAsync(system.Id))!;
        Assert.Equal((false, 3, T0), (down.LastCheckOk, down.ConsecutiveFailures, down.DownSince));
        var alert = Assert.Single(await engine.OutboxAsync(IntegrationNotificationEngineHandler.MessageType)).PayloadAs<IntegrationAlert>();
        Assert.Equal(NotificationEventTypes.IntegrationSystemDown, alert.EventType);

        engine.Fake.Answer = _ => Json(200, new JsonObject());
        engine.Clock.Now = T0.AddMinutes(48);
        await engine.Health.CheckDueAsync(default);
        var up = (await engine.Systems.GetByIdAsync(system.Id))!;
        Assert.Equal((true, 0, (DateTime?)null), (up.LastCheckOk, up.ConsecutiveFailures, up.DownSince));
        Assert.Equal("/api/health", engine.Fake.Requests.Last().Uri.AbsolutePath);
    }
}

/// <summary>The engine's real handler (with the network guard).</summary>
public sealed class GuardedTransport(IntegrationEngineSettings settings) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(IntegrationNetworkGuard.Handler(settings));
}
