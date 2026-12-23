using System.Globalization;
using System.Text.RegularExpressions;
using MongoDB.Bson;

namespace A360.SharedPlatform.Api.ReportingEngine.Shared;

public sealed record GroupSpec(string Entry, string Key, SourceField Field, string? Bucket, string Label)
{
    public string Type => Bucket is null ? Field.Type : ReportFieldTypes.Text;
}

public sealed record MeasureSpec(string Key, string Function, SourceField? Field, string Label)
{
    public string Type => Function is ReportFunctions.Min or ReportFunctions.Max && Field is not null ? Field.Type : ReportFieldTypes.Number;
}

public sealed record ColumnSpec(string Key, SourceField Field, string Label);

/// <summary>A report checked against its data source, ready to run.</summary>
public sealed record ReportPlan(
    ReportSource Source,
    IReadOnlyList<ColumnSpec> Columns,
    IReadOnlyList<GroupSpec> Groups,
    IReadOnlyList<MeasureSpec> Measures,
    IReadOnlyList<(string Key, bool Descending)> Sort,
    IReadOnlyList<ReportFilter> Filters,
    IReadOnlyList<ReportParameter> Parameters,
    int RowLimit)
{
    public bool IsGrouped => Groups.Count > 0 || Measures.Count > 0;

    /// <summary>Result columns in order: groups and measures for a grouped report, else the shown fields.</summary>
    public IReadOnlyList<ReportResultColumn> Output =>
        IsGrouped
            ? Groups.Select(g => new ReportResultColumn(g.Key, g.Label, g.Type, "group"))
                .Concat(Measures.Select(m => new ReportResultColumn(m.Key, m.Label, m.Type, "measure"))).ToList()
            : Columns.Select(c => new ReportResultColumn(c.Key, c.Label, c.Field.Type, "field")).ToList();
}

public sealed record ReportResultColumn(string Key, string Label, string Type, string Role);

/// <summary>Checks report definitions and turns them into <see cref="ReportPlan"/>s.</summary>
public static class ReportDefinitions
{
    public const int MaxColumns = 40;
    public const int MaxFilters = 25;
    public const int MaxGroups = 3;
    public const int MaxMeasures = 8;
    public const int MaxSorts = 5;
    public const int MaxParameters = 15;

