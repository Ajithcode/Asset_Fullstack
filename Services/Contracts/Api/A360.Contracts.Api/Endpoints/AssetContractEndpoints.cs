using A360.Contracts.Api.Erp;
using A360.Contracts.Domain.Entities;
using A360.Contracts.Repository.Repositories;
using A360.Domain.Entities;
using A360.Domain.Erp;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Transactions;
using A360.Security;
using MongoDB.Driver;

namespace A360.Contracts.Api.Endpoints;

public sealed record SaveAssetContractRequest(
    string? ContractType, string? Direction, string? Title, string? Counterparty, string? CounterpartyReference,
    List<string>? AssetIds, string? LegalOwner, DateTime? StartDate, DateTime? EndDate, DateTime? ReturnDueDate,
    string? ReturnLocation, List<string>? AllowedSiteIds, string? CostCenterCode, decimal? Value, string? Currency,
    string? BillingFrequency, int? NoticeDays, string? Terms, string? ErpReference, bool? Activate, string? ClientId);

public sealed record TerminateContractRequest(DateTime? TerminatedAt, string? Reason);

public sealed record AssetContractResponse(
    string Id, string ContractNumber, string ContractType, string Direction, string Title, string Counterparty,
    string? CounterpartyReference, IReadOnlyList<string> AssetIds, string? LegalOwner, DateTime StartDate, DateTime? EndDate,
    DateTime? ReturnDueDate, string? ReturnLocation, IReadOnlyList<string> AllowedSiteIds, string? CostCenterCode, decimal? Value,
    string? Currency, string? BillingFrequency, int? NoticeDays, string? Terms, string? ErpReference, string Status,
    DateTime? TerminatedAt, string? TerminatedBy, string? TerminationReason, DateTime? CreatedAt, string? CreatedBy)
{
    public static AssetContractResponse FromEntity(AssetContract c, DateTime now) => new(
        c.Id, c.ContractNumber, c.ContractType, c.Direction, c.Title, c.Counterparty, c.CounterpartyReference, c.AssetIds, c.LegalOwner,
        c.StartDate, c.EndDate, c.ReturnDueDate, c.ReturnLocation, c.AllowedSiteIds, c.CostCenterCode, c.Value, c.Currency,
        c.BillingFrequency, c.NoticeDays, c.Terms, c.ErpReference, c.EffectiveStatus(now), c.TerminatedAt, c.TerminatedBy,
        c.TerminationReason, c.CreatedAt, c.CreatedBy);
}

/// <summary>
/// Lease, rental, loan, warranty, AMC and insurance contracts of assets. Movement &amp; Custody reads active contracts:
/// inbound leases / rentals / loans must be back by their return date, and assets stay within the allowed sites.
/// Activating and terminating a contract is reported to the ERP.
/// </summary>
public static class AssetContractEndpoints
{
    public const string Module = "Contracts & ERP";
    private const string EntityName = "AssetContract";

