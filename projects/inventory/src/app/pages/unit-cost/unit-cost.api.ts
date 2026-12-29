import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from 'shared-ui';
import { InventoryApi, dayOf, fill } from '../../api/inventory-api';
import { loadPlaces, warehouseLabelOf } from '../../api/lookups';
import { ITEM_CATALOG, catalogIcon } from '../../kit';
import { WAREHOUSES as PLACES } from '../warehouse-store-bin/warehouse-store-bin.data';
import { CostHistory, CostRow, METHODS, ROWS, ValuationMethod, WAREHOUSES } from './unit-cost.data';

interface CostDto {
  itemId: string; itemCode: string; itemName: string; specification: string | null; category: string | null; uom: string; valuationMethod: ValuationMethod;
  unitCost: number; currentStock: number; lastCostUpdate: string | null; lastCostSource: string | null; warehouseCode: string | null;
}

export async function loadUnitCosts(api: InventoryApi): Promise<void> {
  fill(WAREHOUSES, []); // nothing of the demo is left when the service cannot be read
  const [rows, options] = await Promise.all([api.all<CostDto>('unit-cost'), api.get<UnitCostOptions>('unit-cost/form-options'), api.loadSettings(), loadPlaces(api)]);
  // Valuation methods and categories as the service lists them (GET unit-cost/form-options)
  fill(METHODS, options.valuationMethods as ValuationMethod[]);
  fill(CATEGORY_OPTIONS, options.categories);
  fill(WAREHOUSES, PLACES.map((w) => `${w.code} – ${w.name}`));
  fill(ITEM_CATALOG, rows.map((r) => ({
    id: r.itemId, code: r.itemCode, name: r.itemName, spec: r.specification ?? '', uom: r.uom, category: r.category ?? '', type: 'Spare Part' as const,
    unitCost: r.unitCost, icon: catalogIcon(r.itemName, r.category ?? ''), onHand: r.currentStock,
  })));
  fill(ROWS, rows.filter((r) => r.unitCost > 0).map((r): CostRow => ({
    id: r.itemId, code: r.itemCode, method: r.valuationMethod, unitCost: r.unitCost, stock: r.currentStock, warehouse: warehouseLabelOf(r.warehouseCode),
    history: r.lastCostUpdate ? [{ cost: r.unitCost, date: dayOf(r.lastCostUpdate), source: r.lastCostSource as CostHistory['source'] }] : [],
  })));
}

/** UnitCostFormOptions */
interface UnitCostOptions { valuationMethods: string[]; categories: string[]; warehouses: { value: string; label: string }[]; sources: string[]; defaultEffectiveDate: string }

/** Item categories with unit costs (form-options); empty outside api mode. */
export const CATEGORY_OPTIONS: string[] = [];

/** The item's cost history, newest first, scheduled costs included (they can still be removed). */
export async function costHistory(api: InventoryApi, itemId: string): Promise<CostHistory[]> {
  const rows = await api.get<{ id: string | null; unitCost: number; effectiveDate: string; source: CostHistory['source']; status: string; canDelete: boolean }[]>(`unit-cost/${itemId}/history`);
  return rows.map((r) => ({ id: r.id, cost: r.unitCost, date: dayOf(r.effectiveDate), source: r.source, status: r.status, canDelete: r.canDelete }));
}

/** GET unit-cost/summary (UnitCostSummary): Inventory Valuation totals over every item. */
export interface UnitCostSummary {
  items: number; totalStock: number; totalValue: number; currency: string; withoutCost: number; updatedLast30Days: number; scheduled: number;
  byMethod: { method: string; badge: string; items: number; value: number; percent: number }[];
}
export function unitCostSummary(api: InventoryApi): Promise<UnitCostSummary> {
  return api.get<UnitCostSummary>('unit-cost/summary');
}

/** GET unit-cost/{itemId} (UnitCostDetail): previous cost and the item's cost under each valuation method. */
export interface UnitCostDetail {
  previousUnitCost: number;
  methods: { method: string; unitCost: number | null; inventoryValue: number | null; selected: boolean }[];
}
export function unitCostDetail(api: InventoryApi, itemId: string): Promise<UnitCostDetail> {
  return api.get<UnitCostDetail>(`unit-cost/${itemId}`);
}

/** POST unit-cost/{itemId}/history: adds a cost entry (same body as the update); returns the cost then in use. */
export async function addCostEntry(api: InventoryApi, itemId: string, method: string, cost: number, date: string, source: string, remarks = ''): Promise<number> {
  const d = await api.post<{ item: { unitCost: number } }>(`unit-cost/${itemId}/history`, {
    valuationMethod: method, unitCost: cost, effectiveDate: `${date}T00:00:00Z`, source, remarks,
  });
  return d.item.unitCost;
}

/** DELETE unit-cost/{itemId}/history/{entryId}: removes a scheduled cost or the latest manual cost. */
export function deleteCostEntry(api: InventoryApi, itemId: string, entryId: string): Promise<unknown> {
  return api.delete(`unit-cost/${itemId}/history/${entryId}`);
}

/** GET unit-cost/export: the list as the service's CSV file, with the same filters. */
export async function exportUnitCosts(http: HttpClient, query: { search?: string; category?: string }): Promise<void> {
  let params = new HttpParams();
  for (const [k, v] of Object.entries(query)) if (v) params = params.set(k, v);
  const blob = await firstValueFrom(http.get(`${environment.inventoryApiUrl}api/inventory/unit-cost/export`, { params, responseType: 'blob' }));
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = `unit-cost-${new Date().toISOString().slice(0, 10)}.csv`;
  a.click();
  URL.revokeObjectURL(url);
}

/** Sets an item's cost and method; returns the cost then in use (a cost back-dated before the last one is only history). */
export async function setCost(api: InventoryApi, itemId: string, method: string, cost: number, date: string, source: string, remarks = ''): Promise<number> {
  const d = await api.put<{ item: { unitCost: number } }>(`unit-cost/${itemId}`, {
    valuationMethod: method, unitCost: cost, effectiveDate: `${date}T00:00:00Z`, source, remarks,
  });
  return d.item.unitCost;
}

/** Opening stock of an item that has none yet. */
export function openingStock(api: InventoryApi, itemId: string, warehouse: string, quantity: number, unitCost: number): Promise<unknown> {
  return api.post('transactions', {
    transactionType: 'Adjustment In', itemId, quantity, unitCost, warehouseId: PLACES.find((w) => `${w.code} – ${w.name}` === warehouse)?.id, reason: 'Opening Stock',
  });
}
