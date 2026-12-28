import { Box, Cog, Droplet, Fan, Funnel, HardHat, LucideIconData, SprayCan, Wrench, Zap } from 'lucide-angular';
import { SAMPLE_INV_COUNTS, SAMPLE_INV_ITEMS, SAMPLE_SUPPLIER_LIST, SAMPLE_WAREHOUSES, SAMPLE_WORK_ORDERS, assetsFittedBy, mockOnly, rdLabel, sampleItemStock, sampleNoise, warehouseLabel } from 'shared-ui';
import { catalogItem } from '../../kit';

export type PartType = 'Spare Part' | 'Consumable';

export interface PartDoc { name: string; type: string; added: string; id?: string; }

export interface Part {
  /** From the Inventory service (api mode) */
  id?: string;
  code: string;
  name: string;
  partNo: string;
  type: PartType;
  category: string;
  uom: string;
  stock: number;
  reserved: number;
  onOrder: number;
  reorderLevel: number;
  reorderQty: number;
  leadDays: number;
  supplier: string;
  unitCost: number;
  active: boolean;
  description: string;
  /** Issued quantity per month, Jun → Nov */
  consumption: number[];
  docs: PartDoc[];
}

export interface PurchaseRequest { id: string; code: string; name: string; qty: number; uom: string; supplier: string; date: string; status: 'Pending' | 'Approved'; requestId?: string; }

export interface Movement { date: string; type: string; ref: string; qty: number; location: string; }

export const PAGE_TEXT = {
  title: 'Inventory – Spare Parts & Consumables',
  subtitle: 'Manage spare parts and consumable items, track stock levels, consumption, and replenishment.',
  crumb: 'Spare Parts & Consumables'
};

/** Totals of the shared sample catalog. */
export const TOTAL_SPARES = SAMPLE_INV_COUNTS.spares;
export const TOTAL_CONSUMABLES = SAMPLE_INV_COUNTS.consumables;

export const MONTHS = ['Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'];
/** Year of each month above */
export const MONTH_YEARS = MONTHS.map(() => 2026);

export const SPARE_CATEGORIES = ['Mechanical', 'HVAC', 'Electrical'];
export const CONSUMABLE_CATEGORIES = ['Consumables', 'Safety (PPE)', 'Cleaning', 'Utilities', 'Chemicals'];
export const UOMS = ['Nos', 'Ltr', 'Box', 'Meter', 'Kg', 'Set'];
export const SUPPLIERS = SAMPLE_SUPPLIER_LIST.map((x) => x.name);
export const LOCATIONS = SAMPLE_WAREHOUSES.map(warehouseLabel);

const CATEGORY_ICON: Record<string, LucideIconData> = {
  Mechanical: Cog, HVAC: Fan, Electrical: Zap, Plumbing: Wrench, Lubricants: Droplet, 'Safety (PPE)': HardHat,
  Cleaning: SprayCan, Utilities: Funnel, Chemicals: Droplet
};

/** Thumbnail icon: the shared catalog icon when the code is a catalog item, else by category */
export function partIcon(p: Part): LucideIconData {
  return catalogItem(p.code)?.icon ?? CATEGORY_ICON[p.category] ?? Box;
}

const DOCS: PartDoc[] = [{ name: 'Datasheet.pdf', type: 'Datasheet', added: rdLabel('12 Mar 2026') }];

function part(p: Partial<Part> & Pick<Part, 'code' | 'name' | 'type' | 'category' | 'stock' | 'reorderLevel'>): Part {
  return {
    partNo: '', uom: 'Nos', reserved: 0, onOrder: 0, reorderQty: p.reorderLevel * 2, leadDays: 7, supplier: SUPPLIERS[1], unitCost: 20,
    active: true, description: '', consumption: [10, 12, 9, 11, 13, 12], docs: DOCS, ...p
  };
}

/** Parts and consumables of the shared sample catalog, with the last six months of issues (api mode: empty). */
export function buildParts(): Part[] {
  return mockOnly(() => SAMPLE_INV_ITEMS.map((i, n): Part => {
    const stock = sampleItemStock(i);
    const below = stock <= i.reorderLevel;
    const avg = Math.max(1, Math.round(i.reorderLevel * 0.35));
    return part({
      code: i.code, name: i.name, partNo: `${i.brand.slice(0, 3).toUpperCase()}-${i.code.replace(/\D/g, '')}`, type: i.type, category: i.category, uom: i.uom,
      stock, reserved: Math.floor(stock * 0.08), onOrder: below ? i.reorderQty : 0, reorderLevel: i.reorderLevel, reorderQty: i.reorderQty, leadDays: i.leadDays,
      supplier: i.supplier, unitCost: i.unitCost, active: n % 19 !== 18,
      description: i.fits.length ? `${i.spec}. Fits ${assetsFittedBy(i).length} registered assets.` : `${i.spec}.`,
      consumption: MONTHS.map((_, k) => Math.max(0, Math.round(avg * (0.7 + sampleNoise(n + 1, k + 40) * 0.7)))),
    });
  }), []);
}

/** Open purchase requests: the first two catalog items at or below their reorder level. */
export const SEED_PRS: PurchaseRequest[] = mockOnly(
  () => SAMPLE_INV_ITEMS.filter((i) => sampleItemStock(i) <= i.reorderLevel).slice(0, 3).map((i, k): PurchaseRequest => ({
    id: `PR-2026-${String(412 + k * 3).padStart(4, '0')}`, code: i.code, name: i.name, qty: i.reorderQty, uom: i.uom, supplier: i.supplier,
    date: rdLabel(k === 0 ? '25 Nov 2026' : '26 Nov 2026'), status: k === 0 ? 'Approved' : 'Pending',
  })),
  [],
);

const woRef = (k: number) => SAMPLE_WORK_ORDERS[k % Math.max(1, SAMPLE_WORK_ORDERS.length)]?.code ?? 'WO-0001';

/** Recent receipts and issues for the Stock & Movement tab, newest first */
export function movementsFor(p: Part): Movement[] {
  const n = p.consumption.length;
  return [
    { date: rdLabel('26 Nov 2026'), type: 'Issue to WO', ref: woRef(0), qty: -Math.ceil(p.consumption[n - 1] / 3), location: LOCATIONS[0] },
    { date: rdLabel('20 Nov 2026'), type: 'Goods Receipt', ref: 'GRN-2026-0731', qty: p.reorderQty, location: LOCATIONS[0] },
    { date: rdLabel('14 Nov 2026'), type: 'Issue to WO', ref: woRef(1), qty: -Math.ceil(p.consumption[n - 1] / 3), location: LOCATIONS[1] },
    { date: rdLabel('05 Nov 2026'), type: 'Transfer', ref: 'TRF-2026-0219', qty: -Math.ceil(p.reorderLevel / 4), location: LOCATIONS[2] },
    { date: rdLabel('28 Oct 2026'), type: 'Issue to WO', ref: woRef(2), qty: -Math.ceil(p.consumption[n - 2] / 3), location: LOCATIONS[0] }
  ];
}

