using A360.MasterDataManagement.Domain.Entities;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Add Lifecycle Stage / edit: the Basic Information, Transitions and Rules &amp; Actions tabs.</summary>
public sealed record SaveAssetLifecycleStageRequest(
    string? Code,
    string? Name,
    int? Sequence,
    string? Color,
    string? Description,
    string? Status,
    bool IsTerminal,
    List<string>? NextStages,
    bool ApprovalRequired,
    List<string>? ApproverRoles,
    List<string>? MandatoryFields,
    List<string>? RequiredDocuments,
    List<string>? NotifyRoles,
    bool CreateWorkOrder,
    string? SetAssetStatus,
    bool StopDepreciation,
    string? UpdatedBy,
    string? ClientId)
{
    public void ApplyTo(AssetLifecycleStageDefinition stage)
    {
        stage.Code = LifecycleStageCodes.Normalize(Code);
        stage.Name = Name!.Trim();
        stage.Sequence = Sequence!.Value;
        stage.Color = Color!.Trim().ToUpperInvariant();
        stage.Description = AssetMasterText.TrimOrNull(Description);
        stage.Status = AssetMasterSectionStatus.Normalize(Status);
        stage.IsTerminal = IsTerminal;
        stage.NextStages = IsTerminal
            ? []
            : (NextStages ?? []).Select(LifecycleStageCodes.Normalize).Where(code => code.Length > 0).Distinct().ToList();
        stage.ApprovalRequired = ApprovalRequired;
        stage.ApproverRoles = ApprovalRequired ? AssetMasterText.CleanOptions(ApproverRoles) : [];
        stage.MandatoryFields = AssetMasterText.CleanOptions(MandatoryFields);
        stage.RequiredDocuments = AssetMasterText.CleanOptions(RequiredDocuments);
        stage.NotifyRoles = AssetMasterText.CleanOptions(NotifyRoles);
        stage.CreateWorkOrder = CreateWorkOrder;
        stage.SetAssetStatus = AssetMasterText.TrimOrNull(SetAssetStatus);
        stage.StopDepreciation = StopDepreciation;
    }
}

public sealed record LifecycleStageLinkResponse(string Code, string Name, string Color);

public sealed record AssetLifecycleStageResponse(
    string Id,
    string Code,
    string Name,
    int Sequence,
    string Color,
    string? Description,
    string? Status,
    bool IsTerminal,
    IReadOnlyList<LifecycleStageLinkResponse> PreviousStages,
    IReadOnlyList<LifecycleStageLinkResponse> NextStages,
    bool ApprovalRequired,
    IReadOnlyList<string> ApproverRoles,
    IReadOnlyList<string> MandatoryFields,
    int MandatoryFieldCount,
    IReadOnlyList<string> RequiredDocuments,
    IReadOnlyList<string> NotifyRoles,
    bool CreateWorkOrder,
    string? SetAssetStatus,
    bool StopDepreciation,
    long AssetCount,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId)
{
    /// <param name="all">Every stage of the client, to resolve next stages and work out previous ones.</param>
    public static AssetLifecycleStageResponse FromEntity(
        AssetLifecycleStageDefinition stage,
        IReadOnlyCollection<AssetLifecycleStageDefinition> all,
        IReadOnlyDictionary<string, long>? assetCounts = null)
    {
        var byCode = all.GroupBy(other => other.Code).ToDictionary(group => group.Key, group => group.First());

        return new AssetLifecycleStageResponse(
            stage.Id ?? string.Empty,
            stage.Code,
            stage.Name,
            stage.Sequence,
            stage.Color,
            stage.Description,
            stage.Status,
            stage.IsTerminal,
            all.Where(other => other.NextStages.Contains(stage.Code))
                .OrderBy(other => other.Sequence)
                .Select(Link)
                .ToList(),
            stage.NextStages
                .Select(code => byCode.TryGetValue(code, out var next) ? Link(next) : new LifecycleStageLinkResponse(code, code, "#64748B"))
                .ToList(),
            stage.ApprovalRequired,
            stage.ApproverRoles,
            stage.MandatoryFields,
            stage.MandatoryFields.Count,
            stage.RequiredDocuments,
            stage.NotifyRoles,
            stage.CreateWorkOrder,
            stage.SetAssetStatus,
            stage.StopDepreciation,
            assetCounts?.GetValueOrDefault(stage.Name) ?? 0,
            stage.CreatedBy,
            stage.CreatedAt,
            stage.UpdatedBy,
            stage.UpdatedAt,
            stage.ClientId);
    }

    public static LifecycleStageLinkResponse Link(AssetLifecycleStageDefinition stage) => new(stage.Code, stage.Name, stage.Color);
}

