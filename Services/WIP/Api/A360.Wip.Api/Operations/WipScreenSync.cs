using A360.Wip.Api.Contracts;
using A360.Wip.Api.Endpoints;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;

namespace A360.Wip.Api.Operations;

/// <summary>
/// The connectivity between the execution engine and the WIP / Operations screens. Execution never keeps its own copy
/// of what a screen shows; it writes into the screen's own collection instead:
/// <list type="bullet">
/// <item>progress changes → a Progress Log update (source System / Device), so Progress Log is the automatic history;</item>
/// <item>recorded output → the job's run on Production / Output (one run per job order, created on first output);</item>
/// <item>batch output → the batch's trace on Traceability, with the consumed lots as inputs;</item>
/// <item>issues raised, SLA breaches → an alert on Alerts &amp; Notifications (the shared alert engine).</item>
/// </list>
/// </summary>
public sealed class WipScreenSync
{
    private readonly IProgressLogRepository _progress;
    private readonly IProductionRecordRepository _production;
    private readonly ITraceRecordRepository _traces;
    private readonly IAlertMasterRepository _alerts;
    private readonly IAlertChannelSettingsRepository _channels;

    public WipScreenSync(
        IProgressLogRepository progress,
        IProductionRecordRepository production,
        ITraceRecordRepository traces,
        IAlertMasterRepository alerts,
        IAlertChannelSettingsRepository channels)
    {
        _progress = progress;
        _production = production;
        _traces = traces;
        _alerts = alerts;
        _channels = channels;
    }

    // ------------------------------------------------------------------ Progress Log

    /// <summary>Adds a Progress Log update for the order's current progress (status from its lifecycle).</summary>
    public async Task ProgressAsync(JobOrder order, OpContext ctx, string? remarks, CancellationToken ct)
    {
        var lifecycle = JobExecutionService.LifecycleOf(order);
        var status = lifecycle switch
        {
            JobLifecycle.Completed or JobLifecycle.Closed => ProgressStatuses.Completed,
            JobLifecycle.OnHold or JobLifecycle.Blocked => ProgressStatuses.OnHold,
            _ when order.ProgressPercentage >= 100 => ProgressStatuses.Completed,
            _ => ProgressStatuses.InProgress
        };

        var now = DateTime.UtcNow;

        await _progress.CreateAsync(new ProgressLog
        {
            LogId = await _progress.NextNumberAsync(order.ClientId, "log_id", ProgressDefaults.Prefix, 6, ct),
            JobId = order.Id,
            JobOrderNo = order.JobOrderNo,
            JobName = order.JobName,
            Process = order.ProcessCode ?? order.Category,
            Stage = order.CurrentStageName,
            Timestamp = ctx.When(now),
            ProgressPercentage = Math.Round(order.ProgressPercentage, 1),
            UpdateStatus = status,
            UpdateSource = ctx.Source == EventSources.FieldDevice ? "Device" : "System",
            Remarks = OperationText.Clean(remarks) ?? $"{order.ProgressMethod ?? ProgressMethods.Tasks} progress",
            AssetId = order.AssetId,
            Status = status,
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        }, ct);
    }

    // ------------------------------------------------------------------ Production / Output

    /// <summary>
    /// Adds recorded output to the job's run on Production / Output (creating it, In Progress, on first output).
    /// Actual = everything processed (good + reject + scrap); Reject = reject + scrap. Rework units are re-processed,
    /// so they are not counted twice.
    /// </summary>
    public async Task<ProductionRecord> OutputAsync(JobOrder order, ProductionOutput output, OpContext ctx, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var run = (await _production.GetByJobIdAsync(order.Id, ct))
            .Where(r => !r.IsDeleted && r.ClientId == order.ClientId && ProductionMath.StoredStatus(r) is not (ProductionStatuses.Cancelled or ProductionStatuses.Completed))
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefault();

        if (run is null)
        {
            run = new ProductionRecord
            {
                ProductionNo = await _production.NextNumberAsync(order.ClientId, "production_no", $"{ProductionDefaults.Prefix}{now.Year}-", 4, ct),
                JobId = order.Id,
                JobOrderNo = order.JobOrderNo,
                JobName = order.JobName,
                Product = order.ProductName ?? order.JobName,
                BatchNo = order.BatchNo,
                Process = order.CurrentStageName ?? order.ProcessCode ?? order.Category,
                Line = order.ProductionLine ?? order.WorkCenterId,
                PlannedQty = order.PlannedQuantity is > 0 ? order.PlannedQuantity.Value : Math.Max(1, output.TotalQuantity),
                Unit = order.Uom ?? ProductionDefaults.Unit,
                PlannedStart = order.PlannedStartDate,
                PlannedEnd = order.PlannedEndDate,
                StartedAt = output.StartTime ?? order.ActualStartDate ?? ctx.When(now),
                AssetId = output.MachineId ?? order.AssetId,
                Remarks = "Recorded by shop-floor execution",
                Status = ProductionStatuses.InProgress,
                ClientId = order.ClientId,
                TenantId = order.TenantId,
                CreatedBy = ctx.UserName,
                CreatedAt = now
            };

            run = await _production.CreateAsync(run, ct);
        }

        run.ActualQty += output.GoodQuantity + output.RejectQuantity + output.ScrapQuantity;
        run.RejectQty += output.RejectQuantity + output.ScrapQuantity;
        run.DowntimeMinutes += output.DowntimeMinutes ?? 0;
        run.BatchNo ??= order.BatchNo;
        run.UpdatedAt = now;
        run.UpdatedBy = ctx.UserName;
        await _production.UpdateAsync(run.Id, run, ct);

        return run;
    }

