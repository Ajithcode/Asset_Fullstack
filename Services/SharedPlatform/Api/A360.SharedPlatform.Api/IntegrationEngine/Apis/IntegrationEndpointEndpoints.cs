using System.Text.Json.Nodes;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.Apis;

public sealed record SaveIntegrationEndpointRequest(
    string? Code, string? Name, string? Description, string? SystemId, string? Method, string? Path, Dictionary<string, string>? Query,
    Dictionary<string, string>? Headers, string? ItemsPath, int? TimeoutSeconds, int? MaxRetries, string? Status);

/// <summary>A test call: values for the {placeholders} and the body to send.</summary>
public sealed record InvokeIntegrationEndpointRequest(JsonNode? Data, JsonNode? Body);

/// <summary>
/// APIs: the operations of outside systems' APIs the platform calls (method, path with {placeholders}, query, headers,
/// where the records are in an answer, timeout and retries), and a test call. Needs the Shared Platform Services permissions.
/// </summary>
public static class IntegrationEndpointEndpoints
{
    private const string Entity = "IntegrationApi";

    public static void MapIntegrationEndpointEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/apis").WithTags("Integration Engine · APIs");
        group.MapGet("", SearchAsync).WithName("GetIntegrationApis");
        group.MapGet("/options", () => Results.Ok(new { Methods = IntegrationMethods.All, Statuses = IntegrationEndpointStatus.All, Transforms = IntegrationTransforms.All }))
            .WithName("GetIntegrationApiOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIntegrationApi");
        group.MapPost("", CreateAsync).WithName("CreateIntegrationApi");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIntegrationApi");
        group.MapPost("/{id}/invoke", InvokeAsync).WithName("InvokeIntegrationApi");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIntegrationApi");
    }

    private static Task<IResult> SearchAsync(
        string? systemId, string? status, string? method, string? search, HttpContext context, IntegrationEndpointRepository endpoints, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await endpoints.SearchAsync(caller.ClientId, systemId, status, method, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IntegrationEndpointRepository endpoints, ErpConnectorRepository connectors, SyncJobRepository jobs, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await endpoints.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } endpoint
                ? Results.Ok(new
                {
                    Api = endpoint,
                    ErpConnectors = await connectors.CountUsingEndpointAsync(endpoint.Code, caller.ClientId, cancellationToken),
                    SyncJobs = await jobs.CountUsingEndpointAsync(endpoint.Code, caller.ClientId, cancellationToken)
                })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveIntegrationEndpointRequest request, HttpContext context, IntegrationEndpointRepository endpoints, IntegrationSystemRepository systems, IntegrationNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var endpoint = new IntegrationEndpoint
            {
                Status = IntegrationEndpointStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await ApplyAsync(endpoint, request, endpoints, systems, caller.ClientId, cancellationToken);
            endpoint.Code ??= await numbers.EndpointAsync(caller.ClientId, cancellationToken);
            endpoint = await endpoints.CreateAsync(endpoint, cancellationToken);
            await eventLogger.LogAsync(Entity, endpoint.Id, $"{endpoint.Code} {endpoint.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/apis/{endpoint.Id}", endpoint);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveIntegrationEndpointRequest request, HttpContext context, IntegrationEndpointRepository endpoints, IntegrationSystemRepository systems,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await endpoints.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } endpoint) return Results.NotFound();
            await ApplyAsync(endpoint, request, endpoints, systems, caller.ClientId, cancellationToken);
            endpoint.UpdatedAt = DateTime.UtcNow;
            endpoint.UpdatedBy = caller.Actor.Name;
            await endpoints.UpdateAsync(endpoint.Id, endpoint, cancellationToken);
            await eventLogger.LogAsync(Entity, endpoint.Id, $"{endpoint.Code} {endpoint.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(endpoint);
        }, A360Actions.Edit);

    /// <summary>Calls the operation now with the given values and body; the answer is returned as is (and logged).</summary>
    private static Task<IResult> InvokeAsync(
        string id, InvokeIntegrationEndpointRequest? request, HttpContext context, IntegrationEndpointRepository endpoints, IntegrationSystemRepository systems,
        IntegrationHttp http, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await endpoints.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } endpoint) return Results.NotFound();
            if (await systems.GetVisibleAsync(endpoint.SystemId, caller.ClientId, cancellationToken) is not { } system) return Results.Conflict(new { message = $"System {endpoint.SystemCode} no longer exists." });
            var response = await http.CallAsync(system, endpoint, request?.Data, request?.Body, null,
                new IntegrationCall(IntegrationTriggers.Manual, $"test by {caller.Actor.Name}", caller.ClientId), cancellationToken);
            return Results.Ok(new
            {
                response.Success, response.StatusCode, response.Error, response.DurationMs, response.Url, response.Attempts,
                Json = response.Json, Body = response.Json is null ? IntegrationText.Cut(response.Body, 20000) : null,
                Items = response.Json is null ? null : (int?)((IntegrationJson.Get(response.Json, endpoint.ItemsPath) as JsonArray)?.Count)
            });
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, IntegrationEndpointRepository endpoints, ErpConnectorRepository connectors, SyncJobRepository jobs, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await endpoints.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } endpoint) return Results.NotFound();
            var inConnectors = await connectors.CountUsingEndpointAsync(endpoint.Code, caller.ClientId, cancellationToken);
            var inJobs = await jobs.CountUsingEndpointAsync(endpoint.Code, caller.ClientId, cancellationToken);
            if (inConnectors + inJobs > 0) return Results.Conflict(new { message = $"{endpoint.Code} is used by {inConnectors} ERP connector(s) and {inJobs} sync job(s)." });

            endpoint.IsDeleted = true;
            endpoint.UpdatedAt = DateTime.UtcNow;
            endpoint.UpdatedBy = caller.Actor.Name;
            await endpoints.UpdateAsync(endpoint.Id, endpoint, cancellationToken);
            await eventLogger.LogAsync(Entity, endpoint.Id, $"{endpoint.Code} {endpoint.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    public static async Task ApplyAsync(
        IntegrationEndpoint endpoint, SaveIntegrationEndpointRequest request, IntegrationEndpointRepository endpoints, IntegrationSystemRepository systems, string? clientId,
        CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var code = IntegrationText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && endpoint.Id is not null && !code.Equals(endpoint.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "An API's code can't change: connectors and jobs refer to it");
        else if (code is not null && !IntegrationText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && endpoint.Id is null && await endpoints.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already an API {code}");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");
        var system = string.IsNullOrWhiteSpace(request.SystemId) ? null : await systems.FindAsync(request.SystemId.Trim(), clientId, cancellationToken);
        if (system is null) errors.Add("SystemId", "Choose the system");
        var method = IntegrationText.Pick(request.Method, IntegrationMethods.All, endpoint.Method);
        if (method.Length == 0) errors.Add("Method", $"Method is one of {IntegrationText.Join(IntegrationMethods.All)}");
        var path = request.Path?.Trim() ?? "";
        if (path.Length > 500 || path.Contains("://") || path.Any(char.IsWhiteSpace)) errors.Add("Path", "A path relative to the system's address, without spaces (at most 500 characters)");
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rawName, value) in request.Query ?? endpoint.Query)
        {
            var name = rawName?.Trim() ?? "";
            if (name.Length is 0 or > 100 || name.Contains('.') || name.StartsWith('$')) errors.Add("Query", $"\"{name}\" isn't a query parameter name (no '.' or leading '$')");
            else if (value is null || value.Length > 500) errors.Add("Query", $"{name}: value is at most 500 characters");
            else query[name] = value;
        }

        if (query.Count > 30) errors.Add("Query", "At most 30 query parameters");
        var headers = IntegrationChecks.Headers(request.Headers ?? endpoint.Headers, "Headers", errors);
        var itemsPath = IntegrationText.Clean(request.ItemsPath);
        if (itemsPath is not null && !IntegrationText.IsSourcePath(itemsPath)) errors.Add("ItemsPath", "A dotted path, e.g. data.items");
        var timeout = request.TimeoutSeconds ?? endpoint.TimeoutSeconds;
        if (timeout is < 1 or > 300) errors.Add("TimeoutSeconds", "Timeout is 1 to 300 seconds");
        var retries = request.MaxRetries ?? endpoint.MaxRetries;
        if (retries is < 0 or > 5) errors.Add("MaxRetries", "Retries are 0 to 5");
        var status = IntegrationText.Pick(request.Status, IntegrationEndpointStatus.All, endpoint.Status ?? IntegrationEndpointStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        endpoint.Code = code ?? endpoint.Code!;
        endpoint.Name = request.Name!.Trim();
        endpoint.Description = IntegrationText.Clean(request.Description);
        endpoint.SystemId = system!.Id;
        endpoint.SystemCode = system.Code;
        endpoint.Method = method;
        endpoint.Path = path;
        endpoint.Query = query;
        endpoint.Headers = headers;
        endpoint.ItemsPath = itemsPath;
        endpoint.TimeoutSeconds = timeout;
        endpoint.MaxRetries = retries;
        endpoint.Status = status;
    }
}
