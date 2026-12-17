using System.Diagnostics;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.ReportingEngine.Shared;

/// <summary>How to run a report: which rows (paging), with the number of rows in all, with row ids, for taking data out.</summary>
public sealed record RunOptions(int Skip = 0, int? Take = null, bool IncludeTotal = false, bool IncludeId = false, bool Export = false);

public sealed record ReportRef(string? Id, string Code, string Name, string Kind, string Source, string SourceName);

/// <summary>A report's rows. <c>HasMore</c>: there are rows after these; <c>LimitReached</c>: the row limit stopped it.</summary>
public sealed record ReportResult(
    ReportRef Report,
    IReadOnlyList<ReportResultColumn> Columns,
    IReadOnlyList<Dictionary<string, object?>> Rows,
    int Skip,
    bool HasMore,
    bool LimitReached,
    long? Total,
    IReadOnlyDictionary<string, string> Parameters,
    ReportChart? Chart,
    string TimeZone,
    DateTime GeneratedAt,
    long TookMs);

/// <summary>
/// Runs reports for a caller: the data source's module permission ("view"; "export" to take data out), their client
/// and sites, the source's own row rule, then the report.
/// </summary>
public sealed class ReportRunner(ReportDataReader reader, ReportingEngineSettings settings)
{
    public ReportPlan Plan(ReportDefinition definition) => ReportDefinitions.Plan(definition, Math.Max(settings.MaxRows, settings.MaxExportRows));

    public void RequireAccess(ReportSource source, PlatformCaller caller, bool export)
    {
        if (!source.CanView(caller))
        {
            throw PlatformException.Forbidden($"Your role doesn't allow you to view {source.Module} data ({source.Name}). Ask an administrator for access.");
        }

        if (export && !source.CanExport(caller, settings.RequireExportPermission))
        {
            throw PlatformException.Forbidden($"Your role doesn't allow you to export {source.Module} data. Ask an administrator for the export permission.");
        }
    }

    public ReportDates.Context Dates()
    {
        var (zone, iana) = ReportText.Zone(settings.TimeZone);
        return new ReportDates.Context(zone, iana, DateTime.UtcNow);
    }

    public async Task<ReportResult> RunAsync(
        ReportDefinition definition, IReadOnlyDictionary<string, string?>? parameters, PlatformCaller caller, RunOptions options, CancellationToken cancellationToken)
    {
        var plan = Plan(definition);
        RequireAccess(plan.Source, caller, options.Export);
        var values = ReportValues.Resolve(plan.Parameters, parameters);
        var dates = Dates();
        var clock = Stopwatch.StartNew();
        var match = ReportPipeline.Match(plan, values, caller, dates);

        // Viewing shows at most MaxRows rows; files and the export API go up to the report's own limit.
        var ceiling = options.Export ? plan.RowLimit : Math.Min(plan.RowLimit, settings.MaxRows);
        var skip = Math.Max(0, options.Skip);
        var take = Math.Min(Math.Max(1, options.Take ?? ceiling), Math.Max(0, ceiling - skip));
        var maxTime = TimeSpan.FromSeconds(Math.Clamp(settings.QueryTimeoutSeconds, 1, 600));
        var output = plan.Output;
        var rows = new List<Dictionary<string, object?>>();
        var hasMore = false;
        long? total = null;
        try
        {
            if (take > 0)
            {
                var pipeline = new List<BsonDocument> { new("$match", match) };
                pipeline.AddRange(ReportPipeline.Shape(plan, dates.Iana, skip, take + 1, options.IncludeId));
                var documents = await reader.AggregateAsync(plan.Source.Collection, pipeline, maxTime, cancellationToken);
                hasMore = documents.Count > take;
                foreach (var document in documents.Take(take))
                {
                    var row = new Dictionary<string, object?>();
                    if (options.IncludeId && !plan.IsGrouped) row["id"] = document.GetValue("id", BsonNull.Value).IsString ? document["id"].AsString : null;
                    foreach (var column in output)
                    {
                        row[column.Key] = document.TryGetValue(column.Key, out var value) ? ReportPipeline.Plain(value) : null;
                    }

                    rows.Add(row);
                }
            }

            if (options.IncludeTotal)
            {
                if (plan.IsGrouped)
                {
                    var pipeline = new List<BsonDocument> { new("$match", match) };
                    pipeline.AddRange(ReportPipeline.Shape(plan, dates.Iana, 0, int.MaxValue, false));
                    pipeline.Add(new BsonDocument("$count", "n"));
                    var counted = await reader.AggregateAsync(plan.Source.Collection, pipeline, maxTime, cancellationToken);
                    total = counted.Count == 0 ? 0 : counted[0]["n"].ToInt64();
                }
                else
                {
                    total = await reader.CountAsync(plan.Source.Collection, match, maxTime, cancellationToken);
                }
            }
        }
        catch (MongoExecutionTimeoutException)
        {
            throw PlatformException.Invalid($"The report took longer than {maxTime.TotalSeconds:0} seconds. Narrow it with filters (a shorter period, a site, a status).");
        }

        var limitReached = hasMore && skip + rows.Count >= ceiling;
        var report = new ReportRef(definition.Id, definition.Code ?? "query", definition.Name ?? "Query", definition.Kind, plan.Source.Key, plan.Source.Name);
        return new ReportResult(report, output, rows, skip, hasMore && !limitReached, limitReached, total, values, definition.Chart, dates.Iana, DateTime.UtcNow,
            clock.ElapsedMilliseconds);
    }
}

public static class ReportHttp
{
    /// <summary>Report parameters from the query string: every key except the endpoint's own.</summary>
    public static Dictionary<string, string?> Parameters(HttpContext context, params string[] reserved) =>
        context.Request.Query
            .Where(q => !reserved.Contains(q.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.OrdinalIgnoreCase);

    public static CatalogViewer Viewer(PlatformCaller caller) => new(caller.ClientId, caller.Actor.FullAccess ? null : caller.Actor.Keys, caller.Actor.Roles);

    /// <summary>The roles a team item is shared with: those given, else the caller's own (lower case).</summary>
    public static List<string> TeamRoles(IEnumerable<string>? given, PlatformCaller caller) =>
        (given ?? []).Concat(given?.Any() == true ? [] : caller.Actor.Roles).Select(r => r?.Trim().ToLowerInvariant()).OfType<string>()
            .Where(r => r.Length > 0).Distinct().Take(20).ToList();

    public static bool Owns(IReportCatalogItem item, PlatformCaller caller) =>
        !caller.Actor.IsService && item.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any();
}
