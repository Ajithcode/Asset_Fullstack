using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class FailureCodeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateFailureCodeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.FailureCodeName, request.Code, request.Category, request.Severity, request.Description, request.Status, request.Classification));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateFailureCodeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.FailureCodeName, request.Code, request.Category, request.Severity, request.Description, request.Status, request.Classification));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateFailureCodeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? category,
        string? severity,
        string? description,
        string? status,
        FailureCodeClassificationDto? classification)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "FailureCodeName", name, "Failure code name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        if (FailureCodeSeverities.Normalize(severity) is null)
        {
            errors["Severity"] = [$"Severity is required: one of {string.Join(", ", FailureCodeSeverities.All)}"];
        }

        // Classification
        if (classification is not null)
        {
            MaintenanceValidation.PickedList(errors, "Classification.AssetTypes", classification.AssetTypes, "asset type");
            AssetMasterSectionValidation.Reference(errors, "Classification.DefaultPriority", classification.DefaultPriority, "Default priority", required: false);
            AssetMasterSectionValidation.Reference(errors, "Classification.DefaultWorkType", classification.DefaultWorkType, "Default work type", required: false);
            PeopleValidation.MaxLength(errors, "Classification.FailureMode", classification.FailureMode, "Failure mode", 200);
            PeopleValidation.MaxLength(errors, "Classification.DetectionMethod", classification.DetectionMethod, "Detection method", 100);
            MaintenanceValidation.TextList(errors, "Classification.PossibleCauses", classification.PossibleCauses, "causes");
            MaintenanceValidation.TextList(errors, "Classification.RecommendedActions", classification.RecommendedActions, "actions");
        }

        return errors;
    }
}
