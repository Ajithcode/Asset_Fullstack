using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using A360.Repository.Sequences;
using MongoDB.Bson;

namespace A360.SharedPlatform.Api.NumberingEngine.Shared;

/// <summary>One piece of the Number Format Builder: Text ("WO-"), Token ("{SITE}") or Sequence ("6" or "{######}").</summary>
public sealed record FormatSegment(string? Type, string? Value);

public sealed record FormatSegmentView(string Type, string Value, string Label);

/// <summary>A token the screens offer, with its button label.</summary>
public sealed record NumberingToken(string Token, string Label, string Group, string Description);

public static class NumberingTokens
{
    public static readonly IReadOnlyList<NumberingToken> All =
    [
        new("{YYYY}", "Year", "Date", "Year (4-digit), e.g. 2026"),
        new("{YY}", "Year (2)", "Date", "Year (2-digit), e.g. 26"),
        new("{MM}", "Month", "Date", "Month (01–12)"),
        new("{DD}", "Day", "Date", "Day of month (01–31)"),
        new("{YYYYMM}", "Year + Month", "Date", "e.g. 202612"),
        new("{YYYYMMDD}", "Full Date", "Date", "e.g. 20261216"),
        new("{Q}", "Quarter", "Date", "Quarter (1–4)"),
        new("{SITE}", "Site Code", "Scope", "Site code the module passes (context \"site\"), else the rule's site code"),
        new("{WH}", "Warehouse", "Scope", "Warehouse code (context \"wh\" or \"warehouse\")"),
        new("{ORG}", "Org Code", "Scope", "Organization code (context \"org\" or \"organization\")"),
        new("{DEPT}", "Department", "Scope", "Department code (context \"dept\" or \"department\")"),
        new("{TYPE}", "Type Code", "Scope", "Record type / category code (context \"type\")"),
        new("{####}", "Sequence", "Sequence", "The running number, padded to the padding length (one # per digit when none)"),
        new("{PREFIX}", "Prefix", "Text", "The format's prefix")
    ];

    public static string LabelOf(string token)
    {
        var upper = token.ToUpperInvariant();
        if (Regex.IsMatch(upper, @"^\{(#+|SEQ(:\d+)?)\}$")) return "Sequence";
        if (upper.StartsWith("{CTX:", StringComparison.Ordinal)) return token[5..^1];
        return All.FirstOrDefault(t => t.Token == upper)?.Label ?? token;
    }
}

/// <summary>Turns a pattern into builder segments and back.</summary>
public static partial class FormatSegments
{
    public const string Text = "Text";
    public const string Token = "Token";
    public const string Sequence = "Sequence";

    [GeneratedRegex(@"\{([A-Za-z]+|#+)(?::([A-Za-z0-9_]+))?\}")]
    private static partial Regex TokenPattern();

    public static IReadOnlyList<FormatSegmentView> Parse(string pattern)
    {
        var segments = new List<FormatSegmentView>();
        var at = 0;
        foreach (Match match in TokenPattern().Matches(pattern))
        {
            if (match.Index > at) segments.Add(new FormatSegmentView(Text, pattern[at..match.Index], Text));
            var name = match.Groups[1].Value;
            var isSequence = name.StartsWith('#') || name.Equals("SEQ", StringComparison.OrdinalIgnoreCase);
            segments.Add(new FormatSegmentView(isSequence ? Sequence : Token, match.Value, NumberingTokens.LabelOf(match.Value)));
            at = match.Index + match.Length;
        }

        if (at < pattern.Length) segments.Add(new FormatSegmentView(Text, pattern[at..], Text));
        return segments;
    }

    public static string Build(IEnumerable<FormatSegment> segments)
    {
        var pattern = new StringBuilder();
        foreach (var segment in segments)
        {
            var value = segment.Value?.Trim() ?? "";
            if (value.Length == 0) continue;
            switch (segment.Type?.Trim().ToLowerInvariant())
            {
                case "sequence":
                    pattern.Append(int.TryParse(value, out var digits) ? "{" + new string('#', Math.Clamp(digits, 1, 18)) + "}" : Braced(value));
                    break;
                case "token":
                    pattern.Append(Braced(value));
                    break;
                default:
                    pattern.Append(segment.Value);
                    break;
            }
        }

        return pattern.ToString();
    }

    private static string Braced(string value) => value.StartsWith('{') ? value : "{" + value.Trim('{', '}') + "}";
}

