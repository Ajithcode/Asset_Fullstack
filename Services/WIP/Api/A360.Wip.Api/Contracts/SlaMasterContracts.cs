using A360.Wip.Domain.Entities;
using SlaMasterEntity = A360.Wip.Domain.Entities.SlaMaster;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// New SLA and Edit. On update a field left null keeps its value and "" clears it. SlaCode is generated when not sent.
/// Owner is also accepted as Department; ResponseMinutes / ResolutionMinutes as ResponseTimeMinutes / ResolutionTimeMinutes.
/// </summary>
public sealed record SaveSlaRequest(
    string? SlaName = null,
    string? SlaType = null,
    string? ApplicableTo = null,
    string? Priority = null,
    int? ResponseMinutes = null,
    int? ResponseTimeMinutes = null,
    int? ResolutionMinutes = null,
    int? ResolutionTimeMinutes = null,
    string? Owner = null,
    string? Department = null,
    string? SlaCode = null,
    string? WorkType = null,
    DateTime? EffectiveFrom = null,
    DateTime? ExpiresOn = null,
    bool? ClearExpiry = null,
    string? Description = null,
    string? EscalationLevel1 = null,
    string? EscalationLevel2 = null,
    string? EscalationLevel3 = null,
    string? AssetId = null,
    string? AssetName = null,
    string? Status = null,
    string? UserName = null)
{
    public int? Response => ResponseMinutes ?? ResponseTimeMinutes;

    public int? Resolution => ResolutionMinutes ?? ResolutionTimeMinutes;

    public string? OwnerDepartment => Owner ?? Department;

    public void ApplyTo(SlaMasterEntity sla)
    {
        if (Clean(SlaName) is { } name)
        {
            sla.SlaName = name;
        }

        if (SlaType is not null)
        {
            sla.SlaType = Clean(SlaType);
        }

        if (ApplicableTo is not null)
        {
            sla.ApplicableTo = Clean(ApplicableTo);
        }

        if (Priority is not null)
        {
            sla.Priority = SlaDefaults.NormalizePriority(Priority) ?? Clean(Priority);
        }

        if (Response is { } response)
        {
            sla.ResponseTimeMinutes = response;
        }

        if (Resolution is { } resolution)
        {
            sla.ResolutionTimeMinutes = resolution;
        }

        if (OwnerDepartment is not null)
        {
            sla.Department = Clean(OwnerDepartment);
        }

        if (WorkType is not null)
        {
            sla.WorkType = Clean(WorkType);
        }

        if (EffectiveFrom is { } from)
        {
            sla.EffectiveFrom = from;
        }

        if (ClearExpiry == true)
        {
            sla.ExpiresOn = null;
        }
        else if (ExpiresOn is { } expires)
        {
            sla.ExpiresOn = expires;
        }

        if (Description is not null)
        {
            sla.Description = Clean(Description);
        }

        if (EscalationLevel1 is not null)
        {
            sla.EscalationLevel1 = Clean(EscalationLevel1);
        }

        if (EscalationLevel2 is not null)
        {
            sla.EscalationLevel2 = Clean(EscalationLevel2);
        }

        if (EscalationLevel3 is not null)
        {
            sla.EscalationLevel3 = Clean(EscalationLevel3);
        }

        if (AssetId is not null)
        {
            sla.AssetId = Clean(AssetId);
        }

        if (AssetName is not null)
        {
            sla.AssetName = Clean(AssetName);
        }
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record UpdateSlaStatusRequest(string? Status, string? UserName = null);

public sealed record DuplicateSlaRequest(string? SlaName = null, string? UserName = null);

public sealed record BulkDeleteSlasRequest(List<string>? Ids, string? UserName = null);

public sealed record SlaPageResponse(IReadOnlyList<SlaResponse> Items, long Total, int Page, int PageSize);

/// <summary>The cards. OverallCompliance is null until some job order has been measured this month.</summary>
public sealed record SlaSummaryResponse(long TotalSlas, long Active, long Inactive, long Expired, long Expiring, long Breached, double? OverallCompliance, long Measured);

public sealed record SlaResponse(
    string Id,
    string SlaCode,
    string SlaId,
    string SlaName,
    string? SlaType,
    string? ApplicableTo,
    string? Owner,
    string? Department,
    string? Priority,
    int? ResponseTimeMinutes,
    string ResponseTime,
    int? ResolutionTimeMinutes,
    string ResolutionTime,
    string? WorkType,
    DateTime? EffectiveFrom,
    DateTime? ExpiresOn,
    bool IsExpiring,
    string? Description,
    string? EscalationLevel1,
    string? EscalationLevel2,
    string? EscalationLevel3,
    string? AssetId,
    string? AssetName,
    double? ComplianceMtd,
    int MeasuredMtd,
    int MetMtd,
    int BreachedMtd,
    int LinkedTemplates,
    string Status,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId)
{
    public static SlaResponse From(SlaMasterEntity s, SlaPerformance? performance, int linkedTemplates, DateTime now) =>
        new(
            s.Id,
            s.SlaId,
            s.SlaId,
            s.SlaName,
            s.SlaType,
            s.ApplicableTo,
            s.Department,
            s.Department,
            s.Priority,
            s.ResponseTimeMinutes,
            SlaDefaults.FormatMinutes(s.ResponseTimeMinutes),
            s.ResolutionTimeMinutes,
            SlaDefaults.FormatMinutes(s.ResolutionTimeMinutes),
            s.WorkType,
            s.EffectiveFrom,
            s.ExpiresOn,
            SlaPerformanceCalculator.IsExpiring(s, now),
            s.Description,
            s.EscalationLevel1,
            s.EscalationLevel2,
            s.EscalationLevel3,
            s.AssetId,
            s.AssetName,
            performance?.CompliancePercent,
            performance?.Measured ?? 0,
            performance?.Met ?? 0,
            performance?.Breached ?? 0,
            linkedTemplates,
            SlaStatuses.Effective(s, now),
            s.CreatedBy,
            s.CreatedAt,
            s.UpdatedBy,
            s.UpdatedAt,
            s.ClientId,
            s.TenantId);
}

/// <summary>One job order judged against an SLA. Verdict is Met, Breached or Pending (still within its targets).</summary>
public sealed record SlaOrderResult(
    string JobOrderId,
    string JobOrderNo,
    string? JobName,
    string Status,
    DateTime? CreatedAt,
    DateTime? RespondedAt,
    DateTime? ResolvedAt,
    double? ResponseMinutes,
    double? ResolutionMinutes,
    bool ResponseBreached,
    bool ResolutionBreached,
    string Verdict,
    DateTime? DecidedAt);

public sealed record SlaPerformance(int Measured, int Met, int Breached, double? CompliancePercent, IReadOnlyList<SlaOrderResult> Orders);

/// <summary>
/// Measures SLAs on the job orders made from the job templates that use them (Job Master's SLA).
/// Response = created → actual start (or first move to In Progress); resolution = created → actual end (or move to
/// Completed). An order is Met when completed within both targets, Breached once either target has passed without it,
/// and Pending otherwise; cancelled orders are skipped. Compliance (MTD) = Met ÷ (Met + Breached) for orders decided
/// since the start of the month.
/// </summary>
public static class SlaPerformanceCalculator
{
    public const string Met = "Met";
    public const string Breached = "Breached";
    public const string Pending = "Pending";

    public static DateTime MonthStart(DateTime now) => new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    public static bool IsExpiring(SlaMasterEntity s, DateTime now) =>
        SlaStatuses.Effective(s, now) == SlaStatuses.Active && s.ExpiresOn is { } e && e >= now && e <= now.AddDays(30);

    public static SlaOrderResult Judge(SlaMasterEntity sla, JobOrder order, DateTime now)
    {
        var created = order.CreatedAt;
        var responded = order.ActualStartDate ?? FirstChange(order, JobOrderStatuses.InProgress);
        var resolved = order.Status == JobOrderStatuses.Completed ? order.ActualEndDate ?? FirstChange(order, JobOrderStatuses.Completed) ?? order.UpdatedAt : null;

        double? Minutes(DateTime? at) => created is { } c && at is { } a ? Math.Round((a - c).TotalMinutes, 1) : null;

        var responseTarget = sla.ResponseTimeMinutes is > 0 ? sla.ResponseTimeMinutes : null;
        var resolutionTarget = sla.ResolutionTimeMinutes is > 0 ? sla.ResolutionTimeMinutes : null;

        DateTime? Due(int? target) => created is { } c && target is { } t ? c.AddMinutes(t) : null;

        var responseDue = Due(responseTarget);
        var resolutionDue = Due(resolutionTarget);

        var responseBreached = responseDue is { } rd && (responded ?? resolved ?? now) > rd;
        var resolutionBreached = resolutionDue is { } sd && (resolved ?? now) > sd;

        string verdict;
        DateTime? decidedAt;

        if (order.Status == JobOrderStatuses.Cancelled || created is null)
        {
            verdict = Pending;
            decidedAt = null;
        }
        else if (responseBreached || resolutionBreached)
        {
            verdict = Breached;
            decidedAt = new[] { responseBreached ? responseDue : null, resolutionBreached ? resolutionDue : null }.Where(d => d is not null).Min();
        }
        else if (resolved is not null)
        {
            verdict = Met;
            decidedAt = resolved;
        }
        else
        {
            verdict = Pending;
            decidedAt = null;
        }

        return new SlaOrderResult(
            order.Id,
            order.JobOrderNo,
            order.JobName,
            order.Status ?? JobOrderStatuses.NotStarted,
            created,
            responded,
            resolved,
            Minutes(responded),
            Minutes(resolved),
            responseBreached && verdict != Pending,
            resolutionBreached && verdict != Pending,
            verdict,
            decidedAt);
    }

    public static SlaPerformance Measure(SlaMasterEntity sla, IEnumerable<JobOrder> orders, DateTime now)
    {
        var monthStart = MonthStart(now);
        var results = orders
            .Where(o => o.Status != JobOrderStatuses.Cancelled)
            .Select(o => Judge(sla, o, now))
            .OrderByDescending(r => r.CreatedAt)
            .ToList();

        var decided = results.Where(r => r.Verdict != Pending && r.DecidedAt >= monthStart).ToList();
        var met = decided.Count(r => r.Verdict == Met);
        var breached = decided.Count - met;

        return new SlaPerformance(
            decided.Count,
            met,
            breached,
            decided.Count == 0 ? null : Math.Round(100.0 * met / decided.Count, 1),
            results);
    }

    private static DateTime? FirstChange(JobOrder order, string status) =>
        order.StatusHistory.Where(h => h.Status == status).Select(h => (DateTime?)h.ChangedAt).Min();
}
