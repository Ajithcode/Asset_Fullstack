using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.ErpIntegration;

/// <summary>The Add ERP form: vendor, system name, connection type and endpoint URL (company code and currency optional).</summary>
public sealed record SaveErpConnectionRequest(
    string? Vendor, string? SystemName, string? ConnectionType, string? EndpointUrl, string? CompanyCode = null, string? Currency = null, string? Status = null);

/// <summary>Connect (Active) or disconnect (Inactive) an ERP.</summary>
public sealed record ErpConnectionStatusRequest(string? Status);

/// <summary>The Create Integration Flow form: name, direction, data object and ERP (connection id), with an optional schedule.</summary>
public sealed record SaveIntegrationFlowRequest(
    string? FlowName, string? Direction, string? DataObject, string? ErpId, string? Schedule = null, string? Description = null, bool? Enabled = null,
    string? ScheduleTimeZone = null);

/// <summary>A row of ERP Connections.</summary>
public sealed record ErpConnectionRow(
    string Id, string Code, string Vendor, string SystemName, string ErpType, string ConnectionType, string? EndpointUrl, string Status, DateTime? LastSyncAt,
    DateTime? LastTestedAt, string? LastTestMessage, string SystemId, string SystemCode, int Flows);

/// <summary>A row of Integration Flows.</summary>
public sealed record IntegrationFlowRow(
    string Id, string Code, string FlowName, string Direction, string DataObject, string? RecordType, string ErpConnectionId, string ErpName, string ErpVendor,
    string ErpType, string Status, bool Ready, List<string> Missing, string Schedule, DateTime? LastRunAt, string LastRunStatus, int MappedFields, DateTime? NextRunAt);

/// <summary>
/// ERP Integration screen. An ERP connection is an ERP connector together with the system it calls: Add ERP creates both.
/// Integration flows are the sync jobs of ERP systems (one record, also listed on the Data Sync screen); a flow made from the
/// form needs its field mapping before it runs. Also: the overview and health figures, recent sync jobs with Run Now, and
/// a flow's data mapping.
/// </summary>
public static class ErpScreenEndpoints
{
    public static void MapErpScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/erp").WithTags("Integration Engine · ERP Integration");
        group.MapGet("/connections", ConnectionsAsync).WithName("GetErpConnections");
        group.MapGet("/connections/options", () => Results.Ok(new
        {
            Vendors = ErpVendors.All, ConnectionTypes = ErpConnectionTypes.All, PushOnlyTypes = ErpConnectionTypes.All.Where(ErpConnectionTypes.PushOnly), ErpTypes = ErpTypes.All,
            DefaultConnectionType = ErpVendors.All.ToDictionary(v => v, DefaultConnectionType)
        })).WithName("GetErpConnectionOptions");
        group.MapPost("/connections", CreateConnectionAsync).WithName("CreateErpConnection");
        group.MapPut("/connections/{id}", UpdateConnectionAsync).WithName("UpdateErpConnection");
        group.MapPost("/connections/{id}/test", TestConnectionAsync).WithName("TestErpConnection");
        group.MapPost("/connections/{id}/sync", SyncConnectionAsync).WithName("SyncErpConnection");
        group.MapPut("/connections/{id}/status", ConnectionStatusAsync).WithName("SetErpConnectionStatus");
        group.MapDelete("/connections/{id}", DeleteConnectionAsync).WithName("DeleteErpConnection");

        group.MapGet("/flows", FlowsAsync).WithName("GetIntegrationFlows");
        group.MapGet("/flows/options", FlowOptionsAsync).WithName("GetIntegrationFlowOptions");
        group.MapPost("/flows", CreateFlowAsync).WithName("CreateIntegrationFlow");
        group.MapPut("/flows/{id}", UpdateFlowAsync).WithName("UpdateIntegrationFlow");
        group.MapPost("/flows/{id}/run", RunFlowAsync).WithName("RunIntegrationFlow");
        group.MapDelete("/flows/{id}", SyncJobEndpoints.DeleteAsync).WithName("DeleteIntegrationFlow");

