using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Tracking.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Tracking.Api.Alerts;

/// <summary>
/// "Device Offline" / "Device Back Online" alerts for registered gateways and repeaters, through the normal alert pipeline
/// (IoTAlert → web bell / toast / sound / desktop push / Active Alerts and the mobile alerts feed).
/// A device is watched while it is registered (IoTDevice, not deleted, not Inactive), plotted on a floor plan zone (an unplotted
/// or removed device is ignored) and, when Alerts:DeviceOffline:DeviceIds is set, listed there. Its last seen time is the shared
/// DeviceStatusReader rule (newest reading of the device itself, a repeater also by its beacon). No data for more than
/// Alerts:DeviceOffline:OfflineMinutes (default 2) raises ONE Critical alert per device (none while one is still unresolved, and
/// not again within CooldownMinutes of the last one); data coming back resolves it and raises one Info "Device Back Online"
/// alert (in-app toast only). A device that is unplotted / deactivated while offline has its alert resolved quietly.
/// Channels and sound come from two system rules per client / tenant that this engine creates (hidden from the Rule Builder).
/// Separate from <see cref="ZoneGeofenceEngine"/>; never touches tag locating or the worker.
/// </summary>
public sealed class DeviceOfflineEngine(
    IMongoDatabase database,
    AlertNotifications notifications,
    ISequenceGenerator sequenceGenerator,
    IConfiguration configuration,
    ILogger<DeviceOfflineEngine> logger) : BackgroundService
{
    public const string EventOffline = "Device Offline";
    public const string EventOnline = "Device Back Online";
    private const string EngineUser = "Device offline engine";
    private static readonly string[] InactiveStatuses = ["inactive", "decommissioned", "retired", "disabled"];

    private IConfigurationSection Section => configuration.GetSection("Alerts:DeviceOffline");
    private TimeSpan Threshold => TimeSpan.FromMinutes(Math.Max(0.5, Section.GetValue("OfflineMinutes", 2.0)));
    private TimeSpan Cooldown => TimeSpan.FromMinutes(Math.Max(0, Section.GetValue("CooldownMinutes", 2.0)));
    private TimeSpan Tick => TimeSpan.FromSeconds(Math.Max(5, Section.GetValue("TickSeconds", 15)));

    private IMongoCollection<IoTAlert> Alerts => database.GetCollection<IoTAlert>("IoTAlert");
    private IMongoCollection<AlertRule> Rules => database.GetCollection<AlertRule>("AlertRule");
    private readonly Dictionary<string, AlertRule> _rules = [];

    private sealed record Device(string Id, string Key, string Name, string Type, string? ClientId, string? TenantId, string ZoneGeofenceId, string ZoneLabel);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Section.GetValue("Enabled", true))
        {
            logger.LogInformation("Device offline engine is disabled (Alerts:DeviceOffline:Enabled=false)");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Device offline engine pass failed");
            }

            await Task.Delay(Tick, stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var watched = await WatchedDevicesAsync(ct);
        var status = watched.Count == 0 ? [] : await new DeviceStatusReader(database).GetAsync(watched.Keys, ct, now);

        var open = (await Alerts.Find(a => a.EventType == EventOffline && !a.IsDeleted && IoTAlertStatus.Unresolved.Contains(a.Status!)).ToListAsync(ct))
            .Where(a => !string.IsNullOrWhiteSpace(a.DeviceId))
            .GroupBy(a => DeviceStatusReader.Normalize(a.DeviceId!))
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var (key, device) in watched)
        {
            var seen = status.TryGetValue(key, out var s) ? s.LastSeen : null;
            if (seen is null)
            {
                continue; // never heard: nothing to say "offline since"
            }

            var silent = now - seen.Value;
            if (silent > Threshold)
            {
                if (!open.ContainsKey(key) && !await InCooldownAsync(device, now, ct))
                {
                    await RaiseOfflineAsync(device, seen.Value, silent, now, ct);
                }
            }
            else if (open.TryGetValue(key, out var alerts))
            {
                await ResolveAsync(alerts, now, "Data received again", ct);
                await RaiseOnlineAsync(device, seen.Value, now, ct);
            }
        }

        // Alerts of devices that are no longer watched (unplotted, removed, deactivated, out of scope): resolved quietly
        foreach (var (_, alerts) in open.Where(o => !watched.ContainsKey(o.Key)))
        {
            await ResolveAsync(alerts, now, "Device is no longer monitored (unplotted, removed or inactive)", ct);
        }
    }

    /// <summary>Registered, active, plotted devices in scope, keyed by normalized device id.</summary>
    private async Task<Dictionary<string, Device>> WatchedDevicesAsync(CancellationToken ct)
    {
        var scope = Section.GetSection("DeviceIds").Get<string[]>()?.Select(DeviceStatusReader.Normalize).ToHashSet() ?? [];
        var repeaters = RepeaterDevices.Load(configuration);

        var plots = await database.GetCollection<BsonDocument>("maps_plots")
            .Find(new BsonDocument { { "kind", "device" }, { "is_deleted", new BsonDocument("$ne", true) }, { "zone_id", new BsonDocument("$nin", new BsonArray { BsonNull.Value, "" }) } })
            .ToListAsync(ct);
        var plotByKey = new Dictionary<string, BsonDocument>(StringComparer.Ordinal);
        foreach (var plot in plots)
        {
            var id = Text(plot, "device_id") ?? Text(plot, "item_id");
            if (id is not null)
            {
                plotByKey.TryAdd(DeviceStatusReader.Normalize(id), plot);
            }
        }

        var zoneNames = await ZoneNames.GetAsync(database, ct);
        var devices = await database.GetCollection<BsonDocument>("IoTDevice").Find(new BsonDocument("is_deleted", new BsonDocument("$ne", true))).ToListAsync(ct);
        var result = new Dictionary<string, Device>(StringComparer.Ordinal);
        foreach (var row in devices)
        {
            var id = Text(row, "device_id");
            if (id is null)
            {
                continue;
            }

            var key = DeviceStatusReader.Normalize(id);
            if (!plotByKey.TryGetValue(key, out var plot) || (scope.Count > 0 && !scope.Contains(key))
                || InactiveStatuses.Contains((Text(row, "status") ?? string.Empty).ToLowerInvariant()))
            {
                continue;
            }

            var zoneId = Text(plot, "zone_id")!;
            var location = plot.TryGetValue("location", out var loc) && loc.IsBsonDocument ? loc.AsBsonDocument : null;
            var zone = zoneNames.Resolve(zoneId, Text(plot, "zone_name")) ?? zoneId;
            var floor = Text(location, "floor_name");
            var type = repeaters.Contains(key) || (Text(row, "device_type") ?? string.Empty).Contains("repeater", StringComparison.OrdinalIgnoreCase) ? "Repeater" : "Gateway";
            result[key] = new Device(id, key, Text(row, "device_name") ?? id, type, Text(row, "client_id"), Text(row, "tenant_id"),
                AlertNotifyDefaults.MapZonePrefix + zoneId, floor is null ? zone : $"{zone} · {floor}");
        }

        return result;
    }

    private async Task<bool> InCooldownAsync(Device device, DateTime now, CancellationToken ct)
    {
        if (Cooldown <= TimeSpan.Zero)
        {
            return false;
        }

        var since = now - Cooldown;
        var id = device.Id;
        return await Alerts.Find(a => a.EventType == EventOffline && a.DeviceId == id && a.RaisedAt >= since && !a.IsDeleted).AnyAsync(ct);
    }

    private async Task RaiseOfflineAsync(Device device, DateTime seen, TimeSpan silent, DateTime now, CancellationToken ct)
    {
        var minutes = Math.Max(1, (int)Math.Round(silent.TotalMinutes));
        var message = $"{device.Name} ({device.Id}, {device.Type.ToLowerInvariant()}) offline since {Local(seen, TimeZoneOf()):HH:mm} – last seen {minutes} min ago";
        await InsertAsync(device, EventOffline, AlertRuleTrigger.DeviceOffline, message, (int)silent.TotalSeconds, now, ct);
    }

    private async Task RaiseOnlineAsync(Device device, DateTime seen, DateTime now, CancellationToken ct)
    {
        var message = $"{device.Name} ({device.Id}, {device.Type.ToLowerInvariant()}) is back online – data received at {Local(seen, TimeZoneOf()):HH:mm}";
        await InsertAsync(device, EventOnline, AlertRuleTrigger.DeviceOnline, message, null, now, ct);
    }

    private async Task InsertAsync(Device device, string eventType, string trigger, string message, int? durationSeconds, DateTime now, CancellationToken ct)
    {
        var rule = await RuleAsync(trigger, device.ClientId, device.TenantId, ct);
        var next = await sequenceGenerator.GetNextValueAsync("IoTAlert", ct);
        var alert = new IoTAlert
        {
            Id = ObjectId.GenerateNewId().ToString(),
            AlertId = $"AL{next:D6}",
            RaisedAt = now,
            AssetRegistrationId = null, // device alerts have no asset
            AssetName = device.Name,
            DeviceId = device.Id,
            EventType = eventType,
            Severity = trigger == AlertRuleTrigger.DeviceOffline ? IoTAlertSeverity.Critical : IoTAlertSeverity.Info,
            RuleSeverity = rule.Severity,
            Message = message,
            AlertRuleId = rule.Id,
            GeofenceId = device.ZoneGeofenceId,
            GeofenceName = device.ZoneLabel,
            DurationSeconds = durationSeconds,
            Status = IoTAlertStatus.Open,
            History = [new IoTAlertHistoryEntry { At = now, By = EngineUser, Action = "Raised", Note = $"{device.Type} {device.Id}" }],
            CreatedBy = EngineUser,
            CreatedAt = now,
            ClientId = device.ClientId,
            TenantId = device.TenantId,
            IsDeleted = false
        };

        await Alerts.InsertOneAsync(alert, cancellationToken: ct);
        await notifications.ScheduleAsync(alert, rule, ct);
        logger.LogInformation("{AlertId} {EventType}: {Message}", alert.AlertId, eventType, message);
    }

    private async Task ResolveAsync(List<IoTAlert> alerts, DateTime now, string note, CancellationToken ct)
    {
        var ids = alerts.Select(a => a.Id).ToList();
        await Alerts.UpdateManyAsync(
            a => ids.Contains(a.Id),
            Builders<IoTAlert>.Update
                .Set(a => a.Status, IoTAlertStatus.Resolved)
                .Set(a => a.ResolvedAt, now)
                .Set(a => a.ResolvedBy, EngineUser)
                .Set(a => a.UpdatedAt, now)
                .Push(a => a.History, new IoTAlertHistoryEntry { At = now, By = EngineUser, Action = "Auto-resolved", Note = note }),
            cancellationToken: ct);
    }

    /// <summary>The system rule of a trigger for a client / tenant, created on first use (channels and sound of the device alerts).</summary>
    private async Task<AlertRule> RuleAsync(string trigger, string? clientId, string? tenantId, CancellationToken ct)
    {
        var cacheKey = $"{trigger}|{clientId}|{tenantId}";
        if (_rules.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var existing = await Rules.Find(r => r.Trigger == trigger && r.ClientId == clientId && r.TenantId == tenantId && !r.IsDeleted).FirstOrDefaultAsync(ct);
        if (existing is null)
        {
            var offline = trigger == AlertRuleTrigger.DeviceOffline;
            var now = DateTime.UtcNow;
            existing = new AlertRule
            {
                Id = ObjectId.GenerateNewId().ToString(),
                Name = offline ? "Device Offline (system)" : "Device Back Online (system)",
                GeofenceId = "device:all",
                GeofenceName = "All devices",
                Trigger = trigger,
                Severity = offline ? AlertRuleSeverity.Critical : AlertRuleSeverity.Informational,
                AssetGroup = "All devices",
                Condition = AlertRuleCondition.AllHours,
                CreateAlert = true,
                // offline: toast + desktop push + sound; back online: in-app toast only (no push, no sound)
                NotificationChannels = offline ? [AlertNotificationChannel.InApp, AlertNotificationChannel.Push] : [AlertNotificationChannel.InApp],
                NotifySound = offline,
                NotifyIntervalSeconds = AlertNotifyDefaults.IntervalSeconds,
                NotifyRepeat = AlertNotifyDefaults.Repeat,
                Description = "Created by the Device Offline engine (Alerts:DeviceOffline:*).",
                Status = AlertRuleStatus.Active,
                CreatedBy = EngineUser,
                CreatedAt = now,
                ClientId = clientId,
                TenantId = tenantId
            };
            await Rules.InsertOneAsync(existing, cancellationToken: ct);
        }

        return _rules[cacheKey] = existing;
    }

    private TimeZoneInfo TimeZoneOf()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(Section["TimeZone"] ?? "Asia/Kolkata");
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private static DateTime Local(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);

    private static string? Text(BsonDocument? document, string name)
    {
        if (document is null || !document.TryGetValue(name, out var value) || value.IsBsonNull)
        {
            return null;
        }

        var text = value.ToString()?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }
}
