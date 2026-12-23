using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.IntegrationEngine.DataSync;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

/// <summary>Create API Key: Key Name*, Scope ("Reports: Read" …), Expires In ("30 days" … "2 years").</summary>
public sealed record CreateApiKeyRequest(string? Name, string? Scope, List<string>? Scopes, string? ExpiresIn, DateTime? ExpiresAt);

public sealed record RevokeApiKeyRequest(string? Reason);

/// <summary>
/// Report API keys: created by people allowed to create in Shared Platform Services; a key acts with its creator's
/// permissions as they were then, on standard and shared reports and dashboards of the creator's client only.
/// </summary>
public sealed class ReportApiKeyService(ReportApiKeyRepository keys, ReportingEngineSettings settings)
{
    public const string Prefix = "a360r_";
    public const string Header = "X-Report-Key";

    public static readonly IReadOnlyDictionary<string, int> Expiries = new Dictionary<string, int>
    {
        ["30 days"] = 30, ["90 days"] = 90, ["6 months"] = 182, ["1 year"] = 365, ["2 years"] = 730
    };

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();

    public Task<IReadOnlyList<ReportApiKey>> SearchAsync(string? status, bool mine, PlatformCaller caller, CancellationToken cancellationToken) =>
        keys.SearchAsync(caller.ClientId, !mine && (caller.Actor.FullAccess || caller.Allows(A360Actions.View)) ? null : caller.Actor.Keys, status, cancellationToken);

