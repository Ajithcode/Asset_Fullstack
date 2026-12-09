using A360.Security;
using A360.MovementCustody.Api.Integration;
using A360.Repository.Sequences;
using A360.Domain.Entities;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Reservations;
using A360.MovementCustody.Api.Validation;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Reservation Management: reservation requests, their approval and booking, and their use through Check-Out /
/// Check-In. An approved, booked or in-use reservation holds its assets: no other reservation or check-out may take
/// them for the same time. The boards (Approval / Booking, Overdue Assets, Availability Calendar) are served by
/// <see cref="ReservationBoardEndpoints"/>.
/// </summary>
public static class ReservationEndpoints
{
    private const string EntityName = ReservationOperations.EntityName;
    // Reservation numbers look like "RV-2026-0146": the count restarts every year.
    private const string SequencePrefix = "reservation_number_";
    private const string NumberPrefix = "RV-";
    private const int MaxAssets = MovementCustodyValidationExtensions.MaxCheckOutAssets;
    private const int MaxAttachments = 20;
    private const int TextMaxLength = 150;
    private const int RemarksMaxLength = 500;
    private const int PurposeMaxLength = MovementCustodyValidationExtensions.CheckOutPurposeMaxLength;
    private const int DefaultOptionLimit = 50;
    private const int MaxOptionLimit = 200;
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LockDuration = TimeSpan.FromSeconds(30);

