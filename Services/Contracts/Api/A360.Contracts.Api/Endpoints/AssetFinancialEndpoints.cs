using A360.Contracts.Api.Erp;
using A360.Contracts.Domain.Entities;
using A360.Contracts.Repository.Repositories;
using A360.Domain.Entities;
using A360.Domain.Erp;
using A360.Repository.Activity;
using A360.Repository.Transactions;
using A360.Security;
using MongoDB.Driver;

namespace A360.Contracts.Api.Endpoints;

/// <param name="LegalOwner">Null keeps it; "" clears it.</param>
/// <param name="CostCenterCode">Null keeps it; "" clears it.</param>
public sealed record UpdateAssetFinancialsRequest(string? LegalOwner, string? CostCenterCode, DateTime? EffectiveDate, string? Reason);

public sealed record AssetFinancialResponse(string AssetId, string? LegalOwner, string? CostCenterCode, string? CostCenterName, IReadOnlyList<FinancialChange> History);

/// <summary>Legal owner and cost center per asset. Each change is kept in the history and sent to the ERP.</summary>
public static class AssetFinancialEndpoints
{
    public static RouteGroupBuilder MapAssetFinancialEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-financials").WithTags("AssetFinancials");
        group.MapGet("", GetByCostCenterAsync).WithName("GetAssetFinancialsByCostCenter");
        group.MapGet("/{assetId}", GetAsync).WithName("GetAssetFinancials");
        group.MapPut("/{assetId}", UpdateAsync).WithName("UpdateAssetFinancials");
        return group;
    }

    private static async Task<IResult> GetByCostCenterAsync(string? costCenter, IAssetFinancialProfileRepository repository, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(costCenter)
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["CostCenter"] = ["Give the cost center"] })
            : Results.Ok((await repository.GetByCostCenterAsync(costCenter, cancellationToken))
                .Select(profile => new AssetFinancialResponse(profile.AssetId, profile.LegalOwner, profile.CostCenterCode, null, profile.History)));

    private static async Task<IResult> GetAsync(
        string assetId, IAssetFinancialProfileRepository repository, ICostCenterRepository costCenters, AssetLookup assets,
        ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var asset = (await assets.ResolveAsync([assetId], cancellationToken)).GetValueOrDefault(assetId.Trim());
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var profile = await repository.GetByAssetAsync(asset, cancellationToken);
        var costCenter = profile?.CostCenterCode is { } code ? await costCenters.GetByCodeAsync(code, currentUser.GetCurrentUser()?.ClientId, cancellationToken) : null;
        return Results.Ok(new AssetFinancialResponse(asset, profile?.LegalOwner, profile?.CostCenterCode, costCenter?.Name, profile?.History ?? []));
    }

    private static async Task<IResult> UpdateAsync(
        string assetId, UpdateAssetFinancialsRequest request, IAssetFinancialProfileRepository repository, ICostCenterRepository costCenters,
        AssetLookup assets, ErpGateway erp, IMongoClient client, ICurrentUserAccessor currentUser, IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var asset = (await assets.ResolveAsync([assetId], cancellationToken)).GetValueOrDefault(assetId.Trim());
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var user = currentUser.GetCurrentUser();
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500) errors["Reason"] = ["Give the reason (at most 500 characters)"];
        if (request.LegalOwner is null && request.CostCenterCode is null) errors["CostCenterCode"] = ["Change the legal owner or the cost center"];
        if (!string.IsNullOrWhiteSpace(request.CostCenterCode)
            && await costCenters.GetByCodeAsync(request.CostCenterCode, user?.ClientId, cancellationToken) is not { IsActive: true })
        {
            errors["CostCenterCode"] = [$"Cost center {request.CostCenterCode.Trim()} does not exist or is inactive"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var now = DateTime.UtcNow;
        var effective = AssetContractEndpoints.Utc(request.EffectiveDate) ?? now;
        var reason = request.Reason!.Trim();
        AssetFinancialProfile? saved = null;

        await MongoTransactions.RunAsync(client, async token =>
        {
            var profile = await repository.GetByAssetAsync(asset, token)
                          ?? new AssetFinancialProfile { AssetId = asset, ClientId = user?.ClientId, CreatedAt = now, CreatedBy = user?.UserName, Status = "Active" };
            var changes = new List<(string Field, string? From, string? To, string EventType)>();
            if (request.LegalOwner is not null && Clean(request.LegalOwner) != profile.LegalOwner)
            {
                changes.Add(("legal_owner", profile.LegalOwner, Clean(request.LegalOwner), ErpEventTypes.LegalOwnerChanged));
                profile.LegalOwner = Clean(request.LegalOwner);
            }

            if (request.CostCenterCode is not null && Clean(request.CostCenterCode) != profile.CostCenterCode)
            {
                changes.Add(("cost_center_code", profile.CostCenterCode, Clean(request.CostCenterCode), ErpEventTypes.CostCenterChanged));
                profile.CostCenterCode = Clean(request.CostCenterCode);
            }

            foreach (var change in changes)
            {
                profile.History.Add(new FinancialChange
                {
                    At = now, By = user?.UserName, Field = change.Field, From = change.From, To = change.To, EffectiveDate = effective, Reason = reason
                });
            }

            profile.UpdatedAt = now;
            profile.UpdatedBy = user?.UserName;
            await repository.SaveAsync(profile, token);

            foreach (var change in changes)
            {
                await erp.QueueAsync(new ErpEvent(
                    $"contracts:financials:{asset}:{change.Field}:{profile.History.Count}",
                    change.EventType, now, AssetContractEndpoints.Module, asset, profile.ClientId,
                    new Dictionary<string, string?>
                    {
                        ["from"] = change.From, ["to"] = change.To, ["effective_date"] = effective.ToString("O"),
                        ["reason"] = reason, ["changed_by"] = user?.UserName
                    }), token);
            }

            saved = profile;
        }, cancellationToken);

        await eventLogger.LogWithReasonAsync("AssetFinancialProfile", saved!.Id, $"{asset}: financials changed", EventAction.Updated, reason,
            cancellationToken: cancellationToken);
        return Results.Ok(new AssetFinancialResponse(asset, saved.LegalOwner, saved.CostCenterCode, null, saved.History));
    }

    private static string? Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
