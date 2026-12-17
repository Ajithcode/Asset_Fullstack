using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.NumberingEngine.AllModules;

/// <summary>A numbered record type, merged from the catalogue, formats and Administration sequences.</summary>
public sealed record CatalogRecordType(
    string Module,
    string RecordType,
    string? Description,
    string? Example,
    string? DefaultCounter,
    long IssuedCount,
    string? LastNumber,
    DateTime? LastIssuedAt,
    string? LastSource);

/// <summary>A record type with how it is numbered now.</summary>
public sealed record RecordTypeNumbering(
    string Module,
    string RecordType,
    string? Description,
    string Source,
    string? RuleCode,
    string Rule,
    string? NextNumber,
    string? Example,
    long IssuedCount,
    string? LastNumber,
    DateTime? LastIssuedAt);

public sealed record ModuleNumbering(string Module, int RecordTypes, int WithFormat, int WithSequence, int WithDefault, IReadOnlyList<RecordTypeNumbering> Types);

/// <summary>
/// All Modules: every record type the platform numbers, whether it is in the catalogue (built in, registered, or seen
/// when a number was issued), has a format, or has an Administration sequence.
/// </summary>
public sealed class NumberingCatalog(NumberedRecordTypeRepository catalog, NumberFormatRepository formats, NumberingService numbering)
{
    public async Task<IReadOnlyList<CatalogRecordType>> RecordTypesAsync(string? clientId, CancellationToken cancellationToken)
    {
        var merged = new Dictionary<(string, string), CatalogRecordType>(KeyComparer.Instance);

        void Merge(CatalogRecordType type) =>
            merged[(type.Module, type.RecordType)] = merged.TryGetValue((type.Module, type.RecordType), out var known)
                ? known with
                {
                    Description = known.Description ?? type.Description,
                    Example = known.Example ?? type.Example,
                    DefaultCounter = known.DefaultCounter ?? type.DefaultCounter,
                    IssuedCount = known.IssuedCount + type.IssuedCount,
                    LastNumber = (type.LastIssuedAt ?? DateTime.MinValue) > (known.LastIssuedAt ?? DateTime.MinValue) ? type.LastNumber : known.LastNumber,
                    LastSource = (type.LastIssuedAt ?? DateTime.MinValue) > (known.LastIssuedAt ?? DateTime.MinValue) ? type.LastSource : known.LastSource,
                    LastIssuedAt = Max(known.LastIssuedAt, type.LastIssuedAt)
                }
                : type;

        foreach (var entry in await catalog.ListAsync(clientId, cancellationToken))
        {
            Merge(new CatalogRecordType(entry.Module, entry.RecordType, entry.Description, entry.Example, entry.DefaultCounter, entry.IssuedCount,
                entry.LastNumber, entry.LastIssuedAt, entry.LastSource));
        }

        foreach (var format in await formats.ActiveAsync(clientId, cancellationToken))
        {
            Merge(new CatalogRecordType(format.Module, format.RecordType, null, null, null, 0, null, null, null));
        }

        foreach (var (module, recordType, _) in await catalog.SequenceRecordTypesAsync(clientId, cancellationToken))
        {
            Merge(new CatalogRecordType(module, recordType, null, null, null, 0, null, null, null));
        }

        return merged.Values.OrderBy(t => t.Module, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.RecordType, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<CatalogRecordType?> FindAsync(string module, string recordType, string? clientId, CancellationToken cancellationToken) =>
        (await RecordTypesAsync(clientId, cancellationToken)).FirstOrDefault(t =>
            t.Module.Equals(module, StringComparison.OrdinalIgnoreCase) && t.RecordType.Equals(recordType, StringComparison.OrdinalIgnoreCase));

    /// <summary>The record types grouped by module, each with the rule in effect and its next number.</summary>
    public async Task<IReadOnlyList<ModuleNumbering>> ModulesAsync(string? clientId, string? module, CancellationToken cancellationToken)
    {
        var types = (await RecordTypesAsync(clientId, cancellationToken))
            .Where(t => string.IsNullOrWhiteSpace(module) || t.Module.Equals(module.Trim(), StringComparison.OrdinalIgnoreCase));
        var rows = new List<RecordTypeNumbering>();
        foreach (var type in types)
        {
            rows.Add(await DescribeAsync(type, clientId, cancellationToken));
        }

        return rows.GroupBy(r => r.Module, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ModuleNumbering(g.Key, g.Count(),
                g.Count(r => r.Source == NumberingRule.FormatSource), g.Count(r => r.Source == NumberingRule.SequenceSource),
                g.Count(r => r.Source == NumberingRule.DefaultSource), g.ToList()))
            .ToList();
    }

    public async Task<RecordTypeNumbering> DescribeAsync(CatalogRecordType type, string? clientId, CancellationToken cancellationToken)
    {
        var peek = await numbering.PeekAsync(type.Module, type.RecordType, clientId, null, type.DefaultCounter, cancellationToken);
        return new RecordTypeNumbering(type.Module, type.RecordType, type.Description, peek.Rule.Source, peek.Rule.Code, peek.Rule.Description,
            peek.NextNumber, type.Example, type.IssuedCount, type.LastNumber, type.LastIssuedAt);
    }

    /// <summary>
    /// Module groups to pick from: every module the catalogue, a format (any status) or an Administration sequence names,
    /// plus NumberingEngine:ModuleGroups from configuration.
    /// </summary>
    public async Task<IReadOnlyList<string>> ModuleGroupsAsync(string? clientId, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var groups = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in await RecordTypesAsync(clientId, cancellationToken)) groups.Add(type.Module);
        foreach (var format in await formats.SearchAsync(clientId, null, null, null, null, cancellationToken)) groups.Add(format.Module);
        foreach (var group in configuration.GetSection("NumberingEngine:ModuleGroups").Get<string[]>() ?? [])
        {
            if (!string.IsNullOrWhiteSpace(group)) groups.Add(group.Trim());
        }

        return groups.ToList();
    }

    private static DateTime? Max(DateTime? a, DateTime? b) => a is null ? b : b is null ? a : a > b ? a : b;

    private sealed class KeyComparer : IEqualityComparer<(string, string)>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals((string, string) x, (string, string) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Item1, y.Item1) && StringComparer.OrdinalIgnoreCase.Equals(x.Item2, y.Item2);

        public int GetHashCode((string, string) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item2));
    }
}
