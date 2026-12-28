import { SAMPLE_INV_ITEMS, SAMPLE_WAREHOUSES, mockOnly } from 'shared-ui';

/** Reference "today" for every expiry calculation on this screen */
export const TODAY = (() => { const n = new Date(); return new Date(n.getFullYear(), n.getMonth(), n.getDate()); })();

export type ExpiryCategory = 'Mechanical Spares' | 'Electrical Spares' | 'Consumables' | 'Chemicals & Fluids' | 'Others';
export type Bucket = 'expired' | 'soon' | 'mid' | 'valid';
/** Active rows count towards the KPIs; disposed / returned rows are kept for the record only */
export type ItemState = 'Active' | 'Disposed' | 'Returned';

export interface ExpiryItem {
  id: number;
  /** Server id (api mode) */
  dbId?: string;
  code: string;
  name: string;
  spec: string;
  category: ExpiryCategory;
  batch: string;
  /** ISO date, YYYY-MM-DD */
  expiry: string;
  qty: number;
  warehouse: string;
  bin: string;
  state: ItemState;
}

/** Alert thresholds in days; they define the expiry buckets */
export interface Thresholds {
  critical: number;
  warning: number;
  notice: number;
}

export const DEFAULT_THRESHOLDS: Thresholds = { critical: 7, warning: 30, notice: 90 };

export const CATEGORIES: ExpiryCategory[] = ['Mechanical Spares', 'Electrical Spares', 'Consumables', 'Chemicals & Fluids', 'Others'];
export const WAREHOUSES = ['WH-01', 'WH-02', 'WH-03'];

export const CATEGORY_COLORS: Record<ExpiryCategory, string> = {
  'Mechanical Spares': '#5b2aa8',
  'Electrical Spares': '#3b82f6',
  Consumables: '#22c55e',
  'Chemicals & Fluids': '#facc15',
  Others: '#9ca3af'
};

export const BUCKET_COLORS: Record<Bucket, string> = { expired: '#f05252', soon: '#facc15', mid: '#a37cf0', valid: '#4ade80' };

/** Catalog category → expiry reporting category */
export function expiryCategoryOf(catalogCategory: string): ExpiryCategory {
  switch (catalogCategory) {
    case 'Mechanical':
    case 'HVAC':
      return 'Mechanical Spares';
    case 'Electrical':
      return 'Electrical Spares';
    case 'Chemicals':
      return 'Chemicals & Fluids';
    case 'Safety (PPE)':
      return 'Others';
    default:
      return 'Consumables';
  }
}

export function isoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export function parseIso(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, (m || 1) - 1, d || 1);
}

/** Whole days from TODAY to the expiry date (negative = already expired) */
export function daysLeft(iso: string): number {
  return Math.round((parseIso(iso).getTime() - TODAY.getTime()) / 86_400_000);
}

/** Day offsets (from today) cycled over the catalog rows: a few expired, some due within 30 days, a spread beyond. */
const OFFSETS = [-18, 6, 24, 47, 83, 140, 260, 390, 12, 61, 205, -4, 33, 99, 330, 3, 72, 150];

/** One batch per catalog item and warehouse that holds stock (api mode: empty). Quantities come from the shared catalog. */
export function buildExpiryItems(): ExpiryItem[] {
  return mockOnly(() => {
    const rows: ExpiryItem[] = [];
    SAMPLE_INV_ITEMS.forEach((it, n) => {
      SAMPLE_WAREHOUSES.forEach((w, wi) => {
        const qty = it.stock[wi];
        if (!qty) return;
        const k = rows.length;
        const d = new Date(TODAY);
        d.setDate(d.getDate() + OFFSETS[k % OFFSETS.length]!);
        rows.push({
          id: k + 1, code: it.code, name: it.name, spec: it.spec, category: expiryCategoryOf(it.category),
          batch: `LOT-2026-${String(10 + k).padStart(3, '0')}`, expiry: isoDate(d), qty, warehouse: w.code,
          bin: `${'ABCD'[n % 4]}-0${1 + (n % 4)}-0${1 + ((n + wi) % 4)}`, state: 'Active',
        });
      });
    });
    return rows;
  }, []);
}
