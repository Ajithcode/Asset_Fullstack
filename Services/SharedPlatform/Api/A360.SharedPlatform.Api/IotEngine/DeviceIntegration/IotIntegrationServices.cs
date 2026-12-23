using System.Globalization;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine.DeviceIntegration;

/// <summary>Writes Integration Logs. A log that can't be written never fails what it describes.</summary>
public sealed class IotIntegrationLogger(IotIntegrationLogRepository logs, IotClientSettingsRepository settings, ILogger<IotIntegrationLogger>? logger = null)
{
    public async Task WriteAsync(IotIntegrationLog entry, CancellationToken cancellationToken)
    {
        try
        {
            if (!Keeps((await settings.GetAsync(entry.ClientId, cancellationToken))?.LogLevel, entry.Level)) return;
            entry.At = entry.At == default ? DateTime.UtcNow : entry.At;
            entry.Message = entry.Message.Length > 500 ? entry.Message[..500] : entry.Message;
            entry.Detail = entry.Detail is { Length: > 4000 } detail ? detail[..4000] : entry.Detail;
            await logs.AddAsync(entry, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger?.LogWarning(exception, "IoT integration log not written: {Message}", entry.Message);
        }
    }

    /// <summary>Whether a client that keeps entries from <paramref name="lowest"/> up keeps this one.</summary>
    public static bool Keeps(string? lowest, string level) => Array.IndexOf(IotLogLevels.All, level) >= Array.IndexOf(IotLogLevels.All, lowest ?? IotLogLevels.Info);

    public Task ConnectionAsync(IotConnection connection, string action, string? actor, CancellationToken cancellationToken, string level = IotLogLevels.Info,
        string? detail = null) =>
        WriteAsync(new IotIntegrationLog
        {
            ClientId = connection.ClientId, ConnectionId = connection.Id, ConnectionCode = connection.Code, Kind = IotLogKinds.Integration, Level = level,
            Message = $"{connection.Code} {connection.Name}: {action}", Detail = detail, Actor = actor
        }, cancellationToken);

    public Task DeviceAsync(IotDevice device, string action, string? actor, CancellationToken cancellationToken, string kind = IotLogKinds.Device) =>
        WriteAsync(new IotIntegrationLog
        {
            ClientId = device.ClientId, ConnectionId = device.ConnectionId, ConnectionCode = device.ConnectionCode, DeviceId = device.Id, DeviceNumber = device.Number,
            Kind = kind, Level = IotLogLevels.Info, Message = $"{device.Number} {device.Name}: {action}", Actor = actor
        }, cancellationToken);

    /// <summary>A batch that had rejected messages, mapping warnings or devices registering themselves (when the client logs those).</summary>
    public async Task IngestAsync(IotConnection connection, IotIngestResult result, int mappingWarnings, CancellationToken cancellationToken)
    {
        if (result.Rejected == 0 && result.DevicesRegistered.Count == 0 && mappingWarnings == 0) return;
        try
        {
            if ((await settings.GetAsync(connection.ClientId, cancellationToken))?.LogIngestWarnings == false) return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger?.LogWarning(exception, "IoT settings not read for {Connection}", connection.Code);
        }

        var parts = new List<string>();
        if (result.Rejected > 0) parts.Add($"{result.Rejected} of {result.Received} message(s) rejected");
        if (result.DevicesRegistered.Count > 0) parts.Add($"{result.DevicesRegistered.Count} new device(s) waiting for approval ({string.Join(", ", result.DevicesRegistered)})");
        if (mappingWarnings > 0) parts.Add($"{mappingWarnings} mapping warning(s)");
        var reasons = result.Rejections.GroupBy(r => r.Reason).Select(g => $"{g.Key}: {g.Count()} (e.g. {g.First().Detail})");
        await WriteAsync(new IotIntegrationLog
        {
            ClientId = connection.ClientId, ConnectionId = connection.Id, ConnectionCode = connection.Code, Kind = IotLogKinds.Ingest,
            Level = result.Accepted == 0 && result.Rejected > 0 ? IotLogLevels.Error : IotLogLevels.Warning,
            Message = $"{connection.Code}: {string.Join("; ", parts)}", Detail = string.Join("\n", reasons), Received = result.Received, Accepted = result.Accepted,
            Rejected = result.Rejected, Actor = $"connection {connection.Code}"
        }, cancellationToken);
    }
}

/// <summary>Read-only look-up of Master Data › Sites (master_sites) for the Site list.</summary>
public sealed class IotSites(IMongoDatabase database)
{
    public const string Collection = "master_sites";

