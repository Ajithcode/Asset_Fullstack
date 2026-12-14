using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Exceptions;

/// <summary>
/// Movement &amp; Custody Exceptions: list with type chips and SLA, the trigger reference, manual raise, and the
/// workflow Detected → Investigating → Assigned → Corrective Action → Resolved → Closed (or Dismissed).
/// Assets from Assets, sites from Master Data, assignees from User Management, custodians from Custody Management,
/// linked transactions from Asset Movement, Check-Out, Reservation, Custody and Temporary Transfer / Gate Pass.
/// </summary>
public sealed class MovementCustodyExceptionService(
    IMovementCustodyExceptionRepository exceptions,
    IAssetCatalog assets,
    ICustodyRecordRepository custodyRecords,
    IVerificationSourceReader places,
    IMongoDatabase database,
    INumberingService numbering,
    ExceptionScanner scanner,
    MovementCustodyExceptionSettings settings,
    ICurrentUserAccessor currentUser,
    IEventLogger? eventLogger = null)
{
    public const string EntityName = "MovementCustodyException";
    private const int TextMax = 1000;

    public static readonly IReadOnlyList<string> LinkedTypes = ["Asset Movement", "Check-Out", "Reservation", "Custody Record", "Temporary Transfer", "Gate Pass"];

    private static readonly IReadOnlyDictionary<string, string> SourceLegend = new Dictionary<string, string>
    {
        ["FD"] = "Field device", ["BE"] = "Backend", ["FE"] = "User entered", ["LM"] = "Linked module"
    };

    public ICurrentUserAccessor CurrentUser => currentUser;

    // ---------------------------------------------------------------- reads

    public async Task<IResult> ListAsync(MovementCustodyExceptionFilter filter, CancellationToken cancellationToken)
    {
        var scoped = filter with { ClientId = ClientScope(currentUser, filter.ClientId), Status = filter.Status ?? "open" };
        var withoutType = await exceptions.SearchAsync(scoped with { Type = null, Limit = 5000 }, cancellationToken);
        var counts = MovementCustodyExceptionType.All.ToDictionary(type => type,
            type => withoutType.Count(item => TypeOf(item) == type));
        var items = string.IsNullOrWhiteSpace(filter.Type) ? withoutType : await exceptions.SearchAsync(scoped with { Limit = 5000 }, cancellationToken);
        var now = DateTime.UtcNow;
        var rows = items
            .OrderBy(item => item.Active ? 0 : 1)
            .ThenBy(item => SeverityRank(item.Severity))
            .ThenByDescending(item => item.DetectedAt)
            .Take(Math.Clamp(filter.Limit, 1, 5000))
            .Select(item => Map(item, now))
            .ToList();
        return Results.Ok(new ExceptionListResponse(items.Count, counts, rows));
    }

    public async Task<IResult> GetAsync(string id, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        return exception is null ? NotFound() : Results.Ok(Map(exception, DateTime.UtcNow));
    }

    public async Task<IResult> SummaryAsync(string? siteId, string? clientId, CancellationToken cancellationToken)
    {
        var all = await exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, null, null, ClientScope(currentUser, clientId), SiteId: siteId, Limit: 5000), cancellationToken);
        var now = DateTime.UtcNow;
        var open = all.Where(item => item.Active).ToList();
        int Stage(string stage) => all.Count(item => StatusOf(item) == stage);
        var hours = all.Where(item => item.ResolvedAt is not null).Select(item => (item.ResolvedAt!.Value - item.DetectedAt).TotalHours).ToList();
        return Results.Ok(new MovementCustodyExceptionSummary(
            open.Count,
            Stage(MovementCustodyExceptionStatus.Detected),
            Stage(MovementCustodyExceptionStatus.Investigating),
            Stage(MovementCustodyExceptionStatus.Assigned),
            Stage(MovementCustodyExceptionStatus.CorrectiveAction),
            Stage(MovementCustodyExceptionStatus.Resolved),
            Stage(MovementCustodyExceptionStatus.Closed),
            Stage(MovementCustodyExceptionStatus.Dismissed),
            open.Count(item => Map(item, now).SlaBreached),
            open.Count(item => item.AssignedTo is null),
            MovementCustodyExceptionType.All.ToDictionary(type => type, type => open.Count(item => TypeOf(item) == type)),
            MovementCustodyExceptionSeverity.All.ToDictionary(severity => severity, severity => open.Count(item => item.Severity == severity)),
            open.GroupBy(item => item.SiteName ?? "Unknown site").ToDictionary(group => group.Key, group => group.Count()),
            hours.Count == 0 ? null : Math.Round(hours.Average(), 1)));
    }

    public async Task<IResult> TriggersAsync(string? siteId, string? severity, string? clientId, CancellationToken cancellationToken)
    {
        var open = await exceptions.SearchAsync(new MovementCustodyExceptionFilter("open", null, null, ClientScope(currentUser, clientId), severity, siteId, Limit: 5000), cancellationToken);
        return Results.Ok(ExceptionTypeCatalogue.All.Select(item => new ExceptionTriggerResponse(
                item.Type, item.Trigger, item.DetectedFrom, item.DefaultSeverity,
                settings.SlaHours.TryGetValue(item.Type, out var sla) ? sla : item.SlaHours, item.ManualAllowed,
                open.Count(exception => TypeOf(exception) == item.Type)))
            .ToList());
    }

    public async Task<IResult> OptionsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var sites = await places.GetSitesAsync(null, ClientScope(currentUser, clientId), 500, cancellationToken);
        return Results.Ok(new ExceptionOptionsResponse(
            MovementCustodyExceptionType.All, MovementCustodyExceptionStatus.All, MovementCustodyExceptionStatus.OpenStages,
            MovementCustodyExceptionSeverity.All, sites.Select(site => new ExceptionOptionItem(site.Id, site.Name)).ToList(), LinkedTypes, SourceLegend));
    }

    public async Task<IResult> ScanAsync(CancellationToken cancellationToken) => Results.Ok(await scanner.ScanAsync(cancellationToken));

    // ---------------------------------------------------------------- create / update / delete

    public async Task<IResult> CreateAsync(CreateExceptionRequest request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var definition = ExceptionTypeCatalogue.Find(request.ExceptionType);
        if (definition is null)
        {
            errors["ExceptionType"] = [$"Exception type must be one of: {string.Join(", ", MovementCustodyExceptionType.All)}."];
        }

        string? severity = null;
        if (request.Severity is not null && (severity = Severity(request.Severity)) is null)
        {
            errors["Severity"] = [$"Severity must be one of: {string.Join(", ", MovementCustodyExceptionSeverity.All)}."];
        }

        AssetSnapshot? asset = null;
        if (string.IsNullOrWhiteSpace(request.AssetId))
        {
            errors["AssetId"] = ["Choose the asset."];
        }
        else if ((asset = await assets.GetAsync(request.AssetId.Trim(), cancellationToken)) is null)
        {
            errors["AssetId"] = [$"Asset '{request.AssetId}' was not found in the asset register."];
        }

        if (request.DetectedAt > DateTime.UtcNow.AddMinutes(5))
        {
            errors["DetectedAt"] = ["Detected At cannot be in the future."];
        }

        foreach (var (field, value) in new[] { ("Title", request.Title), ("Details", request.Details), ("ExpectedLocation", request.ExpectedLocation), ("ObservedLocation", request.ObservedLocation) })
        {
            if (value?.Length > TextMax)
            {
                errors[field] = [$"At most {TextMax} characters."];
            }
        }

        var clientId = ClientScope(currentUser, request.ClientId) ?? asset?.ClientId;
        LinkedTransaction? link = null;
        if (!string.IsNullOrWhiteSpace(request.LinkedType) || !string.IsNullOrWhiteSpace(request.LinkedNumber))
        {
            var (found, error) = await FindLinkAsync(request.LinkedType, request.LinkedNumber, clientId, cancellationToken);
            if (error is not null)
            {
                errors["LinkedNumber"] = [error];
            }
            else if (found is not null && asset is not null && found.AssetIds.Count > 0 && !found.AssetIds.Contains(asset.Id) && !asset.Keys.Any(found.AssetIds.Contains))
            {
                errors["LinkedNumber"] = [$"{found.Number} does not include {asset.Code}."];
            }

            link = found;
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var custody = await custodyRecords.GetCurrentForAssetAsync(asset!.Id, cancellationToken);
        var site = asset.SiteId is null ? null : await places.GetSiteAsync(asset.SiteId, clientId, cancellationToken);
        var detectedAt = request.DetectedAt?.ToUniversalTime() ?? DateTime.UtcNow;
        var sla = settings.SlaHours.TryGetValue(definition!.Type, out var configured) ? configured : definition.SlaHours;
        var exception = new MovementCustodyException
        {
            ExceptionType = definition.Type,
            Severity = severity ?? definition.DefaultSeverity,
            AssetId = asset.Id,
            AssetCode = asset.Code,
            AssetName = asset.Name,
            Title = Clean(request.Title) ?? $"{definition.Type}: {asset.Code}",
            Details = Clean(request.Details),
            SourceModule = "Movement & Custody",
            DetectedBy = Clean(request.DetectedBy) ?? $"Reported by {Actor(currentUser)}",
            Sources = link is null ? ["FE"] : ["FE", "LM"],
            ExpectedLocation = Clean(request.ExpectedLocation),
            ObservedLocation = Clean(request.ObservedLocation),
            Location = Clean(request.ObservedLocation),
            SiteId = asset.SiteId,
            SiteName = site?.Name,
            CurrentCustodian = custody?.Custodian,
            RelatedCustodyId = custody?.Id,
            LinkedType = link?.Type,
            LinkedId = link?.Id,
            LinkedNumber = link?.Number,
            LinkedNote = link?.Note,
            RelatedMovementId = link?.Type == "Asset Movement" ? link.Id : null,
            SlaHours = sla,
            DetectedAt = detectedAt,
            LastDetectedAt = detectedAt,
            DedupeKey = $"manual:{ObjectId.GenerateNewId()}",
            Manual = true,
            ClientId = clientId,
            CreatedBy = Actor(currentUser)
        };
        var id = await exceptions.RaiseAsync(exception, NextNumberAsync(clientId), cancellationToken);
        var created = (await exceptions.GetByIdAsync(id!, cancellationToken))!;
        await LogAsync(created, "Raised", cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.AssignTo))
        {
            var assigned = await AssignAsync(created.Id, new AssignExceptionRequest(request.AssignTo), cancellationToken);
            if (assigned is IStatusCodeHttpResult { StatusCode: >= 400 })
            {
                return assigned;
            }

            created = (await exceptions.GetByIdAsync(id!, cancellationToken))!;
        }

        return Results.Created($"/api/movement-custody-exceptions/{created.Id}", Map(created, DateTime.UtcNow));
    }

    public async Task<IResult> UpdateAsync(string id, UpdateExceptionRequest request, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (!exception.Active)
        {
            return Conflict("Status", $"{exception.ExceptionNumber} is {StatusOf(exception)}; reopen it to change it.");
        }

        var errors = new Dictionary<string, string[]>();
        string? severity = null;
        if (request.Severity is not null && (severity = Severity(request.Severity)) is null)
        {
            errors["Severity"] = [$"Severity must be one of: {string.Join(", ", MovementCustodyExceptionSeverity.All)}."];
        }

        if (request.SlaHours is < 1 or > 24 * 90)
        {
            errors["SlaHours"] = ["The SLA must be between 1 and 2160 hours."];
        }

        if (request.Title is not null && string.IsNullOrWhiteSpace(request.Title))
        {
            errors["Title"] = ["The title cannot be empty."];
        }

        foreach (var (field, value) in new[] { ("Title", request.Title), ("Details", request.Details), ("RootCause", request.RootCause), ("CorrectiveAction", request.CorrectiveAction) })
        {
            if (value?.Length > TextMax)
            {
                errors[field] = [$"At most {TextMax} characters."];
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var changes = new List<string>();
        if (severity is not null && severity != exception.Severity) { changes.Add($"severity {exception.Severity} → {severity}"); exception.Severity = severity; }
        if (request.SlaHours is { } sla && sla != exception.SlaHours) { changes.Add($"SLA {sla}h"); exception.SlaHours = sla; exception.DueAt = exception.DetectedAt.AddHours(sla); }
        if (Clean(request.Title) is { } title) { exception.Title = title; changes.Add("title"); }
        if (request.Details is not null) { exception.Details = Clean(request.Details); changes.Add("details"); }
        if (request.ExpectedLocation is not null) { exception.ExpectedLocation = Clean(request.ExpectedLocation); changes.Add("expected location"); }
        if (request.ObservedLocation is not null) { exception.ObservedLocation = Clean(request.ObservedLocation); changes.Add("observed location"); }
        if (request.RootCause is not null) { exception.RootCause = Clean(request.RootCause); changes.Add("root cause"); }
        if (request.CorrectiveAction is not null) { exception.CorrectiveAction = Clean(request.CorrectiveAction); changes.Add("corrective action"); }

        Record(exception, "Updated", null, string.Join(", ", changes));
        return await SaveAsync(exception, "Updated", cancellationToken);
    }

    /// <summary>Only an exception raised by a person, still Detected, can be deleted; others are dismissed.</summary>
    public async Task<IResult> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (!exception.Manual || StatusOf(exception) != MovementCustodyExceptionStatus.Detected)
        {
            return Conflict("Status", exception.Manual
                ? $"{exception.ExceptionNumber} is {StatusOf(exception)}; dismiss it instead."
                : $"{exception.ExceptionNumber} was raised by {exception.SourceModule}; dismiss it instead.");
        }

        exception.IsDeleted = true;
        exception.Active = false;
        Stamp(exception, currentUser);
        await exceptions.UpdateAsync(exception.Id, exception, cancellationToken);
        await LogAsync(exception, "Deleted", cancellationToken);
        return Results.NoContent();
    }

    // ---------------------------------------------------------------- workflow

    public async Task<IResult> InvestigateAsync(string id, ExceptionDecisionRequest? request, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (StatusOf(exception) != MovementCustodyExceptionStatus.Detected)
        {
            return Conflict("Status", $"Only a Detected exception can move to Investigating; {exception.ExceptionNumber} is {StatusOf(exception)}.");
        }

        exception.AcknowledgedBy = Actor(currentUser);
        exception.AcknowledgedAt = DateTime.UtcNow;
        Move(exception, MovementCustodyExceptionStatus.Investigating, "Investigation started", request?.Remarks);
        return await SaveAsync(exception, "Investigating", cancellationToken);
    }

    public async Task<IResult> AssignAsync(string id, AssignExceptionRequest request, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (!exception.Active)
        {
            return Conflict("Status", $"{exception.ExceptionNumber} is {StatusOf(exception)}.");
        }

        var target = Clean(request.AssignTo);
        if (target is null || target.Length > 200)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["AssignTo"] = ["Choose a user or name a team."] });
        }

        var user = await places.GetUserAsync(target, exception.ClientId, cancellationToken);
        if (user is { IsActive: false })
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["AssignTo"] = [$"{user.Name} is {user.Status} in User Management."] });
        }

        exception.AssignedTo = user is null
            ? new ExceptionAssignee { Type = "Team", Name = target }
            : new ExceptionAssignee { Type = "User", UserId = user.UserId, Name = user.Name, Department = user.Department, Email = user.Email };
        exception.AssignedBy = Actor(currentUser);
        exception.AssignedAt = DateTime.UtcNow;
        exception.AcknowledgedAt ??= DateTime.UtcNow;
        exception.AcknowledgedBy ??= Actor(currentUser);
        var stage = StatusOf(exception) == MovementCustodyExceptionStatus.CorrectiveAction ? MovementCustodyExceptionStatus.CorrectiveAction : MovementCustodyExceptionStatus.Assigned;
        Move(exception, stage, $"Assigned to {exception.AssignedTo.Name}", request.Remarks);
        return await SaveAsync(exception, $"Assigned to {exception.AssignedTo.Name}", cancellationToken);
    }

    public async Task<IResult> CorrectiveActionAsync(string id, CorrectiveActionRequest request, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (!exception.Active)
        {
            return Conflict("Status", $"{exception.ExceptionNumber} is {StatusOf(exception)}.");
        }

        var errors = new Dictionary<string, string[]>();
        var rootCause = Clean(request.RootCause) ?? exception.RootCause;
        var action = Clean(request.CorrectiveAction);
        if (rootCause is null) errors["RootCause"] = ["Give the root cause."];
        if (action is null) errors["CorrectiveAction"] = ["Say what corrective action is being taken."];
        if (rootCause?.Length > TextMax) errors["RootCause"] = [$"At most {TextMax} characters."];
        if (action?.Length > TextMax) errors["CorrectiveAction"] = [$"At most {TextMax} characters."];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        exception.RootCause = rootCause;
        exception.CorrectiveAction = action;
        exception.AcknowledgedAt ??= DateTime.UtcNow;
        exception.AcknowledgedBy ??= Actor(currentUser);
        Move(exception, MovementCustodyExceptionStatus.CorrectiveAction, "Corrective action", request.Remarks ?? action);
        return await SaveAsync(exception, "Corrective Action", cancellationToken);
    }

    /// <summary>High and Critical exceptions need a root cause to be resolved.</summary>
    public async Task<IResult> ResolveAsync(string id, ExceptionDecisionRequest? request, CancellationToken cancellationToken)
    {
        var remarks = Clean(request?.Remarks);
        if (remarks is null || remarks.Length > 500)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Remarks"] = [remarks is null ? "Say how the exception was resolved" : "At most 500 characters"]
            });
        }

        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (!exception.Active)
        {
            return Conflict("Status", $"The exception is already {StatusOf(exception)}");
        }

        exception.RootCause = Clean(request!.RootCause) ?? exception.RootCause;
        exception.CorrectiveAction = Clean(request.CorrectiveAction) ?? exception.CorrectiveAction;
        if (exception.Severity is MovementCustodyExceptionSeverity.High or MovementCustodyExceptionSeverity.Critical && exception.RootCause is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["RootCause"] = [$"A {exception.Severity} exception needs a root cause to be resolved."] });
        }

        exception.Active = false; // the same signal later opens a new exception
        exception.ResolvedBy = Actor(currentUser);
        exception.ResolvedAt = DateTime.UtcNow;
        exception.Resolution = remarks;
        Move(exception, MovementCustodyExceptionStatus.Resolved, "Resolved", remarks);
        return await SaveAsync(exception, "Resolved", cancellationToken);
    }

    public async Task<IResult> CloseAsync(string id, ExceptionDecisionRequest? request, CancellationToken cancellationToken)
    {
        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (StatusOf(exception) != MovementCustodyExceptionStatus.Resolved)
        {
            return Conflict("Status", $"Only a resolved exception can be closed; {exception.ExceptionNumber} is {StatusOf(exception)}.");
        }

        exception.ClosedBy = Actor(currentUser);
        exception.ClosedAt = DateTime.UtcNow;
        Move(exception, MovementCustodyExceptionStatus.Closed, "Closed", request?.Remarks);
        return await SaveAsync(exception, "Closed", cancellationToken);
    }

    public async Task<IResult> DismissAsync(string id, ExceptionDecisionRequest? request, CancellationToken cancellationToken)
    {
        var reason = Clean(request?.Remarks);
        if (reason is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say why the exception is dismissed (e.g. false positive)."] });
        }

        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (!exception.Active)
        {
            return Conflict("Status", $"{exception.ExceptionNumber} is {StatusOf(exception)}.");
        }

        exception.Active = false;
        exception.ResolvedBy = Actor(currentUser);
        exception.ResolvedAt = DateTime.UtcNow;
        exception.Resolution = reason;
        Move(exception, MovementCustodyExceptionStatus.Dismissed, "Dismissed", reason);
        return await SaveAsync(exception, "Dismissed", cancellationToken);
    }

    public async Task<IResult> ReopenAsync(string id, ExceptionDecisionRequest? request, CancellationToken cancellationToken)
    {
        var reason = Clean(request?.Remarks);
        if (reason is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say why the exception is reopened."] });
        }

        var exception = await LoadAsync(id, cancellationToken);
        if (exception is null)
        {
            return NotFound();
        }

        if (StatusOf(exception) is not (MovementCustodyExceptionStatus.Resolved or MovementCustodyExceptionStatus.Dismissed))
        {
            return Conflict("Status", $"Only a resolved or dismissed exception can be reopened; {exception.ExceptionNumber} is {StatusOf(exception)}.");
        }

        exception.Active = true;
        exception.ResolvedAt = null;
        exception.ResolvedBy = null;
        exception.Resolution = null;
        Move(exception, MovementCustodyExceptionStatus.Investigating, "Reopened", reason);
        try
        {
            return await SaveAsync(exception, "Reopened", cancellationToken);
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return Conflict("Status", "A newer exception for the same signal is already open; work that one.");
        }
    }

    // ---------------------------------------------------------------- helpers

    private sealed record LinkedTransaction(string Type, string Id, string Number, string? Note, IReadOnlyList<string> AssetIds);

    private async Task<(LinkedTransaction? Link, string? Error)> FindLinkAsync(string? type, string? number, string? clientId, CancellationToken cancellationToken)
    {
        var kind = LinkedTypes.FirstOrDefault(item => string.Equals(item, type?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (kind is null)
        {
            return (null, $"Linked type must be one of: {string.Join(", ", LinkedTypes)}.");
        }

        var value = Clean(number);
        if (value is null)
        {
            return (null, $"Give the {kind} number.");
        }

        var (collection, field) = kind switch
        {
            "Asset Movement" => (AssetMovementRepository.CollectionName, "movement_number"),
            "Check-Out" => (AssetCheckOutRepository.CollectionName, "transaction_number"),
            "Reservation" => (AssetReservationRepository.CollectionName, "reservation_number"),
            "Custody Record" => (CustodyRecordRepository.CollectionName, "custody_number"),
            "Temporary Transfer" => (TemporaryTransferRepository.CollectionName, "transfer_number"),
            _ => (TemporaryTransferRepository.CollectionName, "gate_pass.number")
        };
        var filter = Builders<BsonDocument>.Filter;
        var match = filter.Eq(field, value) & filter.Ne("is_deleted", true);
        if (ObjectId.TryParse(value, out var objectId))
        {
            match = (filter.Eq(field, value) | filter.Eq("_id", objectId)) & filter.Ne("is_deleted", true);
        }

        if (!string.IsNullOrWhiteSpace(clientId))
        {
            match &= filter.Eq("client_id", clientId) | filter.Eq("client_id", BsonNull.Value) | filter.Exists("client_id", false);
        }

        var document = await database.GetCollection<BsonDocument>(collection)
            .Find(match, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return (null, $"{kind} '{value}' was not found.");
        }

        var assetIds = new List<string>();
        void Add(BsonValue? item)
        {
            if (item is { IsString: true } && item.AsString.Length > 0) assetIds.Add(item.AsString);
        }

        Add(document.GetValue("asset_id", BsonNull.Value));
        foreach (var arrayName in new[] { "assets", "items" })
        {
            if (document.TryGetValue(arrayName, out var array) && array.IsBsonArray)
            {
                foreach (var item in array.AsBsonArray.Where(item => item.IsBsonDocument))
                {
                    Add(item.AsBsonDocument.GetValue("asset_id", BsonNull.Value));
                }
            }
        }

        if (document.TryGetValue("asset", out var nested) && nested.IsBsonDocument)
        {
            Add(nested.AsBsonDocument.GetValue("asset_id", BsonNull.Value));
        }

        string? note = null;
        var shown = document.GetValue(field.Split('.')[0], BsonNull.Value) is { IsString: true } text ? text.AsString : value;
        if (kind == "Gate Pass" && document.TryGetValue("gate_pass", out var pass) && pass.IsBsonDocument)
        {
            var gate = pass.AsBsonDocument;
            shown = gate.GetValue("number", value).ToString()!;
            var status = gate.GetValue("status", BsonNull.Value);
            note = status is { IsString: true } && status.AsString != TransferGatePassStatus.Open ? status.AsString.ToLowerInvariant()
                : gate.TryGetValue("valid_until", out var until) && until.IsValidDateTime && until.ToUniversalTime() < DateTime.UtcNow ? "expired" : null;
        }

        return (new LinkedTransaction(kind, document["_id"].ToString()!, shown, note, assetIds), null);
    }

    private async Task<MovementCustodyException?> LoadAsync(string id, CancellationToken cancellationToken)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var exception = await exceptions.GetByIdAsync(id, cancellationToken);
        return Visible(exception, currentUser) ? exception : null;
    }

    private async Task<IResult> SaveAsync(MovementCustodyException exception, string action, CancellationToken cancellationToken)
    {
        exception.Status = MovementCustodyExceptionStatus.Normalize(exception.Status) ?? exception.Status;
        exception.ExceptionType = TypeOf(exception);
        Stamp(exception, currentUser);
        await exceptions.UpdateAsync(exception.Id, exception, cancellationToken);
        await LogAsync(exception, action, cancellationToken);
        return Results.Ok(Map(exception, DateTime.UtcNow));
    }

    private void Move(MovementCustodyException exception, string to, string action, string? remarks)
    {
        var from = StatusOf(exception);
        exception.Status = to;
        Record(exception, action, from, Clean(remarks));
    }

    private void Record(MovementCustodyException exception, string action, string? from, string? remarks) =>
        exception.History.Add(new ExceptionActivity
        {
            At = DateTime.UtcNow, By = Actor(currentUser), Action = action, FromStatus = from, ToStatus = StatusOf(exception), Remarks = remarks
        });

    private Func<CancellationToken, Task<string>> NextNumberAsync(string? clientId) => token =>
        numbering.NextAsync(MovementCustodyIntegration.Module, "Exception",
            new NumberingDefault("movement_custody_exception_number", next => $"EXC-{next:D6}"), clientId, token);

    public static MovementCustodyExceptionResponse Map(MovementCustodyException item, DateTime now)
    {
        var end = item.Active ? now : item.ResolvedAt ?? item.ClosedAt ?? item.UpdatedAt ?? now;
        var age = end - item.DetectedAt;
        var sla = item.SlaHours ?? ExceptionTypeCatalogue.Find(item.ExceptionType)?.SlaHours;
        var due = item.DueAt ?? (sla is null ? null : item.DetectedAt.AddHours(sla.Value));
        return new MovementCustodyExceptionResponse(
            item.Id, item.ExceptionNumber, TypeOf(item), item.Severity, StatusOf(item), item.Active, item.AssetId, item.AssetCode, item.AssetName,
            item.Title, item.Details, item.DetectedAt, item.LastDetectedAt, item.Occurrences, item.DetectedBy,
            item.Sources.Count > 0 ? item.Sources : ExceptionTypeCatalogue.Find(item.ExceptionType)?.DetectedFrom ?? [],
            item.SourceModule, item.SourceReference, item.SiteId, item.SiteName, item.ExpectedLocation, item.ObservedLocation ?? item.Location,
            item.LinkedType is null ? null : new ExceptionLinkResponse(item.LinkedType, item.LinkedId, item.LinkedNumber, item.LinkedNote),
            item.CurrentCustodian is null ? null : new ExceptionPersonResponse(item.CurrentCustodian.CustodianType, item.CurrentCustodian.CustodianId,
                item.CurrentCustodian.CustodianName, item.CurrentCustodian.DepartmentName),
            item.AssignedTo is null ? null : new ExceptionPersonResponse(item.AssignedTo.Type, item.AssignedTo.UserId, item.AssignedTo.Name, item.AssignedTo.Department),
            item.AssignedAt, Math.Round(age.TotalHours, 1), Age(age), sla, due,
            sla is null ? null : Math.Round(100 * age.TotalHours / sla.Value, 1), due is not null && end > due,
            item.RootCause, item.CorrectiveAction, item.AcknowledgedBy, item.AcknowledgedAt, item.ResolvedBy, item.ResolvedAt, item.Resolution,
            item.ClosedBy, item.ClosedAt, item.Manual,
            item.History.Select(entry => new ExceptionActivityResponse(entry.At, entry.By, entry.Action, entry.FromStatus, entry.ToStatus, entry.Remarks)).ToList());
    }

    private static string TypeOf(MovementCustodyException item) => MovementCustodyExceptionType.Normalize(item.ExceptionType) ?? item.ExceptionType;

    private static string StatusOf(MovementCustodyException item) =>
        MovementCustodyExceptionStatus.Normalize(item.Status) ?? (item.Active ? MovementCustodyExceptionStatus.Detected : MovementCustodyExceptionStatus.Resolved);

    private static string? Severity(string? value) =>
        MovementCustodyExceptionSeverity.All.FirstOrDefault(item => string.Equals(item, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static int SeverityRank(string severity) => severity switch
    {
        MovementCustodyExceptionSeverity.Critical => 0,
        MovementCustodyExceptionSeverity.High => 1,
        MovementCustodyExceptionSeverity.Medium => 2,
        _ => 3
    };

    private static string Age(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h" : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h" : $"{Math.Max(0, (int)span.TotalMinutes)}m";

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static IResult NotFound() => Results.NotFound(new { message = "Exception not found." });

    private Task LogAsync(MovementCustodyException exception, string action, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(EntityName, exception.Id, $"{exception.ExceptionNumber}: {action}", action, cancellationToken) ?? Task.CompletedTask;
}

/// <summary>Runs the exception scan on a schedule.</summary>
public sealed class ExceptionScanWorker(IServiceScopeFactory scopes, MovementCustodyExceptionSettings settings, ILogger<ExceptionScanWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.ScanEveryMinutes <= 0)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ExceptionScanner>().ScanAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Movement & Custody exception scan failed.");
                }

                await Task.Delay(TimeSpan.FromMinutes(Math.Max(5, settings.ScanEveryMinutes)), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
