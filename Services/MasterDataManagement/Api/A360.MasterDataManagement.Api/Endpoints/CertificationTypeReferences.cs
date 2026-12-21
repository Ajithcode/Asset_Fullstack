using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>Where certification types are used, and the checks that keep those uses valid.</summary>
internal static class CertificationTypeReferences
{
    public static readonly ReferenceUse[] PeopleHolders =
    [
        new(EmployeeRepository.CollectionName, "certifications", "certification_type", IsList: true),
        new(TechnicianRepository.CollectionName, "certifications", "certification_type", IsList: true)
    ];

    public static readonly ReferenceUse[] VendorHolders =
    [
        new(ServiceProviderRepository.CollectionName, "compliance.certifications", "certification_type", IsList: true)
    ];

    public static readonly ReferenceUse[] SkillUses = [new(SkillRepository.CollectionName, "settings.certification_type")];

    public static readonly ReferenceUse PrerequisiteUse = new(CertificationTypeRepository.CollectionName, "requirements.prerequisites", IsList: true);

    public static IEnumerable<ReferenceUse> AllHolders => PeopleHolders.Concat(VendorHolders);

    /// <summary>Records holding a certificate of this type.</summary>
    public static async Task<int> HolderCountAsync(IMongoDatabase database, string id, CancellationToken cancellationToken)
    {
        var total = 0;

        foreach (var use in AllHolders)
        {
            total += (int)await database.GetCollection<MongoDB.Bson.BsonDocument>(use.Collection)
                .CountDocumentsAsync(Builders<MongoDB.Bson.BsonDocument>.Filter.Eq($"{use.IdPath}.id", id), cancellationToken: cancellationToken);
        }

        return total;
    }

    /// <summary>Prerequisites exist and are not the type itself; Applicable To keeps the holder kinds already using it.</summary>
    public static async Task<IResult?> CheckAsync(
        CertificationType certificationType, IReadOnlyList<string>? previousApplicableTo,
        ICertificationTypeRepository repository, IMongoDatabase database, CancellationToken cancellationToken)
    {
        if (certificationType.Requirements is { } requirements)
        {
            if (!string.IsNullOrEmpty(certificationType.Id) && requirements.Prerequisites.Any(p => p.Id == certificationType.Id))
            {
                return Results.BadRequest(new { message = "A certification type cannot be its own prerequisite." });
            }

            var error = await PeopleReferences.ResolveAllAsync(requirements.Prerequisites, "Certification type", repository.GetByIdAsync, c => c.CertificationTypeName, cancellationToken);

            if (error is not null)
            {
                return error;
            }
        }

        if (previousApplicableTo is null || string.IsNullOrEmpty(certificationType.Id))
        {
            return null;
        }

        var removed = previousApplicableTo.Except(certificationType.ApplicableTo).ToList();

        if (removed.Contains("People") && await InventoryReferences.InUseAsync(database, PeopleHolders, certificationType.Id, cancellationToken))
        {
            return Results.Conflict(new { message = "Employees or technicians hold this certification, so People cannot be taken off Applicable To." });
        }

        if (removed.Contains("Vendor") && await InventoryReferences.InUseAsync(database, VendorHolders, certificationType.Id, cancellationToken))
        {
            return Results.Conflict(new { message = "Service providers hold this certification, so Vendor cannot be taken off Applicable To." });
        }

        return null;
    }
}
