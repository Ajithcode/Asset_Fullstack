using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.IO;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>Reading and writing dotted paths in JSON, hashing, and moving JSON in and out of MongoDB.</summary>
public static class IntegrationJson
{
    private static readonly JsonWriterSettings Relaxed = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };

    /// <summary>The value at a dotted path (a number picks a list item); names match exactly, then ignoring case.</summary>
    public static JsonNode? Get(JsonNode? node, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return node;
        foreach (var segment in path.Split('.'))
        {
            node = node switch
            {
                JsonObject o => o.TryGetPropertyValue(segment, out var exact) ? exact
                    : o.FirstOrDefault(p => p.Key.Equals(segment, StringComparison.OrdinalIgnoreCase)).Value,
                JsonArray a when int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < a.Count => a[i],
                _ => null
            };
            if (node is null) return null;
        }

        return node;
    }

    /// <summary>Puts a value at a dotted path, making the objects on the way.</summary>
    public static void Set(JsonObject target, string path, JsonNode? value)
    {
        var segments = path.Split('.');
        var current = target;
        foreach (var segment in segments[..^1])
        {
            if (current[segment] is not JsonObject next)
            {
                next = new JsonObject();
                current[segment] = next;
            }

            current = next;
        }

        current[segments[^1]] = value;
    }

    /// <summary>A scalar as text (strings without quotes); objects and lists as JSON; null as null.</summary>
    public static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.Null => null,
        _ => node.ToJsonString()
    };

    public static bool IsEmpty(JsonNode? node) => node is null || (node is JsonValue v && v.GetValueKind() == JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetValue<string>()));

    /// <summary>JSON with object keys sorted, so equal data writes equal text.</summary>
    public static string Canonical(JsonNode? node)
    {
        static JsonNode? Sort(JsonNode? n) => n switch
        {
            JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
            JsonArray a => new JsonArray(a.Select(Sort).ToArray()),
            _ => n?.DeepClone()
        };

        return Sort(node)?.ToJsonString() ?? "null";
    }

    public static string Hash(JsonNode? node) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(node)))).ToLowerInvariant();

    public static BsonDocument ToBson(JsonObject json) => BsonDocument.Parse(json.ToJsonString());

    public static JsonObject FromBson(BsonDocument document) => JsonNode.Parse(document.ToJson(Relaxed)) as JsonObject ?? new JsonObject();

    /// <summary>Parses JSON text; null when it isn't JSON.</summary>
    public static JsonNode? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record IntegrationMapResult(JsonObject Output, List<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>Applies field mappings to a record, and fills {placeholders} in paths and query values.</summary>
public static class IntegrationMapper
{
    private static readonly Regex Placeholder = new(@"\{([A-Za-z0-9_.-]{1,300})\}", RegexOptions.Compiled);
    private static readonly string[] Truthy = ["true", "1", "yes", "y", "on"];
    private static readonly string[] Falsy = ["false", "0", "no", "n", "off"];

    /// <summary>The mapped record; with no mappings, a copy of the source object.</summary>
    /// <param name="lookup">Finds a Lookup row's value for a key (sync jobs only).</param>
    public static IntegrationMapResult Map(
        JsonNode? source, IReadOnlyCollection<IntegrationFieldMapping> fields, Func<IntegrationFieldMapping, string, JsonNode?>? lookup = null)
    {
        var errors = new List<string>();
        if (fields.Count == 0)
        {
            return new IntegrationMapResult(source?.DeepClone() as JsonObject ?? new JsonObject(), source is JsonObject ? errors : ["The record isn't a JSON object"]);
        }

        var output = new JsonObject();
        foreach (var field in fields)
        {
            var value = field.Transform == IntegrationTransforms.Constant || field.Source is null ? null : IntegrationJson.Get(source, field.Source);
            try
            {
                value = field.Transform switch
                {
                    IntegrationTransforms.Formula => IntegrationFormula.Run(field.Value ?? "", source, value),
                    IntegrationTransforms.Lookup => IntegrationJson.IsEmpty(value) ? null
                        : lookup is null ? throw new FormatException("Lookups work in sync jobs only")
                        : lookup(field, IntegrationJson.Text(value)!.Trim()) ?? throw new FormatException($"{field.Value}: nothing found for \"{IntegrationText.Cut(IntegrationJson.Text(value), 50)}\""),
                    _ => Apply(field, value)
                };
            }
            catch (FormatException problem)
            {
                errors.Add($"{field.Target}: {problem.Message}");
                continue;
            }

            if (IntegrationJson.IsEmpty(value))
            {
                if (field.Required) errors.Add($"{field.Target} is required (from {field.Source ?? (field.Transform == IntegrationTransforms.Formula ? "a formula" : "a constant")})");
                if (value is null) continue;
            }

            IntegrationJson.Set(output, field.Target, value);
        }

        return new IntegrationMapResult(output, errors);
    }

    private static JsonNode? Apply(IntegrationFieldMapping field, JsonNode? value)
    {
        var text = IntegrationJson.Text(value);
        switch (field.Transform)
        {
            case IntegrationTransforms.Constant: return field.Value is null ? null : JsonValue.Create(field.Value);
            case IntegrationTransforms.Default: return IntegrationJson.IsEmpty(value) ? (field.Value is null ? null : JsonValue.Create(field.Value)) : value!.DeepClone();
            case IntegrationTransforms.Trim: return text is null ? null : JsonValue.Create(text.Trim());
            case IntegrationTransforms.Upper: return text is null ? null : JsonValue.Create(text.Trim().ToUpperInvariant());
            case IntegrationTransforms.Lower: return text is null ? null : JsonValue.Create(text.Trim().ToLowerInvariant());
            case IntegrationTransforms.ValueMap or IntegrationTransforms.CodeMap:
                if (string.IsNullOrWhiteSpace(text)) return null;
                var pairs = Pairs(field.Value);
                var hit = pairs.FirstOrDefault(p => p.From.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)) ?? pairs.FirstOrDefault(p => p.From == "*");
                return hit is not null ? JsonValue.Create(hit.To)
                    : field.Transform == IntegrationTransforms.ValueMap ? value!.DeepClone() : throw new FormatException($"\"{IntegrationText.Cut(text, 50)}\" isn't in the code map");
            case IntegrationTransforms.Text: return text is null ? null : JsonValue.Create(text);
            case IntegrationTransforms.Number:
                if (string.IsNullOrWhiteSpace(text)) return null;
                return decimal.TryParse(text.Trim(), NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var number)
                    ? JsonValue.Create(number) : throw new FormatException($"\"{IntegrationText.Cut(text, 50)}\" isn't a number");
            case IntegrationTransforms.Integer:
                if (string.IsNullOrWhiteSpace(text)) return null;
                return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var whole) && whole == decimal.Truncate(whole)
                       && whole is >= long.MinValue and <= long.MaxValue
                    ? JsonValue.Create((long)whole) : throw new FormatException($"\"{IntegrationText.Cut(text, 50)}\" isn't a whole number");
            case IntegrationTransforms.Boolean:
                if (string.IsNullOrWhiteSpace(text)) return null;
                var flag = text.Trim().ToLowerInvariant();
                return Truthy.Contains(flag) ? JsonValue.Create(true) : Falsy.Contains(flag) ? JsonValue.Create(false)
                    : throw new FormatException($"\"{IntegrationText.Cut(text, 50)}\" isn't yes / no");
            case IntegrationTransforms.Date:
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (!DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                    throw new FormatException($"\"{IntegrationText.Cut(text, 50)}\" isn't a date");
                return JsonValue.Create(date.UtcDateTime.ToString(field.Value ?? "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            default:
                return value?.DeepClone();
        }
    }

    public sealed record MapPair(string From, string To);

    /// <summary>"In Service=ACTIVE; Retired=INACTIVE" → pairs; entries without "=" are left out.</summary>
    public static List<MapPair> Pairs(string? text) =>
        (text ?? "").Split([';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => (Text: p, At: p.IndexOf('='))).Where(p => p.At > 0).Select(p => new MapPair(p.Text[..p.At].Trim(), p.Text[(p.At + 1)..].Trim())).ToList();

    /// <summary>"VENDORS.name" → job VENDORS, field name.</summary>
    public static (string Job, string Field)? LookupTarget(string? value) =>
        value?.Trim() is { } v && v.IndexOf('.') is > 0 and var dot && IntegrationText.IsCode(v[..dot]) && IntegrationText.IsTargetPath(v[(dot + 1)..]) ? (v[..dot], v[(dot + 1)..]) : null;

    /// <summary>The template with each {path} replaced by that value of <paramref name="data"/> (URL-escaped when <paramref name="escape"/>); missing values listed.</summary>
    public static (string Text, List<string> Missing) Fill(string template, JsonNode? data, bool escape = true)
    {
        var missing = new List<string>();
        var text = Placeholder.Replace(template, match =>
        {
            var value = IntegrationJson.Text(IntegrationJson.Get(data, match.Groups[1].Value));
            if (string.IsNullOrEmpty(value))
            {
                missing.Add(match.Groups[1].Value);
                return "";
            }

            return escape ? Uri.EscapeDataString(value) : value;
        });
        return (text, missing);
    }

    /// <summary>Checks a list of mappings; problems added to <paramref name="errors"/> under <paramref name="field"/>.</summary>
    public static List<IntegrationFieldMapping> Check(IEnumerable<IntegrationFieldMapping>? mappings, IntegrationErrors errors, string field, bool lookups = false)
    {
        var list = new List<IntegrationFieldMapping>();
        foreach (var mapping in mappings ?? [])
        {
            var target = mapping.Target?.Trim() ?? "";
            var source = IntegrationText.Clean(mapping.Source);
            var transform = IntegrationText.Pick(mapping.Transform ?? IntegrationTransforms.None, IntegrationTransforms.All, IntegrationTransforms.None);
            if (!IntegrationText.IsTargetPath(target)) errors.Add(field, $"\"{target}\": a target is names separated by '.' (letters, digits, '_' or '-')");
            if (transform.Length == 0) errors.Add(field, $"{target}: transform is one of {IntegrationText.Join(IntegrationTransforms.All)}");
            if (transform != IntegrationTransforms.Constant && !(transform == IntegrationTransforms.Formula && source is null) && !IntegrationText.IsSourcePath(source)) errors.Add(field, $"{target}: choose the source field (a dotted path)");
            if (transform is IntegrationTransforms.Constant && mapping.Value is null) errors.Add(field, $"{target}: give the constant value");
            if (transform is IntegrationTransforms.ValueMap or IntegrationTransforms.CodeMap
                && (Pairs(mapping.Value) is not { Count: > 0 } pairs || pairs.Count != mapping.Value!.Split([';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length))
                errors.Add(field, $"{target}: list the values as In Service=ACTIVE; Retired=INACTIVE");
            if (transform == IntegrationTransforms.Formula && IntegrationFormula.Problem(mapping.Value) is { } wrong) errors.Add(field, $"{target}: {wrong}");
            if (transform == IntegrationTransforms.Lookup && !lookups) errors.Add(field, $"{target}: lookups work in sync jobs only");
            else if (transform == IntegrationTransforms.Lookup && LookupTarget(mapping.Value) is null) errors.Add(field, $"{target}: say which sync job and field to look in, e.g. VENDORS.name");
            if (mapping.Value?.Length > 500) errors.Add(field, $"{target}: value is at most 500 characters");
            if (transform == IntegrationTransforms.Date && mapping.Value is { } format)
            {
                try
                {
                    _ = DateTime.UtcNow.ToString(format, CultureInfo.InvariantCulture);
                }
                catch (FormatException)
                {
                    errors.Add(field, $"{target}: \"{format}\" isn't a date format");
                }
            }

            list.Add(new IntegrationFieldMapping { Source = source, Target = target, Transform = transform, Value = mapping.Value, Required = mapping.Required });
        }

        if (list.Count > 300) errors.Add(field, "At most 300 fields");
        foreach (var duplicate in list.GroupBy(m => m.Target, StringComparer.Ordinal).Where(g => g.Count() > 1)) errors.Add(field, $"{duplicate.Key} is mapped more than once");
        var targets = list.Select(m => m.Target).ToHashSet(StringComparer.Ordinal);
        foreach (var clash in list.Where(m => targets.Any(t => t.StartsWith(m.Target + ".", StringComparison.Ordinal)))) errors.Add(field, $"{clash.Target} is a value and also holds other fields");
        return list;
    }
}
