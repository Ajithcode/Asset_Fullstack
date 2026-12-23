using System.Text.Json;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.IotEngine.IotEngineHarness;

namespace A360.SharedPlatform.Tests.IotEngine;

/// <summary>Rule conditions as typed on the screens, and other parts without a database.</summary>
public sealed class IotScreenTextTests
{
    private static readonly IotKnownMetric[] Known =
        [new("temperature", "Temperature", "°C", 4), new("battery", "Battery", "%", 9), new("door", "Door open", null, 1), new("humidity_in", "Humidity indoor", "%", 1), new("humidity_out", "Humidity outdoor", "%", 1)];

    [Theory]
    [InlineData("Temp > 40°C", "temperature", IotRuleOperators.GreaterThan, 40d, null, 1)]
    [InlineData("Battery < 20%", "battery", IotRuleOperators.LessThan, 20d, null, 1)]
    [InlineData("temperature >= -2,5 for 3 readings", "temperature", IotRuleOperators.GreaterOrEqual, -2.5, null, 3)]
    [InlineData("Temperature ≤ 5 °C for 2 readings in a row", "temperature", IotRuleOperators.LessOrEqual, 5d, null, 2)]
    [InlineData("Temperature between 2 and 8 °C", "temperature", IotRuleOperators.Between, 2d, 8d, 1)]
    [InlineData("temperature outside 2 °C – 8 °C", "temperature", IotRuleOperators.Outside, 2d, 8d, 1)]
    [InlineData("temperature between -10 and -2", "temperature", IotRuleOperators.Between, -10d, -2d, 1)]
    [InlineData("RMS velocity > 7 mm/s", "rms_velocity", IotRuleOperators.GreaterThan, 7d, null, 1)]
    public void Conditions_are_read_as_written(string text, string metric, string op, double low, double? high, int readings)
    {
        var c = IotConditionParser.Parse(text, Known);
        Assert.Null(c.Error);
        Assert.Equal((IotRuleKinds.Threshold, metric, op, low, high, readings), (c.Kind, c.MetricKey, c.Operator, c.Value, c.Value2, c.Readings));
        Assert.Equal(metric == "rms_velocity", c.Warning is not null);
    }

    [Fact]
    public void Text_and_offline_conditions_and_mistakes()
    {
        var zone = IotConditionParser.Parse("zone = \"Outside\"", Known);
        Assert.Equal(("zone", IotRuleOperators.Equals, "Outside", null), (zone.MetricKey, zone.Operator, zone.TextValue, zone.Error));
        Assert.Equal(IotRuleKinds.Offline, IotConditionParser.Parse("Device offline", Known).Kind);
        Assert.Equal(IotRuleKinds.Offline, IotConditionParser.Parse("no data", Known).Kind);

        Assert.Contains("measured in °C", IotConditionParser.Parse("Temperature > 100 °F", Known).Error);
        Assert.Contains("readings", IotConditionParser.Parse("Temp > 40°C for 2 min", Known).Error);
        Assert.Contains("Humidity indoor, Humidity outdoor", IotConditionParser.Parse("Humidity > 60", Known).Error);
        Assert.Contains("isn't a number", IotConditionParser.Parse("Temperature > hot", Known).Error);
        Assert.Contains("lower value first", IotConditionParser.Parse("Temperature between 8 and 2", Known).Error);
        Assert.Equal(IotConditionParser.Help, IotConditionParser.Parse("Outside Defined Zone", Known).Error);
        Assert.NotNull(IotConditionParser.Parse(" ", Known).Error);
    }

    [Fact]
    public void A_rule_described_in_words_reads_back_the_same()
    {
        foreach (var (op, high) in IotRuleOperators.All.Select(o => (o, IotRuleOperators.Ranged.Contains(o) ? 30d : (double?)null)))
        {
            var rule = new IotEventRule { Kind = IotRuleKinds.Threshold, MetricKey = "temperature", Operator = op, Value = 10, Value2 = high, ConsecutiveReadings = 2 };
            var c = IotConditionParser.Parse(IotRuleEvaluator.Describe(rule, "°C"), Known);
            Assert.Equal((null, op, 10d, high, 2), (c.Error, c.Operator, c.Value, c.Value2, c.Readings));
        }
    }