    public async Task<(ReportApiKey Key, string Secret)> CreateAsync(CreateApiKeyRequest request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (caller.Actor.IsService) throw PlatformException.Forbidden("API keys are created by people");
        if (!caller.Allows(A360Actions.Create)) throw PlatformException.Forbidden($"Creating an API key needs the create permission of {PlatformAccess.PermissionModule}");
        var name = ReportText.Clean(request.Name, 80) ?? throw PlatformException.Invalid("Key name is required");
        var scopes = ReportApiScopes.Parse(request.Scopes ?? (request.Scope is null ? [ReportApiScopes.Labels.Keys.First()] : [request.Scope]));
        if (scopes is not { Count: > 0 }) throw PlatformException.Invalid($"Scope is one of {string.Join(", ", ReportApiScopes.Labels.Keys)}");
        var now = DateTime.UtcNow;
        DateTime expires;
        if (request.ExpiresAt is { } at) expires = at.ToUniversalTime();
        else if (request.ExpiresIn is null) expires = now.AddDays(365);
        else if (Expiries.FirstOrDefault(e => e.Key.Equals(request.ExpiresIn.Trim(), StringComparison.OrdinalIgnoreCase)) is { Key: not null } choice) expires = now.AddDays(choice.Value);
        else throw PlatformException.Invalid($"Expires in is one of {string.Join(", ", Expiries.Keys)}");
        if (expires <= now.AddHours(1) || expires > now.AddDays(settings.MaxApiKeyDays)) throw PlatformException.Invalid($"A key lives from an hour to {settings.MaxApiKeyDays} days");

        var secret = Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var key = new ReportApiKey
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, Name = name, Scopes = scopes, KeyHash = Hash(secret), KeyPrefix = secret[..12], IssuedAt = now,
            ExpiresAt = expires, Owner = caller.Actor.Name, OwnerKeys = caller.Actor.Keys.ToList(), Access = ReportAccess.Snapshot(caller),
            Status = ReportApiKeyStatus.Active, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now
        };
        await keys.CreateAsync(key, cancellationToken);
        return (key, secret);
    }

    public async Task<ReportApiKey> RevokeAsync(string id, string? reason, bool delete, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var key = await OwnedAsync(id, caller, delete ? A360Actions.Delete : A360Actions.Edit, cancellationToken);
        key.Status = ReportApiKeyStatus.Revoked;
        key.RevokedAt ??= DateTime.UtcNow;
        key.RevokedBy ??= caller.Actor.Name + (reason is { Length: > 0 } ? $": {ReportText.Clean(reason, 200)}" : "");
        key.IsDeleted = delete;
        key.UpdatedAt = DateTime.UtcNow;
        key.UpdatedBy = caller.Actor.Name;
        await keys.UpdateAsync(key.Id, key, cancellationToken);
        return key;
    }

    /// <summary>A new secret for the key (the old one stops working); its permissions are taken again from the caller.</summary>
    public async Task<(ReportApiKey Key, string Secret)> RotateAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var key = await OwnedAsync(id, caller, A360Actions.Edit, cancellationToken);
        if (key.Status != ReportApiKeyStatus.Active) throw PlatformException.Conflict($"{key.Name} is revoked; create a new key");
        var secret = Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        key.KeyHash = Hash(secret);
        key.KeyPrefix = secret[..12];
        key.Access = ReportAccess.Snapshot(caller);
        key.UpdatedAt = DateTime.UtcNow;
        key.UpdatedBy = caller.Actor.Name;
        await keys.UpdateAsync(key.Id, key, cancellationToken);
        return (key, secret);
    }

    /// <summary>The caller behind a key from the request (X-Report-Key, or Authorization: Bearer a360r_…), with the key; a 401 / 403 refusal otherwise.</summary>
    public async Task<(PlatformCaller Caller, ReportApiKey Key)> AuthenticateAsync(HttpContext context, string scope, CancellationToken cancellationToken) =>
        await AuthenticateAsync(await FindAsync(context, cancellationToken), context, scope, cancellationToken);

    /// <summary>The key a request carries, whether it may still be used or not; null for none or an unknown one.</summary>
    public async Task<ReportApiKey?> FindAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var raw = context.Request.Headers[Header].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            var authorization = context.Request.Headers.Authorization.ToString();
            if (authorization.StartsWith("Bearer " + Prefix, StringComparison.Ordinal)) raw = authorization["Bearer ".Length..];
        }

        return string.IsNullOrWhiteSpace(raw) || !raw.Trim().StartsWith(Prefix, StringComparison.Ordinal) ? null : await keys.GetByHashAsync(Hash(raw), cancellationToken);
    }

    public async Task<(PlatformCaller Caller, ReportApiKey Key)> AuthenticateAsync(ReportApiKey? key, HttpContext context, string scope, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (key is null || key.Status != ReportApiKeyStatus.Active || key.ExpiresAt <= now)
        {
            throw new PlatformException(StatusCodes.Status401Unauthorized, $"Send a valid, active report API key: Authorization: Bearer <API_KEY> (or the {Header} header)");
        }

        if (!key.Scopes.Contains(scope)) throw PlatformException.Forbidden($"This key's scope ({ReportApiScopes.Label(key.Scopes)}) doesn't include {scope}");
        await keys.NoteUseAsync(key.Id, now, context.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        return (ReportAccess.Caller(key.Access, $"API key {key.Name}", ["apikey:" + key.Id], key.ClientId, key.TenantId, asOwner: false), key);
    }

    public static object View(ReportApiKey k) => new
    {
        k.Id, k.Name, k.KeyPrefix, Scope = ReportApiScopes.Label(k.Scopes), k.Scopes, k.IssuedAt, k.ExpiresAt, k.Owner, k.LastUsedAt, k.LastUsedIp, k.Uses,
        Status = k.Status == ReportApiKeyStatus.Active && k.ExpiresAt <= DateTime.UtcNow ? "Expired" : k.Status, k.RevokedAt, k.RevokedBy,
        PermissionsFrom = k.Access.TakenAt
    };

    private async Task<ReportApiKey> OwnedAsync(string id, PlatformCaller caller, string action, CancellationToken cancellationToken)
    {
        var key = await keys.GetByIdAsync(id, cancellationToken);
        if (key is null || key.IsDeleted || (caller.ClientId is not null && key.ClientId != caller.ClientId)) throw PlatformException.NotFound($"API key {id} not found");
        var owns = !caller.Actor.IsService && key.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any();
        return owns || caller.Actor.FullAccess || caller.Allows(action)
            ? key
            : throw PlatformException.Forbidden($"Only the creator of {key.Name}, or someone allowed to {action} in {PlatformAccess.PermissionModule}, can do that");
    }
}

