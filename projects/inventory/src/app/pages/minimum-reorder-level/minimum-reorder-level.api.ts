import { InventoryApi, fill } from '../../api/inventory-api';
import { appendMissing, loadCatalog, loadPlaces } from '../../api/lookups';
import { WAREHOUSES as PLACES } from '../warehouse-store-bin/warehouse-store-bin.data';
import { METHODS, ReorderItem, ReorderMethod, WAREHOUSES } from './minimum-reorder-level.data';

interface LevelDto {
  id: string; itemId: string; itemCode: string; itemName: string | null; specification: string | null; category: string | null; warehouseId: string;
  warehouseCode: string | null; binId: string | null; binCode: string | null; currentStock: number; minimumLevel: number; reorderLevel: number; maximumLevel: number | null;
  reorderQuantity: number; leadTimeDays: number; reorderMethod: ReorderMethod; openRequestNumber: string | null;
}
export interface ReorderPrefs { defaultLeadTimeDays: number; defaultReorderMethod: ReorderMethod; rowsPerPage: number }

export const LIVE_LEVELS: ReorderItem[] = [];
export const LIVE_PREFS: ReorderPrefs = { defaultLeadTimeDays: 7, defaultReorderMethod: 'By Quantity', rowsPerPage: 5 };

/** The page keys its rows by number; each level keeps its number while the app is open */
const NUMBERS = new Map<string, number>();
function numberOf(id: string): number {
  const n = NUMBERS.get(id) ?? NUMBERS.size + 1;
  NUMBERS.set(id, n);
  return n;
}

export async function loadReorderLevels(api: InventoryApi): Promise<void> {
  fill(WAREHOUSES, []); // nothing of the demo is left when the service cannot be read
  const [rows, prefs] = await Promise.all([
    api.all<LevelDto>('minimum-reorder-level'), api.get<ReorderPrefs>('minimum-reorder-level/settings'), loadCatalog(api), loadPlaces(api),
    appendMissing(METHODS, api.get<{ reorderMethods: string[] }>('minimum-reorder-level/form-options').then((o) => o.reorderMethods)),
  ]);
  Object.assign(LIVE_PREFS, prefs);
  fill(WAREHOUSES, PLACES.map((w) => w.code));
  fill(LIVE_LEVELS, rows.map((r): ReorderItem => ({
    id: numberOf(r.id), levelId: r.id, itemId: r.itemId, warehouseId: r.warehouseId, binId: r.binId ?? '', onRequest: r.openRequestNumber ?? '', code: r.itemCode,
    iconCode: r.itemCode, name: r.itemName ?? '', spec: r.specification ?? '', category: r.category ?? '', warehouse: r.warehouseCode ?? '', bin: r.binCode ?? '',
    stock: r.currentStock, min: r.minimumLevel, reorder: r.reorderLevel, max: r.maximumLevel, reorderQty: r.reorderQuantity, leadTime: r.leadTimeDays, method: r.reorderMethod,
  })));
}

export interface LevelValues { stock: number; min: number; reorder: number; max: number | null; reorderQty: number; leadTime: number | null; method: ReorderMethod }

/** Sets the levels of an item in a warehouse (updates the row it already has there). */
export function saveLevel(api: InventoryApi, itemId: string, warehouseId: string, bin: string, v: LevelValues, levelId?: string): Promise<unknown> {
  const body = {
    itemId, warehouseId, binId: bin, currentStock: v.stock, minimumLevel: v.min, reorderLevel: v.reorder, maximumLevel: v.max, reorderQuantity: v.reorderQty,
    leadTimeDays: v.leadTime, reorderMethod: v.method,
  };
  return levelId ? api.put(`minimum-reorder-level/${levelId}`, body) : api.post('minimum-reorder-level', body);
}

export const warehouseIdOf = (code: string) => PLACES.find((w) => w.code === code)?.id ?? '';

export async function importLevels(api: InventoryApi, rows: ReorderItem[]): Promise<string> {
  const r = await api.post<{ added: number; updated: number; failed: { itemCode: string | null; errors: string[] }[] }>('minimum-reorder-level/import', {
    rows: rows.map((x) => ({
      itemCode: x.code, warehouseCode: x.warehouse, binCode: x.bin, currentStock: x.stock, minimumLevel: x.min, reorderLevel: x.reorder, maximumLevel: x.max,
      reorderQuantity: x.reorderQty, leadTimeDays: x.leadTime, reorderMethod: x.method,
    })),
  });
  const f = r.failed[0];
  return `Imported: ${r.updated} updated, ${r.added} added${f ? `, ${r.failed.length} refused (${f.itemCode}: ${f.errors[0]})` : ''}.`;
}
