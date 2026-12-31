using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Repository.AssetAudit;

/// <param name="Location">The register's location section, as stored; kept to copy it to an asset found there.</param>
public sealed record RegisterAsset(
    string RegistrationId, string? Tag, string Name, string? Category, string? SubCategory, string? AssetType, string? Serial, string? Status, string? Condition,
    double Quantity, string? Owner, string? AssignedTo, string? AssignedToUserId, IReadOnlyList<string> ScanCodes, RegisterLocation Location);

/// <summary>A place assets are registered at.</summary>
/// <param name="Id">The deepest level's id, e.g. the room's; null when the register has only names.</param>
/// <param name="Label">"Riverside Plant - Production Hall": the site and the deepest level.</param>
public sealed record RegisterLocation(string? Id, string? Label, string? Path, string? SiteId, string? SiteName, string? BuildingName, BsonDocument Stored);

public sealed record AuditUser(string UserName, string Name);

/// <summary>Read-only access to the asset register and the users in the shared database; the Asset service makes the changes.</summary>
public sealed class RegisterSource(IMongoDatabase database)
{
    public const string AssetCollection = "AssetRegistration";
    public const string UserCollection = "user_management_users";

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;
    private static readonly string[] Levels = ["room", "zone", "floor", "building", "site"];

    public async Task<IReadOnlyList<RegisterAsset>> AssetsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var visible = F.Ne("is_deleted", true);
        if (!string.IsNullOrWhiteSpace(clientId)) visible &= F.In("client_id", new BsonValue[] { clientId.Trim(), BsonNull.Value });
        string[] fields = ["asset_registration_id", "status", "basic_information", "classification", "location_assignment", "purchase_warranty.purchase.quantity"];
        var documents = await database.GetCollection<BsonDocument>(AssetCollection).Find(visible)
            .Project(new BsonDocument(fields.Select(f => new BsonElement(f, 1)))).ToListAsync(cancellationToken);
        return documents.Where(d => Text(d, "asset_registration_id") is not null).Select(d =>
        {
            const string basic = "basic_information.", kind = "classification.", assignment = "location_assignment.assignment.";
            return new RegisterAsset(
                Text(d, "asset_registration_id")!, Text(d, basic + "asset_tag"), Text(d, basic + "asset_name") ?? Text(d, "asset_registration_id")!,
                Text(d, kind + "category"), Text(d, kind + "sub_category"), Text(d, kind + "asset_type"), Text(d, basic + "serial_number"),
                Text(d, basic + "status") ?? Text(d, "status"), Text(d, basic + "condition"),
                double.TryParse(Text(d, "purchase_warranty.purchase.quantity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var quantity) && quantity > 0 ? quantity : 1,
                Text(d, assignment + "owner") ?? Text(d, assignment + "assigned_to_name") ?? Text(d, assignment + "custodian_department"),
                Text(d, assignment + "assigned_to_name") ?? Text(d, assignment + "responsible_team") ?? Text(d, assignment + "custodian_department"),
                Text(d, assignment + "assigned_to_user_id"),
                new[] { "barcode", "qr_code", "rfid_tag_id", "nfc_uid" }.Select(f => Text(d, basic + f)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                LocationOf(Value(d, "location_assignment.location") as BsonDocument ?? []));
        }).OrderBy(a => a.RegistrationId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Active users of Administration › User Management, by name.</summary>
    public async Task<IReadOnlyList<AuditUser>> UsersAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var active = F.Ne("is_deleted", true) & F.Nin("status", new BsonArray { "Suspended", "Inactive" });
        if (!string.IsNullOrWhiteSpace(clientId)) active &= F.In("client_id", new BsonValue[] { clientId.Trim(), BsonNull.Value });
        var documents = await database.GetCollection<BsonDocument>(UserCollection).Find(active).ToListAsync(cancellationToken);
        return documents.Select(d => (Key: Text(d, "username") ?? Text(d, "user_id"), Name: Text(d, "name"))).Where(u => u.Key is not null)
            .Select(u => new AuditUser(u.Key!, u.Name ?? u.Key!)).OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static RegisterLocation LocationOf(BsonDocument stored)
    {
        var site = Text(stored, "site_name");
        var deepest = Levels.Select(l => Text(stored, l + "_name")).FirstOrDefault(n => n is not null);
        var label = site is null || deepest is null || deepest == site ? deepest ?? Text(stored, "location_path") : $"{site} - {deepest}";
        var names = new[] { "country", "site", "building", "floor", "zone", "room" }.Select(l => Text(stored, l + "_name")).OfType<string>().ToList();
        return new RegisterLocation(Levels.Select(l => Text(stored, l + "_id")).FirstOrDefault(id => id is not null), label,
            Text(stored, "location_path") ?? (names.Count > 0 ? string.Join(" > ", names) : null), Text(stored, "site_id"), site, Text(stored, "building_name"), stored);
    }

    private static BsonValue? Value(BsonDocument document, string path)
    {
        BsonValue current = document;
        foreach (var part in path.Split('.'))
        {
            if (!current.IsBsonDocument || !current.AsBsonDocument.TryGetValue(part, out current!)) return null;
        }

        return current.IsBsonNull ? null : current;
    }

    private static string? Text(BsonDocument document, string path) =>
        Value(document, path) is { IsBsonDocument: false, IsBsonArray: false } value && value.ToString()?.Trim() is { Length: > 0 } text ? text : null;
}
