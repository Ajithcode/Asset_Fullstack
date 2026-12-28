import { Box, Cog, Droplet, Funnel, HardHat, LucideIconData, Nut, Zap } from 'lucide-angular';
import { SAMPLE_INV_ITEMS, SAMPLE_WAREHOUSES, assetsFittedBy, mockOnly, rdLabel, sampleInvItem, sampleItemStock, warehouseLabel } from 'shared-ui';
import { catalogItem } from '../../kit';
import { seeded } from './table-utils';

export interface Spec { label: string; value: string; }

export interface ItemDoc { name: string; type: string; added: string; id?: string; }

export interface Item {
  /** From the Inventory service (api mode) */
  id?: string;
  code: string;
  name: string;
  category: string;
  group: string;
  uom: string;
  stock: number;
  reserved: number;
  onOrder: number;
  reorderLevel: number;
  reorderQty: number;
  leadDays: number;
  unitPrice: number;
  active: boolean;
  description: string;
  brand: string;
  model: string;
  specs: Spec[];
  attributes: string[];
  remarks: string;
  docs: ItemDoc[];
  icon?: LucideIconData;
}

export interface MasterEntry { name: string; description: string; id?: string; }

export type MasterKey = 'categories' | 'uoms' | 'attributes' | 'groups';

export interface LedgerRow { date: string; type: string; ref: string; location: string; qtyIn: number; qtyOut: number; balance: number; }

export type LowStockRule = 'at-or-below' | 'below';

export const PAGE_TEXT = {
  title: 'Inventory – Item Master',
  subtitle: 'Create and manage inventory items, categories, specifications, pricing, and stock settings.',
  crumb: 'Item Master'
};

/** Total item count: the shared sample catalog. */
export const TOTAL_ITEMS = mockOnly(() => SAMPLE_INV_ITEMS.length, 0);

export const CATEGORY_TONE: Record<string, string> = {
  Mechanical: 'blue', PPE: 'amber', Consumable: 'purple', Spares: 'purple', Electrical: 'sky', Hardware: 'grey', HVAC: 'green'
};

export const CATEGORY_ICON: Record<string, LucideIconData> = {
  Mechanical: Cog, PPE: HardHat, Consumable: Droplet, Spares: Funnel, Electrical: Zap, Hardware: Nut, HVAC: Funnel
};

export const SEED_CATEGORIES: MasterEntry[] = [
  { name: 'Mechanical', description: 'Bearings, belts, seals and rotating parts' },
  { name: 'PPE', description: 'Personal protective equipment' },
  { name: 'Consumable', description: 'Oils, lubricants and operating supplies' },
  { name: 'Spares', description: 'Filters and general replacement spares' },
  { name: 'Electrical', description: 'Cables, fuses, lighting and switchgear' },
  { name: 'Hardware', description: 'Fasteners and fixings' },
  { name: 'HVAC', description: 'Heating, ventilation and air conditioning parts' }
];

export const SEED_UOMS: MasterEntry[] = [
  { name: 'Nos', description: 'Numbers (each)' },
  { name: 'Ltr', description: 'Litre' },
  { name: 'Meter', description: 'Linear metre' },
  { name: 'Box', description: 'Box / pack' },
  { name: 'Kg', description: 'Kilogram' },
  { name: 'Set', description: 'Set of parts' }
];

export const SEED_ATTRIBUTES: MasterEntry[] = [
  { name: 'Bearing', description: 'Bearing type item' },
  { name: 'Rotating', description: 'Used on rotating equipment' },
  { name: 'Standard', description: 'Standard catalogue part' },
  { name: 'Critical', description: 'Critical spare – keep safety stock' },
  { name: 'Hazardous', description: 'Requires hazardous storage' },
  { name: 'Hi-Vis', description: 'High-visibility PPE' },
  { name: 'Fast Moving', description: 'High consumption rate' }
];

export const SEED_GROUPS: MasterEntry[] = [
  { name: 'Bearings', description: 'All bearing types' },
  { name: 'Head Protection', description: 'Helmets and hard hats' },
  { name: 'Body Protection', description: 'Vests, coveralls' },
  { name: 'Lubricants', description: 'Oils and greases' },
  { name: 'Filters', description: 'Air, oil and water filters' },
  { name: 'Cables', description: 'Power and control cables' },
  { name: 'Lighting', description: 'Lamps and fittings' },
  { name: 'Fuses', description: 'Fuses and breakers' },
  { name: 'Fasteners', description: 'Bolts, nuts and washers' }
];

export const WAREHOUSES = SAMPLE_WAREHOUSES.map(warehouseLabel);

