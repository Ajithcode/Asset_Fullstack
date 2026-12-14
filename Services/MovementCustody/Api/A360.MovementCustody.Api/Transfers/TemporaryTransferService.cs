using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Transactions;
using MongoDB.Driver;
using A360.Repository.Sequences;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Transfers;

/// <summary>Configuration section "TemporaryTransfer".</summary>
public sealed class TemporaryTransferSettings
{
    public const string SectionName = "TemporaryTransfer";

    /// <summary>The longest loan, start to expected return.</summary>
    public int MaxDurationDays { get; set; } = 90;

    /// <summary>The movement type of the linked Movement Request per transfer type (must be in the Movement Type list).</summary>
    public Dictionary<string, string> MovementTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [TemporaryTransferTypes.InterSite] = "Inter-Site Transfer",
        [TemporaryTransferTypes.IntraSite] = "Transfer",
        [TemporaryTransferTypes.Department] = "Transfer",
        [TemporaryTransferTypes.Project] = "Deployment",
        [TemporaryTransferTypes.External] = "Loan"
    };

    /// <summary>Transfer types that get a returnable gate pass unless the request says otherwise.</summary>
    public List<string> GatePassByDefaultFor { get; set; } = [TemporaryTransferTypes.InterSite, TemporaryTransferTypes.External];

    /// <summary>Project statuses (WIP) a transfer may go to.</summary>
    public List<string> OpenProjectStatuses { get; set; } = ["Planned", "Active"];

    public string MovementTypeFor(string transferType) =>
        MovementTypes.TryGetValue(transferType, out var type) && !string.IsNullOrWhiteSpace(type) ? type : "Transfer";
}