    /// <summary>Checks <paramref name="definition"/> (and tidies it: trimmed names, measure keys); refuses with a 400 saying what is wrong.</summary>
    public static ReportPlan Plan(ReportDefinition definition, int maxRows)
    {
        var source = ReportSources.Get(definition.Source);
        definition.Source = source.Key;

        SourceField FieldOf(string? key, string where) =>
            source.Field(key) ?? throw PlatformException.Invalid($"{where}: '{key}' is not a field of {source.Name}. Fields: {string.Join(", ", source.Fields.Select(f => f.Key))}");

        // Parameters
        if (definition.Parameters.Count > MaxParameters) throw PlatformException.Invalid($"At most {MaxParameters} parameters");
        foreach (var parameter in definition.Parameters)
        {
            if (!ReportText.IsKey(parameter.Name?.Trim())) throw PlatformException.Invalid($"Parameter name '{parameter.Name}': letters, digits and _ only, starting with a letter");
            parameter.Name = parameter.Name!.Trim();
            parameter.Type = ReportText.Pick(parameter.Type, ReportFieldTypes.All) ?? throw PlatformException.Invalid($"Parameter {parameter.Name}: type is one of {string.Join(", ", ReportFieldTypes.All)}");
            parameter.Label = ReportText.Clean(parameter.Label, 80) ?? parameter.Name;
            parameter.Options = parameter.Options?.Select(o => ReportText.Clean(o, 100)).OfType<string>().Distinct().Take(100).ToList();
            if (parameter.Default is { } value) ReportValues.Check(parameter.Name, parameter.Type, value);
        }

        if (definition.Parameters.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw PlatformException.Invalid("Parameter names must be different");

        // Filters
        if (definition.Filters.Count > MaxFilters) throw PlatformException.Invalid($"At most {MaxFilters} filters");
        foreach (var filter in definition.Filters)
        {
            var field = FieldOf(filter.Field, "Filter");
            filter.Field = field.Key;
            filter.Operator = ReportText.Pick(filter.Operator, ReportOperators.For(field.Type))
                ?? throw PlatformException.Invalid($"Filter on {field.Label}: operator is one of {string.Join(", ", ReportOperators.For(field.Type))}");
            filter.Parameter = string.IsNullOrWhiteSpace(filter.Parameter) ? null : filter.Parameter.Trim();
            if (filter.Parameter is not null)
            {
                var parameter = definition.Parameters.FirstOrDefault(p => p.Name.Equals(filter.Parameter, StringComparison.OrdinalIgnoreCase))
                    ?? throw PlatformException.Invalid($"Filter on {field.Label} uses parameter '{filter.Parameter}', which is not defined");
                filter.Parameter = parameter.Name;
            }
            else if (!ReportOperators.NoValue.Contains(filter.Operator))
            {
                // A fixed value: check it now, so a saved report cannot fail on it later.
                ReportFilters.Compile(field, filter.Operator, filter.Value, filter.ValueTo, filter.Values, ReportDates.Context.Utc);
            }
        }

        // Grouping and totals
        if (definition.GroupBy.Count > MaxGroups) throw PlatformException.Invalid($"Group by at most {MaxGroups} fields");
        var groups = new List<GroupSpec>();
        foreach (var entry in definition.GroupBy)
        {
            var parts = (entry ?? "").Split(':', 2, StringSplitOptions.TrimEntries);
            var field = FieldOf(parts[0], "Group by");
            if (!field.Groupable) throw PlatformException.Invalid($"{field.Label} is a list and cannot be grouped");
            string? bucket = null;
            if (parts.Length == 2)
            {
                if (field.Type != ReportFieldTypes.Date) throw PlatformException.Invalid($"Group by {field.Label}: only dates take a period (\"{field.Key}\")");
                bucket = ReportText.Pick(parts[1], ReportDateBuckets.All) ?? throw PlatformException.Invalid($"Group by {field.Label}: period is one of {string.Join(", ", ReportDateBuckets.All)}");
            }
            else if (field.Type == ReportFieldTypes.Date)
            {
                bucket = ReportDateBuckets.Day;
            }

            var normalized = bucket is null ? field.Key : $"{field.Key}:{bucket}";
            var key = bucket is null ? field.Key : $"{field.Key}_{bucket}";
            if (groups.Any(g => g.Key == key)) throw PlatformException.Invalid($"{normalized} is grouped twice");
            groups.Add(new GroupSpec(normalized, key, field, bucket, bucket is null ? field.Label : $"{field.Label} ({bucket})"));
        }

        definition.GroupBy = groups.Select(g => g.Entry).ToList();
        if (definition.Measures.Count > MaxMeasures) throw PlatformException.Invalid($"At most {MaxMeasures} totals");
        if (groups.Count > 0 && definition.Measures.Count == 0) definition.Measures.Add(new ReportMeasure { Function = ReportFunctions.Count, Label = "Count" });
        var measures = new List<MeasureSpec>();
        foreach (var measure in definition.Measures)
        {
            var function = ReportText.Pick(measure.Function, ReportFunctions.All) ?? throw PlatformException.Invalid($"Total: function is one of {string.Join(", ", ReportFunctions.All)}");
            SourceField? field = null;
            if (function != ReportFunctions.Count)
            {
                field = FieldOf(measure.Field, $"Total ({function})");
                if (field.IsList) throw PlatformException.Invalid($"{field.Label} is a list and cannot be totalled");
                var fits = function switch
                {
                    ReportFunctions.Sum or ReportFunctions.Average => field.Type == ReportFieldTypes.Number,
                    ReportFunctions.Min or ReportFunctions.Max => field.Type is ReportFieldTypes.Number or ReportFieldTypes.Date,
                    _ => true
                };
                if (!fits) throw PlatformException.Invalid($"{function} of {field.Label} ({field.Type}) is not possible");
            }

            var key = string.IsNullOrWhiteSpace(measure.Key) ? field is null ? "count" : $"{function}_{field.Key}" : measure.Key.Trim();
            if (!ReportText.IsKey(key)) throw PlatformException.Invalid($"Total key '{key}': letters, digits and _ only, starting with a letter");
            if (measures.Any(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) || groups.Any(g => g.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            {
                throw PlatformException.Invalid($"Two result columns are called '{key}'; give the total a key");
            }

            var label = ReportText.Clean(measure.Label, 80) ?? function switch
            {
                ReportFunctions.Count => "Count",
                ReportFunctions.CountDistinct => $"Distinct {field!.Label}",
                ReportFunctions.Sum => $"Total {field!.Label}",
                ReportFunctions.Average => $"Average {field!.Label}",
                ReportFunctions.Min => $"Earliest / lowest {field!.Label}",
                _ => $"Latest / highest {field!.Label}"
            };
            (measure.Key, measure.Function, measure.Field, measure.Label) = (key, function, field?.Key, label);
            measures.Add(new MeasureSpec(key, function, field, label));
        }

        // Shown fields
        if (definition.Columns.Count > MaxColumns) throw PlatformException.Invalid($"At most {MaxColumns} columns");
        var columns = new List<ColumnSpec>();
        foreach (var column in definition.Columns)
        {
            var field = FieldOf(column.Field, "Column");
            if (columns.Any(c => c.Key == field.Key)) continue;
            column.Field = field.Key;
            column.Label = ReportText.Clean(column.Label, 80);
            columns.Add(new ColumnSpec(field.Key, field, column.Label ?? field.Label));
        }

        definition.Columns = definition.Columns.DistinctBy(c => c.Field).ToList();
        if (columns.Count == 0 && groups.Count == 0 && measures.Count == 0) throw PlatformException.Invalid("Choose at least one column, or group / total the data");

        // Sort
        if (definition.Sort.Count > MaxSorts) throw PlatformException.Invalid($"Sort by at most {MaxSorts} fields");
        var grouped = groups.Count > 0 || measures.Count > 0;
        var sort = new List<(string Key, bool Descending)>();
        foreach (var by in definition.Sort)
        {
            var name = by.Field?.Trim() ?? "";
            string key;
            if (grouped)
            {
                key = groups.FirstOrDefault(g => g.Key.Equals(name, StringComparison.OrdinalIgnoreCase) || g.Entry.Equals(name, StringComparison.OrdinalIgnoreCase))?.Key
                      ?? measures.FirstOrDefault(m => m.Key.Equals(name, StringComparison.OrdinalIgnoreCase))?.Key
                      ?? throw PlatformException.Invalid($"Sort: '{name}' is not a group or total of this report");
            }
            else
            {
                var field = FieldOf(name, "Sort");
                if (field.IsList) throw PlatformException.Invalid($"{field.Label} is a list and cannot be sorted on");
                key = field.Key;
            }

            by.Field = key;
            sort.Add((key, by.Descending));
        }

        var limit = definition.RowLimit <= 0 ? Math.Min(1000, maxRows) : definition.RowLimit;
        if (limit > maxRows) throw PlatformException.Invalid($"Row limit is at most {maxRows}");
        definition.RowLimit = limit;

        // Chart
        if (definition.Chart is { } chart)
        {
            chart.Type = ReportText.Pick(chart.Type, ReportChartTypes.All) ?? throw PlatformException.Invalid($"Chart is one of {string.Join(", ", ReportChartTypes.All)}");
            if (ReportChartTypes.Grouped.Contains(chart.Type) && groups.Count == 0) throw PlatformException.Invalid($"A {chart.Type} chart needs the report grouped by something");
            if (chart.Type == ReportChartTypes.Kpi && measures.Count == 0) throw PlatformException.Invalid("A KPI needs a total (count, sum …)");
            if (chart.X is { Length: > 0 } x)
            {
                chart.X = groups.FirstOrDefault(g => g.Key.Equals(x, StringComparison.OrdinalIgnoreCase) || g.Entry.Equals(x, StringComparison.OrdinalIgnoreCase))?.Key
                          ?? throw PlatformException.Invalid($"Chart axis '{x}' is not a group of this report");
            }

            chart.Y = chart.Y?.Select(y => measures.FirstOrDefault(m => m.Key.Equals(y, StringComparison.OrdinalIgnoreCase))?.Key
                                           ?? throw PlatformException.Invalid($"Chart value '{y}' is not a total of this report")).ToList();
        }

        return new ReportPlan(source, columns, groups, measures, sort, definition.Filters, definition.Parameters, limit);
    }
}

/// <summary>Parameter values given when a report runs: defaults filled in, required ones checked, types checked.</summary>
public static class ReportValues
{
    public static Dictionary<string, string> Resolve(IReadOnlyList<ReportParameter> parameters, IReadOnlyDictionary<string, string?>? given)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in parameters)
        {
            string? value = null;
            if (given is not null)
            {
                value = given.FirstOrDefault(g => g.Key.Equals(parameter.Name, StringComparison.OrdinalIgnoreCase)).Value;
            }

            value = string.IsNullOrWhiteSpace(value) ? parameter.Default : value.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                if (parameter.Required) throw PlatformException.Invalid($"{parameter.Label ?? parameter.Name} is required");
                continue;
            }

            if (value.Length > 500) throw PlatformException.Invalid($"{parameter.Label ?? parameter.Name} is too long");
            Check(parameter.Label ?? parameter.Name, parameter.Type, value);
            values[parameter.Name] = value;
        }

        return values;
    }