/// <summary>The cards: Lifecycle Stages, Active, Requiring Approval and Terminal.</summary>
public sealed record AssetLifecycleSummaryResponse(
    int LifecycleStages,
    int Active,
    int RequiringApproval,
    int Terminal);

/// <summary>A box of the Transition Map.</summary>
public sealed record LifecycleTransitionMapItem(
    int Sequence,
    string Code,
    string Name,
    string Color,
    bool IsTerminal,
    bool Active,
    IReadOnlyList<LifecycleStageLinkResponse> NextStages);

/// <summary>Whether an asset may move between two stages, and what the move needs.</summary>
public sealed record LifecycleTransitionCheckResponse(
    bool Allowed,
    string? Reason,
    bool ApprovalRequired,
    IReadOnlyList<string> ApproverRoles,
    IReadOnlyList<string> MandatoryFields,
    IReadOnlyList<string> RequiredDocuments);

public sealed record ResetAssetLifecycleRequest(string? UpdatedBy, string? ClientId);

public static class LifecycleStageCodes
{
    public static string Normalize(string? code) =>
        string.Join('_', (code ?? string.Empty).Trim().ToUpperInvariant()
            .Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries));
}

internal static class AssetMasterSectionStatus
{
    public static string Normalize(string? status) =>
        string.Equals(status?.Trim(), MasterDataStatuses.Inactive, StringComparison.OrdinalIgnoreCase)
            ? MasterDataStatuses.Inactive
            : MasterDataStatuses.Active;
}

/// <summary>The stages a client starts with, and gets back from Reset to defaults.</summary>
public static class AssetLifecycleDefaults
{
    public static List<AssetLifecycleStageDefinition> Create(string? clientId, string? createdBy)
    {
        AssetLifecycleStageDefinition Stage(
            int sequence, string code, string name, string color, string description, string[] next,
            string[] mandatoryFields, bool approval = false, string[]? approvers = null, bool terminal = false,
            string? setStatus = null, bool stopDepreciation = false) => new()
        {
            Sequence = sequence,
            Code = code,
            Name = name,
            Color = color,
            Description = description,
            NextStages = [.. next],
            MandatoryFields = [.. mandatoryFields],
            ApprovalRequired = approval,
            ApproverRoles = [.. approvers ?? []],
            IsTerminal = terminal,
            SetAssetStatus = setStatus,
            StopDepreciation = stopDepreciation,
            Status = MasterDataStatuses.Active,
            ClientId = clientId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow
        };

        return
        [
            Stage(1, "PLANNING", "Planning", "#64748B", "The need for the asset is identified and budgeted.",
                ["ACQUISITION"], ["budget_reference"]),
            Stage(2, "ACQUISITION", "Acquisition", "#0EA5E9", "The asset is being bought or received.",
                ["COMMISSIONING", "IN_SERVICE"], ["purchase_order_number", "supplier", "purchase_date", "purchase_cost"]),
            Stage(3, "COMMISSIONING", "Commissioning", "#F59E0B", "The asset is installed, tested and handed over.",
                ["IN_SERVICE", "RETIRED"], ["installation_date", "location"]),
            Stage(4, "IN_SERVICE", "In Service", "#22C55E", "The asset is in use and maintained.",
                ["RETIRED"], ["custodian", "location"], setStatus: "Active"),
            Stage(5, "RETIRED", "Retired", "#8B5CF6", "The asset is taken out of use.",
                ["DISPOSAL_PENDING", "IN_SERVICE"], ["retirement_date", "retirement_reason", "condition", "current_book_value", "approved_by"],
                approval: true, approvers: ["Asset Manager"], setStatus: "Inactive", stopDepreciation: true),
            Stage(6, "DISPOSAL_PENDING", "Disposal Pending", "#F97316", "Disposal is requested and awaiting completion.",
                ["DISPOSED", "RETIRED"], ["disposal_method"], approval: true, approvers: ["Asset Manager", "Finance Manager"]),
            Stage(7, "DISPOSED", "Disposed", "#EF4444", "The asset has left the organisation. End of lifecycle.",
                [], ["disposal_date", "disposal_value"], approval: true, approvers: ["Finance Manager"], terminal: true,
                setStatus: "Disposed", stopDepreciation: true)
        ];
    }
}
