using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Planning;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Planning;

/// <summary>Configuration section "MovementPlanning".</summary>
public sealed class MovementPlanningSettings
{
    public const string SectionName = "MovementPlanning";

    public string Currency { get; set; } = "INR";

    /// <summary>The longest plan, start to end.</summary>
    public int MaxDurationDays { get; set; } = 60;

    public int MaxAssets { get; set; } = 200;

    /// <summary>"Planned Movements (next N days)".</summary>
    public int SummaryDays { get; set; } = 30;

    /// <summary>Asset categories (Assets) whose assets can be chosen as the vehicle.</summary>
    public List<string> VehicleCategories { get; set; } = ["Vehicles & Material Handling", "Vehicles", "Fleet"];

    /// <summary>The movement type of the Movement Request per plan type (must be in the Movement Type list).</summary>
    public Dictionary<string, string> MovementTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [MovementPlanTypes.SiteRelocation] = "Relocation",
        [MovementPlanTypes.InterSiteTransfer] = "Inter-Site Transfer",
        [MovementPlanTypes.IntraSiteMove] = "Transfer",
        [MovementPlanTypes.ProjectDeployment] = "Deployment",
        [MovementPlanTypes.MaintenanceTransfer] = "Repair / Service",
        [MovementPlanTypes.DisposalRemoval] = "Disposal"
    };

    public string MovementTypeFor(string planType) =>
        MovementTypes.TryGetValue(planType, out var type) && !string.IsNullOrWhiteSpace(type) ? type : "Transfer";
}

