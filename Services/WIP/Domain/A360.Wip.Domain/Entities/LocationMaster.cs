using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A WIP location in the Site → Building → Floor → Zone hierarchy (e.g. LOC-S01 Main Plant, B01 Production Block A,
/// F01 Floor 1, Z-ASM-01 Assembly Zone – Line 1). Status is Active or Inactive.
/// </summary>
/// <remarks>
/// Report Analytics reads location_id, site, building, floor and zone (plant = site, line = building) for jobs whose
/// location_id is this record's code, so those path fields are kept filled from the hierarchy on every save.
/// Records written before the hierarchy existed have no level; <see cref="LocationLevels.Infer"/> derives one.
/// </remarks>
[BsonIgnoreExtraElements]
public class LocationMaster : BaseEntity
{
    /// <summary>The Location Code, e.g. B01. Not editable after create (jobs reference it).</summary>
    [BsonElement("location_id")]
    public string LocationId { get; set; } = null!;

    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    /// <summary>Site, Building, Floor or Zone.</summary>
    [BsonElement("level")]
    public string? Level { get; set; }

    /// <summary>The parent's id; null for a site.</summary>
    [BsonElement("parent_id")]
    public string? ParentId { get; set; }

    /// <summary>The parent's code.</summary>
    [BsonElement("parent_location")]
    public string? ParentLocation { get; set; }

    [BsonElement("parent_name")]
    public string? ParentName { get; set; }

    /// <summary>The root site's id (own id for a site).</summary>
    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    /// <summary>The grid's Site, e.g. Dubai Facility: the root site's facility name.</summary>
    [BsonElement("site")]
    public string? Site { get; set; }

    /// <summary>For a site: the facility it belongs to (defaults to the site's own name).</summary>
    [BsonElement("facility_name")]
    public string? FacilityName { get; set; }

    [BsonElement("building")]
    public string? Building { get; set; }

    [BsonElement("floor")]
    public string? Floor { get; set; }

    [BsonElement("zone")]
    public string? Zone { get; set; }

    /// <summary>e.g. Plant / Facility, Production, Warehouse, Production Floor, Work Zone, Storage, QC / Inspection.</summary>
    [BsonElement("location_type")]
    public string? LocationType { get; set; }

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("area_sqm")]
    public double AreaSqm { get; set; }

    [BsonElement("capacity")]
    public double Capacity { get; set; }

    [BsonElement("address")]
    public string? Address { get; set; }

    [BsonElement("geo_coordinates")]
    public string? GeoCoordinates { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Assets placed directly at this location.</summary>
    [BsonElement("asset_ids")]
    public List<string> AssetIds { get; set; } = [];

    /// <summary>Single asset of records written before the hierarchy; counted with <see cref="AssetIds"/>.</summary>
    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    /// <summary>Production Line, Open Floor, Racking or Cellular.</summary>
    [BsonElement("layout_type")]
    public string? LayoutType { get; set; }

    /// <summary>Indoor, Outdoor or Cleanroom.</summary>
    [BsonElement("environment")]
    public string? Environment { get; set; }

    /// <summary>Low, Medium or High.</summary>
    [BsonElement("criticality")]
    public string? Criticality { get; set; }

    /// <summary>e.g. "24 x 7", "16 x 6".</summary>
    [BsonElement("operation_hours")]
    public string? OperationHours { get; set; }

    [BsonElement("allow_job_execution")]
    public bool AllowJobExecution { get; set; } = true;

    [BsonElement("track_material_consumption")]
    public bool TrackMaterialConsumption { get; set; } = true;

    [BsonElement("applicable_for_inspection")]
    public bool ApplicableForInspection { get; set; } = true;

    [BsonElement("restricted_access")]
    public bool RestrictedAccess { get; set; }
}

public static class LocationLevels
{
    public const string Site = "Site";
    public const string Building = "Building";
    public const string Floor = "Floor";
    public const string Zone = "Zone";

    /// <summary>Top to bottom.</summary>
    public static readonly string[] All = [Site, Building, Floor, Zone];

    public static string? Normalize(string? value)
    {
        var text = value?.Trim();

        if (string.Equals(text, "Area", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "Zone / Area", StringComparison.OrdinalIgnoreCase))
        {
            return Zone;
        }

        return All.FirstOrDefault(level => string.Equals(level, text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>0 for Site … 3 for Zone.</summary>
    public static int Rank(string? level) => Array.IndexOf(All, level) is var i and >= 0 ? i : All.Length;

    /// <summary>The levels a location of this level may sit under: Building under a Site, Floor under a Building, Zone under a Floor or Building.</summary>
    public static string[] AllowedParents(string level) => level switch
    {
        Building => [Site],
        Floor => [Building],
        Zone => [Floor, Building],
        _ => []
    };

    /// <summary>The level of a record saved before levels existed: the deepest of zone, floor, building that is set.</summary>
    public static string Infer(LocationMaster location) =>
        Normalize(location.Level)
        ?? (!string.IsNullOrWhiteSpace(location.Zone) ? Zone
            : !string.IsNullOrWhiteSpace(location.Floor) ? Floor
            : !string.IsNullOrWhiteSpace(location.Building) ? Building
            : Site);

    /// <summary>The types the Add dialog offers per level (values in use are added to these).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Types = new Dictionary<string, string[]>
    {
        [Site] = ["Plant / Facility", "Warehouse", "Office", "Yard"],
        [Building] = ["Production", "Warehouse", "Office", "Utility"],
        [Floor] = ["Production Floor", "Storage Floor", "Office Floor", "Mezzanine"],
        [Zone] = ["Work Zone", "Storage", "QC / Inspection", "Loading Bay", "Maintenance Bay"]
    };

    /// <summary>The type the dialog pre-selects for a level.</summary>
    public static string DefaultType(string level) => level switch
    {
        Building => "Production",
        Floor => "Production Floor",
        Zone => "Work Zone",
        _ => "Plant / Facility"
    };
}

public static class LocationStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class LocationDefaults
{
    public const string DefaultDepartment = "Production";

    public static readonly string[] Departments = ["Production", "Warehouse", "Quality", "Maintenance", "Logistics", "Operations"];

    /// <summary>
    /// The code prefix for a new location: LOC-S for a site, B for a building, F for a floor, and Z-XX- for a zone,
    /// where XX comes from the name (QC &amp; Inspection Area → QC, Material Store → MS, Assembly Zone – Line 1 → ASM).
    /// The caller appends a two-digit number.
    /// </summary>
    public static string CodePrefix(string level, string name) => level switch
    {
        LocationLevels.Site => "LOC-S",
        LocationLevels.Building => "B",
        LocationLevels.Floor => "F",
        _ => $"Z-{ZoneAbbreviation(name)}-"
    };

    private static readonly HashSet<string> GenericWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "zone", "area", "line", "bay", "section", "the", "and", "of"
    };

    public static string ZoneAbbreviation(string name)
    {
        var words = name
            .Split(new[] { ' ', '-', '–', '—', '/', '&', ',', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Any(char.IsLetter))
            .ToList();

        // An acronym in the name (QC, HVAC) is used as is.
        var acronym = words.FirstOrDefault(w => w.Length is >= 2 and <= 4 && w.All(char.IsUpper));
        if (acronym is not null)
        {
            return acronym;
        }

        var significant = words.Where(w => !GenericWords.Contains(w)).ToList();

        if (significant.Count == 0)
        {
            return "ZN";
        }

        if (significant.Count > 1)
        {
            return string.Concat(significant.Take(3).Select(w => char.ToUpperInvariant(w[0])));
        }

        // One word: its first letter and the next distinct consonants (Assembly → ASM, Storage → STR).
        var word = significant[0].ToUpperInvariant();
        var letters = new List<char> { word[0] };

        foreach (var c in word.Skip(1))
        {
            if (letters.Count == 3)
            {
                break;
            }

            if (char.IsLetter(c) && !"AEIOU".Contains(c) && c != letters[^1])
            {
                letters.Add(c);
            }
        }

        return new string(letters.ToArray());
    }
}