    public sealed record Site(string Id, string? Code, string Name);

    private static FilterDefinition<BsonDocument> Visible(string? clientId)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId) ? filter : filter & (f.Eq("client_id", clientId) | f.Exists("client_id", false) | f.Eq("client_id", BsonNull.Value));
    }

    private static Site? Of(BsonDocument d)
    {
        string? Text(string field) => d.TryGetValue(field, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString.Trim() : null;
        var name = Text("site_name") ?? Text("code");
        return name is null ? null : new Site(d["_id"].ToString()!, Text("code"), name);
    }

    public async Task<IReadOnlyList<Site>> ListAsync(string? clientId, string? search, int limit, CancellationToken cancellationToken)
    {
        var filter = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(search.Trim()), "i");
            filter &= Builders<BsonDocument>.Filter.Regex("site_name", pattern) | Builders<BsonDocument>.Filter.Regex("code", pattern);
        }

        var documents = await database.GetCollection<BsonDocument>(Collection).Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending("site_name"))
            .Limit(Math.Clamp(limit, 1, 500)).ToListAsync(cancellationToken);
        return documents.Select(Of).OfType<Site>().ToList();
    }

    public async Task<bool> AnyAsync(string? clientId, CancellationToken cancellationToken) =>
        await database.GetCollection<BsonDocument>(Collection).Find(Visible(clientId)).AnyAsync(cancellationToken);

    /// <summary>A site by id, code or name (ignoring case).</summary>
    public async Task<Site?> FindAsync(string value, string? clientId, CancellationToken cancellationToken)
    {
        var f = Builders<BsonDocument>.Filter;
        var text = value.Trim();
        var match = f.Eq("code", text) | f.Eq("site_name", text) | f.Eq("_id", text);
        if (ObjectId.TryParse(text, out var id)) match |= f.Eq("_id", id);
        var document = await database.GetCollection<BsonDocument>(Collection)
            .Find(Visible(clientId) & match, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) }).FirstOrDefaultAsync(cancellationToken);
        return document is null ? null : Of(document);
    }
}

/// <summary>Read-only look-up of People › Employees (master_employees) for People360.Employee ID lookups.</summary>
public sealed class IotPeopleDirectory(IMongoDatabase database)
{
    public const string Collection = "master_employees";

    /// <summary>Value sent (lower case) → employee id, for those found by employee id or email.</summary>
    public async Task<Dictionary<string, string>> ResolveAsync(string? clientId, IReadOnlyCollection<string> values, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var wanted = values.Select(v => v.Trim()).Where(v => v.Length is > 0 and <= 200).Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToList();
        if (wanted.Count == 0) return found;
        var f = Builders<BsonDocument>.Filter;
        var filter = f.Ne("is_deleted", true) & (f.In("employee_id", wanted) | f.In("email", wanted));
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= f.Eq("client_id", clientId) | f.Exists("client_id", false) | f.Eq("client_id", BsonNull.Value);
        var documents = await database.GetCollection<BsonDocument>(Collection)
            .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .Project(Builders<BsonDocument>.Projection.Include("employee_id").Include("email")).ToListAsync(cancellationToken);
        foreach (var document in documents)
        {
            if (!document.TryGetValue("employee_id", out var id) || !id.IsString) continue;
            foreach (var field in new[] { "employee_id", "email" })
            {
                if (document.TryGetValue(field, out var v) && v.IsString && wanted.Contains(v.AsString.Trim(), StringComparer.OrdinalIgnoreCase)) found[v.AsString.Trim()] = id.AsString;
            }
        }

        return found;
    }
}

