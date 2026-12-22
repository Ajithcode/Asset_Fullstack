using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

// ============================================================================================
// Inventory integration
// ============================================================================================

/// <summary>BalanceAfter: the stock left after the posting, when Inventory reports it.</summary>
public sealed record InventoryPostingResult(string Status, string? TransactionId, string? Message, double? BalanceAfter = null);

/// <summary>
/// Inventory owns the stock ledger. WIP sends reservation / consumption / return requests through this port.
/// There is no Inventory service in this solution yet, so the default implementation queues postings as Pending.
/// Replace it with an HTTP client (or ERP / WMS connector) when the Inventory API exists.
/// </summary>
public interface IInventoryGateway
{
    bool IsConnected { get; }

    Task<InventoryPostingResult> PostConsumptionAsync(MaterialConsumption line, CancellationToken ct);

    Task<InventoryPostingResult> ReserveAsync(JobOrder order, JobTemplateMaterial material, CancellationToken ct);
}

public sealed class PendingInventoryGateway : IInventoryGateway
{
    public bool IsConnected => false;

    public Task<InventoryPostingResult> PostConsumptionAsync(MaterialConsumption line, CancellationToken ct) =>
        Task.FromResult(new InventoryPostingResult("Pending", null, "Inventory service not connected; queued for posting."));

    public Task<InventoryPostingResult> ReserveAsync(JobOrder order, JobTemplateMaterial material, CancellationToken ct) =>
        Task.FromResult(new InventoryPostingResult("Pending", null, "Inventory service not connected; reservation not made."));
}

// ============================================================================================
// Tracker command integration
// ============================================================================================

public sealed record DeviceCommandResult(bool Accepted, string Status, string? Message);

/// <summary>
/// Sends commands (e.g. blink LED) to trackers through IoT &amp; Tracking. The Tracking service has no device command
/// endpoint yet, so the default implementation reports Not Supported instead of pretending the command was sent.
/// </summary>
public interface IDeviceCommandGateway
{
    Task<DeviceCommandResult> BlinkAsync(string trackerOrAssetId, int seconds, CancellationToken ct);

    /// <summary>Ask the nearest RFID reader / gateway to read the tracker now and report its location.</summary>
    Task<DeviceCommandResult> RequestReadAsync(string trackerOrAssetId, CancellationToken ct);
}

public sealed class UnsupportedDeviceCommandGateway : IDeviceCommandGateway
{
    public Task<DeviceCommandResult> BlinkAsync(string trackerOrAssetId, int seconds, CancellationToken ct) =>
        Task.FromResult(new DeviceCommandResult(false, "NotSupported",
            "IoT & Tracking does not expose a device command service yet; the blink request was not sent."));

    public Task<DeviceCommandResult> RequestReadAsync(string trackerOrAssetId, CancellationToken ct) =>
        Task.FromResult(new DeviceCommandResult(false, "NotSupported",
            "IoT & Tracking does not expose a device command service yet; the RFID read request was not sent."));
}

// ============================================================================================
// Material consumption
// ============================================================================================

public sealed record ConsumeMaterialCommand(
    string? ItemCode,
    string? ItemName,
    string? MaterialId,
    double Quantity,
    string? Unit,
    int? StageNo,
    string? WarehouseId,
    string? BinId,
    string? BatchNo,
    string? SerialNo,
    double? UnitCost,
    double? ReturnedQuantity,
    double? ScrapQuantity,
    bool StockDeductedAtIssue,
    string? SubstitutionFor,
    string? SubstitutionReason,
    string? WipItemId,
    string? Remarks,
    double? PlannedQuantity = null);

/// <summary>
/// Records actual material use against a job / stage and hands the posting to Inventory. If stock was already
/// deducted at material issue, consumption is recorded for costing and genealogy only and is NOT posted again.
/// </summary>
public sealed class MaterialService
{
    private readonly IWipStore<MaterialConsumption> _lines;
    private readonly IInventoryGateway _inventory;
    private readonly JobExecutionService _engine;
    private readonly WipTrackingService _tracking;
    private readonly IWipStore<JobBomLine> _bom;

    public MaterialService(IWipStore<MaterialConsumption> lines, IInventoryGateway inventory, JobExecutionService engine, WipTrackingService tracking, IWipStore<JobBomLine> bom)
    {
        _lines = lines;
        _inventory = inventory;
        _engine = engine;
        _tracking = tracking;
        _bom = bom;
    }

    public IInventoryGateway Inventory => _inventory;

