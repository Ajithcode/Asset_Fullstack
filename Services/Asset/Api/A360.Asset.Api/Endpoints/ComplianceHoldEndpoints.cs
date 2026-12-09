using A360.Asset.Domain.Entities;
using A360.Asset.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Asset.Api.Endpoints;

/// <param name="AssetId">Registration id or asset tag.</param>
/// <param name="BlockedOperations">CheckOut, Reservation, Movement; empty: all.</param>
public sealed record PlaceComplianceHoldRequest(
    string? AssetId, string? HoldType, string? Reason, string? Reference, List<string>? BlockedOperations, DateTime? From, DateTime? Until);

public sealed record ReleaseComplianceHoldRequest(string? Reason);

public sealed record ComplianceHoldResponse(
    string Id, string HoldNumber, string AssetRegistrationId, string? AssetTag, string? AssetName, string HoldType, string Reason,
    string? Reference, IReadOnlyList<string> BlockedOperations, DateTime From, DateTime? Until, bool Active, DateTime? CreatedAt,
    string? CreatedBy, DateTime? ReleasedAt, string? ReleasedBy, string? ReleaseReason)
{
    public static ComplianceHoldResponse FromEntity(AssetComplianceHold h) => new(
        h.Id, h.HoldNumber, h.AssetRegistrationId, h.AssetTag, h.AssetName, h.HoldType, h.Reason, h.Reference, h.BlockedOperations,
        h.From, h.Until, h.Active && (h.Until is null || h.Until > DateTime.UtcNow), h.CreatedAt, h.CreatedBy, h.ReleasedAt, h.ReleasedBy,
        h.ReleaseReason);
}

/// <summary>Compliance restrictions on assets (legal hold, regulatory, quarantine...). Movement &amp; Custody refuses blocked operations while one is active.</summary>
public static class ComplianceHoldEndpoints
{
    private const string EntityName = "AssetComplianceHold";
    private const int MaxText = 500;

