using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Validation;

public static class MovementCustodyValidationExtensions
{
    public static readonly string[] MovementPriorities = ["Low", "Normal", "High", "Urgent"];

    /// <summary>Everything the form marks with *: used to create a request directly and to submit a draft.</summary>
    public static Dictionary<string, string[]> Validate(this AssetMovementRequest request)
    {
        var errors = request.ValidateDraft();

        Require(errors, "MovementType", request.MovementType, "Movement Type is required");
        Require(errors, "Title", request.Title, "Request Title is required");
        Require(errors, "BusinessUnit", request.BusinessUnit?.Name, "Business Unit is required");
        Require(errors, "Reason", request.Reason, "Reason / Justification is required");

        if (request.Assets is null || request.Assets.Count == 0)
        {
            errors.TryAdd("Assets", ["Select at least one asset"]);
        }

        if (!HasPlace(request.FromLocation))
        {
            errors.TryAdd("FromLocation", ["From Location is required"]);
        }

        if (!HasPlace(request.ToLocation))
        {
            errors.TryAdd("ToLocation", ["To Location is required"]);
        }

        if (request.RequiredBy is null)
        {
            errors.TryAdd("RequiredBy", ["Required By is required"]);
        }

        return errors;
    }

    /// <summary>Checks only what is filled in, so a draft can be saved after any step.</summary>
    public static Dictionary<string, string[]> ValidateDraft(this AssetMovementRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (!string.IsNullOrWhiteSpace(request.Priority)
            && !MovementPriorities.Contains(request.Priority.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["Priority"] = [$"Priority must be one of: {string.Join(", ", MovementPriorities)}"];
        }

        if (request.Title?.Trim().Length > AssetMovementRequest.TitleMaxLength)
        {
            errors["Title"] = [$"Request Title cannot be longer than {AssetMovementRequest.TitleMaxLength} characters"];
        }

        if (request.Reason?.Trim().Length > AssetMovementRequest.ReasonMaxLength)
        {
            errors["Reason"] = [$"Reason / Justification cannot be longer than {AssetMovementRequest.ReasonMaxLength} characters"];
        }

        if (request.Assets?.Any(asset => string.IsNullOrWhiteSpace(asset?.AssetId)) == true)
        {
            errors["Assets"] = ["Every asset needs an AssetId"];
        }

        if (HasPlace(request.FromLocation) && HasPlace(request.ToLocation) && SamePlace(request.FromLocation!, request.ToLocation!))
        {
            errors["ToLocation"] = ["To Location must differ from From Location"];
        }

        if (request.RequiredBy is not null && request.RequiredBy.Value.Date < DateTime.UtcNow.Date)
        {
            errors["RequiredBy"] = ["Required By cannot be in the past"];
        }

        if (request.Approvers?.Any(approver => string.IsNullOrWhiteSpace(approver?.Role)) == true)
        {
            errors["Approvers"] = ["Every approval level needs a Role"];
        }

        return errors;
    }

    private static void Require(Dictionary<string, string[]> errors, string field, string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.TryAdd(field, [message]);
        }
    }

