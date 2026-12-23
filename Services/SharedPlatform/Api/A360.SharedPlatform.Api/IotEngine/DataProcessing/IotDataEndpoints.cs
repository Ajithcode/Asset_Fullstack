using A360.Security;

namespace A360.SharedPlatform.Api.IotEngine.DataProcessing;

/// <summary>
/// Data Processing: the ingest endpoint devices push to (connection key, no sign-in), and for signed-in people with view
/// permission the processed readings, aggregates, set-aside messages and pipeline figures.
/// </summary>
public static class IotDataEndpoints
{
    private static readonly string[] Intervals = ["minute", "hour", "day"];

    public static void MapIotDataEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost(IotConnectionEndpoints.IngestPath, IngestAsync).WithTags("IoT Engine · Data Processing").WithName("IngestIotMessages");

        var readings = routes.MapGroup("/api/iot-engine/readings").WithTags("IoT Engine · Data Processing");
        readings.MapGet("", SearchAsync).WithName("GetIotReadings");
        readings.MapGet("/aggregate", AggregateAsync).WithName("GetIotReadingAggregate");
        readings.MapGet("/{id}", GetAsync).WithName("GetIotReading");

        routes.MapGet("/api/iot-engine/rejections", RejectionsAsync).WithTags("IoT Engine · Data Processing").WithName("GetIotRejections");
        routes.MapGet("/api/iot-engine/processing/summary", SummaryAsync).WithTags("IoT Engine · Data Processing").WithName("GetIotProcessingSummary");
    }

    /// <summary>
    /// Device messages, one or a batch, with the connection key in the X-IoT-Key header. Answers 200 with what was
    /// accepted, duplicated (same message id again) and rejected (with reasons; sending those again won't help).
    /// </summary>
    private static async Task<IResult> IngestAsync(HttpContext context, IotIngestRequest request, IotIngestService ingest, CancellationToken cancellationToken)
    {
        try
        {
            var key = context.Request.Headers[IotEngineSettings.KeyHeader].ToString();
            return Results.Ok(await ingest.IngestAsync(key, request, cancellationToken, IotIngestGuard.IsSecure(context)));
        }
        catch (PlatformException refusal)
        {
            if (refusal.StatusCode == StatusCodes.Status429TooManyRequests) context.Response.Headers.RetryAfter = "60";
            return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
        }
    }

    /// <summary>Data Distribution › API / Data Feeds may be paused.</summary>
    private static async Task RequireOpenAsync(IotSettingsService settings, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (!(await settings.GetAsync(caller.ClientId, cancellationToken)).Processing.ApiOutput)
            throw PlatformException.Conflict("Reading queries are paused (Data Processing › Data Distribution).");
    }

    private static Task<IResult> SearchAsync(
        string? deviceId, string? metric, DateTime? from, DateTime? to, int? limit, HttpContext context, IotDeviceRepository devices,
        IotReadingRepository readings, IotSettingsService settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await RequireOpenAsync(settings, caller, cancellationToken);
            if (string.IsNullOrWhiteSpace(deviceId) || await devices.GetVisibleAsync(deviceId, caller.ClientId, cancellationToken) is not { } device)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["DeviceId"] = ["Choose a device"] });
            }

            return Results.Ok(await readings.SearchAsync(
                new IotReadingQuery(caller.ClientId, device.Id, metric, from?.ToUniversalTime(), to?.ToUniversalTime(), limit ?? 500), cancellationToken));
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IotReadingRepository readings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await readings.GetAsync(id, caller.ClientId, cancellationToken) is { } reading ? Results.Ok(reading) : Results.NotFound(), A360Actions.View);

    /// <summary>Min / max / average / last per minute, hour or day (default: hour; last 24 hours).</summary>
    private static Task<IResult> AggregateAsync(
        string? deviceId, string? metric, DateTime? from, DateTime? to, string? interval, HttpContext context, IotDeviceRepository devices,
        IotReadingRepository readings, IotSettingsService settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await RequireOpenAsync(settings, caller, cancellationToken);
            var errors = new IotErrors();
            var device = string.IsNullOrWhiteSpace(deviceId) ? null : await devices.GetVisibleAsync(deviceId, caller.ClientId, cancellationToken);
            if (device is null) errors.Add("DeviceId", "Choose a device");
            if (!IotText.IsMetricKey(metric)) errors.Add("Metric", "Choose a metric");
            var unit = (interval ?? "hour").Trim().ToLowerInvariant();
            if (!Intervals.Contains(unit)) errors.Add("Interval", "Interval is minute, hour or day");
            var end = to?.ToUniversalTime() ?? DateTime.UtcNow;
            var start = from?.ToUniversalTime() ?? end.AddHours(-24);
            if (start >= end) errors.Add("From", "From is before To");
            else if (unit == "minute" && end - start > TimeSpan.FromDays(3)) errors.Add("From", "By minute: at most 3 days");
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var declared = device!.Metrics.FirstOrDefault(m => m.Key.Equals(metric, StringComparison.OrdinalIgnoreCase));
            var buckets = await readings.AggregateAsync(caller.ClientId, device.Id, declared?.Key ?? metric!, start, end, unit, cancellationToken);
            return Results.Ok(new { DeviceId = device.Id, device.Number, Metric = declared?.Key ?? metric, declared?.Unit, Interval = unit, From = start, To = end, Buckets = buckets });
        }, A360Actions.View);

    private static Task<IResult> RejectionsAsync(
        string? connectionId, string? reason, string? deviceKey, int? limit, HttpContext context, IotRejectionRepository rejections,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await rejections.SearchAsync(new IotRejectionQuery(caller.ClientId, connectionId, reason, deviceKey, limit ?? 200), cancellationToken)),
            A360Actions.View);

    /// <summary>The pipeline at a glance: devices, traffic per connection, readings per hour, rejections by reason, open events.</summary>
    private static Task<IResult> SummaryAsync(
        int? hours, HttpContext context, IotDeviceRepository devices, IotConnectionRepository connections, IotReadingRepository readings,
        IotRejectionRepository rejections, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var since = DateTime.UtcNow.AddHours(-Math.Clamp(hours ?? 24, 1, 24 * 14));
            return Results.Ok(new
            {
                Since = since,
                Devices = await devices.CountsAsync(caller.ClientId, cancellationToken),
                Connections = (await connections.SearchAsync(caller.ClientId, null, null, null, cancellationToken))
                    .Select(c => new { c.Id, c.Code, c.Name, c.Status, c.LastMessageAt, c.MessagesAccepted, c.MessagesRejected }),
                ReadingsPerHour = await readings.ThroughputAsync(caller.ClientId, since, cancellationToken),
                RejectionsByReason = await rejections.CountByReasonAsync(caller.ClientId, since, cancellationToken),
                OpenEventsBySeverity = await events.CountBySeverityAsync(caller.ClientId, null, cancellationToken)
            });
        }, A360Actions.View);
}
