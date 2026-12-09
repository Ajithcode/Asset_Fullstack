using A360.Domain.Entities;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using RoomEntity = A360.MasterDataManagement.Domain.Entities.Room;

namespace A360.MasterDataManagement.Api.Endpoints;

public sealed record SaveRoomRequest(
    string? Name,
    string? Code,
    string? FloorId,
    string? ZoneId,
    string? RoomType,
    string? Description,
    int? Capacity,
    double? Area,
    string? Status,
    string? ClientId,
    string? TenantId);

public sealed record RoomResponse(
    string Id,
    string Name,
    string Code,
    MasterDataReferenceDto? Site,
    string BuildingId,
    string BuildingName,
    string FloorId,
    string FloorName,
    string? ZoneId,
    string? ZoneName,
    string? RoomType,
    string? Description,
    int? Capacity,
    double? Area,
    string? Status,
    string? ClientId)
{
    public static RoomResponse FromEntity(RoomEntity room) => new(
        room.Id, room.Name, room.Code, room.Site is null ? null : new MasterDataReferenceDto(room.Site.Id, room.Site.Name),
        room.BuildingId, room.BuildingName, room.FloorId, room.FloorName, room.ZoneId, room.ZoneName, room.RoomType,
        room.Description, room.Capacity, room.Area, room.Status, room.ClientId);
}

/// <summary>One location level with its id and name.</summary>
public sealed record LocationLevel(string Level, string Id, string Name);

/// <summary>A location and every level above it, e.g. Plant A › Block B › Floor 2 › Line-02 › Store 2.04.</summary>
public sealed record LocationPathResponse(string Level, string Id, IReadOnlyList<LocationLevel> Levels, string Path);

/// <summary>Rooms (the level under floor / zone) and the path of any location in the Site → Room hierarchy.</summary>
public static class RoomEndpoints
{
    private const string EntityType = "Room";
    private static readonly string[] Levels = ["site", "building", "floor", "zone", "room"];

    public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/rooms").WithTags("Rooms");

        group.MapGet("", async (string? search, string? status, string? siteId, string? buildingId, string? floorId, string? zoneId,
                string? clientId, IRoomRepository repository, CancellationToken cancellationToken) =>
            Results.Ok((await repository.SearchAsync(new RoomFilter(search, status, siteId, buildingId, floorId, zoneId, clientId), cancellationToken))
                .Select(RoomResponse.FromEntity)))
            .WithName("GetRooms");

