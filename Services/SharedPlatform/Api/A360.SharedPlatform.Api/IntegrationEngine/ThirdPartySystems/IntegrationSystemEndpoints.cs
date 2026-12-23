using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.ThirdPartySystems;

public sealed record SaveIntegrationSystemRequest(
    string? Code, string? Name, string? Description, string? Category, string? Vendor, string? Environment, string? BaseUrl, string? AuthType, string? AuthUserName,
    string? ApiKeyHeader, string? TokenUrl, string? TokenScope, string? Secret, Dictionary<string, string>? Headers, int? TimeoutSeconds, string? HealthPath,
    string? ContactName, string? ContactEmail, string? Status, string? SystemType = null, string? IntegrationType = null, string? Direction = null,
    string? DataExchanged = null, string? ConnectorVersion = null);

/// <summary>Active, Inactive or In Progress.</summary>
public sealed record IntegrationStatusRequest(string? Status);

/// <summary>A system as shown: the secret is never returned, only whether one is set and its last characters.</summary>
public sealed record IntegrationSystemView(
    string Id, string Code, string Name, string? Description, string Category, string? Vendor, string Environment, string? BaseUrl, string AuthType, string? AuthUserName,
    string? ApiKeyHeader, string? TokenUrl, string? TokenScope, bool HasSecret, string? SecretHint, Dictionary<string, string> Headers, int? TimeoutSeconds,
    string? HealthPath, string? ContactName, string? ContactEmail, string? Status, DateTime? LastCheckAt, bool? LastCheckOk, string? LastCheckMessage,
    long? LastLatencyMs, int ConsecutiveFailures, DateTime? DownSince, DateTime? CreatedAt, DateTime? UpdatedAt, string? UpdatedBy)
{
    public string? SystemType { get; init; }
    public string? IntegrationType { get; init; }
    public string? Direction { get; init; }
    public string? DataExchanged { get; init; }
    public string? ConnectorVersion { get; init; }

    public static IntegrationSystemView From(IntegrationSystem s) => new(
        s.Id, s.Code, s.Name, s.Description, s.Category, s.Vendor, s.Environment, s.BaseUrl, s.AuthType, s.AuthUserName, s.ApiKeyHeader, s.TokenUrl, s.TokenScope,
        s.SecretProtected is not null, s.SecretHint, s.Headers, s.TimeoutSeconds, s.HealthPath, s.ContactName, s.ContactEmail, s.Status, s.LastCheckAt, s.LastCheckOk,
        s.LastCheckMessage, s.LastLatencyMs, s.ConsecutiveFailures, s.DownSince, s.CreatedAt, s.UpdatedAt, s.UpdatedBy)
    {
        SystemType = s.SystemType, IntegrationType = s.IntegrationType, Direction = s.Direction, DataExchanged = s.DataExchanged, ConnectorVersion = s.ConnectorVersion
    };
}

/// <summary>
/// Third-party Systems: the outside systems the platform talks to — address, sign-in (secret kept encrypted, never shown),
/// default headers, contact — and their health, checked on a schedule or now. Needs the Shared Platform Services permissions.
/// </summary>
public static class IntegrationSystemEndpoints
{
    private const string Entity = "IntegrationSystem";

