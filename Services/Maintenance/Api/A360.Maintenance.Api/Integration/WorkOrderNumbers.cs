using System.Text.RegularExpressions;
using A360.Repository.Sequences;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Maintenance.Api.Integration;

/// <summary>
/// Work order numbers when the caller sends none: the client's Administration numbering sequence, else WO-yyyy-nnn
/// continuing after the highest number of the year already used (also by hand-entered or seeded work orders).
/// </summary>
public sealed class WorkOrderNumbers(IMongoDatabase database, INumberingService numbering)
{
    public const string Module = "Maintenance";
    public const string RecordType = "Work Order";

    public async Task<string> NextAsync(string? clientId, DateTime now, CancellationToken cancellationToken)
    {
        var year = now.Year;
        var counter = $"maintenance_work_order_number_{year}";
        await CatchUpAsync(counter, year, cancellationToken);
        return await numbering.NextAsync(Module, RecordType, new NumberingDefault(counter, next => $"WO-{year}-{next:000}"), clientId, cancellationToken);
    }

    /// <summary>Raises the counter to the highest WO-yyyy-n in use, so a generated number never repeats an existing one.</summary>
    private async Task CatchUpAsync(string counter, int year, CancellationToken cancellationToken)
    {
        var prefix = $"WO-{year}-";
        var used = await database.GetCollection<BsonDocument>("work_orders")
            .Find(Builders<BsonDocument>.Filter.Regex("work_order_id", new BsonRegularExpression("^" + Regex.Escape(prefix) + @"\d+$")))
            .Project(Builders<BsonDocument>.Projection.Include("work_order_id"))
            .ToListAsync(cancellationToken);
        var highest = used
            .Select(document => long.TryParse(document["work_order_id"].AsString[prefix.Length..], out var number) ? number : 0)
            .DefaultIfEmpty(0)
            .Max();
        if (highest > 0)
        {
            await database.GetCollection<BsonDocument>(MongoSequenceGenerator.CollectionName).UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", counter),
                Builders<BsonDocument>.Update.Max("seq", highest),
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
        }
    }
}
