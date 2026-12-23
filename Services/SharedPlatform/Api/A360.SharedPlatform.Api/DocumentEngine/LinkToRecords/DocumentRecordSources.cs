using A360.Security;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.DocumentEngine.LinkToRecords;

/// <summary>A record of another module, as the record picker and the "Linked Documents" header show it.</summary>
public sealed record ModuleRecord(string Module, string RecordType, string RecordId, string? Reference, string? Title, string? Category, string? Location, string? Status);

/// <summary>
/// Reads the records documents are linked to where their module keeps them (the shared Asset360 database, read only):
/// only for people who may view that module, their client's records, and their sites when their role is limited to some.
/// </summary>
public sealed class DocumentRecordSources(IMongoDatabase database)
{
    /// <param name="Permission">The module as Role &amp; Access Control calls it.</param>
    /// <param name="Category">The first of these fields that has a text.</param>
    private sealed record Source(
        string Module, string RecordType, string Permission, string Collection, string Code, string Title, string[] Category, string[] Location, string Status, string[] Sites);

    private static readonly Source[] Sources =
    [
        new("Asset360", "Asset", "Assets", "AssetRegistration", "basic_information.asset_tag", "basic_information.asset_name", ["classification.category"],
            ["location_assignment.location.location_path", "location_assignment.location.site_name"], "basic_information.status",
            ["location_assignment.location.site_id", "location_assignment.location.site_name"]),
        new("Maintenance", "Work Order", "Maintenance", "work_orders", "work_order_id", "title", ["category", "work_type"], ["site", "building"], "status", ["site"]),
        new("Inspection", "Inspection", "Inspection", "inspections", "inspection_code", "title", ["category", "inspection_type_name"], ["location", "site_name"], "status", ["site_name"]),
        new("Contracts & ERP", "Asset Contract", "Contracts & ERP", "asset_contracts", "contract_number", "title", ["contract_type"], ["return_location"], "status", []),
        new("Movement & Custody", "Asset Movement", "Movement & Custody", "asset_movements", "movement_number", "title", ["movement_type"], ["to_location.site_name"], "status",
            ["from_location.site_id", "from_location.site_name", "to_location.site_id", "to_location.site_name"]),
        new("WIP / Operations", "Project", "WIP / Operations", "projects", "project_code", "project_name", [], ["site_name"], "status", ["site_id", "site_name"]),
        new("Inventory", "Item", "Inventory", "inventory_items", "item_code", "item_name", ["category"], [], "status", [])
    ];

    private static Source? Of(string? module, string? recordType) =>
        Sources.FirstOrDefault(s => s.Module.Equals(module, StringComparison.OrdinalIgnoreCase) && s.RecordType.Equals(recordType, StringComparison.OrdinalIgnoreCase));

    private static bool Sees(Source source, PlatformCaller caller) => caller.Actor.FullAccess || caller.Access?.Allows(source.Permission, A360Actions.View) == true;

    private static FilterDefinition<BsonDocument> Visible(Source source, PlatformCaller caller)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.Ne("is_deleted", true);
        if (!string.IsNullOrWhiteSpace(caller.ClientId)) filter &= f.Eq("client_id", caller.ClientId);
        if (!caller.Actor.FullAccess && caller.Access?.Scope?.Sites is { Count: > 0 } sites && source.Sites.Length > 0)
        {
            var allowed = new BsonArray(sites.Select(s => new BsonRegularExpression($"^{Regex.Escape(s.Trim())}$", "i")));
            filter &= f.Or(source.Sites.Select(s => (FilterDefinition<BsonDocument>)new BsonDocument(s, new BsonDocument("$in", allowed))));
        }

        return filter;
    }

    /// <summary>Records by number or title, by number; null when the module isn't read here or the caller may not view it.</summary>
    public async Task<IReadOnlyList<ModuleRecord>?> SearchAsync(string? module, string? recordType, string? search, int limit, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (Of(module, recordType) is not { } source || !Sees(source, caller)) return null;
        var filter = Visible(source, caller);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
            filter &= Builders<BsonDocument>.Filter.Regex(source.Code, pattern) | Builders<BsonDocument>.Filter.Regex(source.Title, pattern);
        }

        return (await database.GetCollection<BsonDocument>(source.Collection).Find(filter).Sort(Builders<BsonDocument>.Sort.Ascending(source.Code)).Limit(limit)
            .ToListAsync(cancellationToken)).Select(d => From(source, d)).ToList();
    }

    /// <summary>One record, by its id; null when it isn't there or the caller may not see it.</summary>
    public async Task<ModuleRecord?> FindAsync(string? module, string? recordType, string? recordId, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (Of(module, recordType) is not { } source || !Sees(source, caller) || !ObjectId.TryParse(recordId, out var id)) return null;
        // Some modules keep their ids as text.
        var one = Builders<BsonDocument>.Filter.In("_id", new BsonArray { id, id.ToString() });
        var found = await database.GetCollection<BsonDocument>(source.Collection).Find(Visible(source, caller) & one).FirstOrDefaultAsync(cancellationToken);
        return found is null ? null : From(source, found);
    }

    private static ModuleRecord From(Source source, BsonDocument document)
    {
        string? Text(string path)
        {
            BsonValue value = document;
            foreach (var part in path.Split('.'))
            {
                if (value is not BsonDocument inner || !inner.TryGetValue(part, out value)) return null;
            }

            return value.IsString ? DocumentText.Clean(value.AsString, 200) : null;
        }

        string? First(string[] paths) => paths.Select(Text).FirstOrDefault(t => t is not null);
        return new ModuleRecord(source.Module, source.RecordType, document["_id"].ToString()!, Text(source.Code), Text(source.Title), First(source.Category), First(source.Location), Text(source.Status));
    }
}