    /// <summary>Refuses a value that isn't of the type (several values separated by commas are each checked).</summary>
    public static void Check(string name, string type, string value)
    {
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fits = type switch
            {
                ReportFieldTypes.Number => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
                ReportFieldTypes.Date => ReportDates.TryParse(part, ReportDates.Context.Utc, out _),
                ReportFieldTypes.Boolean => bool.TryParse(part, out _),
                _ => true
            };
            if (!fits) throw PlatformException.Invalid($"{name}: '{part}' is not a {type.ToLowerInvariant()}{(type == ReportFieldTypes.Date ? " (2026-12-31, today, today-7, now)" : "")}");
        }
    }
}

/// <summary>A date value: a whole day (2026-12-31, today, today-7) or an instant (an ISO date-time, now).</summary>
public sealed record DateValue(DateTime Start, DateTime End, bool IsDay);

public static partial class ReportDates
{
    /// <summary>The time zone and "now" that date values are read in.</summary>
    public sealed record Context(TimeZoneInfo Zone, string Iana, DateTime NowUtc)
    {
        public static Context Utc => new(TimeZoneInfo.Utc, "UTC", DateTime.UtcNow);

        public DateTime Today => TimeZoneInfo.ConvertTimeFromUtc(NowUtc, Zone).Date;

