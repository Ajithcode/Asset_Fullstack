using A360.Domain.Erp;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.Repository.Outbox;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

/// <summary>
/// Reports ownership changes to the ERP through Contracts &amp; ERP: queued in the outbox in the same transaction as the
/// approval, then posted to Contracts (POST /api/erp/events), which forwards them to the ERP with retries. The event id
/// is fixed per change, so a resend reaches the ERP once.
/// </summary>
public sealed class ErpHandoff(IMongoClient client, IOutbox outbox, IAssetCatalog assets)
{
    public const string MessageType = "contracts.erp-event";

    public Task InTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken) =>
        MongoTransactions.RunAsync(client, work, cancellationToken);

    public async Task OwnershipChangedAsync(OwnershipChangeRequest change, CancellationToken cancellationToken)
    {
        var asset = (await assets.GetManyAsync([change.AssetId], cancellationToken)).GetValueOrDefault(change.AssetId);
        var key = $"mc-ownership-change:{change.Id}";
        await outbox.EnqueueAsync(MessageType, key, new ErpEvent(
            key,
            ErpEventTypes.OwnershipChanged,
            change.DecidedAt ?? DateTime.UtcNow,
            MovementCustodyIntegration.Module,
            asset?.Code ?? change.AssetId,
            change.ClientId,
            new Dictionary<string, string?>
            {
                ["request_number"] = change.RequestNumber,
                ["asset_tag"] = change.AssetTag ?? asset?.AssetTag,
                ["asset_name"] = change.AssetName ?? asset?.Name,
                ["from_owner"] = change.FromOwner,
                ["from_ownership_type"] = change.FromOwnershipType,
                ["to_owner"] = change.ToOwner,
                ["to_owner_id"] = change.ToOwnerId,
                ["to_ownership_type"] = change.ToOwnershipType,
                ["effective_date"] = change.EffectiveDate.ToString("O"),
                ["reason"] = change.Reason,
                ["approved_by"] = change.DecidedBy
            }), cancellationToken);
    }
}

/// <summary>Posts queued ERP events to Contracts &amp; ERP (HttpClient "Contracts", service token).</summary>
public sealed class ContractsErpHandler(IHttpClientFactory httpClientFactory) : IOutboxHandler
{
    public const string ClientName = "Contracts";

    public string Type => ErpHandoff.MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/erp/events")
        {
            Content = JsonContent.Create(message.PayloadAs<ErpEvent>())
        };
        request.Headers.Add("Idempotency-Key", message.Id);
        using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Contracts & ERP answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }
}