/// <summary>IoT Engine › Settings: the client's own, over the service defaults.</summary>
public sealed class IotSettingsService(IotClientSettingsRepository repository, IotEngineSettings service)
{
    public async Task<IotClientSettings> GetAsync(string? clientId, CancellationToken cancellationToken)
    {
        var settings = await repository.GetAsync(clientId, cancellationToken) ?? new IotClientSettings { ClientId = clientId };
        settings.DefaultOfflineAfterMinutes ??= service.DefaultOfflineAfterMinutes;
        return settings;
    }

    /// <summary>Saves a client's settings, changed by the caller.</summary>
    public Task<IotClientSettings> SaveForAsync(IotClientSettings settings, PlatformCaller caller, CancellationToken cancellationToken)
    {
        settings.ClientId = caller.ClientId;
        settings.TenantId ??= caller.TenantId;
        settings.CreatedAt ??= DateTime.UtcNow;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = caller.Actor.Name;
        return repository.SaveAsync(settings, cancellationToken);
    }

    public Task<IotClientSettings> SaveAsync(IotClientSettings settings, CancellationToken cancellationToken) => repository.SaveAsync(settings, cancellationToken);
}

/// <summary>A device payload mapped: where it was in the batch and what didn't fit.</summary>
public sealed record IotMappingWarning(int Index, string? DeviceKey, IReadOnlyList<string> Warnings);

/// <summary>Data Mapping at run time: device payloads through an integration's mapping, with People360 looked up in one query.</summary>
public sealed class IotMappingService(IotPeopleDirectory people)
{
    public async Task<(List<IotIngestMessage> Messages, List<IotMappingWarning> Warnings)> MapAsync(
        string? clientId, IReadOnlyList<IotFieldMapping> mappings, IReadOnlyList<JsonElement> payloads, CancellationToken cancellationToken)
    {
        var lookups = payloads.SelectMany(p => IotDataMapper.PeopleToLookUp(p, mappings)).ToList();
        var resolved = lookups.Count == 0 ? new Dictionary<string, string>() : await people.ResolveAsync(clientId, lookups, cancellationToken);
        var messages = new List<IotIngestMessage>();
        var warnings = new List<IotMappingWarning>();
        for (var index = 0; index < payloads.Count; index++)
        {
            var mapped = IotDataMapper.Map(payloads[index], mappings, value => resolved.GetValueOrDefault(value.Trim()));
            messages.Add(mapped.Message);
            if (mapped.Warnings.Count > 0) warnings.Add(new IotMappingWarning(index, mapped.Message.DeviceKey, mapped.Warnings));
        }

        return (messages, warnings);
    }

    /// <summary>A raw request body as payloads: an object is one, an array is a batch.</summary>
    public static List<JsonElement> PayloadsOf(JsonElement body) => body.ValueKind switch
    {
        JsonValueKind.Array => body.EnumerateArray().Select(e => e.Clone()).ToList(),
        JsonValueKind.Object => [body.Clone()],
        _ => []
    };
}

/// <summary>One integration on the Device Integration tab: devices, last 24 hours, health and a status.</summary>
public sealed record IotIntegrationRow(
    string Id, string Code, string Name, string Protocol, string Status, string? Connector, string? SiteId, string KeyPrefix, bool AutoRegister, int Mappings,
    long Devices, long Online, long Offline, long Pending, long DevicesWithIssues, long Accepted24h, long Rejected24h, double? HealthPercent, string Health,
    DateTime? LastMessageAt, string? DeviceType, string? Manufacturer, string? SyncMode, string? SiteName, int? PlannedDevices, string? Description);

/// <summary>The cards: Total Integrations, Connected Devices, Offline Devices, Devices with Issues, Data Ingestion (24h), Integration Health.</summary>
public sealed record IotIntegrationSummary(
    long TotalIntegrations, long ActiveIntegrations, long ConnectedDevices, long OfflineDevices, long NeverSeenDevices, long PendingDevices, long TotalDevices,
    long DevicesWithIssues, long DataIngestion24h, string DataIngestion24hDisplay, long Rejected24h, double? IntegrationHealthPercent, double HealthTargetPercent,
    string HealthStatus, DateTime AsOf);

