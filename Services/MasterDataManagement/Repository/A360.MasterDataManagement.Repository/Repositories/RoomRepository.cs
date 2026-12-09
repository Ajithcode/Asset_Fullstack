using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Repository.Repositories;
using RoomEntity = A360.MasterDataManagement.Domain.Entities.Room;

namespace A360.MasterDataManagement.Repository.Repositories;

public sealed record RoomFilter(string? Search, string? Status, string? SiteId, string? BuildingId, string? FloorId, string? ZoneId, string? ClientId);

public interface IRoomRepository : IMongoRepository<RoomEntity>
{
    Task<IReadOnlyCollection<RoomEntity>> SearchAsync(RoomFilter filter, CancellationToken cancellationToken = default);

    Task<RoomEntity?> GetByCodeAsync(string code, string floorId, CancellationToken cancellationToken = default);
}

public sealed class RoomRepository : MongoRepository<RoomEntity>, IRoomRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "master_rooms";

    public RoomRepository(IMongoDatabase database)
        : base(database.GetCollection<RoomEntity>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<RoomEntity>> SearchAsync(RoomFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<RoomEntity>.Filter;
        var query = builder.Ne(room => room.IsDeleted, true);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= builder.Or(builder.Regex(room => room.Name, pattern), builder.Regex(room => room.Code, pattern));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query &= builder.Regex(room => room.Status, new BsonRegularExpression($"^{Regex.Escape(filter.Status.Trim())}$", "i"));
        }

        if (!string.IsNullOrWhiteSpace(filter.SiteId))
        {
            query &= builder.Eq("site.id", filter.SiteId);
        }

        if (!string.IsNullOrWhiteSpace(filter.BuildingId))
        {
            query &= builder.Eq(room => room.BuildingId, filter.BuildingId);
        }

        if (!string.IsNullOrWhiteSpace(filter.FloorId))
        {
            query &= builder.Eq(room => room.FloorId, filter.FloorId);
        }

        if (!string.IsNullOrWhiteSpace(filter.ZoneId))
        {
            query &= builder.Eq(room => room.ZoneId, filter.ZoneId);
        }

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            query &= builder.Eq(room => room.ClientId, filter.ClientId);
        }

        return await Find(query).SortBy(room => room.BuildingName).ThenBy(room => room.FloorName).ThenBy(room => room.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<RoomEntity?> GetByCodeAsync(string code, string floorId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<RoomEntity>.Filter;
        return await Find(builder.Ne(room => room.IsDeleted, true)
                & builder.Eq(room => room.FloorId, floorId)
                & builder.Regex(room => room.Code, new BsonRegularExpression($"^{Regex.Escape(code.Trim())}$", "i")))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<RoomEntity>(
            Builders<RoomEntity>.IndexKeys.Ascending(room => room.FloorId).Ascending(room => room.Code),
            new CreateIndexOptions { Name = "ix_master_room_floor_code" }), cancellationToken: cancellationToken);
}
