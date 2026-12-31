using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <summary>What the auditor saw. The place, condition and quantity are only needed when they differ from the register.</summary>
/// <param name="VarianceType">For a difference that isn't place, condition or quantity: "Owner Mismatch" or "Serial Mismatch".</param>
public sealed record VerificationInput(
    string? Status, string? Remarks = null, List<AuditEvidence>? Evidence = null, string? FoundLocation = null, string? FoundLocationId = null,
    string? FoundCondition = null, double? FoundQty = null, string? VarianceType = null, DateTime? VerifiedOn = null);

/// <summary>
/// Turns what the auditor saw into the asset's audit status, its reconciliation status and what there is to approve.
/// Checking an asset again starts its reconciliation and approval over.
/// </summary>
public static class VerificationRules
{
    public const string LocationMismatch = "Location Mismatch";
    public const string ConditionMismatch = "Condition Mismatch";
    public const string QuantityMismatch = "Quantity Mismatch";
    public const string OwnerMismatch = "Owner Mismatch";
    public const string SerialMismatch = "Serial Mismatch";
    public const string DetailsMismatch = "Details Mismatch";
    public static readonly string[] Mismatches = [LocationMismatch, ConditionMismatch, OwnerMismatch, SerialMismatch, QuantityMismatch, DetailsMismatch];

    public static void Record(CampaignAsset asset, VerificationInput input, LocationDirectory places, string by, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();
        var status = AuditText.Option(AuditStatuses.All, input.Status);
        if (status is null or AuditStatuses.NotChecked) errors["Status"] = ["Status must be Verified, Variance, Not Found or Not Applicable"];
        var remarks = AuditText.Clean(input.Remarks);
        if (remarks?.Length > AuditText.MaxText) errors["Remarks"] = [$"Remarks can be at most {AuditText.MaxText} characters"];
        if (status is AuditStatuses.Variance or AuditStatuses.NotFound && remarks is null) errors["Remarks"] = [$"Add remarks explaining the {status.ToLowerInvariant()}"];
        if (input.FoundQty is < 0 or > 1_000_000 or double.NaN) errors["FoundQty"] = ["Give a quantity of 0 or more"];
        if (AuditText.Clean(input.FoundCondition)?.Length > 100) errors["FoundCondition"] = ["Condition can be at most 100 characters"];
        if (AuditText.Clean(input.FoundLocation)?.Length > 300) errors["FoundLocation"] = ["Location can be at most 300 characters"];
        if (input.VerifiedOn > now.AddMinutes(5)) errors["VerifiedOn"] = ["The check can't be in the future"];
        string? named = null;
        if (AuditText.Clean(input.VarianceType) is { } type && (named = AuditText.Option(Mismatches, type)) is null) errors["VarianceType"] = [$"VarianceType must be one of {string.Join(", ", Mismatches)}"];
        CheckEvidence(input.Evidence, errors);
        if (errors.Count > 0) throw AuditProblem.Invalid(errors);

        var (audit, seen) = status is AuditStatuses.Verified or AuditStatuses.Variance ? Compare(asset, input, places) : (new AuditRecord(), null);
        var difference = seen ?? named;
        if (status == AuditStatuses.Verified && difference is not null)
        {
            throw AuditProblem.Invalid("Status", $"What was found differs from the register ({difference.ToLowerInvariant()}): save it as Variance");
        }

        asset.AuditStatus = status!;
        asset.VerifiedOn = input.VerifiedOn?.ToUniversalTime() ?? now;
        asset.VerifiedBy = by;
        asset.Remarks = remarks;
        if (input.Evidence is not null) asset.Evidence = Evidence(input.Evidence);
        asset.Audit = status switch
        {
            AuditStatuses.NotFound => new AuditRecord { Qty = 0 },
            AuditStatuses.NotApplicable => null,
            _ => audit
        };
        StartOver(asset);
        (asset.ReconStatus, asset.Variance) = status switch
        {
            AuditStatuses.Verified => (ReconStatuses.Matched, null),
            AuditStatuses.Variance => (ReconStatuses.Variance, difference ?? DetailsMismatch),
            AuditStatuses.NotFound => (ReconStatuses.NotFound, "Missing"),
            _ => ((string?)null, (string?)null)
        };
        if (asset.ReconStatus is ReconStatuses.Variance or ReconStatuses.NotFound) AwaitApproval(asset);
        Touch(asset, by, now);
    }

    /// <summary>What was found, and the first difference from the register: place, then condition, then quantity.</summary>
    public static (AuditRecord Audit, string? Difference) Compare(CampaignAsset asset, VerificationInput input, LocationDirectory places)
    {
        var system = asset.System ?? new SystemRecord();
        var place = places.Find(input.FoundLocationId, input.FoundLocation);
        var audit = new AuditRecord
        {
            Qty = input.FoundQty ?? system.Qty,
            Location = place?.Label ?? AuditText.Clean(input.FoundLocation) ?? system.Location,
            LocationId = place is not null ? place.Id : AuditText.Clean(input.FoundLocation) is null ? system.LocationId : null,
            Condition = AuditText.Clean(input.FoundCondition) ?? system.Condition
        };
        return (audit, Moved(system, audit) ? LocationMismatch
            : !AuditText.Same(audit.Condition, system.Condition) ? ConditionMismatch
            : Math.Abs(audit.Qty - system.Qty) > 1e-9 ? QuantityMismatch
            : null);
    }

    public static bool Moved(SystemRecord system, AuditRecord audit) =>
        audit.LocationId is not null && system.LocationId is not null ? !AuditText.Same(audit.LocationId, system.LocationId) : !AuditText.Same(audit.Location, system.Location);

