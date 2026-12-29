using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ChecklistValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateChecklistRequest request)
    {
        return ValidateFields(request.ChecklistName, request.Code, request.ChecklistType, request.Category, request.Description, request.Status, request.Items);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateChecklistRequest request)
    {
        return ValidateFields(request.ChecklistName, request.Code, request.ChecklistType, request.Category, request.Description, request.Status, request.Items);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateChecklistStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? checklistType,
        string? category,
        string? description,
        string? status,
        List<ChecklistItemDto>? items)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "ChecklistName", name, "Checklist name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "ChecklistType", checklistType, "Checklist type", 100);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Checklist Items
        if (items is not null)
        {
            if (items.Count > MaintenanceValidation.MaxSteps)
            {
                errors["Items"] = [$"A checklist can have at most {MaintenanceValidation.MaxSteps} items"];
            }

            for (var i = 0; i < items.Count && i < MaintenanceValidation.MaxSteps; i++)
            {
                var item = items[i];
                var prefix = $"Items[{i}]";

                if (item is null || string.IsNullOrWhiteSpace(item.Name))
                {
                    errors[$"{prefix}.Name"] = ["Every item needs a name"];
                    continue;
                }

                PeopleValidation.MaxLength(errors, $"{prefix}.Name", item.Name, "Item", 300);
                PeopleValidation.MaxLength(errors, $"{prefix}.Description", item.Description, "Description", 1000);
                PeopleValidation.MaxLength(errors, $"{prefix}.Section", item.Section, "Section", 100);
                PeopleValidation.MaxLength(errors, $"{prefix}.Unit", item.Unit, "Unit", 30);

                var responseType = string.IsNullOrWhiteSpace(item.ResponseType)
                    ? MaintenanceChoices.PassFail
                    : PeopleOptions.Match(MaintenanceChoices.ResponseTypes, item.ResponseType);

                if (responseType is null)
                {
                    errors[$"{prefix}.ResponseType"] = [$"Response type must be one of: {string.Join(", ", MaintenanceChoices.ResponseTypes)}"];
                }
                else if (responseType == "Multiple Choice" && AssetMasterText.CleanOptions(item.Options).Count < 2)
                {
                    errors[$"{prefix}.Options"] = ["A multiple choice item needs at least two options"];
                }
                else if (responseType == "Reading" && item.MinValue is { } min && item.MaxValue is { } max && max < min)
                {
                    errors[$"{prefix}.MaxValue"] = ["The maximum cannot be below the minimum"];
                }
            }
        }

        return errors;
    }
}
