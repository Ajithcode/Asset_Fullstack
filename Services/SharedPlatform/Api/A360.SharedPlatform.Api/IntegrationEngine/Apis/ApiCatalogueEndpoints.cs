using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

namespace A360.SharedPlatform.Api.IntegrationEngine.Apis;

/// <summary>The Create API / Edit form.</summary>
public sealed record SaveCatalogueApiRequest(
    string? Code, string? Name, string? Description, string? Module, string? Method, string? Path, string? Auth, string? AuthDetail, int? RateLimitPerMinute,
    string? Version, string? DataFormat, string? Status, List<string>? Tags = null, string? SampleRequest = null, string? SampleResponse = null,
    Dictionary<string, string>? SampleValues = null, string? DocumentationUrl = null, string? ReplacedBy = null);

/// <summary>Test API: values for the path's {placeholders} and the body (none: the sample request).</summary>
public sealed record TestCatalogueApiRequest(Dictionary<string, string>? Values, JsonNode? Body);

/// <summary>Calls to report, from whoever serves the APIs (the gateway, a proxy, a log job): by catalogue code, or by method and path.</summary>
public sealed record ReportApiUsageRequest(List<ApiUsageReport>? Items);

public sealed record ApiUsageReport(string? ApiCode, string? Method, string? Path, DateTime? Day, string? Consumer, long Calls, long Failures, long TotalDurationMs);

/// <summary>Read an OpenAPI (or Swagger 2) document in JSON; existing APIs (same method, path and version) are kept unless Overwrite.</summary>
/// <remarks>Or Rows: APIs one by one, as read from a CSV file.</remarks>
public sealed record ImportCatalogueRequest(JsonNode? Document, string? Module, string? Status, bool? Overwrite, List<SaveCatalogueApiRequest>? Rows = null);

/// <summary>Only the status (and what replaces a deprecated API).</summary>
public sealed record CatalogueStatusRequest(string? Status, string? ReplacedBy = null);

public sealed record SaveApiConsumerRequest(
    string? Code, string? Name, string? Type, string? Organization, string? ContactName, string? ContactEmail, string? ClientIdentifier, List<string>? ApiCodes,
    string? Status);

/// <summary>A row of the API Catalogue.</summary>
public sealed record CatalogueApiRow(
    string Id, string Code, string Name, string Module, string Method, string Path, string Status, string Auth, string Version, DateTime? UpdatedAt);

/// <summary>
/// APIs screen: the API Catalogue of APIs Asset360 offers to others (tiles, list with search / module / method / status
/// and paging, details, Create / Edit, deprecate), example requests in several languages, Test API, usage over the last
/// 30 days, Import / Export (OpenAPI, Postman, CSV, Excel), API Resources, and API consumers.
/// <para>A catalogue entry documents an API; it doesn't create or guard the route. Usage figures come from POST
/// /catalogue/usage (calls reported by whatever serves the APIs, a service or an administrator); test calls are kept apart.</para>
/// </summary>
public static class ApiCatalogueEndpoints
{
    public const string TestClientName = "IntegrationEngineCatalogueTest";
    private const string Entity = "CatalogueApi";
    private const int MaxImport = 500;

    public static void MapApiCatalogueEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/catalogue").WithTags("Integration Engine · APIs");
        group.MapGet("", ListAsync).WithName("GetCatalogueApis");
        group.MapGet("/summary", SummaryAsync).WithName("GetCatalogueSummary");
        group.MapGet("/usage", UsageAsync).WithName("GetCatalogueUsage");
        group.MapGet("/options", OptionsAsync).WithName("GetCatalogueOptions");
        group.MapGet("/resources", (IntegrationEngineSettings settings) => Results.Ok(Resources(settings))).WithName("GetCatalogueResources");
        group.MapGet("/tests", TestsAsync).WithName("GetCatalogueTestCalls");
        group.MapGet("/export", ExportAsync).WithName("ExportCatalogue");
        group.MapPost("/import", ImportAsync).WithName("ImportCatalogue");
        group.MapPost("/usage", ReportUsageAsync).WithName("ReportCatalogueUsage");
        group.MapGet("/{id}", GetAsync).WithName("GetCatalogueApi");
        group.MapGet("/{id}/example", ExampleAsync).WithName("GetCatalogueApiExample");
        group.MapPost("", CreateAsync).WithName("CreateCatalogueApi");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateCatalogueApi");
        group.MapPut("/{id}/status", StatusAsync).WithName("SetCatalogueApiStatus");
        group.MapPost("/{id}/test", TestAsync).WithName("TestCatalogueApi");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteCatalogueApi");

