using MongoDB.Bson;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// What a stock document can be raised for, read from the modules that own it: open projects (WIP), open work orders
/// (Maintenance) and people (User Accounts). Read only.
/// </summary>
public sealed class WorkSources(IMongoDatabase database)
{
    private const int Most = 500;
    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;
    private static readonly string[] Done = ["Completed", "Closed", "Cancelled", "Canceled", "Rejected"];

    /// <summary>Value and label: "PRJ-0102 – Chiller Upgrade".</summary>
    public async Task<List<Option>> ProjectsAsync(InventoryActor actor, CancellationToken ct) =>
        (await ReadAsync("projects", Filter.Nin("status", Done), actor, ct, "project_code", "project_name"))
            .Select(x => x.Second is null ? x.First : $"{x.First} – {x.Second}").Select(x => new Option(x, x)).ToList();

    /// <summary>Value: the work order number; label: its title.</summary>
    public async Task<List<Option>> WorkOrdersAsync(InventoryActor actor, CancellationToken ct) =>
        (await ReadAsync("work_orders", Filter.Nin("status", Done), actor, ct, "work_order_id", "title")).Select(x => new Option(x.First, x.Second ?? x.First)).ToList();

    /// <summary>Value: the person's name; label: their role.</summary>
    public async Task<List<Option>> PeopleAsync(InventoryActor actor, CancellationToken ct) =>
        (await ReadAsync("Users", Filter.Ne("status", "Inactive"), actor, ct, "user_name", "role_name")).Select(x => new Option(x.First, x.Second ?? "User")).ToList();

    private async Task<List<(string First, string? Second)>> ReadAsync(string collection, FilterDefinition<BsonDocument> filter, InventoryActor actor, CancellationToken ct,
        string first, string second)
    {
        filter &= Filter.Ne("is_deleted", true);
        if (Text.Clean(actor.ClientId) is { } client) filter &= Filter.Eq("client_id", client);
        var rows = await database.GetCollection<BsonDocument>(collection).Find(filter).Sort(Builders<BsonDocument>.Sort.Descending("_id")).Limit(Most)
            .Project(Builders<BsonDocument>.Projection.Include(first).Include(second)).ToListAsync(ct);
        string? Of(BsonDocument row, string name) => row.TryGetValue(name, out var v) && v.IsString ? Text.Clean(v.AsString) : null;
        return rows.Select(r => (First: Of(r, first), Second: Of(r, second))).Where(x => x.First is not null).Select(x => (x.First!, x.Second)).Distinct().ToList();
    }
}
