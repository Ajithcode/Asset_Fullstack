using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IotEngine.DeviceIntegration;

public sealed record SaveIotConnectionRequest(
    string? Code, string? Name, string? Description, string? Protocol, string? Status, bool? AutoRegister, string? DefaultDeviceType, string? SiteId,
    string? Site = null, string? Manufacturer = null, string? SyncMode = null, int? PlannedDevices = null);

public sealed record IotConnectionStatusRequest(string? Status);

/// <summary>One thing Test Connection looked at. Level: ok, warning or error.</summary>
public sealed record IotConnectionCheck(string Name, string Level, string Message);

/// <summary>A connection as shown: never its key hash.</summary>
public sealed record IotConnectionView(
    string Id, string Code, string Name, string? Description, string Protocol, string Status, string KeyPrefix, DateTime KeyIssuedAt, bool AutoRegister,
    string? DefaultDeviceType, string? SiteId, DateTime? LastMessageAt, long MessagesAccepted, long MessagesRejected, DateTime? CreatedAt, string? CreatedBy,
    string? SiteName, string? Manufacturer, string? SyncMode, int? PlannedDevices)
{
    public static IotConnectionView From(IotConnection c) => new(
        c.Id, c.Code, c.Name, c.Description, c.Protocol, c.Status ?? IotConnectionStatus.Active, c.KeyPrefix, c.KeyIssuedAt, c.AutoRegister, c.DefaultDeviceType,
        c.SiteId, c.LastMessageAt, c.MessagesAccepted, c.MessagesRejected, c.CreatedAt, c.CreatedBy,
        c.SiteName, c.Manufacturer, c.SyncMode, c.PlannedDevices);
}

/// <summary>A connection with its new key — the only time the key is shown.</summary>
public sealed record IotConnectionWithKey(IotConnectionView Connection, string Key, string Header, string IngestPath);

/// <summary>
/// Device Integration › Connections: the gateways, network servers and fleets that push device data, each with its own
/// ingest key (shown once; rotate to replace). Needs the Shared Platform Services permissions.
/// </summary>
public static class IotConnectionEndpoints
{
    private const string Entity = "IotConnection";
    public const string IngestPath = "/api/iot-engine/ingest";

