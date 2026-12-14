using System.Text.Json.Nodes;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.ErpIntegration;

public sealed record SaveErpConnectorRequest(
    string? Code, string? Name, string? Description, string? SystemId, string? ErpType, string? CompanyCode, string? Currency, List<ErpDocumentMapping>? Documents,
    int? MaxAttempts, string? Status);

public sealed record PreviewErpDocumentRequest(string? DocumentType, JsonNode? Payload);

/// <summary>
/// ERP Integration › Connectors: the ERP each client posts to, and per document type the API operation, field mapping and
/// where the ERP's number comes back; a preview shows the request a document would make. Needs the Shared Platform
/// Services permissions.
/// </summary>
public static class ErpConnectorEndpoints
{
    private const string Entity = "ErpConnector";

    public static void MapErpConnectorEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/erp/connectors").WithTags("Integration Engine · ERP Integration");
        group.MapGet("", SearchAsync).WithName("GetErpConnectors");
        group.MapGet("/options", () => Results.Ok(new
        {
            ErpTypes = ErpTypes.All, DocumentTypes = ErpDocumentTypes.Standard, Statuses = ErpConnectorStatus.All, Transforms = IntegrationTransforms.All
        })).WithName("GetErpConnectorOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetErpConnector");
        group.MapPost("", CreateAsync).WithName("CreateErpConnector");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateErpConnector");
        group.MapPost("/{id}/preview", PreviewAsync).WithName("PreviewErpDocument");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteErpConnector");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? search, HttpContext context, ErpConnectorRepository connectors, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await connectors.SearchAsync(caller.ClientId, status, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, ErpConnectorRepository connectors, ErpPostingRepository postings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } connector
                ? Results.Ok(new { Connector = connector, Postings = await postings.CountByStatusAsync(caller.ClientId, connector.Id, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveErpConnectorRequest request, HttpContext context, ErpConnectorRepository connectors, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        IntegrationNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var connector = new ErpConnector
            {
                Status = ErpConnectorStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await ApplyAsync(connector, request, connectors, systems, endpoints, caller.ClientId, cancellationToken);
            connector.Code ??= await numbers.ConnectorAsync(caller.ClientId, cancellationToken);
            connector = await connectors.CreateAsync(connector, cancellationToken);
            await eventLogger.LogAsync(Entity, connector.Id, $"{connector.Code} {connector.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/erp/connectors/{connector.Id}", connector);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveErpConnectorRequest request, HttpContext context, ErpConnectorRepository connectors, IntegrationSystemRepository systems,
        IntegrationEndpointRepository endpoints, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            await ApplyAsync(connector, request, connectors, systems, endpoints, caller.ClientId, cancellationToken);
            connector.UpdatedAt = DateTime.UtcNow;
            connector.UpdatedBy = caller.Actor.Name;
            await connectors.UpdateAsync(connector.Id, connector, cancellationToken);
            await eventLogger.LogAsync(Entity, connector.Id, $"{connector.Code} {connector.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(connector);
        }, A360Actions.Edit);

    /// <summary>The request a document would make (nothing is sent).</summary>
    private static Task<IResult> PreviewAsync(
        string id, PreviewErpDocumentRequest request, HttpContext context, ErpConnectorRepository connectors, IntegrationEndpointRepository endpoints,
        IntegrationSystemRepository systems, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            if (ErpPostingService.MappingOf(connector, request.DocumentType) is not { } mapping)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["DocumentType"] = [$"{connector.Code} doesn't post \"{request.DocumentType}\""] });
            if (request.Payload is not JsonObject payload)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Payload"] = ["Send a sample document as a JSON object"] });

            var source = ErpPostingService.SourceOf(payload, connector);
            var mapped = IntegrationMapper.Map(source, mapping.Fields);
            var endpoint = await endpoints.GetByCodeAsync(mapping.EndpointCode, caller.ClientId, cancellationToken);
            var system = await systems.GetVisibleAsync(connector.SystemId, caller.ClientId, cancellationToken);
            var (path, missing) = endpoint is null ? ("", new List<string>()) : IntegrationMapper.Fill(endpoint.Path, source);
            var errors = mapped.Errors.Concat(missing.Select(m => $"No value for {{{m}}} in the path")).ToList();
            return Results.Ok(new
            {
                Ok = errors.Count == 0, Errors = errors, Method = endpoint?.Method,
                Url = system is null || endpoint is null ? null : IntegrationHttp.Url(system.BaseUrl, path, []), Body = mapped.Output
            });
        }, A360Actions.View);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ErpConnectorRepository connectors, ErpPostingRepository postings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await connectors.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } connector) return Results.NotFound();
            var open = await postings.CountOpenAsync(connector.Id, cancellationToken);
            if (open > 0) return Results.Conflict(new { message = $"{open} posting(s) to {connector.Code} are still waiting. Let them finish or cancel them first." });
            connector.IsDeleted = true;
            connector.UpdatedAt = DateTime.UtcNow;
            connector.UpdatedBy = caller.Actor.Name;
            await connectors.UpdateAsync(connector.Id, connector, cancellationToken);
            await eventLogger.LogAsync(Entity, connector.Id, $"{connector.Code} {connector.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    public static async Task ApplyAsync(
        ErpConnector connector, SaveErpConnectorRequest request, ErpConnectorRepository connectors, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
        string? clientId, CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var code = IntegrationText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && connector.Id is not null && !code.Equals(connector.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "A connector's code can't change: postings refer to it");
        else if (code is not null && !IntegrationText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && connector.Id is null && await connectors.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already a connector {code}");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");
        var system = string.IsNullOrWhiteSpace(request.SystemId) ? null : await systems.FindAsync(request.SystemId.Trim(), clientId, cancellationToken);
        if (system is null) errors.Add("SystemId", "Choose the ERP system");
        var erpType = IntegrationText.Pick(request.ErpType, ErpTypes.All, connector.ErpType);
        if (erpType.Length == 0) errors.Add("ErpType", $"ERP is one of {IntegrationText.Join(ErpTypes.All)}");
        if (request.CompanyCode?.Trim().Length > 50) errors.Add("CompanyCode", "At most 50 characters");
        if (request.Currency?.Trim().Length > 10) errors.Add("Currency", "At most 10 characters");
        var maxAttempts = request.MaxAttempts ?? connector.MaxAttempts;
        if (maxAttempts is < 1 or > 20) errors.Add("MaxAttempts", "Tries are 1 to 20");
        var status = IntegrationText.Pick(request.Status, ErpConnectorStatus.All, connector.Status ?? ErpConnectorStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");

        var documents = new List<ErpDocumentMapping>();
        foreach (var document in request.Documents ?? connector.Documents)
        {
            var type = document.DocumentType?.Trim() ?? "";
            if (!IntegrationText.IsCode(type))
            {
                errors.Add("Documents", $"\"{type}\": a document type is at most 30 letters, digits, '-' or '_'");
                continue;
            }

            var endpoint = string.IsNullOrWhiteSpace(document.EndpointCode) ? null : await endpoints.GetByCodeAsync(document.EndpointCode.Trim(), clientId, cancellationToken);
            if (endpoint is null) errors.Add("Documents", $"{type}: there is no API \"{document.EndpointCode}\"");
            else if (system is not null && endpoint.SystemId != system.Id) errors.Add("Documents", $"{type}: API {endpoint.Code} belongs to {endpoint.SystemCode}, not {system.Code}");
            else if (!IntegrationMethods.HasBody(endpoint.Method)) errors.Add("Documents", $"{type}: API {endpoint.Code} is a {endpoint.Method}; documents are sent with POST, PUT or PATCH");
            var fields = IntegrationMapper.Check(document.Fields, errors, "Documents");
            if (fields.Count == 0) errors.Add("Documents", $"{type}: map at least one field");
            var resultPath = IntegrationText.Clean(document.ResultNumberPath);
            if (resultPath is not null && !IntegrationText.IsSourcePath(resultPath)) errors.Add("Documents", $"{type}: the ERP number path is a dotted path, e.g. d.DocumentNo");
            documents.Add(new ErpDocumentMapping
            {
                DocumentType = type, EndpointCode = endpoint?.Code ?? document.EndpointCode ?? "", Fields = fields, ResultNumberPath = resultPath, Active = document.Active
            });
        }

        foreach (var duplicate in documents.GroupBy(d => d.DocumentType, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add("Documents", $"{duplicate.Key} is listed more than once");
        if (documents.Count > 50) errors.Add("Documents", "At most 50 document types");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        connector.Code = code ?? connector.Code!;
        connector.Name = request.Name!.Trim();
        connector.Description = IntegrationText.Clean(request.Description);
        connector.SystemId = system!.Id;
        connector.SystemCode = system.Code;
        connector.ErpType = erpType;
        connector.CompanyCode = IntegrationText.Clean(request.CompanyCode);
        connector.Currency = IntegrationText.Clean(request.Currency)?.ToUpperInvariant();
        connector.Documents = documents;
        connector.MaxAttempts = maxAttempts;
        connector.Status = status;
    }
}
