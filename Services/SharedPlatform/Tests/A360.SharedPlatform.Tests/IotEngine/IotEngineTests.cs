using System.Text.Json;
using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.IotEngine.IotEngineHarness;

namespace A360.SharedPlatform.Tests.IotEngine;

/// <summary>Data Processing and Event Management rules, without a database.</summary>
public sealed class IotProcessingRuleTests
{
    private static readonly IotDevice Sensor = new()
    {
        Metrics =
        [
            new IotMetric { Key = "temperature", Name = "Temperature", Unit = "°C", Scale = 0.1, Decimals = 1, MinValid = -40, MaxValid = 150 },
            new IotMetric { Key = "door", Name = "Door open", DataType = IotDataTypes.Boolean }
        ]
    };

    private static IotReadingValue? Process(string key, object? value) => IotValueProcessor.Process(key, JsonSerializer.SerializeToElement(value), Sensor);

    [Fact]
    public void Values_are_calibrated_range_checked_and_typed()
    {
        var temperature = Process("Temperature", 715)!;
        Assert.Equal(("temperature", 71.5, IotQualities.Good, "715", "°C"), (temperature.Key, temperature.Number!.Value, temperature.Quality, temperature.Raw, temperature.Unit));

        var hot = Process("temperature", 2000)!;
        Assert.Equal((200d, IotQualities.OutOfRange), (hot.Number!.Value, hot.Quality));

        Assert.Equal(IotQualities.Invalid, Process("temperature", "warm")!.Quality);
        Assert.Equal(71.5, Process("temperature", "715")!.Number);          // numeric text is a number
        Assert.True(Process("door", "on")!.Flag);
        Assert.False(Process("door", 0)!.Flag);
        Assert.Equal(IotQualities.Invalid, Process("door", "ajar")!.Quality);
        Assert.Equal(IotQualities.Invalid, Process("humidity", 40)!.Quality);   // not declared, and the device takes only its metrics
        Assert.Equal(IotQualities.Invalid, Process("bad.key", 1)!.Quality);
        Assert.Null(Process("temperature", null));                              // nothing measured

        var open = new IotDevice();                                              // no metrics: everything as sent
        Assert.Equal(40, IotValueProcessor.Process("humidity", JsonSerializer.SerializeToElement(40), open)!.Number);
    }

    [Fact]
    public void Timestamps_are_iso_text_or_unix_seconds_or_milliseconds()
    {
        var now = T0;
        Assert.True(IotIngestService.TryTimestamp(null, now, out var none));
        Assert.Equal(now, none);
        Assert.True(IotIngestService.TryTimestamp(JsonSerializer.SerializeToElement(1764576000), now, out var seconds));
        Assert.True(IotIngestService.TryTimestamp(JsonSerializer.SerializeToElement(1764576000000), now, out var milliseconds));
        Assert.True(IotIngestService.TryTimestamp(JsonSerializer.SerializeToElement("2025-12-01T10:00:00+02:00"), now, out var iso));
        Assert.Equal(new DateTime(2025, 12, 1, 8, 0, 0, DateTimeKind.Utc), seconds);
        Assert.Equal(seconds, milliseconds);
        Assert.Equal(seconds, iso);
        Assert.False(IotIngestService.TryTimestamp(JsonSerializer.SerializeToElement("yesterday"), now, out _));
    }

    [Theory]
    [InlineData(IotRuleOperators.GreaterThan, 80d, null, 80.5, true)]
    [InlineData(IotRuleOperators.GreaterThan, 80d, null, 80d, false)]
    [InlineData(IotRuleOperators.LessOrEqual, 10d, null, 10d, true)]
    [InlineData(IotRuleOperators.Between, 20d, 30d, 25d, true)]
    [InlineData(IotRuleOperators.Outside, 20d, 30d, 25d, false)]
    [InlineData(IotRuleOperators.Outside, 20d, 30d, 31d, true)]
    public void Thresholds(string op, double value, double? value2, double reading, bool breaks)
    {
        var rule = new IotEventRule { MetricKey = "t", Operator = op, Value = value, Value2 = value2 };
        Assert.Equal(breaks, IotRuleEvaluator.Breaks(rule, new IotReadingValue { Key = "t", Number = reading }));
    }

