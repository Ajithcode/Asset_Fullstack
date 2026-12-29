using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Some screens pick a record by name only (a skill, a certification, a site, a priority, a manufacturer).
/// These helpers add the id of the client's record with that name, so renames and delete checks reach the
/// reference. A name without a record is kept as typed.
/// </summary>
internal static class ScreenLinks
{
    public static Task SkillsAsync(IMongoDatabase database, string? clientId, IEnumerable<MasterDataReference?> references, CancellationToken cancellationToken) =>
        FillAsync(database, SkillRepository.CollectionName, "skill_name", clientId, references, cancellationToken);

    public static Task CertificationsAsync(IMongoDatabase database, string? clientId, IEnumerable<PersonCertification> certifications, CancellationToken cancellationToken) =>
        FillAsync(database, CertificationTypeRepository.CollectionName, "certification_type_name", clientId,
            certifications.Select(certification => certification.CertificationType), cancellationToken);

    public static Task SiteAsync(IMongoDatabase database, string? clientId, MasterDataReference? reference, CancellationToken cancellationToken) =>
        FillAsync(database, SiteRepository.CollectionName, "site_name", clientId, [reference], cancellationToken);

    public static Task ManufacturerAsync(IMongoDatabase database, string? clientId, MasterDataReference? reference, CancellationToken cancellationToken) =>
        FillAsync(database, ManufacturerRepository.CollectionName, "manufacturer_name", clientId, [reference], cancellationToken);

    public static Task PriorityAsync(IMongoDatabase database, string? clientId, MasterDataReference? reference, CancellationToken cancellationToken) =>
        FillAsync(database, PrioritySeverityRepository.CollectionName, "name", clientId, [reference], cancellationToken,
            Builders<BsonDocument>.Filter.Eq("type", Contracts.PrioritySeverityTypes.Priority));

    /// <summary>The primary skill of a technician is a name with the id in a field of its own.</summary>
    public static async Task PrimarySkillAsync(IMongoDatabase database, Technician technician, CancellationToken cancellationToken)
    {
        if (technician.PrimarySkillId is not null || string.IsNullOrWhiteSpace(technician.PrimarySkill))
        {
            return;
        }

        var reference = new MasterDataReference { Name = technician.PrimarySkill };
        await SkillsAsync(database, technician.ClientId, [reference], cancellationToken);
        technician.PrimarySkillId = reference.Id;
    }

    private static async Task FillAsync(
        IMongoDatabase database,
        string collection,
        string nameField,
        string? clientId,
        IEnumerable<MasterDataReference?> references,
        CancellationToken cancellationToken,
        FilterDefinition<BsonDocument>? extraFilter = null)
    {
        var open = references
            .OfType<MasterDataReference>()
            .Where(reference => string.IsNullOrWhiteSpace(reference.Id) && !string.IsNullOrWhiteSpace(reference.Name))
            .ToList();

        if (open.Count == 0)
        {
            return;
        }

        var builder = Builders<BsonDocument>.Filter;
        var filter = builder.In(nameField, open.Select(reference => reference.Name).Distinct())
            & builder.Eq("client_id", clientId is null ? (BsonValue)BsonNull.Value : clientId)
            & builder.Ne("is_deleted", true);

        if (extraFilter is not null)
        {
            filter &= extraFilter;
        }

        var found = await database.GetCollection<BsonDocument>(collection)
            .Find(filter)
            .Project(Builders<BsonDocument>.Projection.Include(nameField))
            .ToListAsync(cancellationToken);

        foreach (var reference in open)
        {
            reference.Id = found.FirstOrDefault(document => document[nameField] == reference.Name)?["_id"].ToString();
        }
    }
}
