using System.Text.RegularExpressions;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>Helpers shared by the People masters (Employee, Technician, Skill, Team, Shift).</summary>
internal static class PeopleReferences
{
    private static readonly Regex NumberPattern =
        new(@"^(?<prefix>.*?)(?<digits>\d+)$", RegexOptions.Compiled);

    /// <summary>
    /// The number to pre-fill on a new record: the highest number in use plus one, in the same style
    /// (EMP024 -> EMP025, TECH-0012 -> TECH-0013). <paramref name="firstNumber"/> when none are in use.
    /// </summary>
    public static string NextNumber(IReadOnlyCollection<string> numbersInUse, string firstNumber)
    {
        var highest = numbersInUse
            .Select(value => NumberPattern.Match(value ?? string.Empty))
            .Where(match => match.Success)
            .Select(match => (
                Prefix: match.Groups["prefix"].Value,
                Digits: match.Groups["digits"].Value,
                Number: long.TryParse(match.Groups["digits"].Value, out var number) ? number : -1))
            .Where(candidate => candidate.Number >= 0)
            .OrderByDescending(candidate => candidate.Number)
            .ThenByDescending(candidate => candidate.Digits.Length)
            .FirstOrDefault();

        if (highest.Digits is null)
        {
            return firstNumber;
        }

        var existing = numbersInUse.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var next = highest.Number;
        string candidateNumber;

        do
        {
            next++;
            candidateNumber = highest.Prefix + next.ToString().PadLeft(highest.Digits.Length, '0');
        }
        while (existing.Contains(candidateNumber));

        return candidateNumber;
    }

    /// <summary>
    /// A reference with an id must point at an existing record; its name is then refreshed.
    /// A reference without an id is kept as typed.
    /// </summary>
    public static async Task<IResult?> ResolveAsync<T>(
        MasterDataReference? reference,
        string label,
        Func<string, CancellationToken, Task<T?>> getById,
        Func<T, string> nameOf,
        CancellationToken cancellationToken)
        where T : class
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.Id))
        {
            return null;
        }

        var record = MongoObjectId.IsValid(reference.Id)
            ? await getById(reference.Id, cancellationToken)
            : null;

        if (record is null)
        {
            return Results.BadRequest(
                new { message = $"{label} '{reference.Id}' was not found." });
        }

        reference.Name = nameOf(record);
        return null;
    }

    /// <summary>Resolves every reference in the list; returns the first error.</summary>
    public static async Task<IResult?> ResolveAllAsync<T>(
        IEnumerable<MasterDataReference?> references,
        string label,
        Func<string, CancellationToken, Task<T?>> getById,
        Func<T, string> nameOf,
        CancellationToken cancellationToken)
        where T : class
    {
        foreach (var reference in references)
        {
            var error = await ResolveAsync(reference, label, getById, nameOf, cancellationToken);

            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    public static Task<IResult?> ResolveSkillsAsync(
        IEnumerable<PersonSkill> skills,
        ISkillRepository repository,
        CancellationToken cancellationToken) =>
        ResolveAllAsync(skills.Select(skill => skill.Skill), "Skill", repository.GetByIdAsync, skill => skill.SkillName, cancellationToken);

    /// <summary>
    /// A certificate picked by id must name an existing certification type; one given by name only is kept as typed.
    /// A certificate with an issue date but no
    /// expiry date gets one from the type's validity.
    /// </summary>
    public static async Task<IResult?> ResolveCertificationsAsync(
        IEnumerable<PersonCertification> certifications,
        ICertificationTypeRepository repository,
        CancellationToken cancellationToken)
    {
        foreach (var certification in certifications)
        {
            var reference = certification.CertificationType;

            if (string.IsNullOrWhiteSpace(reference.Id))
            {
                continue;
            }

            var certificationType = MongoObjectId.IsValid(reference.Id)
                ? await repository.GetByIdAsync(reference.Id, cancellationToken)
                : null;

            if (certificationType is null)
            {
                return Results.BadRequest(
                    new { message = $"Certification type '{reference.Id}' was not found." });
            }

            reference.Name = certificationType.CertificationTypeName;

            if (certification.ExpiryDate is null
                && certification.IssueDate is { } issued
                && certificationType.ValidityMonths is > 0)
            {
                certification.ExpiryDate = issued.AddMonths(certificationType.ValidityMonths.Value);
            }
        }

        return null;
    }
}