    public static RouteGroupBuilder MapReservationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/reservations")
            .WithTags("Reservations");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IAssetReservationRepository, AssetReservation>());

        group.MapGet("", GetReservationsAsync).WithName("GetReservations");
        group.MapGet("/options", GetOptions).WithName("GetReservationOptions");
        group.MapGet("/asset-options", GetAssetOptionsAsync).WithName("GetReservationAssetOptions");
        group.MapPost("/availability/check", CheckAvailabilityAsync).WithName("CheckReservationAvailability");
        group.MapGet("/assets/{assetId}/availability", GetAssetAvailabilityAsync).WithName("GetAssetReservationAvailability");
        group.MapGet("/utilization", GetUtilizationAsync).WithName("GetReservationUtilization");
        group.MapGet("/{id}", GetReservationAsync).WithName("GetReservationById");
        group.MapGet("/{id}/details", GetDetailsAsync).WithName("GetReservationDetails");
        group.MapPost("", CreateAsync).WithName("CreateReservation");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateReservation");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteReservation");
        group.MapPost("/{id}/submit", SubmitAsync).WithName("SubmitReservation");
        group.MapPost("/{id}/approve", ApproveAsync).WithName("ApproveReservation");
        group.MapPost("/{id}/reject", RejectAsync).WithName("RejectReservation");
        group.MapPost("/{id}/confirm", ConfirmAsync).WithName("ConfirmReservationBooking");
        group.MapPost("/{id}/cancel", CancelAsync).WithName("CancelReservation");
        group.MapPost("/{id}/check-out", CheckOutAsync).WithName("CheckOutReservation");
        group.MapPost("/{id}/check-in", CheckInAsync).WithName("CheckInReservation");

        return group;
    }

    // ================================================================ Reads

    /// <param name="status">Draft, Pending Approval, Approved, Booked, In Use, Overdue, Completed, Rejected, Cancelled or Expired.</param>
    /// <param name="assetId">Reservations of this asset (_id, registration id or tag).</param>
    private static async Task<IResult> GetReservationsAsync(
        string? search,
        string? status,
        string? assetId,
        string? clientId,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var term = search?.Trim();
        var asset = string.IsNullOrWhiteSpace(assetId) ? null : await FindAssetAsync(assetId, services, cancellationToken);
        var reservations = await services.Reservations.GetAllAsync(ClientScope(services.CurrentUser, clientId), cancellationToken);

        return Results.Ok(reservations
            .Where(item => item.Status != ReservationStatus.Draft || IsCreator(item, services.UserName))
            .Where(item => string.IsNullOrWhiteSpace(status)
                || string.Equals(ReservationPlanner.DisplayStatus(item, now), status.Trim(), StringComparison.OrdinalIgnoreCase)
                || (string.Equals(status.Trim(), ReservationStatus.InUse, StringComparison.OrdinalIgnoreCase) && item.Status == ReservationStatus.InUse))
            .Where(item => string.IsNullOrWhiteSpace(assetId)
                || item.Items.Any(reserved => reserved.AssetId == (asset?.Id ?? assetId.Trim())
                    || string.Equals(reserved.AssetCode, assetId.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Where(item => string.IsNullOrEmpty(term)
                || new[] { item.ReservationNumber, item.Purpose, item.Requestor?.CustodianName, item.ReserveFor?.CustodianName, item.ProjectReference }
                    .Concat(item.Items.SelectMany(reserved => new[] { reserved.AssetCode, reserved.AssetName, reserved.AssetTag }))
                    .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .Select(item => Map(item, now)));
    }

    private static IResult GetOptions(ReservationSettings settings) => Results.Ok(new ReservationOptionsResponse(
        ReservationRequestTypes.All,
        ReservationStatus.All,
        ReservationRecurrencePatterns.All,
        ReservationBoardTabs.Values,
        OverdueTabs.Values,
        OverdueTabs.Durations,
        CalendarViews.Values,
        ["New", "Good", "Fair", "Poor", "Damaged"],
        settings.Levels.Select((level, index) => new ReservationApproverOption(
            index + 1, level.Role, level.UserName, level.Name, level.Optional, level.Condition)).ToList(),
        new ReservationPolicyInfo(
            settings.DefaultMaxDurationHours,
            settings.MaxDurationHoursByCategory,
            settings.MaxAdvanceDays,
            settings.MaxOccurrences,
            MaxAssets,
            settings.RequireConfirmation,
            settings.EarlyCheckOutMinutes,
            settings.StartHour,
            settings.EndHour,
            settings.SlotMinutes,
            settings.Days.Select(day => day.ToString()).ToList())));

    /// <summary>
    /// The Add Assets list: reservable assets with whether each is free for From–To (now when no period is given).
    /// </summary>
    private static async Task<IResult> GetAssetOptionsAsync(
        string? search,
        string? category,
        string? assetType,
        DateTime? from,
        DateTime? to,
        string? excludeReservationId,
        int? limit,
        string? clientId,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        if (from is not null && to is not null && to <= from)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = ["To must be after From"] });
        }

        var term = search?.Trim();
        var assets = (await services.Assets.GetAllAsync(ClientScope(services.CurrentUser, clientId), cancellationToken))
            .Where(asset => services.Settings.IsReservable(asset.Category))
            .Where(asset => string.IsNullOrWhiteSpace(category) || string.Equals(asset.Category, category.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(asset => string.IsNullOrWhiteSpace(assetType) || string.Equals(asset.AssetType, assetType.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(asset => string.IsNullOrEmpty(term)
                || new[] { asset.Code, asset.AssetTag, asset.AssetName, asset.Model }
                    .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .OrderBy(asset => asset.Code, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit ?? DefaultOptionLimit, 1, MaxOptionLimit))
            .ToList();

        var now = DateTime.UtcNow;
        var period = from is not null && to is not null
            ? new ReservationPeriod { Start = from.Value, End = to.Value }
            : new ReservationPeriod { Start = now, End = now.AddMinutes(1) };
        var results = (await services.Availability.CheckAsync(assets, [period], Clean(excludeReservationId), cancellationToken))
            .ToDictionary(result => result.AssetId);

        return Results.Ok(assets
            .Select(asset =>
            {
                var result = results[asset.Id];
                return new ReservationAssetOption(
                    asset.Id, asset.Code, asset.AssetName, asset.Model, asset.Category, asset.AssetType, asset.Location, asset.ImageUrl,
                    result.Available, result.Status, result.Conflicts.FirstOrDefault()?.Message);
            })
            .OrderByDescending(option => option.Available)
            .ThenBy(option => option.AssetCode, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    /// <summary>The Availability Check panel.</summary>
    private static async Task<IResult> CheckAvailabilityAsync(
        AvailabilityCheckRequest request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.From is null)
        {
            errors["From"] = ["From is required"];
        }

        if (request.To is null)
        {
            errors["To"] = ["To is required"];
        }
        else if (request.From is not null && request.To <= request.From)
        {
            errors["To"] = ["To must be after From"];
        }

        var recurrence = ReservationPlanner.CleanRecurrence(request.Recurrence, request.From, errors);
        var (assets, missing) = await ResolveAssetsAsync(request.AssetIds, services, cancellationToken);
        if (assets.Count == 0 && missing.Count == 0)
        {
            errors["AssetIds"] = ["Select at least one asset"];
        }
        else if (missing.Count > 0)
        {
            errors["AssetIds"] = [.. missing];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var periods = ReservationPlanner.BuildPeriods(request.From!.Value, request.To!.Value, recurrence, services.Settings, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var results = await services.Availability.CheckAsync(assets, periods, Clean(request.ExcludeReservationId), cancellationToken);
        return Results.Ok(new AvailabilityCheckResponse(
            results.All(result => result.Available), ReservationAvailability.Message(results), periods, results));
    }

    /// <summary>Availability &amp; Booking panel: the month's days and the time slots of one day.</summary>
    /// <param name="month">yyyy-MM; the month of date when left out.</param>
    /// <param name="date">yyyy-MM-dd (local); today when left out.</param>
    private static async Task<IResult> GetAssetAvailabilityAsync(
        string assetId,
        string? month,
        DateOnly? date,
        int? utcOffsetMinutes,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var asset = await FindAssetAsync(assetId, services, cancellationToken);
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var offset = utcOffsetMinutes ?? services.Settings.DefaultUtcOffsetMinutes;
        var day = date ?? DateOnly.FromDateTime(ReservationPlanner.ToLocal(DateTime.UtcNow, offset));
        var first = new DateOnly(day.Year, day.Month, 1);
        if (!string.IsNullOrWhiteSpace(month))
        {
            if (!DateOnly.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", out first))
            {
                return Results.BadRequest(new { message = "month must look like 2026-11" });
            }

            if (date is null)
            {
                day = first.Year == day.Year && first.Month == day.Month ? day : first;
            }
        }

        var from = ReservationPlanner.ToUtc(ReservationPlanner.Min(first.ToDateTime(TimeOnly.MinValue), day.ToDateTime(TimeOnly.MinValue)), offset);
        var to = ReservationPlanner.ToUtc(ReservationPlanner.Max(first.ToDateTime(TimeOnly.MinValue).AddMonths(1), day.ToDateTime(TimeOnly.MinValue).AddDays(1)), offset);
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, null), from, to, cancellationToken);
        var known = snapshot.Find(asset.Id) ?? asset;

        return Results.Ok(services.Board.AssetCalendar(snapshot, known, first, day, offset));
    }

    /// <summary>
    /// Asset Utilization panel: assets of the given assets' categories (or of category, or all reservable assets),
    /// counted by their state now, and their utilization over the month.
    /// </summary>
    /// <param name="assetIds">Comma separated asset ids, e.g. the selected assets.</param>
    private static async Task<IResult> GetUtilizationAsync(
        string? assetIds,
        string? category,
        string? month,
        int? utcOffsetMinutes,
        string? clientId,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var offset = utcOffsetMinutes ?? services.Settings.DefaultUtcOffsetMinutes;
        var today = ReservationPlanner.ToLocal(DateTime.UtcNow, offset);
        var first = new DateTime(today.Year, today.Month, 1);
        if (!string.IsNullOrWhiteSpace(month))
        {
            if (!DateTime.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out first))
            {
                return Results.BadRequest(new { message = "month must look like 2026-11" });
            }
        }

        var from = ReservationPlanner.ToUtc(first, offset);
        var to = ReservationPlanner.ToUtc(first.AddMonths(1), offset);
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, clientId), from, to, cancellationToken);

        var categories = new List<string>();
        foreach (var id in (assetIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (snapshot.Find(id)?.Category is { } assetCategory && !categories.Contains(assetCategory, StringComparer.OrdinalIgnoreCase))
            {
                categories.Add(assetCategory);
            }
        }

        if (!string.IsNullOrWhiteSpace(category) && !categories.Contains(category.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            categories.Add(category.Trim());
        }

        var pool = snapshot.Assets
            .Where(asset => services.Settings.IsReservable(asset.Category))
            .Where(asset => categories.Count == 0 || categories.Contains(asset.Category ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            .ToList();

        return Results.Ok(services.Board.UtilizationPanel(snapshot, pool, categories, from, to, offset));
    }

    private static async Task<IResult> GetReservationAsync(string id, ReservationServices services, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        await services.Events.LogAsync(EntityName, reservation!.Id, Label(reservation), EventAction.Viewed, cancellationToken);
        return Results.Ok(Map(reservation, DateTime.UtcNow));
    }

    /// <summary>Approval Workflow, Reservation / Booking Details and the buttons, for the View button.</summary>
    private static async Task<IResult> GetDetailsAsync(string id, ReservationServices services, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return Results.Ok(await DetailsAsync(reservation!, services, cancellationToken));
    }

    // ================================================================ Create, change, delete

    /// <summary>Save as Draft, or Submit for Approval when Submit is true.</summary>
    private static async Task<IResult> CreateAsync(
        ReservationRequest request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var submit = request.Submit == true;
        var (form, problem) = await PrepareAsync(request, submit, null, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var user = services.CurrentUser.GetCurrentUser();
        var reservation = new AssetReservation
        {
            Status = ReservationStatus.Draft,
            ClientId = user?.ClientId ?? form!.Assets.FirstOrDefault()?.ClientId,
            TenantId = user?.TenantId,
            CreatedBy = Actor(services.CurrentUser),
            CreatedAt = now
        };
        Apply(reservation, request, form!);
        reservation.ApprovalSteps = ReservationWorkflow.BuildSteps(request.Approvers, services.Settings, reservation);

        if (submit)
        {
            if (await HoldAssetsAsync(reservation, services, cancellationToken) is not { } holder)
            {
                return Busy();
            }

            try
            {
                if (await AvailabilityProblemAsync(reservation, form!.Assets, services, cancellationToken) is { } conflict)
                {
                    return conflict;
                }

                await StartApprovalAsync(reservation, services, now, cancellationToken);
                reservation = await services.Reservations.CreateAsync(reservation, cancellationToken);
            }
            finally
            {
                await ReleaseAsync(holder, services);
            }
        }
        else
        {
            reservation = await services.Reservations.CreateAsync(reservation, cancellationToken);
        }

        await services.Events.LogAsync(EntityName, reservation.Id, Label(reservation), EventAction.Created, cancellationToken);

        return Results.Created($"/api/reservations/{reservation.Id}", Map(reservation, now));
    }

    /// <summary>
    /// Changes a draft, a pending request or a booking (Modify Booking). Changing the assets or the period of an
    /// approved or booked reservation sends it back for approval, and needs ChangeReason.
    /// </summary>
    private static async Task<IResult> UpdateAsync(
        string id,
        ReservationRequest request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var now = DateTime.UtcNow;
        var status = reservation!.Status;
        if (status is not (ReservationStatus.Draft or ReservationStatus.PendingApproval or ReservationStatus.Approved or ReservationStatus.Booked))
        {
            return Conflict("Status", status == ReservationStatus.InUse
                ? "The reservation is in use: check the assets in first, or extend the check-out"
                : $"A reservation that is {status} cannot be changed");
        }

        if (status == ReservationStatus.Draft && !IsCreator(reservation, services.UserName))
        {
            return Results.NotFound();
        }

        var draft = status == ReservationStatus.Draft;
        var submit = draft && request.Submit == true;
        var (form, formProblem) = await PrepareAsync(request, !draft || submit, reservation, services, cancellationToken);
        if (formProblem is not null)
        {
            return formProblem;
        }

        var before = (Items: reservation.Items.Select(item => item.AssetId).Order().ToList(), Periods: reservation.Periods.ToList());
        var approvers = request.Approvers is { Count: > 0 } ? request.Approvers : ReservationWorkflow.ChosenApprovers(reservation, services.Settings);
        Apply(reservation, request, form!);
        var structural = !before.Items.SequenceEqual(reservation.Items.Select(item => item.AssetId).Order())
                         || !ReservationPlanner.SamePeriods(before.Periods, reservation.Periods);

        if (!draft && structural && reservation.Usages.Any(usage => usage.CheckOutId is not null))
        {
            return Conflict("Periods", "Assets were already used for this reservation; cancel it and make a new one to change its assets or periods");
        }

        var reason = Clean(request.ChangeReason);
        if (status is ReservationStatus.Approved or ReservationStatus.Booked && structural && reason is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ChangeReason"] = ["Give the reason for changing the assets or the period of an approved booking"]
            });
        }

        if (reason?.Length > RemarksMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ChangeReason"] = [$"ChangeReason cannot be longer than {RemarksMaxLength} characters"]
            });
        }

        Hold? locked = null;
        try
        {
            if (submit || (!draft && structural))
            {
                if (await HoldAssetsAsync(reservation, services, cancellationToken) is not { } holder)
                {
                    return Busy();
                }

                locked = holder;
                if (await AvailabilityProblemAsync(reservation, form!.Assets, services, cancellationToken) is { } conflict)
                {
                    return conflict;
                }
            }

            if (draft)
            {
                reservation.ApprovalSteps = ReservationWorkflow.BuildSteps(approvers, services.Settings, reservation);
                if (submit)
                {
                    await StartApprovalAsync(reservation, services, now, cancellationToken);
                }
            }
            else
            {
                reservation.Changes.Add(new ReservationChange
                {
                    ChangedBy = Actor(services.CurrentUser),
                    ChangedAt = now,
                    Summary = structural ? "Assets or period changed; sent for approval again" : "Details changed",
                    Reason = reason
                });

                if (structural)
                {
                    // A changed booking is a new request: every level decides again.
                    reservation.ApprovalSteps = ReservationWorkflow.BuildSteps(approvers, services.Settings, reservation);
                    reservation.ApprovedAt = null;
                    reservation.BookedAt = null;
                    reservation.BookedBy = null;
                    reservation.Usages.RemoveAll(usage => usage.CheckOutId is null);
                    await StartApprovalAsync(reservation, services, now, cancellationToken);
                }
            }

            if (await SaveAsync(reservation, services, cancellationToken) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        finally
        {
            await ReleaseAsync(locked, services);
        }

        await services.Events.LogAsync(EntityName, reservation.Id,
            submit ? $"{Label(reservation)}: Submitted" : structural && !draft ? $"{Label(reservation)}: Modified, sent for approval again" : Label(reservation),
            EventAction.Updated, cancellationToken);

        return Results.Ok(Map(reservation, now));
    }

    /// <summary>Deletes a draft. A submitted reservation is cancelled instead, so its history stays.</summary>
    private static async Task<IResult> DeleteAsync(string id, ReservationServices services, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (reservation!.Status != ReservationStatus.Draft)
        {
            return Conflict("Status", "Only drafts can be deleted; cancel the reservation instead");
        }

        if (!IsCreator(reservation, services.UserName))
        {
            return Results.NotFound();
        }

        reservation.IsDeleted = true;
        Stamp(reservation, services.CurrentUser);
        if (await SaveAsync(reservation, services, cancellationToken) is { } saveProblem)
        {
            return saveProblem;
        }

        await services.Events.LogAsync(EntityName, reservation.Id, Label(reservation), EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    // ================================================================ Approval and booking

    /// <summary>Submit for Approval (a draft).</summary>
    private static async Task<IResult> SubmitAsync(string id, ReservationServices services, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (reservation!.Status != ReservationStatus.Draft)
        {
            return Conflict("Status", $"The reservation is already {reservation.Status}");
        }

        if (!IsCreator(reservation, services.UserName))
        {
            return Results.NotFound();
        }

        var request = ToRequest(reservation);
        var (form, formProblem) = await PrepareAsync(request, true, reservation, services, cancellationToken);
        if (formProblem is not null)
        {
            return formProblem;
        }

        var now = DateTime.UtcNow;
        var approvers = ReservationWorkflow.ChosenApprovers(reservation, services.Settings);
        Apply(reservation, request, form!);
        reservation.ApprovalSteps = ReservationWorkflow.BuildSteps(approvers, services.Settings, reservation);

        if (await HoldAssetsAsync(reservation, services, cancellationToken) is not { } holder)
        {
            return Busy();
        }

        try
        {
            if (await AvailabilityProblemAsync(reservation, form!.Assets, services, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            await StartApprovalAsync(reservation, services, now, cancellationToken);
            if (await SaveAsync(reservation, services, cancellationToken) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        finally
        {
            await ReleaseAsync(holder, services);
        }

        await services.Events.LogAsync(EntityName, reservation.Id, $"{Label(reservation)}: Submitted", EventAction.Updated, cancellationToken);
        return Results.Ok(Map(reservation, now));
    }

    /// <summary>
    /// Approves the current level. On the last level the assets are checked again: the reservation is refused if they
    /// were taken meanwhile. It is then Approved (or Booked, when Reservation:RequireConfirmation is false).
    /// </summary>
    private static async Task<IResult> ApproveAsync(
        string id,
        ApproveReservationRequest? request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (ReservationWorkflow.Refusal(reservation!, services.UserName) is { } refusal)
        {
            return reservation!.Status == ReservationStatus.PendingApproval
                ? Results.Json(new { message = refusal }, statusCode: StatusCodes.Status403Forbidden)
                : Conflict("Status", refusal);
        }

        if (await ApproverRoles.RefusalAsync(ReservationWorkflow.Current(reservation!), services.CallerAccess, services.ApprovalSettings, cancellationToken) is { } roleRefusal)
        {
            return Results.Json(new { message = roleRefusal }, statusCode: StatusCodes.Status403Forbidden);
        }

        var remarks = Clean(request?.Remarks);
        if (remarks?.Length > RemarksMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = [$"Remarks cannot be longer than {RemarksMaxLength} characters"] });
        }

        var now = DateTime.UtcNow;
        var actor = Actor(services.CurrentUser);
        var final = ReservationWorkflow.Approve(reservation!, actor, now, remarks);
        Hold? locked = null;

        try
        {
            if (final)
            {
                if (await HoldAssetsAsync(reservation!, services, cancellationToken) is not { } holder)
                {
                    return Busy();
                }

                locked = holder;
                var assets = await AssetsOfAsync(reservation!, services, cancellationToken);
                if (await AvailabilityProblemAsync(reservation!, assets, services, cancellationToken) is { } conflict)
                {
                    return conflict;
                }

                MarkApproved(reservation!, services.Settings, actor, now);
            }

            if (await SaveAsync(reservation!, services, cancellationToken) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        finally
        {
            await ReleaseAsync(locked, services);
        }

        await services.Events.LogWithReasonAsync(EntityName, reservation!.Id,
            final ? $"{Label(reservation)}: {reservation.Status}" : $"{Label(reservation)}: Level approved",
            EventAction.Approved, remarks, cancellationToken: cancellationToken);

        return Results.Ok(Map(reservation, now));
    }

    private static async Task<IResult> RejectAsync(
        string id,
        ReservationReasonRequest request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (ReservationWorkflow.Refusal(reservation!, services.UserName) is { } refusal)
        {
            return reservation!.Status == ReservationStatus.PendingApproval
                ? Results.Json(new { message = refusal }, statusCode: StatusCodes.Status403Forbidden)
                : Conflict("Status", refusal);
        }

        if (await ApproverRoles.RefusalAsync(ReservationWorkflow.Current(reservation!), services.CallerAccess, services.ApprovalSettings, cancellationToken) is { } roleRefusal)
        {
            return Results.Json(new { message = roleRefusal }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (ReasonProblem(request.Reason) is { } reasonProblem)
        {
            return reasonProblem;
        }

        var now = DateTime.UtcNow;
        var actor = Actor(services.CurrentUser);
        ReservationWorkflow.Reject(reservation!, actor, now, request.Reason!.Trim());
        reservation!.Status = ReservationStatus.Rejected;
        reservation.RejectedBy = actor;
        reservation.RejectedAt = now;
        reservation.RejectionReason = request.Reason.Trim();

        if (await SaveAsync(reservation, services, cancellationToken) is { } saveProblem)
        {
            return saveProblem;
        }

        await services.Events.LogWithReasonAsync(EntityName, reservation.Id, $"{Label(reservation)}: Rejected", EventAction.Rejected,
            reservation.RejectionReason, cancellationToken: cancellationToken);
        return Results.Ok(Map(reservation, now));
    }

    /// <summary>Confirm Booking: an approved reservation becomes a booking, after checking the assets once more.</summary>
    private static async Task<IResult> ConfirmAsync(string id, ReservationServices services, CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (reservation!.Status != ReservationStatus.Approved)
        {
            return Conflict("Status", reservation.Status == ReservationStatus.PendingApproval
                ? "The reservation is still waiting for approval"
                : $"A reservation that is {reservation.Status} cannot be confirmed");
        }

        var now = DateTime.UtcNow;
        if (reservation.EndAt <= now)
        {
            return Conflict("Periods", "Every period of this reservation has ended");
        }

        if (await HoldAssetsAsync(reservation, services, cancellationToken) is not { } holder)
        {
            return Busy();
        }

        try
        {
            var assets = await AssetsOfAsync(reservation, services, cancellationToken);
            if (await AvailabilityProblemAsync(reservation, assets, services, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            reservation.Status = ReservationStatus.Booked;
            reservation.BookedBy = Actor(services.CurrentUser);
            reservation.BookedAt = now;
            if (await SaveAsync(reservation, services, cancellationToken) is { } saveProblem)
            {
                return saveProblem;
            }
        }
        finally
        {
            await ReleaseAsync(holder, services);
        }

        await services.Events.LogAsync(EntityName, reservation.Id, $"{Label(reservation)}: Booked", EventAction.Updated, cancellationToken);
        return Results.Ok(Map(reservation, now));
    }

    /// <summary>Cancels a pending, approved or booked reservation; its assets are free again.</summary>
    private static async Task<IResult> CancelAsync(
        string id,
        ReservationReasonRequest request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (reservation!.Status is not (ReservationStatus.PendingApproval or ReservationStatus.Approved or ReservationStatus.Booked))
        {
            return Conflict("Status", reservation.Status switch
            {
                ReservationStatus.InUse => "Assets are checked out for this reservation: check them in first",
                ReservationStatus.Draft => "Delete the draft instead",
                _ => $"A reservation that is {reservation.Status} cannot be cancelled"
            });
        }

        if (ReasonProblem(request.Reason) is { } reasonProblem)
        {
            return reasonProblem;
        }

        var now = DateTime.UtcNow;
        ReservationWorkflow.SkipRemaining(reservation);
        reservation.Status = ReservationStatus.Cancelled;
        reservation.CancelledBy = Actor(services.CurrentUser);
        reservation.CancelledAt = now;
        reservation.CancellationReason = request.Reason!.Trim();

        if (await SaveAsync(reservation, services, cancellationToken) is { } saveProblem)
        {
            return saveProblem;
        }

        await services.Events.LogWithReasonAsync(EntityName, reservation.Id, $"{Label(reservation)}: Cancelled", EventAction.Cancelled,
            reservation.CancellationReason, cancellationToken: cancellationToken);
        return Results.Ok(Map(reservation, now));
    }

    // ================================================================ Use

    /// <summary>Checks out the booked assets for the current period (Check-Out / Check-In transactions are made).</summary>
    private static async Task<IResult> CheckOutAsync(
        string id,
        ReservationCheckOutRequest? request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (Clean(request?.Remarks)?.Length > RemarksMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = [$"Remarks cannot be longer than {RemarksMaxLength} characters"] });
        }

        var (saved, checkOutProblem) = await services.Operations.CheckOutAsync(
            reservation!, request?.AssetIds, Clean(request?.ConditionOut), request?.Remarks, false, cancellationToken);
        if (checkOutProblem is not null)
        {
            return checkOutProblem;
        }

        return Results.Ok(await DetailsAsync(saved ?? reservation!, services, cancellationToken));
    }

    /// <summary>Checks in the reservation's assets that are out; the reservation is Completed after its last period.</summary>
    private static async Task<IResult> CheckInAsync(
        string id,
        ReservationCheckInRequest? request,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (reservation, problem) = await LoadAsync(id, services, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var (saved, checkInProblem) = await services.Operations.CheckInAsync(
            reservation!, request ?? new ReservationCheckInRequest(null, null, null, null, null, null), false, cancellationToken);
        if (checkInProblem is not null)
        {
            return checkInProblem;
        }

        return Results.Ok(await DetailsAsync(saved ?? reservation!, services, cancellationToken));
    }

    // ================================================================ Form

    private sealed record Form(List<RegisteredAsset> Assets, List<ReservationPeriod> Periods, ReservationRecurrence? Recurrence, string? RequestType);

    /// <summary>
    /// Validates the form and finds its assets. full: everything needed to submit is required; otherwise (a draft)
    /// only what is given is checked.
    /// </summary>
    private static async Task<(Form? Form, IResult? Problem)> PrepareAsync(
        ReservationRequest request, bool full, AssetReservation? existing, ReservationServices services, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var settings = services.Settings;
        var errors = new Dictionary<string, string[]>();

        string? requestType = null;
        if (Clean(request.RequestType) is { } type)
        {
            requestType = ReservationRequestTypes.All.FirstOrDefault(value => string.Equals(value, type, StringComparison.OrdinalIgnoreCase));
            if (requestType is null)
            {
                errors["RequestType"] = [$"RequestType must be one of: {string.Join(", ", ReservationRequestTypes.All)}"];
            }
        }
        else if (full)
        {
            errors["RequestType"] = ["Request Type is required"];
        }

        if (full && string.IsNullOrWhiteSpace(request.Purpose))
        {
            errors["Purpose"] = ["Purpose is required"];
        }

        MaxLength(request.Purpose, PurposeMaxLength, "Purpose", errors);
        MaxLength(request.Department, TextMaxLength, "Department", errors);
        MaxLength(request.CostCenter, TextMaxLength, "CostCenter", errors);
        MaxLength(request.ProjectReference, TextMaxLength, "ProjectReference", errors);
        MaxLength(request.Remarks, RemarksMaxLength, "Remarks", errors);

        Person(request.Requestor, "Requestor", full, errors);
        if (request.ReserveFor is not null)
        {
            Person(request.ReserveFor, "ReserveFor", full, errors);
        }

        if (request.Location is not null && string.IsNullOrWhiteSpace(request.Location.Name) && string.IsNullOrWhiteSpace(request.Location.Id))
        {
            errors["Location.Name"] = ["Give the location's name or id, or leave the location out"];
        }

        var recurrence = ReservationPlanner.CleanRecurrence(request.Recurrence, request.From, errors);
        var periods = new List<ReservationPeriod>();
        if (request.From is null || request.To is null)
        {
            if (full)
            {
                errors[request.From is null ? "From" : "To"] = ["Reservation From and To are required"];
            }
        }
        else if (request.To <= request.From)
        {
            errors["To"] = ["Reservation To must be after Reservation From"];
        }
        else
        {
            periods = ReservationPlanner.BuildPeriods(request.From.Value, request.To.Value, recurrence, settings, errors);
            var unchanged = existing is not null && ReservationPlanner.SamePeriods(existing.Periods, periods);
            if (!unchanged && full && request.From < now - ClockSkew)
            {
                errors["From"] = ["Reservation From cannot be in the past"];
            }

            if (!unchanged && request.From > now.AddDays(Math.Max(1, settings.MaxAdvanceDays)))
            {
                errors["From"] = [$"A reservation can start at most {settings.MaxAdvanceDays} days ahead"];
            }
        }

        var attachments = request.Attachments ?? [];
        if (attachments.Count > MaxAttachments)
        {
            errors["Attachments"] = [$"At most {MaxAttachments} attachments"];
        }
        else if (attachments.Any(item => item is null || string.IsNullOrWhiteSpace(item.FileName) || string.IsNullOrWhiteSpace(item.FileUrl)))
        {
            errors["Attachments"] = ["Each attachment needs FileName and FileUrl"];
        }

        var ids = request.AssetIds?.Where(id => !string.IsNullOrWhiteSpace(id)).ToList() ?? [];
        if (ids.Count > MaxAssets)
        {
            errors["AssetIds"] = [$"At most {MaxAssets} assets can be reserved at once"];
        }
        else if (full && ids.Count == 0)
        {
            errors["AssetIds"] = ["Select at least one asset"];
        }

        if (errors.Count > 0)
        {
            return (null, Results.ValidationProblem(errors));
        }

        var (assets, missing) = await ResolveAssetsAsync(ids, services, cancellationToken);
        if (missing.Count > 0)
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = [.. missing] }));
        }

        return (new Form(assets, periods, recurrence, requestType), null);
    }

    /// <summary>Copies the form onto the reservation (the whole form: what is left out is cleared).</summary>
    private static void Apply(AssetReservation reservation, ReservationRequest request, Form form)
    {
        reservation.RequestType = form.RequestType ?? ReservationRequestTypes.AssetReservation;
        reservation.Purpose = Clean(request.Purpose);
        reservation.Requestor = CleanPerson(request.Requestor);
        reservation.Department = Clean(request.Department) ?? reservation.Requestor?.DepartmentName;
        reservation.CostCenter = Clean(request.CostCenter);
        reservation.ProjectReference = Clean(request.ProjectReference);
        reservation.Remarks = Clean(request.Remarks);
        reservation.Recurrence = form.Recurrence;
        ReservationPlanner.SetPeriods(reservation, form.Periods);
        reservation.Location = request.Location is null || (string.IsNullOrWhiteSpace(request.Location.Name) && string.IsNullOrWhiteSpace(request.Location.Id))
            ? null
            : new CheckOutLocation { Id = Clean(request.Location.Id), Name = request.Location.Name?.Trim() ?? string.Empty };
        reservation.ReserveFor = CleanPerson(request.ReserveFor) ?? CleanPerson(request.Requestor);
        reservation.AutoCheckOut = request.AutoCheckOut ?? false;
        reservation.AutoCheckIn = request.AutoCheckIn ?? false;
        reservation.Items = form.Assets.Select(asset => new ReservationItem
        {
            AssetId = asset.Id,
            AssetCode = asset.Code,
            AssetTag = asset.AssetTag,
            AssetName = asset.AssetName,
            Category = asset.Category,
            AssetType = asset.AssetType
        }).ToList();
        reservation.Attachments = (request.Attachments ?? [])
            .Select(item => new MovementAttachment
            {
                FileName = item.FileName.Trim(),
                FileUrl = item.FileUrl.Trim(),
                ContentType = Clean(item.ContentType),
                FileSize = item.FileSize
            })
            .ToList();
    }

    /// <summary>The stored reservation as a form, to validate a draft on submit.</summary>
    private static ReservationRequest ToRequest(AssetReservation reservation)
    {
        var first = reservation.Periods.FirstOrDefault();
        return new ReservationRequest(
            reservation.RequestType, reservation.Purpose, reservation.Requestor, reservation.Department, reservation.CostCenter,
            reservation.ProjectReference, reservation.Remarks, first?.Start, first?.End,
            reservation.Recurrence is { } recurrence
                ? new ReservationRecurrenceRequest(recurrence.Pattern, recurrence.Interval, recurrence.Occurrences, recurrence.Until)
                : null,
            reservation.Location, reservation.ReserveFor, reservation.AutoCheckOut, reservation.AutoCheckIn,
            reservation.Items.Select(item => item.AssetId).ToList(), null, reservation.Attachments, true, null);
    }

    private static void Person(Custodian? person, string field, bool required, Dictionary<string, string[]> errors)
    {
        if (person is null || string.IsNullOrWhiteSpace(person.CustodianName))
        {
            if (required || person is not null)
            {
                errors[$"{field}.CustodianName"] = [$"{field} name is required"];
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(person.CustodianType)
            && !CustodianTypes.All.Contains(person.CustodianType.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors[$"{field}.CustodianType"] = [$"CustodianType must be one of: {string.Join(", ", CustodianTypes.All)}"];
        }

        MaxLength(person.CustodianName, TextMaxLength, $"{field}.CustodianName", errors);
    }

    private static Custodian? CleanPerson(Custodian? person) =>
        person is null || string.IsNullOrWhiteSpace(person.CustodianName)
            ? null
            : new Custodian
            {
                CustodianType = CustodianTypes.All.FirstOrDefault(type => string.Equals(type, person.CustodianType?.Trim(), StringComparison.OrdinalIgnoreCase))
                                ?? "Employee",
                CustodianId = Clean(person.CustodianId),
                CustodianCode = Clean(person.CustodianCode),
                CustodianName = person.CustodianName.Trim(),
                DepartmentName = Clean(person.DepartmentName),
                Designation = Clean(person.Designation),
                BusinessUnit = Clean(person.BusinessUnit),
                Email = Clean(person.Email),
                Phone = Clean(person.Phone)
            };

    private static void MaxLength(string? value, int max, string field, Dictionary<string, string[]> errors)
    {
        if (value?.Trim().Length > max)
        {
            errors[field] = [$"{field} cannot be longer than {max} characters"];
        }
    }

    private static IResult? ReasonProblem(string? reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Reason is required"] })
            : reason.Trim().Length > RemarksMaxLength
                ? Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = [$"Reason cannot be longer than {RemarksMaxLength} characters"] })
                : null;

    // ================================================================ Helpers

    /// <summary>Numbers the reservation and starts its approval; with no level to pass it is approved at once.</summary>
    private static async Task StartApprovalAsync(AssetReservation reservation, ReservationServices services, DateTime now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(reservation.ReservationNumber))
        {
            reservation.ReservationNumber = await services.Numbering.NextAsync("Movement & Custody", "Reservation",
                new NumberingDefault($"{SequencePrefix}{now.Year}", next => $"{NumberPrefix}{now.Year}-{next:D4}"),
                reservation.ClientId, cancellationToken);
        }

        reservation.Status = ReservationStatus.PendingApproval;
        reservation.RequestedBy = Actor(services.CurrentUser);
        reservation.SubmittedAt = now;
        ReservationWorkflow.Start(reservation);

        if (reservation.ApprovalSteps.All(step => step.Status == ReservationApprovalStepStatus.NotRequired))
        {
            MarkApproved(reservation, services.Settings, "system", now);
        }
    }

    private static void MarkApproved(AssetReservation reservation, ReservationSettings settings, string actor, DateTime now)
    {
        reservation.Status = ReservationStatus.Approved;
        reservation.ApprovedAt = now;
        if (!settings.RequireConfirmation)
        {
            reservation.Status = ReservationStatus.Booked;
            reservation.BookedBy = actor;
            reservation.BookedAt = now;
        }
    }

    /// <summary>409 listing every asset that is not free, or null when all are.</summary>
    private static async Task<IResult?> AvailabilityProblemAsync(
        AssetReservation reservation, IReadOnlyList<RegisteredAsset> assets, ReservationServices services, CancellationToken cancellationToken)
    {
        var results = await services.Availability.CheckAsync(
            assets, reservation.Periods, string.IsNullOrEmpty(reservation.Id) ? null : reservation.Id, cancellationToken);
        var blocked = results.Where(result => !result.Available).ToList();
        if (blocked.Count == 0)
        {
            return null;
        }

        return Results.ValidationProblem(
            new Dictionary<string, string[]>
            {
                ["AssetIds"] = blocked.SelectMany(result => result.Conflicts.Select(conflict => $"{result.AssetCode}: {conflict.Message}")).ToArray()
            },
            statusCode: StatusCodes.Status409Conflict,
            title: ReservationAvailability.Message(results));
    }

    /// <summary>Locks taken on assets by one request.</summary>
    private sealed record Hold(string[] AssetIds, string Owner);

    /// <summary>Locks the reservation's assets while they are checked and taken; null when someone else holds them.</summary>
    private static async Task<Hold?> HoldAssetsAsync(AssetReservation reservation, ReservationServices services, CancellationToken cancellationToken)
    {
        var hold = new Hold(reservation.Items.Select(item => item.AssetId).Distinct().ToArray(), Guid.NewGuid().ToString("N"));
        return await services.Reservations.TryLockAssetsAsync(hold.AssetIds, hold.Owner, LockDuration, cancellationToken) ? hold : null;
    }

    private static Task ReleaseAsync(Hold? hold, ReservationServices services) =>
        hold is null ? Task.CompletedTask : services.Reservations.UnlockAssetsAsync(hold.AssetIds, hold.Owner);

    private static IResult Busy() =>
        Conflict("AssetIds", "Another request is reserving the same assets right now; try again in a moment");

    private static async Task<IResult?> SaveAsync(AssetReservation reservation, ReservationServices services, CancellationToken cancellationToken)
    {
        Stamp(reservation, services.CurrentUser);
        return await services.Reservations.SaveAsync(reservation, cancellationToken)
            ? null
            : Conflict("Revision", "The reservation was changed by someone else meanwhile; reload it and try again");
    }

    private static async Task<List<RegisteredAsset>> AssetsOfAsync(AssetReservation reservation, ReservationServices services, CancellationToken cancellationToken)
    {
        var found = await services.Assets.ResolveAsync(reservation.Items.Select(item => item.AssetId).ToList(), cancellationToken);
        return reservation.Items
            .Select(item => found.GetValueOrDefault(item.AssetId)
                ?? new RegisteredAsset(item.AssetId, item.AssetCode, item.AssetTag, item.AssetName, item.Category, item.AssetType,
                    null, null, null, null, reservation.ClientId))
            .ToList();
    }

    private static async Task<(List<RegisteredAsset> Assets, List<string> Missing)> ResolveAssetsAsync(
        IEnumerable<string>? ids, ReservationServices services, CancellationToken cancellationToken)
    {
        var assets = new List<RegisteredAsset>();
        var missing = new List<string>();
        foreach (var id in ids?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct() ?? [])
        {
            var asset = await FindAssetAsync(id, services, cancellationToken);
            if (asset is null)
            {
                missing.Add($"Asset {id} was not found");
            }
            else if (assets.All(other => other.Id != asset.Id))
            {
                assets.Add(asset);
            }
        }

        return (assets, missing);
    }

    private static async Task<RegisteredAsset?> FindAssetAsync(string reference, ReservationServices services, CancellationToken cancellationToken)
    {
        var value = reference.Trim();
        var asset = await services.Assets.FindAsync(value, cancellationToken) ?? await services.Assets.FindByTagAsync(value, cancellationToken);
        var clientId = services.CurrentUser.GetCurrentUser()?.ClientId;
        return asset is not null && (string.IsNullOrWhiteSpace(clientId) || asset.ClientId is null || asset.ClientId == clientId) ? asset : null;
    }

    private static async Task<(AssetReservation? Reservation, IResult? Problem)> LoadAsync(
        string id, ReservationServices services, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, InvalidId("reservation"));
        }

        var reservation = await services.Reservations.GetByIdAsync(id, cancellationToken);
        if (!Visible(reservation, services.CurrentUser)
            || (reservation!.Status == ReservationStatus.Draft && !IsCreator(reservation, services.UserName)))
        {
            return (null, Results.NotFound());
        }

        return (reservation, null);
    }

    private static bool IsCreator(AssetReservation reservation, string? userName) =>
        string.Equals(reservation.CreatedBy, userName ?? "system", StringComparison.OrdinalIgnoreCase);

    private static string Label(AssetReservation reservation) =>
        string.IsNullOrEmpty(reservation.ReservationNumber) ? $"Draft reservation {reservation.Id}" : reservation.ReservationNumber;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ================================================================ Responses

    internal static ReservationResponse Map(AssetReservation reservation, DateTime now)
    {
        var first = reservation.Periods.FirstOrDefault();
        var hours = first is null ? 0 : Math.Round((first.End - first.Start).TotalHours, 2);
        return new ReservationResponse(
            reservation.Id,
            string.IsNullOrEmpty(reservation.ReservationNumber) ? null : reservation.ReservationNumber,
            ReservationPlanner.DisplayStatus(reservation, now),
            ReservationPlanner.IsOverdue(reservation, now),
            reservation.RequestType,
            reservation.Purpose,
            reservation.Requestor,
            reservation.Department,
            reservation.CostCenter,
            reservation.ProjectReference,
            reservation.Remarks,
            first?.Start,
            first?.End,
            hours,
            first is null ? null : ReservationPlanner.DurationLabel(first.End - first.Start),
            reservation.Periods,
            ReservationPlanner.CurrentOrNext(reservation, now),
            reservation.Recurrence,
            reservation.Location,
            reservation.ReserveFor,
            reservation.AutoCheckOut,
            reservation.AutoCheckIn,
            reservation.Items,
            reservation.Usages,
            reservation.ApprovalSteps.OrderBy(step => step.Level).ToList(),
            ReservationWorkflow.CurrentApproverLabel(reservation),
            reservation.Attachments,
            reservation.RequestedBy,
            reservation.SubmittedAt,
            reservation.ApprovedAt,
            reservation.BookedBy,
            reservation.BookedAt,
            reservation.RejectedBy,
            reservation.RejectedAt,
            reservation.RejectionReason,
            reservation.CancelledBy,
            reservation.CancelledAt,
            reservation.CancellationReason,
            reservation.CompletedAt,
            reservation.Changes,
            reservation.CreatedBy,
            reservation.CreatedAt,
            reservation.UpdatedBy,
            reservation.UpdatedAt,
            reservation.ClientId);
    }

    private static async Task<ReservationDetailsResponse> DetailsAsync(
        AssetReservation reservation, ReservationServices services, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        await services.Operations.ReconcileAsync(reservation, cancellationToken);

        var assets = await AssetsOfAsync(reservation, services, cancellationToken);
        var references = assets.SelectMany(ReservationAvailability.References).Distinct().ToList();
        var checkOuts = await services.CheckOuts.GetOpenForAssetsAsync(references, cancellationToken);
        var maintenance = await services.Maintenance.GetAsync(references, now, now.AddMinutes(1), cancellationToken);
        var holding = await services.Reservations.GetOverlappingAsync(
            assets.Select(asset => asset.Id).ToList(), now, now.AddMinutes(1), ReservationStatus.Holding, cancellationToken);

        var assetInfo = assets.Select(asset =>
        {
            var ids = ReservationAvailability.References(asset).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var open = checkOuts.FirstOrDefault(item => ids.Contains(item.AssetId));
            var availability = open is not null ? (open.ExpectedReturnAt < now ? "Overdue" : "In Use")
                : maintenance.Any(window => ids.Contains(window.AssetReference)) ? "Maintenance"
                : holding.Any(item => item.Items.Any(reserved => reserved.AssetId == asset.Id)
                                      && item.Periods.Any(period => period.Start <= now && now < period.End)) ? "Reserved"
                : "Available";
            return new ReservationAssetInfo(
                asset.Id, asset.Code, asset.AssetName, asset.Category, asset.AssetType, asset.Model, asset.ImageUrl, asset.Location,
                availability, open?.Id, open?.TransactionNumber, open?.CheckedOutAt, open?.ExpectedReturnAt);
        }).ToList();

        return new ReservationDetailsResponse(
            Map(reservation, now), ReservationWorkflow.Panel(reservation), assetInfo, Actions(reservation, services, now));
    }

    private static List<CustodyActionInfo> Actions(AssetReservation reservation, ReservationServices services, DateTime now)
    {
        var path = $"/api/reservations/{reservation.Id}";
        var status = reservation.Status;
        var user = services.UserName;
        var actions = new List<CustodyActionInfo>();

        CustodyActionInfo Action(string key, string label, string? refusal, string method, string target) =>
            new(key, label, refusal is null, refusal, method, target);

        if (status == ReservationStatus.Draft)
        {
            actions.Add(Action("submit", "Submit for Approval", null, "POST", $"{path}/submit"));
            actions.Add(Action("edit", "Edit", null, "PUT", path));
            actions.Add(Action("delete", "Delete", null, "DELETE", path));
            return actions;
        }

        if (status == ReservationStatus.PendingApproval)
        {
            var refusal = ReservationWorkflow.Refusal(reservation, user);
            actions.Add(Action("approve", "Approve", refusal, "POST", $"{path}/approve"));
            actions.Add(Action("reject", "Reject", refusal, "POST", $"{path}/reject"));
        }

        if (status is ReservationStatus.Approved or ReservationStatus.PendingApproval)
        {
            actions.Add(Action("confirm", "Confirm Booking",
                status == ReservationStatus.Approved ? null : "Waiting for approval", "POST", $"{path}/confirm"));
        }

        if (status is ReservationStatus.PendingApproval or ReservationStatus.Approved or ReservationStatus.Booked)
        {
            actions.Add(Action("edit", status == ReservationStatus.PendingApproval ? "Edit" : "Modify Booking",
                reservation.Usages.Any(usage => usage.CheckOutId is not null) ? "Assets were already used for this reservation" : null,
                "PUT", path));
        }

        if (status is ReservationStatus.Booked or ReservationStatus.InUse or ReservationStatus.Approved)
        {
            var period = ReservationPlanner.CheckOutPeriod(reservation, now, services.Settings);
            var remaining = period is not null && reservation.Items.Any(item => !reservation.Usages.Any(usage =>
                usage.AssetId == item.AssetId && usage.PeriodStart == period.Start && usage.CheckOutId is not null));
            var next = ReservationPlanner.CurrentOrNext(reservation, now);
            actions.Add(Action("check-out", "Check-Out",
                status == ReservationStatus.Approved ? "Confirm the booking first"
                : period is null ? next is null ? "Every period has ended" : $"Available from {next.Start.AddMinutes(-services.Settings.EarlyCheckOutMinutes):dd MMM yyyy HH:mm} UTC"
                : !remaining ? "All assets are checked out for this period"
                : null,
                "POST", $"{path}/check-out"));
        }

        if (reservation.Usages.Any(ReservationPlanner.IsOpen))
        {
            actions.Add(Action("check-in", "Check-In", null, "POST", $"{path}/check-in"));
        }

        if (status is ReservationStatus.PendingApproval or ReservationStatus.Approved or ReservationStatus.Booked or ReservationStatus.InUse)
        {
            actions.Add(Action("cancel", "Cancel",
                status == ReservationStatus.InUse ? "Check the assets in first" : null, "POST", $"{path}/cancel"));
        }

        return actions;
    }
}
