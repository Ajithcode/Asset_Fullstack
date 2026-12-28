import { InventoryApi, dayOf, fill } from '../../api/inventory-api';
import { loadPlaces, warehouseLabelOf } from '../../api/lookups';
import { ITEM_CATALOG, catalogIcon } from '../../kit';
import { WAREHOUSES as PLACES } from '../warehouse-store-bin/warehouse-store-bin.data';
import { CostHistory, CostRow, ROWS, ValuationMethod, WAREHOUSES } from './unit-cost.data';

interface CostDto {
  itemId: string; itemCode: string; itemName: string; specification: string | null; category: string | null; uom: string; valuationMethod: ValuationMethod;
  unitCost: number; currentStock: number; lastCostUpdate: string | null; lastCostSource: string | null; warehouseCode: string | null;
}

export async function loadUnitCosts(api: InventoryApi): Promise<void> {
  fill(WAREHOUSES, []); // nothing of the demo is left when the service cannot be read
  const [rows] = await Promise.all([api.all<CostDto>('unit-cost'), api.loadSettings(), loadPlaces(api)]);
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

/** The item's cost history, newest first (costs scheduled for later left out). */
export async function costHistory(api: InventoryApi, itemId: string): Promise<CostHistory[]> {
  const rows = await api.get<{ unitCost: number; effectiveDate: string; source: CostHistory['source']; status: string }[]>(`unit-cost/${itemId}/history`);
  return rows.filter((r) => r.status !== 'Scheduled').map((r) => ({ cost: r.unitCost, date: dayOf(r.effectiveDate), source: r.source }));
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
