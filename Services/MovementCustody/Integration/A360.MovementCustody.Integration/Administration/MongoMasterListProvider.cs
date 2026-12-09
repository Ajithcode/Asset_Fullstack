using A360.Domain.MasterData;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Administration;

/// <summary>Reads master_movement_types, master_custody_types and master_reason_codes from the shared database.</summary>
public sealed class MongoMasterListProvider(IMongoDatabase database) : IMasterListProvider
{
    /// <summary>The values Movement &amp; Custody used before the lists became master data.</summary>
    public static readonly IReadOnlyDictionary<MasterList, IReadOnlyList<MasterListItem>> BuiltIn = new Dictionary<MasterList, IReadOnlyList<MasterListItem>>
    {
        [MasterList.MovementTypes] = new[] { "Transfer", "Relocation", "Deployment", "Inter-Site Transfer", "Repair / Service", "Loan", "Return", "Disposal" }
            .Select((name, index) => new MasterListItem(name, name, null, [], false,
                name is "Inter-Site Transfer" or "Repair / Service" or "Loan" or "Disposal", index == 0)).ToList(),
        [MasterList.CustodyTypes] = new[] { "Permanent", "Temporary", "Field Use", "Loan" }
            .Select(name => new MasterListItem(name, name, null, [], false, false, name == "Temporary")).ToList(),
        [MasterList.ReasonCodes] = [new MasterListItem("RC-OTHER", "Other", null, [], true, false, false)]
    };

    public Task<IReadOnlyList<MasterListItem>> GetAsync(
        MasterList list, string? clientId, string? use = null, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Administration, $"read {list}", async () =>
        {
            var filter = Builders<BsonDocument>.Filter;
            var query = filter.Ne("is_deleted", true)
                & filter.Regex("status", new BsonRegularExpression("^active$", "i"))
                & (string.IsNullOrWhiteSpace(clientId)
                    ? filter.Empty
                    : filter.Or(filter.Eq("client_id", clientId), filter.Eq("client_id", BsonNull.Value), filter.Exists("client_id", false)));

            var documents = await database.GetCollection<BsonDocument>(CollectionOf(list))
                .Find(query)
                .Sort(Builders<BsonDocument>.Sort.Ascending("sort_order").Ascending("name"))
                .ToListAsync(cancellationToken);

            var items = documents.Select(ToItem).ToList();
            if (items.Count == 0)
            {
                items = [.. BuiltIn[list]];
            }

            return (IReadOnlyList<MasterListItem>)(string.IsNullOrWhiteSpace(use)
                ? items
                : items.Where(item => item.AppliesTo.Count == 0
                    || item.AppliesTo.Contains(use.Trim(), StringComparer.OrdinalIgnoreCase)).ToList());
        });

    public async Task<MasterListItem?> FindAsync(MasterList list, string? value, string? clientId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var items = await GetAsync(list, clientId, null, cancellationToken);
        return items.FirstOrDefault(item => string.Equals(item.Code, value.Trim(), StringComparison.OrdinalIgnoreCase)
                                            || string.Equals(item.Name, value.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string CollectionOf(MasterList list) => list switch
    {
        MasterList.MovementTypes => MovementCustodyLookupLists.MovementTypes,
        MasterList.CustodyTypes => MovementCustodyLookupLists.CustodyTypes,
        _ => MovementCustodyLookupLists.ReasonCodes
    };

    private static MasterListItem ToItem(BsonDocument document)
    {
        string? Text(string name) => document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim() : null;
        bool Flag(string name) => document.TryGetValue(name, out var value) && value.IsBoolean && value.AsBoolean;

        var name = Text("name") ?? Text("code") ?? "?";
        return new MasterListItem(
            Text("code") ?? name,
            name,
            Text("description"),
            document.TryGetValue("applies_to", out var uses) && uses.IsBsonArray
                ? uses.AsBsonArray.Where(use => use.IsString).Select(use => use.AsString).ToList()
                : [],
            Flag("requires_remarks"),
            Flag("off_site"),
            Flag("is_default"));
    }
}
