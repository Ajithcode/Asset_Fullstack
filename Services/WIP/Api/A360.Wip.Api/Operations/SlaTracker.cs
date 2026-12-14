using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

/// <summary>
/// Starts, pauses and stops SLA clocks from execution events: job completion (release → completed), queue (arrival → start),
/// stage (start → completion), dwell (arrival → completion). Hold / Block pause the job clock; Cancel excludes it.
/// Targets: the job clock uses the order's SLA target, else the resolution time of the SLA (SLA &amp; Performance screen)
/// linked to the order's Job Master while that SLA is in effect; stage, queue and dwell clocks use the routed stage's limits.
/// </summary>
public sealed class SlaTracker
{
    private readonly IWipStore<SlaInstance> _sla;
    private readonly ISlaMasterRepository _definitions;
    private readonly IJobMasterRepository _templates;

    public SlaTracker(IWipStore<SlaInstance> sla, ISlaMasterRepository definitions, IJobMasterRepository templates)
    {
        _sla = sla;
        _definitions = definitions;
        _templates = templates;
    }

    public async Task StartAsync(JobOrder order, string type, double? targetMinutes, DateTime at, CancellationToken ct, int? stageNo = null, string? subject = null)
    {
        var definition = type == WipSlaTypes.JobCompletion ? await DefinitionAsync(order, ct) : null;
        var target = targetMinutes is > 0 ? targetMinutes : (double?)definition?.ResolutionTimeMinutes;
        if (target is not > 0) return;

        var existing = await OpenAsync(order.Id, type, stageNo, ct);
        if (existing is not null) return;

        var instance = new SlaInstance
        {
            SlaMasterId = definition?.Id,
            SlaName = definition?.SlaName ?? $"{type} SLA",
            SlaType = type,
            JobOrderId = order.Id,
            JobOrderNo = order.JobOrderNo,
            StageNo = stageNo,
            SubjectRef = subject,
            TargetMinutes = target.Value,
            WarningThresholdPercent = 80,
            StartedAt = at,
            SlaState = "Running",
            Status = "Running",
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedAt = DateTime.UtcNow
        };

        SlaClock.Evaluate(instance, DateTime.UtcNow);
        await _sla.CreateAsync(instance, ct);
    }

    public async Task StopAsync(string jobOrderId, string type, DateTime at, CancellationToken ct, int? stageNo = null, string? exclusionReason = null)
    {
        var open = await OpenAsync(jobOrderId, type, stageNo, ct);
        if (open is null) return;

        Resume(open, at);
        open.StoppedAt = at;

        if (exclusionReason is not null)
        {
            open.SlaState = "Excluded";
            open.ExclusionReason = exclusionReason;
        }

        SlaClock.Evaluate(open, at);
        await _sla.UpdateAsync(open.Id, open, ct);
    }

    public async Task PauseAsync(string jobOrderId, DateTime at, CancellationToken ct)
    {
        var open = await OpenAsync(jobOrderId, WipSlaTypes.JobCompletion, null, ct);
        if (open is null || open.PausedAt is not null) return;

        open.PausedAt = at;
        await _sla.UpdateAsync(open.Id, open, ct);
    }

    public async Task ResumeAsync(string jobOrderId, DateTime at, CancellationToken ct)
    {
        var open = await OpenAsync(jobOrderId, WipSlaTypes.JobCompletion, null, ct);
        if (open is null || open.PausedAt is null) return;

        Resume(open, at);
        SlaClock.Evaluate(open, at);
        await _sla.UpdateAsync(open.Id, open, ct);
    }

    private static void Resume(SlaInstance sla, DateTime at)
    {
        if (sla.PausedAt is { } paused && at > paused) sla.PausedMinutes += (at - paused).TotalMinutes;
        sla.PausedAt = null;
    }

    private Task<SlaInstance?> OpenAsync(string jobOrderId, string type, int? stageNo, CancellationToken ct) =>
        _sla.FirstOrDefaultAsync(_sla.Filter.Eq(x => x.JobOrderId, jobOrderId) & _sla.Filter.Eq(x => x.SlaType, type)
            & _sla.Filter.Eq(x => x.StageNo, stageNo) & _sla.Filter.Eq(x => x.StoppedAt, null), cancellationToken: ct);

    /// <summary>The SLA linked to the order's Job Master, when it is in effect now.</summary>
    private async Task<SlaMaster?> DefinitionAsync(JobOrder order, CancellationToken ct)
    {
        if (order.TemplateId is not { } templateId || await _templates.GetByIdAsync(templateId, ct) is not { SlaMasterId: { } slaId })
        {
            return null;
        }

        var sla = await _definitions.GetByIdAsync(slaId, ct);
        return sla is { IsDeleted: false } && SlaStatuses.Effective(sla, DateTime.UtcNow) == SlaStatuses.Active ? sla : null;
    }
}
