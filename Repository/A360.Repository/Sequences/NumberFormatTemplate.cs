using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace A360.Repository.Sequences;

/// <summary>
/// A number format pattern (Shared Platform Services › Numbering Engine), e.g. "WO-{YYYY}-{CTX:site}-{SEQ:5}":
/// <list type="bullet">
/// <item>{SEQ} or {SEQ:n} — the counter, zero-padded to n digits (exactly once)</item>
/// <item>{PREFIX} — the format's prefix</item>
/// <item>{YYYY} {YY} {MM} {DD} {Q} — the issue date in the format's time zone</item>
/// <item>{CTX:name} — a value the caller passes (site, location, department …), upper-cased; the format's default when missing</item>
/// </list>
/// The Numbering Engine screens' tokens work too: {####} (the counter, padded to as many digits as #, or to the format's
/// padding length), {YYYYMM} {YYYYMMDD}, and {SITE} {WH} {ORG} {DEPT} {TYPE} (short for {CTX:site} … {CTX:type}; callers
/// pass context "site" or "siteCode", "wh" or "warehouse", "org" or "organization", "dept" or "department", "type").
/// Anything else is literal text: letters, digits and - _ / . #
/// </summary>
public static partial class NumberFormatTemplate
{
    public const int MaxLength = 60;

    public static readonly string[] Tokens =
    [
        "{SEQ}", "{SEQ:n}", "{####}", "{PREFIX}", "{YYYY}", "{YY}", "{MM}", "{DD}", "{YYYYMM}", "{YYYYMMDD}", "{Q}",
        "{SITE}", "{WH}", "{ORG}", "{DEPT}", "{TYPE}", "{CTX:name}"
    ];

