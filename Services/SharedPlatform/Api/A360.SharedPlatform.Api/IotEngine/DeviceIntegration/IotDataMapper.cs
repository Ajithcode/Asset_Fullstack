using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace A360.SharedPlatform.Api.IotEngine.DeviceIntegration;

/// <summary>What a platform field means to the pipeline.</summary>
public enum IotTargetRole { DeviceKey, SerialNumber, Timestamp, MessageId, Metric }

/// <param name="MetricKey">For a metric: the key its values are kept under (temperature, battery, employee_id).</param>
/// <param name="PeopleLookup">People360.Employee ID: a Lookup without a table checks the employee master.</param>
public sealed record IotPlatformTarget(string Field, IotTargetRole Role, string? MetricKey = null, string? Name = null, string? Unit = null, bool PeopleLookup = false);

/// <summary>A suggestion in the Platform Field list.</summary>
public sealed record IotPlatformFieldOption(string Field, string Group, string Description);

/// <summary>A payload mapped onto the pipeline's message, with what didn't fit.</summary>
public sealed record IotMappedMessage(IotIngestMessage Message, IReadOnlyList<string> Warnings);

/// <summary>
/// Data Mapping, without a database: platform fields (Group.Name (unit)), payload paths (a.b[0].c), the transforms, and
/// turning one device payload into the pipeline's message (device key, timestamp, message id, metric values).
/// </summary>
public static partial class IotDataMapper
{
    public const int MaxMappings = 100;
    public const double DefaultMinMillivolts = 3000;
    public const double DefaultMaxMillivolts = 4200;

    public static readonly IReadOnlyList<IotPlatformFieldOption> Fields =
    [
        new("Device.Device ID", "Device", "Identifies the device (its device ID / serial); one of Device.Device ID or Asset.Serial Number is required"),
        new("Asset.Serial Number", "Asset", "Identifies the device by the serial it was onboarded with"),
        new("Telemetry.Timestamp", "Telemetry", "When the device measured (ISO 8601 or Unix time); none: when it arrived"),
        new("Telemetry.Message ID", "Telemetry", "The device's message id: a message sent twice is kept once"),
        new("Telemetry.Temperature (°C)", "Telemetry", "Temperature"),
        new("Telemetry.Humidity (%)", "Telemetry", "Relative humidity"),
        new("Telemetry.Pressure (kPa)", "Telemetry", "Pressure"),
        new("Telemetry.Vibration (mm/s)", "Telemetry", "Vibration velocity"),
        new("Telemetry.Power (kW)", "Telemetry", "Power"),
        new("Telemetry.Energy (kWh)", "Telemetry", "Energy"),
        new("Telemetry.Latitude", "Telemetry", "GPS latitude"),
        new("Telemetry.Longitude", "Telemetry", "GPS longitude"),
        new("Telemetry.Speed (km/h)", "Telemetry", "Speed"),
        new("Telemetry.Door Open", "Telemetry", "Door / contact state (use the Boolean transform)"),
        new("Device.Battery (%)", "Device", "Battery level (mV → % converts millivolts)"),
        new("Device.Signal (dBm)", "Device", "Radio signal strength"),
        new("Device.Firmware Version", "Device", "Firmware the device reports"),
        new("People360.Employee ID", "People360", "The person at the device (badge / wearable); Lookup checks the employee master")
    ];

    public static readonly IReadOnlyDictionary<string, string> TransformHelp = new Dictionary<string, string>
    {
        [IotTransforms.None] = "Kept as sent",
        [IotTransforms.MillivoltsToPercent] = "Battery millivolts to 0–100 % between MinMillivolts (default 3000) and MaxMillivolts (default 4200)",
        [IotTransforms.Uppercase] = "Text in capitals",
        [IotTransforms.Lowercase] = "Text in lower case",
        [IotTransforms.Trim] = "Text without surrounding spaces",
        [IotTransforms.EpochToIso] = "Unix time (seconds or milliseconds) to an ISO 8601 date",
        [IotTransforms.Lookup] = "Replaced from Table (value sent → value kept), else Default; People360.Employee ID without a table is checked in the employee master",
        [IotTransforms.Scale] = "Number × Factor + Offset",
        [IotTransforms.FahrenheitToCelsius] = "°F to °C",
        [IotTransforms.Boolean] = "true / false from on, off, yes, no, 1, 0, open, closed …",
        [IotTransforms.Round] = "Rounded to Decimals places (default 2)"
    };

