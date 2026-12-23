using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

namespace A360.SharedPlatform.Api.IntegrationEngine.ThirdPartySystems;

/// <summary>
/// The Add Integration form. SystemName and ShortCode are required, and so is IntegrationType (free text such as REST API,
/// Web Service or BACnet / API). Category defaults from the system type. Status is Active, Inactive or In Progress.
/// BaseUrl and the sign-in can be given here or added later on the system.
/// </summary>
public sealed record SaveThirdPartyIntegrationRequest(
    string? SystemName, string? ShortCode, string? SystemType, string? Category, string? IntegrationType, string? Direction, string? DataExchanged, string? Status,
    string? BaseUrl = null, string? Vendor = null, string? Description = null, string? ContactName = null, string? ContactEmail = null);

/// <summary>A row of the Third-Party Integrations list.</summary>
public sealed record ThirdPartyRow(
    string Id, string Code, string Name, string Category, string? SystemType, string Group, string? IntegrationType, string? Direction, string? DataExchanged,
    string Status, string? StatusReason, DateTime? LastSyncAt, long Records30Days, string? BaseUrl, bool? Reachable);

/// <summary>
/// Third-Party Systems screen: the summary tiles, the list (search, category, system type, status, paging), the
/// architecture panel and "Common Third-Party Systems" cards, the Add Integration form, edit, delete and export. These are
/// the same systems as /systems. ERP systems are shown on the ERP Integration screen and left out here unless includeErp=true.
/// </summary>
public static class ThirdPartyScreenEndpoints
{
    private const string Entity = "IntegrationSystem";

    /// <summary>Suggestions for the Integration Type box (any text is taken).</summary>
    public static readonly string[] IntegrationTypes =
        ["REST API", "Web Service (SOAP)", "BACnet / API", "SNMP / API", "MQTT", "Modbus", "OPC UA", "Webhook", "Database", "File (SFTP)", "LDAP / SCIM"];

