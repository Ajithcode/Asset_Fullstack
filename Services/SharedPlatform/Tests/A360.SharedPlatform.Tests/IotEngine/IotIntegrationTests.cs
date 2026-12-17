using System.Text.Json;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.IotEngine.IotEngineHarness;

namespace A360.SharedPlatform.Tests.IotEngine;

/// <summary>Data Mapping (platform fields, transforms, payload paths) without a database.</summary>
public sealed class IotDataMapperTests
{
    private static List<IotFieldMapping> ScreenMapping() => IotConnectors.MappingsOf(IotConnectors.Find("environmental-sensor")!);

    [Fact]
    public void Platform_fields_say_what_they_feed()
    {
        Assert.Equal(("temperature", "°C", IotTargetRole.Metric), Target("telemetry.Temperature (°C)"));
        Assert.Equal(("battery", "%", IotTargetRole.Metric), Target("Device.Battery (%)"));
        Assert.Equal(IotTargetRole.SerialNumber, IotDataMapper.Target("Asset.Serial Number", out _)!.Role);
        Assert.Equal(IotTargetRole.Timestamp, IotDataMapper.Target("Telemetry.Timestamp", out _)!.Role);
        Assert.True(IotDataMapper.Target("People360.Employee ID", out _)!.PeopleLookup);
        Assert.Null(IotDataMapper.Target("Asset.Cost", out var error));
        Assert.Contains("Serial Number", error);
        Assert.Null(IotDataMapper.Target("Weather.Temp", out _));
        Assert.Null(IotDataMapper.Target("Temperature", out _));

        static (string?, string?, IotTargetRole) Target(string field)
        {
            var t = IotDataMapper.Target(field, out _)!;
            return (t.MetricKey, t.Unit, t.Role);
        }
    }

    [Fact]
    public void Transforms_are_known_by_label_or_alias()
    {
        Assert.Equal(IotTransforms.MillivoltsToPercent, IotDataMapper.Transform("mV → %"));
        Assert.Equal(IotTransforms.MillivoltsToPercent, IotDataMapper.Transform("mv-to-percent"));
        Assert.Equal(IotTransforms.EpochToIso, IotDataMapper.Transform("Epoch → ISO 8601"));
        Assert.Equal(IotTransforms.EpochToIso, IotDataMapper.Transform("epoch"));
        Assert.Equal(IotTransforms.FahrenheitToCelsius, IotDataMapper.Transform("°F → °C"));
        Assert.Equal(IotTransforms.None, IotDataMapper.Transform(null));
        Assert.Equal("", IotDataMapper.Transform("Reverse"));
    }

    [Fact]
    public void The_screen_mapping_turns_a_payload_into_a_reading()
    {
        var mappings = ScreenMapping();
        Assert.Empty(IotDataMapper.Check(mappings));
        Assert.All(mappings, m => Assert.False(string.IsNullOrEmpty(m.Id)));

        var payload = JsonSerializer.SerializeToElement(new
        {
            device = new { serial = "dev-env-3001", ts = 1764576000 }, payload = new { temp_c = 23.6, rh = 48, batt_mv = 3600 }, person = new { id = "emp-7" }
        });
        var mapped = IotDataMapper.Map(payload, mappings, v => v.Equals("emp-7", StringComparison.OrdinalIgnoreCase) ? "EMP-0007" : null);
        Assert.Empty(mapped.Warnings);
        var message = mapped.Message;
        Assert.Equal("DEV-ENV-3001", message.DeviceKey);                                  // Asset.Serial Number, Uppercase
        Assert.Equal("2025-12-01T08:00:00.0000000Z", message.Timestamp!.Value.GetString()); // Epoch → ISO 8601
        Assert.Equal(23.6, message.Values!["temperature"].GetDouble());
        Assert.Equal(48, message.Values["humidity"].GetDouble());
        Assert.Equal(50, message.Values["battery"].GetDouble());                          // 3600 mV between 3000 and 4200
        Assert.Equal("EMP-0007", message.Values["employee_id"].GetString());              // Lookup in the employee master

        var unknownPerson = IotDataMapper.Map(payload, mappings, _ => null);
        Assert.False(unknownPerson.Message.Values!.ContainsKey("employee_id"));
        Assert.Contains(unknownPerson.Warnings, w => w.Contains("employee master"));

        var partial = IotDataMapper.Map(JsonSerializer.SerializeToElement(new { payload = new { rh = "wet" } }), mappings);
        Assert.Null(partial.Message.DeviceKey);
        Assert.Contains(partial.Warnings, w => w.Contains("No device ID"));
    }

