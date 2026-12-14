using System.Globalization;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

/// <summary>Whether a rule watches a device and whether a value breaks its threshold. Pure: no database.</summary>
public static class IotRuleEvaluator
{
    /// <summary>Each non-empty scope list must contain the device (device types ignore case).</summary>
    public static bool AppliesTo(IotEventRule rule, IotDevice device) =>
        (rule.ClientId is null || rule.ClientId == device.ClientId)
        && (rule.DeviceIds.Count == 0 || rule.DeviceIds.Contains(device.Id))
        && (rule.ConnectionIds.Count == 0 || rule.ConnectionIds.Contains(device.ConnectionId))
        && (rule.DeviceTypes.Count == 0 || rule.DeviceTypes.Contains(device.DeviceType, StringComparer.OrdinalIgnoreCase));

    /// <summary>True / false when the value breaks / keeps the threshold; null when it can't be compared (not good, wrong type).</summary>
    public static bool? Breaks(IotEventRule rule, IotReadingValue value)
    {
        if (value.Quality != IotQualities.Good)
        {
            return null;
        }

        if (rule.TextValue is { } expected && rule.Operator is IotRuleOperators.Equals or IotRuleOperators.NotEquals)
        {
            var actual = value.Text ?? IotText.Format(value.Number, value.Flag, null);
            var same = string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
            return rule.Operator == IotRuleOperators.Equals ? same : !same;
        }

        double? number = value.Number ?? (value.Flag is { } flag ? (flag ? 1 : 0) : null);
        if (number is null && value.Text is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            number = parsed;
        }

        if (number is not { } n || rule.Value is not { } low)
        {
            return null;
        }

        var high = rule.Value2 ?? low;
        return rule.Operator switch
        {
            IotRuleOperators.GreaterThan => n > low,
            IotRuleOperators.GreaterOrEqual => n >= low,
            IotRuleOperators.LessThan => n < low,
            IotRuleOperators.LessOrEqual => n <= low,
            IotRuleOperators.Equals => n.Equals(low),
            IotRuleOperators.NotEquals => !n.Equals(low),
            IotRuleOperators.Between => n >= low && n <= high,
            IotRuleOperators.Outside => n < low || n > high,
            _ => null
        };
    }

    /// <summary>The condition in words, e.g. "temperature > 80 °C" or "device offline (no data for 15 min)".</summary>
    public static string Describe(IotEventRule rule, string? unit, int? offlineMinutes = null)
    {
        if (rule.Kind == IotRuleKinds.Offline)
        {
            return offlineMinutes is { } minutes ? $"device offline (no data for {minutes} min)" : "device offline";
        }

        string V(double? v) => IotText.WithUnit(IotText.Format(v, null, null), unit);
        var metric = rule.MetricKey ?? "value";
        if (rule.TextValue is { } text && rule.Operator is IotRuleOperators.Equals or IotRuleOperators.NotEquals)
        {
            return $"{metric} {(rule.Operator == IotRuleOperators.Equals ? "=" : "≠")} \"{text}\"";
        }

        return rule.Operator switch
        {
            IotRuleOperators.GreaterThan => $"{metric} > {V(rule.Value)}",
            IotRuleOperators.GreaterOrEqual => $"{metric} ≥ {V(rule.Value)}",
            IotRuleOperators.LessThan => $"{metric} < {V(rule.Value)}",
            IotRuleOperators.LessOrEqual => $"{metric} ≤ {V(rule.Value)}",
            IotRuleOperators.Equals => $"{metric} = {V(rule.Value)}",
            IotRuleOperators.NotEquals => $"{metric} ≠ {V(rule.Value)}",
            IotRuleOperators.Between => $"{metric} between {V(rule.Value)} and {V(rule.Value2)}",
            IotRuleOperators.Outside => $"{metric} outside {V(rule.Value)} – {V(rule.Value2)}",
            _ => metric
        } + (rule.ConsecutiveReadings > 1 ? $" for {rule.ConsecutiveReadings} readings in a row" : "");
    }
}