/// <summary>
/// Report Export (/api/reporting-engine/exports), API keys (/api-keys), the API Integration panel (/api-overview) and
/// the API for other systems with a key (/api/reporting-engine/external/v1, no sign-in).
/// </summary>
public static class ReportApiEndpoints
{
    public const string ExternalPath = "/api/reporting-engine/external";

    public static void MapReportApiEndpoints(this IEndpointRouteBuilder routes)
    {
        var exports = routes.MapGroup("/api/reporting-engine/exports").WithTags("Reporting Engine · Export API");
        exports.MapGet("/options", ExportOptionsAsync).WithName("GetReportExportOptions");
        exports.MapPost("", ExportNowAsync).WithName("ExportReportNow");
        exports.MapGet("/recent", RecentAsync).WithName("GetRecentReportExports");
        exports.MapGet("/{idOrNumber}/download", DownloadAsync).WithName("DownloadReportExport");

        var apiKeys = routes.MapGroup("/api/reporting-engine/api-keys").WithTags("Reporting Engine · Export API");
        apiKeys.MapGet("/options", () => Results.Ok(new { Scopes = ReportApiScopes.Labels.Keys, ExpiresIn = ReportApiKeyService.Expiries.Keys, Default = new { Scope = "Reports: Read", ExpiresIn = "1 year" } }))
            .WithName("GetReportApiKeyOptions");
        apiKeys.MapGet("", KeysAsync).WithName("GetReportApiKeys");
        apiKeys.MapPost("", CreateKeyAsync).WithName("CreateReportApiKey");
        apiKeys.MapPost("/{id}/rotate", RotateKeyAsync).WithName("RotateReportApiKey");
        apiKeys.MapPost("/{id}/revoke", (string id, RevokeApiKeyRequest? request, HttpContext c, ReportApiKeyService s, IEventLogger e, ICurrentUserAccessor u,
            ICallerAccessProvider a, CancellationToken t) => RevokeKeyAsync(id, request?.Reason, false, c, s, e, u, a, t)).WithName("RevokeReportApiKey");
        apiKeys.MapDelete("/{id}", (string id, HttpContext c, ReportApiKeyService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            RevokeKeyAsync(id, null, true, c, s, e, u, a, t)).WithName("DeleteReportApiKey");

        routes.MapGet("/api/reporting-engine/api-overview", Overview).WithTags("Reporting Engine · Export API").WithName("GetReportApiOverview");

        var external = routes.MapGroup(ExternalPath + "/v1").WithTags("Reporting Engine · External API (API key)");
        external.MapGet("/reports", ExternalReportsAsync).WithName("ExternalGetReports");
        external.MapGet("/reports/{idOrCode}", ExternalReportAsync).WithName("ExternalGetReport");
        external.MapPost("/reports/export", ExternalExportAsync).WithName("ExternalExportReport");
        external.MapGet("/dashboards", ExternalDashboardsAsync).WithName("ExternalGetDashboards");
        external.MapGet("/dashboards/{idOrCode}", ExternalDashboardAsync).WithName("ExternalGetDashboard");
    }

    private static IResult File(HttpContext context, ExportFile file, string? number)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "private, no-store";
        context.Response.Headers["X-Report-Rows"] = file.Rows.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers["X-Report-Limit-Reached"] = file.LimitReached ? "true" : "false";
        if (number is not null) context.Response.Headers["X-Export-Number"] = number;
        return Results.File(file.Content, file.ContentType, file.FileName);
    }