    public static RouteGroupBuilder MapComplianceHoldEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/compliance-holds").WithTags("Compliance Holds");
        group.MapGet("", GetAllAsync).WithName("GetComplianceHolds");
        group.MapGet("/options", () => Results.Ok(new { Types = ComplianceHoldTypes.All, Operations = ComplianceHoldOperations.All }))
            .WithName("GetComplianceHoldOptions");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetComplianceHold");
        group.MapPost("", PlaceAsync).WithName("PlaceComplianceHold");
        group.MapPost("/{id}/release", ReleaseAsync).WithName("ReleaseComplianceHold");
        return group;
    }

    private static async Task<IResult> GetAllAsync(
        string? assetId, bool? active, IAssetComplianceHoldRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.SearchAsync(assetId, active, currentUser.GetCurrentUser()?.ClientId, cancellationToken))
            .Select(ComplianceHoldResponse.FromEntity));

    private static async Task<IResult> GetByIdAsync(string id, IAssetComplianceHoldRepository repository, CancellationToken cancellationToken) =>
        await LoadAsync(id, repository, cancellationToken) is { } hold ? Results.Ok(ComplianceHoldResponse.FromEntity(hold)) : Results.NotFound();

    private static async Task<IResult> PlaceAsync(
        PlaceComplianceHoldRequest request, IAssetComplianceHoldRepository repository, IMongoDatabase database, ISequenceGenerator sequences,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var type = ComplianceHoldTypes.All.FirstOrDefault(t => t.Equals(request.HoldType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null) errors["HoldType"] = [$"HoldType must be one of {string.Join(", ", ComplianceHoldTypes.All)}"];
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > MaxText) errors["Reason"] = [$"Give the reason (at most {MaxText} characters)"];
        var operations = new List<string>();
        foreach (var operation in request.BlockedOperations ?? [])
        {
            var known = ComplianceHoldOperations.All.FirstOrDefault(o => o.Equals(operation?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (known is null) errors["BlockedOperations"] = [$"Operations are {string.Join(", ", ComplianceHoldOperations.All)}"];
            else if (!operations.Contains(known)) operations.Add(known);
        }

        var from = Utc(request.From) ?? DateTime.UtcNow;
        if (Utc(request.Until) is { } until && until <= from) errors["Until"] = ["Until must be after From"];

        var asset = await FindAssetAsync(database, request.AssetId, cancellationToken);
        if (asset is null) errors["AssetId"] = ["Asset not found"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var hold = await repository.CreateAsync(new AssetComplianceHold
        {
            HoldNumber = $"HLD-{await sequences.GetNextValueAsync("asset_compliance_hold_number", cancellationToken):000000}",
            AssetRegistrationId = asset!.Value.Code,
            AssetTag = asset.Value.Tag,
            AssetName = asset.Value.Name,
            HoldType = type!,
            Reason = request.Reason!.Trim(),
            Reference = request.Reference?.Trim(),
            BlockedOperations = operations,
            From = from,
            Until = Utc(request.Until),
            Active = true,
            ClientId = asset.Value.ClientId ?? user?.ClientId,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = user?.UserName
        }, cancellationToken);

        await eventLogger.LogWithReasonAsync(EntityName, hold.Id, $"{hold.HoldNumber}: {hold.HoldType} on {hold.AssetRegistrationId}", EventAction.Created,
            hold.Reason, cancellationToken: cancellationToken);
        return Results.Created($"/api/compliance-holds/{hold.Id}", ComplianceHoldResponse.FromEntity(hold));
    }

    private static async Task<IResult> ReleaseAsync(
        string id, ReleaseComplianceHoldRequest? request, IAssetComplianceHoldRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request?.Reason) || request.Reason.Trim().Length > MaxText)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = [$"Give the reason (at most {MaxText} characters)"] });
        }

        var hold = await LoadAsync(id, repository, cancellationToken);
        if (hold is null)
        {
            return Results.NotFound();
        }

        if (!hold.Active)
        {
            return Results.Conflict(new { message = "The hold is already released." });
        }

        var user = currentUser.GetCurrentUser()?.UserName;
        hold.Active = false;
        hold.Status = "Released";
        hold.ReleasedAt = DateTime.UtcNow;
        hold.ReleasedBy = user;
        hold.ReleaseReason = request.Reason.Trim();
        hold.UpdatedAt = DateTime.UtcNow;
        hold.UpdatedBy = user;
        await repository.UpdateAsync(hold.Id, hold, cancellationToken);
        await eventLogger.LogWithReasonAsync(EntityName, hold.Id, $"{hold.HoldNumber}: Released", EventAction.Updated, hold.ReleaseReason,
            cancellationToken: cancellationToken);
        return Results.Ok(ComplianceHoldResponse.FromEntity(hold));
    }

    private static async Task<AssetComplianceHold?> LoadAsync(string id, IAssetComplianceHoldRepository repository, CancellationToken cancellationToken) =>
        MongoObjectId.IsValid(id) && await repository.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } hold ? hold : null;

    private static async Task<(string Code, string? Tag, string? Name, string? ClientId)?> FindAssetAsync(
        IMongoDatabase database, string? reference, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var value = reference.Trim();
        var filter = Builders<BsonDocument>.Filter;
        var document = await database.GetCollection<BsonDocument>("AssetRegistration")
            .Find(filter.Ne("is_deleted", true) & (filter.Eq("asset_registration_id", value) | filter.Eq("basic_information.asset_tag", value)),
                new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null || !document.TryGetValue("asset_registration_id", out var code) || !code.IsString)
        {
            return null;
        }

        var info = document.TryGetValue("basic_information", out var basic) && basic.IsBsonDocument ? basic.AsBsonDocument : new BsonDocument();
        string? Text(BsonDocument source, string name) => source.TryGetValue(name, out var v) && v.IsString ? v.AsString : null;
        return (code.AsString, Text(info, "asset_tag"), Text(info, "asset_name"), Text(document, "client_id"));
    }

    private static DateTime? Utc(DateTime? value) =>
        value is { } at ? DateTime.SpecifyKind(at, at.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : at.Kind).ToUniversalTime() : null;
}
