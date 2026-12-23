using System.Text.Json;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IotEngine.DeviceIntegration;

public sealed record SaveIotDeviceRequest(
    string? DeviceKey, string? Name, string? DeviceType, string? ConnectionId, string? Status, string? Manufacturer, string? Model, string? SerialNumber,
    string? FirmwareVersion, string? TrackingDeviceId, string? AssetId, string? AssetCode, string? SiteId, string? Location, string? SourceModule,
    string? RecordType, string? RecordId, List<IotMetric>? Metrics, bool? AcceptUndeclaredMetrics, int? OfflineAfterMinutes);

/// <param name="Timestamp">ISO 8601 text or Unix time; none: now.</param>
public sealed record IotTestReadingRequest(JsonElement? Timestamp, Dictionary<string, JsonElement>? Values, string? MessageId);

public sealed record IotDeviceActionRequest(string? Remarks);

/// <summary>
/// Device Integration › Devices: register what reports through each connection, what it measures and what it belongs to
/// (asset, Tracking › IoT Devices, a module record). Devices a connection registered by itself wait as Pending until
/// approved. Needs the Shared Platform Services permissions.
/// </summary>
public static class IotDeviceEndpoints
{
    private const string Entity = "IotDevice";

    public static void MapIotDeviceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iot-engine/devices").WithTags("IoT Engine · Device Integration");
        group.MapGet("", SearchAsync).WithName("GetIotDevices");
        group.MapGet("/summary", SummaryAsync).WithName("GetIotDeviceSummary");
        group.MapGet("/options", OptionsAsync).WithName("GetIotDeviceOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIotDevice");
        group.MapPost("", CreateAsync).WithName("CreateIotDevice");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIotDevice");
        group.MapPost("/{id}/approve", ApproveAsync).WithName("ApproveIotDevice");
        group.MapPost("/{id}/test-reading", TestReadingAsync).WithName("SendIotTestReading");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIotDevice");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? connectivity, string? deviceType, string? connectionId, string? assetId, string? siteId, string? sourceModule, string? recordId,
        string? search, int? limit, HttpContext context, IotDeviceRepository devices, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await devices.SearchAsync(new IotDeviceQuery(caller.ClientId, status, connectivity, deviceType, connectionId, assetId, siteId, sourceModule,
                recordId, search, limit ?? 500), cancellationToken)), A360Actions.View);

    private static Task<IResult> SummaryAsync(
        HttpContext context, IotDeviceRepository devices, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await devices.CountsAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    private static Task<IResult> OptionsAsync(
        HttpContext context, IotDeviceRepository devices, IotEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Statuses = IotDeviceStatus.All,
            Connectivity = IotConnectivity.All,
            DataTypes = IotDataTypes.All,
            Qualities = IotQualities.All,
            DeviceTypes = await devices.DeviceTypesAsync(caller.ClientId, cancellationToken),
            settings.DefaultOfflineAfterMinutes
        }), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IotDeviceRepository devices, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await devices.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } device)
            {
                return Results.NotFound();
            }

            var open = await events.SearchAsync(new IotEventQuery(caller.ClientId, DeviceId: device.Id, UnresolvedOnly: true, Limit: 50), cancellationToken);
            return Results.Ok(new { Device = device, OpenEvents = open });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveIotDeviceRequest request, HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections, TrackingDevices tracking,
        IotNumbers numbers, IotSettingsService settings, IotIngestService ingest, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var device = new IotDevice
            {
                Status = IotDeviceStatus.Active, OfflineAfterMinutes = (await settings.GetAsync(caller.ClientId, cancellationToken)).DefaultOfflineAfterMinutes!.Value, RegisteredVia = IotRegisteredVia.Registry, ClientId = caller.ClientId, TenantId = caller.TenantId,
                CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(device, request, devices, connections, tracking, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            device.Number = await numbers.DeviceAsync(caller.ClientId, cancellationToken);
            device = await devices.CreateAsync(device, cancellationToken);
            await eventLogger.LogAsync(Entity, device.Id, $"{device.Number} {device.Name}", EventAction.Created, cancellationToken);
            await integrationLog.DeviceAsync(device, EventAction.Created, caller.Actor.Name, cancellationToken);
            if (await connections.GetByIdAsync(device.ConnectionId, cancellationToken) is { } connection) await ingest.RetryAsync(connection, device, cancellationToken);
            return Results.Created($"/api/iot-engine/devices/{device.Id}", device);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveIotDeviceRequest request, HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections, TrackingDevices tracking,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await devices.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } device)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(device, request, devices, connections, tracking, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            device.UpdatedAt = DateTime.UtcNow;
            device.UpdatedBy = caller.Actor.Name;
            await devices.UpdateAsync(device.Id, device, cancellationToken);
            await eventLogger.LogAsync(Entity, device.Id, $"{device.Number} {device.Name}", EventAction.Updated, cancellationToken);
            await integrationLog.DeviceAsync(device, EventAction.Updated, caller.Actor.Name, cancellationToken);
            return Results.Ok(device);
        }, A360Actions.Edit);

    /// <summary>A Pending device (registered by its connection) starts being processed.</summary>
    private static Task<IResult> ApproveAsync(
        string id, IotDeviceActionRequest? request, HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections, IotIngestService ingest, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await devices.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } device)
            {
                return Results.NotFound();
            }

            if (device.Status != IotDeviceStatus.Pending)
            {
                return Results.Conflict(new { message = $"{device.Number} is {device.Status}, not waiting for approval." });
            }

            device.Status = IotDeviceStatus.Active;
            device.UpdatedAt = DateTime.UtcNow;
            device.UpdatedBy = caller.Actor.Name;
            await devices.UpdateAsync(device.Id, device, cancellationToken);
            await eventLogger.LogAsync(Entity, device.Id, $"{device.Number} {device.Name}", "Approved" + (IotText.Clean(request?.Remarks) is { } r ? $": {r}" : ""), cancellationToken);
            await integrationLog.DeviceAsync(device, "Approved", caller.Actor.Name, cancellationToken);
            if (await connections.GetByIdAsync(device.ConnectionId, cancellationToken) is { } connection) await ingest.RetryAsync(connection, device, cancellationToken);
            return Results.Ok(device);
        }, A360Actions.Edit);

    /// <summary>Runs values through the pipeline as if the device sent them (rules and events included).</summary>
    private static Task<IResult> TestReadingAsync(
        string id, IotTestReadingRequest request, HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections,
        IotIngestService ingest, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await devices.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } device
                || await connections.GetByIdAsync(device.ConnectionId, cancellationToken) is not { } connection)
            {
                return Results.NotFound();
            }

            var result = await ingest.ProcessAsync(connection, [new IotIngestMessage(device.DeviceKey, request.MessageId, request.Timestamp, request.Values)], cancellationToken);
            return Results.Ok(result);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, IotDeviceRepository devices, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, IotIntegrationLogger integrationLog, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await devices.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } device)
            {
                return Results.NotFound();
            }

            device.IsDeleted = true;
            device.UpdatedAt = DateTime.UtcNow;
            device.UpdatedBy = caller.Actor.Name;
            await devices.UpdateAsync(device.Id, device, cancellationToken);
            await eventLogger.LogAsync(Entity, device.Id, $"{device.Number} {device.Name}", EventAction.Deleted, cancellationToken);
            await integrationLog.DeviceAsync(device, EventAction.Deleted, caller.Actor.Name, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    internal static async Task<IotErrors> ApplyAsync(
        IotDevice device, SaveIotDeviceRequest request, IotDeviceRepository devices, IotConnectionRepository connections, TrackingDevices tracking,
        PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new IotErrors();
        var deviceKey = IotText.Clean(request.DeviceKey);
        if (deviceKey is null || deviceKey.Length > 100) errors.Add("DeviceKey", "Device key (the id the device reports) is required (at most 100 characters)");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (string.IsNullOrWhiteSpace(request.DeviceType) || request.DeviceType.Trim().Length > 100) errors.Add("DeviceType", "Device type is required (at most 100 characters)");
        foreach (var (field, value) in new[] { ("Manufacturer", request.Manufacturer), ("Model", request.Model), ("SerialNumber", request.SerialNumber),
                     ("FirmwareVersion", request.FirmwareVersion), ("Location", request.Location), ("SourceModule", request.SourceModule), ("RecordType", request.RecordType) })
        {
            if (value?.Trim().Length > 150) errors.Add(field, $"{field} is at most 150 characters");
        }

        if (request.OfflineAfterMinutes is < 1 or > 10080) errors.Add("OfflineAfterMinutes", "Offline after 1 minute to 7 days of silence");
        var status = IotText.Pick(request.Status, IotDeviceStatus.All, device.Status ?? IotDeviceStatus.Active);
        if (status.Length == 0) errors.Add("Status", $"Status is one of {string.Join(", ", IotDeviceStatus.All)}");
        if (IotText.Clean(request.RecordId) is not null && (IotText.Clean(request.SourceModule) is null || IotText.Clean(request.RecordType) is null))
            errors.Add("RecordId", "A linked record needs its module and record type");

        var connectionId = IotText.Clean(request.ConnectionId) ?? device.ConnectionId;
        var connection = connectionId is null ? null : await connections.GetVisibleAsync(connectionId, caller.ClientId, cancellationToken);
        if (connection is null) errors.Add("ConnectionId", "Choose the connection the device reports through");
        else if (deviceKey is not null && await devices.KeyTakenAsync(connection.Id, deviceKey, device.Id, cancellationToken))
            errors.Add("DeviceKey", $"{connection.Code} already has a device {deviceKey}");

        var metrics = request.Metrics ?? device.Metrics;
        if (metrics.Count > 100) errors.Add("Metrics", "At most 100 metrics");
        foreach (var metric in metrics)
        {
            metric.Key = metric.Key?.Trim() ?? "";
            metric.Name = IotText.Clean(metric.Name) ?? metric.Key;
            metric.Unit = IotText.Clean(metric.Unit);
            metric.DataType = IotText.Pick(metric.DataType, IotDataTypes.All, IotDataTypes.Number);
            if (!IotText.IsMetricKey(metric.Key)) errors.Add("Metrics", $"\"{metric.Key}\": keys are 1 to 64 letters, digits, '_' or '-'");
            if (metric.Name.Length > 100 || metric.Unit?.Length > 20) errors.Add("Metrics", $"{metric.Key}: name at most 100, unit at most 20 characters");
            if (metric.DataType.Length == 0) errors.Add("Metrics", $"{metric.Key}: data type is one of {string.Join(", ", IotDataTypes.All)}");
            if (metric.MinValid > metric.MaxValid) errors.Add("Metrics", $"{metric.Key}: the valid minimum is above the maximum");
            if (metric.Scale == 0 || !double.IsFinite(metric.Scale) || !double.IsFinite(metric.Offset)) errors.Add("Metrics", $"{metric.Key}: scale is a number other than 0");
            if (metric.Decimals is < 0 or > 10) errors.Add("Metrics", $"{metric.Key}: 0 to 10 decimals");
        }

        foreach (var duplicate in metrics.GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            errors.Add("Metrics", $"Metric \"{duplicate.Key}\" is listed more than once");
        }

        TrackingDevices.TrackingDevice? linked = null;
        var trackingId = IotText.Clean(request.TrackingDeviceId);
        if (trackingId is not null && !trackingId.Equals(device.TrackingDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            linked = await tracking.FindAsync(trackingId, caller.ClientId, cancellationToken);
            if (linked is null) errors.Add("TrackingDeviceId", $"Tracking › IoT Devices has no device {trackingId}");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        device.DeviceKey = deviceKey!;
        device.Name = request.Name!.Trim();
        device.DeviceType = request.DeviceType!.Trim();
        device.ConnectionId = connection!.Id;
        device.ConnectionCode = connection.Code;
        device.Status = status;
        device.Manufacturer = IotText.Clean(request.Manufacturer);
        device.Model = IotText.Clean(request.Model);
        device.SerialNumber = IotText.Clean(request.SerialNumber);
        device.FirmwareVersion = IotText.Clean(request.FirmwareVersion);
        device.TrackingDeviceId = linked?.DeviceId ?? trackingId;
        // Asset and site: as given, else from the linked Tracking device, else the connection's site.
        device.AssetId = IotText.Clean(request.AssetId) ?? linked?.AssetId;
        device.AssetCode = IotText.Clean(request.AssetCode) ?? linked?.AssetCode;
        device.SiteId = IotText.Clean(request.SiteId) ?? linked?.SiteId ?? (device.Id is null ? connection.SiteId : null);
        device.Location = IotText.Clean(request.Location);
        device.SourceModule = IotText.Clean(request.SourceModule);
        device.RecordType = IotText.Clean(request.RecordType);
        device.RecordId = IotText.Clean(request.RecordId);
        device.Metrics = metrics;
        device.AcceptUndeclaredMetrics = request.AcceptUndeclaredMetrics ?? device.AcceptUndeclaredMetrics;
        device.OfflineAfterMinutes = request.OfflineAfterMinutes ?? device.OfflineAfterMinutes;
        device.OfflineDueAt = device.LastSeenAt?.AddMinutes(device.OfflineAfterMinutes);
        return errors;
    }
}