    /// <summary>An asset found on site that the register doesn't have.</summary>
    public static void RecordExtra(CampaignAsset asset, string? location, string? locationId, string? condition, double? qty, RegisterLocation? place, string by, DateTime now)
    {
        asset.AuditStatus = AuditStatuses.Variance;
        asset.VerifiedOn = now;
        asset.VerifiedBy = by;
        asset.Audit = new AuditRecord { Qty = qty ?? 1, Location = place?.Label ?? AuditText.Clean(location), LocationId = place?.Id ?? AuditText.Clean(locationId), Condition = AuditText.Clean(condition) };
        asset.SiteId = place?.SiteId;
        asset.SiteName = place?.SiteName;
        StartOver(asset);
        asset.ReconStatus = ReconStatuses.FoundExtra;
        asset.Variance = "New Asset";
        AwaitApproval(asset);
        Touch(asset, by, now);
    }

    public static void CheckEvidence(List<AuditEvidence>? evidence, Dictionary<string, string[]> errors)
    {
        if (evidence is null) return;
        if (evidence.Count > 20) errors["Evidence"] = ["At most 20 photos"];
        else if (evidence.Any(e => e is null || AuditText.Clean(e.Name) is null || e.Name.Length > 300 || AuditText.Clean(e.Url) is not { Length: <= 2000 } url || !IsLink(url)))
            errors["Evidence"] = ["Every photo needs a Name and the Url the Media service gave"];
    }

    public static List<AuditEvidence> Evidence(List<AuditEvidence> evidence) =>
        [.. evidence.Select(e => new AuditEvidence { Name = e.Name.Trim(), Kind = AuditText.Option(["tag", "asset", "photo"], e.Kind) ?? "photo", Url = e.Url!.Trim() })];

    /// <summary>A web address or a path on this site; not "javascript:" and the like.</summary>
    public static bool IsLink(string url) =>
        (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)) || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https");

    public static void Touch(CampaignAsset asset, string by, DateTime now) => (asset.UpdatedBy, asset.UpdatedAt) = (by, now);

    private static void AwaitApproval(CampaignAsset asset)
    {
        asset.ApprovalStatus = ApprovalStatuses.Pending;
        asset.ProposedAction = ApprovalRules.ActionsFor(asset)[0];
    }

    private static void StartOver(CampaignAsset asset)
    {
        asset.Resolution = null;
        asset.ReconRemarks = null;
        asset.ReconciledBy = null;
        asset.ReconciledOn = null;
        asset.Register = null;
        asset.ApprovalStatus = null;
        asset.ProposedAction = null;
        asset.DecidedBy = null;
        asset.DecidedOn = null;
    }
}

/// <summary>The variance types of Approval / Closure and what can be proposed for each.</summary>
public static class ApprovalRules
{
    public const string UpdateLocation = "Update Location";
    public const string UpdateCondition = "Update Condition";
    public const string UpdateQuantity = "Update Quantity";
    public const string UpdateDetails = "Update Details";
    public const string MarkMissing = "Mark as Missing";
    public const string AddToRegister = "Add to Register";
    public const string NoAction = "No Action";

    public static readonly IReadOnlyDictionary<string, string[]> Actions = new Dictionary<string, string[]>
    {
        ["Location Mismatch"] = [UpdateLocation, "Return to Location", NoAction],
        ["Not Found"] = [MarkMissing, "Re-verify", "Write Off", NoAction],
        ["Condition Variance"] = [UpdateCondition, "Send for Repair", NoAction],
        ["Found (Not in System)"] = [AddToRegister, "Investigate", NoAction],
        ["Quantity Variance"] = [UpdateQuantity, "Re-count", NoAction],
        // Not on the design: an owner, serial number or other difference.
        ["Details Variance"] = [UpdateDetails, "Re-verify", NoAction]
    };

    public static string TypeOf(CampaignAsset asset) => asset.ReconStatus switch
    {
        ReconStatuses.NotFound => "Not Found",
        ReconStatuses.FoundExtra => "Found (Not in System)",
        _ => asset.Variance switch
        {
            VerificationRules.LocationMismatch => "Location Mismatch",
            VerificationRules.ConditionMismatch => "Condition Variance",
            VerificationRules.QuantityMismatch => "Quantity Variance",
            _ => "Details Variance"
        }
    };

    public static string[] ActionsFor(CampaignAsset asset) => Actions[TypeOf(asset)];

    /// <summary>The proposal that says the same as a reconciliation action.</summary>
    public static string ProposalFor(CampaignAsset asset, string resolution) => resolution switch
    {
        ReconActions.KeepAsIs => NoAction,
        ReconActions.MarkMissing => MarkMissing,
        _ => ActionsFor(asset)[0]
    };

    /// <summary>What the auditor found, then their own words.</summary>
    public static string Remark(CampaignAsset asset)
    {
        var (s, a) = (asset.System, asset.Audit);
        var fact = TypeOf(asset) switch
        {
            "Location Mismatch" => $"Found at {a?.Location ?? "another place"}",
            "Not Found" => "Not available during audit",
            "Condition Variance" => $"Physical condition: {a?.Condition ?? "not given"} (Register: {s?.Condition ?? "not given"})",
            "Found (Not in System)" => "Asset not in register",
            "Quantity Variance" => $"Qty. in register: {s?.Qty:0.##}\nQty. found: {a?.Qty:0.##}",
            _ => asset.Variance ?? VerificationRules.DetailsMismatch
        };
        return asset.Remarks is null ? fact : $"{fact}\n{asset.Remarks}";
    }
}
