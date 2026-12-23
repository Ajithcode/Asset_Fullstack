using System.Text.Json;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IotEngine.DeviceIntegration;

/// <summary>Onboard a Device: Device ID / Serial*, Device Name*, Integration* (id or code), Site (id, code or name), Firmware Version.</summary>
public sealed record OnboardDeviceRequest(
    string? DeviceId, string? DeviceName, string? Integration, string? Site, string? FirmwareVersion, string? DeviceType, string? Manufacturer, string? Model,
    string? AssetId, string? AssetCode, string? Location, int? OfflineAfterMinutes, List<IotMetric>? Metrics);

/// <summary>Data Mapping › Save: the whole table (Connector: the template it came from, if any).</summary>
public sealed record SaveIotMappingsRequest(List<IotFieldMapping>? Mappings, string? Connector);

/// <summary>Data Mapping › try a payload against the saved mapping, or against <see cref="Mappings"/> (a draft).</summary>
public sealed record IotMappingPreviewRequest(JsonElement Payload, List<IotFieldMapping>? Mappings);

public sealed record SaveIotSettingsRequest(
    int? DefaultOfflineAfterMinutes, string? DefaultSite, string? DefaultDeviceType, bool? OnboardAsPending, bool? MetricsFromMapping, double? HealthTargetPercent,
    double? OfflineWarningPercent, bool? LogIngestWarnings, int? HeartbeatSeconds = null, int? MissedHeartbeats = null, bool? AutoRetry = null, bool? RequireTls = null,
    string? LogLevel = null);

/// <summary>
/// IoT Engine › Device Integration screen: the cards and integrations (Device Integration tab), Protocol &amp; Connector,
/// Device Registry, Onboarding, Data Mapping (with the raw-payload ingest it drives), Integration Logs and Settings.
/// Integrations are the connections (/api/iot-engine/connections); devices are /api/iot-engine/devices.
/// </summary>
public static class IotIntegrationEndpoints
{
    public const string RawIngestPath = "/api/iot-engine/ingest/raw";

    public static void MapIotIntegrationEndpoints(this IEndpointRouteBuilder routes)
    {
        const string Tag = "IoT Engine · Device Integration";
        routes.MapGet("/api/iot-engine/integration/summary", SummaryAsync).WithTags(Tag).WithName("GetIotIntegrationSummary");
        routes.MapGet("/api/iot-engine/integrations", IntegrationsAsync).WithTags(Tag).WithName("GetIotIntegrations");

        routes.MapGet("/api/iot-engine/protocols", ProtocolsAsync).WithTags(Tag).WithName("GetIotProtocols");
        routes.MapGet("/api/iot-engine/connectors", () => Results.Ok(IotConnectors.All.Select(ConnectorView))).WithTags(Tag).WithName("GetIotConnectors");
        routes.MapGet("/api/iot-engine/connectors/{key}", (string key) => IotConnectors.Find(key) is { } c ? Results.Ok(ConnectorView(c)) : Results.NotFound())
            .WithTags(Tag).WithName("GetIotConnector");

        routes.MapGet("/api/iot-engine/devices/registry", RegistryAsync).WithTags(Tag).WithName("GetIotDeviceRegistry");

        var onboarding = routes.MapGroup("/api/iot-engine/onboarding").WithTags(Tag);
        onboarding.MapGet("/options", OnboardingOptionsAsync).WithName("GetIotOnboardingOptions");
        onboarding.MapGet("/recent", RecentAsync).WithName("GetIotRecentOnboarding");
        onboarding.MapPost("", OnboardAsync).WithName("OnboardIotDevice");

        var mappings = routes.MapGroup("/api/iot-engine/data-mappings").WithTags(Tag);
        mappings.MapGet("/options", () => Results.Ok(new
        {
            PlatformFields = IotDataMapper.Fields,
            Transforms = IotTransforms.All.Select(t => new { Transform = t, Description = IotDataMapper.TransformHelp[t] }),
            Connectors = IotConnectors.All.Select(c => new { c.Key, c.Name, c.Protocol }),
            RawIngestPath, Header = IotEngineSettings.KeyHeader, IotDataMapper.MaxMappings
        })).WithName("GetIotDataMappingOptions");
        mappings.MapGet("", MappingListAsync).WithName("GetIotDataMappings");
        mappings.MapGet("/{integration}", MappingAsync).WithName("GetIotDataMapping");
        mappings.MapPut("/{integration}", SaveMappingsAsync).WithName("SaveIotDataMapping");
        mappings.MapDelete("/{integration}", (string integration, HttpContext c, IotConnectionRepository r, IotIntegrationLogger l, ICurrentUserAccessor u,
            ICallerAccessProvider a, CancellationToken t) => ChangeMappingsAsync(integration, c, r, l, u, a, t, "cleared", (_, _) => ([], null))).WithName("ClearIotDataMapping");
        mappings.MapPost("/{integration}/mappings", AddMappingAsync).WithName("AddIotDataMapping");
        mappings.MapPut("/{integration}/mappings/{mappingId}", UpdateMappingAsync).WithName("UpdateIotDataMapping");
        mappings.MapDelete("/{integration}/mappings/{mappingId}", DeleteMappingAsync).WithName("DeleteIotDataMapping");
        mappings.MapPost("/{integration}/apply-connector/{connector}", ApplyConnectorAsync).WithName("ApplyIotConnector");
        mappings.MapPost("/{integration}/preview", PreviewAsync).WithName("PreviewIotDataMapping");

        routes.MapPost(RawIngestPath, RawIngestAsync).WithTags("IoT Engine · Data Processing").WithName("IngestIotRawPayloads");

        var logs = routes.MapGroup("/api/iot-engine/integration-logs").WithTags(Tag);
        logs.MapGet("/options", () => Results.Ok(new { Kinds = IotLogKinds.All, Levels = IotLogLevels.All })).WithName("GetIotIntegrationLogOptions");
        logs.MapGet("/summary", LogSummaryAsync).WithName("GetIotIntegrationLogSummary");
        logs.MapGet("", LogsAsync).WithName("GetIotIntegrationLogs");

        routes.MapGet("/api/iot-engine/settings", SettingsAsync).WithTags(Tag).WithName("GetIotSettings");
        routes.MapPut("/api/iot-engine/settings", SaveSettingsAsync).WithTags(Tag).WithName("SaveIotSettings");
    }

