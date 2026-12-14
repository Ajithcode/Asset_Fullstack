using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Compliance;

/// <summary>A user in User Management as custody compliance needs them: status, work location and site scope.</summary>
public sealed record ComplianceUser(
    string Id, string? UserId, string Name, string? UserName, string? Email, string? Status, string? Department, string? Location,
    IReadOnlyList<string> SiteScope)
{
    public bool IsActive => string.IsNullOrWhiteSpace(Status) || string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<string> Keys => new[] { Id, UserId, UserName, Email }.OfType<string>();
}

/// <summary>Read-only port to the data custody compliance rules check: asset values (Assets) and users (User Management).</summary>
public interface IComplianceSourceReader
{
    /// <summary>Purchase cost per asset _id (asset register); assets without one are left out.</summary>
    Task<IReadOnlyDictionary<string, decimal>> GetAssetValuesAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default);

    /// <summary>The users named by the references (user_id, _id, username or email), keyed by every reference found.</summary>
    Task<IReadOnlyDictionary<string, ComplianceUser>> GetUsersAsync(IReadOnlyCollection<string> references, CancellationToken cancellationToken = default);
}

public sealed class MongoComplianceSourceReader(IMongoDatabase database) : IComplianceSourceReader
{
    public const string Assets = "AssetRegistration";
    public const string Users = "user_management_users";
    private const string CostField = "purchase_warranty.purchase.purchase_cost";

    private static readonly FilterDefinitionBuilder<BsonDocument> Filter = Builders<BsonDocument>.Filter;

    public Task<IReadOnlyDictionary<string, decimal>> GetAssetValuesAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Assets, "read asset values", async () =>
        {
            var ids = assetIds.Where(id => ObjectId.TryParse(id, out _)).Select(ObjectId.Parse).Distinct().ToList();
            if (ids.Count == 0)
            {
                return (IReadOnlyDictionary<string, decimal>)new Dictionary<string, decimal>();
            }

            var documents = await database.GetCollection<BsonDocument>(Assets)
                .Find(Filter.In("_id", ids))
                .Project(Builders<BsonDocument>.Projection.Include(CostField))
                .ToListAsync(cancellationToken);
            var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var document in documents)
            {
                var purchase = Sub(Sub(document, "purchase_warranty"), "purchase");
                if (purchase.TryGetValue("purchase_cost", out var cost) && cost.IsNumeric)
                {
                    values[document["_id"].ToString()!] = cost.IsDecimal128 ? (decimal)cost.AsDecimal128 : (decimal)cost.ToDouble();
                }
                else if (purchase.TryGetValue("purchase_cost", out cost) && cost.IsString && decimal.TryParse(cost.AsString, out var parsed))
                {
                    values[document["_id"].ToString()!] = parsed;
                }
            }

            return (IReadOnlyDictionary<string, decimal>)values;
        });

    public Task<IReadOnlyDictionary<string, ComplianceUser>> GetUsersAsync(IReadOnlyCollection<string> references, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Administration, "read custodians", async () =>
        {
            var values = references.Where(reference => !string.IsNullOrWhiteSpace(reference)).Select(reference => reference.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (values.Count == 0)
            {
                return (IReadOnlyDictionary<string, ComplianceUser>)new Dictionary<string, ComplianceUser>();
            }

            var objectIds = values.Where(value => ObjectId.TryParse(value, out _)).Select(ObjectId.Parse).ToList();
            var filter = Filter.Ne("is_deleted", true) & (Filter.In("_id", objectIds) | Filter.In("user_id", values)
                                                         | Filter.In("username", values) | Filter.In("email", values));
            var documents = await database.GetCollection<BsonDocument>(Users)
                .Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
                .ToListAsync(cancellationToken);

            var byKey = new Dictionary<string, ComplianceUser>(StringComparer.OrdinalIgnoreCase);
            foreach (var document in documents)
            {
                var user = new ComplianceUser(
                    document["_id"].ToString()!, Text(document, "user_id"), Text(document, "name") ?? Text(document, "username") ?? "",
                    Text(document, "username"), Text(document, "email"), Text(document, "status"), Text(document, "department"),
                    Text(document, "location"),
                    document.TryGetValue("site_scope", out var scope) && scope.IsBsonArray
                        ? scope.AsBsonArray.Where(item => item.IsString).Select(item => item.AsString).ToList()
                        : []);
                foreach (var key in user.Keys)
                {
                    byKey[key] = user;
                }
            }

            return (IReadOnlyDictionary<string, ComplianceUser>)byKey;
        });

    private static BsonDocument Sub(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsBsonDocument ? value.AsBsonDocument : new BsonDocument();

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString)
            ? value.AsString.Trim()
            : null;
}