    private static readonly string[] TrueWords = ["true", "on", "yes", "1", "open", "high", "y"];
    private static readonly string[] FalseWords = ["false", "off", "no", "0", "closed", "low", "n"];

    [GeneratedRegex(@"^(?<name>.+?)\s*(?:\((?<unit>[^()]{1,20})\))?$")]
    private static partial Regex NameAndUnit();

    [GeneratedRegex(@"^[A-Za-z0-9_\-$@:]+(\[\d{1,4}\])*$")]
    private static partial Regex PathSegment();

    // ── Platform fields ─────────────────────────────────────────────────────

    /// <summary>What a platform field means, or why it can't be used.</summary>
    public static IotPlatformTarget? Target(string? field, out string? error)
    {
        error = null;
        var text = field?.Trim() ?? "";
        var dot = text.IndexOf('.');
        if (dot <= 0 || dot == text.Length - 1 || text.Length > 120)
        {
            error = "Platform field is Group.Name, e.g. Telemetry.Temperature (°C)";
            return null;
        }

        var group = text[..dot].Trim();
        var match = NameAndUnit().Match(text[(dot + 1)..].Trim());
        var name = match.Groups["name"].Value.Trim();
        var unit = match.Groups["unit"].Success ? match.Groups["unit"].Value.Trim() : null;
        bool Named(params string[] names) => names.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        var canonicalGroup = new[] { "Telemetry", "Device", "Asset", "People360" }.FirstOrDefault(g => g.Equals(group, StringComparison.OrdinalIgnoreCase));
        if (canonicalGroup is null)
        {
            error = $"\"{group}\": platform fields are in Telemetry, Device, Asset or People360";
            return null;
        }

        var canonical = unit is null ? $"{canonicalGroup}.{name}" : $"{canonicalGroup}.{name} ({unit})";
        switch (canonicalGroup)
        {
            case "Device" when Named("Device ID", "ID", "Device Key", "Key"):
                return new IotPlatformTarget("Device.Device ID", IotTargetRole.DeviceKey);
            case "Device" or "Asset" when Named("Serial Number", "Serial", "Serial No"):
                return new IotPlatformTarget($"{canonicalGroup}.Serial Number", IotTargetRole.SerialNumber);
            case "Telemetry" when Named("Timestamp", "Time", "Measured At"):
                return new IotPlatformTarget("Telemetry.Timestamp", IotTargetRole.Timestamp);
            case "Telemetry" when Named("Message ID", "MessageId"):
                return new IotPlatformTarget("Telemetry.Message ID", IotTargetRole.MessageId);
            case "People360" when Named("Employee ID", "Employee", "Person ID"):
                return new IotPlatformTarget("People360.Employee ID", IotTargetRole.Metric, "employee_id", "Employee ID", null, PeopleLookup: true);
            case "People360":
                error = "People360 maps Employee ID";
                return null;
            case "Asset":
                error = "Asset maps Serial Number (the device is matched by it)";
                return null;
        }

        var key = MetricKey(name);
        if (key is null)
        {
            error = $"\"{text}\" needs a name of letters or digits";
            return null;
        }

        return new IotPlatformTarget(canonical, IotTargetRole.Metric, key, name, unit);
    }

    /// <summary>Temperature → temperature, Door Open → door_open (at most 64 characters).</summary>
    public static string? MetricKey(string name)
    {
        var key = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        return key.Length == 0 ? null : key.Length > 64 ? key[..64] : key;
    }

    /// <summary>A transform by its label or a plain alias (mv-to-percent, epoch, upper …); empty when unknown.</summary>
    public static string Transform(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return IotTransforms.None;
        static string Plain(string s) => Regex.Replace(s.ToLowerInvariant().Replace("°", ""), "[^a-z0-9]", "");
        var plain = Plain(value);
        var exact = IotTransforms.All.FirstOrDefault(t => plain.Length > 0 && Plain(t) == plain);
        if (exact is not null) return exact;
        return plain switch
        {
            "asis" or "nochange" => IotTransforms.None,
            "mvtopercent" or "mvpercent" or "millivoltstopercent" or "mvtopct" => IotTransforms.MillivoltsToPercent,
            "upper" => IotTransforms.Uppercase,
            "lower" => IotTransforms.Lowercase,
            "epoch" or "epochtoiso" or "epochtoiso8601" or "unixtoiso" => IotTransforms.EpochToIso,
            "ftoc" or "fahrenheittocelsius" => IotTransforms.FahrenheitToCelsius,
            "bool" => IotTransforms.Boolean,
            "round2dp" => IotTransforms.Round,
            _ => ""
        };
    }

