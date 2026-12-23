using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Incidents;

/// <summary>Whether the problem came back after it was dealt with.</summary>
/// <param name="After">Records of the same asset and category since.</param>
/// <param name="Before">Those in the same length of time before, this one included.</param>
/// <param name="Effectiveness">Percent fewer than before; null while it is still being observed.</param>
public sealed record IssueRecurrence(int After, int Before, double? Effectiveness);

public sealed record IssueBoardCapa(IssueCapa Capa, bool Overdue, IssueRecurrence? Recurrence);

/// <summary>A record with everything that was done about it, as the five screens show it.</summary>
/// <param name="RootCauseRecurrence">Since the RCA was completed.</param>
/// <param name="Blockers">Why it can't be closed yet (empty = it can, or it isn't active any more).</param>
public sealed record IssueBoardRow(
    IssueRecordSummary Record, string? Description, IReadOnlyList<IssueAttachment> Attachments, IReadOnlyList<IssueHistoryEntry> History,
    IssueInvestigation? Investigation, IssueRootCause? RootCause, IssueRecurrence? RootCauseRecurrence, IReadOnlyList<IssueBoardCapa> Capas, string CapaStatus,
    IssueClosure? Closure, IReadOnlyList<IssueSignOffState> SignOffs, IReadOnlyList<string> Blockers, DateTime? ClosedAt, string? TotalClosureTime);

public sealed record IssueBoard(IReadOnlyList<IssueBoardRow> Items, long Total, int Page, int PageSize);

/// <summary>Reads the records with their investigation, RCA, CAPAs and closure in one go (the screens share this list).</summary>
public static class IssueBoardEndpoints
{
    public const int MaxPageSize = 1000;

    public static void MapIssueBoardEndpoints(this IEndpointRouteBuilder routes) =>
        routes.MapGet("/api/issue-exception-engine/records/board", BoardAsync).WithTags("Issue & Exception Engine").WithName("GetIssueBoard");

    /// <param name="id">Only this record (read again after a change).</param>
    /// <param name="from">Created at or after this time.</param>
    /// <param name="to">Created before this time.</param>
    internal static Task<IResult> BoardAsync(
        string? id, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        IssueRootCauseRepository rootCauses, IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var size = Math.Clamp(pageSize ?? MaxPageSize, 1, MaxPageSize);
            var number = Math.Clamp(page ?? 1, 1, 10_000);
            var (found, total) = await records.BoardAsync(
                caller.ClientId, string.IsNullOrWhiteSpace(id) ? null : id.Trim(), from?.UtcDateTime, to?.UtcDateTime, (number - 1) * size, size, cancellationToken);
            var ids = found.Select(r => r.Id).ToList();
            var investigation = await investigations.ForRecordsAsync(ids, cancellationToken);
            var rootCause = await rootCauses.ForRecordsAsync(ids, cancellationToken);
            var capa = await capas.ForRecordsAsync(ids, cancellationToken);
            var occurrences = (await records.OccurrencesAsync(caller.ClientId, cancellationToken)).ToLookup(o => KeyOf(o.Asset, o.AssetId, o.Category));
            var now = IssueTimes.Now();
            return Results.Ok(new IssueBoard(found.Select(r => Row(r, [.. investigation[r.Id]], rootCause[r.Id].FirstOrDefault(), [.. capa[r.Id]],
                r.Asset is null ? null : [.. occurrences[KeyOf(r.Asset, r.AssetId, r.Category)]], now, settings)).ToList(), total, number, size));
        });

    public static IssueBoardRow Row(
        IssueRecord r, IReadOnlyList<IssueInvestigation> investigations, IssueRootCause? rootCause, IReadOnlyList<IssueCapa> capas,
        IReadOnlyList<IssueOccurrence>? occurrences, DateTime now, IssueExceptionEngineSettings settings) => new(
        IssueRecordSummary.From(r, now, settings), r.Description, r.Attachments, r.History,
        investigations.FirstOrDefault(i => i.IsOpen) ?? investigations.LastOrDefault(), rootCause, Recurrence(r, occurrences, rootCause?.CompletedAt, now, settings.ObservationDays),
        capas.Select(c => new IssueBoardCapa(c, IssueCapaSummary.From(c, now).Overdue, Recurrence(r, occurrences, c.CompletedAt, now, settings.ObservationDays))).ToList(),
        IssueClosureEndpoints.CapaStatusOf(capas.Select(c => c.Status ?? IssueCapaStatus.Open).ToList()), r.Closure, IssueClosureEndpoints.SignOffs(r.Closure, settings),
        IssueStatus.IsActive(r.Status) ? IssueClosureEndpoints.Blockers(r, investigations, rootCause, capas, settings) : [], r.ClosedAt,
        r.ClosedAt is { } closed && r.CreatedAt is { } opened ? IssueTimes.Duration(closed - opened) : null);

    /// <summary>The same asset (its id, else what is written before the brackets) with the same kind of problem.</summary>
    public static string KeyOf(string asset, string? assetId, string category) =>
        $"{(assetId ?? asset.Split(" (")[0]).Trim().ToLowerInvariant()}|{category.Trim().ToLowerInvariant()}";

    /// <summary>
    /// Counts the records since <paramref name="doneAt"/> (at most 90 days) against as many days before. Null when not done
    /// yet or no asset is known; the effectiveness waits for the observation time, unless the problem came back sooner.
    /// </summary>
    public static IssueRecurrence? Recurrence(IssueRecord record, IReadOnlyList<IssueOccurrence>? occurrences, DateTime? doneAt, DateTime now, int observationDays)
    {
        if (occurrences is null || doneAt is not { } done) return null;
        var length = TimeSpan.FromDays(Math.Clamp((now - done).TotalDays, Math.Min(observationDays, 90), 90));
        var after = occurrences.Count(o => o.Id != record.Id && o.At > done && o.At <= done + length);
        var before = 1 + occurrences.Count(o => o.Id != record.Id && o.At <= done && o.At > done - length);
        var measured = after > 0 || now >= done.AddDays(observationDays);
        return new IssueRecurrence(after, before, measured ? Math.Round(Math.Max(0, 100.0 * (before - after) / before), 1) : null);
    }
}

/// <summary>Names of Master Data › Sites and Locations for the Location list (read only).</summary>
public sealed class IssueLocations(IMongoDatabase database)
{
    public async Task<IReadOnlyList<string>> NamesAsync(string? clientId, CancellationToken cancellationToken)
    {
        var f = Builders<BsonDocument>.Filter;
        var visible = f.Ne("is_deleted", true);
        if (!string.IsNullOrWhiteSpace(clientId)) visible &= f.Eq("client_id", clientId) | f.Eq("client_id", BsonNull.Value);  // null: also those without one
        var names = new List<string>();
        foreach (var (collection, field) in new[] { ("master_sites", "site_name"), ("master_locations", "location_name") })
        {
            names.AddRange((await database.GetCollection<BsonDocument>(collection).Find(visible).Limit(500).ToListAsync(cancellationToken))
                .Select(d => d.TryGetValue(field, out var v) && v.IsString ? v.AsString.Trim() : "").Where(n => n.Length > 0));
        }

        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