    public static Dictionary<string, string[]> Validate(this CheckOutCustodyRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.AssetId))
        {
            errors["AssetId"] = ["AssetId is required"];
        }

        ValidateCustodian(request.Custodian, errors);
        ValidateReturnDate(request.ExpectedReturnDate, request.CheckedOutAt, errors);

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this HandoverCustodyRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        ValidateCustodian(request.Custodian, errors);
        ValidateReturnDate(request.ExpectedReturnDate, request.HandedOverAt, errors);

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateCustodyRequest request, CustodyRecord record)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateReturnDate(request.ExpectedReturnDate, record.CheckedOutAt, errors);
        return errors;
    }

    public const int CustodyReasonMaxLength = 500;

    /// <summary>The new date must be in the future and later than the current expected return date.</summary>
    public static Dictionary<string, string[]> Validate(this ExtendCustodyRequest request, CustodyRecord record, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.NewExpectedReturnDate is not { } newDate)
        {
            errors["NewExpectedReturnDate"] = ["NewExpectedReturnDate is required"];
        }
        else if (newDate <= now)
        {
            errors["NewExpectedReturnDate"] = ["NewExpectedReturnDate must be in the future"];
        }
        else if (record.ExpectedReturnDate is { } current && newDate <= current)
        {
            errors["NewExpectedReturnDate"] = ["NewExpectedReturnDate must be later than the current expected return date"];
        }

        ValidateReason(request.Reason, errors);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this ReleaseCustodyRequest request, CustodyRecord record)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.ReleasedAt is { } releasedAt && releasedAt < record.CheckedOutAt)
        {
            errors["ReleasedAt"] = ["ReleasedAt cannot be before the check-out date"];
        }

        ValidateReason(request.Reason, errors);
        return errors;
    }

    public const int CheckOutPurposeMaxLength = 250;
    public const int CheckOutRemarksMaxLength = 500;
    public const int MaxCheckOutAssets = 50;

    // Clock difference allowed between the browser and the server for "now" dates.
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    public static Dictionary<string, string[]> Validate(this CheckOutAssetsRequest request, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();
        var assetIds = request.AssetIds?.Where(id => !string.IsNullOrWhiteSpace(id)).ToList() ?? [];

        if (assetIds.Count == 0)
        {
            errors["AssetIds"] = ["Select at least one asset"];
        }
        else if (assetIds.Count > MaxCheckOutAssets)
        {
            errors["AssetIds"] = [$"At most {MaxCheckOutAssets} assets can be checked out at once"];
        }

        ValidateCustodian(request.CheckedOutTo, errors, "CheckedOutTo");

        var checkedOutAt = request.CheckedOutAt ?? now;
        if (checkedOutAt > now.Add(ClockSkew))
        {
            errors["CheckedOutAt"] = ["CheckedOutAt cannot be in the future"];
        }

        if (request.ExpectedReturnAt is not { } expected)
        {
            errors["ExpectedReturnAt"] = ["ExpectedReturnAt is required"];
        }
        else if (expected <= checkedOutAt)
        {
            errors["ExpectedReturnAt"] = ["ExpectedReturnAt must be after the check-out time"];
        }

        ValidatePurpose(request.Purpose, errors);
        ValidateCheckOutLocation(request.Location, "Location", errors);
        ValidateMaxLength(request.Remarks, CheckOutRemarksMaxLength, "Remarks", errors);

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateCheckOutRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        ValidatePurpose(request.Purpose, errors);
        ValidateCheckOutLocation(request.Location, "Location", errors);
        ValidateMaxLength(request.Remarks, CheckOutRemarksMaxLength, "Remarks", errors);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this ExtendCheckOutRequest request, AssetCheckOut transaction, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.NewExpectedReturnAt is not { } newDate)
        {
            errors["NewExpectedReturnAt"] = ["NewExpectedReturnAt is required"];
        }
        else if (newDate <= now)
        {
            errors["NewExpectedReturnAt"] = ["NewExpectedReturnAt must be in the future"];
        }
        else if (newDate <= transaction.ExpectedReturnAt)
        {
            errors["NewExpectedReturnAt"] = ["NewExpectedReturnAt must be later than the current expected return"];
        }

        ValidateReason(request.Reason, errors);
        return errors;
    }

    /// <param name="checkedOutAt">The transaction's check-out time; null when validating before the transactions are loaded.</param>
    public static Dictionary<string, string[]> ValidateCheckIn(
        DateTime? checkedInAt, string? returnedBy, CheckOutLocation? returnLocation, string? remarks, DateTime? checkedOutAt, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();
        var at = checkedInAt ?? now;

        if (at > now.Add(ClockSkew))
        {
            errors["CheckedInAt"] = ["CheckedInAt cannot be in the future"];
        }
        else if (checkedOutAt is { } outAt && at < outAt)
        {
            errors["CheckedInAt"] = ["CheckedInAt cannot be before the check-out time"];
        }

        ValidateMaxLength(returnedBy, 200, "ReturnedBy", errors);
        ValidateCheckOutLocation(returnLocation, "ReturnLocation", errors);
        ValidateMaxLength(remarks, CheckOutRemarksMaxLength, "Remarks", errors);
        return errors;
    }

    /// <summary>Meters read at check-in: a name and a value of zero or more each, at most 20, no meter twice for an asset.</summary>
    public static void ValidateMeterReadings(List<MeterReadingInput>? readings, int assetCount, Dictionary<string, string[]> errors)
    {
        if (readings is not { Count: > 0 })
        {
            return;
        }

        var problems = new List<string>();
        if (readings.Count > 20)
        {
            problems.Add("At most 20 meter readings");
        }

        if (readings.Any(reading => string.IsNullOrWhiteSpace(reading.Meter) || reading.Meter.Trim().Length > 100))
        {
            problems.Add("Each meter reading needs a meter name (at most 100 characters)");
        }

        if (readings.Any(reading => reading.Value is null || reading.Value < 0 || !double.IsFinite(reading.Value.Value)))
        {
            problems.Add("Each meter reading needs a value of zero or more");
        }

        if (assetCount > 1 && readings.Any(reading => string.IsNullOrWhiteSpace(reading.AssetId)))
        {
            problems.Add("Say which asset each meter reading is for");
        }

        if (readings.GroupBy(reading => (reading.AssetId?.Trim().ToLowerInvariant(), reading.Meter?.Trim().ToLowerInvariant())).Any(group => group.Count() > 1))
        {
            problems.Add("A meter is read once per asset");
        }

        if (problems.Count > 0)
        {
            errors["MeterReadings"] = [.. problems];
        }
    }

    private static void ValidatePurpose(string? purpose, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(purpose))
        {
            errors["Purpose"] = ["Purpose is required"];
        }
        else
        {
            ValidateMaxLength(purpose, CheckOutPurposeMaxLength, "Purpose", errors);
        }
    }

    private static void ValidateCheckOutLocation(CheckOutLocation? location, string field, Dictionary<string, string[]> errors)
    {
        if (location is not null && string.IsNullOrWhiteSpace(location.Name) && string.IsNullOrWhiteSpace(location.Id))
        {
            errors[$"{field}.Name"] = ["Give the location's name or id, or leave the location out"];
        }
    }

    private static void ValidateMaxLength(string? value, int max, string field, Dictionary<string, string[]> errors)
    {
        if (value?.Trim().Length > max)
        {
            errors[field] = [$"{field} cannot be longer than {max} characters"];
        }
    }

    private static void ValidateReason(string? reason, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            errors["Reason"] = ["Reason is required"];
        }
        else if (reason.Trim().Length > CustodyReasonMaxLength)
        {
            errors["Reason"] = [$"Reason cannot be longer than {CustodyReasonMaxLength} characters"];
        }
    }

    public const int OwnershipRemarksMaxLength = 500;

    public static Dictionary<string, string[]> Validate(this CreateOwnershipAssignmentRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.Assets is null || request.Assets.Count == 0)
        {
            errors["Assets"] = ["Select at least one asset"];
        }
        else if (request.Assets.Any(asset => string.IsNullOrWhiteSpace(asset?.AssetId)))
        {
            errors["Assets"] = ["Every asset needs an AssetId"];
        }

        if (string.IsNullOrWhiteSpace(request.AssignmentType))
        {
            errors["AssignmentType"] = ["AssignmentType is required"];
        }
        else if (OwnershipAssignmentTypes.Normalize(request.AssignmentType) is null)
        {
            errors["AssignmentType"] = [$"AssignmentType must be one of: {string.Join(", ", OwnershipAssignmentTypes.All)}"];
        }

        if (request.AssignedTo is null || string.IsNullOrWhiteSpace(request.AssignedTo.Name))
        {
            errors["AssignedTo.Name"] = ["Assign To is required"];
        }

        if (request.EffectiveFrom is null)
        {
            errors["EffectiveFrom"] = ["EffectiveFrom is required"];
        }

        ValidateOwnershipPeriod(request.EffectiveFrom, request.EffectiveTo, request.Remarks, errors);

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateOwnershipAssignmentRequest request, OwnershipAssignment assignment)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateOwnershipPeriod(request.EffectiveFrom ?? assignment.EffectiveFrom, request.EffectiveTo, request.Remarks, errors);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this ReassignOwnershipRequest request, OwnershipAssignment current)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.AssignmentType is not null && OwnershipAssignmentTypes.Normalize(request.AssignmentType) is null)
        {
            errors["AssignmentType"] = [$"AssignmentType must be one of: {string.Join(", ", OwnershipAssignmentTypes.All)}"];
        }

        if (request.AssignedTo is null || string.IsNullOrWhiteSpace(request.AssignedTo.Name))
        {
            errors["AssignedTo.Name"] = ["Assign To is required"];
        }
        else if (SameAssignee(request.AssignedTo, current.AssignedTo))
        {
            errors["AssignedTo"] = [$"The asset is already assigned to {current.AssignedTo.Name}"];
        }

        var effectiveFrom = (request.EffectiveFrom ?? DateTime.UtcNow).Date;
        if (effectiveFrom < current.EffectiveFrom.Date)
        {
            errors["EffectiveFrom"] = ["EffectiveFrom cannot be before the current assignment started"];
        }

        ValidateOwnershipPeriod(effectiveFrom, request.EffectiveTo, request.Remarks, errors);

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this CreateOwnershipChangeRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.Assets is null || request.Assets.Count == 0)
        {
            errors["Assets"] = ["Select at least one asset"];
        }
        else if (request.Assets.Any(asset => string.IsNullOrWhiteSpace(asset?.AssetId)))
        {
            errors["Assets"] = ["Every asset needs an AssetId"];
        }

        if (string.IsNullOrWhiteSpace(request.ToOwner) && string.IsNullOrWhiteSpace(request.ToOwnershipType))
        {
            errors["ToOwner"] = ["Give a new owner, a new ownership type, or both"];
        }

        if (!string.IsNullOrWhiteSpace(request.ToOwnershipType) && OwnershipTypes.Normalize(request.ToOwnershipType) is null)
        {
            errors["ToOwnershipType"] = [$"ToOwnershipType must be one of: {string.Join(", ", OwnershipTypes.All)}"];
        }

        if (request.Reason?.Trim().Length > OwnershipRemarksMaxLength)
        {
            errors["Reason"] = [$"Reason cannot be longer than {OwnershipRemarksMaxLength} characters"];
        }

        return errors;
    }

    public static Dictionary<string, string[]> ValidateDecisionRemarks(string? remarks, bool required)
    {
        var errors = new Dictionary<string, string[]>();

        if (required && string.IsNullOrWhiteSpace(remarks))
        {
            errors["Remarks"] = ["Remarks are required"];
        }
        else if (remarks?.Trim().Length > OwnershipRemarksMaxLength)
        {
            errors["Remarks"] = [$"Remarks cannot be longer than {OwnershipRemarksMaxLength} characters"];
        }

        return errors;
    }

    private static bool SameAssignee(OwnershipAssignee next, OwnershipAssignee current) =>
        !string.IsNullOrWhiteSpace(next.Id) && !string.IsNullOrWhiteSpace(current.Id)
            ? string.Equals(next.Id.Trim(), current.Id, StringComparison.Ordinal)
            : string.Equals(next.Name.Trim(), current.Name, StringComparison.OrdinalIgnoreCase);

    private static void ValidateOwnershipPeriod(
        DateTime? effectiveFrom,
        DateTime? effectiveTo,
        string? remarks,
        Dictionary<string, string[]> errors)
    {
        if (effectiveFrom is not null && effectiveTo is not null && effectiveTo.Value.Date < effectiveFrom.Value.Date)
        {
            errors["EffectiveTo"] = ["EffectiveTo cannot be before EffectiveFrom"];
        }

        if (remarks?.Trim().Length > OwnershipRemarksMaxLength)
        {
            errors["Remarks"] = [$"Remarks cannot be longer than {OwnershipRemarksMaxLength} characters"];
        }
    }

    private static void ValidateCustodian(Custodian? custodian, Dictionary<string, string[]> errors, string field = "Custodian")
    {
        if (custodian is null || string.IsNullOrWhiteSpace(custodian.CustodianName))
        {
            errors[$"{field}.CustodianName"] = ["CustodianName is required"];
        }

        if (custodian is null || !CustodianTypes.All.Contains(custodian.CustodianType, StringComparer.OrdinalIgnoreCase))
        {
            errors[$"{field}.CustodianType"] = [$"CustodianType must be one of: {string.Join(", ", CustodianTypes.All)}"];
        }
    }

    private static void ValidateReturnDate(DateTime? expectedReturn, DateTime? from, Dictionary<string, string[]> errors)
    {
        if (expectedReturn is not null && expectedReturn < (from ?? DateTime.UtcNow).Date)
        {
            errors["ExpectedReturnDate"] = ["ExpectedReturnDate cannot be before the check-out date"];
        }
    }

    private static bool HasPlace(MovementLocation? location) =>
        location is not null
        && (!string.IsNullOrWhiteSpace(location.SiteId)
            || !string.IsNullOrWhiteSpace(location.SiteName)
            || !string.IsNullOrWhiteSpace(location.Address));

    private static bool SamePlace(MovementLocation a, MovementLocation b) =>
        string.Equals(Key(a), Key(b), StringComparison.OrdinalIgnoreCase);

    private static string Key(MovementLocation location) => string.Join("|",
        location.SiteId ?? location.SiteName,
        location.BuildingId ?? location.BuildingName,
        location.FloorId ?? location.FloorName,
        location.ZoneId ?? location.ZoneName,
        location.RoomId ?? location.RoomName,
        location.Address);
}