    /// <summary>Closes the job's open run when the job completes (Completed) or is cancelled (Cancelled when it never produced).</summary>
    public async Task CloseRunAsync(JobOrder order, bool cancelled, OpContext ctx, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        foreach (var run in (await _production.GetByJobIdAsync(order.Id, ct))
                     .Where(r => !r.IsDeleted && ProductionMath.StoredStatus(r) is ProductionStatuses.InProgress or ProductionStatuses.OnHold or ProductionStatuses.Planned))
        {
            run.Status = cancelled && run.ActualQty <= 0 ? ProductionStatuses.Cancelled : ProductionStatuses.Completed;
            run.EndedAt ??= ctx.When(now);
            run.UpdatedAt = now;
            run.UpdatedBy = ctx.UserName;
            await _production.UpdateAsync(run.Id, run, ct);
        }
    }

    /// <summary>Hold / resume the job's open run with the job.</summary>
    public async Task HoldRunAsync(JobOrder order, bool hold, CancellationToken ct)
    {
        foreach (var run in (await _production.GetByJobIdAsync(order.Id, ct)).Where(r => !r.IsDeleted))
        {
            var status = ProductionMath.StoredStatus(run);

            if ((hold && status == ProductionStatuses.InProgress) || (!hold && status == ProductionStatuses.OnHold))
            {
                run.Status = hold ? ProductionStatuses.OnHold : ProductionStatuses.InProgress;
                run.UpdatedAt = DateTime.UtcNow;
                await _production.UpdateAsync(run.Id, run, ct);
            }
        }
    }

    // ------------------------------------------------------------------ Traceability

