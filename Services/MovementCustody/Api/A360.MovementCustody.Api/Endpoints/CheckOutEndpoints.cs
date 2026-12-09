using MongoDB.Driver;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Api.Integration;
using A360.Repository.Transactions;
using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Validation;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Check-Out / Check-In: temporary issue of assets and their return. Each check-out opens a Temporary custody
/// record, and its check-in closes it, so Custody Management shows who holds the asset without a second entry.
/// The screen's cards, tabs and table are served by <see cref="CheckOutBoardEndpoints"/>.
/// </summary>
public static class CheckOutEndpoints
{
    private const string EntityName = "AssetCheckOut";
    // Transaction numbers look like "CO-2026-0456": the count restarts every year.
    private const string SequencePrefix = "check_out_number_";
    private const string NumberPrefix = "CO-";
    private const string TemporaryCustody = "Temporary";
    private const int DefaultAssetOptionLimit = 50;
    private const int MaxAssetOptionLimit = 200;

    public static RouteGroupBuilder MapCheckOutEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/check-outs")
            .WithTags("CheckOuts");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IAssetCheckOutRepository, AssetCheckOut>());

        group.MapGet("", GetTransactionsAsync).WithName("GetCheckOuts");
        group.MapGet("/options", GetOptions).WithName("GetCheckOutOptions");
        group.MapGet("/asset-options", GetAssetOptionsAsync).WithName("GetCheckOutAssetOptions");
        group.MapGet("/assets/{assetId}", GetAssetDetailsAsync).WithName("GetCheckOutAssetDetails");
        group.MapGet("/assets/{assetId}/history", GetAssetHistoryAsync).WithName("GetAssetCheckOutHistory");
        group.MapGet("/{id}", GetTransactionByIdAsync).WithName("GetCheckOutById");
        group.MapGet("/{id}/details", GetTransactionDetailsAsync).WithName("GetCheckOutDetails");
        group.MapPost("", CheckOutAsync).WithName("CheckOutAssets");
        group.MapPost("/check-in", CheckInAssetsAsync).WithName("CheckInAssets");
        group.MapPut("/{id}", UpdateTransactionAsync).WithName("UpdateCheckOut");
        group.MapPost("/{id}/extend", ExtendAsync).WithName("ExtendCheckOut");
        group.MapPost("/{id}/check-in", CheckInAsync).WithName("CheckInCheckOut");
        group.MapDelete("/{id}", DeleteTransactionAsync).WithName("DeleteCheckOut");

        return group;
    }

    /// <param name="status">Checked-Out, Overdue or Checked-In.</param>
    private static async Task<IResult> GetTransactionsAsync(
        string? search,
        string? status,
        string? assetId,
        string? custodianId,
        string? clientId,
        IAssetCheckOutRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var term = search?.Trim();
        var transactions = await repository.GetAllAsync(ClientScope(currentUser, clientId), cancellationToken);

        return Results.Ok(transactions
            .Where(item => string.IsNullOrWhiteSpace(status)
                || string.Equals(CheckOutResponse.StatusOf(item, now), status.Trim(), StringComparison.OrdinalIgnoreCase)
                || (string.Equals(status.Trim(), CheckOutStatus.CheckedOut, StringComparison.OrdinalIgnoreCase)
                    && item.Status == CheckOutStatus.CheckedOut))
            .Where(item => string.IsNullOrWhiteSpace(assetId) || item.AssetId == assetId.Trim() || item.AssetCode == assetId.Trim())
            .Where(item => string.IsNullOrWhiteSpace(custodianId) || item.CheckedOutTo.CustodianId == custodianId.Trim())
            .Where(item => string.IsNullOrEmpty(term) || new[]
            {
                item.TransactionNumber, item.AssetCode, item.AssetTag, item.AssetName, item.Purpose,
                item.CheckedOutTo.CustodianName, item.CheckedOutTo.CustodianCode
            }.Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .Select(CheckOutResponse.FromEntity));
    }

    private static IResult GetOptions() => Results.Ok(new CheckOutOptionsResponse(
        CheckOutStatus.All,
        ["New", "Good", "Fair", "Poor", "Damaged"],
        CheckOutBoardTabs.Values));

    /// <summary>
    /// The Select Asset(s) list. mode=check-out (default): every asset, Available when it has no open check-out
    /// or custody. mode=check-in: the assets that have an open check-out.
    /// </summary>
    private static async Task<IResult> GetAssetOptionsAsync(
        string? mode,
        string? search,
        int? limit,
        string? clientId,
        IRegisteredAssetReader assetReader,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var checkIn = string.Equals(mode?.Trim(), "check-in", StringComparison.OrdinalIgnoreCase);
        if (!checkIn && !string.IsNullOrWhiteSpace(mode) && !string.Equals(mode.Trim(), "check-out", StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { message = "mode must be check-out or check-in" });
        }

        var scope = ClientScope(currentUser, clientId);
        var assets = await assetReader.GetAllAsync(scope, cancellationToken);
        var openTransactions = (await repository.GetAllAsync(scope, cancellationToken))
            .Where(item => item.Status == CheckOutStatus.CheckedOut)
            .ToList();
        var openCustody = await custodyRepository.SearchAsync(
            new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, scope), cancellationToken);

        var term = search?.Trim();
        var options = assets
            .Where(asset => string.IsNullOrEmpty(term)
                || new[] { asset.Code, asset.AssetTag, asset.AssetName, asset.Model }
                    .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .Select(asset =>
            {
                var transaction = openTransactions.FirstOrDefault(item => IsAsset(item.AssetId, asset));
                var custody = openCustody.FirstOrDefault(item => IsAsset(item.AssetId, asset));
                var reason = transaction is not null
                    ? $"Checked out to {transaction.CheckedOutTo.CustodianName} ({transaction.TransactionNumber})"
                    : custody is not null
                        ? $"In the custody of {custody.Custodian.CustodianName} ({custody.CustodyNumber})"
                        : null;

                return new CheckOutAssetOption(
                    asset.Id, asset.Code, asset.AssetName, asset.Model, asset.Category,
                    checkIn ? transaction is not null : reason is null,
                    checkIn ? (transaction is null ? "Not checked out" : null) : reason,
                    transaction?.Id, transaction?.TransactionNumber);
            })
            .Where(option => !checkIn || option.Available)
            .OrderByDescending(option => option.Available)
            .ThenBy(option => option.AssetCode, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit ?? DefaultAssetOptionLimit, 1, MaxAssetOptionLimit))
            .ToList();

        return Results.Ok(options);
    }

    /// <summary>Asset Details and Transaction History panels for an asset picked in the form.</summary>
    private static async Task<IResult> GetAssetDetailsAsync(
        string assetId,
        IRegisteredAssetReader assetReader,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var asset = await assetReader.FindAsync(assetId.Trim(), cancellationToken);
        if (asset is null || !AssetVisible(asset, currentUser))
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var open = await OpenTransactionAsync(repository, asset, cancellationToken);
        var custody = await OpenCustodyAsync(custodyRepository, asset, cancellationToken);

        return Results.Ok(CheckOutBoardBuilder.Details(asset.Id, asset, open, custody));
    }

    private static async Task<IResult> GetAssetHistoryAsync(
        string assetId,
        IRegisteredAssetReader assetReader,
        IAssetCheckOutRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var asset = await assetReader.FindAsync(assetId.Trim(), cancellationToken);
        var ids = asset is null ? [assetId.Trim()] : AssetIds(asset);

        var history = new List<AssetCheckOut>();
        foreach (var id in ids)
        {
            history.AddRange(await repository.GetHistoryForAssetAsync(id, cancellationToken));
        }

        return Results.Ok(history
            .Where(item => Visible(item, currentUser))
            .DistinctBy(item => item.Id)
            .OrderBy(item => item.CheckedOutAt)
            .Select(CheckOutResponse.FromEntity));
    }

    private static async Task<IResult> GetTransactionByIdAsync(
        string id,
        IAssetCheckOutRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        await eventLogger.LogAsync(EntityName, transaction!.Id, transaction.TransactionNumber, EventAction.Viewed, cancellationToken);

        return Results.Ok(CheckOutResponse.FromEntity(transaction));
    }

    /// <summary>The View button: Asset Details and Transaction History panels for one transaction.</summary>
    private static async Task<IResult> GetTransactionDetailsAsync(
        string id,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var asset = await assetReader.FindAsync(transaction!.AssetId, cancellationToken);
        var custody = asset is null
            ? await custodyRepository.GetCurrentForAssetAsync(transaction.AssetId, cancellationToken)
            : await OpenCustodyAsync(custodyRepository, asset, cancellationToken);

        return Results.Ok(CheckOutBoardBuilder.Details(transaction.AssetId, asset, transaction, custody));
    }

    /// <summary>
    /// The Check-Out button: one transaction, and one Temporary custody record, for each selected asset.
    /// Nothing is saved when any asset is unknown, already checked out, or in someone's custody.
    /// </summary>
    private static async Task<IResult> CheckOutAsync(
        CheckOutAssetsRequest request,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        IRegisteredAssetReader assetReader,
        IAssetReservationRepository reservationRepository,
        MovementCustodyIntegration integration,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (created, problem) = await CreateCheckOutsAsync(
            request, null, repository, custodyRepository, assetReader, reservationRepository, integration, numbering, currentUser,
            eventLogger, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return Results.Created(
            created.Count == 1 ? $"/api/check-outs/{created[0].Id}" : "/api/check-outs",
            created.Select(CheckOutResponse.FromEntity).ToList());
    }

    /// <summary>
    /// Validates and saves the check-outs (with their custody records), all or nothing. Also used by Reservation
    /// Management, which passes the reservation being fulfilled: an asset reserved for anyone else at the time is refused.
    /// The conflict checks and every module's availability rules (<see cref="AvailabilityGuard"/>) run inside the
    /// transaction that writes the check-outs, so two check-outs or bookings of one asset cannot both be saved.
    /// </summary>
    internal static async Task<(List<AssetCheckOut> Created, IResult? Problem)> CreateCheckOutsAsync(
        CheckOutAssetsRequest request,
        AssetReservation? reservation,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        IRegisteredAssetReader assetReader,
        IAssetReservationRepository reservationRepository,
        MovementCustodyIntegration integration,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var errors = request.Validate(now);
        if (errors.Count > 0)
        {
            return ([], Results.ValidationProblem(errors));
        }

        var period = (From: request.CheckedOutAt ?? now, To: request.ExpectedReturnAt!.Value);

        var assets = new List<RegisteredAsset>();
        var missing = new List<string>();

        foreach (var assetId in request.AssetIds!.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct())
        {
            var asset = await assetReader.FindAsync(assetId, cancellationToken);
            if (asset is null || !AssetVisible(asset, currentUser))
            {
                missing.Add($"Asset {assetId} was not found");
                continue;
            }

            if (assets.All(other => other.Id != asset.Id))
            {
                assets.Add(asset);
            }
        }

        if (missing.Count > 0)
        {
            return ([], Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = [.. missing] }));
        }

        try
        {
            var result = await integration.Guard.SaveAsync(
                new AvailabilityRequest(AvailabilityOperation.CheckOut, assets.Select(asset => asset.Id).ToList(),
                    period.From, period.To, ExcludeReservationId: reservation?.Id,
                    ClientId: currentUser.GetCurrentUser()?.ClientId ?? reservation?.ClientId,
                    CustodianType: request.CheckedOutTo?.CustodianType),
                token => SaveCheckOutsAsync(request, reservation, assets, period, now, repository, custodyRepository,
                    reservationRepository, integration, numbering, currentUser, token),
                saved => saved.Problem is null,
                cancellationToken);

            if (result.Problem is null)
            {
                await LogCreatedAsync(result.Created, eventLogger, cancellationToken);
            }

            return result;
        }
        catch (AvailabilityBlockedException blocked)
        {
            return ([], Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["AssetIds"] = [.. blocked.Blocks.Select(block => $"{AssetLabel(assets, block.AssetId)}: {block}")]
            }, statusCode: StatusCodes.Status409Conflict));
        }
    }

    private static string AssetLabel(List<RegisteredAsset> assets, string assetId) =>
        assets.FirstOrDefault(asset => asset.Id == assetId)?.Code ?? assetId;

    /// <summary>The conflict checks and the writes of one check-out; runs inside the guard's transaction (maybe more than once).</summary>
    private static async Task<(List<AssetCheckOut> Created, IResult? Problem)> SaveCheckOutsAsync(
        CheckOutAssetsRequest request,
        AssetReservation? reservation,
        List<RegisteredAsset> assets,
        (DateTime From, DateTime To) period,
        DateTime now,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        IAssetReservationRepository reservationRepository,
        MovementCustodyIntegration integration,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var conflicts = new List<string>();
        foreach (var asset in assets)
        {
            if (await OpenTransactionAsync(repository, asset, cancellationToken) is { } open)
            {
                conflicts.Add($"{asset.Code} is already checked out to {open.CheckedOutTo.CustodianName} ({open.TransactionNumber})");
            }
            else if (await OpenCustodyAsync(custodyRepository, asset, cancellationToken) is { } custody)
            {
                conflicts.Add($"{asset.Code} is in the custody of {custody.Custodian.CustodianName} ({custody.CustodyNumber}); return or release it in Custody Management first");
            }
            else if ((await reservationRepository.GetOverlappingAsync([asset.Id], period.From, period.To, ReservationStatus.Holding, cancellationToken))
                     .FirstOrDefault(other => other.Id != reservation?.Id) is { } reserved)
            {
                conflicts.Add($"{asset.Code} is reserved for {reserved.ReserveFor?.CustodianName ?? reserved.Requestor?.CustodianName} ({reserved.ReservationNumber}) at that time; check it out from the reservation or pick another asset");
            }
        }

        if (conflicts.Count > 0)
        {
            return ([], Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = [.. conflicts] },
                statusCode: StatusCodes.Status409Conflict));
        }

        var user = currentUser.GetCurrentUser();
        var actor = Actor(currentUser);
        var checkedOutAt = request.CheckedOutAt ?? now;
        var created = new List<AssetCheckOut>();
        var createdCustody = new List<CustodyRecord>();

        try
        {
            foreach (var asset in assets)
            {
                var number = await integration.NextNumberAsync("Check-Out",
                    new NumberingDefault($"{SequencePrefix}{now.Year}", next => $"{NumberPrefix}{now.Year}-{next:D4}"),
                    user?.ClientId ?? reservation?.ClientId, cancellationToken);
                var transaction = await repository.CreateAsync(new AssetCheckOut
                {
                    TransactionNumber = number,
                    AssetId = asset.Id,
                    AssetCode = asset.Code,
                    AssetTag = asset.AssetTag,
                    AssetName = asset.AssetName,
                    CheckedOutTo = CleanCustodian(request.CheckedOutTo!),
                    Purpose = request.Purpose!.Trim(),
                    CheckOutLocation = CleanLocation(request.Location),
                    Remarks = Text.Clean(request.Remarks),
                    CheckedOutBy = actor,
                    CheckedOutAt = checkedOutAt,
                    ConditionOut = Text.Clean(request.ConditionOut) ?? asset.Condition,
                    ExpectedReturnAt = request.ExpectedReturnAt!.Value,
                    Status = CheckOutStatus.CheckedOut,
                    ReservationId = reservation?.Id,
                    ReservationNumber = reservation?.ReservationNumber,
                    ClientId = user?.ClientId ?? reservation?.ClientId ?? asset.ClientId,
                    TenantId = user?.TenantId,
                    CreatedBy = actor,
                    CreatedAt = now
                }, cancellationToken);
                created.Add(transaction);

                // The custodian receives the asset in person at check-out, so the custody starts acknowledged.
                var custody = await CustodyRecordEndpoints.NewRecordAsync(
                    numbering, currentUser, asset.Id, asset.AssetTag, asset.AssetName, CleanCustodian(request.CheckedOutTo!),
                    TemporaryCustody, transaction.Purpose, checkedOutAt, transaction.ConditionOut, transaction.ExpectedReturnAt,
                    transaction.Remarks, cancellationToken);
                custody.CheckOutId = transaction.Id;
                custody.CheckOutNumber = transaction.TransactionNumber;
                custody.Acknowledged = true;
                custody.AcknowledgedAt = checkedOutAt;
                custody.ClientId = transaction.ClientId;
                custody = await custodyRepository.CreateAsync(custody, cancellationToken);
                createdCustody.Add(custody);

                transaction.CustodyRecordId = custody.Id;
                await repository.UpdateAsync(transaction.Id, transaction, cancellationToken);
            }
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            await RollBackUnlessTransactionAsync(created, createdCustody, repository, custodyRepository);
            return ([], Conflict("AssetIds", "One of the assets was checked out by someone else at the same moment; refresh and try again"));
        }
        catch
        {
            await RollBackUnlessTransactionAsync(created, createdCustody, repository, custodyRepository);
            throw;
        }

        return (created, null);
    }

    /// <summary>In a transaction an abort undoes everything; without one (standalone database) the writes are soft-deleted.</summary>
    private static Task RollBackUnlessTransactionAsync(
        List<AssetCheckOut> created, List<CustodyRecord> createdCustody, IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository) =>
        MongoAmbientSession.Current is null ? RollBackAsync(created, createdCustody, repository, custodyRepository) : Task.CompletedTask;

    private static async Task LogCreatedAsync(List<AssetCheckOut> created, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        foreach (var transaction in created)
        {
            await eventLogger.LogAsync(EntityName, transaction.Id,
                transaction.ReservationNumber is null ? transaction.TransactionNumber : $"{transaction.TransactionNumber} ({transaction.ReservationNumber})",
                EventAction.Created, cancellationToken);
        }
    }

    /// <summary>The Check-In form: checks in the open transaction of each selected asset. All or nothing.</summary>
    private static async Task<IResult> CheckInAssetsAsync(
        CheckInAssetsRequest request,
        MovementCustodyIntegration integration,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var assetIds = request.AssetIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList() ?? [];
        var errors = MovementCustodyValidationExtensions.ValidateCheckIn(
            request.CheckedInAt, request.ReturnedBy, request.ReturnLocation, request.Remarks, null, now);
        if (assetIds.Count == 0)
        {
            errors["AssetIds"] = ["Select at least one asset"];
        }

        MovementCustodyValidationExtensions.ValidateMeterReadings(request.MeterReadings, assetIds.Count, errors);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var transactions = new List<AssetCheckOut>();
        var problems = new List<string>();

        foreach (var assetId in assetIds)
        {
            var asset = await assetReader.FindAsync(assetId, cancellationToken);
            var open = asset is null
                ? await repository.GetOpenForAssetAsync(assetId, cancellationToken)
                : await OpenTransactionAsync(repository, asset, cancellationToken);

            if (open is null || !Visible(open, currentUser))
            {
                problems.Add($"{asset?.Code ?? assetId} is not checked out");
            }
            else if (request.CheckedInAt is { } checkedInAt && checkedInAt < open.CheckedOutAt)
            {
                problems.Add($"{open.AssetCode ?? assetId}: CheckedInAt cannot be before the check-out time");
            }
            else if (transactions.All(other => other.Id != open.Id))
            {
                transactions.Add(open);
            }
        }

        if (problems.Count > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = [.. problems] },
                statusCode: StatusCodes.Status409Conflict);
        }

        foreach (var transaction in transactions)
        {
            await CompleteCheckInAsync(transaction, request.CheckedInAt ?? now, request.ReturnedBy, request.ConditionIn,
                request.ReturnLocation, request.Remarks, repository, custodyRepository, currentUser, eventLogger, cancellationToken,
                request.MeterReadings, integration.Maintenance);
        }

        return Results.Ok(transactions.Select(CheckOutResponse.FromEntity).ToList());
    }

    /// <summary>Check-In of one transaction (row action).</summary>
    private static async Task<IResult> CheckInAsync(
        string id,
        CheckInRequest? request,
        MovementCustodyIntegration integration,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var now = DateTime.UtcNow;
        var errors = MovementCustodyValidationExtensions.ValidateCheckIn(
            request?.CheckedInAt, request?.ReturnedBy, request?.ReturnLocation, request?.Remarks, transaction!.CheckedOutAt, now);
        MovementCustodyValidationExtensions.ValidateMeterReadings(request?.MeterReadings, 1, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        await CompleteCheckInAsync(transaction!, request?.CheckedInAt ?? now, request?.ReturnedBy, request?.ConditionIn,
            request?.ReturnLocation, request?.Remarks, repository, custodyRepository, currentUser, eventLogger, cancellationToken,
            request?.MeterReadings, integration.Maintenance);

        return Results.Ok(CheckOutResponse.FromEntity(transaction!));
    }

    private static async Task<IResult> UpdateTransactionAsync(
        string id,
        UpdateCheckOutRequest request,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        transaction!.Purpose = request.Purpose!.Trim();
        transaction.CheckOutLocation = CleanLocation(request.Location);
        transaction.Remarks = Text.Clean(request.Remarks);

        await UpdateCustodyAsync(transaction, custodyRepository, currentUser, custody =>
        {
            custody.Purpose = transaction.Purpose;
            custody.Remarks = transaction.Remarks;
        }, cancellationToken);

        return await SaveAsync(transaction, repository, currentUser, eventLogger, transaction.TransactionNumber, cancellationToken);
    }

    /// <summary>Moves the expected return later; the previous date, reason and user are kept, also on the custody record.</summary>
    private static async Task<IResult> ExtendAsync(
        string id,
        ExtendCheckOutRequest request,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        IAssetReservationRepository reservationRepository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var now = DateTime.UtcNow;
        var errors = request.Validate(transaction!, now);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // The asset must be back before anyone else's booking starts.
        var reserved = (await reservationRepository.GetOverlappingAsync(
                [transaction!.AssetId], transaction.ExpectedReturnAt, request.NewExpectedReturnAt!.Value, ReservationStatus.Holding, cancellationToken))
            .Where(other => other.Id != transaction.ReservationId)
            .SelectMany(other => other.Periods
                .Where(period => period.End > transaction.ExpectedReturnAt && period.Start < request.NewExpectedReturnAt.Value)
                .Select(period => (Reservation: other, Period: period)))
            .OrderBy(item => item.Period.Start)
            .FirstOrDefault();
        if (reserved.Reservation is not null)
        {
            return Conflict("NewExpectedReturnAt",
                $"{transaction.AssetCode} is reserved for {reserved.Reservation.ReserveFor?.CustodianName ?? reserved.Reservation.Requestor?.CustodianName} ({reserved.Reservation.ReservationNumber}) from {reserved.Period.Start:dd MMM yyyy HH:mm} UTC; extend at most until then");
        }

        CustodyExtension Extension(DateTime? previous) => new()
        {
            PreviousExpectedReturnDate = previous,
            NewExpectedReturnDate = request.NewExpectedReturnAt!.Value,
            Reason = request.Reason!.Trim(),
            ExtendedBy = Actor(currentUser),
            ExtendedAt = now
        };

        transaction!.Extensions.Add(Extension(transaction.ExpectedReturnAt));
        transaction.ExpectedReturnAt = request.NewExpectedReturnAt!.Value;

        await UpdateCustodyAsync(transaction, custodyRepository, currentUser, custody =>
        {
            custody.Extensions.Add(Extension(custody.ExpectedReturnDate));
            custody.ExpectedReturnDate = transaction.ExpectedReturnAt;
        }, cancellationToken);

        return await SaveAsync(transaction, repository, currentUser, eventLogger, $"{transaction.TransactionNumber}: Extended", cancellationToken);
    }

    /// <summary>Removes an open transaction entered by mistake, and its custody record. Checked-in ones stay as history.</summary>
    private static async Task<IResult> DeleteTransactionAsync(
        string id,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        await UpdateCustodyAsync(transaction!, custodyRepository, currentUser, custody => custody.IsDeleted = true, cancellationToken);

        transaction!.IsDeleted = true;
        Stamp(transaction, currentUser);
        await repository.UpdateAsync(transaction.Id, transaction, cancellationToken);

        await eventLogger.LogAsync(EntityName, transaction.Id, transaction.TransactionNumber, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    internal static async Task CompleteCheckInAsync(
        AssetCheckOut transaction,
        DateTime checkedInAt,
        string? returnedBy,
        string? conditionIn,
        CheckOutLocation? returnLocation,
        string? remarks,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        IReadOnlyList<MeterReadingInput>? meterReadings = null,
        MaintenanceHandoff? maintenance = null)
    {
        var actor = Actor(currentUser);

        transaction.Status = CheckOutStatus.CheckedIn;
        transaction.CheckedInBy = actor;
        transaction.CheckedInAt = checkedInAt;
        transaction.ReturnedBy = Text.Clean(returnedBy);
        transaction.ConditionIn = Text.Clean(conditionIn);
        transaction.ReturnLocation = CleanLocation(returnLocation);
        transaction.CheckInRemarks = Text.Clean(remarks);
        Stamp(transaction, currentUser);

        // The check-in, its custody record and what goes to Maintenance (work order, meters) commit together.
        async Task SaveAsync(CancellationToken token)
        {
            await UpdateCustodyAsync(transaction, custodyRepository, currentUser, custody =>
            {
                custody.Status = CustodyStatus.Returned;
                custody.ReturnedTo = actor;
                custody.ReturnedAt = checkedInAt;
                custody.ConditionIn = transaction.ConditionIn;
                custody.ReturnRemarks = transaction.CheckInRemarks;
            }, token);
            await repository.UpdateAsync(transaction.Id, transaction, token);
            if (maintenance is not null)
            {
                await maintenance.AfterCheckInAsync(transaction,
                    meterReadings?.Where(reading => reading.IsFor(transaction)).ToList() ?? [], actor, token);
            }
        }

        if (maintenance is null)
        {
            await SaveAsync(cancellationToken);
        }
        else
        {
            await maintenance.InTransactionAsync(SaveAsync, cancellationToken);
        }

        await eventLogger.LogAsync(EntityName, transaction.Id, $"{transaction.TransactionNumber}: Checked in", EventAction.Updated, cancellationToken);
    }

    /// <summary>Applies a change to the transaction's custody record while it is still open.</summary>
    private static async Task UpdateCustodyAsync(
        AssetCheckOut transaction,
        ICustodyRecordRepository custodyRepository,
        ICurrentUserAccessor currentUser,
        Action<CustodyRecord> change,
        CancellationToken cancellationToken)
    {
        if (transaction.CustodyRecordId is null || !MongoObjectId.IsValid(transaction.CustodyRecordId))
        {
            return;
        }

        var custody = await custodyRepository.GetByIdAsync(transaction.CustodyRecordId, cancellationToken);
        if (custody is null || custody.IsDeleted || custody.Status != CustodyStatus.CheckedOut)
        {
            return;
        }

        change(custody);
        Stamp(custody, currentUser);
        await custodyRepository.UpdateAsync(custody.Id, custody, cancellationToken);
    }

    /// <summary>Soft deletes what a failed check-out saved, so the asset is free again.</summary>
    private static async Task RollBackAsync(
        IEnumerable<AssetCheckOut> transactions,
        IEnumerable<CustodyRecord> custodyRecords,
        IAssetCheckOutRepository repository,
        ICustodyRecordRepository custodyRepository)
    {
        foreach (var custody in custodyRecords)
        {
            custody.IsDeleted = true;
            await custodyRepository.UpdateAsync(custody.Id, custody, CancellationToken.None);
        }

        foreach (var transaction in transactions)
        {
            transaction.IsDeleted = true;
            await repository.UpdateAsync(transaction.Id, transaction, CancellationToken.None);
        }
    }

    private static async Task<AssetCheckOut?> OpenTransactionAsync(
        IAssetCheckOutRepository repository, RegisteredAsset asset, CancellationToken cancellationToken)
    {
        foreach (var id in AssetIds(asset))
        {
            if (await repository.GetOpenForAssetAsync(id, cancellationToken) is { } open)
            {
                return open;
            }
        }

        return null;
    }

    /// <summary>Custody records may name the asset by its _id or its registration id.</summary>
    private static async Task<CustodyRecord?> OpenCustodyAsync(
        ICustodyRecordRepository custodyRepository, RegisteredAsset asset, CancellationToken cancellationToken)
    {
        foreach (var id in AssetIds(asset))
        {
            if (await custodyRepository.GetCurrentForAssetAsync(id, cancellationToken) is { } custody)
            {
                return custody;
            }
        }

        return null;
    }

    private static string[] AssetIds(RegisteredAsset asset) =>
        asset.RegistrationId is { } registrationId && registrationId != asset.Id ? [asset.Id, registrationId] : [asset.Id];

    private static bool IsAsset(string assetId, RegisteredAsset asset) =>
        assetId == asset.Id || (asset.RegistrationId is not null && assetId == asset.RegistrationId);

    private static bool AssetVisible(RegisteredAsset asset, ICurrentUserAccessor currentUser)
    {
        var clientId = currentUser.GetCurrentUser()?.ClientId;
        return string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(asset.ClientId) || asset.ClientId == clientId;
    }

    /// <summary>A trimmed copy, with the custodian type in its standard spelling.</summary>
    private static Custodian CleanCustodian(Custodian custodian) => new()
    {
        CustodianType = CustodianTypes.All.First(type => string.Equals(type, custodian.CustodianType, StringComparison.OrdinalIgnoreCase)),
        CustodianId = Text.Clean(custodian.CustodianId),
        CustodianCode = Text.Clean(custodian.CustodianCode),
        CustodianName = custodian.CustodianName.Trim(),
        DepartmentName = Text.Clean(custodian.DepartmentName),
        Designation = Text.Clean(custodian.Designation),
        BusinessUnit = Text.Clean(custodian.BusinessUnit),
        Email = Text.Clean(custodian.Email),
        Phone = Text.Clean(custodian.Phone)
    };

    private static CheckOutLocation? CleanLocation(CheckOutLocation? location) =>
        location is null || (string.IsNullOrWhiteSpace(location.Name) && string.IsNullOrWhiteSpace(location.Id))
            ? null
            : new CheckOutLocation { Id = Text.Clean(location.Id), Name = location.Name?.Trim() ?? string.Empty };

    private static async Task<(AssetCheckOut? Transaction, IResult? Problem)> LoadAsync(
        string id,
        IAssetCheckOutRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, InvalidId("check-out"));
        }

        var transaction = await repository.GetByIdAsync(id, cancellationToken);
        return Visible(transaction, currentUser) ? (transaction, null) : (null, Results.NotFound());
    }

    /// <summary>Loads a visible, still open (Checked-Out) transaction, or the response to send instead.</summary>
    private static async Task<(AssetCheckOut? Transaction, IResult? Problem)> LoadOpenAsync(
        string id,
        IAssetCheckOutRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (transaction, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        return transaction!.Status == CheckOutStatus.CheckedOut
            ? (transaction, null)
            : (null, Conflict("Status", $"This transaction is already {transaction.Status}"));
    }

    private static async Task<IResult> SaveAsync(
        AssetCheckOut transaction,
        IAssetCheckOutRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        string description,
        CancellationToken cancellationToken)
    {
        Stamp(transaction, currentUser);

        if (!await repository.UpdateAsync(transaction.Id, transaction, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, transaction.Id, description, EventAction.Updated, cancellationToken);

        return Results.Ok(CheckOutResponse.FromEntity(transaction));
    }
}