const DOCS_DEFAULT: ItemDoc[] = [
  { name: 'Datasheet.pdf', type: 'Datasheet', added: rdLabel('12 Mar 2026') },
  { name: 'Supplier Quote.pdf', type: 'Quotation', added: rdLabel('04 Aug 2026') }
];

function base(p: Partial<Item> & Pick<Item, 'code' | 'name' | 'category' | 'group' | 'uom' | 'stock' | 'reorderLevel'>): Item {
  return {
    reserved: 0, onOrder: 0, reorderQty: p.reorderLevel * 2, leadDays: 7, unitPrice: 10, active: true,
    description: '', brand: '', model: '', specs: [], attributes: [], remarks: '', docs: DOCS_DEFAULT.slice(0, 1), ...p
  };
}

/** Item Master category for a catalog category. */
function masterCategory(cat: string, type: string): string {
  if (cat === 'Safety (PPE)') return 'PPE';
  if (cat === 'Mechanical' || cat === 'Electrical' || cat === 'HVAC') return type === 'Spare Part' && cat === 'Mechanical' ? 'Mechanical' : cat;
  return 'Consumable';
}

function iconFor(code: string, category: string): LucideIconData {
  return catalogItem(code)?.icon ?? CATEGORY_ICON[category] ?? Box;
}

/** Builds the item list from the shared sample catalog (api mode: empty). */
export function buildItems(): Item[] {
  return mockOnly(() => SAMPLE_INV_ITEMS.map((i, n): Item => {
    const stock = sampleItemStock(i);
    const category = masterCategory(i.category, i.type);
    return base({
      code: i.code, name: i.name, category, group: i.group, uom: i.uom, stock, reserved: Math.floor(stock * 0.08), onOrder: stock <= i.reorderLevel ? i.reorderQty : 0,
      reorderLevel: i.reorderLevel, reorderQty: i.reorderQty, leadDays: i.leadDays, unitPrice: i.unitCost, active: n % 17 !== 16, icon: iconFor(i.code, category),
      brand: i.brand, model: i.code.replace(/\D/g, ''), description: `${i.name}. ${i.spec}.`,
      specs: [{ label: 'Brand', value: i.brand }, { label: 'Specification', value: i.spec }, { label: 'Supplier', value: i.supplier }],
      attributes: stock <= i.reorderLevel ? ['Critical'] : ['Standard'], remarks: i.fits.length ? 'Fits ' + assetsFittedBy(i).length + ' registered assets.' : 'General stores item.',
      docs: DOCS_DEFAULT,
    });
  }), []);
}

/** Ledger rows ending at the current stock, newest first */
export function ledgerFor(item: Item): LedgerRow[] {
  const rnd = seeded(Number(item.code.replace(/\D/g, '')) || 1);
  const moves = [
    { type: 'Stock Issue', ref: 'ISS-2026-0', sign: -1 },
    { type: 'Goods Receipt', ref: 'GRN-2026-0', sign: 1 },
    { type: 'Stock Issue', ref: 'ISS-2026-0', sign: -1 },
    { type: 'Transfer In', ref: 'TRF-2026-0', sign: 1 },
    { type: 'Stock Adjustment', ref: 'ADJ-2026-0', sign: -1 },
    { type: 'Goods Receipt', ref: 'GRN-2026-0', sign: 1 }
  ];
  const days = ['26 Nov 2026', '21 Nov 2026', '14 Nov 2026', '06 Nov 2026', '29 Oct 2026', '18 Oct 2026'].map(rdLabel);
  let balance = item.stock;
  return moves.map((m, i) => {
    const qty = Math.max(1, Math.round(Math.max(item.reorderLevel, 5) * (0.2 + rnd() * 0.8)));
    const row: LedgerRow = {
      date: days[i], type: m.type, ref: `${m.ref}${410 + Math.floor(rnd() * 500)}`, location: WAREHOUSES[i % 2],
      qtyIn: m.sign > 0 ? qty : 0, qtyOut: m.sign < 0 ? qty : 0, balance
    };
    balance = Math.max(0, balance - m.sign * qty);
    return row;
  });
}

/** Splits the stock over two or three bins for the Stock & Location tab */
export function locationsFor(item: Item): { location: string; bin: string; qty: number }[] {
  const src = sampleInvItem(item.code);
  const bins = ['R02-S03-B04', 'R01-S01-B02', 'T1-S01-B01'];
  const qtys = src ? src.stock : [item.stock, 0, 0];
  return WAREHOUSES.map((w, i) => ({ location: w, bin: bins[i]!, qty: qtys[i] ?? 0 })).filter((l) => l.qty > 0);
}

export const FALLBACK_ICON = Box;
