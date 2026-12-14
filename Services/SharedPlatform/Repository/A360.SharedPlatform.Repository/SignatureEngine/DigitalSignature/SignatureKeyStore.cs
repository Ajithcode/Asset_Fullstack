using System.Security.Cryptography;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.DigitalSignature;

/// <summary>
/// Seal keys kept in the database (platform_signature_keys), used only when no SignatureEngine:SealKey is configured.
/// Created once (32 random bytes) and never changed, so old seals stay checkable.
/// </summary>
public sealed class SignatureKeyStore(IMongoDatabase database)
{
    public const string CollectionName = "platform_signature_keys";

    private readonly IMongoCollection<BsonDocument> _keys = database.GetCollection<BsonDocument>(CollectionName);

    public async Task<byte[]> GetOrCreateAsync(string id, CancellationToken cancellationToken = default)
    {
        var update = Builders<BsonDocument>.Update
            .SetOnInsert("key", new BsonBinaryData(RandomNumberGenerator.GetBytes(32)))
            .SetOnInsert("created_at", DateTime.UtcNow);
        var document = await _keys.FindOneAndUpdateAsync(Builders<BsonDocument>.Filter.Eq("_id", id), update,
            new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After }, cancellationToken);
        return document["key"].AsBsonBinaryData.Bytes;
    }

    public async Task<byte[]?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        var document = await _keys.Find(Builders<BsonDocument>.Filter.Eq("_id", id)).FirstOrDefaultAsync(cancellationToken);
        return document?["key"].AsBsonBinaryData.Bytes;
    }
}
