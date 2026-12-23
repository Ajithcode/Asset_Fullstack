using System.Globalization;
using System.Text.Json;

namespace A360.SharedPlatform.Api.IotEngine.DataProcessing;

/// <summary>
/// Data Processing, step by step for one value: parse the JSON, check it against the device's metric (type), calibrate
/// numbers (× scale + offset, rounded), then check the valid range. Every value is kept with a quality; only Good values
/// feed latest values and events. Pure: no database.
/// </summary>
public static class IotValueProcessor
{
    private const int MaxText = 500;

    private static readonly string[] TrueWords = ["true", "on", "yes", "1", "open", "high"];
    private static readonly string[] FalseWords = ["false", "off", "no", "0", "closed", "low"];

    /// <summary>The processed value, or null for a JSON null (nothing measured).</summary>
    /// <param name="calibrate">Apply the metric's scale, offset and decimals.</param>
    /// <param name="checkRange">Mark numbers outside the metric's valid range.</param>
    public static IotReadingValue? Process(string key, JsonElement raw, IotDevice device, bool calibrate = true, bool checkRange = true)
    {
        if (raw.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (!IotText.IsMetricKey(key))
        {
            return Invalid(key.Length > 64 ? key[..64] : key, raw, "Metric keys are letters, digits, '_' or '-' (at most 64).");
        }

        var metric = device.Metrics.FirstOrDefault(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (metric is null)
        {
            return device.Metrics.Count > 0 && !device.AcceptUndeclaredMetrics
                ? Invalid(key, raw, "Not a metric of this device.")
                : AsSent(key, raw);
        }

        return metric.DataType switch
        {
            IotDataTypes.Boolean => AsBoolean(metric, raw),
            IotDataTypes.Text => new IotReadingValue { Key = metric.Key, Text = Cut(TextOf(raw)), Unit = metric.Unit },
            _ => AsNumber(metric, raw, calibrate, checkRange)
        };
    }

    /// <summary>A number calibrated and range-checked.</summary>
    public static IotReadingValue AsNumber(IotMetric metric, JsonElement raw, bool calibrate = true, bool checkRange = true)
    {
        double? number = raw.ValueKind switch
        {
            JsonValueKind.Number => raw.GetDouble(),
            JsonValueKind.String when double.TryParse(raw.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
        if (number is not { } original || !double.IsFinite(original))
        {
            return Invalid(metric.Key, raw, $"{metric.Name} should be a number.", metric.Unit);
        }

        var value = calibrate ? original * metric.Scale + metric.Offset : original;
        if (calibrate && metric.Decimals is { } decimals)
        {
            value = Math.Round(value, Math.Clamp(decimals, 0, 10), MidpointRounding.AwayFromZero);
        }

        var result = new IotReadingValue
        {
            Key = metric.Key, Number = value, Unit = metric.Unit,
            Raw = value.Equals(original) && raw.ValueKind == JsonValueKind.Number ? null : RawOf(raw)
        };
        if (checkRange && ((metric.MinValid is { } min && value < min) || (metric.MaxValid is { } max && value > max)))
        {
            result.Quality = IotQualities.OutOfRange;
            result.Note = $"Outside the valid range {IotText.Format(metric.MinValid, null, null)}…{IotText.Format(metric.MaxValid, null, null)}"
                          + (metric.Unit is null ? "" : $" {metric.Unit}") + ".";
        }

        return result;
    }

    private static IotReadingValue AsBoolean(IotMetric metric, JsonElement raw)
    {
        bool? flag = raw.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when raw.TryGetDouble(out var n) && n is 0d or 1d => n == 1d,
            JsonValueKind.String when raw.GetString()?.Trim().ToLowerInvariant() is { } word =>
                TrueWords.Contains(word) ? true : FalseWords.Contains(word) ? false : null,
            _ => null
        };
        return flag is { } f
            ? new IotReadingValue { Key = metric.Key, Flag = f, Unit = metric.Unit, Raw = raw.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : RawOf(raw) }
            : Invalid(metric.Key, raw, $"{metric.Name} should be true or false.", metric.Unit);
    }

    /// <summary>An undeclared metric: kept with the type it was sent in.</summary>
    private static IotReadingValue AsSent(string key, JsonElement raw) => raw.ValueKind switch
    {
        JsonValueKind.Number => new IotReadingValue { Key = key, Number = raw.GetDouble() },
        JsonValueKind.True or JsonValueKind.False => new IotReadingValue { Key = key, Flag = raw.GetBoolean() },
        JsonValueKind.String => new IotReadingValue { Key = key, Text = Cut(raw.GetString() ?? "") },
        _ => Invalid(key, raw, "Objects and lists aren't values; send each measurement as its own key.")
    };

    private static IotReadingValue Invalid(string key, JsonElement raw, string note, string? unit = null) =>
        new() { Key = key, Raw = RawOf(raw), Unit = unit, Quality = IotQualities.Invalid, Note = note };

    private static string TextOf(JsonElement raw) => raw.ValueKind == JsonValueKind.String ? raw.GetString() ?? "" : raw.GetRawText();

    private static string RawOf(JsonElement raw) => Cut(TextOf(raw), 200);

    private static string Cut(string text, int max = MaxText) => text.Length > max ? text[..max] : text;
}
