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
/// Anything else is literal text: letters, digits and - _ / . #
/// </summary>
public static partial class NumberFormatTemplate
{
    public const int MaxLength = 60;

    public static readonly string[] Tokens = ["{SEQ}", "{SEQ:n}", "{PREFIX}", "{YYYY}", "{YY}", "{MM}", "{DD}", "{Q}", "{CTX:name}"];

    [GeneratedRegex(@"\{([A-Za-z]+)(?::([A-Za-z0-9_]+))?\}")]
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
            switch (name)
            {
                case "SEQ":
                    sequences++;
                    if (argument is not null && (!int.TryParse(argument, out var digits) || digits is < 1 or > 18)) errors.Add("{SEQ:n} pads to 1 to 18 digits.");
                    break;
                case "PREFIX":
                    if (string.IsNullOrWhiteSpace(prefix)) errors.Add("The pattern uses {PREFIX}; give a prefix.");
                    break;
                case "YYYY" or "YY" or "MM" or "DD" or "Q":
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

        if (sequences != 1) errors.Add("The pattern has {SEQ} exactly once.");
        if (!Literal().IsMatch(Token().Replace(pattern, ""))) errors.Add("Text outside tokens may only be letters, digits and - _ / . #");
        if (prefix is not null && !Literal().IsMatch(prefix)) errors.Add("The prefix may only be letters, digits and - _ / . #");
        return errors;
    }

    /// <summary>The CTX names the pattern uses, lower case, in order.</summary>
    public static IReadOnlyList<string> ContextNames(string pattern) =>
        Token().Matches(pattern).Where(m => m.Groups[1].Value.Equals("CTX", StringComparison.OrdinalIgnoreCase) && m.Groups[2].Success)
            .Select(m => m.Groups[2].Value.ToLowerInvariant()).Distinct().ToList();

    /// <summary>The value of each CTX name for this call: the caller's, else the format's default, as a code (A–Z, 0–9, at most 20).</summary>
    public static IReadOnlyDictionary<string, string> ContextValues(
        string pattern, IReadOnlyDictionary<string, string>? context, IReadOnlyDictionary<string, string>? defaults)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ContextNames(pattern))
        {
            var raw = Find(context, name) ?? Find(defaults, name) ?? "X";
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

    public static string Render(string pattern, string? prefix, long value, DateTime local, IReadOnlyDictionary<string, string> context)
    {
        var text = Token().Replace(pattern, match =>
        {
            var argument = match.Groups[2].Success ? match.Groups[2].Value : null;
            return match.Groups[1].Value.ToUpperInvariant() switch
            {
                "SEQ" => argument is not null && int.TryParse(argument, out var digits) ? value.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0')
                    : value.ToString(CultureInfo.InvariantCulture),
                "PREFIX" => prefix?.Trim() ?? "",
                "YYYY" => local.ToString("yyyy", CultureInfo.InvariantCulture),
                "YY" => local.ToString("yy", CultureInfo.InvariantCulture),
                "MM" => local.ToString("MM", CultureInfo.InvariantCulture),
                "DD" => local.ToString("dd", CultureInfo.InvariantCulture),
                "Q" => ((local.Month - 1) / 3 + 1).ToString(CultureInfo.InvariantCulture),
                "CTX" => argument is not null && context.TryGetValue(argument, out var v) ? v : "X",
                _ => match.Value
            };
        });
        return text;
    }

    /// <summary>The counter a number is drawn from: per format, per reset period and (unless shared) per context values.</summary>
    public static string CounterName(string formatId, string? period, IReadOnlyDictionary<string, string> context, bool sharedCounter)
    {
        var name = new StringBuilder("numbering-format:").Append(formatId);
        if (period is not null) name.Append(':').Append(period);
        if (!sharedCounter && context.Count > 0) name.Append(':').Append(string.Join("|", context.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
        return name.ToString();
    }

    public static DateTime Local(DateTime utc, string? timeZone) =>
        !string.IsNullOrWhiteSpace(timeZone) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone.Trim(), out var zone)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
            : utc;

    private static string? Find(IReadOnlyDictionary<string, string>? values, string name) =>
        values?.FirstOrDefault(v => v.Key.Equals(name, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(v.Value)).Value;
}
