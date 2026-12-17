using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace A360.SharedPlatform.Api.IntegrationEngine.Apis;

/// <summary>Paths with {placeholders}: checking, filling and matching real request paths.</summary>
public static partial class ApiPaths
{
    [GeneratedRegex(@"\{([A-Za-z_][A-Za-z0-9_]{0,49})\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"^/[A-Za-z0-9\-._~/{}:@!$&'()*+,;=%]*$")]
    private static partial Regex PathPattern();

    public static IReadOnlyList<string> Placeholders(string path) => PlaceholderPattern().Matches(path).Select(m => m.Groups[1].Value).Distinct().ToList();

    /// <summary>A path from the API's base address: starts with '/', no spaces, no '..', no query, at most 300 characters.</summary>
    public static bool IsValid(string? path) =>
        path is { Length: > 0 and <= 300 } && PathPattern().IsMatch(path) && !path.Contains("..") && !path.Contains("//")
        && path.Count(c => c == '{') == path.Count(c => c == '}') && path.Count(c => c == '{') == PlaceholderPattern().Matches(path).Count;

    /// <summary>Fills {placeholders} (escaped) from the values given, then the samples; returns what had no value.</summary>
    public static (string Path, List<string> Missing) Fill(string path, IReadOnlyDictionary<string, string>? values, IReadOnlyDictionary<string, string> samples)
    {
        var missing = new List<string>();
        var filled = PlaceholderPattern().Replace(path, m =>
        {
            var name = m.Groups[1].Value;
            var value = values?.GetValueOrDefault(name) ?? samples.GetValueOrDefault(name);
            if (string.IsNullOrEmpty(value))
            {
                missing.Add(name);
                return m.Value;
            }

            return Uri.EscapeDataString(value);
        });
        return (filled, missing);
    }

    /// <summary>Whether a request path (no query) is this template: each {placeholder} stands for one path segment.</summary>
    public static bool Matches(string template, string requestPath)
    {
        var pattern = "^" + string.Join("/", template.TrimEnd('/').Split('/').Select(segment =>
            PlaceholderPattern().Replace(Regex.Escape(segment).Replace(@"\{", "{"), "[^/]+"))) + "/?$";
        return Regex.IsMatch(requestPath.Split('?')[0], pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    }

    /// <summary>The address an API is called at: the base and the path with sample values.</summary>
    public static string Url(string? baseUrl, ApiCatalogueEntry api, IReadOnlyDictionary<string, string>? values = null) =>
        (baseUrl ?? "https://<your-asset360-host>").TrimEnd('/') + Fill(api.Path, values, api.SampleValues).Path;
}

/// <summary>Example code, OpenAPI and Postman documents for catalogue APIs, and reading an OpenAPI document in.</summary>
public static class ApiCatalogueDocs
{
    public static readonly string[] Languages = ["curl", "javascript", "python", "csharp"];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static (string Name, string Value)? AuthHeader(string auth) => auth switch
    {
        ApiCatalogueAuth.OAuth2 or ApiCatalogueAuth.Bearer => ("Authorization", "Bearer <access_token>"),
        ApiCatalogueAuth.ApiKey => ("X-API-Key", "<api_key>"),
        ApiCatalogueAuth.Basic => ("Authorization", "Basic <base64(user:password)>"),
        _ => null
    };

    private static string? Body(ApiCatalogueEntry api)
    {
        if (!IntegrationMethods.HasBody(api.Method) || string.IsNullOrWhiteSpace(api.SampleRequest)) return null;
        return IntegrationJson.TryParse(api.SampleRequest) is { } json ? json.ToJsonString(Indented) : api.SampleRequest;
    }

    /// <summary>The Example Request for a language (curl, javascript, python, csharp) and the sample answer.</summary>
    public static (string Request, string? Response) Example(ApiCatalogueEntry api, string? baseUrl, string? language)
    {
        var url = ApiPaths.Url(baseUrl, api);
        var media = ApiDataFormats.MediaType(api.DataFormat);
        var headers = new List<(string Name, string Value)>();
        if (AuthHeader(api.Auth) is { } auth) headers.Add(auth);
        headers.Add(("Accept", media));
        var body = Body(api);
        if (body is not null) headers.Add(("Content-Type", media));
        var response = IntegrationJson.TryParse(api.SampleResponse) is { } json ? json.ToJsonString(Indented) : api.SampleResponse;

        var code = new StringBuilder();
        switch (language?.Trim().ToLowerInvariant())
        {
            case "javascript" or "js" or "node":
                code.Append($"const response = await fetch(\"{url}\", {{\n  method: \"{api.Method}\",\n  headers: {{\n");
                code.Append(string.Join(",\n", headers.Select(h => $"    \"{h.Name}\": \"{h.Value}\""))).Append("\n  }");
                if (body is not null) code.Append($",\n  body: JSON.stringify({Indent(body, 2)})");
                code.Append("\n});\nconst data = await response.json();");
                break;
            case "python" or "py":
                code.Append("import requests\n\n");
                code.Append($"response = requests.request(\n    \"{api.Method}\",\n    \"{url}\",\n    headers={{\n");
                code.Append(string.Join(",\n", headers.Select(h => $"        \"{h.Name}\": \"{h.Value}\""))).Append("\n    }");
                if (body is not null) code.Append($",\n    json={Indent(PythonLiterals(body), 4)}");
                code.Append(",\n)\ndata = response.json()");
                break;
            case "csharp" or "c#" or "dotnet" or ".net":
                code.Append("using var http = new HttpClient();\n");
                code.Append($"using var request = new HttpRequestMessage(HttpMethod.{Pascal(api.Method)}, \"{url}\");\n");
                foreach (var (name, value) in headers.Where(h => h.Name != "Content-Type")) code.Append($"request.Headers.TryAddWithoutValidation(\"{name}\", \"{value}\");\n");
                if (body is not null) code.Append($"request.Content = new StringContent(\"\"\"\n{body}\n\"\"\", System.Text.Encoding.UTF8, \"{media}\");\n");
                code.Append("using var response = await http.SendAsync(request);\nvar data = await response.Content.ReadAsStringAsync();");
                break;
            default:
                code.Append($"curl -X {api.Method} \\\n  \"{url}\"");
                foreach (var (name, value) in headers) code.Append($" \\\n  -H \"{name}: {value}\"");
                if (body is not null) code.Append($" \\\n  -d '{body.Replace("'", "'\\''")}'");
                break;
        }

        return (code.ToString(), response);
    }

    private static string Indent(string text, int spaces) => text.Replace("\n", "\n" + new string(' ', spaces));

    private static string PythonLiterals(string json) => json.Replace(": true", ": True").Replace(": false", ": False").Replace(": null", ": None");

    private static string Pascal(string method) => method[..1] + method[1..].ToLowerInvariant();

    private static JsonObject SecurityScheme(string auth) => auth switch
    {
        ApiCatalogueAuth.OAuth2 => new JsonObject
        {
            ["type"] = "oauth2",
            ["flows"] = new JsonObject
            {
                ["clientCredentials"] = new JsonObject { ["tokenUrl"] = "/oauth/token", ["scopes"] = new JsonObject() },
                ["authorizationCode"] = new JsonObject { ["authorizationUrl"] = "/oauth/authorize", ["tokenUrl"] = "/oauth/token", ["scopes"] = new JsonObject() }
            }
        },
        ApiCatalogueAuth.ApiKey => new JsonObject { ["type"] = "apiKey", ["in"] = "header", ["name"] = "X-API-Key" },
        ApiCatalogueAuth.Bearer => new JsonObject { ["type"] = "http", ["scheme"] = "bearer", ["bearerFormat"] = "JWT" },
        _ => new JsonObject { ["type"] = "http", ["scheme"] = "basic" }
    };

    private static string SchemeName(string auth) => auth switch
    {
        ApiCatalogueAuth.OAuth2 => "oauth2", ApiCatalogueAuth.ApiKey => "apiKey", ApiCatalogueAuth.Bearer => "bearer", _ => "basic"
    };

    /// <summary>An OpenAPI 3.0 document of the APIs (Swagger UI and code generators read it).</summary>
    public static JsonObject OpenApi(IReadOnlyList<ApiCatalogueEntry> apis, string? baseUrl, string title)
    {
        var paths = new JsonObject();
        var schemes = new JsonObject();
        foreach (var api in apis.OrderBy(a => a.Path, StringComparer.Ordinal))
        {
            if (paths[api.Path] is not JsonObject item) paths[api.Path] = item = new JsonObject();
            var media = ApiDataFormats.MediaType(api.DataFormat);
            var operation = new JsonObject
            {
                ["operationId"] = api.Code, ["summary"] = api.Name, ["tags"] = new JsonArray(api.Module),
                ["parameters"] = new JsonArray(ApiPaths.Placeholders(api.Path).Select(p => (JsonNode)new JsonObject
                {
                    ["name"] = p, ["in"] = "path", ["required"] = true, ["schema"] = new JsonObject { ["type"] = "string" },
                    ["example"] = api.SampleValues.GetValueOrDefault(p)
                }).ToArray()),
                ["responses"] = new JsonObject
                {
                    [api.Method == IntegrationMethods.Post ? "201" : "200"] = new JsonObject
                    {
                        ["description"] = "Success",
                        ["content"] = new JsonObject { [media] = IntegrationJson.TryParse(api.SampleResponse) is { } r ? new JsonObject { ["example"] = r } : new JsonObject() }
                    }
                },
                ["x-version"] = api.Version
            };
            if (api.Description is not null) operation["description"] = api.Description;
            if (api.Status == ApiCatalogueStatus.Deprecated) operation["deprecated"] = true;
            if (api.RateLimitPerMinute is { } limit) operation["x-rate-limit-per-minute"] = limit;
            if (IntegrationMethods.HasBody(api.Method))
            {
                operation["requestBody"] = new JsonObject
                {
                    ["content"] = new JsonObject { [media] = IntegrationJson.TryParse(api.SampleRequest) is { } b ? new JsonObject { ["example"] = b } : new JsonObject() }
                };
            }

            if (api.Auth != ApiCatalogueAuth.None)
            {
                schemes[SchemeName(api.Auth)] = SecurityScheme(api.Auth);
                operation["security"] = new JsonArray(new JsonObject { [SchemeName(api.Auth)] = new JsonArray() });
            }

            item[api.Method.ToLowerInvariant()] = operation;
        }

        var document = new JsonObject
        {
            ["openapi"] = "3.0.3",
            ["info"] = new JsonObject { ["title"] = title, ["version"] = apis.Select(a => a.Version).OrderByDescending(v => v, StringComparer.Ordinal).FirstOrDefault() ?? "v1" },
            ["paths"] = paths,
            ["components"] = new JsonObject { ["securitySchemes"] = schemes }
        };
        if (baseUrl is not null) document["servers"] = new JsonArray(new JsonObject { ["url"] = baseUrl });
        return document;
    }

    /// <summary>A Postman collection (v2.1): one folder per module, {{baseUrl}} and {{accessToken}} variables.</summary>
    public static JsonObject Postman(IReadOnlyList<ApiCatalogueEntry> apis, string? baseUrl, string title)
    {
        var folders = apis.GroupBy(a => a.Module).OrderBy(g => g.Key).Select(g => (JsonNode)new JsonObject
        {
            ["name"] = g.Key,
            ["item"] = new JsonArray(g.OrderBy(a => a.Name).Select(api =>
            {
                var headers = new JsonArray(new JsonObject { ["key"] = "Accept", ["value"] = ApiDataFormats.MediaType(api.DataFormat) });
                var request = new JsonObject
                {
                    ["method"] = api.Method, ["header"] = headers, ["description"] = api.Description,
                    ["url"] = new JsonObject
                    {
                        ["raw"] = "{{baseUrl}}" + Regex.Replace(api.Path, @"\{(\w+)\}", ":$1"),
                        ["host"] = new JsonArray("{{baseUrl}}"),
                        ["path"] = new JsonArray(api.Path.Trim('/').Split('/').Select(s => (JsonNode)Regex.Replace(s, @"^\{(\w+)\}$", ":$1")).ToArray()),
                        ["variable"] = new JsonArray(ApiPaths.Placeholders(api.Path).Select(p => (JsonNode)new JsonObject
                        {
                            ["key"] = p, ["value"] = api.SampleValues.GetValueOrDefault(p) ?? ""
                        }).ToArray())
                    }
                };
                if (api.Auth is ApiCatalogueAuth.OAuth2 or ApiCatalogueAuth.Bearer)
                    request["auth"] = new JsonObject { ["type"] = "bearer", ["bearer"] = new JsonArray(new JsonObject { ["key"] = "token", ["value"] = "{{accessToken}}", ["type"] = "string" }) };
                else if (api.Auth == ApiCatalogueAuth.ApiKey) headers.Add(new JsonObject { ["key"] = "X-API-Key", ["value"] = "{{apiKey}}" });
                if (IntegrationMethods.HasBody(api.Method) && !string.IsNullOrWhiteSpace(api.SampleRequest))
                {
                    request["body"] = new JsonObject { ["mode"] = "raw", ["raw"] = api.SampleRequest, ["options"] = new JsonObject { ["raw"] = new JsonObject { ["language"] = "json" } } };
                }

                return (JsonNode)new JsonObject { ["name"] = api.Name, ["request"] = request };
            }).ToArray())
        }).ToArray();

        return new JsonObject
        {
            ["info"] = new JsonObject { ["name"] = title, ["schema"] = "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
            ["item"] = new JsonArray(folders),
            ["variable"] = new JsonArray(
                new JsonObject { ["key"] = "baseUrl", ["value"] = baseUrl ?? "https://<your-asset360-host>" },
                new JsonObject { ["key"] = "accessToken", ["value"] = "" },
                new JsonObject { ["key"] = "apiKey", ["value"] = "" })
        };
    }

    /// <summary>One operation read from an OpenAPI document.</summary>
    public sealed record ImportedOperation(
        string Method, string Path, string Name, string? Description, string? Tag, string Auth, string Version, bool Deprecated, string? SampleRequest, string? SampleResponse);

    /// <summary>The operations of an OpenAPI 3 (or Swagger 2) document in JSON; problems are reported, not thrown.</summary>
    public static (List<ImportedOperation> Operations, List<string> Problems) ReadOpenApi(JsonNode? document, int max)
    {
        var operations = new List<ImportedOperation>();
        var problems = new List<string>();
        if (document?["paths"] is not JsonObject paths)
        {
            problems.Add("Not an OpenAPI document: there are no paths.");
            return (operations, problems);
        }

        var rawVersion = IntegrationJson.Text(document["info"]?["version"])?.Trim();
        var version = string.IsNullOrEmpty(rawVersion) ? "v1.0" : rawVersion.StartsWith('v') ? rawVersion : "v" + rawVersion;
        if (version.Length > 20) version = version[..20];
        var schemes = (document["components"]?["securitySchemes"] ?? document["securityDefinitions"]) as JsonObject;
        var globalSecurity = document["security"] as JsonArray;
        foreach (var (path, node) in paths)
        {
            if (node is not JsonObject item) continue;
            if (!ApiPaths.IsValid(path))
            {
                problems.Add($"{path}: not a path the catalogue can keep (skipped).");
                continue;
            }

            foreach (var (verb, opNode) in item)
            {
                var method = verb.ToUpperInvariant();
                if (!IntegrationMethods.All.Contains(method) || opNode is not JsonObject op) continue;
                if (operations.Count >= max)
                {
                    problems.Add($"Only the first {max} operations were read.");
                    return (operations, problems);
                }

                var name = IntegrationJson.Text(op["summary"]) ?? IntegrationJson.Text(op["operationId"]) ?? $"{method} {path}";
                var tag = (op["tags"] as JsonArray)?.FirstOrDefault() is { } t ? IntegrationJson.Text(t) : null;
                operations.Add(new ImportedOperation(method, path, name.Length > 150 ? name[..150] : name, IntegrationText.Cut(IntegrationJson.Text(op["description"]), 2000), tag,
                    AuthOf((op["security"] as JsonArray) ?? globalSecurity, schemes), version, op["deprecated"]?.GetValueKind() == JsonValueKind.True,
                    Example(op["requestBody"]?["content"]), Example(FirstSuccess(op["responses"] as JsonObject)?["content"])));
            }
        }

        return (operations, problems);
    }

    private static JsonNode? FirstSuccess(JsonObject? responses) =>
        responses?.Where(r => r.Key.StartsWith('2')).OrderBy(r => r.Key).Select(r => r.Value).FirstOrDefault();

    private static string? Example(JsonNode? content) =>
        (content as JsonObject)?.Select(c => c.Value?["example"]).FirstOrDefault(e => e is not null)?.ToJsonString(Indented);

    private static string AuthOf(JsonArray? security, JsonObject? schemes)
    {
        if (security is null || security.Count == 0) return ApiCatalogueAuth.None;
        var name = (security[0] as JsonObject)?.Select(s => s.Key).FirstOrDefault();
        var scheme = name is null ? null : schemes?[name];
        var type = IntegrationJson.Text(scheme?["type"])?.ToLowerInvariant();
        return type switch
        {
            "oauth2" or "openidconnect" => ApiCatalogueAuth.OAuth2,
            "apikey" => ApiCatalogueAuth.ApiKey,
            "http" when IntegrationJson.Text(scheme?["scheme"])?.ToLowerInvariant() == "basic" => ApiCatalogueAuth.Basic,
            "http" or "bearer" => ApiCatalogueAuth.Bearer,
            "basic" => ApiCatalogueAuth.Basic,
            _ => ApiCatalogueAuth.OAuth2
        };
    }
}
