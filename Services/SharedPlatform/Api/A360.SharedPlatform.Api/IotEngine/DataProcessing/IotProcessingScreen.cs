using System.Globalization;
using System.Net;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.IntegrationEngine.Shared;

namespace A360.SharedPlatform.Api.IotEngine.DataProcessing;

public static class IotIngestGuard
{
    /// <summary>
    /// The device's call was HTTPS: here, or — when a proxy on our own network passed it on — at the proxy
    /// (X-Forwarded-Proto; from anywhere else that header proves nothing).
    /// </summary>
    public static bool IsSecure(HttpContext context)
    {
        if (context.Request.IsHttps) return true;
        var remote = context.Connection.RemoteIpAddress;
        return remote is not null && (IPAddress.IsLoopback(remote) || IntegrationNetworkGuard.IsPrivate(remote))
               && context.Request.Headers["X-Forwarded-Proto"].ToString().Split(',')[0].Trim().Equals("https", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Fields left out keep their value.</summary>
public sealed record SaveIotProcessingSettingsRequest(
    bool? Normalize = null, bool? Enrich = null, bool? Aggregate = null, bool? QualityChecks = null, bool? StorageOutput = null, bool? ModulesOutput = null, bool? ApiOutput = null,
    int? HotDays = null, int? WarmDays = null, int? ColdDays = null, int? BatchSize = null, int? MaxLatencyMs = null, int? DedupeSeconds = null, bool? DropInvalid = null,
    bool? Backpressure = null);

public sealed record IotStageFigures(string Key, double PerSecond, double? LatencyMs);

/// <summary>Data Processing screen: what the pipeline is doing, the steps and outputs that can be switched, storage and limits.</summary>
public sealed class IotProcessingService(
    IotSettingsService settings, IotEngineSettings service, IotPipelineRepository pipeline, IotRollupRepository rollups, IotReadingRepository readings,
    IotDeviceRepository devices, IotEventRepository events, TimeProvider? clock = null)
{
    private const int RateMinutes = 5;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<object> OverviewAsync(string? clientId, CancellationToken cancellationToken)
    {
        var now = Now();
        var options = (await settings.GetAsync(clientId, cancellationToken)).Processing;
        var minutes = await pipeline.BetweenAsync(clientId, now.AddHours(-48), now.AddMinutes(1), cancellationToken);
        var day = minutes.Where(m => m.Minute >= now.AddHours(-24)).ToList();
        var before = minutes.Where(m => m.Minute < now.AddHours(-24)).ToList();

        // Rates: the last five minutes, the one going on included.
        var from = IotPipelineRepository.MinuteOf(now).AddMinutes(1 - RateMinutes);
        var recent = day.Where(m => m.Minute >= from).ToList();
        var seconds = Math.Max(1, (now - from).TotalSeconds);
        var ingest = recent.Sum(m => m.Received) / seconds;
        var processed = recent.Sum(m => m.Processed) / seconds;
        var refused = recent.Sum(m => m.Rejected) / seconds;

        // Latency: of the last five minutes with traffic, else of the day.
        var timed = recent.Sum(m => m.Received) > 0 ? recent : day;
        double? Latency(Func<IotPipelineMinute, double> stage) => timed.Sum(m => m.Received) is > 0 and var n ? timed.Sum(stage) / n : null;
        static double All(IotPipelineMinute m) => m.IngestMs + m.NormalizeMs + m.EnrichMs + m.ProcessMs + m.DistributeMs;
        double? latencyBefore = before.Sum(m => m.Received) is > 0 and var b ? before.Sum(All) / b : null;
        double? latencyDay = day.Sum(m => m.Received) is > 0 and var d ? day.Sum(All) / d : null;
        var latency = Latency(All);

        var received24h = day.Sum(m => m.Received);
        var processed24h = day.Sum(m => m.Processed);
        var rejected24h = day.Sum(m => m.Rejected);
        var reasons = new List<string>();
        if (!options.StorageOutput) reasons.Add("Time-series Storage is paused");
        if (!options.ModulesOutput) reasons.Add("Platform Modules is paused");
        if (!options.ApiOutput) reasons.Add("API / Data Feeds is paused");
        if (!options.Normalize) reasons.Add("Data Normalization is bypassed");
        if (!options.Enrich) reasons.Add("Enrichment is bypassed");
        if (!options.Aggregate) reasons.Add("Aggregation is bypassed");
        if (!options.QualityChecks) reasons.Add("Data Quality Checks are bypassed");
        if (latency > options.MaxLatencyMs) reasons.Add($"Processing takes {latency:0} ms, over the limit of {options.MaxLatencyMs} ms");
        if (received24h > 0 && rejected24h * 20 > received24h) reasons.Add($"{100.0 * rejected24h / received24h:0.#} % of messages were refused in the last 24 hours");

        var series = Enumerable.Range(0, 12).Select(i =>
        {
            var start = IotPipelineRepository.MinuteOf(now).AddMinutes(1 - 5 * (12 - i));
            var part = day.Where(m => m.Minute >= start && m.Minute < start.AddMinutes(5)).ToList();
            var span = Math.Max(1, (Min(now, start.AddMinutes(5)) - start).TotalSeconds);
            return new { At = start, Received = Rate(part.Sum(m => m.Received) / span), Processed = Rate(part.Sum(m => m.Processed) / span) };
        });
        return new
        {
            AsOf = now,
            Received24h = received24h, Processed24h = processed24h, Rejected24h = rejected24h, Duplicates24h = day.Sum(m => m.Duplicates),
            IngestPerSecond = Rate(ingest), ProcessedPerSecond = Rate(processed),
            ReceivedChangePercent = Change(received24h, before.Sum(m => m.Received)), ProcessedChangePercent = Change(processed24h, before.Sum(m => m.Processed)),
            LatencyMs = Ms(latency), LatencyChangePercent = latencyDay is { } l && latencyBefore is { } lb ? Change(l, lb) : null,
            Health = received24h == 0 && reasons.Count == 0 ? "No traffic" : reasons.Count == 0 ? "Healthy" : "Degraded", Reasons = reasons,
            Stages = new[]
            {
                new IotStageFigures("ingest", Rate(ingest), Ms(Latency(m => m.IngestMs))), new IotStageFigures("normalize", Rate(ingest - refused), Ms(Latency(m => m.NormalizeMs))),
                new IotStageFigures("enrich", Rate(ingest - refused), Ms(Latency(m => m.EnrichMs))), new IotStageFigures("process", Rate(processed), Ms(Latency(m => m.ProcessMs))),
                new IotStageFigures("distribute", Rate(processed), Ms(Latency(m => m.DistributeMs)))
            },
            Series = series,
            Definitions = new
            {
                Rates = "Messages per second over the last 5 minutes", Change = "Last 24 hours against the 24 hours before",
                Latency = "Time from a batch arriving to it being saved and checked against the rules"
            }
        };
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    private static double Rate(double perSecond) => Math.Round(Math.Max(0, perSecond), perSecond < 10 ? 2 : 0);

    private static double? Ms(double? value) => value is { } v ? Math.Round(v, v < 10 ? 2 : 0) : null;

    private static double? Change(double now, double before) => before > 0 ? Math.Round(100 * (now - before) / before, 1) : null;

    /// <summary>Metrics of the last hour over all devices.</summary>
    public async Task<object> WindowsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var now = Now();
        var names = (await devices.MetricsAsync(clientId, cancellationToken)).ToDictionary(m => m.Key, m => m.Name, StringComparer.OrdinalIgnoreCase);
        return (await readings.WindowAsync(clientId, now.AddHours(-1), now.AddMinutes(service.MaxClockSkewMinutes), cancellationToken)).Select(w => new
        {
            w.Metric, Name = names.GetValueOrDefault(w.Metric, w.Metric), w.Unit, Window = "Last hour", Average = Math.Round(w.Average, 2), Highest = Math.Round(w.Highest, 2), w.Devices
        });
    }

    public async Task<object> SettingsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var client = await settings.GetAsync(clientId, cancellationToken);
        var p = client.Processing;
        var since = Now().AddHours(-24);
        var day = await pipeline.BetweenAsync(clientId, since, Now().AddMinutes(1), cancellationToken);
        var (_, raised) = await events.PageAsync(new IotEventQuery(clientId, From: since), 0, 1, cancellationToken);
        var hot = await rollups.StoredAsync(IotReadingRepository.CollectionName, clientId, cancellationToken);
        var warm = await rollups.StoredAsync(IotRollupRepository.Hours, clientId, cancellationToken);
        var cold = await rollups.StoredAsync(IotRollupRepository.Days, clientId, cancellationToken);
        return new
        {
            Transformations = new object[]
            {
                new { Key = "parse", Name = "Parsing & Validation", Detail = "", Enabled = true, Required = true },
                new { Key = "normalize", Name = "Data Normalization", Detail = "(Units, Format)", Enabled = p.Normalize, Required = false },
                new { Key = "enrich", Name = "Enrichment", Detail = "(Asset, Location)", Enabled = p.Enrich, Required = false },
                new { Key = "aggregate", Name = "Aggregation", Detail = "(Hourly, Daily)", Enabled = p.Aggregate, Required = false },
                new { Key = "qualityChecks", Name = "Data Quality Checks", Detail = "(Duplicate, Bounds)", Enabled = p.QualityChecks, Required = false }
            },
            Outputs = new object[]
            {
                new { Key = "storageOutput", Icon = "storage", Name = "Time-series Storage", Detail = $"{day.Sum(m => m.Processed).ToString("N0", CultureInfo.InvariantCulture)} readings in 24 h", Active = p.StorageOutput, Available = true },
                new { Key = "modulesOutput", Icon = "modules", Name = "Platform Modules", Detail = $"Notifications, incidents and work order requests · {raised.ToString("N0", CultureInfo.InvariantCulture)} events in 24 h", Active = p.ModulesOutput, Available = true },
                new { Key = "apiOutput", Icon = "api", Name = "API / Data Feeds", Detail = "Reading queries over REST", Active = p.ApiOutput, Available = true },
                new { Key = "external", Icon = "external", Name = "External Systems", Detail = "None connected; they can read through the API", Active = false, Available = false }
            },
            Tiers = new object[]
            {
                new { Key = "hotDays", Tier = "Hot", Store = "Every reading", Days = Hot(p), hot.Records, hot.Bytes, Options = Up(service.ReadingRetentionDays, 1, 7, 30, 90, 365, service.ReadingRetentionDays) },
                new { Key = "warmDays", Tier = "Warm", Store = "Hourly roll-ups", Days = p.WarmDays, warm.Records, warm.Bytes, Options = Up(3650, 30, 90, 365, 730, 1095) },
                new { Key = "coldDays", Tier = "Cold", Store = "Daily roll-ups", Days = p.ColdDays, cold.Records, cold.Bytes, Options = Up(3650, 365, 1095, 1825, 2555, 3650) }
            },
            Settings = new { BatchSize = p.BatchSize ?? service.MaxBatchSize, p.MaxLatencyMs, p.DedupeSeconds, p.DropInvalid, p.Backpressure },
            Limits = new { service.MaxBatchSize, service.MaxMessagesPerMinute, service.ReadingRetentionDays, DedupeOptions = new[] { 0, 10, 30, 60, 300 } },
            client.UpdatedAt, client.UpdatedBy
        };
    }

    private static int[] Up(int limit, params int[] days) => days.Where(d => d <= limit).Distinct().Order().ToArray();

    private int Hot(IotProcessingSettings p) => Math.Min(p.HotDays ?? service.ReadingRetentionDays, service.ReadingRetentionDays);

    public IotErrors Apply(IotProcessingSettings p, SaveIotProcessingSettingsRequest r)
    {
        var errors = new IotErrors();
        if (r.HotDays is { } h && (h < 1 || h > service.ReadingRetentionDays)) errors.Add("HotDays", $"1 to {service.ReadingRetentionDays} days");
        if (r.WarmDays is < 1 or > 3650) errors.Add("WarmDays", "1 to 3650 days");
        if (r.ColdDays is < 1 or > 3650) errors.Add("ColdDays", "1 to 3650 days");
        if (errors.Count == 0 && (r.HotDays ?? Hot(p)) > (r.WarmDays ?? p.WarmDays)) errors.Add("WarmDays", "Warm data is kept at least as long as Hot");
        if (errors.Count == 0 && (r.WarmDays ?? p.WarmDays) > (r.ColdDays ?? p.ColdDays)) errors.Add("ColdDays", "Cold data is kept at least as long as Warm");
        if (r.BatchSize is { } size && (size < 1 || size > service.MaxBatchSize)) errors.Add("BatchSize", $"1 to {service.MaxBatchSize} messages");
        if (r.MaxLatencyMs is < 1 or > 600_000) errors.Add("MaxLatencyMs", "1 ms to 10 minutes");
        if (r.DedupeSeconds is < 0 or > 3600) errors.Add("DedupeSeconds", "0 (off) to 3600 seconds");
        if (errors.Count > 0) return errors;
        p.Normalize = r.Normalize ?? p.Normalize;
        p.Enrich = r.Enrich ?? p.Enrich;
        p.Aggregate = r.Aggregate ?? p.Aggregate;
        p.QualityChecks = r.QualityChecks ?? p.QualityChecks;
        p.StorageOutput = r.StorageOutput ?? p.StorageOutput;
        p.ModulesOutput = r.ModulesOutput ?? p.ModulesOutput;
        p.ApiOutput = r.ApiOutput ?? p.ApiOutput;
        p.HotDays = r.HotDays ?? p.HotDays;
        p.WarmDays = r.WarmDays ?? p.WarmDays;
        p.ColdDays = r.ColdDays ?? p.ColdDays;
        p.BatchSize = r.BatchSize ?? p.BatchSize;
        p.MaxLatencyMs = r.MaxLatencyMs ?? p.MaxLatencyMs;
        p.DedupeSeconds = r.DedupeSeconds ?? p.DedupeSeconds;
        p.DropInvalid = r.DropInvalid ?? p.DropInvalid;
        p.Backpressure = r.Backpressure ?? p.Backpressure;
        return errors;
    }
}

public static class IotProcessingScreenEndpoints
{
    public static void MapIotProcessingScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iot-engine/processing").WithTags("IoT Engine · Data Processing");
        group.MapGet("/overview", (HttpContext c, IotProcessingService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.OverviewAsync(caller.ClientId, t)), A360Actions.View)).WithName("GetIotProcessingOverview");
        group.MapGet("/windows", (HttpContext c, IotProcessingService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.WindowsAsync(caller.ClientId, t)), A360Actions.View)).WithName("GetIotProcessingWindows");
        group.MapGet("/settings", (HttpContext c, IotProcessingService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.SettingsAsync(caller.ClientId, t)), A360Actions.View)).WithName("GetIotProcessingSettings");
        group.MapPut("/settings", SaveAsync).WithName("SaveIotProcessingSettings");
    }

    private static Task<IResult> SaveAsync(
        SaveIotProcessingSettingsRequest request, HttpContext context, IotProcessingService service, IotSettingsService settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var current = await settings.GetAsync(caller.ClientId, cancellationToken);
            if (service.Apply(current.Processing, request) is { Count: > 0 } errors) return Results.ValidationProblem(errors);
            await settings.SaveForAsync(current, caller, cancellationToken);
            await eventLogger.LogAsync("IotSettings", current.Id, "IoT data processing settings", "Updated", cancellationToken);
            return Results.Ok(await service.SettingsAsync(caller.ClientId, cancellationToken));
        }, A360Actions.Edit);
}
