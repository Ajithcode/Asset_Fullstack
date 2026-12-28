import { SAMPLE_INV_ITEMS, mockOnly } from 'shared-ui';
import { Box, Cable, Cog, Droplet, Fan, Flame, Funnel, HardHat, LucideIconData, Shirt, Wrench, Zap } from 'lucide-angular';

/**
 * Items that appear across the inventory screens. Pages use this list for item pickers ("Add Items",
 * scan barcode) and for the item thumbnail icon; quantities and costs shown on a page stay page data.
 */
export interface CatalogItem {
  code: string;
  name: string;
  spec: string;
  uom: string;
  category: string;
  type: 'Spare Part' | 'Consumable';
  /** Default unit cost (INR) when a page adds the item */
  unitCost: number;
  icon: LucideIconData;
  /** From the Inventory service (api mode) */
  id?: string;
  onHand?: number;
  reserved?: number;
  batchTracked?: boolean;
  onOrder?: number;
}

const CATEGORY_ICON: Record<string, LucideIconData> = {
  Mechanical: Cog, Consumables: Droplet, HVAC: Funnel, 'Safety (PPE)': HardHat, Chemicals: Droplet, Cleaning: Flame, Electrical: Zap,
  Utilities: Funnel,
};

/** Item thumbnail: by a word in the name, else by category. */
export function catalogIcon(name: string, category: string): LucideIconData {
  return /cable|wire/i.test(name) ? Cable : /fan/i.test(name) ? Fan : /vest/i.test(name) ? Shirt : /belt|wheel|caster/i.test(name) ? Wrench : CATEGORY_ICON[category] ?? Box;
}

/** The shared sample item catalog (api mode: filled from the backend, see api/lookups.ts). */
export const ITEM_CATALOG: CatalogItem[] = mockOnly(
  () => SAMPLE_INV_ITEMS.map((i) => ({
    code: i.code, name: i.name, spec: i.spec, uom: i.uom, category: i.category, type: i.type, unitCost: i.unitCost,
    icon: catalogIcon(i.name, i.category),
  })),
  [],
);

export function catalogItem(code: string): CatalogItem | undefined {
  return ITEM_CATALOG.find((i) => i.code.toLowerCase() === code.trim().toLowerCase());
}

/** Icon for an item code, falling back to a box */
export function itemIcon(code: string): LucideIconData {
  return catalogItem(code)?.icon ?? Box;
}