    [Fact]
    public void Test_connection_says_what_is_wrong_first()
    {
        var connection = new IotConnection { Id = "c", Status = IotConnectionStatus.Active, SyncMode = IotSyncModes.Every1Minute, LastMessageAt = T0 };
        var devices = new IotConnectionDeviceCounts("c", 2, 2, 0, 2, 0);
        Assert.All(IotConnectionEndpoints.Checks(connection, devices, 0, T0.AddMinutes(3)), c => Assert.Equal("ok", c.Level));
        Assert.Equal("warning", IotConnectionEndpoints.Checks(connection, devices, 0, T0.AddMinutes(6)).Single(c => c.Name == "Last message").Level);
        Assert.Contains(IotConnectionEndpoints.Checks(connection, null, 4, T0), c => c is { Name: "Devices", Level: "error" });
        connection.Status = IotConnectionStatus.Inactive;
        Assert.Contains(IotConnectionEndpoints.Checks(connection, devices, 0, T0), c => c is { Name: "Status", Level: "error" });
    }

    [Fact]
    public void Round_is_a_transform_and_logs_keep_a_level_and_up()
    {
        Assert.Equal(IotTransforms.Round, IotDataMapper.Transform("Round (2 dp)"));
        var mapping = new IotFieldMapping { SourceField = "t", PlatformField = "Telemetry.Temperature (°C)", Transform = IotTransforms.Round };
        Assert.Equal(21.35, IotDataMapper.Apply(mapping, IotDataMapper.Target(mapping.PlatformField, out _)!, JsonSerializer.SerializeToElement(21.3456), null, out _)!.Value.GetDouble());
        Assert.True(IotIntegrationLogger.Keeps(IotLogLevels.Warning, IotLogLevels.Error));
        Assert.False(IotIntegrationLogger.Keeps(IotLogLevels.Warning, IotLogLevels.Info));
    }
}

