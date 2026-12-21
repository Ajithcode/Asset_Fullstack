using System.Text.RegularExpressions;
using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static partial class AssetLifecycleStageValidationExtensions
{
    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,39}$")]
    private static partial Regex CodePattern();

    public static Dictionary<string, string[]> Validate(this SaveAssetLifecycleStageRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var code = LifecycleStageCodes.Normalize(request.Code);

        if (code.Length == 0)
        {
            errors["Code"] = ["Lifecycle stage code is required"];
        }
        else if (!CodePattern().IsMatch(code))
        {
            errors["Code"] = ["Code must start with a letter and use only letters, digits and _ (up to 40), e.g. IN_SERVICE"];
        }

        AssetMasterSectionValidation.Required(errors, "Name", request.Name, "Lifecycle stage name", 100);

        if (request.Sequence is null)
        {
            errors["Sequence"] = ["Sequence is required"];
        }
        else if (request.Sequence is < 1 or > 999)
        {
            errors["Sequence"] = ["Sequence must be between 1 and 999"];
        }

        AssetMasterSectionValidation.HexColor(errors, "Color", request.Color, "Color", required: true);
        AssetMasterSectionValidation.Description(errors, request.Description);
        AssetMasterSectionValidation.Status(errors, request.Status);

        var next = (request.NextStages ?? []).Select(LifecycleStageCodes.Normalize).Where(value => value.Length > 0).ToList();
        if (request.IsTerminal && next.Count > 0)
        {
            errors["NextStages"] = ["A terminal stage cannot move to another stage; clear its next stages or turn Terminal off"];
        }
        else if (code.Length > 0 && next.Contains(code))
        {
            errors["NextStages"] = ["A stage cannot be its own next stage"];
        }
        else if (!request.IsTerminal && next.Count == 0)
        {
            errors["NextStages"] = ["Pick at least one next stage, or mark the stage as terminal"];
        }

        if (request.ApprovalRequired && AssetMasterText.CleanOptions(request.ApproverRoles).Count == 0)
        {
            errors["ApproverRoles"] = ["Pick at least one approver role when approval is required"];
        }

        return errors;
    }
}
