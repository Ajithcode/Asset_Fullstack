/** Unit cost rows derived from the shared sample item catalog. */
import { SAMPLE_INV_ITEMS, mockOnly, sampleDay } from 'shared-ui';

export type ValuationMethod = 'Weighted Average' | 'FIFO' | 'LIFO';

export interface CostHistory {
  cost: number;
  /** ISO date yyyy-mm-dd */
  date: string;
  source: 'Manual Update' | 'Purchase (GRN)' | 'Import' | 'Initial Cost';
  /** History entry id (api mode); with canDelete the entry can be removed */
  id?: string | null;
  canDelete?: boolean;
  /** Applied, Scheduled or Superseded (api mode) */
  status?: string;
}

export interface CostRow {
  /** From the Inventory service (api mode) */
  id?: string;
  code: string;
  method: ValuationMethod;
  unitCost: number;
  stock: number;
  warehouse: string;
  /** Newest first; the first entry is the current cost */
  history: CostHistory[];
}

export const METHODS: ValuationMethod[] = ['Weighted Average', 'FIFO', 'LIFO'];
export const METHOD_SHORT: Record<ValuationMethod, string> = { 'Weighted Average': 'Weighted Avg', FIFO: 'FIFO', LIFO: 'LIFO' };
export const WAREHOUSES = ['WH-01 – Central Warehouse', 'WH-02 – Riverside Plant Store', 'WH-03 – Tech Park Store'];

/** Cost rows for the first catalog items; the current cost is the catalog unit cost and the history steps back from it (api mode: empty). */
export const ROWS: CostRow[] = mockOnly(
  () => SAMPLE_INV_ITEMS.map((it, n): CostRow => {
    const method: ValuationMethod = METHODS[n % 3]!;
    const wi = n % 3;
    const step = (k: number) => Math.round(it.unitCost * (1 - 0.025 * k) * 100) / 100;
    const sources: CostHistory['source'][] = ['Manual Update', 'Purchase (GRN)', 'Purchase (GRN)', 'Manual Update'];
    return {
      code: it.code, method, unitCost: it.unitCost, stock: it.stock[wi] || it.stock[0], warehouse: WAREHOUSES[wi]!,
      history: sources.slice(0, 2 + (n % 3)).map((source, k) => ({ cost: step(k), date: sampleDay(-(2 + k * 38 + n * 3)), source })),
    };
  }),
  [],
);

/** Items outside the listed rows: none, every catalog item has a cost row. */
export const OTHER_ITEMS = { total: 0, withCost: 0, withoutCost: 0, costSum: 0, value: 0 };