        /// <summary>UTC start of a local day.</summary>
        public DateTime StartOf(DateTime localDay) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDay.Date, DateTimeKind.Unspecified), Zone);
    }

    [GeneratedRegex(@"^today\s*(?:([+-])\s*(\d{1,4}))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Relative();

    public static bool TryParse(string value, Context context, out DateValue date)
    {
        value = value.Trim();
        if (value.Equals("now", StringComparison.OrdinalIgnoreCase))
        {
            date = new DateValue(context.NowUtc, context.NowUtc, false);
            return true;
        }

        // The builder's "This Month", "Last Quarter", "Year to Date": they move with the calendar.
        var today = context.Today;
        var quarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        DateTime? named = value.ToLowerInvariant() switch
        {
            "monthstart" => new DateTime(today.Year, today.Month, 1),
            "yearstart" => new DateTime(today.Year, 1, 1),
            "lastquarterstart" => quarter.AddMonths(-3),
            "lastquarterend" => quarter.AddDays(-1),
            _ => null
        };
        if (named is { } start) return Day(start, context, out date);

        if (Relative().Match(value) is { Success: true } relative)
        {
            var days = relative.Groups[2].Success ? int.Parse(relative.Groups[2].Value, CultureInfo.InvariantCulture) * (relative.Groups[1].Value == "-" ? -1 : 1) : 0;
            return Day(context.Today.AddDays(days), context, out date);
        }

        if (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return Day(day, context, out date);
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
        {
            date = new DateValue(instant.UtcDateTime, instant.UtcDateTime, false);
            return true;
        }

        date = null!;
        return false;
    }

    public static DateValue Parse(string value, Context context) =>
        TryParse(value, context, out var date) ? date : throw PlatformException.Invalid($"'{value}' is not a date (2026-12-31, today, today-7, now)");

    private static bool Day(DateTime localDay, Context context, out DateValue date)
    {
        date = new DateValue(context.StartOf(localDay), context.StartOf(localDay.AddDays(1)), true);
        return true;
    }
}

/// <summary>Filters as MongoDB conditions.</summary>
public static class ReportFilters
{
    public static BsonDocument Compile(SourceField field, string op, string? value, string? valueTo, IReadOnlyList<string>? values, ReportDates.Context dates)
    {
        var path = field.Path;
        string Need() => string.IsNullOrWhiteSpace(value) ? throw PlatformException.Invalid($"Filter on {field.Label} ({op}) needs a value") : value.Trim();
        List<string> Many()
        {
            var list = (values is { Count: > 0 } ? values : (value ?? "").Split(',')).Select(v => v.Trim()).Where(v => v.Length > 0).Distinct().Take(200).ToList();
            return list.Count == 0 ? throw PlatformException.Invalid($"Filter on {field.Label} ({op}) needs at least one value") : list;
        }

        BsonDocument On(BsonValue condition) => new(path, condition);
        BsonDocument Op(string mongo, BsonValue v) => On(new BsonDocument(mongo, v));

        switch (op)
        {
            case ReportOperators.IsEmpty:
                return field.Type == ReportFieldTypes.Text
                    ? new BsonDocument("$or", new BsonArray { On(BsonNull.Value), On(""), On(new BsonDocument("$size", 0)) })
                    : On(BsonNull.Value);
            case ReportOperators.IsNotEmpty:
                return field.Type == ReportFieldTypes.Text
                    ? new BsonDocument("$and", new BsonArray { Op("$nin", new BsonArray { BsonNull.Value, "" }), Op("$not", new BsonDocument("$size", 0)) })
                    : Op("$ne", BsonNull.Value);
        }

        switch (field.Type)
        {
            case ReportFieldTypes.Text:
                return op switch
                {
                    ReportOperators.Equal => On(Exactly(Need())),
                    ReportOperators.NotEqual => Op("$not", Exactly(Need())),
                    ReportOperators.In => Op("$in", new BsonArray(Many().Select(Exactly))),
                    ReportOperators.NotIn => Op("$nin", new BsonArray(Many().Select(Exactly))),
                    ReportOperators.Contains => On(new BsonRegularExpression(Regex.Escape(Need()), "i")),
                    ReportOperators.StartsWith => On(new BsonRegularExpression("^" + Regex.Escape(Need()), "i")),
                    _ => throw Unsupported(field, op)
                };

            case ReportFieldTypes.Number:
                BsonValue N(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : throw PlatformException.Invalid($"{field.Label}: '{v}' is not a number");
                return op switch
                {
                    ReportOperators.Equal => On(N(Need())),
                    ReportOperators.NotEqual => Op("$ne", N(Need())),
                    ReportOperators.In => Op("$in", new BsonArray(Many().Select(N))),
                    ReportOperators.NotIn => Op("$nin", new BsonArray(Many().Select(N))),
                    ReportOperators.GreaterThan => Op("$gt", N(Need())),
                    ReportOperators.GreaterOrEqual => Op("$gte", N(Need())),
                    ReportOperators.LessThan => Op("$lt", N(Need())),
                    ReportOperators.LessOrEqual => Op("$lte", N(Need())),
                    ReportOperators.Between => Between(N, Need(), valueTo, field, (from, to) => On(new BsonDocument { { "$gte", from }, { "$lte", to } })),
                    _ => throw Unsupported(field, op)
                };

            case ReportFieldTypes.Date:
                DateValue D(string v) => ReportDates.Parse(v, dates);
                int Days()
                {
                    var text = Need();
                    return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 3660
                        ? n
                        : throw PlatformException.Invalid($"{field.Label}: '{text}' is not a number of days (1-3660)");
                }

                BsonDocument Range(DateTime? from, bool fromInclusive, DateTime? to, bool toInclusive)
                {
                    var range = new BsonDocument();
                    if (from is not null) range.Add(fromInclusive ? "$gte" : "$gt", from.Value);
                    if (to is not null) range.Add(toInclusive ? "$lte" : "$lt", to.Value);
                    return On(range);
                }

                switch (op)
                {
                    case ReportOperators.Equal:
                    {
                        var d = D(Need());
                        return d.IsDay ? Range(d.Start, true, d.End, false) : On(d.Start);
                    }
                    case ReportOperators.GreaterThan:
                    {
                        var d = D(Need());
                        return d.IsDay ? Range(d.End, true, null, false) : Range(d.Start, false, null, false);
                    }
                    case ReportOperators.GreaterOrEqual:
                        return Range(D(Need()).Start, true, null, false);
                    case ReportOperators.LessThan:
                        return Range(null, false, D(Need()).Start, false);
                    case ReportOperators.LessOrEqual:
                    {
                        var d = D(Need());
                        return d.IsDay ? Range(null, false, d.End, false) : Range(null, false, d.Start, true);
                    }
                    case ReportOperators.Between:
                    {
                        var (fromText, toText) = Pair(Need(), valueTo, field);
                        var (from, to) = (D(fromText), D(toText));
                        if (to.End < from.Start) throw PlatformException.Invalid($"{field.Label}: the end of the range is before its start");
                        return to.IsDay ? Range(from.Start, true, to.End, false) : Range(from.Start, true, to.Start, true);
                    }
                    case ReportOperators.LastDays:
                        return Range(dates.StartOf(dates.Today.AddDays(1 - Days())), true, dates.NowUtc, true);
                    case ReportOperators.NextDays:
                        return Range(dates.NowUtc, true, dates.StartOf(dates.Today.AddDays(Days() + 1)), false);
                    case ReportOperators.BeforeNow:
                        return Range(null, false, dates.NowUtc, false);
                    case ReportOperators.AfterNow:
                        return Range(dates.NowUtc, false, null, false);
                    default:
                        throw Unsupported(field, op);
                }

            case ReportFieldTypes.Boolean:
                BsonValue B(string v) => bool.TryParse(v, out var b) ? b : throw PlatformException.Invalid($"{field.Label}: '{v}' is not true or false");
                return op switch
                {
                    ReportOperators.Equal => On(B(Need())),
                    ReportOperators.NotEqual => Op("$ne", B(Need())),
                    _ => throw Unsupported(field, op)
                };
        }

        throw Unsupported(field, op);
    }

    private static BsonRegularExpression Exactly(string value) => new($"^{Regex.Escape(value)}$", "i");

    private static (string From, string To) Pair(string value, string? valueTo, SourceField field)
    {
        if (!string.IsNullOrWhiteSpace(valueTo)) return (value, valueTo.Trim());
        var parts = value.Split([",", ".."], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 ? (parts[0], parts[1]) : throw PlatformException.Invalid($"{field.Label} between needs two values (from, to)");
    }

    private static BsonDocument Between(Func<string, BsonValue> parse, string value, string? valueTo, SourceField field, Func<BsonValue, BsonValue, BsonDocument> make)
    {
        var (from, to) = Pair(value, valueTo, field);
        return make(parse(from), parse(to));
    }

    private static PlatformException Unsupported(SourceField field, string op) => PlatformException.Invalid($"{op} is not possible on {field.Label} ({field.Type})");
}

/// <summary>Builds the MongoDB pipeline of a plan for a caller.</summary>
public static class ReportPipeline
{
    /// <summary>
    /// The rows the caller may see: not deleted, their client, their sites (when the source knows sites and the
    /// caller's role is limited to some), the source's own rule, then the report's filters.
    /// </summary>
    public static BsonDocument Match(ReportPlan plan, IReadOnlyDictionary<string, string> values, PlatformCaller caller, ReportDates.Context dates)
    {
        var all = new BsonArray { new BsonDocument("is_deleted", new BsonDocument("$ne", true)) };
        if (!string.IsNullOrWhiteSpace(caller.ClientId))
        {
            all.Add(new BsonDocument("client_id", caller.ClientId));
        }

        if (!caller.Actor.FullAccess && caller.Access?.Scope?.Sites is { Count: > 0 } sites && plan.Source.SiteFields is { Count: > 0 } siteFields)
        {
            var allowed = new BsonArray(sites.Select(s => new BsonRegularExpression($"^{Regex.Escape(s.Trim())}$", "i")));
            all.Add(new BsonDocument("$or", new BsonArray(siteFields.Select(f => new BsonDocument(f, new BsonDocument("$in", allowed))))));
        }

        if (plan.Source.RowFilter?.Invoke(caller) is { } rowFilter)
        {
            all.Add(rowFilter);
        }

        foreach (var filter in plan.Filters)
        {
            var field = plan.Source.Field(filter.Field)!;
            string? value = filter.Value, valueTo = filter.ValueTo;
            IReadOnlyList<string>? many = filter.Values;
            if (filter.Parameter is not null)
            {
                if (!values.TryGetValue(filter.Parameter, out var given))
                {
                    continue; // optional parameter left empty: no filter
                }

                (value, valueTo, many) = (given, null, null);
            }

            all.Add(ReportFilters.Compile(field, filter.Operator, value, valueTo, many, dates));
        }

        return new BsonDocument("$and", all);
    }

    /// <summary>The stages after the match: grouping and totals, or the shown fields; sorted, then paged.</summary>
    public static List<BsonDocument> Shape(ReportPlan plan, string timeZone, int skip, int take, bool includeId)
    {
        var stages = new List<BsonDocument>();
        if (plan.IsGrouped)
        {
            var id = new BsonDocument();
            for (var i = 0; i < plan.Groups.Count; i++)
            {
                id.Add($"g{i}", GroupExpression(plan.Groups[i], timeZone));
            }

            var group = new BsonDocument("_id", plan.Groups.Count == 0 ? BsonNull.Value : id);
            for (var i = 0; i < plan.Measures.Count; i++)
            {
                var m = plan.Measures[i];
                var path = m.Field is null ? null : "$" + m.Field.Path;
                group.Add($"m{i}", m.Function switch
                {
                    ReportFunctions.Count => new BsonDocument("$sum", 1),
                    ReportFunctions.CountDistinct => new BsonDocument("$addToSet", path),
                    ReportFunctions.Sum => new BsonDocument("$sum", path),
                    ReportFunctions.Average => new BsonDocument("$avg", path),
                    ReportFunctions.Min => new BsonDocument("$min", path),
                    _ => new BsonDocument("$max", path)
                });
            }

            stages.Add(new BsonDocument("$group", group));
            var project = new BsonDocument("_id", 0);
            for (var i = 0; i < plan.Groups.Count; i++)
            {
                project.Add(plan.Groups[i].Key, $"$_id.g{i}");
            }

            for (var i = 0; i < plan.Measures.Count; i++)
            {
                project.Add(plan.Measures[i].Key, plan.Measures[i].Function == ReportFunctions.CountDistinct
                    ? new BsonDocument("$size", new BsonDocument("$filter", new BsonDocument { { "input", $"$m{i}" }, { "cond", new BsonDocument("$ne", new BsonArray { "$$this", BsonNull.Value }) } }))
                    : $"$m{i}");
            }

            stages.Add(new BsonDocument("$project", project));
            var sort = new BsonDocument();
            foreach (var (key, descending) in plan.Sort) sort.Add(key, descending ? -1 : 1);
            foreach (var g in plan.Groups.Where(g => !sort.Contains(g.Key))) sort.Add(g.Key, 1);
            if (sort.ElementCount > 0) stages.Add(new BsonDocument("$sort", sort));
        }
        else
        {
            var sort = new BsonDocument();
            foreach (var (key, descending) in plan.Sort) sort.Add(plan.Source.Field(key)!.Path, descending ? -1 : 1);
            if (sort.ElementCount == 0) sort.Add(plan.Source.DefaultSort, -1);
            if (!sort.Contains("_id")) sort.Add("_id", -1);
            stages.Add(new BsonDocument("$sort", sort));
        }

        if (skip > 0) stages.Add(new BsonDocument("$skip", skip));
        stages.Add(new BsonDocument("$limit", take));
        if (!plan.IsGrouped)
        {
            var project = new BsonDocument("_id", 0);
            if (includeId) project.Add("id", new BsonDocument("$toString", "$_id"));
            foreach (var column in plan.Columns) project.Add(column.Key, "$" + column.Field.Path);
            stages.Add(new BsonDocument("$project", project));
        }

        return stages;
    }

    private static BsonValue GroupExpression(GroupSpec group, string timeZone)
    {
        var path = "$" + group.Field.Path;
        BsonDocument Format(string format) => new("$dateToString", new BsonDocument { { "format", format }, { "date", path }, { "timezone", timeZone } });
        return group.Bucket switch
        {
            null => path,
            ReportDateBuckets.Day => Format("%Y-%m-%d"),
            ReportDateBuckets.Week => Format("%G-W%V"),
            ReportDateBuckets.Month => Format("%Y-%m"),
            ReportDateBuckets.Year => Format("%Y"),
            _ => new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", path), "date" }),
                new BsonDocument("$concat", new BsonArray
                {
                    Format("%Y"), "-Q",
                    new BsonDocument("$toString", new BsonDocument("$ceil", new BsonDocument("$divide", new BsonArray
                    {
                        new BsonDocument("$month", new BsonDocument { { "date", path }, { "timezone", timeZone } }), 3
                    })))
                }),
                BsonNull.Value
            })
        };
    }

    /// <summary>A stored value as plain .NET: text, number, date (UTC), true / false, list or null.</summary>
    public static object? Plain(BsonValue value) => value.BsonType switch
    {
        BsonType.Null or BsonType.Undefined => null,
        BsonType.String => value.AsString,
        BsonType.Int32 => value.AsInt32,
        BsonType.Int64 => value.AsInt64,
        BsonType.Double => value.AsDouble,
        BsonType.Decimal128 => (decimal)value.AsDecimal128,
        BsonType.Boolean => value.AsBoolean,
        BsonType.DateTime => value.ToUniversalTime(),
        BsonType.ObjectId => value.AsObjectId.ToString(),
        BsonType.Array => value.AsBsonArray.Select(Plain).ToList(),
        BsonType.Document => value.AsBsonDocument.Elements.ToDictionary(e => e.Name, e => Plain(e.Value)),
        _ => value.ToString()
    };
}