    /// <summary>The job's BOM line for a material (by id or code), if the job has a BOM.</summary>
    public async Task<JobBomLine?> BomLineAsync(JobOrder order, string? materialId, string? code, CancellationToken ct)
    {
        var lines = await _bom.FindAsync(_bom.Scope(order.ClientId) & _bom.Filter.Eq(x => x.JobOrderId, order.Id), cancellationToken: ct);
        return lines.FirstOrDefault(l => OperationText.Clean(materialId) is { } id && l.MaterialId == id)
            ?? lines.FirstOrDefault(l => OperationText.Clean(code) is { } c && string.Equals(l.MaterialCode, c, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Stock already left at material issue: the consumption must be from an issued batch and within what was issued.
    /// Returns null when allowed, else the conflict message.
    /// </summary>
    public static string? CheckIssued(JobBomLine line, string? batchNo, double quantity)
    {
        var batch = OperationText.Clean(batchNo);
        var batches = line.IssuedBatches.Where(b => OperationText.Clean(b.BatchNo) is not null).ToList();

        if (batches.Count > 0)
        {
            if (batch is null) return $"Scan the batch issued for {line.MaterialCode} ({string.Join(", ", batches.Select(b => b.BatchNo).Distinct())}).";
            if (!batches.Any(b => string.Equals(b.BatchNo, batch, StringComparison.OrdinalIgnoreCase)))
                return $"Batch {batch} is not the batch issued for {line.MaterialCode} ({string.Join(", ", batches.Select(b => b.BatchNo).Distinct())}). Scan the correct batch label.";

            var issuedOfBatch = batches.Where(b => string.Equals(b.BatchNo, batch, StringComparison.OrdinalIgnoreCase)).Sum(b => b.Quantity);
            var consumedOfBatch = batches.Where(b => string.Equals(b.BatchNo, batch, StringComparison.OrdinalIgnoreCase)).Sum(b => b.Consumed);
            if (consumedOfBatch + quantity > issuedOfBatch + 1e-9)
                return $"Only {Math.Round(issuedOfBatch - consumedOfBatch, 3)} {line.Uom} of {line.MaterialCode} batch {batch} is left of what was issued; {quantity} cannot be consumed.";
        }

        if (line.Consumed + quantity > line.Issued + 1e-9)
            return $"Only {Math.Round(line.Issued - line.Consumed, 3)} {line.Uom} of {line.MaterialCode} is left of what was issued ({line.Issued}); {quantity} cannot be consumed.";

        return null;
    }

    public IWipStore<MaterialConsumption> Lines => _lines;

    public bool InventoryConnected => _inventory.IsConnected;

    public async Task<OperationResult<MaterialConsumption>> ConsumeAsync(JobOrder order, ConsumeMaterialCommand cmd, OpContext ctx, CancellationToken ct)
    {
        var lifecycle = JobExecutionService.LifecycleOf(order);

        if (!JobLifecycle.Executable.Contains(lifecycle) && lifecycle != JobLifecycle.PendingVerification)
        {
            return OperationResult<MaterialConsumption>.Conflict($"Material cannot be consumed while the job order is {lifecycle}.");
        }

        var errors = new Dictionary<string, string[]>();
        if (OperationText.Clean(cmd.ItemCode) is null && OperationText.Clean(cmd.MaterialId) is null) errors["ItemCode"] = ["Item code is required."];
        if (cmd.Quantity <= 0) errors["Quantity"] = ["Consumed quantity must be greater than 0."];
        if (cmd.ReturnedQuantity is < 0 || cmd.ScrapQuantity is < 0) errors["Quantity"] = ["Returned / scrap quantities cannot be negative."];
        if (OperationText.Clean(cmd.SubstitutionFor) is not null && OperationText.Clean(cmd.SubstitutionReason) is null)
            errors["SubstitutionReason"] = ["Give a reason for the material substitution."];
        if (errors.Count > 0) return OperationResult<MaterialConsumption>.Invalid(errors);

        var planned = order.Materials.FirstOrDefault(m =>
            (cmd.MaterialId is not null && m.MaterialId == cmd.MaterialId)
            || (cmd.ItemCode is not null && string.Equals(m.MaterialCode, cmd.ItemCode.Trim(), StringComparison.OrdinalIgnoreCase)));

        // Stock left at issue: consume only from the issued batch and never more than was issued.
        var bomLine = await BomLineAsync(order, cmd.MaterialId, cmd.ItemCode, ct);
        if (cmd.StockDeductedAtIssue && bomLine is not null
            && CheckIssued(bomLine, cmd.BatchNo, cmd.Quantity + (cmd.ScrapQuantity ?? 0)) is { } refused)
        {
            return OperationResult<MaterialConsumption>.Conflict(refused);
        }

        var unitCost = cmd.UnitCost ?? planned?.UnitCost ?? 0;
        var now = DateTime.UtcNow;
        var stageNo = cmd.StageNo ?? order.CurrentStageNo;

        var record = new MaterialConsumption
        {
            ConsumptionRef = await _lines.NextNumberAsync(order.ClientId, "consumption_ref", MaterialConsumptionDefaults.RefPrefix, 6, ct),
            JobId = order.Id,
            JobOrderNo = order.JobOrderNo,
            JobOrderName = order.JobName,
            ProcessMasterId = order.ProcessMasterId,
            ProcessName = order.ProcessCode,
            StageNo = stageNo,
            StageName = stageNo == order.CurrentStageNo ? order.CurrentStageName : $"Stage {stageNo}",
            LocationId = order.LocationId,
            LocationName = order.LocationName,
            AssetId = order.AssetId,
            IssueType = stageNo is null ? MaterialConsumptionDefaults.AgainstJob : "Against Stage",
            Lines =
            [
                new MaterialConsumptionLine
                {
                    MaterialId = OperationText.Clean(cmd.MaterialId) ?? planned?.MaterialId,
                    MaterialCode = OperationText.Clean(cmd.ItemCode) ?? planned?.MaterialCode,
                    MaterialName = OperationText.Clean(cmd.ItemName) ?? planned?.MaterialName ?? OperationText.Clean(cmd.ItemCode) ?? "Material",
                    Quantity = cmd.Quantity + (cmd.ScrapQuantity ?? 0),
                    Uom = OperationText.Clean(cmd.Unit) ?? planned?.Unit,
                    UnitCost = unitCost,
                    BatchNo = OperationText.Clean(cmd.BatchNo),
                    PlannedQuantity = cmd.PlannedQuantity ?? (planned is null ? null : planned.Quantity * Math.Max(1, order.PlannedQuantity ?? 1)),
                    Remarks = OperationText.Clean(cmd.Remarks)
                }
            ],
            QuantityPlanned = planned is null ? null : planned.Quantity * Math.Max(1, order.PlannedQuantity ?? 1),
            QuantityReturned = cmd.ReturnedQuantity,
            QuantityScrap = cmd.ScrapQuantity,
            WarehouseId = OperationText.Clean(cmd.WarehouseId),
            BinId = OperationText.Clean(cmd.BinId),
            SerialNo = OperationText.Clean(cmd.SerialNo),
            WipItemId = OperationText.Clean(cmd.WipItemId),
            StockDeductedAtIssue = cmd.StockDeductedAtIssue,
            SubstitutionFor = OperationText.Clean(cmd.SubstitutionFor),
            SubstitutionReason = OperationText.Clean(cmd.SubstitutionReason),
            Remarks = OperationText.Clean(cmd.Remarks),
            ConsumedByName = ctx.UserName,
            ConsumedOn = ctx.When(now),
            Source = EventSources.Normalize(ctx.Source),
            DeviceId = ctx.DeviceId,
            // Actual use on the shop floor is booked to the job straight away (the Material Consumption screen's Posted).
            Status = MaterialConsumptionStatuses.Posted,
            PostedBy = ctx.UserName,
            PostedAt = now,
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        };

        // The stock ledger belongs to Inventory: post once, never when stock already left at material issue.
        if (record.StockDeductedAtIssue)
        {
            record.InventoryPostingStatus = "Not Required";
            record.InventoryPostingMessage = "Stock deducted at material issue; consumption recorded without a second deduction.";
        }
        else
        {
            var posting = await _inventory.PostConsumptionAsync(record, ct);
            record.InventoryPostingStatus = posting.Status;
            record.InventoryTransactionId = posting.TransactionId;
            record.InventoryPostingMessage = posting.Message;
            record.Lines[0].InventoryAfter = posting.BalanceAfter;
        }

        MaterialConsumptionDefaults.Recalculate(record);
        record = await _lines.CreateAsync(record, ct);

        // The BOM line's consumed figure (and the issued batch's) for the operator console.
        if (bomLine is not null)
        {
            var qty = cmd.Quantity + (cmd.ScrapQuantity ?? 0);
            bomLine.Consumed = Math.Round(bomLine.Consumed + qty, 3);
            if (OperationText.Clean(cmd.BatchNo) is { } b)
            {
                var same = bomLine.IssuedBatches.Where(x => string.Equals(x.BatchNo, b, StringComparison.OrdinalIgnoreCase)).ToList();
                var batch = same.FirstOrDefault(x => x.Quantity - x.Consumed > 1e-9) ?? same.FirstOrDefault();
                if (batch is not null) batch.Consumed = Math.Round(batch.Consumed + qty, 3);
            }

            bomLine.UpdatedBy = ctx.UserName;
            bomLine.UpdatedAt = now;
            await _bom.UpdateAsync(bomLine.Id, bomLine, ct);
        }

        var line = record.Lines[0];
        await _engine.RecordAsync(order, ExecutionEventTypes.MaterialConsumed, ctx, ct, quantity: cmd.Quantity,
            remarks: $"{line.MaterialCode ?? line.MaterialName} × {cmd.Quantity} {line.Uom} ({record.ConsumptionRef}, inventory {record.InventoryPostingStatus})");

        WipItem? item = cmd.WipItemId is null ? null : await _tracking.Items.GetScopedAsync(cmd.WipItemId, order.ClientId, ct);
        await _tracking.TraceAsync(item, TraceDimensions.Material, "Material consumed", ctx, ct, order: order, stageNo: record.StageNo,
            inputBatches: line.BatchNo is null ? null : [line.BatchNo], inputItemCodes: line.MaterialCode is null ? null : [line.MaterialCode], quantity: cmd.Quantity,
            remarks: record.SubstitutionFor is null ? null : $"Substitute for {record.SubstitutionFor}: {record.SubstitutionReason}");

        return OperationResult<MaterialConsumption>.Success(record);
    }

    /// <summary>Inventory's answer to a queued posting (Pending → Posted / Rejected / Reversed). The job-cost status is not changed.</summary>
    public async Task<OperationResult<MaterialConsumption>> SetPostingAsync(MaterialConsumption record, string status, string? message, string? transactionId, OpContext ctx, CancellationToken ct)
    {
        var allowed = new[] { "Pending", "Posted", "Rejected", "Reversed" };
        var normalized = allowed.FirstOrDefault(s => string.Equals(s, status?.Trim(), StringComparison.OrdinalIgnoreCase));

        if (normalized is null) return OperationResult<MaterialConsumption>.Invalid("Status", $"Status must be one of: {string.Join(", ", allowed)}.");

        if (record.StockDeductedAtIssue) return OperationResult<MaterialConsumption>.Conflict("Stock for this consumption was deducted at material issue; there is nothing to post.");

        record.InventoryPostingStatus = normalized;
        record.InventoryPostingMessage = OperationText.Clean(message) ?? record.InventoryPostingMessage;
        record.InventoryTransactionId = OperationText.Clean(transactionId) ?? record.InventoryTransactionId;
        record.UpdatedBy = ctx.UserName;
        record.UpdatedAt = DateTime.UtcNow;
        await _lines.UpdateAsync(record.Id, record, ct);

        return OperationResult<MaterialConsumption>.Success(record);
    }

    /// <summary>Planned (BOM × planned quantity) vs consumed per material for a job (Posted consumption records), with variance.</summary>
    public async Task<object> ReconcileAsync(JobOrder order, CancellationToken ct)
    {
        var records = await _lines.FindAsync(_lines.Scope(order.ClientId)
            & _lines.Filter.Or(_lines.Filter.Eq(x => x.JobId, order.Id), _lines.Filter.Eq(x => x.JobOrderNo, order.JobOrderNo))
            & _lines.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: ct);

        var used = records.SelectMany(r => r.Lines.Select(l => (Record: r, Line: l))).ToList();

        static string KeyOf(string? code, string? name) => code ?? name ?? "?";

        var keys = order.Materials.Select(m => KeyOf(m.MaterialCode, m.MaterialName))
            .Concat(used.Select(u => KeyOf(u.Line.MaterialCode, u.Line.MaterialName)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = keys.Select(key =>
        {
            var plan = order.Materials.FirstOrDefault(m => string.Equals(KeyOf(m.MaterialCode, m.MaterialName), key, StringComparison.OrdinalIgnoreCase));
            var mine = used.Where(u => string.Equals(KeyOf(u.Line.MaterialCode, u.Line.MaterialName), key, StringComparison.OrdinalIgnoreCase)).ToList();
            var consumed = mine.Sum(u => u.Line.Quantity);
            var returned = mine.Sum(u => u.Record.Lines.Count == 1 ? u.Record.QuantityReturned ?? 0 : 0);
            var scrap = mine.Sum(u => u.Record.Lines.Count == 1 ? u.Record.QuantityScrap ?? 0 : 0);
            var plannedQty = (plan?.Quantity ?? 0) * Math.Max(1, order.PlannedQuantity ?? 1);

            return new
            {
                itemCode = key,
                itemName = plan?.MaterialName ?? mine.FirstOrDefault().Line?.MaterialName,
                unit = plan?.Unit ?? mine.FirstOrDefault().Line?.Uom,
                planned = plannedQty,
                consumed,
                returned,
                scrap,
                variance = consumed - returned - plannedQty,
                variancePercent = plannedQty > 0 ? Math.Round(100 * (consumed - returned - plannedQty) / plannedQty, 2) : (double?)null,
                cost = Math.Round(mine.Sum(u => u.Line.LineCost), 2),
                pendingPostings = mine.Count(u => u.Record.InventoryPostingStatus == "Pending"),
                batches = mine.Select(u => u.Line.BatchNo).Where(b => b is not null).Distinct().ToList(),
                isSubstitute = plan is null && mine.Any(u => u.Record.SubstitutionFor is not null)
            };
        }).ToList();

        return new
        {
            jobOrderNo = order.JobOrderNo,
            inventoryConnected = _inventory.IsConnected,
            totalCost = rows.Sum(r => r.cost),
            lines = rows
        };
    }
}

// ============================================================================================
// Production output
// ============================================================================================

public sealed record RecordOutputCommand(
    int? StageNo,
    double? TotalQuantity,
    double GoodQuantity,
    double RejectQuantity,
    double ReworkQuantity,
    double ScrapQuantity,
    double? FirstPassQuantity,
    List<string>? RejectReasons,
    string? MachineId,
    string? Shift,
    double? IdealCycleTimeSeconds,
    double? PlannedProductionMinutes,
    double? RunTimeMinutes,
    double? DowntimeMinutes,
    DateTime? StartTime,
    DateTime? EndTime,
    List<string>? CompletedItemIds,
    List<string>? ScrappedItemIds,
    string? Remarks,
    bool? AllowOverPlan = null,
    string? OverPlanReason = null);

public sealed class ProductionService
{
    private readonly IWipStore<ProductionOutput> _outputs;
    private readonly IWipStore<MaterialConsumption> _materials;
    private readonly JobExecutionService _engine;
    private readonly WipTrackingService _tracking;
    private readonly WipScreenSync _sync;

    public ProductionService(IWipStore<ProductionOutput> outputs, IWipStore<MaterialConsumption> materials, JobExecutionService engine, WipTrackingService tracking, WipScreenSync sync)
    {
        _outputs = outputs;
        _materials = materials;
        _engine = engine;
        _tracking = tracking;
        _sync = sync;
    }

    public IWipStore<ProductionOutput> Outputs => _outputs;

    public async Task<OperationResult<ProductionOutput>> RecordAsync(JobOrder order, RecordOutputCommand cmd, OpContext ctx, CancellationToken ct)
    {
        var lifecycle = JobExecutionService.LifecycleOf(order);

        if (!JobLifecycle.Executable.Contains(lifecycle) && lifecycle != JobLifecycle.PendingVerification)
        {
            return OperationResult<ProductionOutput>.Conflict($"Output cannot be recorded while the job order is {lifecycle}.");
        }

        var parts = cmd.GoodQuantity + cmd.RejectQuantity + cmd.ReworkQuantity + cmd.ScrapQuantity;
        var errors = new Dictionary<string, string[]>();

        if (new[] { cmd.GoodQuantity, cmd.RejectQuantity, cmd.ReworkQuantity, cmd.ScrapQuantity }.Any(q => q < 0) || cmd.TotalQuantity is < 0)
            errors["Quantity"] = ["Quantities cannot be negative."];
        if (parts <= 0 && cmd.TotalQuantity is not > 0) errors["Quantity"] = ["Record at least one unit."];
        if (cmd.TotalQuantity is { } total && total + 0.0001 < parts)
            errors["TotalQuantity"] = [$"Total processed ({total}) is less than good + reject + rework + scrap ({parts})."];
        if (cmd.FirstPassQuantity is { } fp && (fp < 0 || fp > cmd.GoodQuantity + 0.0001))
            errors["FirstPassQuantity"] = ["First-pass quantity must be between 0 and the good quantity."];
        if ((cmd.RejectQuantity > 0 || cmd.ScrapQuantity > 0) && OperationText.CleanList(cmd.RejectReasons).Count == 0)
            errors["RejectReasons"] = ["Give at least one reject / scrap reason."];
        if (cmd.StartTime is { } s && cmd.EndTime is { } e && e < s) errors["EndTime"] = ["End time cannot be before start time."];
        if (errors.Count > 0) return OperationResult<ProductionOutput>.Invalid(errors);

        // Output over plan: the stage's good + reject so far plus this record must stay within the order's planned quantity.
        if (order.PlannedQuantity is > 0 && cmd.AllowOverPlan != true)
        {
            var stageNo = cmd.StageNo ?? order.CurrentStageNo;
            var stage = stageNo is null ? null : (await _engine.StagesOfAsync(order.Id, ct)).FirstOrDefault(s => s.StageNo == stageNo);
            var sofar = stage is null ? order.GoodQuantity + order.RejectQuantity : stage.GoodQuantity + stage.RejectQuantity;
            if (sofar + cmd.GoodQuantity + cmd.RejectQuantity > order.PlannedQuantity.Value + 1e-9)
            {
                return OperationResult<ProductionOutput>.Conflict(
                    $"Output would exceed the planned quantity: {sofar} recorded{(stage is null ? string.Empty : $" at {stage.StageName}")} + {cmd.GoodQuantity + cmd.RejectQuantity} > {order.PlannedQuantity}. Send allowOverPlan = true (with overPlanReason) to record it anyway.");
            }
        }

        var now = DateTime.UtcNow;
        var consumed = await _materials.FindAsync(_materials.Scope(order.ClientId) & _materials.Filter.Eq(x => x.JobId, order.Id)
            & _materials.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: ct);
        var inputBatches = consumed
            .SelectMany(m => m.Lines.Select(l => l.BatchNo)).Where(b => b is not null).Cast<string>().Distinct().ToList();

        var output = await _outputs.CreateAsync(new ProductionOutput
        {
            ProductionNo = await _outputs.NextNumberAsync(order.ClientId, "production_no", "PRD-", 6, ct),
            JobOrderId = order.Id,
            JobOrderNo = order.JobOrderNo,
            ProcessCode = order.ProcessCode,
            StageNo = cmd.StageNo ?? order.CurrentStageNo,
            ProductCode = order.ProductCode,
            ProductName = order.ProductName ?? order.JobName,
            BatchNo = order.BatchNo,
            Uom = order.Uom,
            WorkCenterId = order.WorkCenterId,
            ProductionLine = order.ProductionLine,
            MachineId = OperationText.Clean(cmd.MachineId) ?? order.AssetId,
            Shift = OperationText.Clean(cmd.Shift),
            Operator = ctx.UserName,
            PlannedQuantity = order.PlannedQuantity,
            TotalQuantity = cmd.TotalQuantity ?? parts,
            GoodQuantity = cmd.GoodQuantity,
            RejectQuantity = cmd.RejectQuantity,
            ReworkQuantity = cmd.ReworkQuantity,
            ScrapQuantity = cmd.ScrapQuantity,
            FirstPassQuantity = cmd.FirstPassQuantity,
            RejectReasons = OperationText.CleanList(cmd.RejectReasons),
            IdealCycleTimeSeconds = cmd.IdealCycleTimeSeconds,
            PlannedProductionMinutes = cmd.PlannedProductionMinutes,
            RunTimeMinutes = cmd.RunTimeMinutes,
            DowntimeMinutes = cmd.DowntimeMinutes,
            StartTime = cmd.StartTime,
            EndTime = cmd.EndTime ?? ctx.When(now),
            Source = EventSources.Normalize(ctx.Source),
            DeviceEventId = ctx.DeviceEventId,
            PostingStatus = "Pending",
            Status = "Recorded",
            Remarks = OperationText.Clean(cmd.Remarks),
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        }, ct);

        await _engine.RecordQuantitiesAsync(order, cmd.GoodQuantity, cmd.RejectQuantity, cmd.ReworkQuantity, cmd.ScrapQuantity, ctx, ct, output.StageNo);

        // Production / Output and Traceability screens.
        var run = await _sync.OutputAsync(order, output, ctx, ct);
        var trace = await _sync.TraceBatchAsync(order, output, run, consumed, ctx, ct);
        output.PostingStatus = "Posted";
        output.Remarks = OperationText.Clean(cmd.Remarks) ?? $"Run {run.ProductionNo}, trace {trace.TraceId}";
        await _outputs.UpdateAsync(output.Id, output, ct);

        foreach (var id in OperationText.CleanList(cmd.CompletedItemIds))
        {
            if (await _tracking.Items.GetScopedAsync(id, order.ClientId, ct) is not { } item) continue;
            item.WipStatus = WipItemStatuses.Completed;
            item.QualityStatus = item.QualityStatus == WipQualityStatuses.Pending ? WipQualityStatuses.Passed : item.QualityStatus;
            item.CompletedAt = ctx.When(now);
            await _tracking.SaveItemAsync(item, ctx, ct);
            await _tracking.TraceAsync(item, TraceDimensions.Output, "Output posted", ctx, ct, order: order, inputBatches: inputBatches, quantity: item.Quantity, result: "Good");
        }

        foreach (var id in OperationText.CleanList(cmd.ScrappedItemIds))
        {
            if (await _tracking.Items.GetScopedAsync(id, order.ClientId, ct) is not { } item) continue;
            item.WipStatus = WipItemStatuses.Scrapped;
            item.QualityStatus = WipQualityStatuses.Scrapped;
            await _tracking.SaveItemAsync(item, ctx, ct);
            await _tracking.TraceAsync(item, TraceDimensions.Quality, "Scrapped", ctx, ct, order: order, result: "Scrap",
                remarks: string.Join(", ", output.RejectReasons));
        }

        // Batch-level genealogy: the order's output batch made from the consumed input batches.
        await _tracking.TraceAsync(null, TraceDimensions.Output, "Batch output", ctx, ct, order: order, stageNo: output.StageNo,
            inputBatches: inputBatches, batchNo: order.BatchNo, quantity: cmd.GoodQuantity, result: $"Good {cmd.GoodQuantity}, reject {cmd.RejectQuantity}");

        return OperationResult<ProductionOutput>.Success(output);
    }
}

// ============================================================================================
// Issues & delays
// ============================================================================================

public sealed record RaiseIssueCommand(
    string Title,
    string? IssueType,
    string? Description,
    string? Severity,
    string? Priority,
    string? IssueSource,
    string? SourceRef,
    int? StageNo,
    string? StationId,
    string? LocationId,
    string? AssetId,
    double? EstimatedDelayMinutes,
    bool StartsDelay,
    string? AssignedOwner,
    string? MaterialShortageItem,
    double? AffectedQuantity,
    List<string>? EvidenceUrls,
    string? DedupKey,
    int? ResolutionSlaMinutes);

/// <summary>
/// Alerts signal an event, issues need resolving, delays measure schedule impact. Automatic issues are de-duplicated by key.
/// </summary>
public sealed class IssueService
{
    private readonly IWipStore<IssueMaster> _issues;
    private readonly JobExecutionService _engine;
    private readonly WipScreenSync _sync;

    public IssueService(IWipStore<IssueMaster> issues, JobExecutionService engine, WipScreenSync sync)
    {
        _issues = issues;
        _engine = engine;
        _sync = sync;
    }

    public IWipStore<IssueMaster> Issues => _issues;

    public async Task<(IssueMaster Issue, bool Created)> RaiseAsync(JobOrder? order, string? clientId, string? tenantId, RaiseIssueCommand cmd, OpContext ctx, CancellationToken ct)
    {
        clientId = order?.ClientId ?? clientId;

        if (OperationText.Clean(cmd.DedupKey) is { } key)
        {
            var open = await _issues.FirstOrDefaultAsync(_issues.Scope(clientId) & _issues.Filter.Eq(x => x.DedupKey, key)
                & _issues.Filter.Nin(x => x.Status, IssueStatuses.Done), cancellationToken: ct);
            if (open is not null) return (open, false);
        }

        var now = DateTime.UtcNow;
        var detected = ctx.When(now);
        var issue = await _issues.CreateAsync(new IssueMaster
        {
            IssueId = await _issues.NextNumberAsync(clientId, "issue_id", "ISS-", 6, ct),
            Title = cmd.Title.Trim(),
            IssueType = OperationText.Clean(cmd.IssueType) ?? "Operational",
            Description = OperationText.Clean(cmd.Description) ?? cmd.Title.Trim(),
            Severity = OperationText.Clean(cmd.Severity) ?? "Medium",
            Priority = OperationText.Clean(cmd.Priority) ?? OperationText.Clean(cmd.Severity) ?? "Medium",
            IssueSource = OperationText.Clean(cmd.IssueSource) ?? "Manual",
            SourceRef = OperationText.Clean(cmd.SourceRef),
            JobId = order?.JobOrderNo,
            JobOrderId = order?.Id,
            StageNo = cmd.StageNo ?? order?.CurrentStageNo,
            StationId = OperationText.Clean(cmd.StationId) ?? order?.StationId,
            LocationId = OperationText.Clean(cmd.LocationId) ?? order?.LocationId,
            AssetId = OperationText.Clean(cmd.AssetId) ?? order?.AssetId,
            ReportedBy = ctx.UserName,
            ReportedDate = detected,
            DetectedAt = detected,
            DelayStart = cmd.StartsDelay ? detected : null,
            EstimatedDelayMinutes = cmd.EstimatedDelayMinutes,
            AssignedOwner = OperationText.Clean(cmd.AssignedOwner),
            MaterialShortageItem = OperationText.Clean(cmd.MaterialShortageItem),
            AffectedQuantity = cmd.AffectedQuantity,
            EvidenceUrls = OperationText.CleanList(cmd.EvidenceUrls),
            DedupKey = OperationText.Clean(cmd.DedupKey),
            DueAt = cmd.ResolutionSlaMinutes is > 0 ? detected.AddMinutes(cmd.ResolutionSlaMinutes.Value) : null,
            Status = IssueStatuses.Open,
            ClientId = clientId,
            TenantId = order?.TenantId ?? tenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        }, ct);

        if (order is not null)
        {
            await _engine.RecordAsync(order, ExecutionEventTypes.IssueReported, ctx, ct, remarks: $"{issue.IssueId}: {issue.Title}");
        }

        // Shared alert engine: every new issue is also an alert on Alerts & Notifications.
        await _sync.AlertAsync(issue.ClientId, issue.TenantId, issue.Title ?? issue.IssueId, $"{issue.IssueId}: {issue.Description}",
            WipScreenSync.AlertCategoryOf(issue.IssueType, issue.IssueSource), issue.Severity ?? "Medium",
            order is null ? "Other" : "Job Order", order?.Id ?? issue.Id, order?.JobOrderNo ?? issue.IssueId, order?.LocationName, ctx, ct);

        return (issue, true);
    }

    /// <summary>Resolve: closes the delay interval (actual delay = end − start) and records root cause / corrective action.</summary>
    public async Task<IssueMaster> ResolveAsync(IssueMaster issue, string? rootCauseCategory, string? rootCause, string? correctiveAction, string? remarks,
        string? verifiedBy, OpContext ctx, CancellationToken ct)
    {
        var now = ctx.When(DateTime.UtcNow);
        issue.Status = IssueStatuses.Resolved;
        issue.ClosedDate = now;
        issue.RootCauseCategory = OperationText.Clean(rootCauseCategory) ?? issue.RootCauseCategory;
        issue.RootCause = OperationText.Clean(rootCause) ?? issue.RootCause;
        issue.CorrectiveAction = OperationText.Clean(correctiveAction) ?? issue.CorrectiveAction;
        issue.ResolutionRemarks = OperationText.Clean(remarks) ?? issue.ResolutionRemarks;
        issue.ResolutionVerifiedBy = OperationText.Clean(verifiedBy);

        if (issue.DelayStart is { } start && issue.DelayEnd is null)
        {
            issue.DelayEnd = now;
            issue.ActualDelayMinutes = Math.Round((now - start).TotalMinutes, 1);
        }

        issue.UpdatedBy = ctx.UserName;
        issue.UpdatedAt = DateTime.UtcNow;
        await _issues.UpdateAsync(issue.Id, issue, ct);
        return issue;
    }

    public async Task<IssueMaster> ReopenAsync(IssueMaster issue, string reason, OpContext ctx, CancellationToken ct)
    {
        issue.ReopenHistory.Add(new IssueReopenEntry { ReopenedAt = ctx.When(DateTime.UtcNow), ReopenedBy = ctx.UserName, Reason = reason });
        issue.Status = IssueStatuses.Open;
        issue.ClosedDate = null;
        issue.ResolutionVerifiedBy = null;
        issue.UpdatedBy = ctx.UserName;
        issue.UpdatedAt = DateTime.UtcNow;
        await _issues.UpdateAsync(issue.Id, issue, ct);
        return issue;
    }
}
