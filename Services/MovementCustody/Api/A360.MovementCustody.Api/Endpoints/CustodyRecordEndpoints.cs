using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Validation;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.MovementCustody.Integration.Administration;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Custody of assets: check-out, acknowledgement, handover, extension, return, release and the per-asset chain
/// of custody. The Custody Management table itself is served by <see cref="CustodyBoardEndpoints"/>.
/// </summary>
public static class CustodyRecordEndpoints
{
    private const string EntityName = "CustodyRecord";
    private const string SequenceName = "custody_record_number";
    private const string NumberPrefix = "CUS-";

    public static RouteGroupBuilder MapCustodyRecordEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/custody-records")
            .WithTags("CustodyRecords");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<ICustodyRecordRepository, CustodyRecord>());

        group.MapGet("", GetRecordsAsync).WithName("GetCustodyRecords");
        group.MapGet("/options", GetOptions).WithName("GetCustodyOptions");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetCustodySummary");
        group.MapGet("/assets/{assetId}/current", GetCurrentForAssetAsync).WithName("GetCurrentAssetCustody");
        group.MapGet("/assets/{assetId}/history", GetHistoryForAssetAsync).WithName("GetAssetCustodyHistory");
        group.MapGet("/{id}", GetRecordByIdAsync).WithName("GetCustodyRecordById");
        group.MapGet("/{id}/details", GetDetailsAsync).WithName("GetCustodyRecordDetails");
        group.MapGet("/{id}/report", DownloadReportAsync).WithName("DownloadCustodyReport");
        group.MapPost("", CheckOutAsync).WithName("CheckOutAssetCustody");
        group.MapPut("/{id}", UpdateRecordAsync).WithName("UpdateCustodyRecord");
        group.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeCustody");
        group.MapPost("/{id}/handover", HandoverAsync).WithName("HandoverCustody");
        group.MapPost("/{id}/return", ReturnAsync).WithName("ReturnCustody");
        group.MapPost("/{id}/extend", ExtendAsync).WithName("ExtendCustody");
        group.MapPost("/{id}/release", ReleaseAsync).WithName("ReleaseCustody");
        group.MapDelete("/{id}", DeleteRecordAsync).WithName("DeleteCustodyRecord");

        return group;
    }

    private static async Task<IResult> GetRecordsAsync(
        string? search,
        string? status,
        string? assetId,
        string? custodianId,
        string? clientId,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var overdueOnly = string.Equals(status, CustodyStatus.Overdue, StringComparison.OrdinalIgnoreCase);
        var records = await repository.SearchAsync(
            new CustodyRecordFilter(search, overdueOnly ? null : status, assetId, custodianId, overdueOnly, ClientScope(currentUser, clientId)),
            cancellationToken);

        return Results.Ok(records.Select(CustodyRecordResponse.FromEntity));
    }

    /// <summary>Custody types come from the Custody Type master (Master Data Management).</summary>
    private static async Task<IResult> GetOptions(
        IMasterListProvider masterLists, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok(new CustodyOptionsResponse(
            CustodianTypes.All,
            CustodyStatus.All,
            (await masterLists.GetAsync(MasterList.CustodyTypes, currentUser.GetCurrentUser()?.ClientId, null, cancellationToken))
                .Select(item => item.Name).ToList(),
            ["New", "Good", "Fair", "Poor", "Damaged"]));

    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var records = await repository.SearchAsync(
            new CustodyRecordFilter(null, null, null, null, false, ClientScope(currentUser, clientId)),
            cancellationToken);

        var now = DateTime.UtcNow;
        var weekEnd = now.Date.AddDays(7);
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var open = records.Where(record => record.Status == CustodyStatus.CheckedOut).ToList();

        return Results.Ok(new CustodySummaryResponse(
            open.Count,
            open.Count(CustodyRecordResponse.Overdue),
            open.Count(record => record.ExpectedReturnDate >= now && record.ExpectedReturnDate < weekEnd),
            records.Count(record => record.Status == CustodyStatus.Returned && record.ReturnedAt >= monthStart),
            open.Count(record => !record.Acknowledged)));
    }

    private static async Task<IResult> GetCurrentForAssetAsync(
        string assetId,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var record = await repository.GetCurrentForAssetAsync(assetId, cancellationToken);
        return Visible(record, currentUser)
            ? Results.Ok(CustodyRecordResponse.FromEntity(record!))
            : Results.NotFound(new { message = "The asset is not in anyone's custody." });
    }

    private static async Task<IResult> GetHistoryForAssetAsync(
        string assetId,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var records = await repository.GetHistoryForAssetAsync(assetId, cancellationToken);
        return Results.Ok(records
            .Where(record => Visible(record, currentUser))
            .Select(CustodyRecordResponse.FromEntity));
    }

    private static async Task<IResult> GetRecordByIdAsync(
        string id,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("custody record");
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(record, currentUser))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record!.Id, record.CustodyNumber, EventAction.Viewed, cancellationToken);

        return Results.Ok(CustodyRecordResponse.FromEntity(record));
    }

    /// <summary>The panels under the table: Custody Details, Custodian Information, Custody Timeline, Custody Actions.</summary>
    private static async Task<IResult> GetDetailsAsync(
        string id,
        ICustodyRecordRepository repository,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("custody record");
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(record, currentUser))
        {
            return Results.NotFound();
        }

        var asset = await assetReader.FindAsync(record!.AssetId, cancellationToken);
        var history = await VisibleHistoryAsync(record.AssetId, repository, currentUser, cancellationToken);

        return Results.Ok(CustodyDetailsBuilder.Build(record, asset, history));
    }

    /// <summary>The Download Report button: the asset's whole chain of custody as CSV, oldest first.</summary>
    private static async Task<IResult> DownloadReportAsync(
        string id,
        ICustodyRecordRepository repository,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("custody record");
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(record, currentUser))
        {
            return Results.NotFound();
        }

        var asset = await assetReader.FindAsync(record!.AssetId, cancellationToken);
        var history = await VisibleHistoryAsync(record.AssetId, repository, currentUser, cancellationToken);
        var assetCode = asset?.Code ?? record.AssetTag ?? record.AssetId;

        await eventLogger.LogAsync(EntityName, record.Id, $"{record.CustodyNumber}: Report downloaded", EventAction.Viewed, cancellationToken);

        return CsvFile.Result(
            $"custody-report-{FileNamePart(assetCode)}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Custody No", "Asset ID", "Asset Name", "Category", "Model", "Serial No", "Custodian", "Custodian Type",
             "Employee ID", "Designation", "Department", "Business Unit", "Custody Type", "Purpose", "Custody From",
             "Checked Out By", "Expected Until", "Extensions", "Accepted At", "Ended At", "Ended By / Handed To",
             "Custody Status", "Condition Out", "Condition In", "Release Reason", "Remarks"],
            history.Select(item => new[]
            {
                item.CustodyNumber, assetCode, item.AssetName ?? asset?.AssetName, asset?.Category, asset?.Model,
                asset?.SerialNumber, item.Custodian.CustodianName, item.Custodian.CustodianType, item.Custodian.CustodianCode,
                item.Custodian.Designation, item.Custodian.DepartmentName, item.Custodian.BusinessUnit, item.CustodyType,
                item.Purpose, CsvFile.DateTime(item.CheckedOutAt), item.CheckedOutBy, CsvFile.DateTime(item.ExpectedReturnDate),
                item.Extensions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                CsvFile.DateTime(item.AcknowledgedAt), CsvFile.DateTime(item.ReturnedAt), item.ReturnedTo,
                CustodyBoardBuilder.StatusOf(item), item.ConditionOut, item.ConditionIn, item.ReleaseReason,
                item.ReturnRemarks ?? item.Remarks
            }));
    }

    private static async Task<IResult> CheckOutAsync(
        CheckOutCustodyRequest request,
        ICustodyRecordRepository repository,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var assetId = request.AssetId!.Trim();
        var current = await repository.GetCurrentForAssetAsync(assetId, cancellationToken);
        if (current is not null)
        {
            return Conflict("AssetId",
                $"The asset is already checked out to {current.Custodian.CustodianName} ({current.CustodyNumber}); return or hand it over instead");
        }

        var record = await NewRecordAsync(
            numbering, currentUser, assetId, request.AssetTag, request.AssetName, request.Custodian!,
            request.CustodyType, request.Purpose, request.CheckedOutAt, request.ConditionOut, request.ExpectedReturnDate,
            request.Remarks, cancellationToken);
        record.AssetMovementId = Text.Clean(request.AssetMovementId);

        record = await repository.CreateAsync(record, cancellationToken);

        await eventLogger.LogAsync(EntityName, record.Id, record.CustodyNumber, EventAction.Created, cancellationToken);

        return Results.Created($"/api/custody-records/{record.Id}", CustodyRecordResponse.FromEntity(record));
    }

    private static async Task<IResult> UpdateRecordAsync(
        string id,
        UpdateCustodyRequest request,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var errors = request.Validate(record!);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        request.ApplyTo(record!);
        return await SaveAsync(record!, repository, currentUser, eventLogger, record!.CustodyNumber, cancellationToken);
    }

    private static async Task<IResult> AcknowledgeAsync(
        string id,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken, allowCheckOut: true);
        if (problem is not null)
        {
            return problem;
        }

        if (!record!.Acknowledged)
        {
            record.Acknowledged = true;
            record.AcknowledgedAt = DateTime.UtcNow;
        }

        return await SaveAsync(record, repository, currentUser, eventLogger, $"{record.CustodyNumber}: Acknowledged", cancellationToken);
    }

    private static async Task<IResult> ReturnAsync(
        string id,
        ReturnCustodyRequest? request,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var returnedAt = request?.ReturnedAt ?? DateTime.UtcNow;
        if (returnedAt < record!.CheckedOutAt)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ReturnedAt"] = ["ReturnedAt cannot be before the check-out date"]
            });
        }

        record.Status = CustodyStatus.Returned;
        record.ReturnedTo = Actor(currentUser);
        record.ReturnedAt = returnedAt;
        record.ConditionIn = Text.Clean(request?.ConditionIn);
        record.ReturnRemarks = Text.Clean(request?.Remarks);

        return await SaveAsync(record, repository, currentUser, eventLogger, $"{record.CustodyNumber}: Returned", cancellationToken);
    }

    /// <summary>Extend Custody: a later expected return date; the previous date, reason and user are kept.</summary>
    private static async Task<IResult> ExtendAsync(
        string id,
        ExtendCustodyRequest request,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var now = DateTime.UtcNow;
        var errors = request.Validate(record!, now);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        record!.Extensions.Add(new CustodyExtension
        {
            PreviousExpectedReturnDate = record.ExpectedReturnDate,
            NewExpectedReturnDate = request.NewExpectedReturnDate!.Value,
            Reason = request.Reason!.Trim(),
            ExtendedBy = Actor(currentUser),
            ExtendedAt = now
        });
        record.ExpectedReturnDate = request.NewExpectedReturnDate;

        return await SaveAsync(record, repository, currentUser, eventLogger, $"{record.CustodyNumber}: Extended", cancellationToken);
    }

    /// <summary>Release Custody: ends custody without a check-in, e.g. permanent custody no longer needed.</summary>
    private static async Task<IResult> ReleaseAsync(
        string id,
        ReleaseCustodyRequest request,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var errors = request.Validate(record!);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        record!.Status = CustodyStatus.Released;
        record.ReturnedTo = Actor(currentUser);
        record.ReturnedAt = request.ReleasedAt ?? DateTime.UtcNow;
        record.ReleaseReason = request.Reason!.Trim();
        record.ConditionIn = Text.Clean(request.ConditionIn);
        record.ReturnRemarks = Text.Clean(request.Remarks);

        return await SaveAsync(record, repository, currentUser, eventLogger, $"{record.CustodyNumber}: Released", cancellationToken);
    }

    private static async Task<IResult> HandoverAsync(
        string id,
        HandoverCustodyRequest request,
        ICustodyRecordRepository repository,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (current, problem) = await LoadOpenAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var handedOverAt = request.HandedOverAt ?? DateTime.UtcNow;
        if (handedOverAt < current!.CheckedOutAt)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["HandedOverAt"] = ["HandedOverAt cannot be before the current check-out date"]
            });
        }

        var next = await NewRecordAsync(
            numbering, currentUser, current.AssetId, current.AssetTag, current.AssetName, request.Custodian!,
            request.CustodyType ?? current.CustodyType, request.Purpose ?? current.Purpose, handedOverAt, request.Condition,
            request.ExpectedReturnDate, request.Remarks, cancellationToken);
        next.PreviousCustodyId = current.Id;
        next.AssetMovementId = current.AssetMovementId;
        next = await repository.CreateAsync(next, cancellationToken);

        current.Status = CustodyStatus.HandedOver;
        current.ReturnedTo = next.Custodian.CustodianName;
        current.ReturnedAt = handedOverAt;
        current.ConditionIn = Text.Clean(request.Condition);
        current.NextCustodyId = next.Id;
        Stamp(current, currentUser);
        await repository.UpdateAsync(current.Id, current, cancellationToken);

        await eventLogger.LogAsync(EntityName, current.Id, $"{current.CustodyNumber}: Handed over", EventAction.Updated, cancellationToken);
        await eventLogger.LogAsync(EntityName, next.Id, next.CustodyNumber, EventAction.Created, cancellationToken);

        return Results.Created($"/api/custody-records/{next.Id}", CustodyRecordResponse.FromEntity(next));
    }

    private static async Task<IResult> DeleteRecordAsync(
        string id,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("custody record");
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(record, currentUser))
        {
            return Results.NotFound();
        }

        // Closed records are the asset's chain of custody and stay; only an entry made by mistake can be removed.
        if (record!.Status != CustodyStatus.CheckedOut || record.PreviousCustodyId is not null)
        {
            return Conflict("Status", "Only an open check-out that was not made by a handover can be deleted");
        }

        if (ManagedByCheckOut(record) is { } refusal)
        {
            return refusal;
        }

        record.IsDeleted = true;
        Stamp(record, currentUser);
        await repository.UpdateAsync(id, record, cancellationToken);

        await eventLogger.LogAsync(EntityName, record.Id, record.CustodyNumber, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>A new open (Checked Out) record with the next custody number; not yet saved.</summary>
    internal static async Task<CustodyRecord> NewRecordAsync(
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        string assetId,
        string? assetTag,
        string? assetName,
        Custodian custodian,
        string? custodyType,
        string? purpose,
        DateTime? checkedOutAt,
        string? condition,
        DateTime? expectedReturnDate,
        string? remarks,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        var actor = Actor(currentUser);
        var number = await numbering.NextAsync("Movement & Custody", "Custody Record", new NumberingDefault(SequenceName, next => $"{NumberPrefix}{next:D6}"), user?.ClientId, cancellationToken);

        custodian.CustodianType = CustodianTypes.All.First(type =>
            string.Equals(type, custodian.CustodianType, StringComparison.OrdinalIgnoreCase));
        custodian.CustodianName = custodian.CustodianName.Trim();

        return new CustodyRecord
        {
            CustodyNumber = number,
            AssetId = assetId,
            AssetTag = Text.Clean(assetTag),
            AssetName = Text.Clean(assetName),
            Custodian = custodian,
            CustodyType = Text.Clean(custodyType),
            Purpose = Text.Clean(purpose),
            CheckedOutBy = actor,
            CheckedOutAt = checkedOutAt ?? DateTime.UtcNow,
            ConditionOut = Text.Clean(condition),
            ExpectedReturnDate = expectedReturnDate,
            Remarks = Text.Clean(remarks),
            Status = CustodyStatus.CheckedOut,
            ClientId = user?.ClientId,
            TenantId = user?.TenantId,
            CreatedBy = actor,
            CreatedAt = DateTime.UtcNow
        };
    }

    private static async Task<IReadOnlyCollection<CustodyRecord>> VisibleHistoryAsync(
        string assetId,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var history = await repository.GetHistoryForAssetAsync(assetId, cancellationToken);
        return history.Where(item => Visible(item, currentUser)).ToList();
    }

    /// <summary>Letters, digits and dashes only, for the download file name.</summary>
    private static string FileNamePart(string value) =>
        new(value.Select(character => char.IsLetterOrDigit(character) || character == '-' ? character : '-').ToArray());

    /// <summary>Loads a visible, still open (Checked Out) record, or the response to send instead.</summary>
    /// <param name="allowCheckOut">
    /// False (default) refuses a record opened by a check-out: its check-out transaction returns and extends it.
    /// </param>
    private static async Task<(CustodyRecord? Record, IResult? Problem)> LoadOpenAsync(
        string id,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        bool allowCheckOut = false)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, InvalidId("custody record"));
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(record, currentUser))
        {
            return (null, Results.NotFound());
        }

        if (record!.Status != CustodyStatus.CheckedOut)
        {
            return (null, Conflict("Status", $"This custody record is already {record.Status}"));
        }

        return !allowCheckOut && ManagedByCheckOut(record) is { } refusal ? (null, refusal) : (record, null);
    }

    /// <summary>The refusal for a record opened by a check-out, which only that check-out may change; else null.</summary>
    private static IResult? ManagedByCheckOut(CustodyRecord record) =>
        record.CheckOutId is null
            ? null
            : Conflict("CheckOutId",
                $"This custody comes from check-out {record.CheckOutNumber ?? record.CheckOutId}; use Check-In or Extend on the Check-Out / Check-In screen");

    private static async Task<IResult> SaveAsync(
        CustodyRecord record,
        ICustodyRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        string description,
        CancellationToken cancellationToken)
    {
        Stamp(record, currentUser);

        if (!await repository.UpdateAsync(record.Id, record, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, description, EventAction.Updated, cancellationToken);

        return Results.Ok(CustodyRecordResponse.FromEntity(record));
    }
}