    // ── Validation ──────────────────────────────────────────────────────────

    /// <summary>Checks and tidies a mapping table (ids, labels, defaults); errors by row.</summary>
    public static IotErrors Check(List<IotFieldMapping> mappings)
    {
        var errors = new IotErrors();
        if (mappings.Count > MaxMappings) errors.Add("Mappings", $"At most {MaxMappings} mappings");
        var targets = new List<(int Row, IotPlatformTarget Target)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < mappings.Count; index++)
        {
            var mapping = mappings[index];
            var row = $"Mappings[{index}]";
            if (mapping is null)
            {
                errors.Add(row, "Empty row");
                continue;
            }

            mapping.SourceField = mapping.SourceField?.Trim() ?? "";
            if (!IsPath(mapping.SourceField))
                errors.Add(row, $"Source field \"{mapping.SourceField}\" is a payload path such as payload.temp_c or rx_metadata[0].rssi (at most 200 characters)");
            var target = Target(mapping.PlatformField, out var targetError);
            if (target is null) errors.Add(row, targetError!);
            else
            {
                mapping.PlatformField = target.Field;
                targets.Add((index, target));
            }

            var transform = Transform(mapping.Transform);
            if (transform.Length == 0) errors.Add(row, $"Transform is one of {string.Join(", ", IotTransforms.All)}");
            else mapping.Transform = transform;

            var options = mapping.Options;
            if (options is not null)
            {
                if (options.Decimals is < 0 or > 10) errors.Add(row, "0 to 10 decimals");
                if (options.Table?.Count > 500) errors.Add(row, "A lookup table has at most 500 entries");
                if (options.Default?.Length > 200) errors.Add(row, "The lookup default is at most 200 characters");
            }

            if (transform == IotTransforms.MillivoltsToPercent && (options?.MinMillivolts ?? DefaultMinMillivolts) >= (options?.MaxMillivolts ?? DefaultMaxMillivolts))
                errors.Add(row, "mV → %: the minimum millivolts must be below the maximum");
            if (transform == IotTransforms.Scale && (options?.Factor is not { } factor || factor == 0 || !double.IsFinite(factor) || !double.IsFinite(options.Offset ?? 0)))
                errors.Add(row, "Scale needs a Factor other than 0 (and optionally an Offset)");
            if (target is { Role: IotTargetRole.Timestamp } && transform is not (IotTransforms.None or IotTransforms.EpochToIso or IotTransforms.Trim))
                errors.Add(row, "Telemetry.Timestamp takes None or Epoch → ISO 8601");
            if (target is { Role: IotTargetRole.DeviceKey or IotTargetRole.SerialNumber or IotTargetRole.MessageId }
                && transform is IotTransforms.MillivoltsToPercent or IotTransforms.Scale or IotTransforms.Round or IotTransforms.FahrenheitToCelsius or IotTransforms.Boolean or IotTransforms.EpochToIso)
                errors.Add(row, $"{target.Field} is text: use None, Uppercase, Lowercase, Trim or Lookup");

            mapping.Id = mapping.Id is { Length: > 0 and <= 20 } id && ids.Add(id) ? id : NewId(ids);
        }

        if (mappings.Count > 0 && !targets.Any(t => t.Target.Role is IotTargetRole.DeviceKey or IotTargetRole.SerialNumber))
            errors.Add("Mappings", "Map the field that identifies the device to Device.Device ID or Asset.Serial Number");
        foreach (var duplicate in targets.GroupBy(t => t.Target.Role == IotTargetRole.Metric ? "metric:" + t.Target.MetricKey : t.Target.Role.ToString()).Where(g => g.Count() > 1))
        {
            errors.Add($"Mappings[{duplicate.Last().Row}]", $"{duplicate.First().Target.Field} is mapped more than once");
        }

