using System.Text.RegularExpressions;
using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Ledger;

/// <summary>Reads and saves a client's <see cref="InventorySettings"/>; the defaults apply until something is saved.</summary>
public sealed class InventoryPreferences(IInventorySettingsRepository settings, IEventLogger log)
{
    public async Task<InventorySettings> GetAsync(string? clientId, CancellationToken ct) =>
        await settings.FindOneAsync(Builders<InventorySettings>.Filter.Eq(x => x.ClientId, clientId), ct) ?? new InventorySettings { ClientId = clientId };

    public async Task<IResult> SaveAsync(SaveInventorySettingsRequest request, InventoryActor actor, CancellationToken ct)
    {
        var s = await GetAsync(actor.ClientId, ct);
        var errors = Text.Errors();

        void Range(string field, int? value, int min, int max)
        {
            if (value is { } v && (v < min || v > max)) errors[field] = [$"{field} must be between {min} and {max}."];
        }

        string OneOf(string field, string? value, string current, IReadOnlyCollection<string> allowed)
        {
            if (Text.Clean(value) is not { } wanted) return current;
            if (allowed.FirstOrDefault(a => Text.Is(a, wanted)) is { } match) return match;
            errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}."];
            return current;
        }

        if (request.ItemMaster is { } item)
        {
            Range("ItemMaster.RowsPerPage", item.RowsPerPage, 1, Paging.MaxPageSize);
            s.ItemMaster.RowsPerPage = item.RowsPerPage ?? s.ItemMaster.RowsPerPage;
            s.ItemMaster.LowStockRule = OneOf("ItemMaster.LowStockRule", item.LowStockRule, s.ItemMaster.LowStockRule,
                [ItemMasterPreferences.AtOrBelow, ItemMasterPreferences.Below]);
        }

        if (request.SpareParts is { } spare)
        {
            Range("SpareParts.RowsPerPage", spare.RowsPerPage, 1, Paging.MaxPageSize);
            s.SpareParts.RowsPerPage = spare.RowsPerPage ?? s.SpareParts.RowsPerPage;
            s.SpareParts.PrQtyMode = OneOf("SpareParts.PrQtyMode", spare.PrQtyMode, s.SpareParts.PrQtyMode, [SparePartPreferences.ReorderQuantity, SparePartPreferences.Gap]);
        }

        if (request.ItemCategory is { } category)
        {
            Range("ItemCategory.RowsPerPage", category.RowsPerPage, 1, Paging.MaxPageSize);
            s.ItemCategory.RowsPerPage = category.RowsPerPage ?? s.ItemCategory.RowsPerPage;
            s.ItemCategory.RequireDescription = category.RequireDescription ?? s.ItemCategory.RequireDescription;
            if (Text.Clean(category.CodePrefix) is { } prefix)
            {
                if (Regex.IsMatch(prefix, "^[A-Za-z0-9-]{1,10}$")) s.ItemCategory.CodePrefix = prefix.ToUpperInvariant();
                else errors["ItemCategory.CodePrefix"] = ["Code prefix: up to 10 letters, digits or dashes."];
            }
        }

        if (request.Supplier is { } supplier)
        {
            Range("Supplier.ExpiryWindowDays", supplier.ExpiryWindowDays, 7, 365);
            s.Supplier.ExpiryWindowDays = supplier.ExpiryWindowDays ?? s.Supplier.ExpiryWindowDays;
            if (Text.Clean(supplier.DefaultPaymentTerms) is { } terms)
            {
                if (terms.Length > 40) errors["Supplier.DefaultPaymentTerms"] = ["Payment Terms must be at most 40 characters."];
                else s.Supplier.DefaultPaymentTerms = terms;
            }

            if (Text.Clean(supplier.DefaultCurrency) is { } currency)
            {
                if (currency.Length != 3 || !currency.All(char.IsLetter)) errors["Supplier.DefaultCurrency"] = ["Currency is a 3-letter code, e.g. INR."];
                else s.Supplier.DefaultCurrency = currency.ToUpperInvariant();
            }
        }

        if (request.StockTransfer is { } transfer)
        {
            s.StockTransfer.RequireApproval = transfer.RequireApproval ?? s.StockTransfer.RequireApproval;
            s.StockTransfer.ShowAvailableTo = transfer.ShowAvailableTo ?? s.StockTransfer.ShowAvailableTo;
            s.StockTransfer.DefaultType = OneOf("StockTransfer.DefaultType", transfer.DefaultType, s.StockTransfer.DefaultType, StockDocumentKinds.TransferTypes);
        }

        if (request.StockAdjustment is { } adjustment)
        {
            s.StockAdjustment.RequireApproval = adjustment.RequireApproval ?? s.StockAdjustment.RequireApproval;
            s.StockAdjustment.RequireLineRemarks = adjustment.RequireLineRemarks ?? s.StockAdjustment.RequireLineRemarks;
        }

        if (request.Reservation is { } reservation)
        {
            Range("Reservation.DefaultDays", reservation.DefaultDays, 1, 365);
            s.Reservation.RequireApproval = reservation.RequireApproval ?? s.Reservation.RequireApproval;
            s.Reservation.DefaultDays = reservation.DefaultDays ?? s.Reservation.DefaultDays;
        }

        if (request.BatchSerial is { } batch)
        {
            Range("BatchSerial.NearExpiryMonths", batch.NearExpiryMonths, 1, 60);
            s.BatchSerial.NearExpiryMonths = batch.NearExpiryMonths ?? s.BatchSerial.NearExpiryMonths;
        }

        if (request.Warehouse is { } warehouse)
        {
            Range("Warehouse.HealthyPercent", warehouse.HealthyPercent, 1, 100);
            Range("Warehouse.NearFullPercent", warehouse.NearFullPercent, 1, 100);
            s.Warehouse.HealthyPercent = warehouse.HealthyPercent ?? s.Warehouse.HealthyPercent;
            s.Warehouse.NearFullPercent = warehouse.NearFullPercent ?? s.Warehouse.NearFullPercent;
            if (s.Warehouse.HealthyPercent >= s.Warehouse.NearFullPercent) errors.TryAdd("Warehouse.NearFullPercent", ["Near Full must be above Healthy."]);
        }

        if (request.UnitCost is { } cost && Text.Clean(cost.DefaultValuationMethod) is { } method)
        {
            if (ValuationMethods.Parse(method) is { } parsed) s.UnitCost.DefaultValuationMethod = parsed;
            else errors["UnitCost.DefaultValuationMethod"] = [$"Valuation Method must be one of: {string.Join(", ", ValuationMethods.All)}."];
        }

        s.WoWip.AutoUpdates = request.WoWip?.AutoUpdates ?? s.WoWip.AutoUpdates;
        if (errors.Count > 0) return Invalid(errors);

        s.UpdatedBy = actor.UserName;
        s.UpdatedAt = DateTime.UtcNow;
        if (s.Id is null)
        {
            (s.TenantId, s.CreatedBy, s.CreatedAt) = (actor.TenantId, actor.UserName, DateTime.UtcNow);
            try
            {
                await settings.CreateAsync(s, ct);
            }
            catch (MongoWriteException exception) when (IsDuplicateKey(exception))
            {
                return Problem(409, "The settings were just saved by someone else. Reload and try again.");
            }
        }
        else
        {
            await settings.UpdateAsync(s.Id, s, ct);
        }

        await log.LogAsync("InventorySettings", s.Id!, "Inventory settings", EventAction.Updated, ct);
        return Results.Ok(InventorySettingsResponse.From(s));
    }
}