/// <summary>The Device Integration figures, per integration and in all.</summary>
public sealed class IotOverviewService(
    IotConnectionRepository connections, IotDeviceRepository devices, IotEventRepository events, IotReadingRepository readings, IotRejectionRepository rejections,
    IotSettingsService settings, TimeProvider? clock = null)
{
    public async Task<(IotIntegrationSummary Summary, IReadOnlyList<IotIntegrationRow> Integrations)> GetAsync(
        string? clientId, CancellationToken cancellationToken, string? protocol = null, string? status = null, string? search = null)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var since = now.AddHours(-24);
        var options = await settings.GetAsync(clientId, cancellationToken);
        var all = await connections.SearchAsync(clientId, null, null, null, cancellationToken);
        var counts = await devices.CountByConnectionAsync(clientId, cancellationToken);
        var totals = await devices.CountsAsync(clientId, cancellationToken);
        var issues = await events.UnresolvedByDeviceAsync(clientId, cancellationToken);
        var issueConnections = await devices.ConnectionsOfAsync(issues.Keys.ToList(), cancellationToken);
        var accepted = await readings.CountByConnectionSinceAsync(clientId, since, cancellationToken);
        var rejected = await rejections.CountByConnectionSinceAsync(clientId, since, cancellationToken);

        var rows = all.Select(c =>
        {
            var n = counts.GetValueOrDefault(c.Id) ?? new IotConnectionDeviceCounts(c.Id, 0, 0, 0, 0, 0);
            var ok = accepted.GetValueOrDefault(c.Id);
            var bad = rejected.GetValueOrDefault(c.Id);
            var health = Health(ok, bad);
            var withIssues = issueConnections.Count(i => i.Value == c.Id);
            var label = c.Status == IotConnectionStatus.Inactive ? "Inactive"
                : n.Active > 0 && n.Online == 0 && ok == 0 ? "Down"
                : ok + bad == 0 && n.Online == 0 ? "No traffic"
                : health < options.HealthTargetPercent || (n.Active > 0 && 100.0 * n.Offline / n.Active > options.OfflineWarningPercent) ? "Degraded"
                : "Healthy";
            return new IotIntegrationRow(c.Id, c.Code, c.Name, c.Protocol, c.Status ?? IotConnectionStatus.Active, c.Connector, c.SiteId, c.KeyPrefix, c.AutoRegister,
                c.Mappings.Count, n.Total, n.Online, n.Offline, n.Pending, withIssues, ok, bad, health, label, c.LastMessageAt,
                c.DefaultDeviceType, c.Manufacturer, c.SyncMode, c.SiteName, c.PlannedDevices, c.Description);
        }).ToList();

        var totalAccepted = accepted.Values.Sum();
        var totalRejected = rejected.Values.Sum();
        var overall = Health(totalAccepted, totalRejected);
        var summary = new IotIntegrationSummary(
            all.Count, all.Count(c => c.Status != IotConnectionStatus.Inactive), totals.Online, totals.Offline, totals.Never, totals.Pending, totals.Total,
            issues.Count, totalAccepted, Compact(totalAccepted), totalRejected, overall, options.HealthTargetPercent,
            overall is null ? "No traffic" : overall >= options.HealthTargetPercent ? "On Track" : "Below Target", now);

        IEnumerable<IotIntegrationRow> shown = rows;
        if (!string.IsNullOrWhiteSpace(protocol)) shown = shown.Where(r => r.Protocol.Equals(protocol.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status))
            shown = shown.Where(r => r.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase) || r.Health.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
            shown = shown.Where(r => r.Code.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) || r.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
        return (summary, shown.ToList());
    }

    /// <summary>Accepted share of messages (%), one decimal; null without traffic.</summary>
    public static double? Health(long accepted, long rejected) =>
        accepted + rejected == 0 ? null : Math.Round(100.0 * accepted / (accepted + rejected), 1, MidpointRounding.AwayFromZero);

    /// <summary>12,540 · 28.4M · 1.2B.</summary>
    public static string Compact(long value) => value switch
    {
        >= 1_000_000_000 => (value / 1_000_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (value / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        _ => value.ToString("N0", CultureInfo.InvariantCulture)
    };
}