        return errors;
    }

    private static string NewId(HashSet<string> taken)
    {
        string id;
        do id = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant(); while (!taken.Add(id));
        return id;
    }

    public static bool IsPath(string? path) =>
        path is { Length: > 0 and <= 200 } && path.Split('.').All(segment => PathSegment().IsMatch(segment));

    // ── Mapping a payload ───────────────────────────────────────────────────

    /// <summary>The value at a path (a.b[0].c, a.b.0.c), if present and not null.</summary>
    public static bool TryGet(JsonElement root, string path, out JsonElement value)
    {
        value = root;
        foreach (var segment in path.Split('.'))
        {
            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];
            if (name.Length > 0)
            {
                if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var child)) value = child;
                else if (value.ValueKind == JsonValueKind.Array && int.TryParse(name, out var position) && position < value.GetArrayLength()) value = value[position];
                else return false;
            }

            foreach (Match index in Regex.Matches(bracket < 0 ? "" : segment[bracket..], @"\[(\d+)\]"))
            {
                var at = int.Parse(index.Groups[1].Value, CultureInfo.InvariantCulture);
                if (value.ValueKind != JsonValueKind.Array || at >= value.GetArrayLength()) return false;
                value = value[at];
            }
        }

        return value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);
    }

    /// <summary>The value as text (numbers invariant), or null for objects and arrays.</summary>
    public static string? TextOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null
    };

    private static double? NumberOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetDouble(out var n) && double.IsFinite(n) => n,
        JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) => n,
        _ => null
    };

    private static JsonElement Element(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>Applies a row's transform to a value; null with the reason when it can't.</summary>
    /// <param name="lookup">Resolves a People360 lookup without a table (value sent → employee id, or null).</param>
    public static JsonElement? Apply(IotFieldMapping mapping, IotPlatformTarget target, JsonElement value, Func<string, string?>? lookup, out string? warning)
    {
        warning = null;
        var options = mapping.Options;
        double Round(double n, int fallback) => Math.Round(n, options?.Decimals ?? fallback, MidpointRounding.AwayFromZero);
        switch (mapping.Transform)
        {
            case IotTransforms.Uppercase or IotTransforms.Lowercase or IotTransforms.Trim:
                if (TextOf(value) is not { } text) break;
                return Element(mapping.Transform == IotTransforms.Uppercase ? text.Trim().ToUpperInvariant()
                    : mapping.Transform == IotTransforms.Lowercase ? text.Trim().ToLowerInvariant() : text.Trim());
            case IotTransforms.MillivoltsToPercent:
                if (NumberOf(value) is not { } mv) break;
                var min = options?.MinMillivolts ?? DefaultMinMillivolts;
                var max = options?.MaxMillivolts ?? DefaultMaxMillivolts;
                return Element(Round(Math.Clamp((mv - min) / (max - min) * 100, 0, 100), 1));
            case IotTransforms.Scale:
                if (NumberOf(value) is not { } raw) break;
                return Element(Round(raw * (options?.Factor ?? 1) + (options?.Offset ?? 0), 6));
            case IotTransforms.Round:
                if (NumberOf(value) is not { } exact) break;
                return Element(Round(exact, options?.Decimals ?? 2));
            case IotTransforms.FahrenheitToCelsius:
                if (NumberOf(value) is not { } f) break;
                return Element(Round((f - 32) * 5 / 9, 2));
            case IotTransforms.EpochToIso:
                if (NumberOf(value) is not { } unix || unix <= 0)
                {
                    // Already a date: keep it if it reads as one.
                    if (value.ValueKind == JsonValueKind.String
                        && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                        return Element(date.UtcDateTime.ToString("o", CultureInfo.InvariantCulture));
                    break;
                }

                var ms = unix > 100_000_000_000 ? unix : unix * 1000;
                if (ms > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) break;
                return Element(DateTimeOffset.FromUnixTimeMilliseconds((long)ms).UtcDateTime.ToString("o", CultureInfo.InvariantCulture));
            case IotTransforms.Boolean:
                var word = TextOf(value)?.Trim().ToLowerInvariant();
                if (word is not null && TrueWords.Contains(word)) return Element(true);
                if (word is not null && FalseWords.Contains(word)) return Element(false);
                break;
            case IotTransforms.Lookup:
                if (TextOf(value)?.Trim() is not { Length: > 0 } sent) break;
                var hasTable = options?.Table is { Count: > 0 };
                if (hasTable)
                {
                    var hit = options!.Table!.FirstOrDefault(e => e.Key.Trim().Equals(sent, StringComparison.OrdinalIgnoreCase));
                    if (hit.Key is not null) return Element(hit.Value);
                }
                else if (target.PeopleLookup && lookup?.Invoke(sent) is { } employee)
                {
                    return Element(employee);
                }

                if (options?.Default is { } fallback) return Element(fallback);
                warning = $"{mapping.SourceField}: \"{sent}\" isn't in the {(target.PeopleLookup && !hasTable ? "employee master" : "lookup table")}; dropped";
                return null;
            default:
                return value.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? Element(value.GetRawText()) : value.Clone();
        }

        warning = $"{mapping.SourceField}: {Describe(value)} can't take {mapping.Transform}; dropped";
        return null;
    }

    private static string Describe(JsonElement value)
    {
        var raw = value.GetRawText();
        return raw.Length > 40 ? raw[..40] + "…" : raw;
    }

    /// <summary>Source values of People360 lookups that need the employee master (no table), to resolve in one query.</summary>
    public static IEnumerable<string> PeopleToLookUp(JsonElement payload, IReadOnlyList<IotFieldMapping> mappings)
    {
        if (payload.ValueKind != JsonValueKind.Object) yield break;
        foreach (var mapping in mappings.Where(m => m.Transform == IotTransforms.Lookup && m.Options?.Table is not { Count: > 0 }))
        {
            if (Target(mapping.PlatformField, out _) is { PeopleLookup: true } && TryGet(payload, mapping.SourceField, out var value) && TextOf(value)?.Trim() is { Length: > 0 } text)
                yield return text;
        }
    }

    /// <summary>One device payload as the pipeline's message. Missing fields are skipped with a warning.</summary>
    public static IotMappedMessage Map(JsonElement payload, IReadOnlyList<IotFieldMapping> mappings, Func<string, string?>? lookup = null)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return new IotMappedMessage(new IotIngestMessage(null, null, null, null), ["A payload is a JSON object"]);
        }

        var warnings = new List<string>();
        string? deviceKey = null, serial = null, messageId = null;
        JsonElement? timestamp = null;
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var mapping in mappings)
        {
            if (Target(mapping.PlatformField, out _) is not { } target) continue;
            if (!TryGet(payload, mapping.SourceField, out var raw))
            {
                warnings.Add($"{mapping.SourceField}: not in the payload");
                continue;
            }

            if (Apply(mapping, target, raw, lookup, out var warning) is not { } value)
            {
                warnings.Add(warning!);
                continue;
            }

            switch (target.Role)
            {
                case IotTargetRole.DeviceKey: deviceKey = TextOf(value)?.Trim(); break;
                case IotTargetRole.SerialNumber: serial = TextOf(value)?.Trim(); break;
                case IotTargetRole.MessageId: messageId = TextOf(value)?.Trim(); break;
                case IotTargetRole.Timestamp: timestamp = value; break;
                default: values[target.MetricKey!] = value; break;
            }
        }

        var key = string.IsNullOrEmpty(deviceKey) ? serial : deviceKey;
        if (string.IsNullOrEmpty(key)) warnings.Add("No device ID or serial number in the payload");
        return new IotMappedMessage(new IotIngestMessage(key, messageId, timestamp, values), warnings);
    }

    /// <summary>
    /// Metrics a device of this integration declares (names and units from the mapping): numbers where a unit or a numeric
    /// transform says so, true / false for Boolean, text for text transforms; other values are kept as sent.
    /// </summary>
    public static List<IotMetric> MetricsOf(IEnumerable<IotFieldMapping> mappings)
    {
        var metrics = new List<IotMetric>();
        foreach (var mapping in mappings)
        {
            if (Target(mapping.PlatformField, out _) is not { Role: IotTargetRole.Metric } target || metrics.Any(m => m.Key == target.MetricKey)) continue;
            var dataType = mapping.Transform switch
            {
                IotTransforms.Boolean => IotDataTypes.Boolean,
                IotTransforms.Uppercase or IotTransforms.Lowercase or IotTransforms.Trim or IotTransforms.Lookup or IotTransforms.EpochToIso => IotDataTypes.Text,
                IotTransforms.MillivoltsToPercent or IotTransforms.Scale or IotTransforms.Round or IotTransforms.FahrenheitToCelsius => IotDataTypes.Number,
                _ when target.Unit is not null => IotDataTypes.Number,
                _ => null
            };
            if (dataType is null) continue;
            var percent = target.Unit == "%";
            metrics.Add(new IotMetric
            {
                Key = target.MetricKey!, Name = target.Name ?? target.MetricKey!, Unit = target.Unit, DataType = dataType, Scale = 1, Offset = 0,
                Decimals = mapping.Options?.Decimals ?? 2, MinValid = percent ? 0 : null, MaxValid = percent ? 100 : null
            });
        }

        return metrics;
    }
}

