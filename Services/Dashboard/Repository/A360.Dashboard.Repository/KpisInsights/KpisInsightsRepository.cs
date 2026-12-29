using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.KpisInsights;

public sealed class KpisInsightsRepository(IMongoDatabase database) : IKpisInsightsRepository
{
    public const string ProductionCollection = "production_records";
    public const string SparePartCollection = "spare_parts";

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<KpiProductionRun>> GetProductionRunsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, ProductionCollection,
            Visible(clientId) & F.Nin("status", new[] { "Cancelled", "Canceled" }) & (F.Gte("started_at", sinceUtc) | F.Gte("planned_start", sinceUtc) | F.Gte("created_at", sinceUtc)),
            ["asset_id", "status", "started_at", "ended_at", "planned_start", "created_at", "planned_qty", "actual_qty", "reject_qty", "downtime_minutes"], cancellationToken);
        return rows
            .Select(d => (Row: d, Date: Date(d, "started_at") ?? Date(d, "planned_start") ?? Date(d, "created_at")))
            .Where(x => x.Date is not null)
            .Select(x => new KpiProductionRun(
                Text(x.Row, "asset_id"), x.Date!.Value, Date(x.Row, "started_at"), Date(x.Row, "ended_at"),
                Text(x.Row, "status")?.Replace("-", " ").Replace("_", " ").Replace(" ", "").Equals("InProgress", StringComparison.OrdinalIgnoreCase) == true,
                Number(x.Row, "planned_qty") ?? 0, Number(x.Row, "actual_qty") ?? 0, Number(x.Row, "reject_qty") ?? 0, Number(x.Row, "downtime_minutes") ?? 0))
            .ToList();
    }

    public async Task<KpiStock> GetStockAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, SparePartCollection, Visible(clientId), ["quantity_in_stock", "minimum_stock_level"], cancellationToken);
        return new KpiStock(rows.Count, rows.Count(d => (Number(d, "quantity_in_stock") ?? 0) > (Number(d, "minimum_stock_level") ?? 0)));
    }
}