/// <summary>What the switches and limits of the Data Processing and Event Management screens do.</summary>
[Collection(MongoCollection.Name)]
public sealed class IotScreenTests(MongoFixture mongo)
{
    private static async Task<(IotEngineHarness Engine, IotConnection Connection, string Key, IotDevice Sensor)> StartAsync(MongoFixture mongo, bool sensor = true)
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        return (engine, connection, key, sensor ? await engine.SensorAsync(connection) : null!);
    }

    [Fact]
    public async Task Repeats_without_a_message_id_count_once_within_the_window()
    {
        var (engine, _, key, sensor) = await StartAsync(mongo);
        Assert.Equal(2, (await engine.SendAsync(key, Message("TS-100", new { temperature = 200 }), Message("TS-100", new { temperature = 200 }))).Accepted);   // off by default

        await engine.SetAsync(s => s.Processing.DedupeSeconds = 30);
        engine.Clock.Now = T0.AddMinutes(5);
        var first = await engine.SendAsync(key, Message("TS-100", new { temperature = 210 }), Message("TS-100", new { temperature = 210 }));
        Assert.Equal((1, 1), (first.Accepted, first.Duplicates));
        engine.Clock.Now = T0.AddMinutes(5).AddSeconds(20);
        Assert.Equal(1, (await engine.SendAsync(key, Message("TS-100", new { temperature = 210 }))).Duplicates);
        Assert.Equal(1, (await engine.SendAsync(key, Message("TS-100", new { temperature = 211 }))).Accepted);
        engine.Clock.Now = T0.AddMinutes(6);
        Assert.Equal(1, (await engine.SendAsync(key, Message("TS-100", new { temperature = 210 }))).Accepted);
        Assert.Equal(21, (await engine.ReloadAsync(sensor)).LastValues["temperature"].Number);
    }

    [Fact]
    public async Task Steps_and_outputs_can_be_switched_off()
    {
        var (engine, _, key, sensor) = await StartAsync(mongo);
        await engine.HighTemperatureRuleAsync();
        await engine.SetAsync(s => { s.Processing.Normalize = false; s.Processing.QualityChecks = false; s.Processing.Enrich = false; });
        await engine.TemperatureAsync(key, 500, 0);
        var raw = Assert.Single(await engine.Readings.SearchAsync(new IotReadingQuery(null, sensor.Id)));
        Assert.Equal((500d, IotQualities.Good, null), (raw.Values[0].Number!.Value, raw.Values[0].Quality, raw.AssetId));   // as sent, not range-checked, no asset
        Assert.Single(await engine.EventsAsync());

        await engine.SetAsync(s => { s.Processing.StorageOutput = false; s.Processing.ModulesOutput = false; });
        await engine.TemperatureAsync(key, 10, 1);
        var before = (await engine.InAppAsync()).Count;
        Assert.Equal(1, (await engine.TemperatureAsync(key, 600, 2)).EventsRaised);                 // still an event …
        Assert.Equal(before, (await engine.InAppAsync()).Count);                                     // … that nobody is told about
        Assert.Single(await engine.Readings.SearchAsync(new IotReadingQuery(null, sensor.Id)));      // nothing more kept
        Assert.Equal(600, (await engine.ReloadAsync(sensor)).LastValues["temperature"].Number);
    }

    [Fact]
    public async Task Intake_rules_are_https_messages_per_call_and_back_pressure()
    {
        var (engine, connection, key, _) = await StartAsync(mongo);
        engine.Settings.MaxMessagesPerMinute = 3;
        await engine.SetAsync(s => { s.RequireTls = true; s.Processing.BatchSize = 2; s.Processing.Backpressure = true; s.Processing.DropInvalid = true; });

        async Task Refused(int status, int count, bool secure) =>
            Assert.Equal(status, (await Assert.ThrowsAsync<PlatformException>(() => engine.Ingest.AdmitAsync(connection, count, secure, default))).StatusCode);
        await Refused(403, 1, false);
        await Refused(413, 3, true);
        await engine.SendAsync(key, Message("TS-100", new { temperature = 200 }, "a"), Message("nobody", new { temperature = 200 }));
        Assert.Empty(await engine.Rejections.SearchAsync(new IotRejectionQuery(null)));             // dropped, not kept
        await Refused(429, 2, true);
        engine.Clock.Now = T0.AddMinutes(1);
        await engine.Ingest.AdmitAsync(connection, 2, true, default);
    }

    [Fact]
    public async Task The_overview_counts_messages_and_says_why_it_is_degraded()
    {
        var (engine, _, key, _) = await StartAsync(mongo);
        await engine.TemperatureAsync(key, 200, 0);
        await engine.SendAsync(key, Message("TS-100", new { temperature = 201 }, "b"), Message("nobody", new { temperature = 1 }));
        engine.Clock.Now = T0.AddSeconds(30);
        var json = JsonSerializer.SerializeToElement(await engine.Processing.OverviewAsync(null, default));
        Assert.Equal((3, 2, 1), (json.GetProperty("Received24h").GetInt32(), json.GetProperty("Processed24h").GetInt32(), json.GetProperty("Rejected24h").GetInt32()));
        Assert.Equal("Degraded", json.GetProperty("Health").GetString());                            // a third refused
        Assert.True(json.GetProperty("LatencyMs").GetDouble() > 0);
        Assert.Equal(5, json.GetProperty("Stages").GetArrayLength());
        Assert.Equal(0.01, json.GetProperty("ProcessedPerSecond").GetDouble());                      // 2 in 4½ minutes
        Assert.Equal(12, json.GetProperty("Series").GetArrayLength());

        var p = new IotProcessingSettings();
        Assert.Contains("WarmDays", engine.Processing.Apply(p, new SaveIotProcessingSettingsRequest(HotDays: 60, WarmDays: 30)).Keys);
        Assert.Contains("HotDays", engine.Processing.Apply(p, new SaveIotProcessingSettingsRequest(HotDays: 91)).Keys);
        Assert.Contains("BatchSize", engine.Processing.Apply(p, new SaveIotProcessingSettingsRequest(BatchSize: 501)).Keys);
        Assert.Empty(engine.Processing.Apply(p, new SaveIotProcessingSettingsRequest(HotDays: 7, Aggregate: false)));
        Assert.Equal((7, false, 365), (p.HotDays!.Value, p.Aggregate, p.WarmDays));
    }

    [Fact]
    public async Task Readings_roll_up_by_hour_and_day_and_late_ones_are_counted_in()
    {
        var (engine, _, key, sensor) = await StartAsync(mongo);
        foreach (var (tenths, minute) in new[] { (200, 0), (300, 30), (400, 70) }) await engine.TemperatureAsync(key, tenths, minute);
        Assert.Equal(2, (await engine.Keeper.RunAsync(default)).HoursRolledUp);

        var hours = engine.Database.GetCollection<BsonDocument>(IotRollupRepository.Hours);
        var first = await hours.Find(new BsonDocument("start", T0)).SingleAsync();
        Assert.Equal((2, 20d, 30d, 25d, 30d), (first["count"].ToInt32(), first["min"].ToDouble(), first["max"].ToDouble(), first["avg"].ToDouble(), first["last"].ToDouble()));

        engine.Clock.Now = T0.AddMinutes(80);
        await engine.SendAsync(key, Message("TS-100", new { temperature = 500 }, "late", T0.AddMinutes(45)));
        await engine.Keeper.RunAsync(default);
        await engine.Keeper.RunAsync(default);                                                        // again: no change
        Assert.Equal(3, (await hours.Find(new BsonDocument("start", T0)).SingleAsync())["count"].ToInt32());
        var day = await engine.Database.GetCollection<BsonDocument>(IotRollupRepository.Days).Find(new BsonDocument()).SingleAsync();
        Assert.Equal((4, 35d, 40d), (day["count"].ToInt32(), day["avg"].ToDouble(), day["last"].ToDouble()));

        await engine.SetAsync(s => { s.Processing.HotDays = 1; s.Processing.WarmDays = 2; });
        engine.Clock.Now = T0.AddDays(3);
        var kept = await engine.Keeper.RunAsync(default);
        Assert.Equal((4, 2), (kept.ReadingsDeleted, kept.RollupsDeleted));                             // raw and hourly gone, the day stays
        Assert.Empty(await engine.Readings.SearchAsync(new IotReadingQuery(null, sensor.Id)));
        Assert.Equal(new IotStoredData(1, (await engine.Rollups.StoredAsync(IotRollupRepository.Days, null)).Bytes), await engine.Rollups.StoredAsync(IotRollupRepository.Days, null));
    }

    [Fact]
    public async Task Messages_set_aside_are_processed_once_the_device_is_there()
    {
        var (engine, connection, key, _) = await StartAsync(mongo, sensor: false);
        await engine.SendAsync(key, Message("TS-100", new { temperature = 200 }, "early"), Message("other", new { temperature = 1 }));
        var sensor = await engine.SensorAsync(connection);
        Assert.Equal(0, await engine.Ingest.RetryAsync(connection, sensor, default));                 // off by default

        await engine.SetAsync(s => s.AutoRetry = true);
        engine.Clock.Now = T0.AddMinutes(10);
        Assert.Equal(1, await engine.Ingest.RetryAsync(connection, sensor, default));
        Assert.Equal(T0, Assert.Single(await engine.Readings.SearchAsync(new IotReadingQuery(null, sensor.Id))).Timestamp);   // when it came
        Assert.Equal("other", Assert.Single(await engine.Rejections.SearchAsync(new IotRejectionQuery(null))).DeviceKey);
        Assert.Equal(0, await engine.Ingest.RetryAsync(connection, sensor, default));
    }

    [Fact]
    public async Task Known_metrics_come_from_declarations_and_latest_values()
    {
        var (engine, connection, key, _) = await StartAsync(mongo);
        await engine.SensorAsync(connection, "TS-200");
        var free = await engine.Devices.CreateAsync(new IotDevice { Number = "IOD-F", DeviceKey = "F", Name = "Free", DeviceType = "Sensor", ConnectionId = connection.Id, ConnectionCode = connection.Code, Status = IotDeviceStatus.Active });
        await engine.SendAsync(key, Message(free.DeviceKey, new { vibration = 3.2 }));
        var metrics = (await engine.Devices.MetricsAsync(null)).ToDictionary(m => m.Key);
        Assert.Equal((2, "°C", "Temperature"), (metrics["temperature"].Devices, metrics["temperature"].Unit, metrics["temperature"].Name));
        Assert.Equal(1, metrics["vibration"].Devices);
        Assert.Equal(3.2, Assert.Single(await engine.Readings.WindowAsync(null, T0.AddHours(-1), T0.AddHours(1))).Average);
    }

    [Fact]
    public async Task Breaks_on_the_same_asset_are_one_event_that_closes_with_its_own_device()
    {
        var (engine, connection, key, first) = await StartAsync(mongo);
        var second = await engine.SensorAsync(connection, "TS-200");                                   // same asset
        var rule = await engine.HighTemperatureRuleAsync();
        rule.EventType = "High Temperature"; rule.CorrelateBy = IotCorrelations.Asset; rule.CorrelateMinutes = 10;
        await engine.Rules.UpdateAsync(rule.Id, rule);

        Assert.Equal(1, (await engine.TemperatureAsync(key, 900, 0)).EventsRaised);
        Assert.Equal(0, (await engine.TemperatureAsync(key, 910, 5, "TS-200")).EventsRaised);
        var one = Assert.Single(await engine.EventsAsync());
        Assert.Equal((first.Id, 2), (one.DeviceId, one.Occurrences));
        Assert.Equal([second.Number], one.RelatedDevices!);

        await engine.TemperatureAsync(key, 200, 6, "TS-200");                                          // the other one is fine again
        Assert.Equal(IotEventStatus.Open, Assert.Single(await engine.EventsAsync()).Status);
        Assert.Equal(1, (await engine.TemperatureAsync(key, 910, 20, "TS-200")).EventsRaised);         // too long after: its own event
    }

    [Fact]
    public async Task An_event_back_soon_after_resolving_is_reopened()
    {
        var (engine, _, key, _) = await StartAsync(mongo);
        await engine.HighTemperatureRuleAsync();
        await engine.SetAsync(s => s.Events.DedupeMinutes = 5);
        await engine.TemperatureAsync(key, 900, 0);
        await engine.TemperatureAsync(key, 200, 1);
        Assert.Equal(0, (await engine.TemperatureAsync(key, 905, 3)).EventsRaised);
        var again = Assert.Single(await engine.EventsAsync());
        Assert.Equal((IotEventStatus.Open, 2, null), (again.Status, again.Occurrences, again.ResolvedAt));
        Assert.Equal(IotEventActions.Reopened, again.History.Last().Action);
        await engine.TemperatureAsync(key, 200, 4);
        Assert.Equal(1, (await engine.TemperatureAsync(key, 900, 30)).EventsRaised);
    }

    [Fact]
    public async Task Low_events_acknowledge_themselves_and_auto_close_can_be_off()
    {
        var (engine, _, key, _) = await StartAsync(mongo);
        var rule = await engine.HighTemperatureRuleAsync();
        rule.Severity = "Low"; rule.NotifyUsers = []; rule.NotifyRoles = [];
        await engine.Rules.UpdateAsync(rule.Id, rule);
        await engine.SetAsync(s => { s.Events.AutoAcknowledgeLow = true; s.Events.AutoClose = false; s.Events.Recipients.Roles = ["Control Room"]; });
        await engine.TemperatureAsync(key, 900, 0);
        await engine.TemperatureAsync(key, 200, 1);
        var low = Assert.Single(await engine.EventsAsync());
        Assert.Equal((IotEventStatus.Acknowledged, IotEventService.Actor), (low.Status, low.AcknowledgedBy));
        Assert.Equal(["Control Room"], Assert.Single(await engine.InAppAsync()).RecipientRoles);       // the default recipients
        Assert.Null((await engine.Events.CountsAsync(new IotEventQuery(null))).ResponseMinutes);       // nobody responded
    }

    [Fact]
    public async Task Events_nobody_takes_on_climb_the_levels()
    {
        var (engine, _, key, _) = await StartAsync(mongo);
        await engine.HighTemperatureRuleAsync();
        await engine.SetAsync(s =>
        {
            s.Events.Email = true;
            s.Events.EscalationFrom = T0;
            s.Events.Escalation = [new() { AfterMinutes = 5, Notify = new() { Roles = ["Shift Lead"] } }, new() { AfterMinutes = 15, Notify = new() { Users = ["max"], Addresses = ["ops@example.com"] } }];
        });
        await engine.TemperatureAsync(key, 900, 0);
        engine.Clock.Now = T0.AddMinutes(4);
        Assert.Equal(0, await engine.Escalation.ScanAsync(default));
        engine.Clock.Now = T0.AddMinutes(6);
        Assert.Equal(1, await engine.Escalation.ScanAsync(default));
        Assert.Equal(0, await engine.Escalation.ScanAsync(default));
        var e = Assert.Single(await engine.EventsAsync());
        Assert.Equal((IotEventStatus.Escalated, 1), (e.Status, e.EscalationLevel));
        Assert.Contains("role:shift lead", e.RecipientKeys);
        engine.Clock.Now = T0.AddMinutes(16);
        Assert.Equal(1, await engine.Escalation.ScanAsync(default));
        Assert.Equal(3, (await engine.OutboxAsync(IotEventChannelHandler.MessageType)).Count);         // raised, level 1, level 2
        Assert.Equal(3, (await engine.InAppAsync()).Count);
        var last = await Assert.ThrowsAsync<PlatformException>(() => engine.EventService.EscalateAsync(e.Id, null, PlatformActor.System("x"), true, null, default));
        Assert.Equal(409, last.StatusCode);

        var started = await engine.EventService.StartAsync(e.Id, null, Person("lee", "Shift Lead"), false, null, default);
        Assert.Equal((IotEventStatus.InProgress, "lee"), (started.Status, started.AcknowledgedBy));
        engine.Clock.Now = T0.AddMinutes(60);
        Assert.Equal(0, await engine.Escalation.ScanAsync(default));
        Assert.Equal(16, (await engine.Events.CountsAsync(new IotEventQuery(null))).ResponseMinutes);
    }

    [Fact]
    public async Task Rules_ask_for_incidents_and_work_orders()
    {
        var (engine, _, key, _) = await StartAsync(mongo);
        var rule = await engine.HighTemperatureRuleAsync();
        rule.Action = IotRuleActions.RaiseIncident; rule.AssignTo = "sue.super";
        await engine.Rules.UpdateAsync(rule.Id, rule);
        await engine.TemperatureAsync(key, 900, 0);
        Assert.Single(await engine.OutboxAsync(IotIncidentHandler.MessageType));
        await engine.TemperatureAsync(key, 200, 1);

        rule.Action = IotRuleActions.CreateWorkOrder;
        await engine.Rules.UpdateAsync(rule.Id, rule);
        await engine.TemperatureAsync(key, 900, 2);
        Assert.Single(await engine.OutboxAsync(IotIncidentHandler.MessageType));                        // only asked for
        var (waiting, total) = await engine.Events.PageAsync(new IotEventQuery(null, FollowUp: "Requested"), 0, 10);
        Assert.Equal(2, total);
        var workOrder = waiting.Single(e => e.FollowUp!.Action == IotRuleActions.CreateWorkOrder);
        var done = await engine.EventService.CompleteFollowUpAsync(workOrder.Id, "WO-1", PlatformActor.System("Maintenance"), true, null, default);
        Assert.Equal((IotFollowUpStatus.Done, "WO-1", "Maintenance"), (done.FollowUp!.Status, done.FollowUp.Reference, done.FollowUp.HandledBy));
        await Assert.ThrowsAsync<PlatformException>(() => engine.EventService.CompleteFollowUpAsync(workOrder.Id, "WO-2", PlatformActor.System("Maintenance"), true, null, default));
    }

    [Fact]
    public async Task Resolved_events_move_to_the_archive_and_go()
    {
        var (engine, _, key, _) = await StartAsync(mongo);
        await engine.HighTemperatureRuleAsync();
        await engine.TemperatureAsync(key, 900, 0);
        await engine.TemperatureAsync(key, 200, 1);
        await engine.TemperatureAsync(key, 900, 2);
        await engine.SetAsync(s => { s.Events.OnlineDays = 7; s.Events.ArchiveDays = 30; });
        engine.Clock.Now = T0.AddDays(8);
        Assert.Equal(1, (await engine.Keeper.RunAsync(default)).EventsArchived);
        Assert.Equal((1, 1), (await engine.Events.CountStoredAsync(null, false), await engine.Events.CountStoredAsync(null, true)));
        Assert.Equal(IotEventStatus.Open, Assert.Single(await engine.EventsAsync()).Status);
        var days = await engine.Events.PerDayAsync(null, T0.AddDays(-1), "Asia/Kolkata");
        Assert.Equal(("2026-12-01", "Critical", 2), (Assert.Single(days).Day, days[0].Severity, days[0].Count));
        engine.Clock.Now = T0.AddDays(39);
        Assert.Equal(1, (await engine.Keeper.RunAsync(default)).EventsDeleted);
    }
}
