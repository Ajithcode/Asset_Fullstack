using A360.Financial.Api.Ledger;
using A360.Financial.Api.Registers;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Financial.Api.Endpoints.EndpointSupport;

namespace A360.Financial.Api.Endpoints;

/// <summary>Null keeps a setting as it is; an empty list clears it.</summary>
public sealed record FinancialSettingsRequest(
    string? Currency, Dictionary<string, decimal>? ExchangeRates, Dictionary<string, decimal>? EnergyRates, Dictionary<string, decimal>? EmissionFactors,
    Dictionary<string, decimal>? DowntimeCostPerHour, decimal? OpexGrowthPercent, decimal? ReplacementUpliftPercent);

/// <summary>The reporting currency and the rates no other module keeps.</summary>
public static class SettingsEndpoints
{
    public static void MapFinancialSettingsEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/financial/settings").WithTags("FinancialSettings");
        group.MapGet("", GetAsync).WithName("GetFinancialSettings");
        group.MapPut("", UpdateAsync).WithName("UpdateFinancialSettings");
    }

    private static object Response(FinancialSettings settings, LedgerLoader loader) => new
    {
        Currency = settings.Currency ?? loader.DefaultCurrency, settings.ExchangeRates, settings.EnergyRates, settings.EmissionFactors, settings.DowntimeCostPerHour,
        settings.OpexGrowthPercent, settings.ReplacementUpliftPercent, settings.UpdatedAt, settings.UpdatedBy
    };

    private static async Task<IResult> GetAsync(FinancialCallerAccessor callers, IFinancialSettingsRepository repository, LedgerLoader loader, CancellationToken cancellationToken) =>
        await callers.GetAsync(cancellationToken) is { } caller ? Results.Ok(Response(await repository.GetAsync(caller.ClientId, cancellationToken) ?? new FinancialSettings(), loader)) : AccessUnknown;

    private static async Task<IResult> UpdateAsync(
        FinancialSettingsRequest request, FinancialCallerAccessor callers, IFinancialSettingsRepository repository, LedgerLoader loader, IEventLogger events, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        // They change the figures of every site.
        if (caller.IsLimited) return Results.Json(new { message = "Your access is limited to some sites or categories; these settings apply to all of them." }, statusCode: StatusCodes.Status403Forbidden);

        var errors = new Dictionary<string, string[]>();
        static bool IsCode(string code) => code.Trim().Length == 3 && code.Trim().All(char.IsAsciiLetter);
        if (request.Currency is not null && !IsCode(request.Currency)) errors["currency"] = ["Give a three-letter currency code, e.g. INR"];
        if (request.ExchangeRates?.Any(r => !IsCode(r.Key) || r.Value is <= 0 or > 1_000_000_000) == true) errors["exchangeRates"] = ["Give a rate above 0 per three-letter currency code"];
        void Positive(string name, Dictionary<string, decimal>? rates)
        {
            if (rates?.Any(r => string.IsNullOrWhiteSpace(r.Key) || r.Key.Contains('.') || r.Key.StartsWith('$') || r.Value is < 0 or > 1_000_000_000) == true) errors[name] = ["Rates can't be negative"];
        }

        Positive("energyRates", request.EnergyRates);
        Positive("emissionFactors", request.EmissionFactors);
        Positive("downtimeCostPerHour", request.DowntimeCostPerHour);
        if (request.OpexGrowthPercent is < -100 or > 1000) errors["opexGrowthPercent"] = ["Give a percentage from -100 to 1000"];
        if (request.ReplacementUpliftPercent is < -100 or > 1000) errors["replacementUpliftPercent"] = ["Give a percentage from -100 to 1000"];

        var current = await repository.GetAsync(caller.ClientId, cancellationToken);
        var currency = (request.Currency ?? current?.Currency ?? loader.DefaultCurrency).Trim().ToUpperInvariant();
        if (current is not null && currency != (current.Currency ?? loader.DefaultCurrency) && request.ExchangeRates is null && current.ExchangeRates.Count > 0)
        {
            errors["exchangeRates"] = ["Send the exchange rates for the new currency too; the present ones are for the old one"];
        }

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        // A client changing the shared settings gets settings of its own.
        var settings = current is null || current.ClientId != caller.ClientId
            ? new FinancialSettings { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.UserName, Status = "Active" }
            : current;
        static Dictionary<string, decimal> Clean(Dictionary<string, decimal>? sent, Dictionary<string, decimal>? kept) =>
            sent is null ? kept ?? [] : sent.GroupBy(r => r.Key.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value);
        settings.Currency = currency;
        settings.ExchangeRates = Clean(request.ExchangeRates, current?.ExchangeRates).ToDictionary(r => r.Key.ToUpperInvariant(), r => r.Value);
        settings.EnergyRates = Clean(request.EnergyRates, current?.EnergyRates);
        settings.EmissionFactors = Clean(request.EmissionFactors, current?.EmissionFactors);
        settings.DowntimeCostPerHour = Clean(request.DowntimeCostPerHour, current?.DowntimeCostPerHour);
        settings.OpexGrowthPercent = request.OpexGrowthPercent ?? current?.OpexGrowthPercent ?? 0;
        settings.ReplacementUpliftPercent = request.ReplacementUpliftPercent ?? current?.ReplacementUpliftPercent ?? 0;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = caller.UserName;
        await repository.SaveAsync(settings, cancellationToken);
        await events.LogAsync("FinancialSettings", settings.Id, "Financial settings", A360.Domain.Entities.EventAction.Updated, cancellationToken);
        return Results.Ok(Response(settings, loader));
    }
}
