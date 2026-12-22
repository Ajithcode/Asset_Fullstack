using A360.Wip.Domain.Entities;
using LocationMasterEntity = A360.Wip.Domain.Entities.LocationMaster;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// Add Site / Building / Floor / Zone, and Edit. On update a field left null keeps its value and "" clears it.
/// Name is also accepted as LocationName and Type as LocationType. Level cannot change on update; the code is
/// generated when not sent and cannot change after create.
/// </summary>
public sealed record SaveLocationRequest(
    string? Name = null,
    string? LocationName = null,
    string? Level = null,
    string? ParentId = null,
    string? Type = null,
    string? LocationType = null,
    string? Department = null,
    double? AreaSqm = null,
    double? Capacity = null,
    string? LocationCode = null,
    string? FacilityName = null,
    string? Address = null,
    string? GeoCoordinates = null,
    string? Description = null,
    List<string>? AssetIds = null,
    string? Status = null,
    string? UserName = null,
    string? LayoutType = null,
    string? Environment = null,
    string? Criticality = null,
    string? OperationHours = null,
    bool? AllowJobExecution = null,
    bool? TrackMaterialConsumption = null,
    bool? ApplicableForInspection = null,
    bool? RestrictedAccess = null)
{
    public static readonly string[] LayoutTypes = ["Production Line", "Open Floor", "Racking", "Cellular"];
    public static readonly string[] Environments = ["Indoor", "Outdoor", "Cleanroom"];
    public static readonly string[] Criticalities = ["Low", "Medium", "High"];
    public static readonly string[] OperationHourOptions = ["24 x 7", "16 x 6", "8 x 5"];

    private static string? Pick(string[] list, string? value) =>
        list.FirstOrDefault(v => string.Equals(v, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Clean(value);

    public string? RequestedName => Clean(Name) ?? Clean(LocationName);

    public string? RequestedType => Type ?? LocationType;

    /// <summary>Copies the plain fields (not level, parent or code) onto the entity.</summary>
    public void ApplyTo(LocationMasterEntity location)
    {
        if (RequestedName is { } name)
        {
            location.LocationName = name;
        }

        if (RequestedType is not null)
        {
            location.LocationType = Clean(RequestedType);
        }

        if (Department is not null)
        {
            location.Department = Clean(Department);
        }

        if (AreaSqm is { } area)
        {
            location.AreaSqm = area;
        }

        if (Capacity is { } capacity)
        {
            location.Capacity = capacity;
        }

        if (FacilityName is not null)
        {
            location.FacilityName = Clean(FacilityName);
        }

        if (Address is not null)
        {
            location.Address = Clean(Address);
        }

        if (GeoCoordinates is not null)
        {
            location.GeoCoordinates = Clean(GeoCoordinates);
        }

        if (Description is not null)
        {
            location.Description = Clean(Description);
        }

        if (AssetIds is not null)
        {
            location.AssetIds = AssetIds
                .Select(Clean)
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (LocationStatuses.Normalize(Status) is { } status)
        {
            location.Status = status;
        }

        if (LayoutType is not null) location.LayoutType = Pick(LayoutTypes, LayoutType);
        if (Environment is not null) location.Environment = Pick(Environments, Environment);
        if (Criticality is not null) location.Criticality = Pick(Criticalities, Criticality);
        if (OperationHours is not null) location.OperationHours = Clean(OperationHours);
        if (AllowJobExecution is { } allow) location.AllowJobExecution = allow;
        if (TrackMaterialConsumption is { } track) location.TrackMaterialConsumption = track;
        if (ApplicableForInspection is { } inspect) location.ApplicableForInspection = inspect;
        if (RestrictedAccess is { } restricted) location.RestrictedAccess = restricted;
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record UpdateLocationStatusRequest(string? Status, string? UserName = null);

public sealed record DuplicateLocationRequest(string? Name = null, string? UserName = null);

public sealed record BulkDeleteLocationsRequest(List<string>? Ids, string? UserName = null);

public sealed record LocationSummaryResponse(long Total, long Sites, long Buildings, long Floors, long Zones, long Active, long Inactive);

public sealed record LocationPathItem(string Id, string LocationCode, string? LocationName, string Level);

public sealed record LocationResponse(
    string Id,
    string LocationCode,
    string LocationId,
    string? LocationName,
    string Level,
    string? ParentId,
    string? ParentCode,
    string? ParentLocation,
    string? SiteId,
    string? Site,
    string? FacilityName,
    string? Building,
    string? Floor,
    string? Zone,
    string Path,
    IReadOnlyList<LocationPathItem> Breadcrumb,
    string? LocationType,
    string? Department,
    double AreaSqm,
    double Capacity,
    string? Address,
    string? GeoCoordinates,
    string? Description,
    IReadOnlyList<string> AssetIds,
    int DirectAssets,
    int TotalAssets,
    long OpenJobs,
    int ChildCount,
    string Status,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? LayoutType = null,
    string? Environment = null,
    string? Criticality = null,
    string? OperationHours = null,
    bool AllowJobExecution = true,
    bool TrackMaterialConsumption = true,
    bool ApplicableForInspection = true,
    bool RestrictedAccess = false,
    int ResourceCount = 0,
    double? UtilizationPercent = null);

/// <summary>
/// A client's locations as a tree: parents, children, path fields and roll-ups (Total Assets and Jobs (Open)
/// include every location below). A location whose parent is missing or deleted is treated as a root.
/// </summary>
public sealed class LocationTree
{
    private readonly Dictionary<string, LocationMasterEntity> _byId;
    private readonly ILookup<string, LocationMasterEntity> _children;
    private readonly IReadOnlyDictionary<string, long> _openJobsByKey;
    private readonly Dictionary<string, HashSet<string>> _assetCache = new();
    private readonly Dictionary<string, long> _jobCache = new();

    /// <summary>Resources (id, location key, utilization %) used for the Quick Info resource count and utilization.</summary>
    private readonly IReadOnlyList<(string Id, string? LocationKey, double Utilization)> _resources;

    public LocationTree(IEnumerable<LocationMasterEntity> locations, IReadOnlyDictionary<string, long>? openJobsByKey = null,
        IReadOnlyList<(string Id, string? LocationKey, double Utilization)>? resources = null)
    {
        _resources = resources ?? [];
        _byId = locations.Where(l => !string.IsNullOrEmpty(l.Id)).ToDictionary(l => l.Id);
        _children = _byId.Values
            .Where(l => l.ParentId is not null && _byId.ContainsKey(l.ParentId) && l.ParentId != l.Id)
            .ToLookup(l => l.ParentId!);
        _openJobsByKey = openJobsByKey ?? new Dictionary<string, long>();
    }

    public IReadOnlyCollection<LocationMasterEntity> All => _byId.Values;

    public LocationMasterEntity? Find(string? id) => id is not null && _byId.TryGetValue(id, out var l) ? l : null;

    public IEnumerable<LocationMasterEntity> ChildrenOf(string id) => _children[id];

    public LocationMasterEntity? ParentOf(LocationMasterEntity location) =>
        location.ParentId != location.Id ? Find(location.ParentId) : null;

    /// <summary>Root first, the location last.</summary>
    public List<LocationMasterEntity> PathOf(LocationMasterEntity location)
    {
        var path = new List<LocationMasterEntity>();
        var seen = new HashSet<string>();

        for (var current = location; current is not null && seen.Add(current.Id); current = ParentOf(current))
        {
            path.Insert(0, current);
        }

        return path;
    }

    public LocationMasterEntity RootOf(LocationMasterEntity location) => PathOf(location)[0];

    /// <summary>Every location below, nearest first.</summary>
    public List<LocationMasterEntity> DescendantsOf(LocationMasterEntity location)
    {
        var result = new List<LocationMasterEntity>();
        var seen = new HashSet<string> { location.Id };
        var queue = new Queue<LocationMasterEntity>([location]);

        while (queue.Count > 0)
        {
            foreach (var child in _children[queue.Dequeue().Id].Where(c => seen.Add(c.Id)))
            {
                result.Add(child);
                queue.Enqueue(child);
            }
        }

        return result;
    }

    /// <summary>Distinct assets at the location and below.</summary>
    public HashSet<string> AssetsOf(LocationMasterEntity location)
    {
        if (_assetCache.TryGetValue(location.Id, out var cached))
        {
            return cached;
        }

        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var l in DescendantsOf(location).Prepend(location))
        {
            assets.UnionWith(DirectAssetsOf(l));
        }

        return _assetCache[location.Id] = assets;
    }

    public static IEnumerable<string> DirectAssetsOf(LocationMasterEntity location) =>
        location.AssetIds.Append(location.AssetId).OfType<string>().Where(a => a.Trim().Length > 0);

    /// <summary>Open job orders at the location and below (a job matches on the location's id or code).</summary>
    public long OpenJobsOf(LocationMasterEntity location)
    {
        if (_jobCache.TryGetValue(location.Id, out var cached))
        {
            return cached;
        }

        long Own(LocationMasterEntity l) =>
            _openJobsByKey.GetValueOrDefault(l.Id) +
            (string.Equals(l.Id, l.LocationId, StringComparison.OrdinalIgnoreCase) ? 0 : _openJobsByKey.GetValueOrDefault(l.LocationId ?? string.Empty));

        return _jobCache[location.Id] = DescendantsOf(location).Prepend(location).Sum(Own);
    }

    /// <summary>
    /// Resources at the location and below (a resource matches on the location's id or code) and their average
    /// utilization, which the screen shows as the location's utilization.
    /// </summary>
    public (int Count, double? Utilization) ResourcesOf(LocationMasterEntity location)
    {
        if (_resources.Count == 0) return (0, null);
        var keys = new HashSet<string>(DescendantsOf(location).Prepend(location).SelectMany(l => new[] { l.Id, l.LocationId }).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        var mine = _resources.Where(r => r.LocationKey is not null && keys.Contains(r.LocationKey)).ToList();
        return (mine.Count, mine.Count > 0 ? Math.Round(mine.Average(r => r.Utilization), 1) : null);
    }

    /// <summary>
    /// Fills parent code / name, site and the building / floor / zone names from the hierarchy (the fields Report
    /// Analytics reads). Returns true when anything changed.
    /// </summary>
    public bool RefreshPathFields(LocationMasterEntity location)
    {
        var path = PathOf(location);
        var parent = ParentOf(location);
        var root = path[0];

        string? NameAt(string level) => path.LastOrDefault(l => LocationLevels.Infer(l) == level)?.LocationName;

        var before = (location.ParentLocation, location.ParentName, location.SiteId, location.Site, location.Building, location.Floor, location.Zone);

        location.ParentLocation = parent?.LocationId ?? (location.ParentId is null ? null : location.ParentLocation);
        location.ParentName = parent?.LocationName ?? (location.ParentId is null ? null : location.ParentName);
        location.SiteId = root.Id;
        // A site shows its facility (else its own name); a root that is not a site (older data) keeps the site it had.
        location.Site = LocationLevels.Infer(root) == LocationLevels.Site
            ? root.FacilityName ?? root.LocationName
            : root.Site ?? root.FacilityName;
        location.Building = NameAt(LocationLevels.Building);
        location.Floor = NameAt(LocationLevels.Floor);
        location.Zone = NameAt(LocationLevels.Zone);

        return before != (location.ParentLocation, location.ParentName, location.SiteId, location.Site, location.Building, location.Floor, location.Zone);
    }

    /// <summary>Gives a record saved before the hierarchy a level and a name, so it can be edited like the others.</summary>
    public static void UpgradeLegacy(LocationMasterEntity l)
    {
        l.Level = LocationLevels.Infer(l);
        l.LocationName ??= l.Zone ?? l.Floor ?? l.Building ?? l.Site ?? l.LocationId;
    }

    public LocationResponse ToResponse(LocationMasterEntity l)
    {
        var path = PathOf(l);
        var parent = ParentOf(l);
        var root = path[0];
        var direct = DirectAssetsOf(l).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var resources = ResourcesOf(l);

        return new LocationResponse(
            l.Id,
            l.LocationId,
            l.LocationId,
            l.LocationName ?? l.Zone ?? l.Floor ?? l.Building ?? l.Site ?? l.LocationId,
            LocationLevels.Infer(l),
            parent?.Id,
            parent?.LocationId ?? l.ParentLocation,
            parent?.LocationName ?? l.ParentName ?? l.ParentLocation,
            root.Id,
            l.Site ?? root.FacilityName ?? root.LocationName,
            l.FacilityName,
            l.Building,
            l.Floor,
            l.Zone,
            string.Join(" / ", path.Select(p => p.LocationName ?? p.LocationId)),
            path.Select(p => new LocationPathItem(p.Id, p.LocationId, p.LocationName, LocationLevels.Infer(p))).ToList(),
            l.LocationType,
            l.Department,
            l.AreaSqm,
            l.Capacity,
            l.Address,
            l.GeoCoordinates,
            l.Description,
            direct,
            direct.Count,
            AssetsOf(l).Count,
            OpenJobsOf(l),
            _children[l.Id].Count(),
            LocationStatuses.Normalize(l.Status) ?? LocationStatuses.Active,
            l.CreatedBy,
            l.CreatedAt,
            l.UpdatedBy,
            l.UpdatedAt,
            l.ClientId,
            l.TenantId,
            l.LayoutType,
            l.Environment,
            l.Criticality,
            l.OperationHours,
            l.AllowJobExecution,
            l.TrackMaterialConsumption,
            l.ApplicableForInspection,
            l.RestrictedAccess,
            resources.Count,
            resources.Utilization);
    }
}