/// <summary>A ready-made integration set-up: protocol, device type, a sample payload and its mapping.</summary>
public sealed record IotConnector(string Key, string Name, string Protocol, string DeviceType, string Description, object SamplePayload, IReadOnlyList<IotFieldMapping> Mappings);

/// <summary>Protocol &amp; Connector: what each protocol is and the connector templates.</summary>
public static class IotConnectors
{
    public sealed record ProtocolInfo(string Protocol, string Description, string HowToConnect, string TypicalDevices);

    public static readonly IReadOnlyList<ProtocolInfo> Protocols =
    [
        new(IotProtocols.Http, "Devices or platforms that post JSON over HTTPS themselves", "POST to the ingest path with the integration key", "Smart meters, cloud platforms, gateways"),
        new(IotProtocols.Mqtt, "Publish / subscribe messaging over TCP", "An MQTT bridge subscribes to the device topics and posts each message over HTTPS", "Environmental sensors, trackers, industrial gateways"),
        new(IotProtocols.LoRaWan, "Long-range, low-power radio through a network server", "The network server's HTTP webhook posts uplinks (map them with Data Mapping)", "Battery sensors, meters, asset tags"),
        new(IotProtocols.OpcUa, "Industrial machine data (PLCs, SCADA)", "An OPC UA client / edge gateway reads node values and posts them over HTTPS", "PLCs, CNC machines, production lines"),
        new(IotProtocols.Modbus, "Register-based industrial fieldbus (RTU / TCP)", "An edge gateway polls the registers and posts values over HTTPS", "Energy meters, drives, HVAC controllers"),
        new(IotProtocols.ModbusTcp, "Modbus over Ethernet", "An edge gateway polls the registers over TCP and posts values over HTTPS", "Energy meters, drives, HVAC controllers"),
        new(IotProtocols.ModbusRtu, "Modbus over a serial line (RS-485)", "A serial gateway polls the registers and posts values over HTTPS", "Meters, sensors, older controllers"),
        new(IotProtocols.Onvif, "Network cameras: device events over ONVIF, video over RTSP", "A camera gateway or VMS posts the cameras' events over HTTPS", "CCTV cameras, NVRs"),
        new(IotProtocols.Osdp, "Door readers and controllers", "The access control system posts door and card events over HTTPS", "Card readers, door controllers"),
        new(IotProtocols.BacNet, "Building automation over IP", "A BACnet gateway reads object values and posts them over HTTPS", "HVAC, lighting, fire panels"),
        new(IotProtocols.Snmp, "Status of network equipment", "A poller reads the OIDs and posts values over HTTPS", "UPS, PDUs, switches"),
        new(IotProtocols.Ble, "Bluetooth Low Energy beacons and wearables", "A BLE gateway collects advertisements and posts them over HTTPS", "Asset tags, badges, wearables"),
        new(IotProtocols.Other, "Anything else", "Post JSON over HTTPS from any bridge", "—")
    ];