        group.MapGet("/{id}", async (string id, IRoomRepository repository, CancellationToken cancellationToken) =>
            MongoObjectId.IsValid(id) && await repository.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } room
                ? Results.Ok(RoomResponse.FromEntity(room))
                : Results.NotFound())
            .WithName("GetRoomById");

        group.MapPost("", (SaveRoomRequest request, IRoomRepository rooms, IFloorRepository floors, IZoneRepository zones,
                ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            SaveAsync(null, request, rooms, floors, zones, currentUser, eventLogger, cancellationToken)).WithName("CreateRoom");
        group.MapPut("/{id}", (string id, SaveRoomRequest request, IRoomRepository rooms, IFloorRepository floors, IZoneRepository zones,
                ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            SaveAsync(id, request, rooms, floors, zones, currentUser, eventLogger, cancellationToken)).WithName("UpdateRoom");

        group.MapDelete("/{id}", async (string id, IRoomRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger,
                CancellationToken cancellationToken) =>
            {
                if (!MongoObjectId.IsValid(id) || await repository.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false } room)
                {
                    return Results.NotFound();
                }

                room.IsDeleted = true;
                room.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
                room.UpdatedAt = DateTime.UtcNow;
                await repository.UpdateAsync(id, room, cancellationToken);
                await eventLogger.LogAsync(EntityType, room.Id, room.Name, EventAction.Deleted, cancellationToken);
                return Results.NoContent();
            })
            .WithName("DeleteRoom");

        routes.MapGet("/api/master-data/location-path/{level}/{id}", GetPathAsync)
            .WithTags("Rooms")
            .WithName("GetLocationPath");

        return routes;
    }

    private static async Task<IResult> SaveAsync(
        string? id,
        SaveRoomRequest request,
        IRoomRepository rooms,
        IFloorRepository floors,
        IZoneRepository zones,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name)) errors["Name"] = ["Name is required"];
        if (string.IsNullOrWhiteSpace(request.Code)) errors["Code"] = ["Code is required"];
        if (string.IsNullOrWhiteSpace(request.FloorId)) errors["FloorId"] = ["FloorId is required"];
        if (request.Capacity is < 0) errors["Capacity"] = ["Capacity cannot be negative"];
        if (request.Area is < 0) errors["Area"] = ["Area cannot be negative"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        RoomEntity room;
        var user = currentUser.GetCurrentUser();
        if (id is null)
        {
            room = new RoomEntity
            {
                ClientId = request.ClientId?.Trim() ?? user?.ClientId,
                TenantId = request.TenantId?.Trim() ?? user?.TenantId,
                CreatedBy = user?.UserName,
                CreatedAt = DateTime.UtcNow
            };
        }
        else if (!MongoObjectId.IsValid(id) || await rooms.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false } existing)
        {
            return Results.NotFound();
        }
        else
        {
            room = existing;
            room.UpdatedBy = user?.UserName;
            room.UpdatedAt = DateTime.UtcNow;
        }

        // The floor decides building and site; a zone must be on the same floor (or cover its whole building).
        var floor = MongoObjectId.IsValid(request.FloorId) ? await floors.GetByIdAsync(request.FloorId!.Trim(), cancellationToken) : null;
        if (floor is null || floor.IsDeleted)
        {
            return Results.BadRequest(new { message = $"Floor '{request.FloorId}' was not found." });
        }

        room.ZoneId = null;
        room.ZoneName = null;
        if (!string.IsNullOrWhiteSpace(request.ZoneId))
        {
            var zone = MongoObjectId.IsValid(request.ZoneId) ? await zones.GetByIdAsync(request.ZoneId.Trim(), cancellationToken) : null;
            if (zone is null || zone.IsDeleted)
            {
                return Results.BadRequest(new { message = $"Zone '{request.ZoneId}' was not found." });
            }

            if (zone.BuildingId != floor.BuildingId || (zone.FloorId is not null && zone.FloorId != floor.Id))
            {
                return Results.BadRequest(new { message = $"Zone '{zone.Name}' is not on floor '{floor.Name}'." });
            }

            room.ZoneId = zone.Id;
            room.ZoneName = zone.Name;
        }

        room.Name = request.Name!.Trim();
        room.Code = request.Code!.Trim().ToUpperInvariant();
        room.FloorId = floor.Id;
        room.FloorName = floor.Name;
        room.BuildingId = floor.BuildingId;
        room.BuildingName = floor.BuildingName;
        room.Site = floor.Site is null ? null : new MasterDataReference { Id = floor.Site.Id, Name = floor.Site.Name };
        room.RoomType = string.IsNullOrWhiteSpace(request.RoomType) ? null : request.RoomType.Trim();
        room.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        room.Capacity = request.Capacity;
        room.Area = request.Area;
        room.Status = string.IsNullOrWhiteSpace(request.Status) ? MasterDataStatuses.Active : request.Status.Trim();

        if (await rooms.GetByCodeAsync(room.Code, room.FloorId, cancellationToken) is { } same && same.Id != room.Id)
        {
            return Results.Conflict(new { message = $"Floor '{floor.Name}' already has a room with code '{room.Code}'." });
        }

        if (id is null)
        {
            room = await rooms.CreateAsync(room, cancellationToken);
            await eventLogger.LogAsync(EntityType, room.Id, room.Name, EventAction.Created, cancellationToken);
            return Results.Created($"/api/master-data/rooms/{room.Id}", RoomResponse.FromEntity(room));
        }

        await rooms.UpdateAsync(room.Id, room, cancellationToken);
        await eventLogger.LogAsync(EntityType, room.Id, room.Name, EventAction.Updated, cancellationToken);
        return Results.Ok(RoomResponse.FromEntity(room));
    }

    /// <summary>
    /// The path of a location from its site down: level is site, building, floor, zone or room. Names are read now,
    /// so a renamed level shows its current name.
    /// </summary>
    private static async Task<IResult> GetPathAsync(
        string level,
        string id,
        ISiteRepository sites,
        IBuildingRepository buildings,
        IFloorRepository floors,
        IZoneRepository zones,
        IRoomRepository rooms,
        CancellationToken cancellationToken)
    {
        var normalized = Levels.FirstOrDefault(value => string.Equals(value, level, StringComparison.OrdinalIgnoreCase));
        if (normalized is null)
        {
            return Results.BadRequest(new { message = $"level must be one of: {string.Join(", ", Levels)}" });
        }

        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(new { message = "Invalid id." });
        }

        string? siteId = null, buildingId = null, floorId = null, zoneId = null;
        var found = new List<LocationLevel>();

        switch (normalized)
        {
            case "room":
                var room = await rooms.GetByIdAsync(id, cancellationToken);
                if (room is null || room.IsDeleted) return Results.NotFound();
                found.Add(new LocationLevel("Room", room.Id, room.Name));
                (floorId, zoneId) = (room.FloorId, room.ZoneId);
                break;
            case "zone":
                zoneId = id;
                break;
            case "floor":
                floorId = id;
                break;
            case "building":
                buildingId = id;
                break;
            default:
                siteId = id;
                break;
        }

        if (zoneId is not null && await zones.GetByIdAsync(zoneId, cancellationToken) is { IsDeleted: false } zone)
        {
            found.Insert(0, new LocationLevel("Zone", zone.Id, zone.Name));
            floorId ??= zone.FloorId;
            buildingId ??= zone.BuildingId;
            siteId ??= zone.Site?.Id;
        }
        else if (normalized == "zone")
        {
            return Results.NotFound();
        }

        if (floorId is not null && await floors.GetByIdAsync(floorId, cancellationToken) is { IsDeleted: false } floor)
        {
            found.Insert(0, new LocationLevel("Floor", floor.Id, floor.Name));
            buildingId ??= floor.BuildingId;
            siteId ??= floor.Site?.Id;
        }
        else if (normalized == "floor")
        {
            return Results.NotFound();
        }

        if (buildingId is not null && await buildings.GetByIdAsync(buildingId, cancellationToken) is { IsDeleted: false } building)
        {
            found.Insert(0, new LocationLevel("Building", building.Id, building.Name));
            siteId ??= building.Site?.Id;
        }
        else if (normalized == "building")
        {
            return Results.NotFound();
        }

        if (siteId is not null && MongoObjectId.IsValid(siteId) && await sites.GetByIdAsync(siteId, cancellationToken) is { IsDeleted: false } site)
        {
            found.Insert(0, new LocationLevel("Site", site.Id, site.SiteName));
        }
        else if (normalized == "site")
        {
            return Results.NotFound();
        }

        return Results.Ok(new LocationPathResponse(
            char.ToUpperInvariant(normalized[0]) + normalized[1..], id, found, string.Join(" › ", found.Select(item => item.Name))));
    }
}