    /// <summary>
    /// The order's batch on Traceability: created on first output (batch no. = the order's batch, else its job order no.),
    /// then its quantity grows with each output; consumed lots are added as inputs (linked to their own trace when one
    /// exists), the run, machine and operator are filled in, and each output is an event.
    /// </summary>
    public async Task<TraceRecord> TraceBatchAsync(
        JobOrder order, ProductionOutput output, ProductionRecord? run, IReadOnlyList<MaterialConsumption> consumed, OpContext ctx, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var batchNo = order.BatchNo ?? order.JobOrderNo;
        var all = await _traces.GetAllForClientAsync(order.ClientId, null, ct);
        var trace = all.FirstOrDefault(t => string.Equals(t.BatchNo, batchNo, StringComparison.OrdinalIgnoreCase));
        var isNew = trace is null;

        trace ??= new TraceRecord
        {
            TraceId = await _traces.NextNumberAsync(order.ClientId, "trace_id", $"{TraceDefaults.Prefix}{now.Year}-", 4, ct),
            TraceType = TraceDefaults.DefaultType,
            BatchNo = batchNo,
            Product = order.ProductName ?? order.JobName,
            Unit = order.Uom ?? "Units",
            ProducedAt = ctx.When(now),
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        };

        trace.JobId ??= order.Id;
        trace.JobOrderNo ??= order.JobOrderNo;
        trace.JobName ??= order.JobName;
        trace.Process ??= order.ProcessCode ?? order.CurrentStageName;
        trace.ProductionRecordId ??= run?.Id;
        trace.Equipment ??= output.MachineId ?? order.WorkCenterId;
        trace.Operator ??= output.Operator ?? ctx.UserName;
        trace.Location ??= order.LocationName;
        trace.Quantity += output.GoodQuantity;

        foreach (var (record, line) in consumed.SelectMany(r => r.Lines.Select(l => (r, l))).Where(x => x.l.BatchNo is not null))
        {
            var existing = trace.Inputs.FirstOrDefault(i => string.Equals(i.LotNo, line.BatchNo, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.MaterialCode ?? i.MaterialName, line.MaterialCode ?? line.MaterialName, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                continue; // a lot is listed once; its quantity is the consumption record's
            }

            trace.Inputs.Add(new TraceInput
            {
                Sequence = trace.Inputs.Count + 1,
                MaterialCode = line.MaterialCode,
                MaterialName = line.MaterialName,
                LotNo = line.BatchNo,
                Quantity = consumed.SelectMany(r => r.Lines).Where(l => string.Equals(l.BatchNo, line.BatchNo, StringComparison.OrdinalIgnoreCase)).Sum(l => l.Quantity),
                Uom = line.Uom,
                SourceTraceId = all.FirstOrDefault(t => string.Equals(t.BatchNo, line.BatchNo, StringComparison.OrdinalIgnoreCase))?.Id
            });
        }

        trace.Events.Add(new TraceEvent
        {
            Sequence = trace.Events.Count + 1,
            Step = $"Output {output.ProductionNo}",
            At = output.EndTime ?? ctx.When(now),
            By = ctx.UserName,
            Location = order.LocationName,
            Equipment = output.MachineId,
            Notes = $"Good {output.GoodQuantity}, reject {output.RejectQuantity}, rework {output.ReworkQuantity}, scrap {output.ScrapQuantity}"
        });

        trace.UpdatedAt = now;
        trace.UpdatedBy = ctx.UserName;

        if (isNew)
        {
            return await _traces.CreateAsync(trace, ct);
        }

        await _traces.UpdateAsync(trace.Id, trace, ct);
        return trace;
    }

    /// <summary>Sets the batch's quality result from a passed / failed quality stage.</summary>
    public async Task QualityAsync(JobOrder order, bool passed, string stageName, OpContext ctx, CancellationToken ct)
    {
        var batchNo = order.BatchNo ?? order.JobOrderNo;
        var trace = (await _traces.GetAllForClientAsync(order.ClientId, null, ct))
            .FirstOrDefault(t => string.Equals(t.BatchNo, batchNo, StringComparison.OrdinalIgnoreCase));

        if (trace is null)
        {
            return;
        }

        trace.QualityResult = passed ? "Pass" : "Fail";
        trace.Events.Add(new TraceEvent { Sequence = trace.Events.Count + 1, Step = $"{stageName}: {(passed ? "Pass" : "Fail")}", At = ctx.When(DateTime.UtcNow), By = ctx.UserName });
        trace.UpdatedAt = DateTime.UtcNow;
        await _traces.UpdateAsync(trace.Id, trace, ct);
    }

    // ------------------------------------------------------------------ Alerts

    /// <summary>Raises an alert on Alerts &amp; Notifications (unless one with the same title is still open for the same subject).</summary>
    public async Task<AlertMaster?> AlertAsync(
        string? clientId, string? tenantId, string title, string? description, string category, string severity,
        string? relatedType, string? relatedId, string? relatedTo, string? location, OpContext ctx, CancellationToken ct)
    {
        var open = await _alerts.FindAllAsync(
            new AlertQuery(clientId, [AlertStatuses.Open, AlertStatuses.Acknowledged, AlertStatuses.InProgress], null, null, relatedType, null, null, null, relatedTo, null, null, null, true),
            ct);

        if (open.Any(a => a.RelatedId == relatedId && string.Equals(a.Title, title, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return await AlertMasterEndpoints.RaiseAsync(
            new AlertMaster
            {
                Title = title,
                Description = description,
                Category = AlertDefaults.CategoryOf(category) ?? "Operations",
                Severity = AlertDefaults.SeverityOf(severity) ?? "Medium",
                RelatedType = relatedType,
                RelatedId = relatedId,
                RelatedTo = relatedTo,
                Location = location,
                RaisedAt = ctx.When(DateTime.UtcNow),
                Source = "Rule",
                RuleName = "WIP execution",
                ClientId = clientId,
                TenantId = tenantId
            },
            null,
            ctx.UserName,
            _alerts,
            _channels,
            ct);
    }

    /// <summary>Alert category of an issue (Issues &amp; Delays type / source).</summary>
    public static string AlertCategoryOf(string? issueType, string? issueSource)
    {
        var text = $"{issueType} {issueSource}".ToLowerInvariant();

        if (text.Contains("compliance") || text.Contains("permit") || text.Contains("safety")) return "Compliance";
        if (text.Contains("sla") || text.Contains("delay")) return "SLA / Delay";
        if (text.Contains("iot") || text.Contains("device") || text.Contains("tracking") || text.Contains("routing")) return "IoT / Tracking";
        if (text.Contains("maint") || text.Contains("machine") || text.Contains("breakdown")) return "Maintenance";

        return "Operations";
    }
}
