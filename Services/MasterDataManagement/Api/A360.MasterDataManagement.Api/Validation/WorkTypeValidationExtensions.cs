using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class WorkTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateWorkTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.WorkTypeName, request.Code, request.MaintenanceType, request.Description, request.EstimatedDuration, request.Status, request.Details));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateWorkTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.WorkTypeName, request.Code, request.MaintenanceType, request.Description, request.EstimatedDuration, request.Status, request.Details));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateWorkTypeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        MasterDataReferenceDto? maintenanceType,
        string? description,
        double? estimatedDuration,
        string? status,
        WorkTypeDetailsDto? details)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "WorkTypeName", name, "Work type name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Reference(errors, "MaintenanceType", maintenanceType, "Maintenance type", required: true);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Range(errors, "EstimatedDuration", estimatedDuration, 0, 1000, "Estimated duration (hours)");
        AssetMasterSectionValidation.Status(errors, status);

        // Additional Details
        if (details is not null)
        {
            MaintenanceValidation.PickedList(errors, "Details.RequiredSkills", details.RequiredSkills, "skill");
            AssetMasterSectionValidation.Reference(errors, "Details.DefaultPriority", details.DefaultPriority, "Default priority", required: false);
            AssetMasterSectionValidation.Reference(errors, "Details.DefaultTaskTemplate", details.DefaultTaskTemplate, "Default task template", required: false);
            AssetMasterSectionValidation.Reference(errors, "Details.DefaultChecklist", details.DefaultChecklist, "Default checklist", required: false);
            PeopleValidation.MaxLength(errors, "Details.SafetyInstructions", details.SafetyInstructions, "Safety instructions", 2000);

            if (details.TechniciansRequired is < 1 or > 100)
            {
                errors["Details.TechniciansRequired"] = ["Technicians required must be between 1 and 100"];
            }

            if (details.EstimatedCost is < 0)
            {
                errors["Details.EstimatedCost"] = ["Estimated cost cannot be negative"];
            }
        }

        return errors;
    }
}
