using System.Globalization;
using A360.Wip.Domain.Entities;
using PermitMasterEntity = A360.Wip.Domain.Entities.PermitMaster;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// New Permit and Edit. On update a field left null keeps its value and "" clears it.
/// Related Job is JobOrderId or JobOrderNo (e.g. JO-000784, also accepted as RelatedJob); Location and Permit Owner take
/// an id and / or a name. Checklist replaces the checks (a check keeps its done state when its text is unchanged);
/// when not sent on create, the type's default checks are used.
/// </summary>
public sealed record SavePermitRequest(
    string? PermitTitle = null,
    string? PermitType = null,
    string? ComplianceCategory = null,
    string? Category = null,
    string? JobOrderId = null,
    string? JobOrderNo = null,
    string? RelatedJob = null,
    string? LocationId = null,
    string? LocationName = null,
    string? Location = null,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    string? PermitOwnerId = null,
    string? PermitOwnerName = null,
    string? PermitOwner = null,
    string? Description = null,
    List<string>? Checklist = null,
    string? IssuedBy = null,
    string? ApprovedBy = null,
    string? DocumentAttachment = null,
    string? AssetId = null,
    string? AssetName = null,
    string? PermitNo = null,
    string? UserName = null,
    List<PermitAssetRequest>? Assets = null,
    string? MaxWorkDuration = null,
    string? MaxDuration = null,
    string? AreaZone = null,
    string? Area = null,
    List<string>? SpecialConditions = null,
    List<string>? Conditions = null)
{
    public string? RequestedMaxWorkDuration => MaxWorkDuration ?? MaxDuration;

    public string? RequestedAreaZone => AreaZone ?? Area;

    public List<string>? RequestedSpecialConditions => SpecialConditions ?? Conditions;

    public string? RequestedCategory => ComplianceCategory ?? Category;

    /// <summary>The job reference sent: an id, or a Job Order No.</summary>
    public string? RequestedJob => Clean(JobOrderId) ?? Clean(JobOrderNo) ?? Clean(RelatedJob);

    public string? RequestedLocationName => LocationName ?? Location;

    public string? RequestedOwnerName => PermitOwnerName ?? PermitOwner;

    /// <summary>Copies the plain fields (not job, number or status).</summary>
    public void ApplyTo(PermitMasterEntity permit, string? userName)
    {
        if (Clean(PermitTitle) is { } title)
        {
            permit.PermitTitle = title;
        }

        if (PermitType is not null)
        {
            permit.PermitType = Clean(PermitType);
        }

        if (RequestedCategory is not null)
        {
            permit.ComplianceCategory = Clean(RequestedCategory);
        }

        if (LocationId is not null)
        {
            permit.LocationId = Clean(LocationId);
        }

        if (RequestedLocationName is not null)
        {
            permit.LocationName = Clean(RequestedLocationName);
        }

        if (ValidFrom is { } from)
        {
            permit.ValidFrom = from;
        }

        if (ValidTo is { } to)
        {
            permit.ValidTo = to;
        }

        if (PermitOwnerId is not null)
        {
            permit.PermitOwnerId = Clean(PermitOwnerId);
        }

        if (RequestedOwnerName is not null)
        {
            permit.PermitOwnerName = Clean(RequestedOwnerName);
        }

        if (Description is not null)
        {
            permit.Description = Clean(Description);
        }

        if (IssuedBy is not null)
        {
            permit.IssuedBy = Clean(IssuedBy);
        }

        if (ApprovedBy is not null)
        {
            permit.ApprovedBy = Clean(ApprovedBy);
        }

        if (DocumentAttachment is not null)
        {
            permit.DocumentAttachment = Clean(DocumentAttachment);
        }

        if (AssetId is not null)
        {
            permit.AssetId = Clean(AssetId);
        }

        if (AssetName is not null)
        {
            permit.AssetName = Clean(AssetName);
        }

        if (RequestedMaxWorkDuration is not null)
        {
            permit.MaxWorkDuration = Clean(RequestedMaxWorkDuration);
        }

        if (RequestedAreaZone is not null)
        {
            permit.AreaZone = Clean(RequestedAreaZone);
        }

        if (RequestedSpecialConditions is not null)
        {
            permit.SpecialConditions = RequestedSpecialConditions
                .Select(Clean)
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (Assets is not null)
        {
            permit.Assets = Assets
                .Where(a => Clean(a.AssetId) is not null || Clean(a.Code) is not null || Clean(a.Name) is not null)
                .Select(a => new PermitAsset { AssetId = Clean(a.AssetId), Code = Clean(a.Code), Name = Clean(a.Name) })
                .ToList();

            var first = permit.Assets.FirstOrDefault();
            permit.AssetId = first?.AssetId ?? first?.Code;
            permit.AssetName = first?.Name;
        }
        else if (AssetId is not null || AssetName is not null)
        {
            SyncAssets(permit);
        }

        if (Checklist is not null)
        {
            var previous = permit.Checklist.ToDictionary(c => c.Item.Trim(), StringComparer.OrdinalIgnoreCase);

            permit.Checklist = Checklist
                .Select(Clean)
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(item => previous.TryGetValue(item, out var kept) ? kept : new PermitCheck { Item = item })
                .ToList();
        }

        PermitDefaults.Recalculate(permit);
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The single Asset fields set the first linked asset (added when there is none, removed when cleared).</summary>
    public static void SyncAssets(PermitMasterEntity permit)
    {
        if (permit.AssetId is null && permit.AssetName is null)
        {
            if (permit.Assets.Count > 0)
            {
                permit.Assets.RemoveAt(0);
            }

            return;
        }

        if (permit.Assets.Count == 0)
        {
            permit.Assets.Add(new PermitAsset());
        }

        var first = permit.Assets[0];

        if (!string.Equals(first.AssetId ?? first.Code, permit.AssetId, StringComparison.OrdinalIgnoreCase))
        {
            // Another asset: its old code and name no longer apply.
            first.AssetId = permit.AssetId;
            first.Code = null;
            first.Name = null;
        }

        first.Name = permit.AssetName ?? first.Name;
    }
}

/// <summary>A linked asset: its id (Asset Management) and / or code, and name.</summary>
public sealed record PermitAssetRequest(string? AssetId = null, string? Code = null, string? Name = null);

/// <summary>Approvals &amp; Workflow: Review or Approve, with optional remarks.</summary>
public sealed record PermitApprovalRequest(string? Remarks = null, string? UserName = null);

/// <summary>
/// The screen's status menu: Draft / Pending, In Progress, Active, Suspended, Closed or Cancelled.
/// Expired and Expiring Soon follow from Valid To and cannot be set.
/// </summary>
public sealed record PermitStatusRequest(string? Status, string? Remarks = null, string? UserName = null);

/// <summary>A document's metadata; the file itself is uploaded to the Media service first. Size may be text ("1.2 MB") or bytes.</summary>
public sealed record AddPermitDocumentRequest(string? Name, string? Url, System.Text.Json.JsonElement? Size = null, string? UserName = null)
{
    public string? SizeText => Size is not { } size ? null : size.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => SavePermitRequest.Clean(size.GetString()),
        System.Text.Json.JsonValueKind.Number => size.GetRawText(),
        _ => null
    };
}

public sealed record PermitMandatoryDocuments(int Required, int Provided);

/// <summary>Ticks or unticks checks, by sequence (1-based) or by item text.</summary>
public sealed record UpdatePermitChecklistRequest(List<PermitCheckUpdate>? Checks, string? UserName = null);

public sealed record PermitCheckUpdate(int? Sequence = null, string? Item = null, bool IsDone = true, string? Remarks = null);

/// <summary>Activate, Suspend, Resume, Close or Cancel. Remarks are required to suspend or cancel.</summary>
public sealed record PermitTransitionRequest(string? Remarks = null, string? UserName = null);

public sealed record DuplicatePermitRequest(string? PermitTitle = null, DateTime? ValidFrom = null, DateTime? ValidTo = null, string? UserName = null);

public sealed record BulkDeletePermitsRequest(List<string>? Ids, string? UserName = null);

public sealed record PermitPageResponse(IReadOnlyList<PermitResponse> Items, long Total, int Page, int PageSize);

public sealed record PermitCheckResponse(int Sequence, string Item, bool IsDone, string? DoneBy, DateTime? DoneAt, string? Remarks);

public sealed record PermitResponse(
    string Id,
    string PermitNo,
    string PermitId,
    string? PermitTitle,
    string? PermitType,
    string? ComplianceCategory,
    string? JobId,
    string? JobOrderNo,
    string? JobName,
    string? LocationId,
    string? LocationName,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    string Validity,
    bool IsExpiring,
    string? PermitOwnerId,
    string? PermitOwnerName,
    string? Description,
    IReadOnlyList<PermitCheckResponse> Checklist,
    int ChecksDone,
    int ChecksTotal,
    double CompliancePercent,
    string Status,
    string StoredStatus,
    IReadOnlyList<string> AllowedActions,
    string? IssuedBy,
    string? ApprovedBy,
    DateTime? ActivatedAt,
    string? ClosedBy,
    DateTime? ClosedAt,
    string? ClosureRemarks,
    IReadOnlyList<PermitHistoryEntry> History,
    string? DocumentAttachment,
    string? AssetId,
    string? AssetName,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    IReadOnlyList<PermitAsset>? Assets = null,
    IReadOnlyList<PermitApproval>? Approvals = null,
    IReadOnlyList<PermitDocument>? Documents = null,
    PermitMandatoryDocuments? MandatoryDocuments = null,
    string? MaxWorkDuration = null,
    string? AreaZone = null,
    IReadOnlyList<string>? SpecialConditions = null)
{
    public static PermitResponse From(PermitMasterEntity p, DateTime now)
    {
        var status = PermitStatuses.Effective(p, now);
        var stored = PermitStatuses.Normalize(p.Status) is { } s && PermitStatuses.Stored.Contains(s) ? s : PermitStatuses.Pending;

        return new PermitResponse(
            p.Id,
            p.PermitId,
            p.PermitId,
            p.PermitTitle,
            p.PermitType,
            p.ComplianceCategory,
            p.JobId,
            p.JobOrderNo ?? p.JobId,
            p.JobName,
            p.LocationId,
            p.LocationName,
            p.ValidFrom,
            p.ValidTo,
            $"{Day(p.ValidFrom)} – {Day(p.ValidTo)}",
            status == PermitStatuses.Active && p.ValidTo is { } to && to <= now.AddDays(7),
            p.PermitOwnerId,
            p.PermitOwnerName,
            p.Description,
            p.Checklist.Select(c => new PermitCheckResponse(c.Sequence, c.Item, c.IsDone, c.DoneBy, c.DoneAt, c.Remarks)).ToList(),
            p.Checklist.Count(c => c.IsDone),
            p.Checklist.Count,
            p.CompliancePercent,
            status,
            stored,
            PermitLifecycle.AllowedActions(p, now),
            p.IssuedBy,
            p.ApprovedBy,
            p.ActivatedAt,
            p.ClosedBy,
            p.ClosedAt,
            p.ClosureRemarks,
            p.History,
            p.DocumentAttachment,
            p.AssetId,
            p.AssetName,
            p.CreatedBy,
            p.CreatedAt,
            p.UpdatedBy,
            p.UpdatedAt,
            p.ClientId,
            p.TenantId,
            p.Assets,
            ApprovalsOf(p),
            p.Documents,
            new PermitMandatoryDocuments(PermitApprovalSteps.MandatoryDocuments, p.Documents.Count),
            p.MaxWorkDuration,
            p.AreaZone,
            p.SpecialConditions);
    }

    private static List<PermitApproval> ApprovalsOf(PermitMasterEntity p)
    {
        PermitApprovalSteps.Ensure(p);
        return p.Approvals;
    }

    private static string Day(DateTime? value) =>
        value?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "–";
}

/// <summary>Which lifecycle actions a permit allows, from its stored status and validity.</summary>
public static class PermitLifecycle
{
    public const string Edit = "edit";
    public const string Checklist = "checklist";
    public const string Activate = "activate";
    public const string Suspend = "suspend";
    public const string Resume = "resume";
    public const string Close = "close";
    public const string Cancel = "cancel";
    public const string Delete = "delete";
    public const string Review = "review";
    public const string Approve = "approve";

    public static bool StepDone(PermitMasterEntity p, string step) =>
        p.Approvals.Any(a => a.Done && string.Equals(a.Step, step, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> AllowedActions(PermitMasterEntity p, DateTime now)
    {
        var stored = PermitStatuses.Normalize(p.Status) is { } s && PermitStatuses.Stored.Contains(s) ? s : PermitStatuses.Pending;
        var lapsed = p.ValidTo is { } to && to < now;
        var actions = new List<string>();

        if (stored is PermitStatuses.Closed or PermitStatuses.Cancelled)
        {
            if (stored == PermitStatuses.Cancelled)
            {
                actions.Add(Delete);
            }

            return actions;
        }

        actions.Add(Edit);
        actions.Add(Checklist);

        if (!StepDone(p, PermitApprovalSteps.Reviewed))
        {
            actions.Add(Review);
        }
        else if (!StepDone(p, PermitApprovalSteps.Approved))
        {
            actions.Add(Approve);
        }

        if (stored is PermitStatuses.Pending or PermitStatuses.InProgress && !lapsed)
        {
            actions.Add(Activate);
        }

        if (stored == PermitStatuses.Active)
        {
            actions.Add(Suspend);
        }

        if (stored == PermitStatuses.Suspended && !lapsed)
        {
            actions.Add(Resume);
        }

        if (stored is PermitStatuses.Active or PermitStatuses.Suspended or PermitStatuses.InProgress || lapsed)
        {
            actions.Add(Close);
        }

        actions.Add(Cancel);

        if (stored == PermitStatuses.Pending)
        {
            actions.Add(Delete);
        }

        return actions;
    }
}