    public static void MapThirdPartyScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/third-party-systems").WithTags("Integration Engine · Third-party Systems");
        group.MapGet("", ListAsync).WithName("GetThirdPartyIntegrations");
        group.MapGet("/summary", SummaryAsync).WithName("GetThirdPartyIntegrationSummary");
        group.MapGet("/options", () => Results.Ok(new
        {
            SystemTypes = IntegrationSystemTypes.All, Categories = IntegrationCategories.All, IntegrationTypes, Directions = IntegrationDirections.WithBoth,
            Statuses = IntegrationSystemStatus.All, Filters = new[] { IntegrationSystemStatus.Active, IntegrationSystemStatus.InProgress, IntegrationSystemStatus.Failed, IntegrationSystemStatus.Inactive },
            Groups = IntegrationSystemTypes.Groups, ExportFormats = RbacExport.Formats,
            CategoryOfType = IntegrationSystemTypes.All.ToDictionary(t => t, IntegrationSystemTypes.CategoryOf)
        })).WithName("GetThirdPartyIntegrationOptions");
        group.MapGet("/export", ExportAsync).WithName("ExportThirdPartyIntegrations");
        group.MapGet("/sync-jobs", RunsAsync).WithName("GetThirdPartySyncJobs");
        group.MapPost("/{id}/sync", SyncAsync).WithName("SyncThirdPartyIntegration");
        group.MapPut("/{id}/status", IntegrationSystemEndpoints.StatusAsync).WithName("SetThirdPartyIntegrationStatus");
        group.MapGet("/{id}", GetAsync).WithName("GetThirdPartyIntegration");
        group.MapPost("", CreateAsync).WithName("CreateThirdPartyIntegration");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateThirdPartyIntegration");
        group.MapDelete("/{id}", IntegrationSystemEndpoints.DeleteAsync).WithName("DeleteThirdPartyIntegration");
    }

    private static async Task<List<ThirdPartyRow>> RowsAsync(
        string? clientId, bool includeErp, IntegrationSystemRepository systems, IntegrationActivity activity, CancellationToken cancellationToken)
    {
        var snapshot = await activity.LoadAsync(clientId, DateTime.UtcNow.AddDays(-30), cancellationToken);
        var erpSystems = snapshot.Connectors.Select(c => c.SystemId).ToHashSet();
        return (await systems.SearchAsync(clientId, null, null, null, cancellationToken))
            .Where(s => includeErp || (!erpSystems.Contains(s.Id) && s.Category != IntegrationCategories.Erp))
            .Select(s =>
            {
                var act = snapshot.BySystem.GetValueOrDefault(s.Id) ?? SystemActivity.None;
                var (status, reason) = IntegrationActivity.StatusOf(s, act);
                return new ThirdPartyRow(s.Id, s.Code, s.Name, s.Category, s.SystemType, IntegrationSystemTypes.GroupOf(s.SystemType), s.IntegrationType, s.Direction,
                    s.DataExchanged, status, reason, act.LastSyncAt, act.Records, s.BaseUrl, s.LastCheckOk);
            })
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<ThirdPartyRow> Filter(IEnumerable<ThirdPartyRow> rows, string? search, string? category, string? systemType, string? group, string? status) =>
        rows.Where(r =>
            (string.IsNullOrWhiteSpace(category) || category.Equals("All Categories", StringComparison.OrdinalIgnoreCase) || r.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(systemType) || IntegrationText.List(systemType.Split(',')).Contains(r.SystemType ?? IntegrationSystemTypes.Other, StringComparer.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(group) || r.Group.Equals(group.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(status) || r.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Code, r.Category, r.SystemType, r.IntegrationType, r.DataExchanged }
                .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true)));

    private static Task<IResult> ListAsync(
        string? search, string? category, string? systemType, string? group, string? status, bool? includeErp, int? page, int? pageSize, HttpContext context,
        IntegrationSystemRepository systems, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = Filter(await RowsAsync(caller.ClientId, includeErp ?? false, systems, activity, cancellationToken), search, category, systemType, group, status).ToList();
            return Results.Ok(IntegrationPage<ThirdPartyRow>.Slice(rows, page, pageSize, 5));
        }, A360Actions.View);

    /// <summary>Tiles (Total, Active, In Progress, Failed, Data Exchanged 30 days), the architecture groups and the "Common Third-Party Systems" cards.</summary>
    private static Task<IResult> SummaryAsync(
        bool? includeErp, HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, IntegrationCallLogRepository logs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = await RowsAsync(caller.ClientId, includeErp ?? false, systems, activity, cancellationToken);
            var exchanged = rows.Sum(r => r.Records30Days);
            var codes = rows.Select(r => r.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var calls = (await logs.FiguresAsync(caller.ClientId, DateTime.UtcNow.AddDays(-30), cancellationToken)).Where(c => c.SystemCode is not null && codes.Contains(c.SystemCode)).ToList();
            var made = calls.Sum(c => c.Calls);
            int Count(string status) => rows.Count(r => r.Status == status);
            return Results.Ok(new
            {
                Total = rows.Count, Active = Count(IntegrationSystemStatus.Active), InProgress = Count(IntegrationSystemStatus.InProgress),
                Failed = Count(IntegrationSystemStatus.Failed), Inactive = Count(IntegrationSystemStatus.Inactive),
                Calls30Days = made, AvgLatencyMs = made == 0 ? (double?)null : Math.Round(calls.Sum(c => c.AverageMs * c.Calls) / made),
                SuccessRate = IntegrationLabels.Percent(made - calls.Sum(c => c.Failures), made), DataExchanged30Days = exchanged, DataExchanged30DaysLabel = IntegrationLabels.Compact(exchanged),
                Architecture = IntegrationSystemTypes.Groups.Select(g => new
                {
                    Group = g, Systems = rows.Where(r => r.Group == g).Select(r => new { r.Id, r.Name, r.Status }).ToList()
                }).Where(g => g.Systems.Count > 0 || g.Group is not ("ERP" or "HR / Payroll (HRIS)")).ToList(),
                CommonSystems = IntegrationSystemTypes.All.Where(t => t is not (IntegrationSystemTypes.Erp or IntegrationSystemTypes.Other)).Select(t => new
                {
                    SystemType = t, Total = rows.Count(r => r.SystemType == t),
                    Connected = rows.Count(r => r.SystemType == t && r.Status == IntegrationSystemStatus.Active)
                }).Where(c => c.Total > 0 || c.SystemType is IntegrationSystemTypes.Vms or IntegrationSystemTypes.Acs or IntegrationSystemTypes.Bms
                    or IntegrationSystemTypes.Nms or IntegrationSystemTypes.Gis or IntegrationSystemTypes.Hris or IntegrationSystemTypes.Itsm or IntegrationSystemTypes.Cmms).ToList()
            });
        }, A360Actions.View);

    private static Task<IResult> ExportAsync(
        string? format, string? ids, string? search, string? category, string? systemType, string? group, string? status, bool? includeErp, HttpContext context,
        IntegrationSystemRepository systems, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = Filter(await RowsAsync(caller.ClientId, includeErp ?? false, systems, activity, cancellationToken), search, category, systemType, group, status)
                .Where(r => IntegrationText.List(ids?.Split(',')) is var chosen && (chosen.Count == 0 || chosen.Contains(r.Id)));
            return RbacExport.File(format, "third-party-integrations",
                ["Code", "System / Application", "Category", "System Type", "Integration Type", "Direction", "Data Exchanged", "Status", "Last Sync (UTC)", "Records (30 days)"],
                rows.Select(r => new[]
                {
                    r.Code, r.Name, r.Category, r.SystemType, r.IntegrationType, r.Direction, r.DataExchanged, r.Status, r.LastSyncAt?.ToString("yyyy-MM-dd HH:mm"),
                    r.Records30Days.ToString()
                }));
        }, A360Actions.View);

    /// <summary>Recent Sync Jobs: the latest runs of the non-ERP systems' jobs.</summary>
    private static Task<IResult> RunsAsync(
        DateTime? from, DateTime? to, int? limit, HttpContext context, IntegrationSystemRepository systems, ErpConnectorRepository connectors, SyncJobRepository jobs,
        SyncRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var erp = (await connectors.SearchAsync(caller.ClientId, null, null, cancellationToken)).Select(c => c.SystemId)
                .Concat((await systems.SearchAsync(caller.ClientId, null, IntegrationCategories.Erp, null, cancellationToken)).Select(s => s.Id)).ToHashSet();
            var own = (await jobs.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Where(j => !erp.Contains(j.SystemId)).ToList();
            var (items, total) = await runs.ListAsync(new SyncRunQuery(caller.ClientId, own.Select(j => j.Id).ToList(), from?.ToUniversalTime(), to?.ToUniversalTime()),
                Math.Clamp(limit ?? 10, 1, 200), cancellationToken);
            return Results.Ok(new { Items = SyncScreenEndpoints.RunRows(items, own), Total = total });
        }, A360Actions.View);

    /// <summary>Sync now (or retry): runs every job of the system that is active and set up.</summary>
    private static Task<IResult> SyncAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, SyncService sync, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            if (system.Status != IntegrationSystemStatus.Active) return Results.Conflict(new { message = $"{system.Name} is {system.Status?.ToLowerInvariant()}: activate it before syncing." });
            return Results.Ok(SyncScreenEndpoints.SystemSync(await sync.RunForSystemAsync(system.Id, system.Name, caller.ClientId, caller.Actor.Name, cancellationToken)));
        }, A360Actions.Edit);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, IntegrationActivity activity, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            var snapshot = await activity.LoadAsync(caller.ClientId, DateTime.UtcNow.AddDays(-30), cancellationToken);
            var act = snapshot.BySystem.GetValueOrDefault(system.Id) ?? SystemActivity.None;
            var (status, reason) = IntegrationActivity.StatusOf(system, act);
            return Results.Ok(new
            {
                System = IntegrationSystemView.From(system), Status = status, StatusReason = reason, Activity = act,
                Jobs = snapshot.Jobs.Where(j => j.SystemId == system.Id).Select(j => new { j.Id, j.Code, j.Name, j.Direction, j.Status, j.LastRunAt, LastRun = IntegrationLabels.Run(j.LastRunStatus) })
            });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveThirdPartyIntegrationRequest request, HttpContext context, IntegrationSystemRepository systems, IntegrationNumbers numbers, IntegrationSecrets secrets,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            Require(request);
            var now = DateTime.UtcNow;
            var system = new IntegrationSystem
            {
                Status = IntegrationSystemStatus.InProgress, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await IntegrationSystemEndpoints.ApplyAsync(system, ToSystem(request, null), systems, secrets, settings, caller.ClientId, cancellationToken);
            system = await systems.CreateAsync(system, cancellationToken);
            await eventLogger.LogAsync(Entity, system.Id, $"{system.Code} {system.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/third-party-systems/{system.Id}", IntegrationSystemView.From(system));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveThirdPartyIntegrationRequest request, HttpContext context, IntegrationSystemRepository systems, IntegrationSecrets secrets,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            Require(request);
            await IntegrationSystemEndpoints.ApplyAsync(system, ToSystem(request, system), systems, secrets, settings, caller.ClientId, cancellationToken);
            system.UpdatedAt = DateTime.UtcNow;
            system.UpdatedBy = caller.Actor.Name;
            await systems.UpdateAsync(system.Id, system, cancellationToken);
            await eventLogger.LogAsync(Entity, system.Id, $"{system.Code} {system.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(IntegrationSystemView.From(system));
        }, A360Actions.Edit);

    private static void Require(SaveThirdPartyIntegrationRequest request)
    {
        var errors = new IntegrationErrors();
        if (string.IsNullOrWhiteSpace(request.ShortCode)) errors.Add("ShortCode", "Short code is required, e.g. GEN");
        if (string.IsNullOrWhiteSpace(request.IntegrationType)) errors.Add("IntegrationType", "Integration type is required, e.g. REST API");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);
    }

    /// <summary>The form as a system save; an edit keeps everything the form doesn't show (address, sign-in, headers).</summary>
    private static SaveIntegrationSystemRequest ToSystem(SaveThirdPartyIntegrationRequest r, IntegrationSystem? existing) => new(
        r.ShortCode, r.SystemName, r.Description ?? existing?.Description, r.Category, r.Vendor ?? existing?.Vendor, existing?.Environment,
        r.BaseUrl ?? existing?.BaseUrl, existing?.AuthType, existing?.AuthUserName, existing?.ApiKeyHeader, existing?.TokenUrl, existing?.TokenScope, null,
        existing?.Headers, existing?.TimeoutSeconds, existing?.HealthPath, r.ContactName ?? existing?.ContactName, r.ContactEmail ?? existing?.ContactEmail,
        r.Status ?? existing?.Status ?? IntegrationSystemStatus.InProgress, r.SystemType, r.IntegrationType, r.Direction, r.DataExchanged ?? "");
}