    [Fact]
    public void Booleans_and_text_compare_and_bad_values_dont()
    {
        var doorOpen = new IotEventRule { MetricKey = "door", Operator = IotRuleOperators.Equals, Value = 1 };
        Assert.True(IotRuleEvaluator.Breaks(doorOpen, new IotReadingValue { Key = "door", Flag = true }));
        Assert.False(IotRuleEvaluator.Breaks(doorOpen, new IotReadingValue { Key = "door", Flag = false }));

        var fault = new IotEventRule { MetricKey = "state", Operator = IotRuleOperators.Equals, TextValue = "FAULT" };
        Assert.True(IotRuleEvaluator.Breaks(fault, new IotReadingValue { Key = "state", Text = "fault" }));

        var hot = new IotEventRule { MetricKey = "t", Operator = IotRuleOperators.GreaterThan, Value = 80 };
        Assert.Null(IotRuleEvaluator.Breaks(hot, new IotReadingValue { Key = "t", Number = 500, Quality = IotQualities.OutOfRange }));
        Assert.Equal("t > 80 °C for 3 readings in a row", IotRuleEvaluator.Describe(new IotEventRule
        {
            MetricKey = "t", Operator = IotRuleOperators.GreaterThan, Value = 80, ConsecutiveReadings = 3
        }, "°C"));
    }

    [Fact]
    public void A_rule_watches_the_devices_in_its_scope()
    {
        var device = new IotDevice { Id = "d1", ConnectionId = "c1", DeviceType = "Temperature Sensor", ClientId = "acme" };
        Assert.True(IotRuleEvaluator.AppliesTo(new IotEventRule(), device));
        Assert.True(IotRuleEvaluator.AppliesTo(new IotEventRule { DeviceTypes = ["temperature sensor"], ConnectionIds = ["c1"] }, device));
        Assert.False(IotRuleEvaluator.AppliesTo(new IotEventRule { DeviceIds = ["d2"] }, device));
        Assert.False(IotRuleEvaluator.AppliesTo(new IotEventRule { ClientId = "other" }, device));
    }
}

[Collection(MongoCollection.Name)]
public sealed class IotIngestTests(MongoFixture mongo)
{
    [Fact]
    public async Task Ingest_checks_calibrates_keeps_each_message_once_and_updates_the_device()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);

        var result = await engine.SendAsync(key,
            Message("ts-100", new { temperature = 715, door = true }, "a1"),                        // device keys ignore case
            Message("TS-100", new { temperature = 2000 }, "a2", T0.AddMinutes(-1).ToString("O")),   // 200 °C: out of range
            Message("TS-100", new { temperature = 715, door = true }, "a1"),                        // sent again
            Message("XX-9", new { temperature = 1 }),
            Message("TS-100", new { temperature = 700 }, "a3", T0.AddHours(1).ToString("O")));      // device clock ahead

        Assert.Equal((5, 2, 1, 2), (result.Received, result.Accepted, result.Duplicates, result.Rejected));
        Assert.Equal([IotRejectionReasons.UnknownDevice, IotRejectionReasons.FutureTimestamp], result.Rejections.Select(r => r.Reason));
        Assert.Equal([3, 4], result.Rejections.Select(r => r.Index));

        var device = await engine.ReloadAsync(sensor);
        Assert.Equal((IotConnectivity.Online, T0, T0.AddMinutes(15), 2L), (device.Connectivity, device.LastSeenAt!.Value, device.OfflineDueAt!.Value, device.MessagesReceived));
        Assert.Equal(71.5, device.LastValues["temperature"].Number);                // the out-of-range 200 °C never becomes the latest value
        Assert.True(device.LastValues["door"].Flag);

        var readings = await engine.Readings.SearchAsync(new IotReadingQuery(null, sensor.Id));
        Assert.Equal(2, readings.Count);
        Assert.Equal(IotQualities.OutOfRange, readings.Single(r => r.MessageId == "a2").Values.Single().Quality);

        var stored = await engine.Connections.GetByIdAsync(connection.Id);
        Assert.Equal((3L, 2L, T0), (stored!.MessagesAccepted, stored.MessagesRejected, stored.LastMessageAt!.Value));
        var rejections = await engine.Rejections.SearchAsync(new IotRejectionQuery(null, connection.Id));
        Assert.Equal(2, rejections.Count);
        Assert.Contains(rejections, r => r.DeviceKey == "XX-9" && r.Payload!.Contains("temperature"));
    }

    [Fact]
    public async Task A_wrong_key_or_an_inactive_connection_is_refused()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        await engine.SensorAsync(connection);

        var wrong = await Assert.ThrowsAsync<PlatformException>(() => engine.SendAsync("iot_nope", Message("TS-100", new { temperature = 1 })));
        Assert.Equal(401, wrong.StatusCode);

        connection.Status = IotConnectionStatus.Inactive;
        await engine.Connections.UpdateAsync(connection.Id, connection);
        var inactive = await Assert.ThrowsAsync<PlatformException>(() => engine.SendAsync(key, Message("TS-100", new { temperature = 1 })));
        Assert.Equal(403, inactive.StatusCode);
        Assert.Empty(await engine.Readings.SearchAsync(new IotReadingQuery(null, "x")));
    }

    [Fact]
    public async Task Unknown_devices_wait_as_pending_until_approved()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync(autoRegister: true);

        var first = await engine.SendAsync(key, Message("NEW-1", new { vibration = 4.2 }));
        Assert.Single(first.DevicesRegistered);
        Assert.Equal(IotRejectionReasons.DevicePending, Assert.Single(first.Rejections).Reason);

        var device = Assert.Single(await engine.Devices.SearchAsync(new IotDeviceQuery(null, ConnectionId: connection.Id)));
        Assert.Equal(("NEW-1", IotDeviceStatus.Pending, "Sensor", T0), (device.DeviceKey, device.Status, device.DeviceType, device.LastSeenAt!.Value));

        device.Status = IotDeviceStatus.Active;
        await engine.Devices.UpdateAsync(device.Id, device);
        var second = await engine.SendAsync(key, Message("NEW-1", new { vibration = 4.2 }));
        Assert.Equal((1, 0), (second.Accepted, second.Rejected));
        Assert.Empty(second.DevicesRegistered);
        Assert.Equal(4.2, (await engine.ReloadAsync(device)).LastValues["vibration"].Number);   // no metrics declared: kept as sent
    }

    [Fact]
    public async Task Readings_aggregate_by_hour()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);
        foreach (var (tenths, minute) in new[] { (500, 0), (600, 30), (700, 60), (900, 90) })
        {
            await engine.TemperatureAsync(key, tenths, minute);
        }

        var buckets = await engine.Readings.AggregateAsync(null, sensor.Id, "temperature", T0, T0.AddHours(2), "hour");

        Assert.Equal(2, buckets.Count);
        Assert.Equal((T0, 2L, 50d, 60d, 55d, 60d), (buckets[0].Start, buckets[0].Count, buckets[0].Min, buckets[0].Max, buckets[0].Avg, buckets[0].Last));
        Assert.Equal((T0.AddHours(1), 2L, 70d, 90d, 80d, 90d), (buckets[1].Start, buckets[1].Count, buckets[1].Min, buckets[1].Max, buckets[1].Avg, buckets[1].Last));
    }
}

