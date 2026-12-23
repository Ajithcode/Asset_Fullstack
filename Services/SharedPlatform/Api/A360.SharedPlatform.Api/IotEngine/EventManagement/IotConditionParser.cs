using System.Globalization;
using System.Text.RegularExpressions;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

/// <param name="Error">Why it can't be used; the other fields are empty then.</param>
/// <param name="Warning">It can be used, but probably won't do much (no device reports the metric yet).</param>
public sealed record IotCondition(
    string Kind, string? MetricKey, string? Operator, double? Value, double? Value2, string? TextValue, int Readings, string? Unit, string? Error = null, string? Warning = null);

/// <summary>
/// A rule's condition as people write it: "Temperature &gt; 40 °C", "Battery &lt; 20%", "Humidity between 30 and 60",
/// "zone = Outside", "Vibration &gt;= 7 mm/s for 3 readings", "Device offline". Pure: no database.
/// </summary>
public static class IotConditionParser
{
    public const string Help = "Write a metric, a comparison and a value, e.g. Temperature > 40 °C, Battery < 20% for 3 readings, zone = Outside, or Device offline";

    private const string Number = @"-?\d+(?:[.,]\d+)?";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Offline = new(@"^(the\s+)?(device\s+)?(is\s+|goes\s+)?(offline|no\s+(data|signal|heartbeat)|missed\s+heartbeats?)$", Options);
    private static readonly Regex Run = new(@"\s+for\s+(\d{1,4})\s+readings?(\s+in\s+a\s+row)?$", Options);
    private static readonly Regex Range = new($@"^(?<m>.+?)\s+(?<op>between|outside)\s+(?<a>{Number})\s*(?<u1>(?!and\b|to\b)[^\d\s–-][^\d]*?)?\s*(?:\s+and\s+|\s+to\s+|\s*[–-]\s*)(?<b>{Number})\s*(?<u2>\D.*)?$", Options);
    private static readonly Regex Compare = new(@"^(?<m>[^<>=≤≥≠!]+?)\s*(?<op>>=|<=|==|!=|<>|≥|≤|≠|>|<|=)\s*(?<v>.+)$", Options);
    private static readonly Regex Measured = new($@"^(?<n>{Number})\s*(?<u>[^\d\s].{{0,19}})?$", Options);

    public static IotCondition Parse(string? text, IReadOnlyList<IotKnownMetric> metrics)
    {
        static IotCondition Bad(string error) => new(IotRuleKinds.Threshold, null, null, null, null, null, 1, null, error);
        var condition = Regex.Replace(text?.Trim() ?? "", @"\s+", " ");
        if (condition.Length == 0) return Bad("Condition is required");
        if (condition.Length > 300) return Bad("Condition is at most 300 characters");
        if (Offline.IsMatch(condition)) return new IotCondition(IotRuleKinds.Offline, null, null, null, null, null, 1, null);

        var readings = 1;
        if (Run.Match(condition) is { Success: true } run)
        {
            readings = int.Parse(run.Groups[1].Value, CultureInfo.InvariantCulture);
            if (readings is < 1 or > 1000) return Bad("1 to 1000 readings in a row");
            condition = condition[..run.Index];
        }
        else if (Regex.IsMatch(condition, @"\sfor\s+\d", Options))
        {
            return Bad("How long it holds is counted in readings, e.g. for 3 readings");
        }

        if (Range.Match(condition) is { Success: true } range)
        {
            var low = Parsed(range.Groups["a"].Value);
            var high = Parsed(range.Groups["b"].Value);
            if (high < low) return Bad("Give the lower value first");
            var unit = IotText.Clean(range.Groups["u2"].Value) ?? IotText.Clean(range.Groups["u1"].Value);
            return With(range.Groups["m"].Value, unit, metrics, (key, u, warning) => new IotCondition(IotRuleKinds.Threshold, key,
                range.Groups["op"].Value.Equals("between", StringComparison.OrdinalIgnoreCase) ? IotRuleOperators.Between : IotRuleOperators.Outside, low, high, null, readings, u, null, warning));
        }

        if (Compare.Match(condition) is not { Success: true } compare) return Bad(Help);
        var op = compare.Groups["op"].Value switch
        {
            ">" => IotRuleOperators.GreaterThan, ">=" or "≥" => IotRuleOperators.GreaterOrEqual, "<" => IotRuleOperators.LessThan, "<=" or "≤" => IotRuleOperators.LessOrEqual,
            "!=" or "<>" or "≠" => IotRuleOperators.NotEquals, _ => IotRuleOperators.Equals
        };
        var value = compare.Groups["v"].Value.Trim();
        var quoted = value.Length >= 2 && value[0] is '"' or '\'' or '“';
        if (!quoted && Measured.Match(value) is { Success: true } number)
        {
            return With(compare.Groups["m"].Value, IotText.Clean(number.Groups["u"].Value), metrics, (key, unit, warning) =>
                new IotCondition(IotRuleKinds.Threshold, key, op, Parsed(number.Groups["n"].Value), null, null, readings, unit, null, warning));
        }

        if (op is not (IotRuleOperators.Equals or IotRuleOperators.NotEquals)) return Bad($"\"{value}\" isn't a number");
        value = value.Trim('"', '\'', '“', '”', ' ');
        if (value.Length is 0 or > 200) return Bad("Give the text to compare with (at most 200 characters)");
        return With(compare.Groups["m"].Value, null, metrics, (key, _, warning) => new IotCondition(IotRuleKinds.Threshold, key, op, null, null, value, readings, null, null, warning));

        static double Parsed(string s) => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);

        IotCondition With(string name, string? unit, IReadOnlyList<IotKnownMetric> known, Func<string, string?, string?, IotCondition> build)
        {
            var wanted = Plain(name);
            var metric = known.FirstOrDefault(m => Plain(m.Key) == wanted || Plain(m.Name) == wanted);
            if (metric is null && wanted.Length >= 3)
            {
                // "Temp" for temperature, when only one fits.
                var close = known.Where(m => Plain(m.Key).StartsWith(wanted, StringComparison.Ordinal) || Plain(m.Name).StartsWith(wanted, StringComparison.Ordinal)).ToList();
                if (close.Count == 1) metric = close[0];
                else if (close.Count > 1) return Bad($"\"{name.Trim()}\" could be {string.Join(", ", close.Take(4).Select(m => m.Name))}: write which one");
            }

            var key = metric?.Key ?? IotDataMapper.MetricKey(name);
            if (key is null) return Bad(Help);
            if (metric?.Unit is { } measured && unit is not null && Plain(measured) != Plain(unit)) return Bad($"{metric.Name} is measured in {measured}, not {unit}");
            return build(key, metric?.Unit ?? unit, metric is null ? $"No device reports \"{name.Trim()}\" yet" : null);
        }
    }

    private static string Plain(string text) => Regex.Replace(text.ToLowerInvariant().Replace("%", "percent"), "[^a-z0-9]", "");
}