    [Fact]
    public void Paths_reach_into_arrays_and_transforms_convert()
    {
        var payload = JsonSerializer.SerializeToElement(new { rx = new[] { new { rssi = -97 } }, state = "OPEN", temp_f = 212, power = 1534, code = "a" });
        Assert.True(IotDataMapper.TryGet(payload, "rx[0].rssi", out var rssi));
        Assert.Equal(-97, rssi.GetInt32());
        Assert.True(IotDataMapper.TryGet(payload, "rx.0.rssi", out _));
        Assert.False(IotDataMapper.TryGet(payload, "rx[3].rssi", out _));

        Assert.True(Apply("state", "Telemetry.Door Open", IotTransforms.Boolean)!.Value.GetBoolean());
        Assert.Equal(100, Apply("temp_f", "Telemetry.Temperature (°C)", IotTransforms.FahrenheitToCelsius)!.Value.GetDouble());
        Assert.Equal(153.4, Apply("power", "Telemetry.Power (kW)", IotTransforms.Scale, new IotTransformOptions { Factor = 0.1 })!.Value.GetDouble());
        Assert.Equal("Zone A", Apply("code", "Telemetry.Zone", IotTransforms.Lookup, new IotTransformOptions { Table = new() { ["A"] = "Zone A" } })!.Value.GetString());
        Assert.Null(Apply("state", "Telemetry.Level (%)", IotTransforms.MillivoltsToPercent));

        JsonElement? Apply(string source, string field, string transform, IotTransformOptions? options = null)
        {
            var mapping = new IotFieldMapping { SourceField = source, PlatformField = field, Transform = transform, Options = options };
            IotDataMapper.TryGet(payload, source, out var value);
            return IotDataMapper.Apply(mapping, IotDataMapper.Target(field, out _)!, value, null, out _);
        }
    }

    [Fact]
    public void A_table_needs_a_device_identity_and_no_field_twice()
    {
        var errors = IotDataMapper.Check(
        [
            new IotFieldMapping { SourceField = "t", PlatformField = "Telemetry.Temperature (°C)" },
            new IotFieldMapping { SourceField = "t2", PlatformField = "Telemetry.Temperature" },
            new IotFieldMapping { SourceField = "bad path!", PlatformField = "Telemetry.Humidity", Transform = "Reverse" },
            new IotFieldMapping { SourceField = "s", PlatformField = "Telemetry.Power", Transform = IotTransforms.Scale }
        ]);
        Assert.Contains("Mappings", errors.Keys);                                  // no Device.Device ID / Asset.Serial Number
        Assert.Contains(errors["Mappings[1]"], e => e.Contains("more than once"));
        Assert.Equal(2, errors["Mappings[2]"].Length);                              // path and transform
        Assert.Contains(errors["Mappings[3]"], e => e.Contains("Factor"));
    }

    [Fact]
    public void Onboarded_devices_declare_metrics_from_the_mapping()
    {
        var metrics = IotDataMapper.MetricsOf(ScreenMapping()).ToDictionary(m => m.Key);
        Assert.Equal(("°C", IotDataTypes.Number), (metrics["temperature"].Unit, metrics["temperature"].DataType));
        Assert.Equal((0d, 100d), (metrics["battery"].MinValid!.Value, metrics["battery"].MaxValid!.Value));
        Assert.Equal(IotDataTypes.Text, metrics["employee_id"].DataType);
        Assert.Equal("28.4M", IotOverviewService.Compact(28_400_000));
        Assert.Equal("12,540", IotOverviewService.Compact(12_540));
        Assert.Equal(98.7, IotOverviewService.Health(987, 13));
        Assert.Null(IotOverviewService.Health(0, 0));
    }
}