    private static IotFieldMapping M(string source, string target, string transform = IotTransforms.None, IotTransformOptions? options = null) =>
        new() { SourceField = source, PlatformField = target, Transform = transform, Options = options };

    public static readonly IReadOnlyList<IotConnector> All =
    [
        new("environmental-sensor", "Environmental sensor (temperature, humidity, battery)", IotProtocols.Mqtt, "Environmental Sensor",
            "Sensors that report temperature, humidity and battery millivolts, with the person carrying them",
            new { device = new { serial = "dev-env-3001", ts = 1797407400 }, payload = new { temp_c = 23.6, rh = 48, batt_mv = 3650 }, person = new { id = "EMP-1001" } },
            [
                M("payload.temp_c", "Telemetry.Temperature (°C)"), M("payload.rh", "Telemetry.Humidity (%)"),
                M("payload.batt_mv", "Device.Battery (%)", IotTransforms.MillivoltsToPercent), M("device.serial", "Asset.Serial Number", IotTransforms.Uppercase),
                M("device.ts", "Telemetry.Timestamp", IotTransforms.EpochToIso), M("person.id", "People360.Employee ID", IotTransforms.Lookup)
            ]),
        new("lorawan-uplink", "LoRaWAN network server uplink (webhook)", IotProtocols.LoRaWan, "LoRaWAN Sensor",
            "Uplinks posted by a LoRaWAN network server's webhook, with a decoded payload (battery in volts)",
            new
            {
                end_device_ids = new { device_id = "eui-70b3d57ed0051234" }, received_at = "2026-12-16T10:30:00Z",
                uplink_message = new { f_cnt = 812, decoded_payload = new { temperature = 21.4, humidity = 55, battery = 3.6 }, rx_metadata = new[] { new { rssi = -97 } } }
            },
            [
                M("end_device_ids.device_id", "Device.Device ID"), M("received_at", "Telemetry.Timestamp"),
                M("uplink_message.decoded_payload.temperature", "Telemetry.Temperature (°C)"), M("uplink_message.decoded_payload.humidity", "Telemetry.Humidity (%)"),
                M("uplink_message.decoded_payload.battery", "Device.Battery (%)", IotTransforms.MillivoltsToPercent,
                    new IotTransformOptions { MinMillivolts = 3.0, MaxMillivolts = 4.2 }),
                M("uplink_message.rx_metadata[0].rssi", "Device.Signal (dBm)")
            ]),
        new("energy-meter-modbus", "Energy meter through a Modbus gateway", IotProtocols.Modbus, "Energy Meter",
            "Register values polled by an edge gateway: power in tenths of kW, energy in kWh",
            new { meter = "em-0042", time = 1797407400000, registers = new { r30001 = 1534, r30003 = 982114 } },
            [
                M("meter", "Device.Device ID", IotTransforms.Uppercase), M("time", "Telemetry.Timestamp", IotTransforms.EpochToIso),
                M("registers.r30001", "Telemetry.Power (kW)", IotTransforms.Scale, new IotTransformOptions { Factor = 0.1, Decimals = 1 }),
                M("registers.r30003", "Telemetry.Energy (kWh)")
            ]),
        new("gps-tracker", "GPS tracker", IotProtocols.Http, "GPS Tracker",
            "Trackers that report position, speed and battery",
            new { imei = "356938035643809", ts = "2026-12-16T10:30:00Z", lat = 12.9716, lon = 77.5946, spd = 42, batt = 87 },
            [
                M("imei", "Device.Device ID"), M("ts", "Telemetry.Timestamp"), M("lat", "Telemetry.Latitude"), M("lon", "Telemetry.Longitude"),
                M("spd", "Telemetry.Speed (km/h)"), M("batt", "Device.Battery (%)")
            ]),
        new("door-contact-ble", "Door contact (BLE gateway)", IotProtocols.Ble, "Door Sensor",
            "Contact sensors relayed by a BLE gateway; temperature in °F",
            new { mac = "c4:7c:8d:6a:12:3f", state = "open", temp_f = 71.6, at = 1797407400 },
            [
                M("mac", "Device.Device ID", IotTransforms.Uppercase), M("state", "Telemetry.Door Open", IotTransforms.Boolean),
                M("temp_f", "Telemetry.Temperature (°C)", IotTransforms.FahrenheitToCelsius), M("at", "Telemetry.Timestamp", IotTransforms.EpochToIso)
            ])
    ];

    public static IotConnector? Find(string? key) =>
        key is null ? null : All.FirstOrDefault(c => c.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase) || c.Name.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A fresh copy of a connector's mapping (the template stays untouched).</summary>
    public static List<IotFieldMapping> MappingsOf(IotConnector connector) =>
        connector.Mappings.Select(m => new IotFieldMapping
        {
            SourceField = m.SourceField, PlatformField = m.PlatformField, Transform = m.Transform,
            Options = m.Options is null ? null : new IotTransformOptions
            {
                MinMillivolts = m.Options.MinMillivolts, MaxMillivolts = m.Options.MaxMillivolts, Factor = m.Options.Factor, Offset = m.Options.Offset,
                Decimals = m.Options.Decimals, Table = m.Options.Table is null ? null : new Dictionary<string, string>(m.Options.Table), Default = m.Options.Default
            }
        }).ToList();
}
