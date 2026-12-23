using System.Text.Json.Nodes;
using A360.Repository.Outbox;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>
/// One queue of the engine: what waits, what failed, what is held for a person, and how fast it empties. Published counts
/// what went through (alerts and records: in all; ERP postings: the last 30 days).
/// </summary>
public sealed record BrokerChannel(
    string Id, string Name, string Kind, long Waiting, long Failed, long Held, double RatePerMinute, int Consumers, string Consumer, long Published, DateTime? OldestWaitingAt,
    string? LastError, bool CanPublish, string? Note);

public sealed record BrokerResult(int Done, int Failed, string Message);

/// <summary>
/// Message Broker tab: the engine's own queues. "alerts": failures on their way to the Notification Engine; "erp:{id}":
/// documents waiting for an ERP; "sync:{id}": changed records waiting to be sent by a sync job.
/// </summary>
public sealed class IntegrationBroker(
    IMongoDatabase database, ErpConnectorRepository connectors, ErpPostingRepository postings, ErpPostingService erp, SyncJobRepository jobs, SyncRecordRepository records,
    SyncService sync, IntegrationNotifier notifier, IntegrationEngineSettings settings, TimeProvider? clock = null)
{
    public const string Alerts = "alerts";
    public const int Batch = 50;

    private readonly IMongoCollection<OutboxMessage> _outbox = database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName);

    private static FilterDefinitionBuilder<OutboxMessage> F => Builders<OutboxMessage>.Filter;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    private static FilterDefinition<OutboxMessage> AlertsOf(string? clientId)
    {
        var query = F.Eq(m => m.Type, IntegrationNotificationEngineHandler.MessageType);
        return clientId is null ? query : query & F.Eq("payload.ClientId", clientId);
    }

    public async Task<List<BrokerChannel>> ChannelsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var hourAgo = Now().AddHours(-1);
        static double PerMinute(long count) => Math.Round(count / 60.0, 1);
        var alerts = AlertsOf(clientId);
        Task<long> CountAsync(FilterDefinition<OutboxMessage> more) => _outbox.CountDocumentsAsync(alerts & more, cancellationToken: cancellationToken);
        var oldest = await _outbox.Find(alerts & F.Eq(m => m.Status, OutboxStatus.Pending)).SortBy(m => m.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        var broken = await _outbox.Find(alerts & F.Ne(m => m.Status, OutboxStatus.Done) & F.Ne(m => m.LastError, null)).SortByDescending(m => m.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        var on = settings.NotificationsEnabled && settings.PublishToNotificationEngine;
        var result = new List<BrokerChannel>
        {
            new(Alerts, "integration.alerts", "Topic", await CountAsync(F.Eq(m => m.Status, OutboxStatus.Pending)), await CountAsync(F.Eq(m => m.Status, OutboxStatus.Failed)), 0,
                PerMinute(await CountAsync(F.Eq(m => m.Status, OutboxStatus.Done) & F.Gte(m => m.ProcessedAt, hourAgo))), on ? 1 : 0, "Notification Engine",
                await CountAsync(F.Eq(m => m.Status, OutboxStatus.Done)), oldest?.CreatedAt, broken?.LastError, on, on ? null : "Alerts are switched off in the service's configuration.")
        };

        var stats = (await postings.StatsByConnectorAsync(clientId, Now().AddDays(-30), cancellationToken)).ToDictionary(s => s.ConnectorId);
        foreach (var connector in await connectors.SearchAsync(clientId, null, null, cancellationToken))
        {
            stats.TryGetValue(connector.Id, out var s);
            var active = connector.Status == ErpConnectorStatus.Active;
            var failed = s?.Failed > 0
                ? (await postings.SearchAsync(new ErpPostingQuery(clientId, ConnectorId: connector.Id, Status: ErpPostingStatus.Failed, Limit: 1), cancellationToken)).FirstOrDefault() : null;
            result.Add(new BrokerChannel($"erp:{connector.Id}", $"erp.postings.{connector.Code.ToLowerInvariant()}", "Queue", s?.Pending ?? 0, s?.Failed ?? 0, 0,
                PerMinute(await postings.CountPostedSinceAsync(connector.Id, hourAgo, cancellationToken)), active ? 1 : 0, connector.Name, s?.Posted ?? 0, null, failed?.LastError, false,
                "Documents come from the modules that own them."));
        }

        var sending = (await jobs.SearchAsync(clientId, null, null, null, null, cancellationToken)).Where(j => IntegrationDirections.SendsOut(j.Direction)).ToList();
        var queues = (await records.QueuesAsync(sending.Select(j => j.Id).ToList(), hourAgo, cancellationToken)).ToDictionary(q => q.JobId);
        foreach (var job in sending)
        {
            queues.TryGetValue(job.Id, out var q);
            var failed = q?.Failed > 0
                ? (await records.SearchAsync(new SyncRecordQuery(job.Id, OutboundStatus: SyncOutboundStatus.Failed, Limit: 1), cancellationToken)).FirstOrDefault() : null;
            var missing = SyncJobSetup.Missing(job);
            result.Add(new BrokerChannel($"sync:{job.Id}", $"sync.outbound.{job.Code.ToLowerInvariant()}", "Queue", q?.Pending ?? 0, q?.Failed ?? 0, q?.Conflicts ?? 0,
                PerMinute(q?.SentSince ?? 0), job.Status == SyncJobStatus.Active && missing.Count == 0 ? 1 : 0, job.Name, q?.SentInAll ?? 0, q?.OldestPendingAt, failed?.OutboundError,
                job.Fields.Count > 0, missing.Count > 0 ? $"Needs {IntegrationText.Join(missing)}." : job.Status != SyncJobStatus.Active ? "The job is paused." : null));
        }

        return result;
    }

    private async Task<SyncJob> JobAsync(string id, string? clientId, CancellationToken cancellationToken) =>
        await jobs.GetVisibleAsync(id, clientId, cancellationToken) is { } job && IntegrationDirections.SendsOut(job.Direction) ? job : throw PlatformException.NotFound("Queue not found.");

    private async Task<ErpConnector> ConnectorAsync(string id, string? clientId, CancellationToken cancellationToken) =>
        await connectors.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Queue not found.");

    private static (string Kind, string Id) Split(string channel) =>
        channel == Alerts ? (Alerts, "") : channel.Split(':', 2) is ["erp" or "sync", { Length: > 0 }] parts ? (parts[0], parts[1]) : throw PlatformException.NotFound("Queue not found.");

    /// <summary>Puts something in a queue: a test alert (text), or records (a JSON object or list) for a sync job to send.</summary>
    public async Task<BrokerResult> PublishAsync(string channel, JsonNode? payload, string? clientId, string? tenantId, string actor, CancellationToken cancellationToken)
    {
        var (kind, id) = Split(channel);
        switch (kind)
        {
            case Alerts:
                if (!settings.NotificationsEnabled || !settings.PublishToNotificationEngine) throw PlatformException.Conflict("Alerts are switched off in the service's configuration.");
                var text = payload is JsonValue ? IntegrationJson.Text(payload) : payload?.ToJsonString();
                if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw PlatformException.Invalid("Write the alert's text (at most 2000 characters).");
                await notifier.TestAsync(text.Trim(), actor, clientId, tenantId, Now(), cancellationToken);
                return new BrokerResult(1, 0, "Test alert queued.");
            case "erp":
                await ConnectorAsync(id, clientId, cancellationToken);
                throw PlatformException.Conflict("ERP documents come from the module that owns them; they can't be published by hand.");
            default:
                var job = await JobAsync(id, clientId, cancellationToken);
                IReadOnlyList<JsonNode?> items = payload switch { JsonArray list => [.. list], JsonObject one => [one], _ => [] };
                if (items.Count is 0 or > 1000 || items.Any(i => i is not JsonObject)) throw PlatformException.Invalid("Send a record as a JSON object, or a list of 1 to 1000 records.");
                if (job.Fields.Count == 0) throw PlatformException.Conflict($"{job.Name} has no field mapping yet.");
                var staged = await sync.StageAsync(job, items, cancellationToken);
                var added = staged.Created + staged.Updated;
                if (job.RealTime && added > 0 && SyncJobSetup.Runnable(job)) await sync.RunNowAsync(job.Id, clientId, actor, cancellationToken);
                return new BrokerResult(added, staged.Failed,
                    $"{added} record(s) queued{(staged.Unchanged > 0 ? $", {staged.Unchanged} already there" : "")}{(staged.Failed > 0 ? $", {staged.Failed} refused: {staged.Errors[0].Message}" : "")}.");
        }
    }

    /// <summary>Failed messages go back in the queue.</summary>
    public async Task<BrokerResult> RetryAsync(string channel, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var (kind, id) = Split(channel);
        long count;
        if (kind == Alerts)
        {
            count = (await _outbox.UpdateManyAsync(AlertsOf(clientId) & F.Eq(m => m.Status, OutboxStatus.Failed),
                Builders<OutboxMessage>.Update.Set(m => m.Status, OutboxStatus.Pending).Set(m => m.Attempts, 0).Set(m => m.NextAttemptAt, Now()), cancellationToken: cancellationToken)).ModifiedCount;
        }
        else if (kind == "erp")
        {
            var connector = await ConnectorAsync(id, clientId, cancellationToken);
            var failed = await postings.SearchAsync(new ErpPostingQuery(clientId, ConnectorId: connector.Id, Status: ErpPostingStatus.Failed, Limit: 1000), cancellationToken);
            foreach (var posting in failed) await erp.RetryAsync(posting.Id, clientId, actor, cancellationToken);
            count = failed.Count;
        }
        else
        {
            count = await records.RequeueFailedAsync((await JobAsync(id, clientId, cancellationToken)).Id, cancellationToken);
        }

        return count == 0 ? throw PlatformException.Conflict("Nothing in this queue has failed.") : new BrokerResult((int)count, 0, $"{count} message(s) back in the queue.");
    }

    /// <summary>Sends what waits now instead of at the next turn (ERP postings: up to 50 at a time).</summary>
    public async Task<BrokerResult> SendAsync(string channel, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var (kind, id) = Split(channel);
        if (kind == Alerts)
        {
            var waiting = AlertsOf(clientId) & F.Eq(m => m.Status, OutboxStatus.Pending);
            var count = await _outbox.CountDocumentsAsync(waiting, cancellationToken: cancellationToken);
            if (count == 0) throw PlatformException.Conflict("This queue is empty.");
            await _outbox.UpdateManyAsync(waiting, Builders<OutboxMessage>.Update.Min(m => m.NextAttemptAt, Now()), cancellationToken: cancellationToken);
            return new BrokerResult((int)count, 0, $"{count} alert(s) go out in a few seconds.");
        }

        if (kind == "erp")
        {
            var connector = await ConnectorAsync(id, clientId, cancellationToken);
            if (connector.Status != ErpConnectorStatus.Active) throw PlatformException.Conflict($"{connector.Name} is inactive.");
            var waiting = await postings.SearchAsync(new ErpPostingQuery(clientId, ConnectorId: connector.Id, Status: ErpPostingStatus.Pending, Limit: Batch), cancellationToken);
            if (waiting.Count == 0) throw PlatformException.Conflict("This queue is empty.");
            var (done, failed) = (0, 0);
            foreach (var posting in waiting)
            {
                try
                {
                    if ((await erp.PostNowAsync(posting.Id, clientId, actor, cancellationToken)).Status == ErpPostingStatus.Posted) done++;
                    else failed++;
                }
                catch (PlatformException taken) when (taken.StatusCode == StatusCodes.Status409Conflict)
                {
                    // Taken by the worker in the meantime.
                }
            }

            return new BrokerResult(done, failed, $"{done} posted{(failed > 0 ? $", {failed} not accepted" : "")}.");
        }

        var job = await JobAsync(id, clientId, cancellationToken);
        if ((await records.CountAsync(job.Id, cancellationToken)).Pending == 0) throw PlatformException.Conflict("This queue is empty.");
        var run = await sync.RunNowAsync(job.Id, clientId, actor, cancellationToken);
        return new BrokerResult(run.Sent, run.Failed, run.Message ?? $"{run.Sent} sent{(run.Failed > 0 ? $", {run.Failed} failed" : "")}.");
    }
}
