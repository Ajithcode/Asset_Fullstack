using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Repository.Repositories;

/// <summary>
/// Keeps id + name references between the People masters (Employee, Technician, Skill, Team, Shift) in step:
/// whether a record is still referenced, renaming it where it is referenced, and removing it from lists.
/// Paths are BSON field paths, e.g. "employment.shift" (a single reference) or "skills" + "skill" (a list of
/// elements that each hold a reference under "skill"). A list inside a list is written with "$[]", e.g.
/// "roles.$[].members"; the filter part drops the "$[]".
/// </summary>
public static class PeopleReferenceUsage
{
    /// <summary>Whether any document has a reference with this id at the path (lists are searched too).</summary>
    public static async Task<bool> AnyAsync(
        IMongoDatabase database,
        string collection,
        string referencePath,
        string id,
        CancellationToken cancellationToken = default)
    {
        return await database.GetCollection<BsonDocument>(collection)
            .Find(Builders<BsonDocument>.Filter.Eq($"{referencePath}.id", id))
            .Limit(1)
            .AnyAsync(cancellationToken);
    }

    /// <summary>Renames a single (non-list) reference, e.g. "employment.shift".</summary>
    public static async Task RenameAsync(
        IMongoDatabase database,
        string collection,
        string referencePath,
        string id,
        string name,
        CancellationToken cancellationToken = default)
    {
        await database.GetCollection<BsonDocument>(collection).UpdateManyAsync(
            Builders<BsonDocument>.Filter.Eq($"{referencePath}.id", id),
            Builders<BsonDocument>.Update.Set($"{referencePath}.name", name),
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Renames a reference inside every element of a list. <paramref name="elementReference"/> is where the
    /// reference sits inside an element ("skill"), or null when the elements are references themselves.
    /// </summary>
    public static async Task RenameInListAsync(
        IMongoDatabase database,
        string collection,
        string listPath,
        string? elementReference,
        string id,
        string name,
        CancellationToken cancellationToken = default)
    {
        var inner = string.IsNullOrEmpty(elementReference) ? string.Empty : elementReference + ".";

        await database.GetCollection<BsonDocument>(collection).UpdateManyAsync(
            Builders<BsonDocument>.Filter.Eq($"{FilterPath(listPath)}.{inner}id", id),
            Builders<BsonDocument>.Update.Set($"{listPath}.$[ref].{inner}name", name),
            new UpdateOptions
            {
                ArrayFilters = [new BsonDocumentArrayFilterDefinition<BsonDocument>(new BsonDocument($"ref.{inner}id", id))]
            },
            cancellationToken);
    }

    /// <summary>Removes the elements of a list that reference this id.</summary>
    public static async Task RemoveFromListAsync(
        IMongoDatabase database,
        string collection,
        string listPath,
        string? elementReference,
        string id,
        CancellationToken cancellationToken = default)
    {
        var inner = string.IsNullOrEmpty(elementReference) ? string.Empty : elementReference + ".";

        await database.GetCollection<BsonDocument>(collection).UpdateManyAsync(
            Builders<BsonDocument>.Filter.Eq($"{FilterPath(listPath)}.{inner}id", id),
            Builders<BsonDocument>.Update.PullFilter(listPath, Builders<BsonDocument>.Filter.Eq($"{inner}id", id)),
            cancellationToken: cancellationToken);
    }

    private static string FilterPath(string listPath) => listPath.Replace(".$[]", string.Empty);
}
