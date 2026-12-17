using System.Globalization;
using System.Text.Json;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine.DataProcessing;

/// <param name="Timestamp">ISO 8601 text, or Unix time in seconds or milliseconds; none: when it arrived.</param>
/// <param name="Values">Metric key → number, true / false or text.</param>
public sealed record IotIngestMessage(string? DeviceKey, string? MessageId, JsonElement? Timestamp, Dictionary<string, JsonElement>? Values);

/// <summary>One message (DeviceKey, Values, …) or a batch in <see cref="Messages"/>.</summary>
public sealed record IotIngestRequest(
    string? DeviceKey, string? MessageId, JsonElement? Timestamp, Dictionary<string, JsonElement>? Values, List<IotIngestMessage>? Messages);

public sealed record IotIngestRejection(int Index, string? DeviceKey, string? MessageId, string Reason, string? Detail);

public sealed record IotIngestResult(
    int Received, int Accepted, int Duplicates, int Rejected, int EventsRaised, IReadOnlyList<string> DevicesRegistered, IReadOnlyList<IotIngestRejection> Rejections);

/// <summary>
/// Data Processing: the ingest pipeline. A connection (by its key) sends messages; each is matched to its device
/// (unknown devices are registered as Pending when the connection allows it), checked, its values processed
/// (<see cref="IotValueProcessor"/>) and saved once per message id. Then each device's latest values, last contact and
/// connectivity are updated, a device that was offline comes back online (closing its Offline events) and the threshold
/// rules run over the new readings (<see cref="IotEventService"/>). Messages that can't be processed are kept a while
/// with the reason.
/// </summary>
public sealed class IotIngestService(
    IotConnectionRepository connections,
    IotDeviceRepository devices,
    IotReadingRepository readings,
    IotRejectionRepository rejections,
    IotEventRuleRepository rules,
    IotEventService eventService,
    IotNumbers numbers,
    IotEngineSettings settings,
    ILogger<IotIngestService>? logger = null,
    TimeProvider? clock = null,
    IotIntegrationLogger? integrationLog = null)
{
    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>Messages sent with a connection key (POST /api/iot-engine/ingest).</summary>
    public async Task<IotIngestResult> IngestAsync(string? key, IotIngestRequest request, CancellationToken cancellationToken)
    {
        var connection = await AuthenticateAsync(key, cancellationToken);
        var result = await ProcessAsync(connection, MessagesOf(request), cancellationToken);
        if (integrationLog is not null) await integrationLog.IngestAsync(connection, result, 0, cancellationToken);
        return result;
    }

    /// <summary>The active connection whose key this is; 401 / 403 otherwise.</summary>
    public async Task<IotConnection> AuthenticateAsync(string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key) || await connections.GetByKeyHashAsync(IotKeys.Hash(key), cancellationToken) is not { } connection)
        {
            throw new PlatformException(StatusCodes.Status401Unauthorized, $"Send a valid connection key in the {IotEngineSettings.KeyHeader} header.");
        }

        if (connection.Status != IotConnectionStatus.Active)
        {
            throw PlatformException.Forbidden($"Connection {connection.Code} is inactive.");
        }

        return connection;
    }

    public static List<IotIngestMessage> MessagesOf(IotIngestRequest request) =>
        request.Messages is { Count: > 0 } batch ? batch
        : request.DeviceKey is not null || request.Values is not null ? [new IotIngestMessage(request.DeviceKey, request.MessageId, request.Timestamp, request.Values)]
        : [];

    /// <summary>Processes messages that arrived through <paramref name="connection"/>.</summary>
    public async Task<IotIngestResult> ProcessAsync(IotConnection connection, IReadOnlyList<IotIngestMessage> messages, CancellationToken cancellationToken)
    {
        if (messages.Count == 0)
        {
            throw PlatformException.Invalid("Send a message (deviceKey, values) or a list of them in messages.");
        }

        if (messages.Count > settings.MaxBatchSize)
        {
            throw new PlatformException(StatusCodes.Status413PayloadTooLarge, $"Send at most {settings.MaxBatchSize} messages at a time.");
        }

        var now = Now();
        var known = await devices.GetByKeysAsync(connection.Id, messages.Select(m => m.DeviceKey).OfType<string>().Where(k => k.Trim().Length is > 0 and <= 100), cancellationToken);
        var registered = await RegisterUnknownAsync(connection, messages, known, now, cancellationToken);

        var rejected = new List<(int Index, IotIngestMessage Message, string Reason, string? Detail)>();
        var accepted = new List<(IotDevice Device, IotReading Reading)>();
        var seen = new Dictionary<string, IotDevice>();
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            var deviceKey = message.DeviceKey?.Trim();
            if (string.IsNullOrEmpty(deviceKey) || deviceKey.Length > 100)
            {
                rejected.Add((index, message, IotRejectionReasons.InvalidMessage, "deviceKey is required (at most 100 characters)."));
                continue;
            }

            if (!known.TryGetValue(deviceKey.ToLowerInvariant(), out var device))
            {
                rejected.Add((index, message, IotRejectionReasons.UnknownDevice, $"No device {deviceKey} on connection {connection.Code}."));
                continue;
            }

            if (device.Status != IotDeviceStatus.Active)
            {
                seen.TryAdd(device.Id, device);
                rejected.Add((index, message, device.Status == IotDeviceStatus.Pending ? IotRejectionReasons.DevicePending : IotRejectionReasons.DeviceInactive,
                    device.Status == IotDeviceStatus.Pending ? $"{device.Number} awaits approval." : $"{device.Number} is {device.Status?.ToLowerInvariant()}."));
                continue;
            }

            if (message.Values is not { Count: > 0 } values || values.Count > settings.MaxValuesPerMessage)
            {
                rejected.Add((index, message, IotRejectionReasons.InvalidMessage, $"Send 1 to {settings.MaxValuesPerMessage} values."));
                continue;
            }

            if (!TryTimestamp(message.Timestamp, now, out var timestamp))
            {
                rejected.Add((index, message, IotRejectionReasons.InvalidMessage, "timestamp is ISO 8601 text or Unix time (seconds or milliseconds)."));
                continue;
            }

            if (timestamp > now.AddMinutes(settings.MaxClockSkewMinutes))
            {
                rejected.Add((index, message, IotRejectionReasons.FutureTimestamp, $"{timestamp:yyyy-MM-dd HH:mm:ss} UTC is ahead of the server; check the device clock."));
                continue;
            }

            var processed = values.Select(v => IotValueProcessor.Process(v.Key, v.Value, device)).OfType<IotReadingValue>().ToList();
            if (processed.Count == 0)
            {
                rejected.Add((index, message, IotRejectionReasons.InvalidMessage, "Every value was null."));
                continue;
            }

            var messageId = message.MessageId?.Trim();
            accepted.Add((device, new IotReading
            {
                Id = MongoObjectId.Create(), ClientId = device.ClientId, DeviceId = device.Id, DeviceNumber = device.Number, DeviceKey = device.DeviceKey,
                ConnectionId = connection.Id, AssetId = device.AssetId, MessageId = string.IsNullOrEmpty(messageId) ? null : messageId.Length > 100 ? messageId[..100] : messageId,
                Timestamp = timestamp, ReceivedAt = now, Values = processed
            }));
        }

        // Save: a message id already kept for the device is a duplicate (a retry), not an error.
        var saved = new List<(IotDevice Device, IotReading Reading)>();
        var duplicates = 0;
        foreach (var item in accepted)
        {
            if (await readings.TryInsertAsync(item.Reading, cancellationToken)) saved.Add(item);
            else duplicates++;
        }

        // Devices: contact, latest values, connectivity; then the rules.
        var eventsRaised = 0;
        IReadOnlyList<IotEventRule> thresholdRules = saved.Count == 0 ? [] : await rules.ActiveAsync(connection.ClientId, IotRuleKinds.Threshold, cancellationToken);
        foreach (var group in accepted.GroupBy(a => a.Device.Id))
        {
            var device = group.First().Device;
            var mine = saved.Where(s => s.Device.Id == device.Id).Select(s => s.Reading).OrderBy(r => r.Timestamp).ToList();
            var before = await devices.RecordTrafficAsync(
                new IotDeviceTraffic(device.Id, now, now.AddMinutes(device.OfflineAfterMinutes), mine.Count, NewLatestValues(device, mine)), cancellationToken);
            if (before?.Connectivity == IotConnectivity.Offline)
            {
                await eventService.DeviceOnlineAsync(device, now, cancellationToken);
            }

            if (mine.Count > 0 && thresholdRules.Count > 0)
            {
                eventsRaised += (await eventService.EvaluateAsync(device, mine, thresholdRules, cancellationToken)).Count;
            }
        }

        foreach (var device in seen.Values)
        {
            await devices.TouchAsync(device.Id, now, cancellationToken);
        }

        await rejections.AddManyAsync(rejected.Select(r => new IotRejectedMessage
        {
            ClientId = connection.ClientId, ConnectionId = connection.Id, ConnectionCode = connection.Code, DeviceKey = Cut(r.Message.DeviceKey?.Trim(), 100),
            MessageId = Cut(r.Message.MessageId?.Trim(), 100), Reason = r.Reason, Detail = r.Detail, Payload = Cut(JsonSerializer.Serialize(r.Message, PayloadJson), 4000),
            ReceivedAt = now
        }).ToList(), cancellationToken);
        await connections.RecordTrafficAsync(connection.Id, saved.Count + duplicates, rejected.Count, now, cancellationToken);

        if (rejected.Count > 0)
        {
            logger?.LogInformation("IoT ingest {Connection}: {Accepted} accepted, {Rejected} rejected.", connection.Code, saved.Count, rejected.Count);
        }

        return new IotIngestResult(messages.Count, saved.Count, duplicates, rejected.Count, eventsRaised, registered,
            rejected.Select(r => new IotIngestRejection(r.Index, r.Message.DeviceKey, r.Message.MessageId, r.Reason, r.Detail)).ToList());
    }

    /// <summary>Good values newer than what the device shows, per metric.</summary>
    public static Dictionary<string, IotLatestValue> NewLatestValues(IotDevice device, IEnumerable<IotReading> newReadings)
    {
        var latest = new Dictionary<string, IotLatestValue>(StringComparer.Ordinal);
        foreach (var reading in newReadings)
        {
            foreach (var value in reading.Values.Where(v => v.Quality == IotQualities.Good && IotText.IsMetricKey(v.Key)))
            {
                var current = latest.TryGetValue(value.Key, out var mine) ? mine : device.LastValues.GetValueOrDefault(value.Key);
                if (current is null || reading.Timestamp >= current.At)
                {
                    latest[value.Key] = new IotLatestValue { Number = value.Number, Flag = value.Flag, Text = value.Text, Unit = value.Unit, At = reading.Timestamp };
                }
            }
        }

        return latest;
    }

    public static bool TryTimestamp(JsonElement? value, DateTime now, out DateTime timestamp)
    {
        timestamp = now;
        switch (value?.ValueKind)
        {
            case null or JsonValueKind.Null or JsonValueKind.Undefined:
                return true;
            case JsonValueKind.Number when value.Value.TryGetDouble(out var unix) && unix > 0:
                var ms = unix > 100_000_000_000 ? unix : unix * 1000;   // seconds until the year 5138
                if (ms > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) return false;
                timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)ms).UtcDateTime;
                return true;
            case JsonValueKind.String when DateTimeOffset.TryParse(value.Value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed):
                timestamp = parsed.UtcDateTime;
                return true;
            default:
                return false;
        }
    }

    private async Task<List<string>> RegisterUnknownAsync(
        IotConnection connection, IReadOnlyList<IotIngestMessage> messages, Dictionary<string, IotDevice> known, DateTime now, CancellationToken cancellationToken)
    {
        var added = new List<string>();
        if (!connection.AutoRegister)
        {
            return added;
        }

        var unknown = messages.Select(m => m.DeviceKey?.Trim()).OfType<string>().Where(k => k.Length is > 0 and <= 100 && !known.ContainsKey(k.ToLowerInvariant()))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();   // a flood of new keys shouldn't create a flood of devices
        foreach (var deviceKey in unknown)
        {
            var device = new IotDevice
            {
                Number = await numbers.DeviceAsync(connection.ClientId, cancellationToken), DeviceKey = deviceKey, Name = deviceKey,
                DeviceType = connection.DefaultDeviceType ?? "Unspecified", ConnectionId = connection.Id, ConnectionCode = connection.Code, SiteId = connection.SiteId,
                OfflineAfterMinutes = settings.DefaultOfflineAfterMinutes, Status = IotDeviceStatus.Pending, RegisteredVia = IotRegisteredVia.AutoRegistered, ClientId = connection.ClientId, TenantId = connection.TenantId,
                CreatedAt = now, CreatedBy = $"connection {connection.Code}"
            };
            try
            {
                await devices.CreateAsync(device, cancellationToken);
                added.Add(device.Number);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                // Registered by a parallel batch.
                if ((await devices.GetByKeysAsync(connection.Id, [deviceKey], cancellationToken)).Values.FirstOrDefault() is not { } existing) continue;
                device = existing;
            }

            known[deviceKey.ToLowerInvariant()] = device;
        }

        return added;
    }

    private static string? Cut(string? text, int max) => text is null ? null : text.Length > max ? text[..max] : text;
}