        group.MapGet("/overview", OverviewAsync).WithName("GetErpIntegrationOverview");
        group.MapGet("/sync-jobs", SyncJobsAsync).WithName("GetErpSyncJobs");
        group.MapGet("/data-mapping", DataMappingAsync).WithName("GetErpDataMapping");
    }

    public static string DefaultConnectionType(string vendor) => vendor is ErpVendors.Sap or ErpVendors.Microsoft ? ErpConnectionTypes.OData : ErpConnectionTypes.Rest;

    private sealed record ErpData(
        IReadOnlyList<ErpConnector> Connectors, IReadOnlyDictionary<string, IntegrationSystem> Systems, IReadOnlyList<SyncJob> Flows, IntegrationActivity.Snapshot Activity);

    private static async Task<ErpData> LoadAsync(string? clientId, IntegrationSystemRepository systems, IntegrationActivity activity, CancellationToken cancellationToken)
    {
        var snapshot = await activity.LoadAsync(clientId, DateTime.UtcNow.AddDays(-30), cancellationToken);
        var bySystem = (await systems.SearchAsync(clientId, null, null, null, cancellationToken)).ToDictionary(s => s.Id);
        var connectors = snapshot.Connectors.Where(c => bySystem.ContainsKey(c.SystemId)).ToList();
        var erpSystems = connectors.Select(c => c.SystemId).ToHashSet();
        return new ErpData(connectors, bySystem, snapshot.Jobs.Where(j => erpSystems.Contains(j.SystemId)).ToList(), snapshot);
    }

    private static string VendorOf(ErpConnector connector, IntegrationSystem? system) => system?.Vendor ?? ErpVendors.OfType(connector.ErpType);

    private static ErpConnectionRow Row(ErpConnector c, IntegrationSystem s, ErpData data)
    {
        var status = c.Status != ErpConnectorStatus.Active || s.Status != IntegrationSystemStatus.Active ? "Inactive"
            : ErpConnectionTypes.PushOnly(c.ConnectionType) ? "Push Only"
            : s.LastCheckOk is null ? "Not Tested" : s.LastCheckOk == true && s.DownSince is null ? "Connected" : "Disconnected";
        var activity = data.Activity.BySystem.GetValueOrDefault(s.Id) ?? SystemActivity.None;
        var posted = data.Activity.PostingsByConnector.GetValueOrDefault(c.Id)?.LastPostedAt;
        var lastSync = new[] { activity.LastSyncAt, posted }.Max();
        return new ErpConnectionRow(c.Id, c.Code, VendorOf(c, s), c.Name, c.ErpType, c.ConnectionType, s.BaseUrl ?? c.ExternalAddress, status, lastSync, s.LastCheckAt, s.LastCheckMessage,
            s.Id, s.Code, data.Flows.Count(f => f.SystemId == s.Id));
    }

    private static Task<IResult> ConnectionsAsync(
        HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            return Results.Ok(data.Connectors.Select(c => Row(c, data.Systems[c.SystemId], data)).OrderBy(r => r.SystemName, StringComparer.OrdinalIgnoreCase).ToList());
        }, A360Actions.View);

    private static (string Vendor, string Name, string Type) CheckConnection(SaveErpConnectionRequest request, ErpConnector? existing, IntegrationErrors errors)
    {
        var vendor = IntegrationText.Pick(request.Vendor, ErpVendors.All, existing is null ? "" : ErpVendors.OfType(existing.ErpType));
        if (vendor.Length == 0) errors.Add("Vendor", $"ERP vendor is one of {IntegrationText.Join(ErpVendors.All)}");
        var name = IntegrationText.Clean(request.SystemName);
        if (name is null || name.Length > 150) errors.Add("SystemName", "System name is required (at most 150 characters), e.g. SAP S/4HANA");
        var fallbackType = existing?.ConnectionType ?? (vendor.Length > 0 ? DefaultConnectionType(vendor) : ErpConnectionTypes.Rest);
        var type = IntegrationText.Pick(request.ConnectionType, ErpConnectionTypes.All, fallbackType);
        if (type.Length == 0) errors.Add("ConnectionType", $"Connection type is one of {IntegrationText.Join(ErpConnectionTypes.All)}");
        if (IntegrationText.Clean(request.EndpointUrl) is null || request.EndpointUrl!.Trim() is "https://" or "http://") errors.Add("EndpointUrl", "Endpoint URL is required");
        else if (ErpConnectionTypes.PushOnly(type) && ExternalProblem(type, request.EndpointUrl.Trim()) is { } problem) errors.Add("EndpointUrl", problem);
        if (request.CompanyCode?.Trim().Length > 20) errors.Add("CompanyCode", "At most 20 characters");
        if (!string.IsNullOrWhiteSpace(request.Currency) && request.Currency.Trim().Length != 3) errors.Add("Currency", "A 3-letter currency code, e.g. EUR");
        if (request.Status is not null && !request.Status.Trim().Equals("Active", StringComparison.OrdinalIgnoreCase) && !request.Status.Trim().Equals("Inactive", StringComparison.OrdinalIgnoreCase))
            errors.Add("Status", "Status is Active or Inactive");
        return (vendor, name ?? "", type);
    }

    /// <summary>File drops and databases: only noted, never opened, but it must be the right kind of address and hold no password.</summary>
    private static string? ExternalProblem(string type, string address)
    {
        if (address.Length > 500) return "At most 500 characters";
        var sftp = type == ErpConnectionTypes.Sftp;
        if (!address.StartsWith(sftp ? "sftp://" : "jdbc:", StringComparison.OrdinalIgnoreCase)) return sftp ? "Give an sftp:// address" : "Give a jdbc: address";
        return address.Contains('@') && address[..address.IndexOf('@')].Count(c => c == ':') > 1 || address.Contains("password", StringComparison.OrdinalIgnoreCase)
            ? "Don't put a password in the address" : null;
    }

    private static bool Inactive(string? status) => status?.Trim().Equals("Inactive", StringComparison.OrdinalIgnoreCase) == true;

    private static SaveIntegrationSystemRequest SystemRequest(string vendor, string name, string type, SaveErpConnectionRequest r, IntegrationSystem? s) => new(
        s?.Code, name, s?.Description, IntegrationCategories.Erp, vendor, s?.Environment, ErpConnectionTypes.PushOnly(type) ? null : r.EndpointUrl, s?.AuthType ?? IntegrationAuthTypes.None, s?.AuthUserName,
        s?.ApiKeyHeader, s?.TokenUrl, s?.TokenScope, null, s?.Headers, s?.TimeoutSeconds, s?.HealthPath, s?.ContactName, s?.ContactEmail,
        r.Status is null ? s?.Status ?? IntegrationSystemStatus.Active : Inactive(r.Status) ? IntegrationSystemStatus.Inactive : IntegrationSystemStatus.Active,
        IntegrationSystemTypes.Erp, type, s?.Direction ?? IntegrationDirections.BiDirectional, s?.DataExchanged);

    /// <summary>Add ERP: makes the ERP system (category ERP, no sign-in yet: add it on the system) and its connector.</summary>
    private static Task<IResult> CreateConnectionAsync(
        SaveErpConnectionRequest request, HttpContext context, IntegrationSystemRepository systems, ErpConnectorRepository connectors, IntegrationNumbers numbers,
        IntegrationSecrets secrets, IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new IntegrationErrors();
            var (vendor, name, type) = CheckConnection(request, null, errors);
            if (errors.Count > 0) throw new IntegrationValidationException(errors);

            var now = DateTime.UtcNow;
            var system = new IntegrationSystem
            {
                Status = IntegrationSystemStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await IntegrationSystemEndpoints.ApplyAsync(system, SystemRequest(vendor, name, type, request, null), systems, secrets, settings, caller.ClientId, cancellationToken);
            system.Code = await numbers.SystemAsync(caller.ClientId, cancellationToken);
            system = await systems.CreateAsync(system, cancellationToken);

            var connector = await connectors.CreateAsync(new ErpConnector
            {
                Code = await numbers.ConnectorAsync(caller.ClientId, cancellationToken), Name = name, SystemId = system.Id, SystemCode = system.Code,
                ErpType = ErpVendors.TypeOf(vendor, name), ConnectionType = type, CompanyCode = IntegrationText.Clean(request.CompanyCode),
                ExternalAddress = ErpConnectionTypes.PushOnly(type) ? request.EndpointUrl!.Trim() : null,
                Currency = IntegrationText.Clean(request.Currency)?.ToUpperInvariant(), Status = Inactive(request.Status) ? ErpConnectorStatus.Inactive : ErpConnectorStatus.Active,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            }, cancellationToken);
            await eventLogger.LogAsync("ErpConnector", connector.Id, $"{connector.Code} {connector.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/erp/connections/{connector.Id}", new ErpConnectionRow(
                connector.Id, connector.Code, vendor, connector.Name, connector.ErpType, connector.ConnectionType, system.BaseUrl ?? connector.ExternalAddress,
                connector.Status != ErpConnectorStatus.Active ? "Inactive" : ErpConnectionTypes.PushOnly(type) ? "Push Only" : "Not Tested", null, null, null, system.Id, system.Code, 0));
        }, A360Actions.Create);

    private static Task<IResult> UpdateConnectionAsync(
        string id, SaveErpConnectionRequest request, HttpContext context, IntegrationSystemRepository systems, ErpConnectorRepository connectors, IntegrationSecrets secrets,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            if (await systems.GetVisibleAsync(connector.SystemId, caller.ClientId, cancellationToken) is not { } system)
                return Results.Conflict(new { message = $"System {connector.SystemCode} no longer exists." });
            var errors = new IntegrationErrors();
            var (vendor, name, type) = CheckConnection(request, connector, errors);
            if (errors.Count > 0) throw new IntegrationValidationException(errors);

            var now = DateTime.UtcNow;
            await IntegrationSystemEndpoints.ApplyAsync(system, SystemRequest(vendor, name, type, request, system), systems, secrets, settings, caller.ClientId, cancellationToken);
            system.UpdatedAt = now;
            system.UpdatedBy = caller.Actor.Name;
            await systems.UpdateAsync(system.Id, system, cancellationToken);

            connector.Name = name;
            connector.ErpType = ErpVendors.OfType(connector.ErpType) == vendor ? connector.ErpType : ErpVendors.TypeOf(vendor, name);
            connector.ConnectionType = type;
            connector.ExternalAddress = ErpConnectionTypes.PushOnly(type) ? request.EndpointUrl!.Trim() : null;
            if (request.CompanyCode is not null) connector.CompanyCode = IntegrationText.Clean(request.CompanyCode);
            if (request.Currency is not null) connector.Currency = IntegrationText.Clean(request.Currency)?.ToUpperInvariant();
            if (request.Status is not null) connector.Status = Inactive(request.Status) ? ErpConnectorStatus.Inactive : ErpConnectorStatus.Active;
            connector.UpdatedAt = now;
            connector.UpdatedBy = caller.Actor.Name;
            await connectors.UpdateAsync(connector.Id, connector, cancellationToken);
            await eventLogger.LogAsync("ErpConnector", connector.Id, $"{connector.Code} {connector.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { connector.Id, connector.Code, SystemId = system.Id, SystemCode = system.Code });
        }, A360Actions.Edit);

    /// <summary>Checks the ERP answers now (its health path, or its endpoint URL); the result shows as Connected / Disconnected.</summary>
    private static Task<IResult> TestConnectionAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, ErpConnectorRepository connectors, IntegrationHealthMonitor monitor,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            if (ErpConnectionTypes.PushOnly(connector.ConnectionType))
                return Results.Conflict(new { message = $"{connector.Name} is a {connector.ConnectionType} connection: the engine can't open it. An agent there pushes the records in with an API key." });
            if (await systems.GetVisibleAsync(connector.SystemId, caller.ClientId, cancellationToken) is not { BaseUrl: not null } system)
                return Results.Conflict(new { message = $"{connector.Name} has no endpoint URL." });
            var response = await monitor.CheckAsync(system, IntegrationTriggers.Manual, cancellationToken);
            return Results.Ok(new { Connected = response.Success, response.StatusCode, response.DurationMs, response.Error, response.Url });
        }, A360Actions.Edit);

    /// <summary>Sync now: runs every flow of the ERP that is active and set up.</summary>
    private static Task<IResult> SyncConnectionAsync(
        string id, HttpContext context, ErpConnectorRepository connectors, SyncService sync, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            if (connector.Status != ErpConnectorStatus.Active) return Results.Conflict(new { message = $"{connector.Name} is disconnected: connect it before syncing." });
            return Results.Ok(SyncScreenEndpoints.SystemSync(await sync.RunForSystemAsync(connector.SystemId, connector.Name, caller.ClientId, caller.Actor.Name, cancellationToken)));
        }, A360Actions.Edit);

    /// <summary>Connects or disconnects the ERP: its connector and its system go together, so nothing is called while it is off.</summary>
    private static Task<IResult> ConnectionStatusAsync(
        string id, ErpConnectionStatusRequest request, HttpContext context, IntegrationSystemRepository systems, ErpConnectorRepository connectors,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            var status = IntegrationText.Pick(request.Status, ErpConnectorStatus.All, "");
            if (status.Length == 0) throw new IntegrationValidationException(new IntegrationErrors { { "Status", "Status is Active or Inactive" } });
            var now = DateTime.UtcNow;
            connector.Status = status;
            connector.UpdatedAt = now;
            connector.UpdatedBy = caller.Actor.Name;
            await connectors.UpdateAsync(connector.Id, connector, cancellationToken);
            if (await systems.GetVisibleAsync(connector.SystemId, caller.ClientId, cancellationToken) is { } system)
            {
                system.Status = status;   // Active / Inactive are the same words for both
                system.UpdatedAt = now;
                system.UpdatedBy = caller.Actor.Name;
                await systems.UpdateAsync(system.Id, system, cancellationToken);
            }

            await eventLogger.LogAsync("ErpConnector", connector.Id, $"{connector.Code} {connector.Name}: {status}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { connector.Id, connector.Status });
        }, A360Actions.Edit);

    /// <summary>Removes the connection: refused while it has flows or postings waiting. The ERP system goes too unless something else uses it.</summary>
    private static Task<IResult> DeleteConnectionAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, ErpConnectorRepository connectors, ErpPostingRepository postings,
        IntegrationEndpointRepository endpoints, SyncJobRepository jobs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            var flows = await jobs.CountForSystemAsync(connector.SystemId, cancellationToken);
            if (flows > 0) return Results.Conflict(new { message = $"{connector.Name} has {flows} integration flow(s). Delete them first, or set the connection Inactive." });
            var open = await postings.CountOpenAsync(connector.Id, cancellationToken);
            if (open > 0) return Results.Conflict(new { message = $"{open} posting(s) to {connector.Name} are still waiting. Let them finish or cancel them first." });

            var now = DateTime.UtcNow;
            connector.IsDeleted = true;
            connector.UpdatedAt = now;
            connector.UpdatedBy = caller.Actor.Name;
            await connectors.UpdateAsync(connector.Id, connector, cancellationToken);
            await eventLogger.LogAsync("ErpConnector", connector.Id, $"{connector.Code} {connector.Name}", EventAction.Deleted, cancellationToken);

            var stillUsed = await connectors.CountForSystemAsync(connector.SystemId, cancellationToken) + await endpoints.CountForSystemAsync(connector.SystemId, cancellationToken) > 0;
            if (!stillUsed && await systems.GetVisibleAsync(connector.SystemId, caller.ClientId, cancellationToken) is { } system)
            {
                system.IsDeleted = true;
                system.SecretProtected = null;
                system.UpdatedAt = now;
                system.UpdatedBy = caller.Actor.Name;
                await systems.UpdateAsync(system.Id, system, cancellationToken);
                await eventLogger.LogAsync("IntegrationSystem", system.Id, $"{system.Code} {system.Name}", EventAction.Deleted, cancellationToken);
            }

            return Results.NoContent();
        }, A360Actions.Delete);

    private static IntegrationFlowRow FlowRow(SyncJob flow, ErpData data, DateTime now)
    {
        var system = data.Systems.GetValueOrDefault(flow.SystemId);
        var row = SyncScreenEndpoints.Row(flow, system, now);
        var connector = data.Connectors.First(c => c.SystemId == flow.SystemId);
        return new IntegrationFlowRow(row.Id, row.Code, row.Name, flow.Direction, flow.Entity, flow.RecordType, connector.Id, connector.Name, VendorOf(connector, system),
            connector.ErpType, row.Status, row.Ready, row.Missing, row.Schedule, row.LastRunAt, row.LastRunStatus, row.MappedFields, row.NextRunAt);
    }

    private static Task<IResult> FlowsAsync(
        string? search, string? erpId, string? status, int? page, int? pageSize, HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            var now = DateTime.UtcNow;
            var erpSystem = erpId is null ? null : data.Connectors.FirstOrDefault(c => c.Id == erpId || c.Code.Equals(erpId, StringComparison.OrdinalIgnoreCase))?.SystemId;
            var rows = data.Flows
                .Where(f => erpId is null || f.SystemId == erpSystem)
                .Select(f => FlowRow(f, data, now))
                .Where(r => (string.IsNullOrWhiteSpace(status) || r.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
                            && (string.IsNullOrWhiteSpace(search) || r.FlowName.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                                || r.DataObject.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)))
                .OrderBy(r => r.FlowName, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(IntegrationPage<IntegrationFlowRow>.Slice(rows, page, pageSize, 10));
        }, A360Actions.View);

    private static Task<IResult> FlowOptionsAsync(
        HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            return Results.Ok(new
            {
                Directions = IntegrationDirections.WithBoth, DataObjects = IntegrationDataObjects.All.Select(o => o.Name), Schedules = SyncSchedule.Presets,
                Erps = data.Connectors.Where(c => c.Status == ErpConnectorStatus.Active)
                    .Select(c => new { c.Id, c.Code, c.Name, Vendor = VendorOf(c, data.Systems[c.SystemId]), c.ErpType })
            });
        }, A360Actions.View);

    private static async Task<SaveSyncJobRequest> FlowRequestAsync(
        SaveIntegrationFlowRequest r, SyncJob? existing, ErpConnectorRepository connectors, string? clientId, CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var connector = string.IsNullOrWhiteSpace(r.ErpId) ? null : await connectors.FindAsync(r.ErpId.Trim(), clientId, cancellationToken);
        if (connector is null) errors.Add("ErpId", "Choose the ERP");
        if (IntegrationText.Clean(r.DataObject) is null) errors.Add("DataObject", "Choose the data object");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        var data = IntegrationDataObjects.Find(r.DataObject);
        var dataChanged = existing is not null && !string.Equals(existing.Entity, r.DataObject!.Trim(), StringComparison.OrdinalIgnoreCase);
        var request = existing is null
            ? new SaveSyncJobRequest(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null)
            : SyncJobEndpoints.RequestFrom(existing);
        request = request with
        {
            Name = r.FlowName, Description = r.Description ?? existing?.Description, SystemId = connector!.SystemId, Direction = r.Direction,
            Entity = data?.Name ?? r.DataObject!.Trim(), RecordType = data?.RecordType ?? (dataChanged ? "" : existing?.RecordType),
            TargetModule = data?.Module ?? (dataChanged ? "" : existing?.TargetModule), Enabled = r.Enabled
        };
        if (r.Schedule is not null) request = request with { Schedule = r.Schedule, IntervalMinutes = null, DailyAt = null };
        if (r.ScheduleTimeZone is not null) request = request with { ScheduleTimeZone = r.ScheduleTimeZone };
        if (existing is not null && existing.SystemId != connector.SystemId) request = request with { EndpointCode = null, OutboundEndpointCode = null };
        return request;
    }

    private static Task<IResult> CreateFlowAsync(
        SaveIntegrationFlowRequest request, HttpContext context, SyncJobRepository jobs, ErpConnectorRepository connectors, IntegrationSystemRepository systems,
        IntegrationEndpointRepository endpoints, IntegrationNumbers numbers, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var save = await FlowRequestAsync(request, null, connectors, caller.ClientId, cancellationToken);
            var now = DateTime.UtcNow;
            var job = new SyncJob
            {
                Status = SyncJobStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await SyncJobEndpoints.ApplyAsync(job, save, jobs, systems, endpoints, caller.ClientId, now, cancellationToken);
            job.Code = await numbers.JobAsync(caller.ClientId, cancellationToken);
            job = await jobs.CreateAsync(job, cancellationToken);
            await eventLogger.LogAsync("SyncJob", job.Id, $"{job.Code} {job.Name}", EventAction.Created, cancellationToken);
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            return Results.Created($"/api/integration-engine/sync/jobs/{job.Id}", FlowRow(job, data, now));
        }, A360Actions.Create);

    private static Task<IResult> UpdateFlowAsync(
        string id, SaveIntegrationFlowRequest request, HttpContext context, SyncJobRepository jobs, ErpConnectorRepository connectors, IntegrationSystemRepository systems,
        IntegrationEndpointRepository endpoints, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await jobs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } job) return Results.NotFound();
            var now = DateTime.UtcNow;
            if (job.LeaseUntil > now) return Results.Conflict(new { message = $"{job.Name} is running. Change it when the run has finished." });
            var save = await FlowRequestAsync(request, job, connectors, caller.ClientId, cancellationToken);
            await SyncJobEndpoints.ApplyAsync(job, save, jobs, systems, endpoints, caller.ClientId, now, cancellationToken);
            job.UpdatedAt = now;
            job.UpdatedBy = caller.Actor.Name;
            await jobs.UpdateAsync(job.Id, job, cancellationToken);
            await eventLogger.LogAsync("SyncJob", job.Id, $"{job.Code} {job.Name}", EventAction.Updated, cancellationToken);
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            return Results.Ok(FlowRow(job, data, now));
        }, A360Actions.Edit);

    private static Task<IResult> RunFlowAsync(
        string id, HttpContext context, SyncService sync, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await sync.RunNowAsync(id, caller.ClientId, caller.Actor.Name, cancellationToken)), A360Actions.Edit);

    /// <summary>Integration Overview and Integration Health: connections, flows, and how syncs and postings went in the last 30 days.</summary>
    private static Task<IResult> OverviewAsync(
        HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, ErpPostingRepository postings, SyncRunRepository runStore,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            var rows = data.Connectors.Select(c => Row(c, data.Systems[c.SystemId], data)).ToList();
            var flowIds = data.Flows.Select(f => f.Id).ToHashSet();
            var runs = data.Activity.RunsByJob.Values.Where(r => flowIds.Contains(r.JobId)).ToList();
            var connectorIds = data.Connectors.Select(c => c.Id).ToHashSet();
            var posts = data.Activity.PostingsByConnector.Values.Where(p => connectorIds.Contains(p.ConnectorId)).ToList();
            var finishedRuns = runs.Sum(r => r.Runs - r.Running);
            var okRuns = runs.Sum(r => r.Succeeded);
            var waiting = await postings.CountByStatusAsync(caller.ClientId, null, cancellationToken);
            var day = (await runStore.StatsByJobAsync(caller.ClientId, DateTime.UtcNow.AddHours(-24), null, cancellationToken)).Where(r => flowIds.Contains(r.JobId)).ToList();
            var issues = new List<string>();
            issues.AddRange(rows.Where(r => r.Status == "Disconnected").Select(r => $"{r.SystemName} doesn't answer"));
            issues.AddRange(data.Flows.Where(f => f.Status == SyncJobStatus.Active && f.LastRunStatus == SyncRunStatus.Failed).Select(f => $"The last run of {f.Name} failed"));
            if (posts.Sum(p => p.Failed) is > 0 and var failedPosts) issues.Add($"{failedPosts} ERP posting(s) failed");
            return Results.Ok(new
            {
                Connections = rows.Count, Connected = rows.Count(r => r.Status == "Connected"), Disconnected = rows.Count(r => r.Status == "Disconnected"),
                NotTested = rows.Count(r => r.Status == "Not Tested"), Flows = data.Flows.Count, ActiveFlows = data.Flows.Count(f => f.Status == SyncJobStatus.Active),
                SyncJobs24Hours = day.Sum(r => r.Runs), NextScheduledSync = data.Flows.Where(f => f.Status == SyncJobStatus.Active).Select(f => f.NextRunAt).Min(),
                LastSync = rows.Select(r => r.LastSyncAt).Max(), OpenIssues = issues.Count, Issues = issues.Take(10), Inactive = rows.Count(r => r.Status == "Inactive"),
                FlowsNeedingSetup = data.Flows.Count(f => !SyncJobSetup.Ready(f)),
                Health = new
                {
                    SyncSuccessRate = IntegrationLabels.Percent(okRuns, finishedRuns), Runs30Days = finishedRuns, SucceededRuns = okRuns,
                    PartialRuns = runs.Sum(r => r.WithErrors), FailedRuns = runs.Sum(r => r.Failed), Records30Days = runs.Sum(r => r.Records), FailedRecords30Days = runs.Sum(r => r.FailedRecords),
                    Posted30Days = posts.Sum(p => p.Posted), PostingFailures30Days = posts.Sum(p => p.Failed),
                    PostingsWaiting = waiting.GetValueOrDefault(ErpPostingStatus.Pending) + waiting.GetValueOrDefault(ErpPostingStatus.Posting)
                },
                Erps = rows.Select(r => new { r.Id, r.SystemName, r.Vendor, r.Status, r.Flows, r.LastSyncAt })
            });
        }, A360Actions.View);

    /// <summary>Sync Jobs (Recent): the latest runs of ERP flows (one flow with flowId).</summary>
    private static Task<IResult> SyncJobsAsync(
        string? flowId, int? limit, DateTime? from, DateTime? to, HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, SyncRunRepository runs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            var ids = data.Flows.Where(f => flowId is null || f.Id == flowId).Select(f => f.Id).ToList();
            var (items, _) = await runs.ListAsync(new SyncRunQuery(caller.ClientId, ids, from?.ToUniversalTime(), to?.ToUniversalTime()), Math.Clamp(limit ?? 10, 1, 200), cancellationToken);
            return Results.Ok(SyncScreenEndpoints.RunRows(items, data.Flows));
        }, A360Actions.View);

    /// <summary>Data Mapping panel: a flow's Asset360 ⇄ ERP fields (without flowId: the first flow). Saved with PUT /sync/jobs/{id}/mapping.</summary>
    private static Task<IResult> DataMappingAsync(
        string? flowId, HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var data = await LoadAsync(caller.ClientId, systems, activity, cancellationToken);
            var flow = flowId is null ? data.Flows.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault() : data.Flows.FirstOrDefault(f => f.Id == flowId);
            return flow is null ? Results.NotFound() : Results.Ok(SyncScreenEndpoints.MappingView(flow));
        }, A360Actions.View);
}