/// <summary>Raw payloads through an integration's mapping, the overview figures and Integration Logs.</summary>
[Collection(MongoCollection.Name)]
public sealed class IotIntegrationScreenTests(MongoFixture mongo)
{
    [Fact]
    public async Task Raw_payloads_are_mapped_processed_and_counted_in_the_overview()
    {
        var engine = await CreateAsync(mongo);
        var (connection, key) = await engine.ConnectionAsync();
        var mappings = IotConnectors.MappingsOf(IotConnectors.Find("environmental-sensor")!);
        Assert.Empty(IotDataMapper.Check(mappings));
        await engine.Connections.SetMappingsAsync(connection.Id, mappings, "environmental-sensor", "tester", T0);
        connection = (await engine.Connections.GetByIdAsync(connection.Id))!;
        await engine.Database.GetCollection<BsonDocument>(IotPeopleDirectory.Collection)
            .InsertOneAsync(new BsonDocument { ["employee_id"] = "EMP-1001", ["email"] = "ravi@example.com", ["is_deleted"] = false });

        var device = await engine.Devices.CreateAsync(new IotDevice
        {
            Number = "IOD-00001", DeviceKey = "DEV-ENV-3001", Name = "Cold room sensor", DeviceType = "Environmental Sensor", ConnectionId = connection.Id,
            ConnectionCode = connection.Code, Status = IotDeviceStatus.Active, OfflineAfterMinutes = 15, Metrics = IotDataMapper.MetricsOf(mappings),
            AcceptUndeclaredMetrics = true
        });

        var mapper = new IotMappingService(new IotPeopleDirectory(engine.Database));
        var ts = new DateTimeOffset(T0.AddMinutes(-1)).ToUnixTimeSeconds();
        var body = JsonSerializer.SerializeToElement(new object[]
        {
            new { device = new { serial = "dev-env-3001", ts }, payload = new { temp_c = 4.2, rh = 61, batt_mv = 4200 }, person = new { id = "ravi@example.com" } },
            new { device = new { serial = "dev-env-9999", ts }, payload = new { temp_c = 5.0 } }
        });
        var (messages, warnings) = await mapper.MapAsync(null, connection.Mappings, IotMappingService.PayloadsOf(body), default);
        var result = await engine.Ingest.ProcessAsync(connection, messages, default);
        Assert.Equal((2, 1, 1), (result.Received, result.Accepted, result.Rejected));
        Assert.Single(warnings);                                                   // the second payload lacks rh, batt_mv and person.id

        var reloaded = await engine.ReloadAsync(device);
        Assert.Equal(4.2, reloaded.LastValues["temperature"].Number);
        Assert.Equal(100, reloaded.LastValues["battery"].Number);
        Assert.Equal("EMP-1001", reloaded.LastValues["employee_id"].Text);

        var logs = new IotIntegrationLogRepository(engine.Database);
        var settingsRepository = new IotClientSettingsRepository(engine.Database);
        await logs.CreateIndexesAsync();
        await settingsRepository.CreateIndexesAsync();
        var logger = new IotIntegrationLogger(logs, settingsRepository);
        await logger.IngestAsync(connection, result, warnings.Count, default);
        var (entries, total) = await logs.SearchAsync(new IotLogQuery(null, connection.Id), 0, 10);
        Assert.Equal(1, total);
        Assert.Equal((IotLogKinds.Ingest, IotLogLevels.Warning), (entries[0].Kind, entries[0].Level));
        Assert.Contains("1 of 2 message(s) rejected", entries[0].Message);

        // Logging batch warnings can be switched off per client.
        await settingsRepository.SaveAsync(new IotClientSettings { LogIngestWarnings = false });
        await logger.IngestAsync(connection, result, warnings.Count, default);
        Assert.Equal(1, (await logs.SearchAsync(new IotLogQuery(null), 0, 10)).Total);

        var overview = new IotOverviewService(engine.Connections, engine.Devices, engine.Events, engine.Readings, engine.Rejections,
            new IotSettingsService(settingsRepository, engine.Settings), engine.Clock);
        var (summary, integrations) = await overview.GetAsync(null, default);
        Assert.Equal((1L, 1L, 1L, 1L), (summary.TotalIntegrations, summary.ConnectedDevices, summary.DataIngestion24h, summary.Rejected24h));
        Assert.Equal(50, summary.IntegrationHealthPercent);
        var row = Assert.Single(integrations);
        Assert.Equal((6, 1L, "Degraded"), (row.Mappings, row.Online, row.Health));
    }

    [Fact]
    public async Task Settings_are_one_document_per_client_over_the_service_defaults()
    {
        var engine = await CreateAsync(mongo);
        var repository = new IotClientSettingsRepository(engine.Database);
        await repository.CreateIndexesAsync();
        var service = new IotSettingsService(repository, engine.Settings);
        var defaults = await service.GetAsync("client-a", default);
        Assert.Equal((engine.Settings.DefaultOfflineAfterMinutes, 98d, true), (defaults.DefaultOfflineAfterMinutes!.Value, defaults.HealthTargetPercent, defaults.MetricsFromMapping));

        defaults.HealthTargetPercent = 95;
        await service.SaveAsync(defaults, default);
        var again = await service.GetAsync("client-a", default);
        again.OnboardAsPending = true;
        await service.SaveAsync(again, default);
        Assert.Equal(1, await engine.Database.GetCollection<BsonDocument>(IotClientSettingsRepository.CollectionName).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
        var saved = await service.GetAsync("client-a", default);
        Assert.Equal((95d, true), (saved.HealthTargetPercent, saved.OnboardAsPending));
        Assert.Equal(98, (await service.GetAsync("client-b", default)).HealthTargetPercent);
    }
}