    private static (int Page, int Size, int Skip) Paging(int? page, int? pageSize, int fallback)
    {
        var size = Math.Clamp(pageSize ?? fallback, 1, 200);
        var number = Math.Max(1, page ?? 1);
        return (number, size, (number - 1) * size);
    }

    private static object Page<T>(IReadOnlyList<T> items, long total, int page, int size) => new
    {
        Items = items, Total = total, Page = page, PageSize = size, Pages = (int)Math.Ceiling(total / (double)size),
        Showing = total == 0 ? "Showing 0 of 0" : $"Showing {(page - 1) * size + 1} – {Math.Min(total, (long)page * size)} of {total}"
    };

    private static object ConnectorView(IotConnector c) => new { c.Key, c.Name, c.Protocol, c.DeviceType, c.Description, c.SamplePayload, c.Mappings };

    // ── Device Integration tab ──────────────────────────────────────────────

    /// <summary>Total Integrations, Connected / Offline Devices, Devices with Issues, Data Ingestion (24h), Integration Health.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, IotOverviewService overview, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (summary, _) = await overview.GetAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                summary.AsOf,
                Cards = new object[]
                {
                    new { Key = "totalIntegrations", Label = "Total Integrations", Value = (double?)summary.TotalIntegrations, Display = summary.TotalIntegrations.ToString("N0") },
                    new { Key = "connectedDevices", Label = "Connected Devices", Value = (double?)summary.ConnectedDevices, Display = summary.ConnectedDevices.ToString("N0") },
                    new { Key = "offlineDevices", Label = "Offline Devices", Value = (double?)summary.OfflineDevices, Display = summary.OfflineDevices.ToString("N0") },
                    new { Key = "devicesWithIssues", Label = "Devices with Issues", Value = (double?)summary.DevicesWithIssues, Display = summary.DevicesWithIssues.ToString("N0") },
                    new { Key = "dataIngestion24h", Label = "Data Ingestion (24h)", Value = (double?)summary.DataIngestion24h, Display = $"{summary.DataIngestion24hDisplay} records" },
                    new { Key = "integrationHealth", Label = "Integration Health", Value = summary.IntegrationHealthPercent,
                        Display = summary.IntegrationHealthPercent is { } h ? $"{h:0.#}%" : "—" }
                },
                Detail = summary,
                Definitions = new
                {
                    DevicesWithIssues = "Devices with an open or acknowledged IoT event",
                    DataIngestion = "Readings accepted in the last 24 hours",
                    IntegrationHealth = "Accepted share of messages received in the last 24 hours"
                }
            });
        }, A360Actions.View);

    private static Task<IResult> IntegrationsAsync(
        string? protocol, string? status, string? search, HttpContext context, IotOverviewService overview, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await overview.GetAsync(caller.ClientId, cancellationToken, protocol, status, search)).Integrations), A360Actions.View);

    // ── Protocol & Connector ────────────────────────────────────────────────

    private static Task<IResult> ProtocolsAsync(
        HttpContext context, IotOverviewService overview, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (_, integrations) = await overview.GetAsync(caller.ClientId, cancellationToken);
            return Results.Ok(IotConnectors.Protocols.Select(p =>
            {
                var mine = integrations.Where(i => i.Protocol == p.Protocol).ToList();
                return new
                {
                    p.Protocol, p.Description, p.HowToConnect, p.TypicalDevices, Integrations = mine.Count, Devices = mine.Sum(i => i.Devices),
                    Online = mine.Sum(i => i.Online), Offline = mine.Sum(i => i.Offline),
                    Connectors = IotConnectors.All.Where(c => c.Protocol == p.Protocol).Select(c => new { c.Key, c.Name })
                };
            }));
        }, A360Actions.View);

    // ── Device Registry ─────────────────────────────────────────────────────

    /// <summary>Devices a page at a time with their integration, site, firmware, status, connectivity, battery and open issues; ?issues=true for the "with issues" card.</summary>
    private static Task<IResult> RegistryAsync(
        string? search, string? status, string? connectivity, string? deviceType, string? integration, string? siteId, bool? issues, int? page, int? pageSize,
        HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections, IotEventRepository events, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            string? connectionId = null;
            if (!string.IsNullOrWhiteSpace(integration))
            {
                if (await connections.FindAsync(integration, caller.ClientId, cancellationToken) is not { } found) return Results.Ok(Page(Array.Empty<object>(), 0, 1, 1));
                connectionId = found.Id;
            }

            var open = await events.UnresolvedByDeviceAsync(caller.ClientId, cancellationToken);
            var (number, size, skip) = Paging(page, pageSize, 20);
            var (items, total) = await devices.PageAsync(new IotDeviceQuery(caller.ClientId, status, connectivity, deviceType, connectionId, null, siteId, null, null, search),
                issues == true ? open.Keys.ToList() : null, skip, size, cancellationToken);
            var integrations = (await connections.SearchAsync(caller.ClientId, null, null, null, cancellationToken)).ToDictionary(c => c.Id);
            return Results.Ok(Page(items.Select(d => new
            {
                d.Id, d.Number, DeviceId = d.DeviceKey, d.Name, d.DeviceType, IntegrationId = d.ConnectionId, Integration = integrations.GetValueOrDefault(d.ConnectionId)?.Name,
                IntegrationCode = d.ConnectionCode, Protocol = integrations.GetValueOrDefault(d.ConnectionId)?.Protocol, d.SiteId, d.SiteName, d.Manufacturer, d.Model,
                d.SerialNumber, d.FirmwareVersion, d.Status, d.Connectivity, d.LastSeenAt, d.WentOfflineAt, d.AssetId, d.AssetCode, d.RegisteredVia,
                Battery = d.LastValues.GetValueOrDefault("battery")?.Number, OpenIssues = open.GetValueOrDefault(d.Id), d.MessagesReceived
            }).ToList(), total, number, size));
        }, A360Actions.View);

    // ── Onboarding ──────────────────────────────────────────────────────────

    private static Task<IResult> OnboardingOptionsAsync(
        string? siteSearch, HttpContext context, IotConnectionRepository connections, IotDeviceRepository devices, IotSites sites, IotSettingsService settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var options = await settings.GetAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                Integrations = (await connections.SearchAsync(caller.ClientId, IotConnectionStatus.Active, null, null, cancellationToken))
                    .Select(c => new { c.Id, c.Code, c.Name, c.Protocol, c.DefaultDeviceType, c.SiteId, HasMapping = c.Mappings.Count > 0 }),
                Sites = await sites.ListAsync(caller.ClientId, siteSearch, 200, cancellationToken),
                DeviceTypes = await devices.DeviceTypesAsync(caller.ClientId, cancellationToken),
                Defaults = new
                {
                    Site = options.DefaultSiteName, options.DefaultSiteId, options.DefaultDeviceType, options.DefaultOfflineAfterMinutes,
                    Status = options.OnboardAsPending ? IotDeviceStatus.Pending : IotDeviceStatus.Active
                },
                Placeholders = new { DeviceId = "e.g. DEV-ENV-3001", FirmwareVersion = "e.g. v2.0.5" }
            });
        }, A360Actions.View);

    private static Task<IResult> RecentAsync(
        int? limit, HttpContext context, IotDeviceRepository devices, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            static object Row(IotDevice d) => new
            {
                d.Id, d.Number, DeviceId = d.DeviceKey, d.Name, d.DeviceType, d.ConnectionCode, d.SiteName, d.FirmwareVersion, d.Status, d.Connectivity, d.RegisteredVia,
                d.CreatedAt, d.CreatedBy
            };
            return Results.Ok(new
            {
                Recent = (await devices.RecentAsync(caller.ClientId, IotRegisteredVia.Onboarding, null, limit ?? 10, cancellationToken)).Select(Row),
                PendingApproval = (await devices.RecentAsync(caller.ClientId, null, IotDeviceStatus.Pending, 50, cancellationToken)).Select(Row),
                ApprovePath = "/api/iot-engine/devices/{id}/approve"
            });
        }, A360Actions.View);

    /// <summary>Onboard Device: registers it on the integration, at the site, with metrics from the integration's mapping; answers how to send its data.</summary>
    private static Task<IResult> OnboardAsync(
        OnboardDeviceRequest request, HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections, TrackingDevices tracking, IotSites sites,
        IotSettingsService settings, IotNumbers numbers, IotIngestService ingest, IotIntegrationLogger integrationLog, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var options = await settings.GetAsync(caller.ClientId, cancellationToken);
            var errors = new IotErrors();
            var connection = string.IsNullOrWhiteSpace(request.Integration) ? null : await connections.FindAsync(request.Integration, caller.ClientId, cancellationToken);
            if (connection is null) errors.Add("Integration", "Select the integration the device reports through");
            else if (connection.Status != IotConnectionStatus.Active) errors.Add("Integration", $"{connection.Code} is inactive");

            IotSites.Site? site = null;
            var siteText = IotText.Clean(request.Site) ?? options.DefaultSiteId ?? options.DefaultSiteName ?? connection?.SiteId;
            if (siteText is not null)
            {
                site = await sites.FindAsync(siteText, caller.ClientId, cancellationToken);
                if (site is null && await sites.AnyAsync(caller.ClientId, cancellationToken) && IotText.Clean(request.Site) is not null)
                    errors.Add("Site", $"Master Data has no site {siteText}");
                site ??= new IotSites.Site(siteText, null, siteText);
            }

            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var deviceKey = IotText.Clean(request.DeviceId);
            var now = DateTime.UtcNow;
            var device = new IotDevice
            {
                Status = options.OnboardAsPending ? IotDeviceStatus.Pending : IotDeviceStatus.Active, OfflineAfterMinutes = options.DefaultOfflineAfterMinutes!.Value,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name,
                RegisteredVia = IotRegisteredVia.Onboarding
            };
            var metrics = request.Metrics ?? (options.MetricsFromMapping ? IotDataMapper.MetricsOf(connection!.Mappings) : []);
            var save = new SaveIotDeviceRequest(deviceKey, request.DeviceName, IotText.Clean(request.DeviceType) ?? connection!.DefaultDeviceType ?? options.DefaultDeviceType ?? "Unspecified",
                connection!.Id, device.Status, request.Manufacturer, request.Model, deviceKey, request.FirmwareVersion, null, request.AssetId, request.AssetCode, site?.Id,
                request.Location, null, null, null, metrics, true, request.OfflineAfterMinutes);
            if (await IotDeviceEndpoints.ApplyAsync(device, save, devices, connections, tracking, caller, cancellationToken) is { Count: > 0 } invalid)
            {
                // Field names as on the form.
                var renamed = new IotErrors();
                foreach (var (field, messages) in invalid)
                {
                    foreach (var message in messages)
                    {
                        renamed.Add(field switch { "DeviceKey" => "DeviceId", "Name" => "DeviceName", "ConnectionId" => "Integration", "SiteId" => "Site", _ => field }, message);
                    }
                }

                return Results.ValidationProblem(renamed);
            }

            device.SiteName = site?.Name;
            device.Number = await numbers.DeviceAsync(caller.ClientId, cancellationToken);
            device = await devices.CreateAsync(device, cancellationToken);
            await eventLogger.LogAsync("IotDevice", device.Id, $"{device.Number} {device.Name}", "Onboarded", cancellationToken);
            await integrationLog.DeviceAsync(device, $"onboarded on {connection.Code}" + (device.Status == IotDeviceStatus.Pending ? " (waiting for approval)" : ""),
                caller.Actor.Name, cancellationToken, IotLogKinds.Onboarding);
            await ingest.RetryAsync(connection, device, cancellationToken);

            var raw = connection.Mappings.Count > 0;
            var connector = IotConnectors.Find(connection.Connector);
            return Results.Created($"/api/iot-engine/devices/{device.Id}", new
            {
                Device = device,
                Integration = new { connection.Id, connection.Code, connection.Name, connection.Protocol },
                SendData = new
                {
                    Path = raw ? RawIngestPath : IotConnectionEndpoints.IngestPath, Header = IotEngineSettings.KeyHeader,
                    Sample = raw ? connector?.SamplePayload ?? (object)"The integration's own payload (see Data Mapping)"
                        : new { deviceKey = device.DeviceKey, timestamp = "2026-12-16T10:30:00Z", values = new { temperature = 23.6 } }
                },
                NextSteps = device.Status == IotDeviceStatus.Pending ? "Approve the device to start processing its data." : "The device's data is processed as soon as it arrives."
            });
        }, A360Actions.Create);

    // ── Data Mapping ────────────────────────────────────────────────────────

    private static object MappingView(IotConnection c) => new
    {
        IntegrationId = c.Id, IntegrationCode = c.Code, Integration = c.Name, c.Protocol, c.Connector, c.Mappings, c.MappingsUpdatedAt, c.MappingsUpdatedBy,
        Metrics = IotDataMapper.MetricsOf(c.Mappings).Select(m => new { m.Key, m.Name, m.Unit, m.DataType }),
        IngestPath = c.Mappings.Count > 0 ? RawIngestPath : IotConnectionEndpoints.IngestPath
    };

    private static Task<IResult> MappingListAsync(
        HttpContext context, IotConnectionRepository connections, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await connections.SearchAsync(caller.ClientId, null, null, null, cancellationToken)).Select(c => new
            {
                IntegrationId = c.Id, IntegrationCode = c.Code, Integration = c.Name, c.Protocol, c.Status, c.Connector, Mappings = c.Mappings.Count, c.MappingsUpdatedAt
            })), A360Actions.View);

    private static Task<IResult> MappingAsync(
        string integration, HttpContext context, IotConnectionRepository connections, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await connections.FindAsync(integration, caller.ClientId, cancellationToken) is { } c ? Results.Ok(MappingView(c)) : Results.NotFound(), A360Actions.View);

    /// <summary>Loads the integration, changes its table, checks it and saves only the mapping.</summary>
    private static Task<IResult> ChangeMappingsAsync(
        string integration, HttpContext context, IotConnectionRepository connections, IotIntegrationLogger integrationLog, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken, string action,
        Func<IotConnection, List<IotFieldMapping>, (List<IotFieldMapping>? Mappings, string? Connector)?> change, bool keepConnector = false) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connections.FindAsync(integration, caller.ClientId, cancellationToken) is not { } connection) return Results.NotFound();
            if (change(connection, connection.Mappings.ToList()) is not { Mappings: { } mappings } changed) return Results.NotFound();
            if (IotDataMapper.Check(mappings) is { Count: > 0 } errors) return Results.ValidationProblem(errors);
            var connector = keepConnector ? connection.Connector : changed.Connector;
            var now = DateTime.UtcNow;
            await connections.SetMappingsAsync(connection.Id, mappings, connector, caller.Actor.Name, now, cancellationToken);
            connection.Mappings = mappings;
            connection.Connector = connector;
            connection.MappingsUpdatedAt = now;
            connection.MappingsUpdatedBy = caller.Actor.Name;
            await integrationLog.WriteAsync(new IotIntegrationLog
            {
                ClientId = connection.ClientId, ConnectionId = connection.Id, ConnectionCode = connection.Code, Kind = IotLogKinds.Mapping, Level = IotLogLevels.Info,
                Message = $"{connection.Code} data mapping {action} ({mappings.Count} field(s))", Actor = caller.Actor.Name,
                Detail = string.Join("\n", mappings.Select(m => $"{m.SourceField} → {m.PlatformField} [{m.Transform}]"))
            }, cancellationToken);
            return Results.Ok(MappingView(connection));
        }, A360Actions.Edit);

    private static Task<IResult> SaveMappingsAsync(
        string integration, SaveIotMappingsRequest request, HttpContext context, IotConnectionRepository connections, IotIntegrationLogger integrationLog,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        ChangeMappingsAsync(integration, context, connections, integrationLog, currentUser, access, cancellationToken, "saved",
            (connection, _rows) => (request.Mappings ?? [], IotConnectors.Find(request.Connector)?.Key ?? (request.Connector is null ? connection.Connector : null)));

    private static Task<IResult> AddMappingAsync(
        string integration, IotFieldMapping mapping, HttpContext context, IotConnectionRepository connections, IotIntegrationLogger integrationLog,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken)
    {
        mapping.Id = null!;
        return ChangeMappingsAsync(integration, context, connections, integrationLog, currentUser, access, cancellationToken, $"row added ({mapping.SourceField} → {mapping.PlatformField})",
            (_c, rows) => ([.. rows, mapping], null), keepConnector: true);
    }

    private static Task<IResult> UpdateMappingAsync(
        string integration, string mappingId, IotFieldMapping mapping, HttpContext context, IotConnectionRepository connections, IotIntegrationLogger integrationLog,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        ChangeMappingsAsync(integration, context, connections, integrationLog, currentUser, access, cancellationToken, $"row {mappingId} changed", (_c, rows) =>
        {
            var index = rows.FindIndex(r => r.Id == mappingId);
            if (index < 0) return null;
            mapping.Id = mappingId;
            rows[index] = mapping;
            return (rows, null);
        }, keepConnector: true);

    private static Task<IResult> DeleteMappingAsync(
        string integration, string mappingId, HttpContext context, IotConnectionRepository connections, IotIntegrationLogger integrationLog,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        ChangeMappingsAsync(integration, context, connections, integrationLog, currentUser, access, cancellationToken, $"row {mappingId} removed",
            (_c, rows) => rows.RemoveAll(r => r.Id == mappingId) == 0 ? null : (rows, null), keepConnector: true);

    /// <summary>Starts the table from a connector template (?replace=false adds only fields not mapped yet).</summary>
    private static Task<IResult> ApplyConnectorAsync(
        string integration, string connector, bool? replace, HttpContext context, IotConnectionRepository connections, IotIntegrationLogger integrationLog,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken)
    {
        if (IotConnectors.Find(connector) is not { } template)
            return Task.FromResult(Results.ValidationProblem(new Dictionary<string, string[]> { ["Connector"] = [$"Connector is one of {string.Join(", ", IotConnectors.All.Select(c => c.Key))}"] }));
        return ChangeMappingsAsync(integration, context, connections, integrationLog, currentUser, access, cancellationToken, $"set from connector {template.Name}", (_c, rows) =>
        {
            var fresh = IotConnectors.MappingsOf(template);
            if (replace == false)
            {
                var mapped = rows.Select(r => IotDataMapper.Target(r.PlatformField, out _)?.Field).ToHashSet();
                fresh = [.. rows, .. fresh.Where(f => !mapped.Contains(IotDataMapper.Target(f.PlatformField, out _)?.Field))];
            }

            return (fresh, template.Key);
        });
    }

    /// <summary>What a sample payload becomes: device key, timestamp, values (with units), warnings and the device it would go to.</summary>
    private static Task<IResult> PreviewAsync(
        string integration, IotMappingPreviewRequest request, HttpContext context, IotConnectionRepository connections, IotDeviceRepository devices,
        IotMappingService mapper, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connections.FindAsync(integration, caller.ClientId, cancellationToken) is not { } connection) return Results.NotFound();
            var mappings = request.Mappings ?? connection.Mappings;
            if (request.Mappings is not null && IotDataMapper.Check(mappings) is { Count: > 0 } errors) return Results.ValidationProblem(errors);
            if (mappings.Count == 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Mappings"] = ["Add mappings first"] });
            var payloads = IotMappingService.PayloadsOf(request.Payload);
            if (payloads.Count is 0 or > 20) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Payload"] = ["Send a JSON object (or up to 20 in an array)"] });
            var (messages, warnings) = await mapper.MapAsync(caller.ClientId, mappings, payloads, cancellationToken);
            var known = await devices.GetByKeysAsync(connection.Id, messages.Select(m => m.DeviceKey).OfType<string>(), cancellationToken);
            var metrics = IotDataMapper.MetricsOf(mappings).ToDictionary(m => m.Key);
            return Results.Ok(messages.Select((m, i) => new
            {
                m.DeviceKey, m.MessageId, Timestamp = m.Timestamp?.ToString(),
                Values = (m.Values ?? []).Select(v => new { Metric = v.Key, Value = v.Value, metrics.GetValueOrDefault(v.Key)?.Unit }),
                Device = m.DeviceKey is not null && known.GetValueOrDefault(m.DeviceKey.ToLowerInvariant()) is { } d ? new { d.Id, d.Number, d.Name, d.Status } : null,
                Warnings = warnings.FirstOrDefault(w => w.Index == i)?.Warnings ?? []
            }));
        }, A360Actions.View);

    /// <summary>
    /// The integration's own payloads (a JSON object, or an array of them) with its key in X-IoT-Key: each goes through the
    /// integration's Data Mapping and then the normal pipeline. No sign-in.
    /// </summary>
    private static async Task<IResult> RawIngestAsync(
        HttpContext context, JsonElement body, IotIngestService ingest, IotMappingService mapper, IotIntegrationLogger integrationLog, IotEngineSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            var connection = await ingest.AuthenticateAsync(context.Request.Headers[IotEngineSettings.KeyHeader].ToString(), cancellationToken);
            if (connection.Mappings.Count == 0)
                throw PlatformException.Conflict($"{connection.Code} has no data mapping: set one up, or send deviceKey / values to {IotConnectionEndpoints.IngestPath}.");
            var payloads = IotMappingService.PayloadsOf(body);
            if (payloads.Count == 0) throw PlatformException.Invalid("Send a JSON object or an array of them.");
            if (payloads.Count > settings.MaxBatchSize) throw new PlatformException(StatusCodes.Status413PayloadTooLarge, $"Send at most {settings.MaxBatchSize} payloads at a time.");
            await ingest.AdmitAsync(connection, payloads.Count, IotIngestGuard.IsSecure(context), cancellationToken);
            var (messages, warnings) = await mapper.MapAsync(connection.ClientId, connection.Mappings, payloads, cancellationToken);
            var result = await ingest.ProcessAsync(connection, messages, cancellationToken);
            await integrationLog.IngestAsync(connection, result, warnings.Count, cancellationToken);
            return Results.Ok(new
            {
                result.Received, result.Accepted, result.Duplicates, result.Rejected, result.EventsRaised, result.DevicesRegistered, result.Rejections,
                MappingWarnings = warnings
            });
        }
        catch (PlatformException refusal)
        {
            if (refusal.StatusCode == StatusCodes.Status429TooManyRequests) context.Response.Headers.RetryAfter = "60";
            return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
        }
    }

    // ── Integration Logs ────────────────────────────────────────────────────

    private static Task<IResult> LogsAsync(
        string? integration, string? deviceId, string? kind, string? level, DateTime? from, DateTime? to, string? search, int? page, int? pageSize,
        HttpContext context, IotIntegrationLogRepository logs, IotConnectionRepository connections, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = Paging(page, pageSize, 25);
            string? connectionId = null;
            if (!string.IsNullOrWhiteSpace(integration))
            {
                if (await connections.FindAsync(integration, caller.ClientId, cancellationToken) is not { } found) return Results.Ok(Page(Array.Empty<object>(), 0, number, size));
                connectionId = found.Id;
            }

            var (items, total) = await logs.SearchAsync(new IotLogQuery(caller.ClientId, connectionId, deviceId, kind, level, from?.ToUniversalTime(), to?.ToUniversalTime(), search),
                skip, size, cancellationToken);
            return Results.Ok(Page(items, total, number, size));
        }, A360Actions.View);

    private static Task<IResult> LogSummaryAsync(
        HttpContext context, IotIntegrationLogRepository logs, IotRejectionRepository rejections, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var since = DateTime.UtcNow.AddHours(-24);
            var levels = await logs.CountByLevelAsync(caller.ClientId, since, cancellationToken);
            return Results.Ok(new
            {
                Since = since, Levels = IotLogLevels.All.ToDictionary(l => l, l => levels.GetValueOrDefault(l)),
                RejectedMessagesByReason = await rejections.CountByReasonAsync(caller.ClientId, since, cancellationToken), RejectionsPath = "/api/iot-engine/rejections"
            });
        }, A360Actions.View);

    // ── Settings ────────────────────────────────────────────────────────────

    private static object SettingsView(IotClientSettings s, IotEngineSettings service) => new
    {
        s.DefaultOfflineAfterMinutes, s.DefaultSiteId, DefaultSite = s.DefaultSiteName, s.DefaultDeviceType, s.OnboardAsPending, s.MetricsFromMapping,
        s.HealthTargetPercent, s.OfflineWarningPercent, s.LogIngestWarnings, s.UpdatedAt, s.UpdatedBy, HeartbeatSeconds = s.HeartbeatSeconds ?? 60,
        MissedHeartbeats = s.MissedHeartbeats ?? s.DefaultOfflineAfterMinutes, s.AutoRetry, s.RequireTls, s.LogLevel, LogLevels = IotLogLevels.All,
        Service = new
        {
            service.MaxBatchSize, service.MaxValuesPerMessage, service.MaxClockSkewMinutes, service.ReadingRetentionDays, service.RejectionRetentionDays,
            service.LogRetentionDays, service.MonitorScanSeconds, service.NotificationsEnabled, Header = IotEngineSettings.KeyHeader,
            IngestPath = IotConnectionEndpoints.IngestPath, RawIngestPath
        }
    };

    private static Task<IResult> SettingsAsync(
        HttpContext context, IotSettingsService settings, IotEngineSettings service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(SettingsView(await settings.GetAsync(caller.ClientId, cancellationToken), service)), A360Actions.View);

    private static Task<IResult> SaveSettingsAsync(
        SaveIotSettingsRequest request, HttpContext context, IotSettingsService settings, IotDeviceRepository devices, IotEngineSettings service, IotSites sites, IotIntegrationLogger integrationLog,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new IotErrors();
            if (request.DefaultOfflineAfterMinutes is < 1 or > 10080) errors.Add("DefaultOfflineAfterMinutes", "Offline after 1 minute to 7 days of silence");
            if (request.HealthTargetPercent is < 50 or > 100) errors.Add("HealthTargetPercent", "Health target is 50 to 100 %");
            if (request.OfflineWarningPercent is < 0 or > 100) errors.Add("OfflineWarningPercent", "0 to 100 %");
            if (request.DefaultDeviceType?.Trim().Length > 100) errors.Add("DefaultDeviceType", "At most 100 characters");
            if (request.HeartbeatSeconds is < 1 or > 86400) errors.Add("HeartbeatSeconds", "1 second to 24 hours");
            if (request.MissedHeartbeats is < 1 or > 1000) errors.Add("MissedHeartbeats", "1 to 1000 missed heartbeats");
            var logLevel = IotText.Pick(request.LogLevel, IotLogLevels.All, IotLogLevels.Info);
            if (logLevel.Length == 0) errors.Add("LogLevel", $"Log level is one of {string.Join(", ", IotLogLevels.All)}");
            IotSites.Site? site = null;
            if (IotText.Clean(request.DefaultSite) is { } siteText)
            {
                site = await sites.FindAsync(siteText, caller.ClientId, cancellationToken);
                if (site is null && await sites.AnyAsync(caller.ClientId, cancellationToken)) errors.Add("DefaultSite", $"Master Data has no site {siteText}");
                site ??= new IotSites.Site(siteText, null, siteText);
            }

            if (errors.Count > 0) return Results.ValidationProblem(errors);
            var current = await settings.GetAsync(caller.ClientId, cancellationToken);
            var limitBefore = current.DefaultOfflineAfterMinutes!.Value;
            current.DefaultOfflineAfterMinutes = request.DefaultOfflineAfterMinutes ?? current.DefaultOfflineAfterMinutes;
            if (request.HeartbeatSeconds is not null || request.MissedHeartbeats is not null)
            {
                // The offline limit is whole minutes: seconds between messages × how many may be missed, rounded up.
                current.HeartbeatSeconds = request.HeartbeatSeconds ?? current.HeartbeatSeconds ?? 60;
                current.MissedHeartbeats = request.MissedHeartbeats ?? current.MissedHeartbeats ?? limitBefore;
                current.DefaultOfflineAfterMinutes = (int)Math.Clamp(Math.Ceiling(current.HeartbeatSeconds.Value * (double)current.MissedHeartbeats.Value / 60), 1, 10080);
            }

            current.AutoRetry = request.AutoRetry ?? current.AutoRetry;
            current.RequireTls = request.RequireTls ?? current.RequireTls;
            if (request.LogLevel is not null) current.LogLevel = logLevel;
            if (request.DefaultSite is not null)
            {
                current.DefaultSiteId = site?.Id;
                current.DefaultSiteName = site?.Name;
            }

            if (request.DefaultDeviceType is not null) current.DefaultDeviceType = IotText.Clean(request.DefaultDeviceType);
            current.OnboardAsPending = request.OnboardAsPending ?? current.OnboardAsPending;
            current.MetricsFromMapping = request.MetricsFromMapping ?? current.MetricsFromMapping;
            current.HealthTargetPercent = request.HealthTargetPercent ?? current.HealthTargetPercent;
            current.OfflineWarningPercent = request.OfflineWarningPercent ?? current.OfflineWarningPercent;
            current.LogIngestWarnings = request.LogIngestWarnings ?? current.LogIngestWarnings;
            current.ClientId = caller.ClientId;
            current.TenantId ??= caller.TenantId;
            current.CreatedAt ??= DateTime.UtcNow;
            current.UpdatedAt = DateTime.UtcNow;
            current.UpdatedBy = caller.Actor.Name;
            await settings.SaveAsync(current, cancellationToken);
            if (current.DefaultOfflineAfterMinutes != limitBefore)
                await devices.ChangeOfflineLimitAsync(caller.ClientId, limitBefore, current.DefaultOfflineAfterMinutes!.Value, cancellationToken);
            await integrationLog.WriteAsync(new IotIntegrationLog
            {
                ClientId = caller.ClientId, Kind = IotLogKinds.Settings, Message = "IoT Engine settings changed", Actor = caller.Actor.Name,
                Detail = JsonSerializer.Serialize(request)
            }, cancellationToken);
            return Results.Ok(SettingsView(current, service));
        }, A360Actions.Edit);
}