/// <summary>A number format as the Numbering Rules / Configurable Format / All Modules screens show it.</summary>
public sealed record NumberingRuleView(
    string Id,
    string Code,
    string RuleName,
    string Module,
    string Entity,
    string ModuleEntity,
    string? Description,
    string NumberFormat,
    IReadOnlyList<FormatSegmentView> Segments,
    string FormatPreview,
    string? NextNumber,
    string ExampleOutput,
    string Status,
    long StartingNumber,
    int IncrementBy,
    int? PaddingLength,
    string ResetPolicy,
    string SequenceScope,
    string? SiteCode,
    IReadOnlyDictionary<string, string> ContextDefaults,
    string? TimeZone,
    bool Shared,
    DateTime? CreatedAt,
    string? CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy,
    long Issued,
    bool LeadingZeros,
    bool AllowManualOverride,
    bool LockAfterGeneration);

public static class NumberingViews
{
    public static async Task<NumberingRuleView> RuleAsync(NumberFormat format, NumberingService numbering, CancellationToken cancellationToken)
    {
        var next = await numbering.PeekFormatAsync(format.ToBsonDocument(), null, cancellationToken);
        return Rule(format, next.NextNumber, next.CounterValue);
    }

    public static async Task<IReadOnlyList<NumberingRuleView>> RulesAsync(
        IEnumerable<NumberFormat> formats, NumberingService numbering, CancellationToken cancellationToken)
    {
        var views = new List<NumberingRuleView>();
        foreach (var format in formats)
        {
            views.Add(await RuleAsync(format, numbering, cancellationToken));
        }

        return views;
    }

    /// <param name="issued">How many numbers the counter in use has given (its next number is start + issued × step).</param>
    public static NumberingRuleView Rule(NumberFormat format, string? nextNumber, long issued = 0)
    {
        var padding = format.PaddingLength ?? NumberFormatTemplate.SequenceDigits(format.Pattern);
        var local = NumberFormatTemplate.Local(DateTime.UtcNow, format.TimeZone);
        var values = NumberFormatTemplate.ContextValues(format.Pattern, null, format.ContextDefaults);
        var step = Math.Max(1, format.IncrementBy);
        string Render(long value) => NumberFormatTemplate.Render(format.Pattern, format.Prefix, value, local, values, format.LeadingZeros ? format.PaddingLength : 1);

        var first = Render(format.StartNumber);
        var example = padding is { } digits and <= 12
            ? $"{first}, {Render(format.StartNumber + step)}, ..., {Render((long)Math.Pow(10, digits) - 1)}"
            : $"{first}, {Render(format.StartNumber + step)}, {Render(format.StartNumber + 2 * step)}, ...";

        return new NumberingRuleView(
            format.Id, format.Code, format.Name, format.Module, format.RecordType, $"{format.RecordType} ({format.Module})", format.Description,
            format.Pattern, FormatSegments.Parse(format.Pattern), first, nextNumber, example, format.Status ?? NumberFormatStatus.Inactive,
            format.StartNumber, step, padding, format.ResetFrequency, ScopeOf(format),
            format.ContextDefaults.TryGetValue("site", out var site) ? site : null, format.ContextDefaults, format.TimeZone,
            format.ClientId is null, format.CreatedAt, format.CreatedBy, format.UpdatedAt, format.UpdatedBy, issued, format.LeadingZeros,
            format.AllowManualOverride, format.LockAfterGeneration);
    }

    /// <summary>The sequence scope in screen terms (formats saved before scopes existed: Global or By Context).</summary>
    public static string ScopeOf(NumberFormat format) =>
        format.SequenceScope
        ?? (format.SharedCounter || NumberFormatTemplate.ContextNames(format.Pattern).Count == 0 ? NumberFormatTemplate.Scopes.Global
            : NumberFormatTemplate.ContextNames(format.Pattern) is [var only] && NumberFormatTemplate.Scopes.All.FirstOrDefault(s =>
                NumberFormatTemplate.Scopes.KeysOf(s) is { Count: 1 } keys && keys.First() == only) is { } single ? single
            : "By Context");
}

/// <summary>Page numbers as the screens send them (rows per page 8 by default, as on the screen).</summary>
public static class NumberingPaging
{
    public static (int Page, int Size) Of(int? page, int? pageSize) => (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 8, 1, 200));

    public static object Page<T>(IReadOnlyList<T> all, int? page, int? pageSize)
    {
        var (p, size) = Of(page, pageSize);
        return new { Items = all.Skip((p - 1) * size).Take(size).ToList(), Total = all.Count, Page = p, PageSize = size, Pages = (all.Count + size - 1) / size };
    }
}

/// <summary>CSV download for the screens' export buttons (UTF-8 with BOM, formula text made inert).</summary>
public static class NumberingCsv
{
    public static IResult File(string name, IEnumerable<string> headers, IEnumerable<IEnumerable<string?>> rows)
    {
        var csv = new StringBuilder();
        csv.AppendJoin(',', headers.Select(Cell)).Append("\r\n");
        foreach (var row in rows)
        {
            csv.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"{name}-{DateTime.UtcNow.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.csv");
    }

    private static string Cell(string? value)
    {
        var text = value ?? "";
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