        var consumers = routes.MapGroup("/api/integration-engine/catalogue-consumers").WithTags("Integration Engine · APIs");
        consumers.MapGet("", ConsumersAsync).WithName("GetApiConsumers");
        consumers.MapGet("/options", () => Results.Ok(new { Types = ApiConsumerTypes.All, Statuses = ApiConsumerStatus.All })).WithName("GetApiConsumerOptions");
        consumers.MapGet("/{id}", ConsumerAsync).WithName("GetApiConsumer");
        consumers.MapPost("", CreateConsumerAsync).WithName("CreateApiConsumer");
        consumers.MapPut("/{id}", UpdateConsumerAsync).WithName("UpdateApiConsumer");
        consumers.MapDelete("/{id}", DeleteConsumerAsync).WithName("DeleteApiConsumer");
    }

    private static CatalogueApiRow Row(ApiCatalogueEntry a) => new(a.Id, a.Code, a.Name, a.Module, a.Method, a.Path, a.Status ?? "", a.Auth, a.Version, a.UpdatedAt);

    private static object Resources(IntegrationEngineSettings settings) => new[]
    {
        new { Name = "API Documentation (OpenAPI / Swagger)", Kind = "link", Url = settings.DocumentationUrl ?? "/api/integration-engine/catalogue/export?format=openapi" },
        new { Name = "Postman Collection", Kind = "download", Url = "/api/integration-engine/catalogue/export?format=postman" },
        new { Name = "SDKs (Java, .NET, Python, Node.js)", Kind = "link", Url = settings.SdkUrl ?? "" },
        new { Name = "Integration Guide & Best Practices", Kind = "link", Url = settings.GuideUrl ?? "" }
    }.Where(r => r.Url.Length > 0).ToList();

    private static Task<IResult> ListAsync(
        string? search, string? module, string? method, string? status, int? page, int? pageSize, HttpContext context, ApiCatalogueRepository catalogue,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = IntegrationPage<CatalogueApiRow>.Of(page, pageSize, 5);
            var all = (string? v) => v is null || v.StartsWith("All ", StringComparison.OrdinalIgnoreCase) ? null : v;
            var (items, total) = await catalogue.PageAsync(new ApiCatalogueQuery(caller.ClientId, all(module), all(method), all(status), search, skip, size), cancellationToken);
            return Results.Ok(new IntegrationPage<CatalogueApiRow>(items.Select(Row).ToList(), total, number, size));
        }, A360Actions.View);

    /// <summary>Tiles: Total APIs, Active, Deprecated, API Consumers, Total API Calls (30 days), Avg. Response Time (and its change), Success Rate.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, ApiCatalogueRepository catalogue, ApiConsumerRepository consumers, ApiUsageRepository usage, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await catalogue.AllAsync(caller.ClientId, cancellationToken);
            var today = DateTime.UtcNow.Date.AddDays(1);
            var now = await usage.TotalsAsync(caller.ClientId, today.AddDays(-30), today, null, cancellationToken);
            var before = await usage.TotalsAsync(caller.ClientId, today.AddDays(-60), today.AddDays(-30), null, cancellationToken);
            return Results.Ok(new
            {
                TotalApis = all.Count, Active = all.Count(a => a.Status == ApiCatalogueStatus.Active), Deprecated = all.Count(a => a.Status == ApiCatalogueStatus.Deprecated),
                Draft = all.Count(a => a.Status == ApiCatalogueStatus.Draft), Retired = all.Count(a => a.Status == ApiCatalogueStatus.Retired),
                ApiConsumers = await consumers.CountActiveAsync(caller.ClientId, cancellationToken),
                TotalApiCalls30Days = now.Calls, CallsChangePercent = IntegrationLabels.Change(now.Calls, before.Calls),
                AvgResponseMs = now.AverageMs, AvgResponseChangePercent = now.AverageMs is { } a && before.AverageMs is { } b ? IntegrationLabels.Change(a, b) : null,
                SuccessRate = now.SuccessRate
            });
        }, A360Actions.View);

    /// <summary>API Usage chart: calls per day over the last <paramref name="days"/> days (every day listed), for all APIs or one.</summary>
    private static Task<IResult> UsageAsync(
        int? days, string? apiId, HttpContext context, ApiUsageRepository usage, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var span = Math.Clamp(days ?? 30, 1, 365);
            var to = DateTime.UtcNow.Date.AddDays(1);
            var from = to.AddDays(-span);
            var points = (await usage.DailyAsync(caller.ClientId, from, to, apiId, cancellationToken)).ToDictionary(p => p.Day.Date);
            var series = Enumerable.Range(0, span).Select(i => from.AddDays(i))
                .Select(d => points.TryGetValue(d, out var p) ? p : new ApiUsagePoint(d, 0, 0, 0))
                .Select(p => new { Day = p.Day, p.Calls, p.Failures, AvgResponseMs = p.Calls == 0 ? (long?)null : p.TotalDurationMs / p.Calls }).ToList();
            var total = series.Sum(p => p.Calls);
            var before = await usage.TotalsAsync(caller.ClientId, from.AddDays(-span), from, apiId, cancellationToken);
            return Results.Ok(new { Days = span, TotalCalls = total, PreviousCalls = before.Calls, ChangePercent = IntegrationLabels.Change(total, before.Calls), Points = series });
        }, A360Actions.View);

    private static Task<IResult> OptionsAsync(
        HttpContext context, ApiCatalogueRepository catalogue, IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var used = (await catalogue.AllAsync(caller.ClientId, cancellationToken)).Select(a => a.Module);
            return Results.Ok(new
            {
                Modules = settings.CatalogueModules.Concat(used).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
                Methods = IntegrationMethods.All, Statuses = ApiCatalogueStatus.All, AuthTypes = ApiCatalogueAuth.All, DataFormats = ApiDataFormats.All,
                Languages = ApiCatalogueDocs.Languages, ExportFormats = new[] { "csv", "xlsx", "openapi", "postman" },
                TestAvailable = (settings.CatalogueTestBaseUrl ?? settings.CatalogueBaseUrl) is not null, BaseUrl = settings.CatalogueBaseUrl
            });
        }, A360Actions.View);

    /// <summary>API Details: the entry, usage in the last 30 days, consumers allowed, recent test calls, a curl example and the resources.</summary>
    private static Task<IResult> GetAsync(
        string id, HttpContext context, ApiCatalogueRepository catalogue, ApiConsumerRepository consumers, ApiUsageRepository usage, ApiTestCallRepository tests,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await catalogue.FindAsync(id, caller.ClientId, cancellationToken) is not { } api) return Results.NotFound();
            var today = DateTime.UtcNow.Date.AddDays(1);
            var (request, response) = ApiCatalogueDocs.Example(api, settings.CatalogueBaseUrl, "curl");
            return Results.Ok(new
            {
                Api = api, Url = ApiPaths.Url(settings.CatalogueBaseUrl, api), Usage30Days = await usage.TotalsAsync(caller.ClientId, today.AddDays(-30), today, api.Id, cancellationToken),
                Consumers = await consumers.CountForApiAsync(caller.ClientId, api.Code, cancellationToken),
                RecentTestCalls = (await tests.RecentAsync(caller.ClientId, api.Id, 5, cancellationToken)).Select(TestRow),
                Example = new { Language = "curl", Request = request, Response = response }, Resources = Resources(settings)
            });
        }, A360Actions.View);

    private static Task<IResult> ExampleAsync(
        string id, string? language, HttpContext context, ApiCatalogueRepository catalogue, IntegrationEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await catalogue.FindAsync(id, caller.ClientId, cancellationToken) is not { } api) return Results.NotFound();
            var lang = ApiCatalogueDocs.Languages.FirstOrDefault(l => l.Equals(language?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "curl";
            var (request, response) = ApiCatalogueDocs.Example(api, settings.CatalogueBaseUrl, lang);
            return Results.Ok(new { Language = lang, Request = request, Response = response, Note = $"Showing {api.Method} {api.Path}" });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveCatalogueApiRequest request, HttpContext context, ApiCatalogueRepository catalogue, IntegrationNumbers numbers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var api = new ApiCatalogueEntry
            {
                Status = ApiCatalogueStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await ApplyAsync(api, request, catalogue, caller.ClientId, now, cancellationToken);
            api.Code ??= await numbers.CatalogueAsync(caller.ClientId, cancellationToken);
            api = await catalogue.CreateAsync(api, cancellationToken);
            await eventLogger.LogAsync(Entity, api.Id, $"{api.Code} {api.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/catalogue/{api.Id}", api);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveCatalogueApiRequest request, HttpContext context, ApiCatalogueRepository catalogue, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await catalogue.FindAsync(id, caller.ClientId, cancellationToken) is not { } api) return Results.NotFound();
            var now = DateTime.UtcNow;
            await ApplyAsync(api, request, catalogue, caller.ClientId, now, cancellationToken);
            api.UpdatedAt = now;
            api.UpdatedBy = caller.Actor.Name;
            await catalogue.UpdateAsync(api.Id, api, cancellationToken);
            await eventLogger.LogAsync(Entity, api.Id, $"{api.Code} {api.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(api);
        }, A360Actions.Edit);

    private static Task<IResult> StatusAsync(
        string id, CatalogueStatusRequest request, HttpContext context, ApiCatalogueRepository catalogue, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await catalogue.FindAsync(id, caller.ClientId, cancellationToken) is not { } api) return Results.NotFound();
            var errors = new IntegrationErrors();
            var status = IntegrationText.Pick(request.Status, ApiCatalogueStatus.All, "");
            if (status.Length == 0) errors.Add("Status", $"Status is one of {IntegrationText.Join(ApiCatalogueStatus.All)}");
            if (request.ReplacedBy?.Trim().Length > 150) errors.Add("ReplacedBy", "At most 150 characters");
            if (errors.Count > 0) throw new IntegrationValidationException(errors);
            var now = DateTime.UtcNow;
            SetStatus(api, status, IntegrationText.Clean(request.ReplacedBy) ?? api.ReplacedBy, now);
            api.UpdatedAt = now;
            api.UpdatedBy = caller.Actor.Name;
            await catalogue.UpdateAsync(api.Id, api, cancellationToken);
            await eventLogger.LogAsync(Entity, api.Id, $"{api.Code} {api.Name}: {status}", EventAction.Updated, cancellationToken);
            return Results.Ok(api);
        }, A360Actions.Edit);

    private static void SetStatus(ApiCatalogueEntry api, string status, string? replacedBy, DateTime now)
    {
        if (status == ApiCatalogueStatus.Deprecated && api.Status != ApiCatalogueStatus.Deprecated) api.DeprecatedAt = now;
        if (status is not (ApiCatalogueStatus.Deprecated or ApiCatalogueStatus.Retired)) api.DeprecatedAt = null;
        api.ReplacedBy = status is ApiCatalogueStatus.Deprecated or ApiCatalogueStatus.Retired ? replacedBy : null;
        api.Status = status;
    }

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ApiCatalogueRepository catalogue, ApiConsumerRepository consumers, ApiUsageRepository usage, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await catalogue.FindAsync(id, caller.ClientId, cancellationToken) is not { } api) return Results.NotFound();
            var named = await consumers.CountNamingApiAsync(caller.ClientId, api.Code, cancellationToken);
            if (named > 0) return Results.Conflict(new { message = $"{named} consumer(s) use {api.Name}. Deprecate it instead, or take it off their list first." });
            api.IsDeleted = true;
            api.UpdatedAt = DateTime.UtcNow;
            api.UpdatedBy = caller.Actor.Name;
            await catalogue.UpdateAsync(api.Id, api, cancellationToken);
            await usage.DeleteForApiAsync(api.Id, cancellationToken);
            await eventLogger.LogAsync(Entity, api.Id, $"{api.Code} {api.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    public static async Task ApplyAsync(
        ApiCatalogueEntry api, SaveCatalogueApiRequest request, ApiCatalogueRepository catalogue, string? clientId, DateTime now, CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var code = IntegrationText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && api.Id is not null && !code.Equals(api.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "An API's code can't change: consumers and usage refer to it");
        else if (code is not null && !IntegrationText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && api.Id is null && await catalogue.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already an API {code}");
        var name = IntegrationText.Clean(request.Name);
        if (name is null || name.Length > 150) errors.Add("Name", "API name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");
        var module = IntegrationText.Clean(request.Module);
        if (module is null || module.Length > 100) errors.Add("Module", "Module is required (at most 100 characters)");
        var method = IntegrationText.Pick(request.Method, IntegrationMethods.All, api.Method);
        if (method.Length == 0) errors.Add("Method", $"Method is one of {IntegrationText.Join(IntegrationMethods.All)}");
        var path = IntegrationText.Clean(request.Path);
        if (!ApiPaths.IsValid(path)) errors.Add("Path", "Endpoint is a path starting with '/', e.g. /api/v1/assets/{id} (no spaces, query or '..'; at most 300 characters)");
        var auth = IntegrationText.Pick(AuthOf(request.Auth), ApiCatalogueAuth.All, api.Auth);
        if (auth.Length == 0) errors.Add("Auth", $"Authentication is one of {IntegrationText.Join(ApiCatalogueAuth.All)}");
        var authDetail = IntegrationText.Clean(request.AuthDetail) ?? DetailOf(request.Auth);
        if (authDetail?.Length > 200) errors.Add("AuthDetail", "At most 200 characters");
        if (request.RateLimitPerMinute is < 1 or > 1_000_000) errors.Add("RateLimitPerMinute", "Rate limit is 1 to 1,000,000 requests a minute");
        var version = IntegrationText.Clean(request.Version) ?? api.Version;
        if (version.Length > 20) errors.Add("Version", "Version is at most 20 characters, e.g. v1.0");
        var format = IntegrationText.Pick(request.DataFormat, ApiDataFormats.All, api.DataFormat);
        if (format.Length == 0) errors.Add("DataFormat", $"Data format is one of {IntegrationText.Join(ApiDataFormats.All)}");
        var status = IntegrationText.Pick(request.Status, ApiCatalogueStatus.All, api.Status ?? ApiCatalogueStatus.Active);
        if (status.Length == 0) errors.Add("Status", $"Status is one of {IntegrationText.Join(ApiCatalogueStatus.All)}");
        foreach (var (field, sample) in new[] { ("SampleRequest", request.SampleRequest), ("SampleResponse", request.SampleResponse) })
        {
            if (sample?.Length > 20000) errors.Add(field, "At most 20,000 characters");
            else if (!string.IsNullOrWhiteSpace(sample) && format == ApiDataFormats.Json && IntegrationJson.TryParse(sample) is null) errors.Add(field, "Not valid JSON");
        }

        var tags = IntegrationText.List(request.Tags);
        if (tags.Count > 10 || tags.Any(t => t.Length > 40)) errors.Add("Tags", "At most 10 tags of 40 characters");
        var samples = new Dictionary<string, string>(StringComparer.Ordinal);
        var placeholders = path is null ? [] : ApiPaths.Placeholders(path);
        foreach (var (key, value) in request.SampleValues ?? api.SampleValues)
        {
            if (!placeholders.Contains(key)) errors.Add("SampleValues", $"{key} isn't a {{placeholder}} of the path");
            else if (value is null || value.Length > 200) errors.Add("SampleValues", $"{key}: at most 200 characters");
            else samples[key] = value;
        }

        var docs = IntegrationText.Clean(request.DocumentationUrl);
        if (docs is not null && (docs.Length > 500 || !Uri.TryCreate(docs, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            errors.Add("DocumentationUrl", "An http(s) address");
        var replacedBy = IntegrationText.Clean(request.ReplacedBy);
        if (replacedBy?.Length > 150) errors.Add("ReplacedBy", "At most 150 characters");
        if (path is not null && method.Length > 0 && errors.Count == 0
            && await catalogue.SameRouteAsync(method, path, version, clientId, api.Id, cancellationToken) is { } twin)
            errors.Add("Path", $"{twin.Code} {twin.Name} is already {method} {path} ({version})");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        api.Code = code ?? api.Code!;
        api.Name = name!;
        api.Description = IntegrationText.Clean(request.Description);
        api.Module = module!;
        api.Method = method;
        api.Path = path!;
        api.Auth = auth;
        api.AuthDetail = auth == ApiCatalogueAuth.None ? null : authDetail;
        api.RateLimitPerMinute = request.RateLimitPerMinute;
        api.Version = version;
        api.DataFormat = format;
        api.Tags = tags;
        api.SampleRequest = IntegrationText.Clean(request.SampleRequest);
        api.SampleResponse = IntegrationText.Clean(request.SampleResponse);
        api.SampleValues = samples;
        api.DocumentationUrl = docs;
        SetStatus(api, status, replacedBy, now);
    }

    /// <summary>"OAuth2 (Client Credentials / Authorization Code)" → OAuth2; "OAuth 2.0" → OAuth2; "Bearer" → Bearer (JWT).</summary>
    private static string? AuthOf(string? text)
    {
        if (text is null) return null;
        var head = text.Split('(')[0].Trim();
        if (head.Replace(" ", "").Replace(".0", "").Equals("OAuth2", StringComparison.OrdinalIgnoreCase)) return ApiCatalogueAuth.OAuth2;
        if (head.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || head.Equals("JWT", StringComparison.OrdinalIgnoreCase)) return ApiCatalogueAuth.Bearer;
        if (head.Equals("ApiKey", StringComparison.OrdinalIgnoreCase)) return ApiCatalogueAuth.ApiKey;
        return head;
    }

    private static string? DetailOf(string? text) => text is not null && text.IndexOf('(') is > 0 and var i && text.EndsWith(')') ? text[(i + 1)..^1].Trim() : null;

    private static object TestRow(ApiTestCall t) => new
    {
        t.Id, t.ApiId, t.ApiCode, ApiName = t.ApiName, t.Method, t.Url, t.At, t.By, t.StatusCode, t.Success, t.DurationMs, t.Error
    };

    private static Task<IResult> TestsAsync(
        string? apiId, int? limit, HttpContext context, ApiTestCallRepository tests, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await tests.RecentAsync(caller.ClientId, apiId, limit ?? 10, cancellationToken)).Select(TestRow)), A360Actions.View);

    /// <summary>
    /// Test API: calls the API at <see cref="IntegrationEngineSettings.CatalogueTestBaseUrl"/> with the tester's own sign-in,
    /// so a test can do only what the tester may do (a POST really creates the record). The call is kept with its result.
    /// </summary>
    private static Task<IResult> TestAsync(
        string id, TestCatalogueApiRequest? request, HttpContext context, ApiCatalogueRepository catalogue, ApiTestCallRepository tests, IHttpClientFactory clients,
        IntegrationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await catalogue.FindAsync(id, caller.ClientId, cancellationToken) is not { } api) return Results.NotFound();
            var baseUrl = settings.CatalogueTestBaseUrl ?? settings.CatalogueBaseUrl;
            if (baseUrl is null) return Results.Conflict(new { message = $"Test API is off: set {IntegrationEngineSettings.SectionName}:CatalogueTestBaseUrl (the API gateway's address)." });
            if (api.Status == ApiCatalogueStatus.Retired) return Results.Conflict(new { message = $"{api.Name} is retired." });
            var (path, missing) = ApiPaths.Fill(api.Path, request?.Values, api.SampleValues);
            if (missing.Count > 0) throw new IntegrationValidationException(new IntegrationErrors { { "Values", $"Give a value for {IntegrationText.Join(missing)}" } });

            var url = baseUrl.TrimEnd('/') + path;
            var body = IntegrationMethods.HasBody(api.Method) ? request?.Body?.ToJsonString() ?? api.SampleRequest : null;
            using var message = new HttpRequestMessage(new HttpMethod(api.Method), url);
            message.Headers.TryAddWithoutValidation("Accept", ApiDataFormats.MediaType(api.DataFormat));
            if (context.Request.Headers.Authorization.ToString() is { Length: > 0 } authorization) message.Headers.TryAddWithoutValidation("Authorization", authorization);
            if (body is not null) message.Content = new StringContent(body, Encoding.UTF8, ApiDataFormats.MediaType(api.DataFormat));

            var watch = Stopwatch.StartNew();
            int? statusCode = null;
            string? text = null;
            string? error = null;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.CatalogueTestTimeoutSeconds, 1, 120)));
                using var response = await clients.CreateClient(TestClientName).SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                statusCode = (int)response.StatusCode;
                text = await IntegrationHttp.ReadLimitedAsync(response, 200_000, timeout.Token);
                if (!response.IsSuccessStatusCode) error = $"{statusCode} {response.ReasonPhrase}";
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                error = $"No answer within {settings.CatalogueTestTimeoutSeconds} seconds";
            }
            catch (HttpRequestException exception)
            {
                error = exception.Message;
            }

            watch.Stop();
            var now = DateTime.UtcNow;
            var call = new ApiTestCall
            {
                ClientId = caller.ClientId, ApiId = api.Id, ApiCode = api.Code, ApiName = api.Name, Method = api.Method, Url = url, At = now, By = caller.Actor.Name,
                StatusCode = statusCode, Success = statusCode is >= 200 and < 300, DurationMs = watch.ElapsedMilliseconds, Error = error,
                ResponseExcerpt = IntegrationText.Cut(text, 2000)
            };
            await tests.AddAsync(call, cancellationToken);
            await catalogue.SetLastTestedAsync(api.Id, now, cancellationToken);
            return Results.Ok(new
            {
                call.Success, call.StatusCode, call.DurationMs, call.Error, call.Url, call.At,
                Json = IntegrationJson.TryParse(text), Body = IntegrationJson.TryParse(text) is null ? IntegrationText.Cut(text, 20000) : null
            });
        }, A360Actions.Edit);

    /// <summary>Export: csv / xlsx (the list), openapi (OpenAPI 3 JSON) or postman (collection v2.1); retired APIs are left out of openapi / postman.</summary>
    private static Task<IResult> ExportAsync(
        string? format, string? ids, string? search, string? module, string? method, string? status, HttpContext context, ApiCatalogueRepository catalogue, IntegrationEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var chosen = IntegrationText.List(ids?.Split(','));
            var (found, _) = await catalogue.PageAsync(new ApiCatalogueQuery(caller.ClientId, module, method, status, search, 0, 5000), cancellationToken);
            var apis = found.Where(a => chosen.Count == 0 || chosen.Contains(a.Id)).ToList();
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm");
            switch (format?.Trim().ToLowerInvariant())
            {
                case "openapi" or "swagger" or "json":
                    var openApi = ApiCatalogueDocs.OpenApi(apis.Where(a => a.Status != ApiCatalogueStatus.Retired).ToList(), settings.CatalogueBaseUrl, "Asset360 API");
                    return Results.File(Encoding.UTF8.GetBytes(openApi.ToJsonString(new() { WriteIndented = true })), "application/json", $"asset360-openapi-{stamp}.json");
                case "postman":
                    var postman = ApiCatalogueDocs.Postman(apis.Where(a => a.Status != ApiCatalogueStatus.Retired).ToList(), settings.CatalogueBaseUrl, "Asset360 API");
                    return Results.File(Encoding.UTF8.GetBytes(postman.ToJsonString(new() { WriteIndented = true })), "application/json", $"asset360-postman-{stamp}.json");
                default:
                    return RbacExport.File(format, "api-catalogue",
                        ["Code", "API Name", "Module", "Method", "Endpoint", "Status", "Auth", "Auth Detail", "Rate Limit / min", "Version", "Data Format", "Last Updated (UTC)"],
                        apis.Select(a => new[]
                        {
                            a.Code, a.Name, a.Module, a.Method, a.Path, a.Status, a.Auth, a.AuthDetail, a.RateLimitPerMinute?.ToString(), a.Version, a.DataFormat,
                            a.UpdatedAt?.ToString("yyyy-MM-dd HH:mm")
                        }));
            }
        }, A360Actions.View);

    /// <summary>Import: each operation of an OpenAPI document becomes a catalogue API (numbered CAT-…).</summary>
    private static Task<IResult> ImportAsync(
        ImportCatalogueRequest request, HttpContext context, ApiCatalogueRepository catalogue, IntegrationNumbers numbers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            List<SaveCatalogueApiRequest> saves;
            List<string> problems = [];
            if (request.Rows is { } rows)
            {
                if (rows.Count is 0 or > MaxImport) throw new IntegrationValidationException(new IntegrationErrors { { "Rows", $"Import 1 to {MaxImport} APIs at a time" } });
                saves = rows.Select(r => r with { Code = null, Module = IntegrationText.Clean(r.Module) ?? IntegrationText.Clean(request.Module), Status = IntegrationText.Clean(r.Status) ?? request.Status,
                    Method = IntegrationText.Clean(r.Method), Auth = IntegrationText.Clean(r.Auth), Version = IntegrationText.Clean(r.Version) }).ToList();
            }
            else
            {
                (var operations, problems) = ApiCatalogueDocs.ReadOpenApi(request.Document, MaxImport);
                if (operations.Count == 0) throw new IntegrationValidationException(new IntegrationErrors { { "Document", problems.FirstOrDefault() ?? "The document has no operations" } });
                saves = operations.Select(op => new SaveCatalogueApiRequest(null, op.Name, op.Description, IntegrationText.Clean(request.Module) ?? op.Tag ?? "Imported", op.Method, op.Path,
                    op.Auth, null, null, op.Version, ApiDataFormats.Json, op.Deprecated ? ApiCatalogueStatus.Deprecated : request.Status ?? ApiCatalogueStatus.Active, null, op.SampleRequest,
                    op.SampleResponse)).ToList();
            }

            var created = new List<string>();
            var updated = new List<string>();
            var skipped = new List<string>();
            foreach (var save in saves)
            {
                var now = DateTime.UtcNow;
                var blank = new ApiCatalogueEntry();
                var (method, path) = ((save.Method ?? blank.Method).ToUpperInvariant(), IntegrationText.Clean(save.Path) ?? "");
                var twin = path.Length == 0 ? null : await catalogue.SameRouteAsync(method, path, save.Version ?? blank.Version, caller.ClientId, null, cancellationToken);
                try
                {
                    if (twin is not null)
                    {
                        if (request.Overwrite != true)
                        {
                            skipped.Add($"{method} {path}: already {twin.Code}");
                            continue;
                        }

                        await ApplyAsync(twin, save with { Code = twin.Code, Module = IntegrationText.Clean(request.Module) ?? twin.Module }, catalogue, caller.ClientId, now, cancellationToken);
                        twin.UpdatedAt = now;
                        twin.UpdatedBy = caller.Actor.Name;
                        await catalogue.UpdateAsync(twin.Id, twin, cancellationToken);
                        updated.Add(twin.Code);
                        continue;
                    }

                    var api = new ApiCatalogueEntry
                    {
                        Status = ApiCatalogueStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                        UpdatedAt = now, UpdatedBy = caller.Actor.Name
                    };
                    await ApplyAsync(api, save, catalogue, caller.ClientId, now, cancellationToken);
                    api.Code = await numbers.CatalogueAsync(caller.ClientId, cancellationToken);
                    api = await catalogue.CreateAsync(api, cancellationToken);
                    created.Add(api.Code);
                }
                catch (IntegrationValidationException invalid)
                {
                    skipped.Add($"{(path.Length > 0 ? $"{method} {path}" : save.Name ?? "A row without a name")}: {string.Join("; ", invalid.Errors.SelectMany(e => e.Value))}");
                }
            }

            await eventLogger.LogAsync(Entity, "import", $"Imported {created.Count} API(s), updated {updated.Count}", EventAction.Created, cancellationToken);
            return Results.Ok(new { Created = created, Updated = updated, Skipped = skipped, Problems = problems });
        }, A360Actions.Create);

    /// <summary>
    /// Adds reported calls to the usage figures (for services and administrators): each item names the API by code, or by
    /// method and request path (matched to a catalogue path template), with the day (default today, UTC) and the consumer.
    /// </summary>
    private static Task<IResult> ReportUsageAsync(
        ReportApiUsageRequest request, HttpContext context, ApiCatalogueRepository catalogue, ApiConsumerRepository consumers, ApiUsageRepository usage,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (!caller.Actor.IsService && !caller.Actor.FullAccess) throw PlatformException.Forbidden("Only services and administrators report API usage.");
            var items = request.Items ?? [];
            if (items.Count is 0 or > 1000) throw new IntegrationValidationException(new IntegrationErrors { { "Items", "Report 1 to 1000 items" } });

            var apis = await catalogue.AllAsync(caller.ClientId, cancellationToken);
            var today = DateTime.UtcNow.Date;
            var accepted = 0;
            var unmatched = new List<string>();
            var known = new Dictionary<string, ApiConsumer?>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var label = item.ApiCode ?? $"{item.Method} {item.Path}";
                var api = item.ApiCode is not null
                    ? apis.FirstOrDefault(a => a.Code.Equals(item.ApiCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    : item.Method is null || item.Path is null ? null
                    : apis.Where(a => a.Method.Equals(item.Method.Trim(), StringComparison.OrdinalIgnoreCase) && ApiPaths.Matches(a.Path, item.Path.Trim()))
                        .OrderBy(a => a.Status == ApiCatalogueStatus.Active ? 0 : 1).ThenBy(a => ApiPaths.Placeholders(a.Path).Count).FirstOrDefault();
                var day = (item.Day ?? today).ToUniversalTime().Date;
                if (api is null || item.Calls is < 0 or > 1_000_000_000 || item.Failures < 0 || item.Failures > item.Calls || item.TotalDurationMs < 0 || day > today || day < today.AddDays(-400))
                {
                    unmatched.Add(api is null ? $"{label}: no such catalogue API" : $"{label}: counts or day out of range");
                    continue;
                }

                var consumerName = IntegrationText.Cut(IntegrationText.Clean(item.Consumer), 100) ?? "";
                if (consumerName.Length > 0)
                {
                    if (!known.TryGetValue(consumerName, out var consumer)) known[consumerName] = consumer = await consumers.ByIdentifierAsync(consumerName, caller.ClientId, cancellationToken);
                    if (consumer is not null)
                    {
                        consumerName = consumer.Code;
                        await consumers.TouchAsync(consumer.Id, day.AddDays(1).AddTicks(-1) < DateTime.UtcNow ? day.AddDays(1).AddTicks(-1) : DateTime.UtcNow, cancellationToken);
                    }
                }

                await usage.AddAsync(caller.ClientId, api.Id, api.Code, day, consumerName, item.Calls, item.Failures, item.TotalDurationMs, cancellationToken);
                accepted++;
            }

            return Results.Ok(new { Accepted = accepted, Unmatched = unmatched });
        }, A360Actions.Create);

    private static Task<IResult> ConsumersAsync(
        string? status, string? type, string? search, HttpContext context, ApiConsumerRepository consumers, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await consumers.SearchAsync(caller.ClientId, status, type, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> ConsumerAsync(
        string id, HttpContext context, ApiConsumerRepository consumers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await consumers.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } consumer ? Results.Ok(consumer) : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateConsumerAsync(
        SaveApiConsumerRequest request, HttpContext context, ApiConsumerRepository consumers, ApiCatalogueRepository catalogue, IntegrationNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var consumer = new ApiConsumer
            {
                Status = ApiConsumerStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            await ApplyConsumerAsync(consumer, request, consumers, catalogue, caller.ClientId, cancellationToken);
            consumer.Code ??= await numbers.ConsumerAsync(caller.ClientId, cancellationToken);
            consumer = await consumers.CreateAsync(consumer, cancellationToken);
            await eventLogger.LogAsync("ApiConsumer", consumer.Id, $"{consumer.Code} {consumer.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/catalogue-consumers/{consumer.Id}", consumer);
        }, A360Actions.Create);

    private static Task<IResult> UpdateConsumerAsync(
        string id, SaveApiConsumerRequest request, HttpContext context, ApiConsumerRepository consumers, ApiCatalogueRepository catalogue, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await consumers.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } consumer) return Results.NotFound();
            await ApplyConsumerAsync(consumer, request, consumers, catalogue, caller.ClientId, cancellationToken);
            consumer.UpdatedAt = DateTime.UtcNow;
            consumer.UpdatedBy = caller.Actor.Name;
            await consumers.UpdateAsync(consumer.Id, consumer, cancellationToken);
            await eventLogger.LogAsync("ApiConsumer", consumer.Id, $"{consumer.Code} {consumer.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(consumer);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteConsumerAsync(
        string id, HttpContext context, ApiConsumerRepository consumers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await consumers.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } consumer) return Results.NotFound();
            consumer.IsDeleted = true;
            consumer.UpdatedAt = DateTime.UtcNow;
            consumer.UpdatedBy = caller.Actor.Name;
            await consumers.UpdateAsync(consumer.Id, consumer, cancellationToken);
            await eventLogger.LogAsync("ApiConsumer", consumer.Id, $"{consumer.Code} {consumer.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task ApplyConsumerAsync(
        ApiConsumer consumer, SaveApiConsumerRequest request, ApiConsumerRepository consumers, ApiCatalogueRepository catalogue, string? clientId,
        CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var code = IntegrationText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && consumer.Id is not null && !code.Equals(consumer.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "A consumer's code can't change");
        else if (code is not null && !IntegrationText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && consumer.Id is null && await consumers.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already a consumer {code}");
        var name = IntegrationText.Clean(request.Name);
        if (name is null || name.Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        var type = IntegrationText.Pick(request.Type, ApiConsumerTypes.All, consumer.Type);
        if (type.Length == 0) errors.Add("Type", $"Type is one of {IntegrationText.Join(ApiConsumerTypes.All)}");
        var status = IntegrationText.Pick(request.Status, ApiConsumerStatus.All, consumer.Status ?? ApiConsumerStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        var email = IntegrationText.Clean(request.ContactEmail);
        if (email is not null && !IntegrationText.IsEmail(email)) errors.Add("ContactEmail", "Not an email address");
        foreach (var (field, value) in new[] { ("Organization", request.Organization), ("ContactName", request.ContactName), ("ClientIdentifier", request.ClientIdentifier) })
            if (value?.Trim().Length > 150) errors.Add(field, "At most 150 characters");
        var known = (await catalogue.AllAsync(clientId, cancellationToken)).Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var codes = IntegrationText.List(request.ApiCodes).Select(c => c.ToUpperInvariant()).ToList();
        foreach (var unknown in codes.Where(c => !known.Contains(c))) errors.Add("ApiCodes", $"There is no catalogue API {unknown}");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        consumer.Code = code ?? consumer.Code!;
        consumer.Name = name!;
        consumer.Type = type;
        consumer.Organization = IntegrationText.Clean(request.Organization);
        consumer.ContactName = IntegrationText.Clean(request.ContactName);
        consumer.ContactEmail = email;
        consumer.ClientIdentifier = IntegrationText.Clean(request.ClientIdentifier);
        consumer.ApiCodes = codes;
        consumer.Status = status;
    }
}