    private static string? Ip(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();

    // ── Report Export ───────────────────────────────────────────────────────

    /// <summary>The Report Export form: reports that can be exported, formats, options and date presets.</summary>
    private static Task<IResult> ExportOptionsAsync(
        HttpContext context, ReportService reports, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var today = DateTime.UtcNow.Date;
            return Results.Ok(new
            {
                Reports = (await reports.SearchAsync(null, null, null, null, caller, cancellationToken)).Where(r => r.CanExport)
                    .Select(r => new { r.Report.Id, r.Report.Code, r.Report.Name, r.Module, Type = r.Report.Kind, HasDates = ReportSources.Find(r.Report.Source)?.DateField is not null }),
                Formats = ExportFormats.Cards.Select(c => new { c.Format, c.Label, c.Extension, Protectable = ExportFormats.Protectable.Contains(c.Format) }),
                Options = new[]
                {
                    new { Key = "includeCharts", Label = "Include Charts & Visuals", Default = true },
                    new { Key = "includeSummary", Label = "Include Summary", Default = true },
                    new { Key = "detailed", Label = "Export All Data (Detailed)", Default = false },
                    new { Key = "passwordProtect", Label = "Password Protect File", Default = false }
                },
                DateRanges = new[]
                {
                    new { Label = "Last 7 days", From = today.AddDays(-6), To = today }, new { Label = "Last 30 days", From = today.AddDays(-29), To = today },
                    new { Label = "This month", From = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc), To = today },
                    new { Label = "Last 90 days", From = today.AddDays(-89), To = today }
                }
            });
        });

    /// <summary>Export Now: the file, numbered (X-Export-Number) and kept for Download history.</summary>
    private static Task<IResult> ExportNowAsync(
        ExportRequest request, HttpContext context, ExportService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (export, file) = await service.ExportAsync(request, caller, new ExportContext(Ip: Ip(context)), cancellationToken);
            await eventLogger.LogAsync("Report Export", export.Id, $"{export.Number} {export.ReportName} ({export.Format})", "Exported", cancellationToken);
            return File(context, file, export.Number);
        });

    /// <summary>Recent Exports / Download history: ?mine=true&amp;format=pdf&amp;search=&amp;page=&amp;pageSize=.</summary>
    private static Task<IResult> RecentAsync(
        bool? mine, string? format, string? search, int? page, int? pageSize, HttpContext context, ExportService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = ReportPaging.Of(page, pageSize, 5);
            var (items, total) = await service.RecentAsync(mine == true, format, search, skip, size, caller, cancellationToken);
            return Results.Ok(ReportPaging.Page(items.Select(e => new
            {
                e.Id, e.Number, e.ReportCode, e.ReportName, e.Module, e.Format, FormatLabel = ExportFormats.Cards.FirstOrDefault(c => c.Format == e.Format).Label ?? e.Format.ToUpperInvariant(),
                e.ExportedAt, e.ExportedBy, e.Rows, e.Size, e.FileName, e.From, e.To, e.Options, e.ScheduleCode, e.FileStored, e.FileExpiresAt,
                DownloadUrl = e.FileStored && e.FileExpiresAt > DateTime.UtcNow ? $"/api/reporting-engine/exports/{e.Id}/download" : null
            }).ToList(), total, number, size));
        });

    private static Task<IResult> DownloadAsync(
        string idOrNumber, HttpContext context, ExportService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (export, content) = await service.DownloadAsync(idOrNumber, caller, cancellationToken);
            return File(context, new ExportFile(content, export.ContentType ?? "application/octet-stream", export.FileName ?? $"{export.Number}.{export.Format}", export.Rows, export.Truncated),
                export.Number);
        });

    // ── API keys and overview ───────────────────────────────────────────────

    private static Task<IResult> KeysAsync(
        string? status, bool? mine, HttpContext context, ReportApiKeyService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await service.SearchAsync(status, mine == true, caller, cancellationToken)).Select(ReportApiKeyService.View)));

    private static Task<IResult> CreateKeyAsync(
        CreateApiKeyRequest request, HttpContext context, ReportApiKeyService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (key, secret) = await service.CreateAsync(request, caller, cancellationToken);
            await eventLogger.LogAsync("Report API Key", key.Id, $"{key.Name} ({key.KeyPrefix}…)", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/api-keys/{key.Id}",
                new { Key = ReportApiKeyService.View(key), ApiKey = secret, Notice = "Copy the key now: it is shown only once." });
        });

    private static Task<IResult> RotateKeyAsync(
        string id, HttpContext context, ReportApiKeyService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (key, secret) = await service.RotateAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync("Report API Key", key.Id, $"{key.Name} ({key.KeyPrefix}…)", "Key rotated", cancellationToken);
            return Results.Ok(new { Key = ReportApiKeyService.View(key), ApiKey = secret, Notice = "Copy the key now: it is shown only once. The old key no longer works." });
        });

    private static Task<IResult> RevokeKeyAsync(
        string id, string? reason, bool delete, HttpContext context, ReportApiKeyService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var key = await service.RevokeAsync(id, reason, delete, caller, cancellationToken);
            await eventLogger.LogAsync("Report API Key", key.Id, $"{key.Name} ({key.KeyPrefix}…)", delete ? EventAction.Deleted : "Revoked", cancellationToken);
            return delete ? Results.NoContent() : Results.Ok(ReportApiKeyService.View(key));
        });

    /// <summary>The API Integration panel: key endpoints and a sample request.</summary>
    private static IResult Overview(ReportingEngineSettings settings)
    {
        var baseUrl = settings.PublicApiBaseUrl.TrimEnd('/');
        return Results.Ok(new
        {
            BaseUrl = baseUrl,
            Authentication = $"Authorization: Bearer <API_KEY> (or the {ReportApiKeyService.Header} header). Create keys under API keys; a key is shown once.",
            Endpoints = new[]
            {
                new { Endpoint = "/reports", Method = "GET", Description = "List available reports (standard and shared)", Scope = ReportApiScopes.ReportsRead },
                new { Endpoint = "/reports/{id}", Method = "GET", Description = "Get report data (?page=&pageSize=&total=true plus report parameters)", Scope = ReportApiScopes.ReportsRead },
                new { Endpoint = "/reports/export", Method = "POST", Description = "Export a report as a file (PDF, Excel, CSV, Word, PowerPoint)", Scope = ReportApiScopes.ReportsExport },
                new { Endpoint = "/dashboards", Method = "GET", Description = "Get dashboards list", Scope = ReportApiScopes.DashboardsRead },
                new { Endpoint = "/dashboards/{id}", Method = "GET", Description = "Get dashboard data", Scope = ReportApiScopes.DashboardsRead }
            },
            SampleRequest = $"curl -X GET \\\n  {baseUrl}/reports \\\n  -H \"Authorization: Bearer <API_KEY>\" \\\n  -H \"Accept: application/json\"",
            Limits = new { settings.ApiMaxPageSize, settings.MaxExportRows }
        });
    }

    // ── External API (API key, no sign-in) ──────────────────────────────────

    private static async Task<IResult> ExternalAsync(HttpContext context, ReportApiKeyService keys, string scope, CancellationToken cancellationToken,
        Func<PlatformCaller, ReportApiKey, Task<IResult>> body)
    {
        var watch = Stopwatch.StartNew();
        var usage = context.RequestServices.GetRequiredService<ReportApiUsageService>();
        var address = context.RequestServices.GetRequiredService<SyncInboundService>().CallerIp(context);
        var key = await keys.FindAsync(context, cancellationToken);
        var (status, error) = (StatusCodes.Status500InternalServerError, (string?)"The call failed");
        try
        {
            var (caller, known) = await keys.AuthenticateAsync(key, context, scope, cancellationToken);
            await usage.CheckAsync(known, address, context, cancellationToken);
            var result = await body(caller, known);
            (status, error) = (result is IStatusCodeHttpResult { StatusCode: { } code } ? code : StatusCodes.Status200OK, null);
            return result;
        }
        catch (PlatformException refusal)
        {
            (status, error) = (refusal.StatusCode, refusal.Message);
            return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
        }
        finally
        {
            if (key is not null) await usage.LogAsync(key, context, address, status, watch.ElapsedMilliseconds, error);
        }
    }

    private static readonly string[] PageReserved = ["page", "pageSize", "total"];

    private static Task<IResult> ExternalReportsAsync(string? module, string? search, HttpContext context, ReportApiKeyService keys, ReportService reports,
        CancellationToken cancellationToken) =>
        ExternalAsync(context, keys, ReportApiScopes.ReportsRead, cancellationToken, async (caller, _) =>
            Results.Ok((await reports.SearchAsync(null, null, null, search, caller, cancellationToken, module)).Where(r => r.CanRun).Select(r => new
            {
                r.Report.Id, r.Report.Code, r.Report.Name, r.Report.Description, r.Module, Type = r.Report.Kind, r.ReportType, r.SourceName,
                Parameters = r.Report.Parameters.Select(p => new { p.Name, p.Label, p.Type, p.Required, p.Default, p.Options }), r.CanExport,
                DataUrl = $"{ExternalPath}/v1/reports/{r.Report.Code}"
            })));

    private static Task<IResult> ExternalReportAsync(string idOrCode, int? page, int? pageSize, bool? total, HttpContext context, ReportApiKeyService keys,
        ExportService exports, CancellationToken cancellationToken) =>
        ExternalAsync(context, keys, ReportApiScopes.ReportsRead, cancellationToken, async (caller, key) =>
            Results.Ok(await exports.ReportPageAsync(idOrCode, page, pageSize, total == true, ReportHttp.Parameters(context, PageReserved), caller, Ip(context),
                cancellationToken, key.Id)));

    private static Task<IResult> ExternalExportAsync(ExportRequest request, HttpContext context, ReportApiKeyService keys, ExportService exports,
        CancellationToken cancellationToken) =>
        ExternalAsync(context, keys, ReportApiScopes.ReportsExport, cancellationToken, async (caller, key) =>
        {
            if (request.Query is not null) throw PlatformException.Invalid("Export a saved report (Report: its code); ad-hoc queries aren't open to API keys");
            var (export, file) = await exports.ExportAsync(request, caller, new ExportContext(ExportChannels.Api, ApiKeyId: key.Id, Ip: Ip(context)), cancellationToken);
            return File(context, file, export.Number);
        });

    private static Task<IResult> ExternalDashboardsAsync(string? module, HttpContext context, ReportApiKeyService keys, DashboardService dashboards,
        CancellationToken cancellationToken) =>
        ExternalAsync(context, keys, ReportApiScopes.DashboardsRead, cancellationToken, async (caller, _) =>
            Results.Ok((await dashboards.SearchAsync(null, null, null, caller, cancellationToken, false, module)).Select(d => new
            {
                d.Dashboard.Id, d.Dashboard.Code, d.Dashboard.Name, d.Dashboard.Description, d.Dashboard.Module, Type = d.Dashboard.Kind, Widgets = d.Dashboard.Widgets.Count,
                DataUrl = $"{ExternalPath}/v1/dashboards/{d.Dashboard.Code}"
            })));

    private static Task<IResult> ExternalDashboardAsync(string idOrCode, HttpContext context, ReportApiKeyService keys, DashboardService dashboards,
        CancellationToken cancellationToken) =>
        ExternalAsync(context, keys, ReportApiScopes.DashboardsRead, cancellationToken, async (caller, _) =>
            Results.Ok(await dashboards.DataAsync(idOrCode, ReportHttp.Parameters(context), null, caller, cancellationToken)));
}