/// <summary>
/// Temporary Asset Transfer: short-term loans of one asset. Each request is checked against the modules that own
/// its data (the asset in Assets, its current location in Current Location / Assets, sites and zones, departments
/// and suppliers in Master Data, projects in WIP, borrowers in User Management) and against what already holds the
/// asset (open movements, check-outs, reservations, other transfers, plus maintenance, inspection, WIP, contract and
/// compliance rules through the availability guard). Saving creates the linked Movement Request (MR-…) whose approval
/// the transfer follows; issuing dispatches it and the return receives it.
/// </summary>
public sealed class TemporaryTransferService(
    ITemporaryTransferRepository transfers,
    IAssetMovementRepository movements,
    AssetHoldings holdings,
    IAssetCurrentLocationRepository currentLocations,
    MovementCustodyIntegration integration,
    IMongoClient mongoClient,
    MovementApprovalSettings approvalSettings,
    IVerificationSourceReader places,
    ITransferSourceReader parties,
    TemporaryTransferSettings settings,
    ICurrentUserAccessor currentUser,
    IEventLogger? eventLogger = null,
    AssetAccessScope? accessScope = null)
{
    public const string EntityName = "Temporary Transfer";
    private const string MovementEntityName = "AssetMovement";
    private const string TransferSequencePrefix = "temporary_transfer_number_";
    private const string MovementSequencePrefix = "asset_movement_number_";
    private const string GatePassSequencePrefix = "gate_pass_number_";
    private const int PurposeMaxLength = 500;
    private const int TextMaxLength = 200;
    private const int RemarksMaxLength = 500;
    private static readonly char[] PathSeparators = ['›', '>', '/'];

    public static readonly IReadOnlyList<string> Conditions = ["New", "Good", "Fair", "Poor", "Damaged"];

    public ICurrentUserAccessor CurrentUser { get; } = currentUser;

    public TemporaryTransferSettings Settings { get; } = settings;

    public IVerificationSourceReader Places { get; } = places;

    public ITransferSourceReader Parties { get; } = parties;

    // ================================================================ Reads

    public async Task<IResult> ListAsync(TemporaryTransferFilter filter, CancellationToken cancellationToken)
    {
        var overdueOnly = string.Equals(filter.Status?.Trim(), TemporaryTransferStatus.Overdue, StringComparison.OrdinalIgnoreCase);
        var extensionOnly = string.Equals(filter.Status?.Trim(), "Extension Requested", StringComparison.OrdinalIgnoreCase);
        var query = filter with
        {
            ClientId = ClientScope(CurrentUser, filter.ClientId),
            Status = overdueOnly || extensionOnly ? null : filter.Status
        };

        var found = await SyncAsync(await transfers.SearchAsync(query, cancellationToken), cancellationToken);
        var now = DateTime.UtcNow;
        return Results.Ok(found
            .Where(transfer => !overdueOnly || IsOverdue(transfer, now))
            .Where(transfer => !extensionOnly || transfer.PendingExtension is not null)
            .Select(transfer => Map(transfer, null, now))
            .ToList());
    }

    public async Task<IResult> GetAsync(string id, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        var movement = await movements.GetByIdAsync(transfer.MovementId, cancellationToken);
        return Results.Ok(Map(transfer, movement, DateTime.UtcNow));
    }

    public async Task<IResult> SummaryAsync(string? clientId, CancellationToken cancellationToken)
    {
        var all = await SyncAsync(await transfers.SearchAsync(
            new TemporaryTransferFilter(null, null, null, null, null, ClientScope(CurrentUser, clientId)), cancellationToken), cancellationToken);
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var durations = all
            .Where(transfer => transfer.Status == TemporaryTransferStatus.Returned && transfer.IssuedAt is not null && transfer.ReturnedAt is not null)
            .Select(transfer => (transfer.ReturnedAt!.Value - transfer.IssuedAt!.Value).TotalDays)
            .ToList();

        var byStatus = TemporaryTransferStatus.All.ToDictionary(status => status, status => all.Count(transfer => transfer.Status == status));
        byStatus[TemporaryTransferStatus.Overdue] = all.Count(transfer => IsOverdue(transfer, now));

        return Results.Ok(new TemporaryTransferSummaryResponse(
            all.Count(transfer => TemporaryTransferStatus.Out.Contains(transfer.Status!)),
            byStatus[TemporaryTransferStatus.Overdue],
            all.Count(transfer => transfer.Status == TemporaryTransferStatus.Returned && transfer.ReturnedAt >= monthStart),
            durations.Count == 0 ? null : Math.Round(durations.Average(), 1),
            all.Count(transfer => transfer.PendingExtension is not null),
            byStatus));
    }

    /// <summary>The asset as the form shows it once picked: its details, "From" and whether it is free for the dates.</summary>
    public async Task<IResult> AssetSourceAsync(string assetId, DateTime? startDate, DateTime? expectedReturnDate, string? transferType, CancellationToken cancellationToken)
    {
        var asset = await integration.Assets.GetAsync(assetId, cancellationToken);
        if (asset is null || !SameClient(asset.ClientId))
        {
            return Results.NotFound(new { message = $"Asset '{assetId}' was not found in Assets." });
        }

        var from = await FromLocationAsync(asset, cancellationToken);
        var start = (startDate ?? DateTime.UtcNow).Date;
        var end = (expectedReturnDate ?? start.AddDays(7)).Date;
        var type = Canonical(transferType, TemporaryTransferTypes.All) ?? TemporaryTransferTypes.InterSite;
        var blocks = (await integration.Guard.CheckAsync(Availability(asset.Id, Settings.MovementTypeFor(type), null, start, end, null), cancellationToken))
            .Concat(await HoldingBlocksAsync(asset, start, end, null, cancellationToken))
            .Select(block => block.ToString())
            .Distinct()
            .ToList();
        if (!asset.IsTransactable)
        {
            blocks.Insert(0, $"Assets: {asset.Code} is {asset.Lifecycle}");
        }

        return Results.Ok(new TransferAssetSourceResponse(AssetOf(asset), asset.OperationalStatus, from, blocks.Count == 0, blocks));
    }

    // ================================================================ Create / edit / delete

    public async Task<IResult> CreateAsync(TemporaryTransferRequest request, CancellationToken cancellationToken)
    {
        var clientId = ClientScope(CurrentUser, request.ClientId);
        var errors = new Dictionary<string, string[]>();
        if (request.StartDate is { } start && start.Date < DateTime.UtcNow.Date.AddDays(-1))
        {
            errors["StartDate"] = ["Start Date cannot be in the past"];
        }

        var transfer = new TemporaryTransfer { ClientId = clientId, TenantId = CurrentUser.GetCurrentUser()?.TenantId };
        var (problem, asset) = await ApplyAsync(transfer, request, clientId, errors, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var actor = Actor(CurrentUser);
        try
        {
            var saved = await integration.Guard.SaveAsync(
                Availability(asset!.Id, transfer.MovementType, transfer.Destination.SiteId, transfer.StartDate, transfer.ExpectedReturnDate, null),
                async token =>
                {
                    await ThrowIfHeldAsync(asset, transfer.StartDate, transfer.ExpectedReturnDate, null, token);
                    var now = DateTime.UtcNow;
                    transfer.TransferNumber = await integration.NextNumberAsync(EntityName,
                        new NumberingDefault($"{TransferSequencePrefix}{now.Year}", next => $"TT-{now.Year}-{next:D4}"), clientId, token);

                    var movement = new AssetMovement
                    {
                        MovementNumber = await integration.NextNumberAsync("Asset Movement",
                            new NumberingDefault($"{MovementSequencePrefix}{now.Year}", next => $"MR-{now.Year}-{next:D4}"), clientId, token),
                        Status = AssetMovementStatus.Requested,
                        RequestedBy = actor,
                        RequestedByName = actor,
                        RequestedAt = now,
                        ClientId = clientId,
                        TenantId = transfer.TenantId,
                        CreatedBy = actor,
                        CreatedAt = now
                    };
                    FillMovement(movement, transfer);
                    var approvers = await integration.MovementApproversAsync([asset.Id], clientId, token);
                    movement.ApprovalSteps = MovementWorkflow.BuildSteps(approvers, approvalSettings);
                    MovementWorkflow.Start(movement);
                    await movements.CreateAsync(movement, token);

                    transfer.MovementId = movement.Id;
                    transfer.MovementNumber = movement.MovementNumber;
                    transfer.Status = TemporaryTransferStatus.Requested;
                    transfer.RequestedBy = actor;
                    transfer.RequestedAt = now;
                    transfer.CreatedBy = transfer.UpdatedBy = actor;
                    transfer.CreatedAt = now;
                    transfer.UpdatedAt = now;
                    await transfers.CreateAsync(transfer, token);
                    return (transfer, movement);
                },
                cancellationToken: cancellationToken);

            await LogAsync(saved.transfer, "Created", cancellationToken);
            await LogMovementAsync(saved.movement, $"{saved.movement.MovementNumber}: requested for {saved.transfer.TransferNumber}", "Created", cancellationToken);
            return Results.Created($"/api/temporary-transfers/{saved.transfer.Id}", Map(saved.transfer, saved.movement, DateTime.UtcNow));
        }
        catch (AvailabilityBlockedException blocked)
        {
            return MovementCustodyIntegration.Blocked(blocked, "AssetId", _ => asset!.Code);
        }
    }

    /// <summary>Edits a transfer that no approver has acted on yet; the linked Movement Request is changed with it.</summary>
    public async Task<IResult> UpdateAsync(string id, TemporaryTransferRequest request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (transfer.Status != TemporaryTransferStatus.Requested)
        {
            return Conflict("Status", $"A transfer that is {transfer.Status} cannot be edited.");
        }

        var movement = await movements.GetByIdAsync(transfer.MovementId, cancellationToken);
        if (movement is null || movement.Status != AssetMovementStatus.Requested
            || movement.ApprovalSteps.Any(step => step.Status is MovementApprovalStepStatus.Approved or MovementApprovalStepStatus.Rejected))
        {
            return Conflict("Status", $"{transfer.MovementNumber} is already being approved; cancel the transfer and request a new one.");
        }

        var errors = new Dictionary<string, string[]>();
        var (problem, asset) = await ApplyAsync(transfer, request, transfer.ClientId, errors, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            await integration.Guard.SaveAsync(
                Availability(asset!.Id, transfer.MovementType, transfer.Destination.SiteId, transfer.StartDate, transfer.ExpectedReturnDate, movement.Id),
                async token =>
                {
                    await ThrowIfHeldAsync(asset, transfer.StartDate, transfer.ExpectedReturnDate, transfer.Id, token);
                    FillMovement(movement, transfer);
                    var approvers = await integration.MovementApproversAsync([asset.Id], transfer.ClientId, token);
                    movement.ApprovalSteps = MovementWorkflow.BuildSteps(approvers, approvalSettings);
                    MovementWorkflow.Start(movement);
                    Stamp(movement, CurrentUser);
                    Stamp(transfer, CurrentUser);
                    await movements.UpdateAsync(movement.Id, movement, token);
                    await transfers.UpdateAsync(transfer.Id, transfer, token);
                    return true;
                },
                cancellationToken: cancellationToken);
        }
        catch (AvailabilityBlockedException blocked)
        {
            return MovementCustodyIntegration.Blocked(blocked, "AssetId", _ => asset!.Code);
        }

        await LogAsync(transfer, "Updated", cancellationToken);
        return Results.Ok(Map(transfer, movement, DateTime.UtcNow));
    }

    /// <summary>
    /// Deletes a transfer that never went out: a Requested one (its Movement Request is cancelled), or one that was
    /// rejected or cancelled. Loans that were issued are kept as records.
    /// </summary>
    public async Task<IResult> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (transfer.Status is not (TemporaryTransferStatus.Requested or TemporaryTransferStatus.Rejected or TemporaryTransferStatus.Cancelled))
        {
            return Conflict("Status", transfer.Status == TemporaryTransferStatus.Approved
                ? "An approved transfer cannot be deleted; cancel it instead."
                : $"A transfer that is {transfer.Status} cannot be deleted; it is kept as a record.");
        }

        if (transfer.Status == TemporaryTransferStatus.Requested)
        {
            await CancelMovementAsync(transfer, $"Temporary transfer {transfer.TransferNumber} deleted", cancellationToken);
        }

        transfer.IsDeleted = true;
        Stamp(transfer, CurrentUser);
        await transfers.UpdateAsync(transfer.Id, transfer, cancellationToken);
        await LogAsync(transfer, "Deleted", cancellationToken);
        return Results.NoContent();
    }

    // ================================================================ Lifecycle

    /// <summary>Hands the asset over: the Movement Request is dispatched and the gate pass issued.</summary>
    public async Task<IResult> IssueAsync(string id, IssueTransferRequest? request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (transfer.Status != TemporaryTransferStatus.Approved)
        {
            return Conflict("Status", transfer.Status == TemporaryTransferStatus.Requested
                ? $"{transfer.MovementNumber} is still waiting for approval."
                : $"A transfer that is {transfer.Status} cannot be issued.");
        }

        var now = DateTime.UtcNow;
        var issuedAt = request?.IssuedAt?.ToUniversalTime() ?? now;
        var errors = new Dictionary<string, string[]>();
        var condition = Condition(request?.ConditionOut, "ConditionOut", errors);
        if (issuedAt > now.AddMinutes(5))
        {
            errors["IssuedAt"] = ["Issued At cannot be in the future"];
        }
        else if (issuedAt.Date < transfer.StartDate.AddDays(-1))
        {
            errors["IssuedAt"] = [$"The transfer starts on {transfer.StartDate:dd MMM yyyy}"];
        }

        var remarks = Remarks(request?.Remarks, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var movement = await movements.GetByIdAsync(transfer.MovementId, cancellationToken);
        if (movement is null || movement.Status != AssetMovementStatus.Approved)
        {
            return Conflict("Status", $"{transfer.MovementNumber} is {movement?.Status ?? "missing"}; it must be Approved to issue the asset.");
        }

        var actor = Actor(CurrentUser);
        movement.Status = AssetMovementStatus.InTransit;
        movement.DispatchedBy = actor;
        movement.DispatchedAt = issuedAt;
        movement.Remarks = remarks ?? movement.Remarks;
        Stamp(movement, CurrentUser);

        transfer.Status = TemporaryTransferStatus.Active;
        transfer.IssuedBy = actor;
        transfer.IssuedAt = issuedAt;
        transfer.ConditionOut = condition;
        if (transfer.GenerateGatePass && transfer.GatePass is null)
        {
            transfer.GatePass = new TransferGatePass
            {
                Number = await integration.NextNumberAsync("Gate Pass",
                    new NumberingDefault($"{GatePassSequencePrefix}{now.Year}", next => $"GP-{now.Year}-{next:D4}"), transfer.ClientId, cancellationToken),
                IssuedAt = issuedAt,
                ValidUntil = transfer.ExpectedReturnDate.AddDays(1).AddMilliseconds(-1)
            };
        }

        Stamp(transfer, CurrentUser);
        await MongoTransactionsSaveAsync(transfer, movement, cancellationToken);
        await LogAsync(transfer, "Issued", cancellationToken);
        await LogMovementAsync(movement, $"{movement.MovementNumber}: In Transit ({transfer.TransferNumber} issued)", "Updated", cancellationToken);
        return Results.Ok(Map(transfer, movement, now));
    }

    public async Task<IResult> InitiateReturnAsync(string id, InitiateReturnRequest? request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (transfer.Status != TemporaryTransferStatus.Active)
        {
            return Conflict("Status", $"A transfer that is {transfer.Status} cannot start a return.");
        }

        var errors = new Dictionary<string, string[]>();
        var remarks = Remarks(request?.Remarks, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        transfer.Status = TemporaryTransferStatus.ReturnInitiated;
        transfer.ReturnInitiatedBy = Actor(CurrentUser);
        transfer.ReturnInitiatedAt = DateTime.UtcNow;
        transfer.ReturnRemarks = remarks ?? transfer.ReturnRemarks;
        Stamp(transfer, CurrentUser);
        await transfers.UpdateAsync(transfer.Id, transfer, cancellationToken);
        await LogAsync(transfer, "Return Initiated", cancellationToken);
        return Results.Ok(Map(transfer, null, DateTime.UtcNow));
    }

    /// <summary>The asset is back: the Movement Request is received and the gate pass closed.</summary>
    public async Task<IResult> ReturnAsync(string id, ReturnTransferRequest? request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (!TemporaryTransferStatus.Out.Contains(transfer.Status!))
        {
            return Conflict("Status", $"A transfer that is {transfer.Status} cannot be returned.");
        }

        var now = DateTime.UtcNow;
        var returnedAt = request?.ReturnedAt?.ToUniversalTime() ?? now;
        var errors = new Dictionary<string, string[]>();
        var condition = Condition(request?.ConditionIn, "ConditionIn", errors);
        if (string.IsNullOrWhiteSpace(request?.ConditionIn))
        {
            errors["ConditionIn"] = ["The condition on return is required"];
        }

        if (returnedAt > now.AddMinutes(5))
        {
            errors["ReturnedAt"] = ["Returned At cannot be in the future"];
        }
        else if (transfer.IssuedAt is { } issued && returnedAt < issued)
        {
            errors["ReturnedAt"] = ["Returned At cannot be before the asset was issued"];
        }

        var remarks = Remarks(request?.Remarks, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var actor = Actor(CurrentUser);
        var movement = await movements.GetByIdAsync(transfer.MovementId, cancellationToken);
        if (movement is not null && movement.Status == AssetMovementStatus.InTransit)
        {
            movement.Status = AssetMovementStatus.Received;
            movement.ReceivedBy = actor;
            movement.ReceivedAt = returnedAt;
            movement.ReceivedCondition = condition;
            Stamp(movement, CurrentUser);
        }

        transfer.Status = TemporaryTransferStatus.Returned;
        transfer.ReturnedBy = actor;
        transfer.ReturnedAt = returnedAt;
        transfer.ConditionIn = condition;
        transfer.ReturnRemarks = remarks ?? transfer.ReturnRemarks;
        if (transfer.PendingExtension is { } pending)
        {
            pending.Status = TransferExtensionStatus.Rejected;
            pending.DecidedBy = actor;
            pending.DecidedAt = now;
            pending.Remarks = "Asset returned";
            transfer.Extensions.Add(pending);
            transfer.PendingExtension = null;
        }

        if (transfer.GatePass is { Status: TransferGatePassStatus.Open } pass)
        {
            pass.Status = TransferGatePassStatus.Closed;
            pass.ClosedAt = returnedAt;
        }

        Stamp(transfer, CurrentUser);
        await MongoTransactionsSaveAsync(transfer, movement, cancellationToken);
        await LogAsync(transfer, "Returned", cancellationToken);
        if (movement?.Status == AssetMovementStatus.Received)
        {
            await LogMovementAsync(movement, $"{movement.MovementNumber}: Received ({transfer.TransferNumber} returned)", "Updated", cancellationToken);
        }

        return Results.Ok(Map(transfer, movement, now));
    }

    /// <summary>Cancels a transfer before the asset goes out; its Movement Request is cancelled too.</summary>
    public async Task<IResult> CancelAsync(string id, CancelTransferRequest? request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (transfer.Status is not (TemporaryTransferStatus.Requested or TemporaryTransferStatus.Approved))
        {
            return Conflict("Status", TemporaryTransferStatus.Out.Contains(transfer.Status!)
                ? "The asset is out: record its return instead."
                : $"A transfer that is {transfer.Status} cannot be cancelled.");
        }

        var reason = Text.Clean(request?.Reason);
        if (reason is null || reason.Length > RemarksMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Reason"] = [reason is null ? "A reason is required to cancel the transfer" : $"Reason cannot exceed {RemarksMaxLength} characters"]
            });
        }

        await CancelMovementAsync(transfer, reason, cancellationToken);
        transfer.Status = TemporaryTransferStatus.Cancelled;
        transfer.CancelledBy = Actor(CurrentUser);
        transfer.CancelledAt = DateTime.UtcNow;
        transfer.CancelReason = reason;
        Stamp(transfer, CurrentUser);
        await transfers.UpdateAsync(transfer.Id, transfer, cancellationToken);
        await LogAsync(transfer, "Cancelled", cancellationToken);
        return Results.Ok(Map(transfer, null, DateTime.UtcNow));
    }

    // ================================================================ Extensions

    public async Task<IResult> RequestExtensionAsync(string id, ExtensionRequest request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (!TemporaryTransferStatus.Out.Contains(transfer.Status!) && transfer.Status != TemporaryTransferStatus.Approved)
        {
            return Conflict("Status", $"A transfer that is {transfer.Status} cannot be extended.");
        }

        if (transfer.PendingExtension is not null)
        {
            return Conflict("NewExpectedReturnDate", "An extension is already waiting for a decision.");
        }

        var errors = new Dictionary<string, string[]>();
        var reason = Text.Clean(request.Reason);
        if (reason is null)
        {
            errors["Reason"] = ["A reason is required"];
        }
        else if (reason.Length > RemarksMaxLength)
        {
            errors["Reason"] = [$"Reason cannot exceed {RemarksMaxLength} characters"];
        }

        var newDate = request.NewExpectedReturnDate?.Date;
        if (newDate is null)
        {
            errors["NewExpectedReturnDate"] = ["The new expected return date is required"];
        }
        else if (newDate <= transfer.ExpectedReturnDate)
        {
            errors["NewExpectedReturnDate"] = [$"Must be after the current expected return ({transfer.ExpectedReturnDate:dd MMM yyyy})"];
        }
        else if ((newDate.Value - transfer.StartDate).TotalDays > Settings.MaxDurationDays)
        {
            errors["NewExpectedReturnDate"] = [$"A loan cannot run longer than {Settings.MaxDurationDays} days"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        transfer.PendingExtension = new TransferExtension
        {
            PreviousReturnDate = transfer.ExpectedReturnDate,
            RequestedReturnDate = DateTime.SpecifyKind(newDate!.Value, DateTimeKind.Utc),
            Reason = reason!,
            RequestedBy = Actor(CurrentUser),
            RequestedAt = DateTime.UtcNow
        };
        Stamp(transfer, CurrentUser);
        await transfers.UpdateAsync(transfer.Id, transfer, cancellationToken);
        await LogAsync(transfer, "Extension Requested", cancellationToken);
        return Results.Ok(Map(transfer, null, DateTime.UtcNow));
    }

    /// <summary>Approves the pending extension if nothing else holds the asset in the added days.</summary>
    public async Task<IResult> DecideExtensionAsync(string id, bool approve, ExtensionDecisionRequest? request, CancellationToken cancellationToken)
    {
        var transfer = await LoadAsync(id, cancellationToken);
        if (transfer is null)
        {
            return NotFound();
        }

        if (transfer.PendingExtension is not { } pending)
        {
            return Conflict("Extension", "There is no extension waiting for a decision.");
        }

        var errors = new Dictionary<string, string[]>();
        var remarks = Remarks(request?.Remarks, errors);
        if (!approve && remarks is null)
        {
            errors["Remarks"] = ["A reason is required to reject the extension"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var actor = Actor(CurrentUser);
        var now = DateTime.UtcNow;
        AssetMovement? movement = null;
        if (approve)
        {
            var asset = await integration.Assets.GetAsync(transfer.Asset.AssetId, cancellationToken);
            var held = asset is null
                ? []
                : await HoldingBlocksAsync(asset, transfer.ExpectedReturnDate.AddDays(1), pending.RequestedReturnDate, transfer.Id, cancellationToken);
            if (held.Count > 0)
            {
                return Conflict("Extension", string.Join("; ", held.Select(block => block.ToString())));
            }

            transfer.ExpectedReturnDate = pending.RequestedReturnDate;
            if (transfer.GatePass is { Status: TransferGatePassStatus.Open } pass)
            {
                pass.ValidUntil = transfer.ExpectedReturnDate.AddDays(1).AddMilliseconds(-1);
            }

            movement = await movements.GetByIdAsync(transfer.MovementId, cancellationToken);
            if (movement is not null)
            {
                movement.RequiredBy = transfer.ExpectedReturnDate.AddDays(1).AddMilliseconds(-1);
                Stamp(movement, CurrentUser);
            }
        }

        pending.Status = approve ? TransferExtensionStatus.Approved : TransferExtensionStatus.Rejected;
        pending.DecidedBy = actor;
        pending.DecidedAt = now;
        pending.Remarks = remarks;
        transfer.Extensions.Add(pending);
        transfer.PendingExtension = null;
        Stamp(transfer, CurrentUser);
        await MongoTransactionsSaveAsync(transfer, movement, cancellationToken);
        await LogAsync(transfer, approve ? "Extension Approved" : "Extension Rejected", cancellationToken);
        return Results.Ok(Map(transfer, movement, now));
    }

    // ================================================================ Checks against other modules

    /// <summary>Checks the request against the modules that own its data and copies it onto the transfer.</summary>
    private async Task<(IResult? Problem, AssetSnapshot? Asset)> ApplyAsync(
        TemporaryTransfer transfer, TemporaryTransferRequest request, string? clientId, Dictionary<string, string[]> errors,
        CancellationToken cancellationToken)
    {
        var type = Canonical(request.TransferType, TemporaryTransferTypes.All);
        if (type is null)
        {
            errors["TransferType"] = [string.IsNullOrWhiteSpace(request.TransferType)
                ? "Transfer Type is required"
                : $"Transfer Type must be one of: {string.Join(", ", TemporaryTransferTypes.All)}"];
        }

        var purpose = Text.Clean(request.Purpose);
        if (purpose is null)
        {
            errors["Purpose"] = ["Purpose is required"];
        }
        else if (purpose.Length > PurposeMaxLength)
        {
            errors["Purpose"] = [$"Purpose cannot exceed {PurposeMaxLength} characters"];
        }

        if (request.StartDate is null)
        {
            errors["StartDate"] = ["Start Date is required"];
        }

        if (request.ExpectedReturnDate is null)
        {
            errors["ExpectedReturnDate"] = ["Expected Return is required"];
        }
        else if (request.StartDate is not null && request.ExpectedReturnDate.Value.Date < request.StartDate.Value.Date)
        {
            errors["ExpectedReturnDate"] = ["Expected Return must be on or after Start Date"];
        }
        else if (request.StartDate is not null && (request.ExpectedReturnDate.Value.Date - request.StartDate.Value.Date).TotalDays > Settings.MaxDurationDays)
        {
            errors["ExpectedReturnDate"] = [$"A temporary transfer cannot run longer than {Settings.MaxDurationDays} days"];
        }

        // Asset (Assets) and where it is now (Current Location, else the asset register).
        AssetSnapshot? asset = null;
        var from = new TransferLocation();
        if (string.IsNullOrWhiteSpace(request.AssetId))
        {
            errors["AssetId"] = ["Asset is required"];
        }
        else
        {
            asset = await integration.Assets.GetAsync(request.AssetId.Trim(), cancellationToken);
            if (asset is null || !SameClient(asset.ClientId))
            {
                errors["AssetId"] = [$"Asset '{request.AssetId.Trim()}' was not found in Assets"];
                asset = null;
            }
            else if (!asset.IsTransactable)
            {
                errors["AssetId"] = [$"{asset.Code} is {asset.Lifecycle} and cannot be transferred"];
            }
            else
            {
                from = await FromLocationAsync(asset, cancellationToken);
            }
        }

        var destination = type is null ? null : await DestinationAsync(type, request.To, from, clientId, errors, cancellationToken);
        var borrower = await BorrowerAsync(type, request.Borrower, clientId, errors, cancellationToken);

        string? movementType = null;
        if (type is not null)
        {
            movementType = Settings.MovementTypeFor(type);
            var listed = await integration.MasterLists.FindAsync(MasterList.MovementTypes, movementType, clientId, cancellationToken);
            if (listed is null)
            {
                errors["TransferType"] = [$"Movement type '{movementType}' is not active in the Movement Type list"];
            }
            else
            {
                movementType = listed.Name;
            }
        }

        if (errors.Count > 0)
        {
            return (Results.ValidationProblem(errors), null);
        }

        if (accessScope is not null && await accessScope.CheckAsync([asset!.Id], cancellationToken) is { } denial)
        {
            return (Results.Json(new { message = denial.Message }, statusCode: StatusCodes.Status403Forbidden), null);
        }

        transfer.TransferType = type!;
        transfer.MovementType = movementType!;
        transfer.Asset = AssetOf(asset!);
        transfer.FromLocation = from;
        transfer.Destination = destination!;
        transfer.Borrower = borrower!;
        transfer.StartDate = DateTime.SpecifyKind(request.StartDate!.Value.Date, DateTimeKind.Utc);
        transfer.ExpectedReturnDate = DateTime.SpecifyKind(request.ExpectedReturnDate!.Value.Date, DateTimeKind.Utc);
        transfer.Purpose = purpose!;
        transfer.GenerateGatePass = request.GenerateGatePass
                                    ?? Settings.GatePassByDefaultFor.Contains(type!, StringComparer.OrdinalIgnoreCase);
        return (null, asset);
    }

    private async Task<TransferDestination?> DestinationAsync(
        string transferType, TransferDestinationRequest? to, TransferLocation from, string? clientId,
        Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        const string field = "To";
        var defaultType = transferType switch
        {
            TemporaryTransferTypes.Department => TransferDestinationTypes.Department,
            TemporaryTransferTypes.Project => TransferDestinationTypes.Project,
            TemporaryTransferTypes.External => TransferDestinationTypes.ExternalParty,
            _ => TransferDestinationTypes.Site
        };
        var type = to?.Type is null ? defaultType : Canonical(to.Type, TransferDestinationTypes.All);
        if (type is null)
        {
            errors[field] = [$"Destination type must be one of: {string.Join(", ", TransferDestinationTypes.All)}"];
            return null;
        }

        var text = Text.Clean(to?.Text);
        if (text?.Length > TextMaxLength)
        {
            errors[field] = [$"To cannot exceed {TextMaxLength} characters"];
            return null;
        }

        var destination = new TransferDestination { Type = type };
        switch (type)
        {
            case TransferDestinationTypes.Site:
            {
                // "Central Warehouse › Zone A": site, then zone.
                var parts = text?.Split(PathSeparators, 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
                var siteReference = Text.Clean(to?.SiteId) ?? parts.ElementAtOrDefault(0);
                var zoneReference = Text.Clean(to?.ZoneId) ?? parts.ElementAtOrDefault(1);
                if (siteReference is null)
                {
                    errors[field] = ["Choose the site the asset goes to"];
                    return null;
                }

                var site = await Places.GetSiteAsync(siteReference, clientId, cancellationToken)
                           ?? (await Places.GetSitesAsync(siteReference, clientId, 2, cancellationToken))
                               .SingleOrDefault(item => string.Equals(item.Name, siteReference, StringComparison.OrdinalIgnoreCase));
                if (site is null)
                {
                    errors[field] = [$"Site '{siteReference}' was not found in Master Data"];
                    return null;
                }

                destination.SiteId = site.Id;
                destination.SiteName = site.Name;
                destination.Label = site.Name;
                if (zoneReference is not null)
                {
                    var zone = (await Places.GetZonesAsync(site, clientId, cancellationToken))
                        .FirstOrDefault(item => item.Id == zoneReference
                                                || string.Equals(item.Code, zoneReference, StringComparison.OrdinalIgnoreCase)
                                                || string.Equals(item.Name, zoneReference, StringComparison.OrdinalIgnoreCase));
                    if (zone is null)
                    {
                        errors[field] = [$"'{zoneReference}' is not a zone of {site.Name}"];
                        return null;
                    }

                    destination.ZoneId = zone.Id;
                    destination.ZoneName = zone.Name;
                    destination.Label = $"{site.Name} › {zone.Name}";
                }

                var sameSite = from.SiteId is not null && (from.SiteId == site.Id || string.Equals(from.SiteId, site.Code, StringComparison.OrdinalIgnoreCase));
                if (transferType == TemporaryTransferTypes.InterSite && sameSite)
                {
                    errors[field] = [$"The asset is already at {site.Name}: choose another site, or use an Intra-site transfer"];
                }
                else if (transferType == TemporaryTransferTypes.IntraSite && from.SiteId is not null && !sameSite)
                {
                    errors[field] = [$"An Intra-site transfer stays at {from.SiteName ?? from.SiteId}: use an Inter-site transfer to go to {site.Name}"];
                }
                else if (transferType == TemporaryTransferTypes.IntraSite && destination.ZoneId is null)
                {
                    errors[field] = ["Choose the zone the asset goes to"];
                }

                break;
            }

            case TransferDestinationTypes.Department:
            {
                var reference = Text.Clean(to?.DepartmentId) ?? text;
                var department = reference is null ? null : await Parties.GetDepartmentAsync(reference, clientId, cancellationToken);
                if (department is null)
                {
                    errors[field] = [reference is null ? "Choose the department" : $"Department '{reference}' was not found in Master Data"];
                    return null;
                }

                destination.DepartmentId = department.Id;
                destination.DepartmentName = department.Name;
                destination.Label = department.Name;
                break;
            }

            case TransferDestinationTypes.Project:
            {
                var reference = Text.Clean(to?.ProjectId) ?? text?.Replace("Project ", "", StringComparison.OrdinalIgnoreCase);
                var project = reference is null ? null : await Parties.GetProjectAsync(reference, clientId, cancellationToken);
                if (project is null)
                {
                    errors[field] = [reference is null ? "Choose the project" : $"Project '{reference}' was not found in WIP"];
                    return null;
                }

                if (project.Status is { } status && !Settings.OpenProjectStatuses.Contains(status, StringComparer.OrdinalIgnoreCase))
                {
                    errors[field] = [$"Project {project.Name} is {status}"];
                    return null;
                }

                destination.ProjectId = project.Id;
                destination.ProjectCode = project.Code;
                destination.ProjectName = project.Name;
                destination.SiteId = project.SiteId;
                destination.SiteName = project.SiteName;
                destination.Label = project.Name.StartsWith("Project", StringComparison.OrdinalIgnoreCase) ? project.Name : $"Project {project.Name}";
                break;
            }

            default:
            {
                // External party: a supplier / contractor from Master Data when it is there, else the name as typed.
                var partyId = Text.Clean(to?.PartyId);
                var name = text is null ? null : StripRole(text);
                var party = partyId is not null
                    ? await Parties.GetSupplierAsync(partyId, clientId, cancellationToken)
                    : name is null ? null : await Parties.GetSupplierAsync(name, clientId, cancellationToken);
                if (partyId is not null && party is null)
                {
                    errors[field] = [$"Supplier '{partyId}' was not found in Master Data"];
                    return null;
                }

                if (party is null && name is null)
                {
                    errors[field] = ["Enter the external party the asset goes to"];
                    return null;
                }

                destination.PartyId = party?.Id;
                destination.PartyName = party?.Name ?? name;
                destination.Label = text is not null && party is null ? text : party!.Name;
                break;
            }
        }

        return destination;
    }

    private async Task<TransferBorrower?> BorrowerAsync(
        string? transferType, TransferBorrowerRequest? request, string? clientId, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        const string field = "Borrower";
        var type = request?.Type is null ? null : Canonical(request.Type, TransferBorrowerTypes.All);
        if (request?.Type is not null && type is null)
        {
            errors[field] = [$"Borrower type must be one of: {string.Join(", ", TransferBorrowerTypes.All)}"];
            return null;
        }

        var userReference = Text.Clean(request?.UserId);
        var name = Text.Clean(request?.Name);
        if (userReference is null && name is null)
        {
            errors[field] = ["Borrower / Custodian is required"];
            return null;
        }

        if ((name?.Length ?? 0) > TextMaxLength || (Text.Clean(request?.Company)?.Length ?? 0) > TextMaxLength)
        {
            errors[field] = [$"Borrower details cannot exceed {TextMaxLength} characters"];
            return null;
        }

        // A user in User Management: given by id, or a typed name / username / email that matches one.
        var user = userReference is not null
            ? await Places.GetUserAsync(userReference, clientId, cancellationToken)
            : type == TransferBorrowerTypes.External ? null : await Places.GetUserAsync(name!, clientId, cancellationToken);
        if (userReference is not null && user is null)
        {
            errors[field] = [$"User '{userReference}' was not found in User Management"];
            return null;
        }

        if (user is not null)
        {
            if (!user.IsActive)
            {
                errors[field] = [$"{user.Name} is {user.Status} and cannot borrow assets"];
                return null;
            }

            return new TransferBorrower
            {
                Type = TransferBorrowerTypes.Employee,
                UserId = user.UserId,
                Name = user.Name,
                Department = user.Department,
                Email = user.Email,
                Phone = Text.Clean(request?.Phone),
                Company = Text.Clean(request?.Company)
            };
        }

        return new TransferBorrower
        {
            Type = type ?? (transferType == TemporaryTransferTypes.External ? TransferBorrowerTypes.External : TransferBorrowerTypes.Employee),
            Name = name!,
            Department = Text.Clean(request?.Department),
            Email = Text.Clean(request?.Email),
            Phone = Text.Clean(request?.Phone),
            Company = Text.Clean(request?.Company)
        };
    }

    /// <summary>"From": the live position (Tracking / verification) on top of where the asset register has it.</summary>
    private async Task<TransferLocation> FromLocationAsync(AssetSnapshot asset, CancellationToken cancellationToken)
    {
        var registered = await Parties.GetRegisteredLocationAsync(asset.Id, cancellationToken);
        var live = await currentLocations.GetAsync(asset.Id, cancellationToken);
        var siteId = registered?.SiteId ?? asset.SiteId;
        var siteName = registered?.SiteName;
        if (siteName is null && siteId is not null)
        {
            siteName = (await Places.GetSiteAsync(siteId, asset.ClientId, cancellationToken))?.Name;
        }

        if (live?.VerifiedLocation is { } verified && (live.LastSeenAt is null || live.VerifiedAt >= live.LastSeenAt))
        {
            return new TransferLocation
            {
                SiteId = siteId, SiteName = siteName, LocationPath = verified, Source = "Verification",
                ZoneName = live.ZoneName, ZoneId = live.ZoneId, FloorName = live.FloorName
            };
        }

        if (live?.LocationPath is { } path)
        {
            return new TransferLocation
            {
                SiteId = siteId, SiteName = siteName, FloorName = live.FloorName, ZoneId = live.ZoneId, ZoneName = live.ZoneName,
                LocationPath = path, Source = "Tracking"
            };
        }

        return new TransferLocation
        {
            SiteId = siteId,
            SiteName = siteName,
            BuildingName = registered?.BuildingName,
            FloorName = registered?.FloorName,
            ZoneId = registered?.ZoneId,
            ZoneName = registered?.ZoneName,
            LocationPath = registered?.LocationPath ?? JoinPath(siteName, registered?.BuildingName, registered?.FloorName, registered?.ZoneName),
            Source = registered is null && siteId is null ? null : "Asset Register"
        };
    }

    /// <summary>What else holds the asset in the period: an open check-out, a held reservation, another transfer.</summary>
    private Task<List<AvailabilityBlock>> HoldingBlocksAsync(
        AssetSnapshot asset, DateTime startDate, DateTime endDate, string? excludeTransferId, CancellationToken cancellationToken) =>
        holdings.BlocksAsync(asset, startDate, endDate, excludeTransferId, cancellationToken);

    private async Task ThrowIfHeldAsync(AssetSnapshot asset, DateTime start, DateTime end, string? excludeTransferId, CancellationToken cancellationToken)
    {
        var blocks = await HoldingBlocksAsync(asset, start, end, excludeTransferId, cancellationToken);
        if (blocks.Count > 0)
        {
            throw new AvailabilityBlockedException(blocks);
        }
    }

    private AvailabilityRequest Availability(string assetId, string movementType, string? destinationSiteId, DateTime start, DateTime end, string? excludeMovementId) =>
        new(AvailabilityOperation.Movement,
            [assetId],
            DateTime.SpecifyKind(start.Date, DateTimeKind.Utc),
            DateTime.SpecifyKind(end.Date.AddDays(1), DateTimeKind.Utc),
            ExcludeMovementId: excludeMovementId,
            ClientId: CurrentUser.GetCurrentUser()?.ClientId,
            MovementTypeByAsset: new Dictionary<string, string> { [assetId] = movementType },
            DestinationSiteByAsset: destinationSiteId is null ? null : new Dictionary<string, string> { [assetId] = destinationSiteId });

    // ================================================================ Linked Movement Request

    private static void FillMovement(AssetMovement movement, TemporaryTransfer transfer)
    {
        movement.MovementType = transfer.MovementType;
        movement.Assets =
        [
            new MovementAsset
            {
                AssetId = transfer.Asset.AssetId, AssetTag = transfer.Asset.AssetTag ?? transfer.Asset.AssetCode,
                AssetName = transfer.Asset.AssetName, SerialNumber = transfer.Asset.SerialNumber, Category = transfer.Asset.Category
            }
        ];
        movement.FromLocation = new MovementLocation
        {
            SiteId = transfer.FromLocation.SiteId, SiteName = transfer.FromLocation.SiteName,
            BuildingName = transfer.FromLocation.BuildingName, FloorName = transfer.FromLocation.FloorName,
            ZoneId = transfer.FromLocation.ZoneId, ZoneName = transfer.FromLocation.ZoneName, LocationPath = transfer.FromLocation.LocationPath
        };
        movement.ToLocation = new MovementLocation
        {
            SiteId = transfer.Destination.SiteId, SiteName = transfer.Destination.SiteName,
            ZoneId = transfer.Destination.ZoneId, ZoneName = transfer.Destination.ZoneName,
            Address = transfer.Destination.Type == TransferDestinationTypes.Site ? null : transfer.Destination.Label,
            LocationPath = transfer.Destination.Label
        };
        movement.Reason = transfer.Purpose;
        movement.Title = $"Temporary transfer {transfer.TransferNumber}: {transfer.Asset.AssetCode} to {transfer.Destination.Label}";
        movement.ScheduledDate = transfer.StartDate;
        movement.RequiredBy = transfer.ExpectedReturnDate.AddDays(1).AddMilliseconds(-1);
        movement.Remarks = $"Temporary transfer {transfer.TransferNumber} for {transfer.Borrower.Name}, return by {transfer.ExpectedReturnDate:dd MMM yyyy}"
                           + (transfer.GenerateGatePass ? "; returnable gate pass" : "");
    }

    private async Task CancelMovementAsync(TemporaryTransfer transfer, string reason, CancellationToken cancellationToken)
    {
        var movement = await movements.GetByIdAsync(transfer.MovementId, cancellationToken);
        if (movement is null || movement.Status is not (AssetMovementStatus.Requested or AssetMovementStatus.Approved))
        {
            return;
        }

        movement.Status = AssetMovementStatus.Cancelled;
        movement.CancellationReason = reason;
        MovementWorkflow.SkipRemaining(movement);
        Stamp(movement, CurrentUser);
        await movements.UpdateAsync(movement.Id, movement, cancellationToken);
        await LogMovementAsync(movement, $"{movement.MovementNumber}: Cancelled ({transfer.TransferNumber})", "Cancelled", cancellationToken);
    }

    /// <summary>
    /// Brings Requested / Approved transfers in line with their Movement Request, which is approved, rejected or
    /// cancelled through Asset Movement (or the Workflows inbox). Saves what changed.
    /// </summary>
    private async Task<IReadOnlyList<TemporaryTransfer>> SyncAsync(IReadOnlyList<TemporaryTransfer> list, CancellationToken cancellationToken)
    {
        var waiting = list.Where(transfer => transfer.Status is TemporaryTransferStatus.Requested or TemporaryTransferStatus.Approved).ToList();
        if (waiting.Count == 0)
        {
            return list;
        }

        var linked = (await movements.GetManyAsync(waiting.Select(transfer => transfer.MovementId), cancellationToken)).ToDictionary(movement => movement.Id);
        foreach (var transfer in waiting)
        {
            if (linked.TryGetValue(transfer.MovementId, out var movement) && Follow(transfer, movement))
            {
                transfer.UpdatedAt = DateTime.UtcNow;
                transfer.UpdatedBy = "system";
                await transfers.UpdateAsync(transfer.Id, transfer, cancellationToken);
                await LogAsync(transfer, transfer.Status!, cancellationToken);
            }
        }

        return list;
    }

    private static bool Follow(TemporaryTransfer transfer, AssetMovement movement)
    {
        switch (movement.Status)
        {
            case AssetMovementStatus.Approved when transfer.Status == TemporaryTransferStatus.Requested:
                transfer.Status = TemporaryTransferStatus.Approved;
                transfer.ApprovedBy = movement.ApprovedBy;
                transfer.ApprovedAt = movement.ApprovedAt;
                return true;
            case AssetMovementStatus.Rejected:
                transfer.Status = TemporaryTransferStatus.Rejected;
                transfer.ApprovedBy = movement.ApprovedBy;
                transfer.ApprovedAt = movement.ApprovedAt;
                transfer.RejectionReason = movement.RejectionReason;
                return true;
            case AssetMovementStatus.Cancelled:
                transfer.Status = TemporaryTransferStatus.Cancelled;
                transfer.CancelledAt = movement.UpdatedAt ?? DateTime.UtcNow;
                transfer.CancelledBy = movement.UpdatedBy;
                transfer.CancelReason = movement.CancellationReason ?? $"{movement.MovementNumber} was cancelled";
                return true;
            default:
                return false;
        }
    }

    // ================================================================ Helpers

    private async Task<TemporaryTransfer?> LoadAsync(string id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id) || !MongoDB.Bson.ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var transfer = await transfers.GetByIdAsync(id, cancellationToken);
        if (!A360.MovementCustody.Api.Endpoints.EndpointSupport.Visible(transfer, CurrentUser))
        {
            return null;
        }

        return (await SyncAsync([transfer!], cancellationToken))[0];
    }

    /// <summary>Saves the transfer and its Movement Request together when both changed.</summary>
    private async Task MongoTransactionsSaveAsync(TemporaryTransfer transfer, AssetMovement? movement, CancellationToken cancellationToken)
    {
        if (movement is null)
        {
            await transfers.UpdateAsync(transfer.Id, transfer, cancellationToken);
            return;
        }

        await MongoTransactions.RunAsync(mongoClient, async token =>
        {
            await movements.UpdateAsync(movement.Id, movement, token);
            await transfers.UpdateAsync(transfer.Id, transfer, token);
        }, cancellationToken);
    }

    private bool SameClient(string? clientId)
    {
        var mine = CurrentUser.GetCurrentUser()?.ClientId;
        return string.IsNullOrWhiteSpace(mine) || string.IsNullOrWhiteSpace(clientId) || clientId == mine;
    }

    private static bool IsOverdue(TemporaryTransfer transfer, DateTime now) =>
        TemporaryTransferStatus.Out.Contains(transfer.Status!) && now.Date > transfer.ExpectedReturnDate;

    public static TemporaryTransferResponse Map(TemporaryTransfer t, AssetMovement? movement, DateTime now)
    {
        var overdue = IsOverdue(t, now);
        int? days = TemporaryTransferStatus.IsClosed(t.Status) ? null : (int)(t.ExpectedReturnDate - now.Date).TotalDays;
        return new TemporaryTransferResponse(
            t.Id, t.TransferNumber, t.TransferType, t.Status ?? TemporaryTransferStatus.Requested,
            overdue ? TemporaryTransferStatus.Overdue : t.Status ?? TemporaryTransferStatus.Requested,
            overdue, days, t.PendingExtension is not null,
            t.Asset, t.FromLocation, t.Destination, t.Borrower, t.StartDate, t.ExpectedReturnDate, t.Purpose,
            t.GenerateGatePass, t.GatePass, t.MovementId, t.MovementNumber, t.MovementType,
            movement?.Status, movement is null ? null : MovementWorkflow.CurrentApproverLabel(movement),
            t.RequestedBy, t.RequestedAt, t.ApprovedBy, t.ApprovedAt, t.RejectionReason,
            t.IssuedBy, t.IssuedAt, t.ConditionOut, t.ReturnInitiatedAt, t.ReturnedBy, t.ReturnedAt, t.ConditionIn, t.ReturnRemarks,
            t.CancelledAt, t.CancelReason, t.PendingExtension, t.Extensions, t.CreatedAt, t.UpdatedAt);
    }

    private static TransferAsset AssetOf(AssetSnapshot asset) => new()
    {
        AssetId = asset.Id,
        AssetCode = asset.Code,
        AssetTag = asset.AssetTag,
        AssetName = asset.Name,
        SerialNumber = asset.SerialNumber,
        Category = asset.Category,
        AssetType = asset.AssetType
    };

    private static string? Condition(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var known = Canonical(value, Conditions);
        if (known is null)
        {
            errors[field] = [$"Condition must be one of: {string.Join(", ", Conditions)}"];
        }

        return known;
    }

    private static string? Remarks(string? value, Dictionary<string, string[]> errors)
    {
        var remarks = Text.Clean(value);
        if (remarks?.Length > RemarksMaxLength)
        {
            errors["Remarks"] = [$"Remarks cannot exceed {RemarksMaxLength} characters"];
        }

        return remarks;
    }

    private static string? JoinPath(params string?[] parts)
    {
        var joined = string.Join(" › ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        return joined.Length == 0 ? null : joined;
    }

    /// <summary>"Al Naboodah Contracting (Contractor)" → "Al Naboodah Contracting".</summary>
    private static string StripRole(string text)
    {
        var open = text.LastIndexOf('(');
        return open > 0 && text.EndsWith(')') ? text[..open].Trim() : text;
    }

    private static string? Canonical(string? value, IReadOnlyList<string> allowed) =>
        string.IsNullOrWhiteSpace(value) ? null : allowed.FirstOrDefault(item => string.Equals(item, value.Trim(), StringComparison.OrdinalIgnoreCase));

    private static IResult NotFound() => Results.NotFound(new { message = "Temporary transfer not found." });

    private Task LogAsync(TemporaryTransfer transfer, string action, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(EntityName, transfer.Id, $"{transfer.TransferNumber}: {action}", action, cancellationToken) ?? Task.CompletedTask;

    private Task LogMovementAsync(AssetMovement movement, string description, string action, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(MovementEntityName, movement.Id, description, action, cancellationToken) ?? Task.CompletedTask;
}
