using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class PermitTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreatePermitTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.PermitTypeName, request.Code, request.Category, request.ValidTillDays, request.Description, request.Status, request.Workflow));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdatePermitTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.PermitTypeName, request.Code, request.Category, request.ValidTillDays, request.Description, request.Status, request.Workflow));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdatePermitTypeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? category,
        int? validTillDays,
        string? description,
        string? status,
        PermitTypeWorkflowDto? workflow)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "PermitTypeName", name, "Permit type name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        if (validTillDays is < 1 or > 366)
        {
            errors["ValidTillDays"] = ["Valid till must be between 1 and 366 days"];
        }

        // Workflow & Validity
        if (workflow is not null)
        {
            if (workflow.RequiresApproval && workflow.ApprovalSteps?.Any(step => !string.IsNullOrWhiteSpace(step?.Role)) != true)
            {
                errors["Workflow.ApprovalSteps"] = ["Add at least one approval step, or turn approval off"];
            }
            else if (workflow.ApprovalSteps?.Count > 10 || workflow.ApprovalSteps?.Any(step => step?.Role?.Length > 100) == true)
            {
                errors["Workflow.ApprovalSteps"] = ["At most 10 approval steps, with roles of up to 100 characters"];
            }

            if (workflow.MaxValidityHours is { } hours && (hours <= 0 || validTillDays is { } days && hours > days * 24))
            {
                errors["Workflow.MaxValidityHours"] = ["Hours must be above 0 and within the valid days"];
            }

            if (workflow.AllowExtension)
            {
                if (workflow.MaxExtensions is not (>= 1 and <= 10))
                {
                    errors["Workflow.MaxExtensions"] = ["Give the number of extensions allowed (1 to 10)"];
                }

                if (workflow.ExtensionHours is not (> 0 and <= 168))
                {
                    errors["Workflow.ExtensionHours"] = ["Give the hours each extension adds (up to 168)"];
                }
            }

            MaintenanceValidation.TextList(errors, "Workflow.RequiredPpe", workflow.RequiredPpe, "PPE items");
            AssetMasterSectionValidation.Reference(errors, "Workflow.Checklist", workflow.Checklist, "Checklist", required: false);
            MaintenanceValidation.PickedList(errors, "Workflow.RequiredCertificationTypes", workflow.RequiredCertificationTypes, "certification type");
            MaintenanceValidation.PickedList(errors, "Workflow.ConflictingPermitTypes", workflow.ConflictingPermitTypes, "permit type");
            PeopleValidation.MaxLength(errors, "Workflow.Notes", workflow.Notes, "Notes", 2000);
        }

        return errors;
    }
}