    public static RouteGroupBuilder MapAssetContractEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-contracts").WithTags("AssetContracts");
        group.MapGet("", GetAllAsync).WithName("GetAssetContracts");
        group.MapGet("/options", () => Results.Ok(new
        {
            Types = ContractTypes.All,
            Directions = new[] { ContractDirections.In, ContractDirections.Out },
            Statuses = new[] { ContractStatuses.Draft, ContractStatuses.Active, ContractStatuses.Expired, ContractStatuses.Terminated }
        })).WithName("GetAssetContractOptions");
        group.MapGet("/expiring", GetExpiringAsync).WithName("GetExpiringAssetContracts");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetAssetContractById");
        group.MapPost("", CreateAsync).WithName("CreateAssetContract");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateAssetContract");
        group.MapPost("/{id}/activate", ActivateAsync).WithName("ActivateAssetContract");
        group.MapPost("/{id}/terminate", TerminateAsync).WithName("TerminateAssetContract");
        return group;
    }

    private static async Task<IResult> GetAllAsync(
        string? assetId, string? contractType, string? status, string? counterparty, IAssetContractRepository repository,
        AssetLookup assets, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var asset = assetId is null ? null : (await assets.ResolveAsync([assetId], cancellationToken)).GetValueOrDefault(assetId.Trim()) ?? assetId;
        var stored = status is ContractStatuses.Expired or ContractStatuses.Active ? ContractStatuses.Active : status;
        var contracts = await repository.SearchAsync(new AssetContractFilter(asset, contractType, stored, counterparty, currentUser.GetCurrentUser()?.ClientId), cancellationToken);
        return Results.Ok(contracts.Select(contract => AssetContractResponse.FromEntity(contract, now))
            .Where(contract => status is null || string.Equals(contract.Status, status, StringComparison.OrdinalIgnoreCase)));
    }

    private static async Task<IResult> GetExpiringAsync(int? days, IAssetContractRepository repository, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Results.Ok((await repository.GetEndingAsync(now, now.AddDays(Math.Clamp(days ?? 30, 1, 365)), cancellationToken))
            .Select(contract => AssetContractResponse.FromEntity(contract, now)));
    }

    private static async Task<IResult> GetByIdAsync(string id, IAssetContractRepository repository, CancellationToken cancellationToken) =>
        await LoadAsync(id, repository, cancellationToken) is { } contract
            ? Results.Ok(AssetContractResponse.FromEntity(contract, DateTime.UtcNow))
            : Results.NotFound();

    private static async Task<Dictionary<string, string[]>> ValidateAsync(
        SaveAssetContractRequest request, Dictionary<string, string> resolved, ICostCenterRepository costCenters, string? clientId,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ContractTypes.All.Contains(request.ContractType?.Trim(), StringComparer.OrdinalIgnoreCase))
            errors["ContractType"] = [$"ContractType must be one of {string.Join(", ", ContractTypes.All)}"];
        if (request.Direction is not null && request.Direction.Trim() is not (ContractDirections.In or ContractDirections.Out))
            errors["Direction"] = ["Direction must be In or Out"];
        if (string.IsNullOrWhiteSpace(request.Title)) errors["Title"] = ["Title is required"];
        if (string.IsNullOrWhiteSpace(request.Counterparty)) errors["Counterparty"] = ["Counterparty is required"];
        if (request.StartDate is null) errors["StartDate"] = ["StartDate is required"];
        if (request.EndDate < request.StartDate) errors["EndDate"] = ["EndDate cannot be before StartDate"];
        if (request.ReturnDueDate < request.StartDate) errors["ReturnDueDate"] = ["ReturnDueDate cannot be before StartDate"];
        if (request.Value < 0) errors["Value"] = ["Value cannot be negative"];

        var requested = request.AssetIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList() ?? [];
        if (requested.Count == 0) errors["AssetIds"] = ["Select at least one asset"];
        else if (requested.Where(id => !resolved.ContainsKey(id)).ToList() is { Count: > 0 } unknown)
            errors["AssetIds"] = [$"Not found: {string.Join(", ", unknown)}"];

        if (!string.IsNullOrWhiteSpace(request.CostCenterCode)
            && await costCenters.GetByCodeAsync(request.CostCenterCode, clientId, cancellationToken) is not { IsActive: true })
        {
            errors["CostCenterCode"] = [$"Cost center {request.CostCenterCode.Trim()} does not exist or is inactive"];
        }

        return errors;
    }

    private static void Apply(AssetContract contract, SaveAssetContractRequest request, Dictionary<string, string> resolved)
    {
        contract.ContractType = ContractTypes.All.First(type => type.Equals(request.ContractType!.Trim(), StringComparison.OrdinalIgnoreCase));
        contract.Direction = request.Direction?.Trim() ?? contract.Direction;
        contract.Title = request.Title!.Trim();
        contract.Counterparty = request.Counterparty!.Trim();
        contract.CounterpartyReference = request.CounterpartyReference?.Trim();
        contract.AssetIds = request.AssetIds!.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => resolved[id.Trim()]).Distinct().ToList();
        contract.LegalOwner = request.LegalOwner?.Trim();
        contract.StartDate = Utc(request.StartDate)!.Value;
        contract.EndDate = Utc(request.EndDate);
        contract.ReturnDueDate = Utc(request.ReturnDueDate);
        contract.ReturnLocation = request.ReturnLocation?.Trim();
        contract.AllowedSiteIds = request.AllowedSiteIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList() ?? [];
        contract.CostCenterCode = string.IsNullOrWhiteSpace(request.CostCenterCode) ? null : request.CostCenterCode.Trim();
        contract.Value = request.Value;
        contract.Currency = request.Currency?.Trim();
        contract.BillingFrequency = request.BillingFrequency?.Trim();
        contract.NoticeDays = request.NoticeDays;
        contract.Terms = request.Terms?.Trim();
        contract.ErpReference = request.ErpReference?.Trim();
    }

    private static async Task<IResult> CreateAsync(
        SaveAssetContractRequest request, IAssetContractRepository repository, ICostCenterRepository costCenters, AssetLookup assets,
        INumberingService numbering, ErpGateway erp, IMongoClient client, ICurrentUserAccessor currentUser, IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId is { Length: > 0 } own ? own : request.ClientId;
        var resolved = await assets.ResolveAsync(request.AssetIds ?? [], cancellationToken);
        var errors = await ValidateAsync(request, resolved, costCenters, clientId, cancellationToken);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var contract = new AssetContract
        {
            ContractNumber = await numbering.NextAsync(Module, "Asset Contract", new NumberingDefault("contracts_asset_contract_number", n => $"CTR-{n:000000}"),
                clientId, cancellationToken),
            Status = request.Activate == true ? ContractStatuses.Active : ContractStatuses.Draft,
            ClientId = clientId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = user?.UserName
        };
        Apply(contract, request, resolved);

        await MongoTransactions.RunAsync(client, async token =>
        {
            contract = await repository.CreateAsync(contract, token);
            if (contract.Status == ContractStatuses.Active)
            {
                await erp.QueueAsync(ContractEvent(contract, "activated", user?.UserName), token);
            }
        }, cancellationToken);

        await eventLogger.LogAsync(EntityName, contract.Id, contract.ContractNumber, EventAction.Created, cancellationToken);
        return Results.Created($"/api/asset-contracts/{contract.Id}", AssetContractResponse.FromEntity(contract, DateTime.UtcNow));
    }

    private static async Task<IResult> UpdateAsync(
        string id, SaveAssetContractRequest request, IAssetContractRepository repository, ICostCenterRepository costCenters, AssetLookup assets,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var contract = await LoadAsync(id, repository, cancellationToken);
        if (contract is null)
        {
            return Results.NotFound();
        }

        if (contract.Status == ContractStatuses.Terminated)
        {
            return Results.Conflict(new { message = "A terminated contract cannot be changed." });
        }

        var resolved = await assets.ResolveAsync(request.AssetIds ?? [], cancellationToken);
        var errors = await ValidateAsync(request, resolved, costCenters, contract.ClientId, cancellationToken);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        Apply(contract, request, resolved);
        contract.UpdatedAt = DateTime.UtcNow;
        contract.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        await repository.UpdateAsync(contract.Id, contract, cancellationToken);
        await eventLogger.LogAsync(EntityName, contract.Id, contract.ContractNumber, EventAction.Updated, cancellationToken);
        return Results.Ok(AssetContractResponse.FromEntity(contract, DateTime.UtcNow));
    }

    private static async Task<IResult> ActivateAsync(
        string id, IAssetContractRepository repository, ErpGateway erp, IMongoClient client, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var contract = await LoadAsync(id, repository, cancellationToken);
        if (contract is null)
        {
            return Results.NotFound();
        }

        if (contract.Status != ContractStatuses.Draft)
        {
            return Results.Conflict(new { message = $"Only a draft contract can be activated; this one is {contract.EffectiveStatus(DateTime.UtcNow)}." });
        }

        var actor = currentUser.GetCurrentUser()?.UserName;
        contract.Status = ContractStatuses.Active;
        contract.UpdatedAt = DateTime.UtcNow;
        contract.UpdatedBy = actor;
        await MongoTransactions.RunAsync(client, async token =>
        {
            await repository.UpdateAsync(contract.Id, contract, token);
            await erp.QueueAsync(ContractEvent(contract, "activated", actor), token);
        }, cancellationToken);

        await eventLogger.LogAsync(EntityName, contract.Id, $"{contract.ContractNumber}: Activated", EventAction.Updated, cancellationToken);
        return Results.Ok(AssetContractResponse.FromEntity(contract, DateTime.UtcNow));
    }

    private static async Task<IResult> TerminateAsync(
        string id, TerminateContractRequest request, IAssetContractRepository repository, ErpGateway erp, IMongoClient client,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Give the reason (at most 500 characters)"] });
        }

        var contract = await LoadAsync(id, repository, cancellationToken);
        if (contract is null)
        {
            return Results.NotFound();
        }

        if (contract.Status == ContractStatuses.Terminated)
        {
            return Results.Conflict(new { message = "The contract is already terminated." });
        }

        var actor = currentUser.GetCurrentUser()?.UserName;
        contract.Status = ContractStatuses.Terminated;
        contract.TerminatedAt = Utc(request.TerminatedAt) ?? DateTime.UtcNow;
        contract.TerminatedBy = actor;
        contract.TerminationReason = request.Reason.Trim();
        contract.UpdatedAt = DateTime.UtcNow;
        contract.UpdatedBy = actor;
        await MongoTransactions.RunAsync(client, async token =>
        {
            await repository.UpdateAsync(contract.Id, contract, token);
            await erp.QueueAsync(ContractEvent(contract, "terminated", actor), token);
        }, cancellationToken);

        await eventLogger.LogWithReasonAsync(EntityName, contract.Id, $"{contract.ContractNumber}: Terminated", EventAction.Updated,
            contract.TerminationReason, cancellationToken: cancellationToken);
        return Results.Ok(AssetContractResponse.FromEntity(contract, DateTime.UtcNow));
    }

    internal static ErpEvent ContractEvent(AssetContract contract, string change, string? actor) => new(
        $"contracts:{contract.Id}:{change}",
        ErpEventTypes.ContractChanged,
        DateTime.UtcNow,
        Module,
        contract.AssetIds.Count == 1 ? contract.AssetIds[0] : null,
        contract.ClientId,
        new Dictionary<string, string?>
        {
            ["change"] = change,
            ["contract_number"] = contract.ContractNumber,
            ["contract_type"] = contract.ContractType,
            ["direction"] = contract.Direction,
            ["counterparty"] = contract.Counterparty,
            ["asset_ids"] = string.Join(",", contract.AssetIds),
            ["legal_owner"] = contract.LegalOwner,
            ["cost_center"] = contract.CostCenterCode,
            ["start_date"] = contract.StartDate.ToString("O"),
            ["end_date"] = contract.EndDate?.ToString("O"),
            ["return_due_date"] = contract.ReturnDueDate?.ToString("O"),
            ["value"] = contract.Value?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["currency"] = contract.Currency,
            ["erp_reference"] = contract.ErpReference,
            ["termination_reason"] = contract.TerminationReason,
            ["changed_by"] = actor
        });

    private static async Task<AssetContract?> LoadAsync(string id, IAssetContractRepository repository, CancellationToken cancellationToken) =>
        MongoObjectId.IsValid(id) && await repository.GetByIdAsync(id, cancellationToken) is { IsDeleted: false } contract ? contract : null;

    internal static DateTime? Utc(DateTime? value) =>
        value is { } at ? DateTime.SpecifyKind(at, at.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : at.Kind).ToUniversalTime() : null;
}
