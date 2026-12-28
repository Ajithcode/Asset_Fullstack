import { SAMPLE_INV_ITEMS, SAMPLE_WAREHOUSES, mockOnly } from 'shared-ui';

export type ReorderStatus = 'Below Minimum' | 'At Reorder Level' | 'Adequate';
export type ReorderMethod = 'By Quantity' | 'By Days of Cover' | 'Min / Max';

export interface ReorderItem {
  id: number;
  code: string;
  /** Catalog code whose icon stands in for the item photo */
  iconCode: string;
  name: string;
  spec: string;
  category: string;
  warehouse: string;
  bin: string;
  stock: number;
  min: number;
  reorder: number;
  max: number | null;
  reorderQty: number;
  leadTime: number | null;
  method: ReorderMethod;
  /** From the Inventory service (api mode) */
  levelId?: string;
  itemId?: string;
  warehouseId?: string;
  binId?: string;
  /** Open purchase request the row is on */
  onRequest?: string;
}

export const METHODS: ReorderMethod[] = ['By Quantity', 'By Days of Cover', 'Min / Max'];
export const WAREHOUSES = ['WH-01', 'WH-02', 'WH-03'];
export const STATUSES: ReorderStatus[] = ['Below Minimum', 'At Reorder Level', 'Adequate'];

/** Below Minimum if stock < min, At Reorder Level if stock ≤ reorder, otherwise Adequate */
export function reorderStatus(r: Pick<ReorderItem, 'stock' | 'min' | 'reorder'>): ReorderStatus {
  if (r.stock < r.min) return 'Below Minimum';
  if (r.stock <= r.reorder) return 'At Reorder Level';
  return 'Adequate';
}

/** One row per catalog item and warehouse that holds it (api mode: empty). Stock, thresholds and lead times come from the shared item catalog. */
export function buildReorderItems(): ReorderItem[] {
  return mockOnly(() => {
    const rows: ReorderItem[] = [];
    SAMPLE_INV_ITEMS.forEach((it, n) => {
      SAMPLE_WAREHOUSES.forEach((w, wi) => {
        const stock = it.stock[wi];
        // the central warehouse holds every item; the other stores only the items their site uses
        if (wi > 0 && stock === 0) return;
        const min = Math.max(1, Math.round(it.reorderLevel / 3));
        const reorder = Math.max(min + 1, Math.round((it.reorderLevel * 2) / 3));
        rows.push({
          id: rows.length + 1, code: it.code, iconCode: it.code, name: it.name, spec: it.spec, category: it.category, warehouse: w.code,
          bin: `${'ABCD'[n % 4]}-0${1 + (n % 4)}-0${1 + ((n + wi) % 4)}`, stock, min, reorder, max: it.reorderLevel * 2, reorderQty: Math.max(reorder, it.reorderQty),
          leadTime: it.leadDays, method: METHODS[n % 10 < 7 ? 0 : 1 + (n % 2)]!,
        });
      });
    });
    return rows;
  }, []);
}