    public static void MapIntegrationSystemEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/systems").WithTags("Integration Engine · Third-party Systems");
        group.MapGet("", SearchAsync).WithName("GetIntegrationSystems");
        group.MapGet("/options", (IntegrationSecrets secrets) => Results.Ok(new
        {
            Categories = IntegrationCategories.All, Environments = IntegrationEnvironments.All, AuthTypes = IntegrationAuthTypes.All, Statuses = IntegrationSystemStatus.All,
            SystemTypes = IntegrationSystemTypes.All, Directions = IntegrationDirections.WithBoth, SecretsAvailable = secrets.Available
        })).WithName("GetIntegrationSystemOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIntegrationSystem");
        group.MapPost("", CreateAsync).WithName("CreateIntegrationSystem");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIntegrationSystem");
        group.MapPost("/{id}/check", CheckAsync).WithName("CheckIntegrationSystem");
        group.MapPut("/{id}/status", StatusAsync).WithName("SetIntegrationSystemStatus");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIntegrationSystem");
    }

    /// <summary>Switches a system on, off or back to being set up, leaving everything else as it is.</summary>
    internal static Task<IResult> StatusAsync(
        string id, IntegrationStatusRequest request, HttpContext context, IntegrationSystemRepository systems, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            var status = IntegrationText.Pick(request.Status, IntegrationSystemStatus.All, "");
            if (status.Length == 0) throw new IntegrationValidationException(new IntegrationErrors { { "Status", "Status is Active, Inactive or In Progress" } });
            system.Status = status;
            system.UpdatedAt = DateTime.UtcNow;
            system.UpdatedBy = caller.Actor.Name;
            await systems.UpdateAsync(system.Id, system, cancellationToken);
            await eventLogger.LogAsync(Entity, system.Id, $"{system.Code} {system.Name}: {status}", EventAction.Updated, cancellationToken);
            return Results.Ok(IntegrationSystemView.From(system));
        }, A360Actions.Edit);

    private static Task<IResult> SearchAsync(
        string? status, string? category, string? search, HttpContext context, IntegrationSystemRepository systems, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await systems.SearchAsync(caller.ClientId, status, category, search, cancellationToken)).Select(IntegrationSystemView.From)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints, ErpConnectorRepository connectors,
        SyncJobRepository jobs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } system
                ? Results.Ok(new
                {
                    System = IntegrationSystemView.From(system),
                    Apis = await endpoints.CountForSystemAsync(system.Id, cancellationToken),
                    ErpConnectors = await connectors.CountForSystemAsync(system.Id, cancellationToken),
                    SyncJobs = await jobs.CountForSystemAsync(system.Id, cancellationToken)
                })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveIntegrationSystemRequest request, HttpContext context, IntegrationSystemRepository systems, IntegrationNumbers numbers, IntegrationSecrets secrets,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var system = new IntegrationSystem
            {
                Status = IntegrationSystemStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await ApplyAsync(system, request, systems, secrets, settings, caller.ClientId, cancellationToken);
            system.Code ??= await numbers.SystemAsync(caller.ClientId, cancellationToken);
            system = await systems.CreateAsync(system, cancellationToken);
            await eventLogger.LogAsync(Entity, system.Id, $"{system.Code} {system.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/systems/{system.Id}", IntegrationSystemView.From(system));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveIntegrationSystemRequest request, HttpContext context, IntegrationSystemRepository systems, IntegrationSecrets secrets,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            await ApplyAsync(system, request, systems, secrets, settings, caller.ClientId, cancellationToken);
            system.UpdatedAt = DateTime.UtcNow;
            system.UpdatedBy = caller.Actor.Name;
            await systems.UpdateAsync(system.Id, system, cancellationToken);
            await eventLogger.LogAsync(Entity, system.Id, $"{system.Code} {system.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(IntegrationSystemView.From(system));
        }, A360Actions.Edit);

    /// <summary>Checks the system now (its health path, or its base address).</summary>
    private static Task<IResult> CheckAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, IntegrationHealthMonitor monitor, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            if (system.BaseUrl is null) return Results.Conflict(new { message = $"{system.Code} has no address yet: add its base URL first." });
            var response = await monitor.CheckAsync(system, IntegrationTriggers.Manual, cancellationToken);
            return Results.Ok(new { response.Success, response.StatusCode, response.DurationMs, response.Error, response.Url, System = IntegrationSystemView.From(system) });
        }, A360Actions.Edit);

    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints, ErpConnectorRepository connectors,
        SyncJobRepository jobs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await systems.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } system) return Results.NotFound();
            var used = new[]
            {
                (await endpoints.CountForSystemAsync(system.Id, cancellationToken), "API(s)"),
                (await connectors.CountForSystemAsync(system.Id, cancellationToken), "ERP connector(s)"),
                (await jobs.CountForSystemAsync(system.Id, cancellationToken), "sync job(s)")
            }.Where(u => u.Item1 > 0).Select(u => $"{u.Item1} {u.Item2}").ToList();
            if (used.Count > 0) return Results.Conflict(new { message = $"{system.Code} is used by {string.Join(", ", used)}. Remove them first, or set the system Inactive." });

            system.IsDeleted = true;
            system.SecretProtected = null;
            system.UpdatedAt = DateTime.UtcNow;
            system.UpdatedBy = caller.Actor.Name;
            await systems.UpdateAsync(system.Id, system, cancellationToken);
            await eventLogger.LogAsync(Entity, system.Id, $"{system.Code} {system.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    public static async Task ApplyAsync(
        IntegrationSystem system, SaveIntegrationSystemRequest request, IntegrationSystemRepository systems, IntegrationSecrets secrets, IntegrationEngineSettings settings,
        string? clientId, CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var code = IntegrationText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && system.Id is not null && !code.Equals(system.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "A system's code can't change: APIs, connectors and jobs refer to it");
        else if (code is not null && !IntegrationText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && system.Id is null && await systems.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already a system {code}");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");
        var category = IntegrationText.Pick(request.Category, IntegrationCategories.All, system.Category);
        if (category.Length == 0) errors.Add("Category", $"Category is one of {IntegrationText.Join(IntegrationCategories.All)}");
        var environment = IntegrationText.Pick(request.Environment, IntegrationEnvironments.All, system.Environment);
        if (environment.Length == 0) errors.Add("Environment", $"Environment is one of {IntegrationText.Join(IntegrationEnvironments.All)}");
        var status = IntegrationText.Pick(request.Status, IntegrationSystemStatus.All, system.Status ?? IntegrationSystemStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active, Inactive or In Progress");
        var baseUrl = IntegrationText.Clean(request.BaseUrl) is null ? null : IntegrationChecks.Address(request.BaseUrl, "BaseUrl", errors, settings);
        var systemType = IntegrationText.Clean(request.SystemType) is null ? system.SystemType : IntegrationText.Pick(request.SystemType, IntegrationSystemTypes.All, "");
        if (systemType == "") errors.Add("SystemType", $"System type is one of {IntegrationText.Join(IntegrationSystemTypes.All)}");
        if (request.Category is null && system.Id is null && systemType is { Length: > 0 }) category = IntegrationSystemTypes.CategoryOf(systemType);
        var direction = IntegrationText.Clean(request.Direction) is null ? system.Direction : IntegrationText.Pick(request.Direction, IntegrationDirections.WithBoth, "");
        if (direction == "") errors.Add("Direction", "Direction is Inbound, Outbound or Bi-directional");
        var integrationType = IntegrationText.Clean(request.IntegrationType);
        if (integrationType?.Length > 100) errors.Add("IntegrationType", "Integration type is at most 100 characters");
        var dataExchanged = IntegrationText.Clean(request.DataExchanged);
        if (dataExchanged?.Length > 500) errors.Add("DataExchanged", "At most 500 characters");

        var version = IntegrationText.Clean(request.ConnectorVersion);
        if (version?.Length > 30) errors.Add("ConnectorVersion", "Version is at most 30 characters, e.g. 1.4.0");

        var authType = IntegrationText.Pick(request.AuthType, IntegrationAuthTypes.All, system.AuthType);
        if (authType.Length == 0) errors.Add("AuthType", $"Sign-in is one of {IntegrationText.Join(IntegrationAuthTypes.All)}");
        var user = IntegrationText.Clean(request.AuthUserName);
        var apiKeyHeader = IntegrationText.Clean(request.ApiKeyHeader);
        var tokenUrl = IntegrationText.Clean(request.TokenUrl);
        if (authType == IntegrationAuthTypes.Basic && user is null) errors.Add("AuthUserName", "Basic sign-in needs a user name");
        if (authType == IntegrationAuthTypes.OAuth2 && user is null) errors.Add("AuthUserName", "OAuth 2.0 needs the client id");
        if (authType == IntegrationAuthTypes.OAuth2) tokenUrl = IntegrationChecks.Address(tokenUrl, "TokenUrl", errors, settings);
        if (user?.Length > 200) errors.Add("AuthUserName", "At most 200 characters");
        if (request.TokenScope?.Length > 500) errors.Add("TokenScope", "At most 500 characters");
        if (authType == IntegrationAuthTypes.ApiKey && apiKeyHeader is not null
            && (!IntegrationText.IsHeaderName(apiKeyHeader) || apiKeyHeader is "Host" or "Content-Length" || apiKeyHeader.Equals(IntegrationEngineSettings.KeyHeader, StringComparison.OrdinalIgnoreCase)))
            errors.Add("ApiKeyHeader", $"\"{apiKeyHeader}\" can't carry the key");

        // Secret: null keeps it, "" removes it, anything else replaces it.
        var secretChange = request.Secret;
        if (secretChange?.Length > 4000) errors.Add("Secret", "At most 4000 characters");
        if (secretChange is { Length: > 0 } && !secrets.Available)
            errors.Add("Secret", $"Secrets can't be stored: set {IntegrationEngineSettings.SectionName}:SecretEncryptionKey (or {IntegrationSecrets.FallbackConfigurationKey})");
        var willHaveSecret = secretChange is null ? system.SecretProtected is not null : secretChange.Length > 0;
        if (authType is not (IntegrationAuthTypes.None or "") && !willHaveSecret) errors.Add("Secret", $"{authType} sign-in needs the secret (key, password, token or client secret)");

        var headers = IntegrationChecks.Headers(request.Headers ?? system.Headers, "Headers", errors);
        var timeout = request.TimeoutSeconds ?? system.TimeoutSeconds;
        if (timeout is < 1 or > 300) errors.Add("TimeoutSeconds", "Timeout is 1 to 300 seconds");
        var healthPath = IntegrationText.Clean(request.HealthPath);
        if (healthPath?.Length > 300 || healthPath?.Contains("://") == true) errors.Add("HealthPath", "A path relative to the base address (at most 300 characters)");
        var contactEmail = IntegrationText.Clean(request.ContactEmail);
        if (contactEmail is not null && !IntegrationText.IsEmail(contactEmail)) errors.Add("ContactEmail", "Not an email address");
        foreach (var (field, value) in new[] { ("Vendor", request.Vendor), ("ContactName", request.ContactName) })
            if (value?.Trim().Length > 150) errors.Add(field, $"{field} is at most 150 characters");

        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        system.Code = code ?? system.Code!;   // null for a new system until it is numbered
        system.Name = request.Name!.Trim();
        system.Description = IntegrationText.Clean(request.Description);
        system.Category = category;
        system.Vendor = IntegrationText.Clean(request.Vendor);
        system.Environment = environment;
        system.Status = status;
        system.BaseUrl = baseUrl;
        system.SystemType = systemType;
        system.Direction = direction;
        system.IntegrationType = integrationType ?? (request.IntegrationType is null ? system.IntegrationType : null);
        system.DataExchanged = dataExchanged ?? (request.DataExchanged is null ? system.DataExchanged : null);
        system.AuthType = authType;
        system.AuthUserName = authType is IntegrationAuthTypes.Basic or IntegrationAuthTypes.OAuth2 ? user : null;
        system.ApiKeyHeader = authType == IntegrationAuthTypes.ApiKey ? apiKeyHeader ?? "X-API-Key" : null;
        system.TokenUrl = authType == IntegrationAuthTypes.OAuth2 ? tokenUrl : null;
        system.TokenScope = authType == IntegrationAuthTypes.OAuth2 ? IntegrationText.Clean(request.TokenScope) : null;
        if (secretChange is not null)
        {
            system.SecretProtected = secretChange.Length > 0 ? secrets.Protect(secretChange) : null;
            system.SecretHint = secretChange.Length > 0 ? IntegrationSecrets.Hint(secretChange) : null;
        }

        if (authType == IntegrationAuthTypes.None)
        {
            system.SecretProtected = null;
            system.SecretHint = null;
        }

        system.Headers = headers;
        system.TimeoutSeconds = timeout;
        system.ConnectorVersion = version ?? (request.ConnectorVersion is null ? system.ConnectorVersion : null);
        system.HealthPath = healthPath;
        system.ContactName = IntegrationText.Clean(request.ContactName);
        system.ContactEmail = contactEmail;
    }
}
