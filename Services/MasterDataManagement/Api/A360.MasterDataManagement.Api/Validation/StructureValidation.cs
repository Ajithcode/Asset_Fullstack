using System.Globalization;
using System.Net.Mail;
using A360.MasterDataManagement.Api.Contracts;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Api.Validation;

/// <summary>
/// Checks shared by the organization structure masters (business units, departments, sites, locations).
/// </summary>
internal static class StructureValidation
{
    public static void ValidateEmail(Dictionary<string, string[]> errors, string fieldName, string? email)
    {
        if (!string.IsNullOrWhiteSpace(email)
            && !(MailAddress.TryCreate(email.Trim(), out var address) && address.Address == email.Trim()))
        {
            errors[fieldName] = [$"{fieldName} is not a valid email address"];
        }
    }

    /// <summary>Dates are 'yyyy-MM-dd'; EffectiveTo is optional but may not be before EffectiveFrom.</summary>
    public static void ValidateEffectiveDates(Dictionary<string, string[]> errors, string? effectiveFrom, string? effectiveTo)
    {
        var from = ParseDate(errors, "EffectiveFrom", effectiveFrom);
        var to = ParseDate(errors, "EffectiveTo", effectiveTo);

        if (from is not null && to is not null && to < from)
        {
            errors["EffectiveTo"] = ["EffectiveTo must be on or after EffectiveFrom"];
        }
    }

    /// <summary>A record of this service (parent, organization, site) is always picked by id.</summary>
    public static void ValidateParent(Dictionary<string, string[]> errors, string fieldName, MasterDataReferenceDto? parent)
    {
        if (parent is not null && !MongoObjectId.IsValid(parent.Id ?? string.Empty))
        {
            errors[fieldName] = [$"{fieldName} must have a valid id"];
        }
    }

    public static void ValidateNotNegative(Dictionary<string, string[]> errors, string fieldName, bool isNegative)
    {
        if (isNegative)
        {
            errors[fieldName] = [$"{fieldName} cannot be negative"];
        }
    }

    private static DateOnly? ParseDate(Dictionary<string, string[]> errors, string fieldName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors[fieldName] = [$"{fieldName} must be a date in yyyy-MM-dd format"];
        return null;
    }
}