/// <summary>
/// Movement Planning: plans for relocations and transfers. Each save checks what the plan refers to in the module
/// that owns it: sites, buildings, floors and zones (Master Data), the vehicle and the assets (Assets), the driver
/// and crew (User Management). "Planned" also checks that nothing else needs the assets, vehicle or driver on those
/// days: other plans, open movements, check-outs, reservations, temporary transfers and the source-module rules of
/// the availability guard (maintenance, inspection, WIP, contracts, compliance). Converting creates the Movement
/// Request; the plan then follows it.
/// </summary>
public sealed class MovementPlanService(
    IMovementPlanRepository plans,
    IAssetMovementRepository movements,
    AssetHoldings holdings,
    MovementCustodyIntegration integration,
    MovementApprovalSettings approvalSettings,
    IVerificationSourceReader places,
    IPlanningSourceReader planning,
    MovementPlanningSettings settings,
    ICurrentUserAccessor currentUser,
    IEventLogger? eventLogger = null,
    AssetAccessScope? accessScope = null)
{
    public const string EntityName = "Movement Plan";
    private const string PlanSequencePrefix = "movement_plan_number_";
    private const string MovementSequencePrefix = "asset_movement_number_";
    private const int TitleMaxLength = 150;
    private const int TextMaxLength = 300;
    private const int NotesMaxLength = 1000;
    private const decimal MaxCost = 1_000_000_000m;
    private static readonly char[] PathSeparators = ['›', '>', '/'];

    public ICurrentUserAccessor CurrentUser { get; } = currentUser;

    public MovementPlanningSettings Settings { get; } = settings;

    public IVerificationSourceReader Places { get; } = places;

    public IPlanningSourceReader Planning { get; } = planning;

    // ================================================================ Reads

    public async Task<IResult> ListAsync(MovementPlanFilter filter, CancellationToken cancellationToken)
    {
        if (filter.From is not null && filter.To is not null && filter.To < filter.From)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = ["To must not be before From"] });
        }

        var found = await VisibleAsync(filter with { ClientId = ClientScope(CurrentUser, filter.ClientId) }, cancellationToken);
        var linked = await LinkedAsync(found, cancellationToken);
        return Results.Ok(found.Select(plan => Map(plan, linked.GetValueOrDefault(plan.MovementId ?? ""))).ToList());
    }

    public async Task<IResult> GetAsync(string id, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(id, cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        var movement = plan.MovementId is null ? null : await movements.GetByIdAsync(plan.MovementId, cancellationToken);
        return Results.Ok(Map(plan, movement));
    }

    /// <summary>The Week / Month calendar: plans overlapping From–To.</summary>
    public async Task<IResult> CalendarAsync(DateTime from, DateTime to, string? siteId, string? clientId, CancellationToken cancellationToken)
    {
        if (to < from)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = ["To must not be before From"] });
        }

        if ((to - from).TotalDays > 400)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = ["The calendar shows at most 400 days"] });
        }

        var found = await VisibleAsync(new MovementPlanFilter(null, null, null, siteId, from, to, ClientScope(CurrentUser, clientId)), cancellationToken);
        return Results.Ok(found
            .Where(plan => plan.Status != MovementPlanStatus.Cancelled)
            .Select(plan => new PlanCalendarEvent(plan.Id, plan.PlanNumber, plan.Title, plan.Status!, plan.PlanType,
                plan.PlannedStart, plan.PlannedEnd, plan.FromLocation.LocationPath, plan.ToLocation.LocationPath, plan.Assets.Count,
                plan.Vehicle?.Name ?? plan.Vehicle?.AssetCode, plan.Driver?.Name))
            .ToList());
    }

    public async Task<IResult> SummaryAsync(int? days, string? clientId, CancellationToken cancellationToken)
    {
        var window = Math.Clamp(days ?? Settings.SummaryDays, 1, 365);
        var all = await VisibleAsync(new MovementPlanFilter(null, null, null, null, null, null, ClientScope(CurrentUser, clientId)), cancellationToken);
        var today = DateTime.UtcNow.Date;
        var byStatus = MovementPlanStatus.All.ToDictionary(status => status, status => all.Count(plan => plan.Status == status));
        return Results.Ok(new MovementPlanSummaryResponse(
            window,
            all.Count(plan => MovementPlanStatus.Booking.Contains(plan.Status!) && plan.PlannedStart >= today && plan.PlannedStart < today.AddDays(window)),
            all.Where(plan => MovementPlanStatus.Active.Contains(plan.Status!)).Sum(plan => plan.EstimatedCost),
            Settings.Currency,
            all.Count(plan => plan.MovementId is not null),
            byStatus[MovementPlanStatus.Completed],
            byStatus));
    }

    /// <summary>"Check Conflicts" on the form, before saving.</summary>
    public async Task<IResult> CheckAsync(MovementPlanRequest request, string? excludeId, CancellationToken cancellationToken)
    {
        var clientId = ClientScope(CurrentUser, request.ClientId);
        var plan = new MovementPlan { Id = excludeId!, ClientId = clientId };
        var errors = new Dictionary<string, string[]>();
        var resolved = await ApplyAsync(plan, request, clientId, errors, cancellationToken);
        if (errors.Count > 0 || resolved is null)
        {
            return Results.ValidationProblem(errors);
        }

        var conflicts = await ConflictsAsync(plan, resolved, cancellationToken);
        return Results.Ok(new PlanConflictsResponse(conflicts.Count > 0, conflicts));
    }

    public async Task<IResult> ConflictsAsync(string id, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(id, cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        var conflicts = await ConflictsAsync(plan, await SnapshotsAsync(plan, cancellationToken), cancellationToken);
        return Results.Ok(new PlanConflictsResponse(conflicts.Count > 0, conflicts));
    }

    // ================================================================ Create / edit / delete

    public async Task<IResult> CreateAsync(MovementPlanRequest request, CancellationToken cancellationToken)
    {
        var clientId = ClientScope(CurrentUser, request.ClientId);
        var errors = new Dictionary<string, string[]>();
        var target = SaveAs(request.SaveAs, errors);
        if (request.PlannedStart is { } start && start.Date < DateTime.UtcNow.Date.AddDays(-1))
        {
            errors["PlannedStart"] = ["Planned Start cannot be in the past"];
        }

        var plan = new MovementPlan { ClientId = clientId, TenantId = CurrentUser.GetCurrentUser()?.TenantId, Currency = Settings.Currency };
        var resolved = await ApplyAsync(plan, request, clientId, errors, cancellationToken);
        if (errors.Count > 0 || resolved is null)
        {
            return Results.ValidationProblem(errors);
        }

        if (await DeniedAsync(resolved, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (target == MovementPlanStatus.Planned && await ConflictsAsync(plan, resolved, cancellationToken) is { Count: > 0 } conflicts)
        {
            return ConflictResult(conflicts);
        }

        var now = DateTime.UtcNow;
        var actor = Actor(CurrentUser);
        plan.PlanNumber = await integration.NextNumberAsync(EntityName,
            new NumberingDefault($"{PlanSequencePrefix}{now.Year}", next => $"MP-{now.Year}-{next:D4}"), clientId, cancellationToken);
        plan.Status = target;
        plan.CreatedBy = plan.UpdatedBy = actor;
        plan.CreatedAt = now;
        plan.UpdatedAt = now;
        if (target == MovementPlanStatus.Planned)
        {
            plan.PlannedBy = actor;
            plan.PlannedAt = now;
        }

        await plans.CreateAsync(plan, cancellationToken);
        await LogAsync(plan, target == MovementPlanStatus.Planned ? "Planned" : "Draft Saved", cancellationToken);
        return Results.Created($"/api/movement-plans/{plan.Id}", Map(plan, null));
    }

    public async Task<IResult> UpdateAsync(string id, MovementPlanRequest request, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(id, cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        if (plan.Status is not (MovementPlanStatus.Draft or MovementPlanStatus.Planned))
        {
            return Conflict("Status", $"A plan that is {plan.Status} cannot be edited.");
        }

        var errors = new Dictionary<string, string[]>();
        var target = SaveAs(request.SaveAs, errors);
        var resolved = await ApplyAsync(plan, request, plan.ClientId, errors, cancellationToken);
        if (errors.Count > 0 || resolved is null)
        {
            return Results.ValidationProblem(errors);
        }

        if (await DeniedAsync(resolved, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (target == MovementPlanStatus.Planned && await ConflictsAsync(plan, resolved, cancellationToken) is { Count: > 0 } conflicts)
        {
            return ConflictResult(conflicts);
        }

        if (target == MovementPlanStatus.Planned && plan.Status != MovementPlanStatus.Planned)
        {
            plan.PlannedBy = Actor(CurrentUser);
            plan.PlannedAt = DateTime.UtcNow;
        }

        var previous = plan.Status;
        plan.Status = target;
        Stamp(plan, CurrentUser);
        await plans.UpdateAsync(plan.Id, plan, cancellationToken);
        await LogAsync(plan, previous == target ? "Updated" : target == MovementPlanStatus.Planned ? "Planned" : "Moved to Draft", cancellationToken);
        return Results.Ok(Map(plan, null));
    }

    /// <summary>Deletes a plan that never became a Movement Request (or whose request was rejected or cancelled).</summary>
    public async Task<IResult> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(id, cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        if (plan.Status is MovementPlanStatus.Converted or MovementPlanStatus.Completed)
        {
            return Conflict("Status", plan.Status == MovementPlanStatus.Converted
                ? $"The plan is {plan.MovementNumber}; cancel it instead."
                : "A completed plan is kept as a record.");
        }

        plan.IsDeleted = true;
        Stamp(plan, CurrentUser);
        await plans.UpdateAsync(plan.Id, plan, cancellationToken);
        await LogAsync(plan, "Deleted", cancellationToken);
        return Results.NoContent();
    }

    // ================================================================ Convert / cancel

    /// <summary>Turns a planned plan into a Movement Request, once its assets (and vehicle and driver) are confirmed.</summary>
    public async Task<IResult> ConvertAsync(string id, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(id, cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        if (plan.Status != MovementPlanStatus.Planned)
        {
            return Conflict("Status", plan.Status == MovementPlanStatus.Draft
                ? "Save the plan as Planned before converting it."
                : $"A plan that is {plan.Status} cannot be converted.");
        }

        var missing = Missing(plan);
        if (missing.Count > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Plan"] = [.. missing] });
        }

        var movementType = Settings.MovementTypeFor(plan.PlanType);
        var listed = await integration.MasterLists.FindAsync(MasterList.MovementTypes, movementType, plan.ClientId, cancellationToken);
        if (listed is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["PlanType"] = [$"Movement type '{movementType}' is not active in the Movement Type list"]
            });
        }

        var resolved = await SnapshotsAsync(plan, cancellationToken);
        if (await DeniedAsync(resolved, cancellationToken) is { } denied)
        {
            return denied;
        }

        // Resources other plans or bookings hold (the guard re-checks the assets inside the save).
        var conflicts = (await ConflictsAsync(plan, resolved, cancellationToken))
            .Where(conflict => conflict.Kind != "Asset" || conflict.Reference?.StartsWith("MP-", StringComparison.Ordinal) == true
                               || conflict.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (conflicts.Count > 0)
        {
            return ConflictResult(conflicts);
        }

        var assetIds = plan.Assets.Select(asset => asset.AssetId).ToList();
        var actor = Actor(CurrentUser);
        try
        {
            var movement = await integration.Guard.SaveAsync(
                new AvailabilityRequest(AvailabilityOperation.Movement, assetIds, plan.PlannedStart, plan.PlannedEnd.AddDays(1),
                    ClientId: plan.ClientId,
                    MovementTypeByAsset: assetIds.ToDictionary(assetId => assetId, _ => listed.Name),
                    DestinationSiteByAsset: plan.ToLocation.SiteId is null ? null : assetIds.ToDictionary(assetId => assetId, _ => plan.ToLocation.SiteId)),
                async token =>
                {
                    foreach (var asset in resolved.Assets)
                    {
                        if (await holdings.BlocksAsync(asset, plan.PlannedStart, plan.PlannedEnd, null, token) is { Count: > 0 } held)
                        {
                            throw new AvailabilityBlockedException(held);
                        }
                    }

                    var now = DateTime.UtcNow;
                    var request = new AssetMovement
                    {
                        MovementNumber = await integration.NextNumberAsync("Asset Movement",
                            new NumberingDefault($"{MovementSequencePrefix}{now.Year}", next => $"MR-{now.Year}-{next:D4}"), plan.ClientId, token),
                        Status = AssetMovementStatus.Requested,
                        MovementType = listed.Name,
                        Assets = plan.Assets,
                        FromLocation = Location(plan.FromLocation),
                        ToLocation = Location(plan.ToLocation),
                        Reason = plan.Notes ?? plan.Title,
                        Title = plan.Title,
                        ScheduledDate = plan.PlannedStart,
                        RequiredBy = plan.PlannedEnd.AddDays(1).AddMilliseconds(-1),
                        Carrier = Carrier(plan),
                        TrackingReference = plan.PlanNumber,
                        Remarks = Remarks(plan),
                        RequestedBy = actor,
                        RequestedByName = actor,
                        RequestedAt = now,
                        ClientId = plan.ClientId,
                        TenantId = plan.TenantId,
                        CreatedBy = actor,
                        CreatedAt = now
                    };
                    var approvers = await integration.MovementApproversAsync(assetIds, plan.ClientId, token);
                    request.ApprovalSteps = MovementWorkflow.BuildSteps(approvers, approvalSettings);
                    MovementWorkflow.Start(request);
                    await movements.CreateAsync(request, token);

                    plan.Status = MovementPlanStatus.Converted;
                    plan.MovementId = request.Id;
                    plan.MovementNumber = request.MovementNumber;
                    plan.MovementType = request.MovementType;
                    plan.ConvertedBy = actor;
                    plan.ConvertedAt = now;
                    Stamp(plan, CurrentUser);
                    await plans.UpdateAsync(plan.Id, plan, token);
                    return request;
                },
                cancellationToken: cancellationToken);

            await LogAsync(plan, $"Converted to {movement.MovementNumber}", cancellationToken);
            if (eventLogger is not null)
            {
                await eventLogger.LogAsync("AssetMovement", movement.Id, $"{movement.MovementNumber}: requested from {plan.PlanNumber}", "Created", cancellationToken);
            }

            return Results.Ok(Map(plan, movement));
        }
        catch (AvailabilityBlockedException blocked)
        {
            var labels = plan.Assets.ToDictionary(asset => asset.AssetId, asset => asset.AssetTag ?? asset.AssetId);
            return MovementCustodyIntegration.Blocked(blocked, "AssetIds", assetId => labels.GetValueOrDefault(assetId, assetId));
        }
    }

    /// <summary>Cancels a plan; a converted plan's Movement Request is cancelled too while not yet dispatched.</summary>
    public async Task<IResult> CancelAsync(string id, CancelPlanRequest? request, CancellationToken cancellationToken)
    {
        var plan = await LoadAsync(id, cancellationToken);
        if (plan is null)
        {
            return NotFound();
        }

        if (plan.Status is not (MovementPlanStatus.Draft or MovementPlanStatus.Planned or MovementPlanStatus.Converted))
        {
            return Conflict("Status", $"A plan that is {plan.Status} cannot be cancelled.");
        }

        var reason = Text.Clean(request?.Reason);
        if (reason is null || reason.Length > TextMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Reason"] = [reason is null ? "A reason is required to cancel the plan" : $"Reason cannot exceed {TextMaxLength} characters"]
            });
        }

        if (plan.Status == MovementPlanStatus.Converted)
        {
            var movement = await movements.GetByIdAsync(plan.MovementId!, cancellationToken);
            if (movement is not null && movement.Status is not (AssetMovementStatus.Requested or AssetMovementStatus.Approved))
            {
                return Conflict("Status", $"{movement.MovementNumber} is {movement.Status}; it can no longer be cancelled from the plan.");
            }

            if (movement is not null)
            {
                movement.Status = AssetMovementStatus.Cancelled;
                movement.CancellationReason = reason;
                MovementWorkflow.SkipRemaining(movement);
                Stamp(movement, CurrentUser);
                await movements.UpdateAsync(movement.Id, movement, cancellationToken);
                if (eventLogger is not null)
                {
                    await eventLogger.LogAsync("AssetMovement", movement.Id, $"{movement.MovementNumber}: Cancelled ({plan.PlanNumber})", "Cancelled", cancellationToken);
                }
            }
        }

        plan.Status = MovementPlanStatus.Cancelled;
        plan.CancelledBy = Actor(CurrentUser);
        plan.CancelledAt = DateTime.UtcNow;
        plan.CancelReason = reason;
        Stamp(plan, CurrentUser);
        await plans.UpdateAsync(plan.Id, plan, cancellationToken);
        await LogAsync(plan, "Cancelled", cancellationToken);
        return Results.Ok(Map(plan, null));
    }

    // ================================================================ Checks against other modules

    private sealed record Resolved(List<AssetSnapshot> Assets, AssetSnapshot? Vehicle);

    /// <summary>Checks the request against Master Data, Assets and User Management and copies it onto the plan.</summary>
    private async Task<Resolved?> ApplyAsync(
        MovementPlan plan, MovementPlanRequest request, string? clientId, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        var title = Text.Clean(request.Title);
        if (title is null)
        {
            errors["Title"] = ["Plan Title is required"];
        }
        else if (title.Length > TitleMaxLength)
        {
            errors["Title"] = [$"Plan Title cannot exceed {TitleMaxLength} characters"];
        }

        var planType = Canonical(request.PlanType, MovementPlanTypes.All);
        if (planType is null)
        {
            errors["PlanType"] = [string.IsNullOrWhiteSpace(request.PlanType)
                ? "Plan Type is required"
                : $"Plan Type must be one of: {string.Join(", ", MovementPlanTypes.All)}"];
        }

        var mode = Canonical(request.TransportMode, TransportModes.All);
        if (mode is null)
        {
            errors["TransportMode"] = [string.IsNullOrWhiteSpace(request.TransportMode)
                ? "Transport Mode is required"
                : $"Transport Mode must be one of: {string.Join(", ", TransportModes.All)}"];
        }

        if (request.PlannedStart is null)
        {
            errors["PlannedStart"] = ["Planned Start is required"];
        }

        if (request.PlannedEnd is null)
        {
            errors["PlannedEnd"] = ["Planned End is required"];
        }
        else if (request.PlannedStart is not null && request.PlannedEnd.Value.Date < request.PlannedStart.Value.Date)
        {
            errors["PlannedEnd"] = ["Planned End must be on or after Planned Start"];
        }
        else if (request.PlannedStart is not null && (request.PlannedEnd.Value.Date - request.PlannedStart.Value.Date).TotalDays > Settings.MaxDurationDays)
        {
            errors["PlannedEnd"] = [$"A plan cannot run longer than {Settings.MaxDurationDays} days"];
        }

        if (request.EstimatedCost is < 0 or > MaxCost)
        {
            errors["EstimatedCost"] = ["Est. Cost must be zero or more"];
        }

        var notes = Text.Clean(request.Notes);
        if (notes?.Length > NotesMaxLength)
        {
            errors["Notes"] = [$"Notes cannot exceed {NotesMaxLength} characters"];
        }

        // Route (Master Data).
        var from = await LocationAsync("FromLocation", "FromSiteId", request.FromSiteId, request.FromLocation, clientId, errors, cancellationToken);
        var to = await LocationAsync("ToLocation", "ToSiteId", request.ToSiteId, request.ToLocation, clientId, errors, cancellationToken);
        if (from is not null && to is not null && planType is not null)
        {
            var sameSite = from.SiteId == to.SiteId;
            if (string.Equals(from.LocationPath, to.LocationPath, StringComparison.OrdinalIgnoreCase))
            {
                errors["ToLocation"] = ["To Location must differ from From Location"];
            }
            else if (planType == MovementPlanTypes.IntraSiteMove && !sameSite)
            {
                errors["ToSiteId"] = ["An Intra-Site Move stays on one site"];
            }
            else if (planType is MovementPlanTypes.InterSiteTransfer or MovementPlanTypes.SiteRelocation && sameSite)
            {
                errors["ToSiteId"] = [$"A {planType} goes to another site"];
            }
        }

        // Vehicle (Assets).
        AssetSnapshot? vehicle = null;
        if (!string.IsNullOrWhiteSpace(request.VehicleId))
        {
            vehicle = await integration.Assets.GetAsync(request.VehicleId.Trim(), cancellationToken);
            if (vehicle is null || !SameClient(vehicle.ClientId))
            {
                errors["VehicleId"] = [$"Vehicle '{request.VehicleId.Trim()}' was not found in Assets"];
                vehicle = null;
            }
            else if (!Settings.VehicleCategories.Contains(vehicle.Category ?? "", StringComparer.OrdinalIgnoreCase))
            {
                errors["VehicleId"] = [$"{vehicle.Code} is a {vehicle.Category ?? "asset"}, not a vehicle ({string.Join(", ", Settings.VehicleCategories)})"];
            }
            else if (mode is not null && !TransportModes.NeedVehicle.Contains(mode))
            {
                errors["VehicleId"] = [$"{mode} does not use one of our vehicles"];
            }
        }

        // Driver and crew (User Management).
        PlanPerson? driver = null;
        if (!string.IsNullOrWhiteSpace(request.DriverId))
        {
            var user = await Places.GetUserAsync(request.DriverId.Trim(), clientId, cancellationToken);
            if (user is null)
            {
                errors["DriverId"] = [$"User '{request.DriverId.Trim()}' was not found in User Management"];
            }
            else if (!user.IsActive)
            {
                errors["DriverId"] = [$"{user.Name} is {user.Status}"];
            }
            else
            {
                driver = new PlanPerson { UserId = user.UserId, Name = user.Name };
            }
        }

        var crew = await CrewAsync(request.Crew, clientId, errors, cancellationToken);

        // Assets (Assets).
        var assets = new List<AssetSnapshot>();
        var references = (request.AssetIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (references.Count > Settings.MaxAssets)
        {
            errors["AssetIds"] = [$"A plan can move at most {Settings.MaxAssets} assets"];
        }
        else if (references.Count > 0)
        {
            var found = await integration.Assets.GetManyAsync(references, cancellationToken);
            var unknown = references.Where(reference => !found.TryGetValue(reference, out var asset) || !SameClient(asset.ClientId)).ToList();
            if (unknown.Count > 0)
            {
                errors["AssetIds"] = [$"Not found in Assets: {string.Join(", ", unknown)}"];
            }
            else
            {
                assets = references.Select(reference => found[reference]).DistinctBy(asset => asset.Id).ToList();
                if (vehicle is not null && assets.Any(asset => asset.Id == vehicle.Id))
                {
                    errors["AssetIds"] = [$"{vehicle.Code} is the vehicle; it cannot also be moved by the plan"];
                }
            }
        }

        if (errors.Count > 0)
        {
            return null;
        }

        plan.Title = title!;
        plan.PlanType = planType!;
        plan.TransportMode = mode!;
        plan.FromLocation = from!;
        plan.ToLocation = to!;
        plan.PlannedStart = DateTime.SpecifyKind(request.PlannedStart!.Value.Date, DateTimeKind.Utc);
        plan.PlannedEnd = DateTime.SpecifyKind(request.PlannedEnd!.Value.Date, DateTimeKind.Utc);
        plan.Vehicle = vehicle is null ? null : new PlanVehicle
        {
            AssetId = vehicle.Id, AssetCode = vehicle.Code, Name = vehicle.Name, Registration = vehicle.AssetTag, AssetType = vehicle.AssetType
        };
        plan.Driver = driver;
        plan.Crew = crew;
        plan.EstimatedCost = request.EstimatedCost ?? 0;
        plan.Currency = Settings.Currency;
        plan.Assets = assets.Select(asset => new MovementAsset
        {
            AssetId = asset.Id, AssetTag = asset.AssetTag ?? asset.Code, AssetName = asset.Name, SerialNumber = asset.SerialNumber, Category = asset.Category
        }).ToList();
        plan.Notes = notes;
        return new Resolved(assets, vehicle);
    }

    /// <summary>
    /// A site plus "Site › Building › Zone" from Master Data: the site comes from the Site field or the first part of
    /// the path; every other part must be a building, floor or zone of that site.
    /// </summary>
    private async Task<PlanLocation?> LocationAsync(
        string field, string siteField, string? siteReference, string? text, string? clientId,
        Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        var path = Text.Clean(text);
        if (path is null)
        {
            errors[field] = ["Location is required"];
            return null;
        }

        if (path.Length > TextMaxLength)
        {
            errors[field] = [$"Location cannot exceed {TextMaxLength} characters"];
            return null;
        }

        var parts = path.Split(PathSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        VerificationSite? site = null;
        if (!string.IsNullOrWhiteSpace(siteReference))
        {
            site = await Places.GetSiteAsync(siteReference.Trim(), clientId, cancellationToken);
            if (site is null)
            {
                errors[siteField] = [$"Site '{siteReference.Trim()}' was not found in Master Data"];
                return null;
            }
        }

        if (parts.Count > 0)
        {
            var first = await SiteByNameAsync(parts[0], clientId, cancellationToken);
            if (site is null)
            {
                if (first is null)
                {
                    errors[field] = [$"Choose the site, or start the location with it ('{parts[0]}' is not a site in Master Data)"];
                    return null;
                }

                site = first;
                parts.RemoveAt(0);
            }
            else if (first is not null)
            {
                if (first.Id != site.Id)
                {
                    errors[field] = [$"The location is at {first.Name}, but the site is {site.Name}"];
                    return null;
                }

                parts.RemoveAt(0);
            }
        }

        var location = new PlanLocation { SiteId = site!.Id, SiteName = site.Name };
        if (parts.Count > 0)
        {
            var known = await Planning.GetPlacesAsync(site.Id, site.Code, clientId, cancellationToken);
            var unknown = new List<string>();
            foreach (var part in parts)
            {
                var match = known
                    .Where(place => string.Equals(place.Name, part, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(place.Code, part, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(place => place.Kind == "Zone" ? 0 : place.Kind == "Floor" ? 1 : 2)
                    .FirstOrDefault(place => (location.BuildingId is null || place.BuildingId is null || place.BuildingId == location.BuildingId)
                                             && (location.FloorId is null || place.FloorId is null || place.FloorId == location.FloorId));
                switch (match?.Kind)
                {
                    case "Building":
                        location.BuildingId = match.Id;
                        location.BuildingName = match.Name;
                        break;
                    case "Floor":
                        location.FloorId = match.Id;
                        location.FloorName = match.Name;
                        location.BuildingId ??= match.BuildingId;
                        location.BuildingName ??= match.BuildingName;
                        break;
                    case "Zone":
                        location.ZoneId = match.Id;
                        location.ZoneName = match.Name;
                        location.FloorId ??= match.FloorId;
                        location.FloorName ??= match.FloorName;
                        location.BuildingId ??= match.BuildingId;
                        location.BuildingName ??= match.BuildingName;
                        break;
                    default:
                        unknown.Add(part);
                        break;
                }
            }

            if (unknown.Count > 0)
            {
                errors[field] = [$"Not a building, floor or zone of {site.Name}: {string.Join(", ", unknown)}"];
                return null;
            }
        }

        location.LocationPath = string.Join(" › ",
            new[] { location.SiteName, location.BuildingName, location.FloorName, location.ZoneName }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return location;
    }

    private async Task<VerificationSite?> SiteByNameAsync(string text, string? clientId, CancellationToken cancellationToken) =>
        await Places.GetSiteAsync(text, clientId, cancellationToken)
        ?? (await Places.GetSitesAsync(text, clientId, 5, cancellationToken))
            .FirstOrDefault(site => string.Equals(site.Name, text, StringComparison.OrdinalIgnoreCase));

    /// <summary>"Sanjay Patil, Riggers ×2": names, with a count; a name that is a user is linked to that user.</summary>
    private async Task<List<PlanPerson>> CrewAsync(string? text, string? clientId, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        var crew = new List<PlanPerson>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return crew;
        }

        if (text.Length > TextMaxLength)
        {
            errors["Crew"] = [$"Crew cannot exceed {TextMaxLength} characters"];
            return crew;
        }

        foreach (var entry in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var match = System.Text.RegularExpressions.Regex.Match(entry, @"^(?<name>.+?)\s*[×xX\*]\s*(?<count>\d{1,3})$");
            var name = match.Success ? match.Groups["name"].Value.Trim() : entry;
            var count = match.Success ? int.Parse(match.Groups["count"].Value) : 1;
            if (count < 1)
            {
                errors["Crew"] = [$"'{entry}': the count must be at least 1"];
                continue;
            }

            var user = await Places.GetUserAsync(name, clientId, cancellationToken)
                       ?? (await Places.GetOwnersAsync(name, clientId, 5, cancellationToken))
                           .SingleOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            crew.Add(new PlanPerson { UserId = user is { IsActive: true } ? user.UserId : null, Name = user?.Name ?? name, Count = count });
        }

        return crew;
    }

    /// <summary>The assets and vehicle of a saved plan, read again from Assets.</summary>
    private async Task<Resolved> SnapshotsAsync(MovementPlan plan, CancellationToken cancellationToken)
    {
        var ids = plan.Assets.Select(asset => asset.AssetId).ToList();
        if (plan.Vehicle is not null)
        {
            ids.Add(plan.Vehicle.AssetId);
        }

        var found = ids.Count == 0 ? new Dictionary<string, AssetSnapshot>() : await integration.Assets.GetManyAsync(ids, cancellationToken);
        return new Resolved(
            plan.Assets.Select(asset => found.GetValueOrDefault(asset.AssetId)).OfType<AssetSnapshot>().ToList(),
            plan.Vehicle is null ? null : found.GetValueOrDefault(plan.Vehicle.AssetId));
    }

    /// <summary>
    /// What stands in the plan's way on its days: other planned or converted plans using the same assets, vehicle,
    /// driver or crew; the source-module rules and open movements (availability guard); check-outs, reservations and
    /// temporary transfers.
    /// </summary>
    private async Task<List<PlanConflict>> ConflictsAsync(MovementPlan plan, Resolved resolved, CancellationToken cancellationToken)
    {
        var conflicts = new List<PlanConflict>();
        var others = await plans.GetBookingOverlapAsync(plan.PlannedStart, plan.PlannedEnd, plan.Id, plan.ClientId, cancellationToken);
        foreach (var other in others)
        {
            var when = $"{other.PlannedStart:dd MMM}–{other.PlannedEnd:dd MMM yyyy}";
            foreach (var asset in plan.Assets.Where(asset => other.Assets.Any(item => item.AssetId == asset.AssetId)))
            {
                conflicts.Add(new PlanConflict("Asset", asset.AssetTag ?? asset.AssetId, $"{asset.AssetTag} is in {other.PlanNumber} ({other.Title}) {when}", other.PlanNumber));
            }

            if (plan.Vehicle is not null && (other.Vehicle?.AssetId == plan.Vehicle.AssetId || other.Assets.Any(item => item.AssetId == plan.Vehicle.AssetId)))
            {
                conflicts.Add(new PlanConflict("Vehicle", plan.Vehicle.AssetCode ?? plan.Vehicle.AssetId,
                    $"{plan.Vehicle.Name ?? plan.Vehicle.AssetCode} is booked for {other.PlanNumber} {when}", other.PlanNumber));
            }

            if (plan.Driver?.UserId is { } driverId
                && (other.Driver?.UserId == driverId || other.Crew.Any(person => person.UserId == driverId)))
            {
                conflicts.Add(new PlanConflict("Driver", plan.Driver.Name, $"{plan.Driver.Name} is on {other.PlanNumber} {when}", other.PlanNumber));
            }

            foreach (var person in plan.Crew.Where(person => person.UserId is not null
                         && (other.Driver?.UserId == person.UserId || other.Crew.Any(item => item.UserId == person.UserId))))
            {
                conflicts.Add(new PlanConflict("Crew", person.Name, $"{person.Name} is on {other.PlanNumber} {when}", other.PlanNumber));
            }
        }

        var movementType = Settings.MovementTypeFor(plan.PlanType);
        var from = plan.PlannedStart;
        var to = plan.PlannedEnd.AddDays(1);
        foreach (var asset in resolved.Assets)
        {
            if (!asset.IsTransactable)
            {
                conflicts.Add(new PlanConflict("Asset", asset.Code, $"{asset.Code} is {asset.Lifecycle}", null));
                continue;
            }

            var blocks = (await integration.Guard.CheckAsync(new AvailabilityRequest(AvailabilityOperation.Movement, [asset.Id], from, to,
                    ExcludeMovementId: plan.MovementId, ClientId: plan.ClientId,
                    MovementTypeByAsset: new Dictionary<string, string> { [asset.Id] = movementType },
                    DestinationSiteByAsset: plan.ToLocation.SiteId is null ? null : new Dictionary<string, string> { [asset.Id] = plan.ToLocation.SiteId }),
                cancellationToken))
                .Concat(await holdings.BlocksAsync(asset, plan.PlannedStart, plan.PlannedEnd, null, cancellationToken));
            conflicts.AddRange(blocks.Select(block => new PlanConflict("Asset", asset.Code, block.ToString(), block.Reference)));
        }

        if (resolved.Vehicle is { } vehicle)
        {
            if (!vehicle.IsTransactable)
            {
                conflicts.Add(new PlanConflict("Vehicle", vehicle.Code, $"{vehicle.Code} is {vehicle.Lifecycle}", null));
            }
            else
            {
                var blocks = (await integration.Guard.CheckAsync(new AvailabilityRequest(AvailabilityOperation.Movement, [vehicle.Id], from, to,
                        ClientId: plan.ClientId), cancellationToken))
                    .Concat(await holdings.BlocksAsync(vehicle, plan.PlannedStart, plan.PlannedEnd, null, cancellationToken));
                conflicts.AddRange(blocks.Select(block => new PlanConflict("Vehicle", vehicle.Code, block.ToString(), block.Reference)));
            }
        }

        return conflicts.DistinctBy(conflict => (conflict.Kind, conflict.Subject, conflict.Message)).ToList();
    }

    private async Task<IResult?> DeniedAsync(Resolved resolved, CancellationToken cancellationToken)
    {
        if (accessScope is null || resolved.Assets.Count == 0)
        {
            return null;
        }

        var denial = await accessScope.CheckAsync(resolved.Assets.Select(asset => asset.Id).ToList(), cancellationToken);
        return denial is null ? null : Results.Json(new { message = denial.Message }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static List<string> Missing(MovementPlan plan)
    {
        var missing = new List<string>();
        if (plan.Assets.Count == 0)
        {
            missing.Add("Add the assets to move");
        }

        if (TransportModes.NeedVehicle.Contains(plan.TransportMode))
        {
            if (plan.Vehicle is null)
            {
                missing.Add($"Choose the vehicle ({plan.TransportMode})");
            }

            if (plan.Driver is null)
            {
                missing.Add("Choose the driver");
            }
        }

        return missing;
    }

    // ================================================================ Linked Movement Request

    /// <summary>Converted plans follow their Movement Request: received → Completed, rejected or cancelled → the same.</summary>
    private async Task<Dictionary<string, AssetMovement>> LinkedAsync(IReadOnlyList<MovementPlan> list, CancellationToken cancellationToken)
    {
        var ids = list.Where(plan => plan.MovementId is not null).Select(plan => plan.MovementId!).ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var linked = (await movements.GetManyAsync(ids, cancellationToken)).ToDictionary(movement => movement.Id);
        foreach (var plan in list.Where(plan => plan.Status == MovementPlanStatus.Converted))
        {
            if (!linked.TryGetValue(plan.MovementId!, out var movement))
            {
                continue;
            }

            var next = movement.Status switch
            {
                AssetMovementStatus.Received => MovementPlanStatus.Completed,
                AssetMovementStatus.Rejected => MovementPlanStatus.Rejected,
                AssetMovementStatus.Cancelled => MovementPlanStatus.Cancelled,
                _ => null
            };
            if (next is null)
            {
                continue;
            }

            plan.Status = next;
            if (next == MovementPlanStatus.Completed)
            {
                plan.CompletedAt = movement.ReceivedAt ?? DateTime.UtcNow;
            }
            else if (next == MovementPlanStatus.Cancelled)
            {
                plan.CancelledAt = movement.UpdatedAt ?? DateTime.UtcNow;
                plan.CancelledBy = movement.UpdatedBy;
                plan.CancelReason = movement.CancellationReason ?? $"{movement.MovementNumber} was cancelled";
            }
            else
            {
                plan.CancelReason = movement.RejectionReason;
            }

            plan.UpdatedAt = DateTime.UtcNow;
            plan.UpdatedBy = "system";
            await plans.UpdateAsync(plan.Id, plan, cancellationToken);
            await LogAsync(plan, next, cancellationToken);
        }

        return linked;
    }

    private static MovementLocation Location(PlanLocation location) => new()
    {
        SiteId = location.SiteId,
        SiteName = location.SiteName,
        BuildingId = location.BuildingId,
        BuildingName = location.BuildingName,
        FloorId = location.FloorId,
        FloorName = location.FloorName,
        ZoneId = location.ZoneId,
        ZoneName = location.ZoneName,
        LocationPath = location.LocationPath
    };

    private static string Carrier(MovementPlan plan) =>
        string.Join(" · ", new[]
        {
            plan.TransportMode,
            plan.Vehicle is null ? null : $"{plan.Vehicle.Name ?? plan.Vehicle.AssetCode} ({plan.Vehicle.Registration ?? plan.Vehicle.AssetCode})",
            plan.Driver is null ? null : $"driver {plan.Driver.Name}"
        }.Where(part => part is not null));

    private static string Remarks(MovementPlan plan) =>
        $"From plan {plan.PlanNumber}"
        + (plan.Crew.Count == 0 ? "" : $"; crew: {string.Join(", ", plan.Crew.Select(person => person.Count > 1 ? $"{person.Name} ×{person.Count}" : person.Name))}")
        + (plan.EstimatedCost > 0 ? $"; est. cost {plan.Currency} {plan.EstimatedCost:N0}" : "");

    // ================================================================ Helpers

    /// <summary>Plans matching the filter; drafts only for the user who saved them.</summary>
    private async Task<IReadOnlyList<MovementPlan>> VisibleAsync(MovementPlanFilter filter, CancellationToken cancellationToken)
    {
        var actor = Actor(CurrentUser);
        var found = (await plans.SearchAsync(filter, cancellationToken))
            .Where(plan => plan.Status != MovementPlanStatus.Draft || plan.CreatedBy == actor)
            .ToList();
        await LinkedAsync(found, cancellationToken);
        return string.IsNullOrWhiteSpace(filter.Status)
            ? found
            : found.Where(plan => string.Equals(plan.Status, filter.Status.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private async Task<MovementPlan?> LoadAsync(string id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id) || !MongoDB.Bson.ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var plan = await plans.GetByIdAsync(id, cancellationToken);
        if (!A360.MovementCustody.Api.Endpoints.EndpointSupport.Visible(plan, CurrentUser)
            || (plan!.Status == MovementPlanStatus.Draft && plan.CreatedBy != Actor(CurrentUser)))
        {
            return null;
        }

        await LinkedAsync([plan], cancellationToken);
        return plan;
    }

    private bool SameClient(string? clientId)
    {
        var mine = CurrentUser.GetCurrentUser()?.ClientId;
        return string.IsNullOrWhiteSpace(mine) || string.IsNullOrWhiteSpace(clientId) || clientId == mine;
    }

    private static string SaveAs(string? value, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return MovementPlanStatus.Planned;
        }

        var known = Canonical(value, [MovementPlanStatus.Draft, MovementPlanStatus.Planned]);
        if (known is null)
        {
            errors["SaveAs"] = ["Save as Draft or Planned"];
        }

        return known ?? MovementPlanStatus.Planned;
    }

    public MovementPlanResponse Map(MovementPlan p, AssetMovement? movement)
    {
        var missing = Missing(p);
        return new MovementPlanResponse(
            p.Id, p.PlanNumber, p.Title, p.Status ?? MovementPlanStatus.Draft, p.PlanType, p.TransportMode, p.FromLocation, p.ToLocation,
            p.PlannedStart, p.PlannedEnd, (int)(p.PlannedEnd - p.PlannedStart).TotalDays + 1,
            p.Vehicle, p.Driver, p.Crew, p.Crew.Sum(person => person.Count) + (p.Driver is null ? 0 : 1),
            p.EstimatedCost, p.Currency, p.Assets, p.Notes,
            p.Status == MovementPlanStatus.Planned && missing.Count == 0, missing,
            p.MovementId, p.MovementNumber, p.MovementType, movement?.Status,
            p.PlannedBy, p.PlannedAt, p.ConvertedBy, p.ConvertedAt, p.CompletedAt, p.CancelledAt, p.CancelReason,
            p.CreatedBy, p.CreatedAt, p.UpdatedAt);
    }

    private static IResult ConflictResult(IReadOnlyList<PlanConflict> conflicts) =>
        Results.Json(new { message = "The plan has conflicts.", conflicts }, statusCode: StatusCodes.Status409Conflict);

    private static string? Canonical(string? value, IReadOnlyList<string> allowed) =>
        string.IsNullOrWhiteSpace(value) ? null : allowed.FirstOrDefault(item => string.Equals(item, value.Trim(), StringComparison.OrdinalIgnoreCase));

    private static IResult NotFound() => Results.NotFound(new { message = "Movement plan not found." });

    private Task LogAsync(MovementPlan plan, string action, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(EntityName, plan.Id, $"{plan.PlanNumber}: {action}", action, cancellationToken) ?? Task.CompletedTask;
}
