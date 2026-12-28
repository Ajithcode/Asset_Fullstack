/** Warehouse / Store / Bin data: one store per sample site, quantities from the shared item catalog (api mode: empty). */
import { SAMPLE_INV_ITEMS, SAMPLE_WAREHOUSES, mockOnly } from 'shared-ui';

export type LocStatus = 'Active' | 'Inactive';

export interface Warehouse {
  code: string;
  name: string;
  location: string;
  type: string;
  inCharge: string;
  contact: string;
  /** m³ */
  capacityVolume: number;
  capacityItems: number;
  status: LocStatus;
  /** Item lines flagged by the reorder engine (not derivable from bin totals) */
  belowReorder: number;
  outOfStock: number;
  /** From the Inventory service (api mode) */
  id?: string;
  image?: string;
  /** Stock in the warehouse outside its bins */
  unbinned?: number;
}

export interface Store {
  code: string;
  name: string;
  warehouse: string;
  type: string;
  inCharge: string;
  status: LocStatus;
  id?: string;
}

export interface Bin {
  code: string;
  name: string;
  store: string;
  warehouse: string;
  itemCount: number;
  capacity: number;
  /** Occupied volume in m³; drives the warehouse utilization figure */
  volume: number;
  status: LocStatus;
  id?: string;
}

export const ROOT_NAME = 'Demo Manufacturing Co. – Main Inventory';

export const WAREHOUSE_TYPES = ['Central Warehouse', 'Regional Warehouse', 'Satellite Warehouse', 'Cold Store'];
export const STORE_TYPES = ['General Store', 'Spare Parts Store', 'Consumables Store', 'Chemical Store'];

/** units on hand of the sample catalog in one warehouse, for the catalog categories of a bin */
function units(whIdx: number, cats: string[]): number {
  return SAMPLE_INV_ITEMS.filter((i) => cats.includes(i.category)).reduce((t, i) => t + i.stock[whIdx], 0);
}

const WH_TYPES = ['Central Warehouse', 'Regional Warehouse', 'Satellite Warehouse'];

export const WAREHOUSES: Warehouse[] = mockOnly(
  () => SAMPLE_WAREHOUSES.map((w, i): Warehouse => {
    const lines = SAMPLE_INV_ITEMS.map((it) => it.stock[i]);
    return {
      code: w.code, name: w.name, location: `${w.city}, India`, type: WH_TYPES[i]!, inCharge: w.inCharge, contact: `+91 ${['22 4190 1101', '20 4190 1102', '80 4190 1103'][i]}`,
      capacityVolume: [5000, 3200, 1800][i]!, capacityItems: [6000, 4500, 2500][i]!, status: 'Active',
      belowReorder: SAMPLE_INV_ITEMS.filter((it) => it.stock[i] > 0 && it.stock[i] <= it.reorderLevel / 3).length,
      outOfStock: lines.filter((q) => q === 0).length,
    };
  }),
  [],
);

const STORE_DEFS: { suffix: string; name: string; type: string; bins: { name: string; cats: string[] }[] }[] = [
  { suffix: 'S', name: 'Spare Parts Store', type: 'Spare Parts Store', bins: [{ name: 'Mechanical', cats: ['Mechanical'] }, { name: 'Electrical', cats: ['Electrical'] }, { name: 'HVAC', cats: ['HVAC'] }] },
  { suffix: 'C', name: 'Consumables Store', type: 'Consumables Store', bins: [{ name: 'Lubricants & Chemicals', cats: ['Consumables', 'Chemicals'] }, { name: 'PPE & Cleaning', cats: ['Safety (PPE)', 'Cleaning', 'Utilities'] }] },
];

export const STORES: Store[] = mockOnly(
  () => SAMPLE_WAREHOUSES.flatMap((w, wi) => STORE_DEFS.map((d, di): Store => ({
    code: `ST-0${wi * 2 + di + 1}`, name: d.name, warehouse: w.code, type: d.type, inCharge: w.inCharge, status: 'Active',
  }))),
  [],
);

export const BINS: Bin[] = mockOnly(
  () => SAMPLE_WAREHOUSES.flatMap((w, wi) => STORE_DEFS.flatMap((d, di) => d.bins.map((b, bi): Bin => {
    const count = units(wi, b.cats);
    return {
      code: `BIN-${'ABC'[wi]}${di + 1}${bi + 1}`, name: b.name, store: `ST-0${wi * 2 + di + 1}`, warehouse: w.code, itemCount: count,
      capacity: Math.max(100, Math.ceil((count * 2.2) / 50) * 50), volume: Math.round(count * 0.4), status: 'Active',
    };
  }))),
  [],
);
