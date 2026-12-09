using A360.Domain.Entities;
using A360.Maintenance.Domain.Entities;
using A360.Maintenance.Repository.Repositories;
using A360.Repository.Activity;
using A360.Security;

namespace A360.Maintenance.Api.Endpoints;

public sealed record CreateMeterReadingRequest(
    string? AssetId,
    string? AssetName,
    string? Meter,
    double? Value,
    string? Unit,
    DateTime? ReadAt,
    string? RecordedBy,
    string? Source,
    string? SourceReference,
    string? Remarks,
    string? ClientId);

public sealed record MeterReadingResponse(
    string Id, string AssetId, string? AssetName, string Meter, double Value, string? Unit, DateTime ReadAt,
    string? RecordedBy, string Source, string? SourceReference, string? Remarks)
{
    public static MeterReadingResponse FromEntity(MeterReading x) =>
        new(x.Id, x.AssetId, x.AssetName, x.Meter, x.Value, x.Unit, x.ReadAt, x.RecordedBy, x.Source, x.SourceReference, x.Remarks);
}

/// <summary>Meter readings (running hours, odometer, cycles): recorded by hand or sent by other modules.</summary>
public static class MeterReadingEndpoints
{
    public static RouteGroupBuilder MapMeterReadingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/meter-readings").WithTags("MeterReadings");
        group.MapGet("", GetAsync).WithName("GetMeterReadings");
        group.MapGet("/latest", GetLatestAsync).WithName("GetLatestMeterReadings");
        group.MapPost("", CreateAsync).WithName("CreateMeterReading");
        return group;
    }

    private static async Task<IResult> GetAsync(string? assetId, string? meter, IMeterReadingRepository repository, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(assetId)
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetId"] = ["AssetId is required"] })
            : Results.Ok((await repository.GetForAssetAsync(assetId.Trim(), meter, cancellationToken)).Select(MeterReadingResponse.FromEntity));

    private static async Task<IResult> GetLatestAsync(string? assetIds, IMeterReadingRepository repository, CancellationToken cancellationToken)
    {
        var ids = MaintenanceStatusEndpoints.SplitIds(assetIds);
        return ids.Count == 0
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = ["Give at least one asset id"] })
            : Results.Ok((await repository.GetLatestAsync(ids, cancellationToken)).Select(MeterReadingResponse.FromEntity));
    }

    private static async Task<IResult> CreateAsync(
        CreateMeterReadingRequest request, IMeterReadingRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.AssetId)) errors["AssetId"] = ["AssetId is required"];
        if (string.IsNullOrWhiteSpace(request.Meter)) errors["Meter"] = ["Meter is required"];
        if (request.Value is null or < 0 || double.IsNaN(request.Value ?? 0)) errors["Value"] = ["Value must be zero or more"];
        if (request.ReadAt > DateTime.UtcNow.AddMinutes(5)) errors["ReadAt"] = ["ReadAt cannot be in the future"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var now = DateTime.UtcNow;
        var readAt = request.ReadAt is { } at ? DateTime.SpecifyKind(at, at.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : at.Kind).ToUniversalTime() : now;
        var (reading, created) = await repository.AddAsync(new MeterReading
        {
            AssetId = request.AssetId!.Trim(),
            AssetName = request.AssetName?.Trim(),
            Meter = request.Meter!.Trim(),
            Value = request.Value!.Value,
            Unit = request.Unit?.Trim(),
            ReadAt = readAt,
            RecordedBy = request.RecordedBy?.Trim() ?? user?.UserName,
            Source = string.IsNullOrWhiteSpace(request.Source) ? "Manual" : request.Source.Trim(),
            SourceReference = string.IsNullOrWhiteSpace(request.SourceReference) ? null : request.SourceReference.Trim(),
            Remarks = request.Remarks?.Trim(),
            ClientId = user?.ClientId is { Length: > 0 } clientId ? clientId : request.ClientId,
            CreatedAt = now,
            CreatedBy = user?.UserName,
            Status = "Recorded"
        }, cancellationToken);

        if (!created)
        {
            return Results.Ok(MeterReadingResponse.FromEntity(reading)); // the same reading sent again
        }

        await eventLogger.LogAsync("MeterReading", reading.Id, $"{reading.AssetId} {reading.Meter}: {reading.Value} {reading.Unit}".Trim(),
            EventAction.Created, cancellationToken);
        return Results.Created($"/api/meter-readings/{reading.Id}", MeterReadingResponse.FromEntity(reading));
    }
}
