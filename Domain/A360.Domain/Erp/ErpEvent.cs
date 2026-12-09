namespace A360.Domain.Erp;

/// <summary>
/// A change another module reports to the ERP through Contracts &amp; ERP (POST /api/erp/events, service token).
/// <see cref="EventId"/> is the sender's idempotency key: the same id sent again is delivered to the ERP once.
/// </summary>
/// <param name="EventType">See <see cref="ErpEventTypes"/>.</param>
/// <param name="AssetId">Asset registration id (AR000001) when the event is about an asset.</param>
/// <param name="Data">Event fields, flat, as text (e.g. from_owner, to_owner, effective_date).</param>
public sealed record ErpEvent(
    string EventId,
    string EventType,
    DateTime OccurredAt,
    string SourceModule,
    string? AssetId,
    string? ClientId,
    Dictionary<string, string?> Data);

public static class ErpEventTypes
{
    public const string OwnershipChanged = "asset.ownership-changed";
    public const string CostCenterChanged = "asset.cost-center-changed";
    public const string LegalOwnerChanged = "asset.legal-owner-changed";
    public const string ContractChanged = "asset.contract-changed";
}
