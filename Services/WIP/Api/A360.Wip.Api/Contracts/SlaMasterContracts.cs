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
    string? UserName = null,
    List<string>? AssetTypes = null,
    List<string>? Departments = null,
    List<string>? Locations = null,
    string? ServiceCategory = null,
    string? Category = null,
    List<string>? ApplicableFor = null,
    List<SlaRuleRequest>? Rules = null,
    List<SlaEscalationRequest>? Escalations = null)
{
    /// <summary>Response target: the field, else the Response Time rule.</summary>
    public int? Response => ResponseMinutes ?? ResponseTimeMinutes ?? RuleTarget(SlaRuleStages.Response);

    /// <summary>Resolution target: the field, else the Resolution Time rule.</summary>
    public int? Resolution => ResolutionMinutes ?? ResolutionTimeMinutes ?? RuleTarget(SlaRuleStages.Resolution);

    public string? RequestedServiceCategory => ServiceCategory ?? Category;

    private int? RuleTarget(string stage) =>
        Rules?.FirstOrDefault(r => SlaRuleStages.Normalize(r.Stage) == stage)?.Target;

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

        if (AssetTypes is not null)
        {
            sla.AssetTypes = CleanList(AssetTypes, SlaDefaults.AssetTypes);
        }

        if (Departments is not null)
        {
            sla.Departments = CleanList(Departments, SlaDefaults.Departments);
        }

        if (Locations is not null)
        {
            sla.Locations = CleanList(Locations, []);
        }

        if (RequestedServiceCategory is not null)
        {
            sla.ServiceCategory = Canonical(RequestedServiceCategory, SlaDefaults.ServiceCategories);
        }

        if (ApplicableFor is not null)
        {
            sla.ApplicableFor = CleanList(ApplicableFor, SlaDefaults.ApplicableFor);
        }

        if (Rules is not null)
        {
            sla.Rules = Rules
                .Where(r => SlaRuleStages.Normalize(r.Stage) is not null && r.Target is > 0)
                .GroupBy(r => SlaRuleStages.Normalize(r.Stage)!)
                .Select(g => g.First())
                .Select(r => new SlaRule
                {
                    Stage = SlaRuleStages.Normalize(r.Stage)!,
                    TargetMinutes = r.Target!.Value,
                    MeasureFrom = SlaRuleStages.NormalizeMeasureFrom(r.MeasureFrom) ?? SlaRuleStages.DefaultMeasureFrom,
                    BusinessHours = SlaRuleStages.NormalizeHours(r.BusinessHours) ?? SlaRuleStages.DefaultBusinessHours
                })
                .OrderBy(r => Array.IndexOf(SlaRuleStages.All, r.Stage))
                .ToList();
        }

        if (Escalations is not null)
        {
            sla.Escalations = Escalations
                .Select((e, i) => new SlaEscalation
                {
                    Level = e.Level is > 0 ? e.Level.Value : i + 1,
                    AfterMinutes = e.After ?? 0,
                    EscalateTo = Canonical(e.EscalateTo, SlaDefaults.EscalateTo),
                    Email = e.Email ?? false,
                    Push = e.Push ?? false
                })
                .GroupBy(e => e.Level)
                .Select(g => g.First())
                .OrderBy(e => e.Level)
                .ToList();
        }

        SlaSync.Apply(sla, rulesSent: Rules is not null, escalationsSent: Escalations is not null);
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The list value spelled as the screen lists it when it matches one (case ignored), else as sent.</summary>
    public static string? Canonical(string? value, IEnumerable<string> known) =>
        Clean(value) is { } text ? known.FirstOrDefault(k => string.Equals(k, text, StringComparison.OrdinalIgnoreCase)) ?? text : null;

    private static List<string> CleanList(IEnumerable<string?> values, IEnumerable<string> known) =>
        values.Select(v => Canonical(v, known)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>An SLA rule: Stage, TargetMinutes (also TargetMin), MeasureFrom, BusinessHours.</summary>
public sealed record SlaRuleRequest(string? Stage, int? TargetMinutes = null, int? TargetMin = null, string? MeasureFrom = null, string? BusinessHours = null)
{
    public int? Target => TargetMinutes ?? TargetMin;
}

/// <summary>An escalation level: AfterMinutes (also AfterMin) unmet before it fires, who to escalate to, and how.</summary>
public sealed record SlaEscalationRequest(int? Level = null, int? AfterMinutes = null, int? AfterMin = null, string? EscalateTo = null, bool? Email = null, bool? Push = null)
{
    public int? After => AfterMinutes ?? AfterMin;
}

/// <summary>Keeps the Response / Resolution minutes and Escalation Level 1-3 in step with the rules and escalation matrix.</summary>
public static class SlaSync
{
    public static void Apply(SlaMasterEntity sla, bool rulesSent, bool escalationsSent)
    {
        if (rulesSent)
        {
            sla.ResponseTimeMinutes = Target(sla, SlaRuleStages.Response) ?? sla.ResponseTimeMinutes;
            sla.ResolutionTimeMinutes = Target(sla, SlaRuleStages.Resolution) ?? sla.ResolutionTimeMinutes;
        }

        // Rules follow the minutes (also fills the rules of records saved before rules existed).
        SetRule(sla, SlaRuleStages.Response, sla.ResponseTimeMinutes);
        SetRule(sla, SlaRuleStages.Resolution, sla.ResolutionTimeMinutes);
        sla.Rules = sla.Rules.OrderBy(r => Array.IndexOf(SlaRuleStages.All, r.Stage)).ToList();

        if (escalationsSent)
        {
            sla.EscalationLevel1 = Level(sla, 1);
            sla.EscalationLevel2 = Level(sla, 2);
            sla.EscalationLevel3 = Level(sla, 3);
        }
        else
        {
            SetEscalation(sla, 1, sla.EscalationLevel1);
            SetEscalation(sla, 2, sla.EscalationLevel2);
            SetEscalation(sla, 3, sla.EscalationLevel3);
        }
    }

    private static int? Target(SlaMasterEntity sla, string stage) =>
        sla.Rules.FirstOrDefault(r => r.Stage == stage) is { } rule ? rule.TargetMinutes : null;

    private static string? Level(SlaMasterEntity sla, int level) => sla.Escalations.FirstOrDefault(e => e.Level == level)?.EscalateTo;

    private static void SetRule(SlaMasterEntity sla, string stage, int? minutes)
    {
        if (minutes is not > 0)
        {
            return;
        }

        var rule = sla.Rules.FirstOrDefault(r => r.Stage == stage);

        if (rule is null)
        {
            sla.Rules.Add(new SlaRule
            {
                Stage = stage,
                TargetMinutes = minutes.Value,
                MeasureFrom = SlaRuleStages.DefaultMeasureFrom,
                BusinessHours = SlaRuleStages.DefaultBusinessHours
            });
        }
        else
        {
            rule.TargetMinutes = minutes.Value;
        }
    }

    private static void SetEscalation(SlaMasterEntity sla, int level, string? escalateTo)
    {
        var escalation = sla.Escalations.FirstOrDefault(e => e.Level == level);

        if (escalateTo is null)
        {
            // Level text cleared: drop that level (a level with no recipient is left alone).
            if (escalation?.EscalateTo is not null)
            {
                sla.Escalations.Remove(escalation);
            }

            return;
        }

        if (escalation is null)
        {
            sla.Escalations.Add(new SlaEscalation { Level = level, EscalateTo = escalateTo, Email = true });
            sla.Escalations = sla.Escalations.OrderBy(e => e.Level).ToList();
        }
        else
        {
            escalation.EscalateTo = escalateTo;
        }
    }
}

public sealed record UpdateSlaStatusRequest(string? Status, string? UserName = null);

public sealed record DuplicateSlaRequest(string? SlaName = null, string? UserName = null);

public sealed record BulkDeleteSlasRequest(List<string>? Ids, string? UserName = null);

public sealed record SlaPageResponse(IReadOnlyList<SlaResponse> Items, long Total, int Page, int PageSize);

/// <summary>The cards. OverallCompliance is null until some job order has been measured this month.</summary>
/// <summary>The cards. OverallCompliance is null until some job order has been measured this month. BreachedSlas counts SLAs with at least one breach this month.</summary>
public sealed record SlaSummaryResponse(long TotalSlas, long Active, long Inactive, long Expired, long Expiring, long Breached, double? OverallCompliance, long Measured, long BreachedSlas = 0);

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
    string? TenantId,
    IReadOnlyList<string>? AssetTypes = null,
    IReadOnlyList<string>? Departments = null,
    IReadOnlyList<string>? Locations = null,
    string? ServiceCategory = null,
    IReadOnlyList<string>? ApplicableFor = null,
    IReadOnlyList<SlaRule>? Rules = null,
    IReadOnlyList<SlaEscalation>? Escalations = null,
    IReadOnlyList<SlaHistoryEntry>? History = null,
    int TotalTickets = 0,
    double? AvgResponseMinutes = null,
    double? AvgResolutionMinutes = null)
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
            s.TenantId,
            s.AssetTypes,
            s.Departments,
            s.Locations,
            s.ServiceCategory,
            s.ApplicableFor,
            s.Rules,
            s.Escalations,
            s.History,
            performance?.Orders.Count ?? 0,
            performance?.AvgResponseMinutes,
            performance?.AvgResolutionMinutes);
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

public sealed record SlaPerformance(int Measured, int Met, int Breached, double? CompliancePercent, IReadOnlyList<SlaOrderResult> Orders)
{
    /// <summary>Average minutes from creation to response, over the orders that have responded.</summary>
    public double? AvgResponseMinutes => Average(Orders.Select(o => o.ResponseMinutes));

    /// <summary>Average minutes from creation to resolution, over the resolved orders.</summary>
    public double? AvgResolutionMinutes => Average(Orders.Select(o => o.ResolutionMinutes));

    private static double? Average(IEnumerable<double?> values)
    {
        var list = values.OfType<double>().ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 1);
    }
}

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
