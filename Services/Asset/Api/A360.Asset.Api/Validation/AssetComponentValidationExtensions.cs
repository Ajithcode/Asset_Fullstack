using A360.Asset.Api.Contracts;

namespace A360.Asset.Api.Validation;

public static class AssetComponentValidationExtensions
{
    private const int NameMaxLength = 100;
    private const int CodeMaxLength = 50;
    private const int DescriptionMaxLength = 500;

    public static Dictionary<string, string[]> Validate(this SaveAssetComponentRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        RequireText(errors, "ComponentName", request.ComponentName, NameMaxLength);

        // A structure node only groups components, so its tag is optional.
        if (request.Structure != true || !string.IsNullOrWhiteSpace(request.ComponentTag))
        {
            RequireText(errors, "ComponentTag", request.ComponentTag, CodeMaxLength);
        }

        CheckAllowed(errors, "Status", request.Status, SaveAssetComponentRequest.Statuses);
        CheckAllowed(errors, "Entity", request.Entity, SaveAssetComponentRequest.Entities);

        if (request.ExpectedReplacementDate is { } replacement
            && request.InstalledDate is { } installed
            && replacement.Date < installed.Date)
        {
            errors["ExpectedReplacementDate"] = ["ExpectedReplacementDate cannot be before InstalledDate"];
        }

        if (request.LifecycleUsed < 0)
        {
            errors["LifecycleUsed"] = ["LifecycleUsed cannot be negative"];
        }

        if (request.LifecycleRatedLife < 0)
        {
            errors["LifecycleRatedLife"] = ["LifecycleRatedLife cannot be negative"];
        }
        else if (request.LifecycleRatedLife > 0 && request.LifecycleUsed > request.LifecycleRatedLife)
        {
            errors["LifecycleUsed"] = ["LifecycleUsed cannot be more than LifecycleRatedLife"];
        }

        if (request.RemovalDate is { } removal
            && request.InstalledDate is { } installedOn
            && removal.Date < installedOn.Date)
        {
            errors["RemovalDate"] = ["RemovalDate cannot be before InstalledDate"];
        }

        if (request.Description?.Trim().Length > DescriptionMaxLength)
        {
            errors["Description"] = [$"Description cannot be longer than {DescriptionMaxLength} characters"];
        }

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateAssetComponentStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.ComponentIds is null || !request.ComponentIds.Any(id => !string.IsNullOrWhiteSpace(id)))
        {
            errors["ComponentIds"] = ["At least one component id is required"];
        }

        if (string.IsNullOrWhiteSpace(request.Status))
        {
            errors["Status"] = ["Status is required"];
        }
        else
        {
            CheckAllowed(errors, "Status", request.Status, SaveAssetComponentRequest.Statuses);
        }

        return errors;
    }

    // Checked only when a value is sent, so saving a component without it keeps working.
    private static void CheckAllowed(Dictionary<string, string[]> errors, string field, string? value, string[] allowed)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && !allowed.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}"];
        }
    }

    private static void RequireText(Dictionary<string, string[]> errors, string field, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors[field] = [$"{field} is required"];
        }
        else if (value.Trim().Length > maxLength)
        {
            errors[field] = [$"{field} cannot be longer than {maxLength} characters"];
        }
    }
}