    public static void MapIotConnectionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iot-engine/connections").WithTags("IoT Engine · Device Integration");
        group.MapGet("", SearchAsync).WithName("GetIotConnections");
        group.MapGet("/options", () => Results.Ok(new
        {
            Protocols = IotProtocols.All,
            Statuses = IotConnectionStatus.All,
            SyncModes = IotSyncModes.All,
            Header = IotEngineSettings.KeyHeader,
            IngestPath
        })).WithName("GetIotConnectionOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIotConnection");
        group.MapPost("", CreateAsync).WithName("CreateIotConnection");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIotConnection");
        group.MapPost("/{id}/rotate-key", RotateKeyAsync).WithName("RotateIotConnectionKey");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetIotConnectionStatus");
        group.MapPost("/{id}/test", TestAsync).WithName("TestIotConnection");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIotConnection");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? protocol, string? search, HttpContext context, IotConnectionRepository connections, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await connections.SearchAsync(caller.ClientId, status, protocol, search, cancellationToken)).Select(IotConnectionView.From)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IotConnectionRepository connections, IotDeviceRepository devices, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await connections.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } connection
                ? Results.Ok(new { Connection = IotConnectionView.From(connection), Devices = await devices.CountForConnectionAsync(connection.Id, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveIotConnectionRequest request, HttpContext context, IotConnectionRepository connections, IotNumbers numbers, IotSites sites, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var key = IotKeys.NewKey();
            var connection = new IotConnection
            {
                KeyHash = IotKeys.Hash(key), KeyPrefix = IotKeys.Prefix(key), KeyIssuedAt = now, Status = IotConnectionStatus.Active,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(connection, request, connections, sites, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            connection.Code ??= await numbers.ConnectionAsync(caller.ClientId, cancellationToken);
            connection = await connections.CreateAsync(connection, cancellationToken);
            await eventLogger.LogAsync(Entity, connection.Id, $"{connection.Code} {connection.Name}", EventAction.Created, cancellationToken);
            await integrationLog.ConnectionAsync(connection, EventAction.Created, caller.Actor.Name, cancellationToken);
            return Results.Created($"/api/iot-engine/connections/{connection.Id}",
                new IotConnectionWithKey(IotConnectionView.From(connection), key, IotEngineSettings.KeyHeader, IngestPath));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveIotConnectionRequest request, HttpContext context, IotConnectionRepository connections, IotSites sites, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connections.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connection)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(connection, request, connections, sites, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            connection.UpdatedAt = DateTime.UtcNow;
            connection.UpdatedBy = caller.Actor.Name;
            await connections.UpdateAsync(connection.Id, connection, cancellationToken);
            await eventLogger.LogAsync(Entity, connection.Id, $"{connection.Code} {connection.Name}", EventAction.Updated, cancellationToken);
            await integrationLog.ConnectionAsync(connection, EventAction.Updated, caller.Actor.Name, cancellationToken);
            return Results.Ok(IotConnectionView.From(connection));
        }, A360Actions.Edit);

    /// <summary>Enable / Disable: an inactive connection's messages are refused.</summary>
    private static Task<IResult> StatusAsync(
        string id, IotConnectionStatusRequest request, HttpContext context, IotConnectionRepository connections, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var status = IotText.Pick(request.Status, IotConnectionStatus.All, "");
            if (status.Length == 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = ["Status is Active or Inactive"] });
            if (await connections.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connection) return Results.NotFound();
            if (connection.Status != status)
            {
                await connections.SetStatusAsync(connection.Id, status, caller.Actor.Name, DateTime.UtcNow, cancellationToken);
                connection.Status = status;
                var action = status == IotConnectionStatus.Active ? "Enabled" : "Disabled";
                await eventLogger.LogAsync(Entity, connection.Id, $"{connection.Code} {connection.Name}", action, cancellationToken);
                await integrationLog.ConnectionAsync(connection, action, caller.Actor.Name, cancellationToken);
            }

            return Results.Ok(IotConnectionView.From(connection));
        }, A360Actions.Edit);

    /// <summary>
    /// Test Connection: integrations push to the platform, so this says whether data can and does come in — is it switched
    /// on, does it have devices, when did it last send, was anything refused. Nothing is sent to the devices.
    /// </summary>
    private static Task<IResult> TestAsync(
        string id, HttpContext context, IotConnectionRepository connections, IotDeviceRepository devices, IotRejectionRepository rejections,
        IotIntegrationLogger integrationLog, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connections.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connection) return Results.NotFound();
            var now = DateTime.UtcNow;
            var counts = (await devices.CountByConnectionAsync(caller.ClientId, cancellationToken)).GetValueOrDefault(connection.Id);
            var refused = (await rejections.CountByConnectionSinceAsync(caller.ClientId, now.AddHours(-24), cancellationToken)).GetValueOrDefault(connection.Id);
            var checks = Checks(connection, counts, refused, now);
            var level = checks.Any(c => c.Level == "error") ? "error" : checks.Any(c => c.Level == "warning") ? "warning" : "ok";
            var message = level == "ok" ? $"{connection.Name} is receiving data" : checks.First(c => c.Level == level).Message;
            await integrationLog.ConnectionAsync(connection, $"tested – {message}", caller.Actor.Name, cancellationToken,
                level switch { "error" => IotLogLevels.Error, "warning" => IotLogLevels.Warning, _ => IotLogLevels.Info }, string.Join("\n", checks.Select(c => $"{c.Name}: {c.Message}")));
            return Results.Ok(new { Level = level, Message = message, Checks = checks, TestedAt = now });
        }, A360Actions.View);

    public static List<IotConnectionCheck> Checks(IotConnection connection, IotConnectionDeviceCounts? devices, long refused24h, DateTime now)
    {
        var checks = new List<IotConnectionCheck>
        {
            connection.Status == IotConnectionStatus.Active ? new("Status", "ok", "Enabled") : new("Status", "error", "Disabled: its messages are refused"),
            devices is not { Total: > 0 } ? new("Devices", connection.AutoRegister ? "warning" : "error", connection.AutoRegister ? "No devices yet; they register themselves when they first send" : "No devices are registered on it")
                : devices.Active == 0 ? new("Devices", "error", $"None of its {devices.Total} device(s) is active")
                : devices.Offline > 0 ? new("Devices", "warning", $"{devices.Offline} of {devices.Active} active device(s) offline")
                : new("Devices", "ok", $"{devices.Active} active device(s)")
        };
        var quiet = IotSyncModes.QuietMinutes(connection.SyncMode);
        checks.Add(connection.LastMessageAt is not { } last ? new("Last message", "error", "Nothing was ever received; check the key and address on the device side")
            : now - last > TimeSpan.FromMinutes(quiet) ? new("Last message", "warning", $"Nothing received since {last:dd MMM yyyy HH:mm} UTC")
            : new("Last message", "ok", $"{last:dd MMM yyyy HH:mm} UTC"));
        checks.Add(refused24h > 0 ? new("Refused messages (24h)", "warning", $"{refused24h} message(s) refused in the last 24 hours") : new("Refused messages (24h)", "ok", "None"));
        return checks;
    }

    /// <summary>Issues a new key; the old one stops working at once.</summary>
    private static Task<IResult> RotateKeyAsync(
        string id, HttpContext context, IotConnectionRepository connections, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connections.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connection)
            {
                return Results.NotFound();
            }

            var key = IotKeys.NewKey();
            connection.KeyHash = IotKeys.Hash(key);
            connection.KeyPrefix = IotKeys.Prefix(key);
            connection.KeyIssuedAt = DateTime.UtcNow;
            connection.UpdatedAt = connection.KeyIssuedAt;
            connection.UpdatedBy = caller.Actor.Name;
            await connections.UpdateAsync(connection.Id, connection, cancellationToken);
            await eventLogger.LogAsync(Entity, connection.Id, $"{connection.Code} {connection.Name}", "Key rotated", cancellationToken);
            await integrationLog.ConnectionAsync(connection, "Key rotated", caller.Actor.Name, cancellationToken);
            return Results.Ok(new IotConnectionWithKey(IotConnectionView.From(connection), key, IotEngineSettings.KeyHeader, IngestPath));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, IotConnectionRepository connections, IotDeviceRepository devices, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connections.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connection)
            {
                return Results.NotFound();
            }

            var count = await devices.CountForConnectionAsync(connection.Id, cancellationToken);
            if (count > 0)
            {
                return Results.Conflict(new { message = $"{connection.Code} still has {count} device(s). Move or delete them first, or set the connection Inactive." });
            }

            connection.IsDeleted = true;
            connection.KeyHash = $"deleted:{connection.Id}";   // the key stops working and its hash can be issued again
            connection.UpdatedAt = DateTime.UtcNow;
            connection.UpdatedBy = caller.Actor.Name;
            await connections.UpdateAsync(connection.Id, connection, cancellationToken);
            await eventLogger.LogAsync(Entity, connection.Id, $"{connection.Code} {connection.Name}", EventAction.Deleted, cancellationToken);
            await integrationLog.ConnectionAsync(connection, EventAction.Deleted, caller.Actor.Name, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<IotErrors> ApplyAsync(
        IotConnection connection, SaveIotConnectionRequest request, IotConnectionRepository connections, IotSites sites, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new IotErrors();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");
        if (request.DefaultDeviceType?.Trim().Length > 100) errors.Add("DefaultDeviceType", "Device type is at most 100 characters");

        var code = IotText.Clean(request.Code);
        if (code is not null && !IotText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && !code.Equals(connection.Code, StringComparison.OrdinalIgnoreCase)
                 && await connections.CodeTakenAsync(code, caller.ClientId, connection.Id, cancellationToken))
            errors.Add("Code", $"Code {code} is already used");

        var protocol = IotText.Pick(request.Protocol, IotProtocols.All, connection.Protocol);
        if (protocol.Length == 0) errors.Add("Protocol", $"Protocol is one of {string.Join(", ", IotProtocols.All)}");
        var status = IotText.Pick(request.Status, IotConnectionStatus.All, connection.Status ?? IotConnectionStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        if (request.Manufacturer?.Trim().Length > 150) errors.Add("Manufacturer", "Manufacturer is at most 150 characters");
        if (request.PlannedDevices is < 0 or > 1_000_000) errors.Add("PlannedDevices", "0 to 1,000,000 devices");
        var syncMode = string.IsNullOrWhiteSpace(request.SyncMode) ? connection.SyncMode : IotText.Pick(request.SyncMode, IotSyncModes.All, "");
        if (syncMode?.Length == 0) errors.Add("SyncMode", $"Sync mode is one of {string.Join(", ", IotSyncModes.All)}");
        IotSites.Site? site = null;
        if ((IotText.Clean(request.Site) ?? IotText.Clean(request.SiteId)) is { } siteText)
        {
            site = await sites.FindAsync(siteText, caller.ClientId, cancellationToken);
            if (site is null && request.Site is not null && await sites.AnyAsync(caller.ClientId, cancellationToken)) errors.Add("Site", $"Master Data has no site {siteText}");
            site ??= new IotSites.Site(siteText, null, siteText);
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        connection.Code = code ?? connection.Code!;   // null for a new connection until it is numbered
        connection.Name = request.Name!.Trim();
        connection.Description = IotText.Clean(request.Description);
        connection.Protocol = protocol;
        connection.Status = status;
        connection.AutoRegister = request.AutoRegister ?? connection.AutoRegister;
        connection.DefaultDeviceType = IotText.Clean(request.DefaultDeviceType);
        connection.SiteId = site?.Id;
        connection.SiteName = site?.Name;
        if (request.Manufacturer is not null) connection.Manufacturer = IotText.Clean(request.Manufacturer);
        connection.SyncMode = syncMode;
        if (request.PlannedDevices is not null) connection.PlannedDevices = request.PlannedDevices;
        return errors;
    }
}