    /// <summary>Short context tokens and the context name each stands for.</summary>
    public static readonly IReadOnlyDictionary<string, string> ContextTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["SITE"] = "site", ["WH"] = "wh", ["ORG"] = "org", ["DEPT"] = "dept", ["TYPE"] = "type"
    };

    /// <summary>Other names a caller may use for a context value.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> ContextSynonyms = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["site"] = ["siteCode", "site_code"],
        ["wh"] = ["warehouse", "warehouseCode", "warehouse_code"],
        ["org"] = ["organization", "organisation", "orgCode", "org_code"],
        ["dept"] = ["department", "departmentCode", "department_code"],
        ["type"] = ["typeCode", "type_code"]
    };

    /// <summary>How the counter is split: Global (one counter) or one counter per site / warehouse / … value.</summary>
    public static class Scopes
    {
        public const string Global = "Global";
        public const string BySite = "By Site";
        public const string ByWarehouse = "By Warehouse";
        public const string ByOrganization = "By Organization";
        public const string ByDepartment = "By Department";
        public const string ByType = "By Type";

        public static readonly string[] All = [Global, BySite, ByWarehouse, ByOrganization, ByDepartment, ByType];

        /// <summary>The context names that split the counter: null when no scope is set (each context value counts on its own unless the counter is shared).</summary>
        public static IReadOnlyCollection<string>? KeysOf(string? scope) => scope?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "global" => [],
            "by site" => ["site"],
            "by warehouse" => ["wh"],
            "by organization" => ["org"],
            "by department" => ["dept"],
            "by type" => ["type"],
            _ => null
        };
    }

    [GeneratedRegex(@"\{([A-Za-z]+|#+)(?::([A-Za-z0-9_]+))?\}")]
    private static partial Regex Token();

    [GeneratedRegex(@"^[A-Za-z0-9\-_/.#]*$")]
    private static partial Regex Literal();

    [GeneratedRegex(@"[^A-Z0-9]")]
    private static partial Regex NotCode();

    /// <summary>Problems with a pattern (empty when it is fine).</summary>
    public static List<string> Check(string? pattern, string? prefix, IReadOnlyDictionary<string, string>? contextDefaults)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 120)
        {
            errors.Add("A pattern is required (at most 120 characters).");
            return errors;
        }

        var sequences = 0;
        foreach (Match match in Token().Matches(pattern))
        {
            var name = match.Groups[1].Value.ToUpperInvariant();
            var argument = match.Groups[2].Success ? match.Groups[2].Value : null;
            if (name.StartsWith('#'))
            {
                sequences++;
                if (name.Length > 18) errors.Add("{####} pads to 1 to 18 digits.");
                if (argument is not null) errors.Add("{####} takes no argument.");
                continue;
            }

            if (ContextTokens.ContainsKey(name))
            {
                if (argument is not null) errors.Add($"{{{name}}} takes no argument.");
                continue;
            }

            switch (name)
            {
                case "SEQ":
                    sequences++;
                    if (argument is not null && (!int.TryParse(argument, out var digits) || digits is < 1 or > 18)) errors.Add("{SEQ:n} pads to 1 to 18 digits.");
                    break;
                case "PREFIX":
                    if (string.IsNullOrWhiteSpace(prefix)) errors.Add("The pattern uses {PREFIX}; give a prefix.");
                    break;
                case "YYYY" or "YY" or "MM" or "DD" or "Q" or "YYYYMM" or "YYYYMMDD":
                    if (argument is not null) errors.Add($"{{{name}}} takes no argument.");
                    break;
                case "CTX":
                    if (argument is null) errors.Add("{CTX:name} needs a name, e.g. {CTX:site}.");
                    else if (contextDefaults?.Keys.Any(k => k.Equals(argument, StringComparison.OrdinalIgnoreCase)) != true)
                        errors.Add($"Give a default value for {{CTX:{argument}}} (used when a module doesn't pass one).");
                    break;
                default:
                    errors.Add($"{match.Value} isn't a known token (use {string.Join(" ", Tokens)}).");
                    break;
            }
        }

        if (sequences != 1) errors.Add("The pattern has the sequence ({####} or {SEQ}) exactly once.");
        if (!Literal().IsMatch(Token().Replace(pattern, ""))) errors.Add("Text outside tokens may only be letters, digits and - _ / . #");
        if (prefix is not null && !Literal().IsMatch(prefix)) errors.Add("The prefix may only be letters, digits and - _ / . #");
        return errors;
    }

    /// <summary>The CTX names the pattern uses, lower case, in order.</summary>
    public static IReadOnlyList<string> ContextNames(string pattern) =>
        Token().Matches(pattern)
            .Select(m => m.Groups[1].Value.Equals("CTX", StringComparison.OrdinalIgnoreCase) && m.Groups[2].Success ? m.Groups[2].Value.ToLowerInvariant()
                : ContextTokens.TryGetValue(m.Groups[1].Value, out var name) ? name : null)
            .OfType<string>().Distinct().ToList();

    /// <summary>The date and sequence tokens of a pattern, upper case ("YYYY", "MM", "####" …).</summary>
    public static IReadOnlySet<string> TokenNames(string pattern) =>
        Token().Matches(pattern).Select(m => m.Groups[1].Value.ToUpperInvariant()).ToHashSet();

    /// <summary>The digits the pattern pads the sequence to ({SEQ:n} or {####}); null when it doesn't pad.</summary>
    public static int? SequenceDigits(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        foreach (Match match in Token().Matches(pattern))
        {
            var name = match.Groups[1].Value;
            if (name.StartsWith('#')) return name.Length;
            if (name.Equals("SEQ", StringComparison.OrdinalIgnoreCase))
                return match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out var digits) ? digits : null;
        }

        return null;
    }

    /// <summary>The value of each CTX name for this call: the caller's, else the format's default, as a code (A–Z, 0–9, at most 20).</summary>
    public static IReadOnlyDictionary<string, string> ContextValues(
        string pattern, IReadOnlyDictionary<string, string>? context, IReadOnlyDictionary<string, string>? defaults)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ContextNames(pattern))
        {
            var raw = Find(context, name) ?? Synonym(context, name) ?? Find(defaults, name) ?? "X";
            var code = NotCode().Replace(raw.Trim().ToUpperInvariant(), "");
            values[name] = code.Length == 0 ? "X" : code.Length > 20 ? code[..20] : code;
        }

        return values;
    }

    /// <summary>The period a counter restarts in: null (never), "2026", "202612" or "20261211".</summary>
    public static string? Period(string? resetFrequency, DateTime local) => resetFrequency?.Trim().ToLowerInvariant() switch
    {
        "yearly" => local.ToString("yyyy", CultureInfo.InvariantCulture),
        "monthly" => local.ToString("yyyyMM", CultureInfo.InvariantCulture),
        "daily" => local.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        _ => null
    };

    /// <param name="padding">The format's padding length: when given, the sequence is padded to it whatever the token says.</param>
    public static string Render(string pattern, string? prefix, long value, DateTime local, IReadOnlyDictionary<string, string> context, int? padding = null)
    {
        var text = Token().Replace(pattern, match =>
        {
            var argument = match.Groups[2].Success ? match.Groups[2].Value : null;
            var name = match.Groups[1].Value.ToUpperInvariant();
            if (name.StartsWith('#'))
            {
                return value.ToString(CultureInfo.InvariantCulture).PadLeft(padding ?? name.Length, '0');
            }

            if (ContextTokens.TryGetValue(name, out var contextName))
            {
                return context.TryGetValue(contextName, out var code) ? code : "X";
            }

            return name switch
            {
                "SEQ" => padding is { } length ? value.ToString(CultureInfo.InvariantCulture).PadLeft(length, '0')
                    : argument is not null && int.TryParse(argument, out var digits) ? value.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0')
                    : value.ToString(CultureInfo.InvariantCulture),
                "PREFIX" => prefix?.Trim() ?? "",
                "YYYY" => local.ToString("yyyy", CultureInfo.InvariantCulture),
                "YY" => local.ToString("yy", CultureInfo.InvariantCulture),
                "MM" => local.ToString("MM", CultureInfo.InvariantCulture),
                "DD" => local.ToString("dd", CultureInfo.InvariantCulture),
                "YYYYMM" => local.ToString("yyyyMM", CultureInfo.InvariantCulture),
                "YYYYMMDD" => local.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                "Q" => ((local.Month - 1) / 3 + 1).ToString(CultureInfo.InvariantCulture),
                "CTX" => argument is not null && context.TryGetValue(argument, out var v) ? v : "X",
                _ => match.Value
            };
        });
        return text;
    }

    /// <summary>
    /// The counter a number is drawn from: per format, per reset period and per context values — all of them unless the
    /// counter is shared, or only those of the sequence scope when one is set (<see cref="Scopes.KeysOf"/>; Global: none).
    /// </summary>
    public static string CounterName(
        string formatId, string? period, IReadOnlyDictionary<string, string> context, bool sharedCounter, IReadOnlyCollection<string>? scopeKeys = null)
    {
        var name = new StringBuilder("numbering-format:").Append(formatId);
        if (period is not null) name.Append(':').Append(period);
        var split = scopeKeys is not null
            ? context.Where(c => scopeKeys.Contains(c.Key, StringComparer.OrdinalIgnoreCase)).ToList()
            : sharedCounter ? [] : context.ToList();
        if (split.Count > 0) name.Append(':').Append(string.Join("|", split.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
        return name.ToString();
    }

    public static DateTime Local(DateTime utc, string? timeZone) =>
        !string.IsNullOrWhiteSpace(timeZone) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone.Trim(), out var zone)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
            : utc;

    private static string? Synonym(IReadOnlyDictionary<string, string>? values, string name) =>
        ContextSynonyms.TryGetValue(name, out var others) ? others.Select(other => Find(values, other)).FirstOrDefault(v => v is not null) : null;

    private static string? Find(IReadOnlyDictionary<string, string>? values, string name) =>
        values?.FirstOrDefault(v => v.Key.Equals(name, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(v.Value)).Value;
}
