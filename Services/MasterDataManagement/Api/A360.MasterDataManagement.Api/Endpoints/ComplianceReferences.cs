using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Links between the Compliance masters (regulations, standards, permit types) and the records they pick.
/// All of these are soft links: a rename copies the new name across, and a delete takes the record off the lists.
/// </summary>
internal static class ComplianceReferences
{
    private const string Regulations = RegulationRepository.CollectionName;
    private const string Standards = StandardRepository.CollectionName;
    private const string PermitTypes = PermitTypeRepository.CollectionName;

    public static readonly ReferenceUse[] AssetTypeUses =
    [
        new(Regulations, "scope.applicable_asset_types", IsList: true),
        new(Standards, "details.applicable_asset_types", IsList: true)
    ];

    public static readonly ReferenceUse[] SiteUses = [new(Regulations, "scope.applicable_sites", IsList: true)];

    public static readonly ReferenceUse[] RegulationUses = [new(Standards, "details.related_regulations", IsList: true)];

    public static readonly ReferenceUse[] StandardUses = [new(Regulations, "scope.related_standards", IsList: true)];

    // A single link: cleared (not blocked) when the older standard is deleted.
    public static readonly ReferenceUse SupersedesUse = new(Standards, "details.supersedes");

    public static readonly ReferenceUse[] CertificationTypeUses =
    [
        new(Regulations, "scope.required_certification_types", IsList: true),
        new(Standards, "details.related_certification_types", IsList: true),
        new(PermitTypes, "workflow.required_certification_types", IsList: true)
    ];

    public static readonly ReferenceUse[] PermitTypeUses =
    [
        new(Regulations, "scope.required_permit_types", IsList: true),
        new(PermitTypes, "workflow.conflicting_permit_types", IsList: true)
    ];

    /// <summary>
    /// The next code in the series of <paramref name="firstCode"/> (e.g. STD-001, STD-002): codes in another shape,
    /// such as STD-ISO8528, are not counted.
    /// </summary>
    public static string NextInSeries(IReadOnlyCollection<string> codes, string firstCode)
    {
        var prefix = firstCode.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        return PeopleReferences.NextNumber(
            codes.Where(code => code is not null
                    && code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && code.Length > prefix.Length
                    && code[prefix.Length..].All(char.IsAsciiDigit))
                .ToList(),
            firstCode);
    }

    /// <summary>Takes the record off every list in <paramref name="uses"/> and clears single links to it.</summary>
    public static async Task RemoveAsync(IMongoDatabase database, IEnumerable<ReferenceUse> uses, string id, CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            if (use.IsList)
            {
                await InventoryReferences.RemoveFromListAsync(database, use, id, cancellationToken);
            }
            else
            {
                await database.GetCollection<BsonDocument>(use.Collection).UpdateManyAsync(
                    Builders<BsonDocument>.Filter.Eq($"{use.Path}.id", id),
                    Builders<BsonDocument>.Update.Set(use.Path, BsonNull.Value),
                    cancellationToken: cancellationToken);
            }
        }
    }

    private static Task<IResult?> AllAsync<T>(IEnumerable<MasterDataReference> references, string label,
        Func<string, CancellationToken, Task<T?>> getById, Func<T, string> nameOf, CancellationToken cancellationToken) where T : class =>
        PeopleReferences.ResolveAllAsync(references, label, getById, nameOf, cancellationToken);

    private static IResult? Self(string? id, IEnumerable<MasterDataReference?> references, string message) =>
        !string.IsNullOrEmpty(id) && references.Any(reference => reference?.Id == id) ? Results.BadRequest(new { message }) : null;

    public static async Task<IResult?> ResolveRegulationAsync(Regulation regulation, ComplianceLookups lookups, CancellationToken cancellationToken)
    {
        if (regulation.Scope is not { } scope)
        {
            return null;
        }

        return await AllAsync(scope.ApplicableAssetTypes, "Asset type", lookups.AssetTypes.GetByIdAsync, t => t.AssetTypeName, cancellationToken)
            ?? await MasterDataReferenceResolver.ResolveSitesAsync(scope.ApplicableSites, lookups.Sites, cancellationToken)
            ?? await AllAsync(scope.RelatedStandards, "Standard", lookups.Standards.GetByIdAsync, s => s.StandardName, cancellationToken)
            ?? await AllAsync(scope.RequiredCertificationTypes, "Certification type", lookups.CertificationTypes.GetByIdAsync, c => c.CertificationTypeName, cancellationToken)
            ?? await AllAsync(scope.RequiredPermitTypes, "Permit type", lookups.PermitTypes.GetByIdAsync, p => p.PermitTypeName, cancellationToken);
    }

    public static async Task<IResult?> ResolveStandardAsync(Standard standard, ComplianceLookups lookups, CancellationToken cancellationToken)
    {
        if (standard.Details is not { } details)
        {
            return null;
        }

        return Self(standard.Id, [details.Supersedes], "A standard cannot supersede itself.")
            ?? await AllAsync(details.Supersedes is null ? [] : [details.Supersedes], "Standard", lookups.Standards.GetByIdAsync, s => s.StandardName, cancellationToken)
            ?? await AllAsync(details.ApplicableAssetTypes, "Asset type", lookups.AssetTypes.GetByIdAsync, t => t.AssetTypeName, cancellationToken)
            ?? await AllAsync(details.RelatedRegulations, "Regulation", lookups.Regulations.GetByIdAsync, r => r.RegulationName, cancellationToken)
            ?? await AllAsync(details.RelatedCertificationTypes, "Certification type", lookups.CertificationTypes.GetByIdAsync, c => c.CertificationTypeName, cancellationToken);
    }

    public static async Task<IResult?> ResolvePermitTypeAsync(PermitType permitType, ComplianceLookups lookups, CancellationToken cancellationToken)
    {
        if (permitType.Workflow is not { } workflow)
        {
            return null;
        }

        return Self(permitType.Id, workflow.ConflictingPermitTypes, "A permit type cannot conflict with itself.")
            ?? await AllAsync(workflow.Checklist is null ? [] : [workflow.Checklist], "Checklist", lookups.Checklists.GetByIdAsync, c => c.ChecklistName, cancellationToken)
            ?? await AllAsync(workflow.RequiredCertificationTypes, "Certification type", lookups.CertificationTypes.GetByIdAsync, c => c.CertificationTypeName, cancellationToken)
            ?? await AllAsync(workflow.ConflictingPermitTypes, "Permit type", lookups.PermitTypes.GetByIdAsync, p => p.PermitTypeName, cancellationToken);
    }
}

/// <summary>The masters the Compliance forms pick from, plus the database for cross-record upkeep.</summary>
public sealed record ComplianceLookups(
    IAssetTypeRepository AssetTypes,
    ISiteRepository Sites,
    IRegulationRepository Regulations,
    IStandardRepository Standards,
    ICertificationTypeRepository CertificationTypes,
    IPermitTypeRepository PermitTypes,
    IChecklistRepository Checklists,
    IMongoDatabase Database);
