using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;

namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>A push from an outside system.</summary>
public sealed record InboundSyncRequest(string? Job, List<JsonNode?>? Records);

/// <summary>What a push did.</summary>
public sealed record InboundSyncResult(string RunNumber, string Status, int Read, int Created, int Updated, int Unchanged, int Failed, List<SyncRunError> Errors);

/// <summary>
/// Data Sync › Inbound: outside systems push records here with an API key (header X-Integration-Key) instead of a sign-in.
/// The key must be active, not expired, used from an allowed address and allowed to push to the job. Every call is logged.
/// </summary>
public static class SyncInboundEndpoints
{
    public const string InboundPath = "/api/integration-engine/inbound";

    public static void MapSyncInboundEndpoints(this IEndpointRouteBuilder routes) =>
        routes.MapPost(InboundPath, PushAsync).WithTags("Integration Engine · Data Sync").WithName("PushSyncRecords");

    private static async Task<IResult> PushAsync(HttpContext context, InboundSyncRequest request, SyncInboundService inbound, CancellationToken cancellationToken)
    {
        try
        {
            var key = context.Request.Headers[IntegrationEngineSettings.KeyHeader].ToString();
            return Results.Ok(await inbound.PushAsync(key, request, context, cancellationToken));
        }
        catch (PlatformException refusal)
        {
            return Results.Json(new { message = refusal.Message }, statusCode: refusal.StatusCode);
        }
    }
}

/// <summary>Checks an inbound key and hands the pushed records to the job.</summary>
public sealed class SyncInboundService(
    IntegrationApiKeyRepository keys, SyncJobRepository jobs, SyncService sync, IntegrationCallLogRepository logs, IntegrationEngineSettings settings,
    TimeProvider? clock = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<InboundSyncResult> PushAsync(string? rawKey, InboundSyncRequest request, HttpContext? context, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var ip = CallerIp(context);
        IntegrationApiKey? key = null;
        try
        {
            key = string.IsNullOrWhiteSpace(rawKey) ? null : await keys.GetByHashAsync(IntegrationKeys.Hash(rawKey), cancellationToken);
            var now = Now();
            if (key is null || key.Status != IntegrationApiKeyStatus.Active || key.ExpiresAt <= now)
            {
                throw new PlatformException(StatusCodes.Status401Unauthorized, $"Send a valid, active API key in the {IntegrationEngineSettings.KeyHeader} header.");
            }

            if (!IntegrationKeys.IpAllowed(ip, key.AllowedIps)) throw PlatformException.Forbidden($"This key can't be used from {ip?.ToString() ?? "an unknown address"}.");
            var jobCode = IntegrationText.Clean(request.Job);
            if (jobCode is null || !key.JobCodes.Contains(jobCode, StringComparer.OrdinalIgnoreCase)) throw PlatformException.Forbidden($"This key may push only to {IntegrationText.Join(key.JobCodes)}.");
            var job = await jobs.GetByCodeAsync(jobCode, key.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"There is no sync job {jobCode}.");
            if (job.Status != SyncJobStatus.Active) throw PlatformException.Conflict($"{job.Code} is inactive.");
            var items = request.Records ?? [];
            if (items.Count == 0 || items.Count > settings.MaxInboundRecords) throw PlatformException.Invalid($"Send 1 to {settings.MaxInboundRecords} records.");

            await keys.NoteUseAsync(key.Id, now, ip?.ToString(), cancellationToken);
            var run = await sync.IngestAsync(job, items, IntegrationTriggers.Inbound, $"{key.Name} ({key.KeyPrefix}…)", cancellationToken);
            await LogAsync(key, ip, 200, run.Status != SyncRunStatus.Failed, watch.ElapsedMilliseconds, run.Message, run.Number, $"{items.Count} record(s) for {job.Code}",
                $"{run.Created} created, {run.Updated} updated, {run.Unchanged} unchanged, {run.Failed} failed");
            return new InboundSyncResult(run.Number, run.Status!, run.Read, run.Created, run.Updated, run.Unchanged, run.Failed, run.Errors);
        }
        catch (PlatformException refusal)
        {
            await LogAsync(key, ip, refusal.StatusCode, false, watch.ElapsedMilliseconds, refusal.Message, null, IntegrationText.Clean(request.Job), null);
            throw;
        }
    }

    /// <summary>The connection's address; with TrustForwardedFor, the first X-Forwarded-For hop when the connection is a private / loopback proxy.</summary>
    public IPAddress? CallerIp(HttpContext? context)
    {
        var remote = context?.Connection.RemoteIpAddress;
        if (remote is not null && remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (!settings.TrustForwardedFor || remote is null || !(IPAddress.IsLoopback(remote) || IntegrationNetworkGuard.IsPrivate(remote))) return remote;
        var first = context!.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return IPAddress.TryParse(first, out var forwarded) ? forwarded : remote;
    }

    private Task LogAsync(IntegrationApiKey? key, IPAddress? ip, int status, bool success, long ms, string? error, string? reference, string? request, string? response) =>
        logs.AddAsync(new IntegrationCallLog
        {
            ClientId = key?.ClientId, At = Now(), Direction = IntegrationDirections.Inbound, Trigger = IntegrationTriggers.Inbound, Reference = reference,
            SystemCode = key?.SystemCode, ApiKeyPrefix = key?.KeyPrefix, Method = "POST", Url = SyncInboundEndpoints.InboundPath, StatusCode = status, Success = success,
            DurationMs = ms, Error = IntegrationText.Cut(error, 1000), RequestExcerpt = request, ResponseExcerpt = response, IpAddress = ip?.ToString()
        }, CancellationToken.None);
}
