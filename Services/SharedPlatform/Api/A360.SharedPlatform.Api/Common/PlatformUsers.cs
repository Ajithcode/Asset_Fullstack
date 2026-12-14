using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.Common;

public sealed record PlatformUser(string Key, string? UserId, string? UserName, string? Name, string? Email, string? Role);

/// <summary>Active users from Administration › User Management, for pickers ("Select assignee") and checks. Read-only.</summary>
public sealed class PlatformUsers(IMongoDatabase database)
{
    public const string Collection = "user_management_users";

    private static FilterDefinitionBuilder<BsonDocument> F => Builders<BsonDocument>.Filter;

    private static readonly FilterDefinition<BsonDocument> Active =
        F.Ne("is_deleted", true) & F.Nin("status", new BsonArray { "Suspended", "Inactive" });

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    /// <summary>The active user known by this user id, user name, sign-in id or email; null when there is none.</summary>
    public async Task<PlatformUser?> FindAsync(string key, CancellationToken cancellationToken)
    {
        var value = key.Trim();
        var document = await database.GetCollection<BsonDocument>(Collection)
            .Find(Active & (F.Eq("user_id", value) | F.Eq("username", value) | F.Eq("email", value) | F.Eq("login_account_id", value)),
                new FindOptions { Collation = IgnoreCase })
            .FirstOrDefaultAsync(cancellationToken);
        return document is null ? null : From(document);
    }

    public async Task<IReadOnlyList<PlatformUser>> SearchAsync(string? search, int limit, CancellationToken cancellationToken)
    {
        var filter = Active;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
            filter &= F.Regex("name", pattern) | F.Regex("username", pattern) | F.Regex("email", pattern) | F.Regex("user_id", pattern);
        }

        var documents = await database.GetCollection<BsonDocument>(Collection).Find(filter)
            .Sort(Builders<BsonDocument>.Sort.Ascending("name")).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(cancellationToken);
        return documents.Select(From).ToList();
    }

    private static PlatformUser From(BsonDocument document)
    {
        string? Text(string field) =>
            document.TryGetValue(field, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;
        var userId = Text("user_id");
        var userName = Text("username");
        return new PlatformUser(userName ?? userId ?? document["_id"].ToString()!, userId, userName, Text("name"), Text("email"), Text("primary_role"));
    }
}