[Collection(MongoCollection.Name)]
public sealed class IotEventTests(MongoFixture mongo)
{
    [Fact]
    public async Task A_threshold_held_for_two_readings_raises_one_event_counts_repeats_and_resolves_when_normal()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);
        await engine.HighTemperatureRuleAsync(consecutive: 2);

        Assert.Equal(0, (await engine.TemperatureAsync(key, 850, 0)).EventsRaised);   // one hot reading isn't enough
        Assert.Equal(1, (await engine.TemperatureAsync(key, 860, 1)).EventsRaised);
        Assert.Equal(0, (await engine.TemperatureAsync(key, 900, 2)).EventsRaised);   // still hot: same event

        var raised = Assert.Single(await engine.EventsAsync(sensor.Id));
        Assert.Equal((IotEventKinds.Threshold, "Critical", IotEventStatus.Open, 2), (raised.Kind, raised.Severity, raised.Status, raised.Occurrences));
        Assert.Equal(("86 °C", "90 °C"), (raised.TriggerValue, raised.LastValue));
        Assert.Equal("temperature > 80 °C for 2 readings in a row", raised.Condition);
        Assert.Equal(("PMP-118", "IOD-TS-100"), (raised.AssetCode, raised.DeviceNumber));
        Assert.Equal(["user:sue.super", "role:maintenance supervisor"], raised.RecipientKeys);
        Assert.StartsWith("IOE-", raised.Number);

        await engine.TemperatureAsync(key, 700, 3);                                   // back to normal
        var resolved = Assert.Single(await engine.EventsAsync(sensor.Id));
        Assert.Equal((IotEventStatus.Resolved, null), (resolved.Status, resolved.OpenKey));
        Assert.Equal(IotEventActions.AutoResolved, resolved.History.Last().Action);

        Assert.Equal(0, (await engine.TemperatureAsync(key, 950, 4)).EventsRaised);   // a new run starts from one
        Assert.Equal(1, (await engine.TemperatureAsync(key, 950, 5)).EventsRaised);
        Assert.Equal(2, (await engine.EventsAsync(sensor.Id)).Count);

        var inApp = await engine.InAppAsync();
        Assert.Equal(2, inApp.Count);
        Assert.All(inApp, e => Assert.Equal(NotificationEventTypes.IotEventRaised, e.EventType));
        Assert.Contains("Pump overheating: Pump sensor TS-100", inApp[0].Title);
        Assert.Equal(2, (await engine.OutboxAsync(IotNotificationEngineHandler.MessageType)).Count);
    }

    [Fact]
    public async Task Out_of_range_values_never_raise_events()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);
        await engine.HighTemperatureRuleAsync();

        Assert.Equal(0, (await engine.TemperatureAsync(key, 2000, 0)).EventsRaised);   // 200 °C: a broken probe, not a fire
        Assert.Empty(await engine.EventsAsync(sensor.Id));
    }

    [Fact]
    public async Task A_silent_device_goes_offline_raises_an_event_and_coming_back_resolves_it()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);
        await engine.OfflineRuleAsync();
        await engine.TemperatureAsync(key, 500, 0);

        engine.Clock.Now = T0.AddMinutes(10);
        Assert.Equal(0, (await engine.Monitor.ScanAsync(default)).WentOffline);
        engine.Clock.Now = T0.AddMinutes(16);
        Assert.Equal(new IotConnectivityScanResult(1, 1), await engine.Monitor.ScanAsync(default));
        engine.Clock.Now = T0.AddMinutes(20);
        Assert.Equal(new IotConnectivityScanResult(0, 0), await engine.Monitor.ScanAsync(default));

        Assert.Equal(IotConnectivity.Offline, (await engine.ReloadAsync(sensor)).Connectivity);
        var offline = Assert.Single(await engine.EventsAsync(sensor.Id));
        Assert.Equal((IotEventKinds.Offline, IotEventStatus.Open), (offline.Kind, offline.Status));
        Assert.Equal(NotificationEventTypes.IotDeviceOffline, Assert.Single(await engine.InAppAsync()).EventType);

        await engine.TemperatureAsync(key, 500, 30);
        Assert.Equal(IotConnectivity.Online, (await engine.ReloadAsync(sensor)).Connectivity);
        var back = Assert.Single(await engine.EventsAsync(sensor.Id));
        Assert.Equal(IotEventStatus.Resolved, back.Status);
        Assert.Contains("back online", back.Resolution);
    }

    [Fact]
    public async Task Only_people_told_or_managers_act_on_an_event()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);
        await engine.HighTemperatureRuleAsync(autoResolve: false);
        await engine.TemperatureAsync(key, 900, 0);
        var raised = Assert.Single(await engine.EventsAsync(sensor.Id));

        var stranger = await Assert.ThrowsAsync<PlatformException>(() => engine.EventService.AcknowledgeAsync(raised.Id, null, Person("eve"), false, null, default));
        Assert.Equal(403, stranger.StatusCode);

        var acknowledged = await engine.EventService.AcknowledgeAsync(raised.Id, "On my way", Person("ann", "Maintenance Supervisor"), false, null, default);
        Assert.Equal((IotEventStatus.Acknowledged, "ann"), (acknowledged.Status, acknowledged.AcknowledgedBy));
        await Assert.ThrowsAsync<PlatformException>(() => engine.EventService.AcknowledgeAsync(raised.Id, null, Person("sue.super"), false, null, default));

        await engine.TemperatureAsync(key, 700, 1);                                   // normal again, but this rule doesn't auto-resolve
        Assert.Equal(IotEventStatus.Acknowledged, (await engine.Events.GetByIdAsync(raised.Id))!.Status);

        var resolved = await engine.EventService.ResolveAsync(raised.Id, "Cooling fan replaced", Person("sue.super"), false, null, default);
        Assert.Equal((IotEventStatus.Resolved, null, "Cooling fan replaced"), (resolved.Status, resolved.OpenKey, resolved.Resolution));

        Assert.Equal(1, (await engine.TemperatureAsync(key, 900, 2)).EventsRaised);   // hot again after resolving: a new event
    }

    [Fact]
    public async Task A_module_can_report_an_event_about_a_device()
    {
        var engine = await CreateAsync(mongo);
        var (connection, _) = await engine.ConnectionAsync();
        var sensor = await engine.SensorAsync(connection);

        var reported = await engine.EventService.ReportAsync(
            new ReportIotEventCommand(sensor.Id, "Seal leak seen on camera", null, "High", null, null, null, null, null, ["Control Room"], null),
            sensor, PlatformActor.System("Maintenance"), null, null, default);

        Assert.Equal((IotEventKinds.Reported, "PMP-118", null), (reported.Kind, reported.AssetCode, reported.OpenKey));
        Assert.Equal("Seal leak seen on camera", Assert.Single(await engine.InAppAsync()).Title);
    }
}
