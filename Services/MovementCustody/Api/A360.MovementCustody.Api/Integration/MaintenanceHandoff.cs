using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Maintenance;
using A360.Repository.Outbox;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

/// <summary>A work order as Maintenance's POST /api/work-orders takes it.</summary>
public sealed record MaintenanceWorkOrderMessage(
    string AssetId, string? AssetName, string WorkType, string Title, string? Description, string Priority, string? Category,
    string Source, string SourceReference, string? Site, string IdempotencyKey, string? CreatedBy, string? ClientId, DateTime? DueDate);

/// <summary>A reading as Maintenance's POST /api/meter-readings takes it.</summary>
public sealed record MaintenanceMeterReadingMessage(
    string AssetId, string? AssetName, string Meter, double Value, string? Unit, DateTime ReadAt, string? RecordedBy,
    string Source, string SourceReference, string? ClientId);

/// <summary>
/// What Movement &amp; Custody tells Maintenance at check-in: a work order when the asset comes back in a condition
/// that needs repair, and the meter readings taken. Saved to the outbox in the check-in's transaction and sent by the
/// outbox worker with retries; Maintenance ignores a resend (idempotency key / source reference).
/// </summary>
public sealed class MaintenanceHandoff(IMongoClient client, IOutbox outbox, MaintenanceIntegrationSettings settings)
{
    public const string WorkOrderMessage = "maintenance.work-order";
    public const string MeterReadingMessage = "maintenance.meter-reading";
    public const string Source = "Movement & Custody";

    public Task InTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken) =>
        MongoTransactions.RunAsync(client, work, cancellationToken);

    /// <summary>Queues the messages for a check-in; run it inside the check-in's transaction.</summary>
    public async Task AfterCheckInAsync(
        AssetCheckOut transaction, IReadOnlyList<MeterReadingInput> meters, string actor, CancellationToken cancellationToken)
    {
        var asset = transaction.AssetTag ?? transaction.AssetCode ?? transaction.AssetId;
        var at = transaction.CheckedInAt ?? DateTime.UtcNow;

        if (settings.OpensWorkOrder(transaction.ConditionIn))
        {
            var key = $"mc-check-in:{transaction.Id}";
            await outbox.EnqueueAsync(WorkOrderMessage, key, new MaintenanceWorkOrderMessage(
                asset,
                transaction.AssetName,
                settings.WorkOrderType,
                $"Returned {transaction.ConditionIn!.ToLowerInvariant()}: {transaction.AssetCode ?? asset}{(transaction.AssetName is null ? "" : $" · {transaction.AssetName}")}",
                $"Checked in {transaction.ConditionIn} on {at:dd MMM yyyy HH:mm} UTC ({transaction.TransactionNumber}), returned by "
                + $"{transaction.ReturnedBy ?? transaction.CheckedOutTo.CustodianName}. {transaction.CheckInRemarks}".Trim(),
                settings.WorkOrderPriority,
                settings.WorkOrderCategory,
                Source,
                transaction.TransactionNumber,
                transaction.ReturnLocation?.Name,
                key,
                actor,
                transaction.ClientId,
                null), cancellationToken);
        }

        foreach (var reading in meters)
        {
            var meter = reading.Meter!.Trim();
            await outbox.EnqueueAsync(MeterReadingMessage, $"mc-meter:{transaction.Id}:{meter.ToLowerInvariant()}",
                new MaintenanceMeterReadingMessage(asset, transaction.AssetName, meter, reading.Value!.Value, reading.Unit?.Trim(), at, actor,
                    Source, $"{transaction.TransactionNumber}:{meter}", transaction.ClientId), cancellationToken);
        }
    }
}

/// <summary>Sends outbox messages to Maintenance (HttpClient "Maintenance", service token).</summary>
public sealed class MaintenanceOutboxHandler(IHttpClientFactory httpClientFactory, string type) : IOutboxHandler
{
    public const string ClientName = "Maintenance";

    public string Type { get; } = type;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(ClientName);
        object payload = Type == MaintenanceHandoff.WorkOrderMessage
            ? message.PayloadAs<MaintenanceWorkOrderMessage>()
            : message.PayloadAs<MaintenanceMeterReadingMessage>();
        using var request = new HttpRequestMessage(HttpMethod.Post,
            Type == MaintenanceHandoff.WorkOrderMessage ? "api/work-orders" : "api/meter-readings")
        {
            Content = JsonContent.Create(payload, payload.GetType())
        };
        request.Headers.Add("Idempotency-Key", message.Id);

        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Maintenance answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }
}
