import { Box, Cog, Droplet, Fan, FlaskConical, HardHat, Lightbulb, LucideIconData, Monitor, Package, SprayCan, Wrench, Zap } from 'lucide-angular';
import { SAMPLE_INV_ITEMS, mockOnly, sampleItemStock } from 'shared-ui';

export interface Category {
  /** From the Inventory service (api mode) */
  id?: string;
  code: string;
  name: string;
  description: string;
  parent: string;
  active: boolean;
  icon: string;
  items: number;
  inactiveItems: number;
  minStockAlerts: number;
  reorderItems: number;
  itemGroups: string[];
  attributes: string[];
  defaultUom: string;
  glAccount: string;
  trackBatch: boolean;
  trackSerial: boolean;
  lowStockAlerts: boolean;
}

export interface AssignedItem { code: string; name: string; uom: string; stock: number; reorderLevel: number; active: boolean; }

export const PAGE_TEXT = {
  title: 'Inventory – Item Category',
  subtitle: 'Define and manage item categories to organize inventory items, spares, and consumables.',
  crumb: 'Item Category'
};

/** Icons offered by "Change Icon", with the colour each is drawn in */
export const CATEGORY_ICONS: Record<string, { icon: LucideIconData; color: string }> = {
  gear: { icon: Cog, color: '#4318ff' },
  bolt: { icon: Zap, color: '#f59e0b' },
  monitor: { icon: Monitor, color: '#2563eb' },
  fan: { icon: Fan, color: '#0ea5e9' },
  helmet: { icon: HardHat, color: '#f59e0b' },
  flask: { icon: FlaskConical, color: '#2563eb' },
  tools: { icon: Wrench, color: '#dc2626' },
  box: { icon: Package, color: '#d97706' },
  drop: { icon: Droplet, color: '#0d9488' },
  spray: { icon: SprayCan, color: '#7c3aed' },
  bulb: { icon: Lightbulb, color: '#ca8a04' },
  generic: { icon: Box, color: '#6b6880' }
};

export const UOMS = ['Nos', 'Ltr', 'Meter', 'Box', 'Kg', 'Set'];
export const GL_ACCOUNTS = ['5200 – Spares & Parts', '5210 – Electrical Stores', '5220 – IT Consumables', '5230 – PPE & Safety', '5240 – Operating Supplies', '5250 – Tools'];

function cat(p: Partial<Category> & Pick<Category, 'code' | 'name' | 'description' | 'icon' | 'items'>): Category {
  return {
    parent: '', active: true, inactiveItems: Math.round(p.items * 0.03), minStockAlerts: Math.round(p.items * 0.02),
    reorderItems: Math.round(p.items * 0.045), itemGroups: ['General'], attributes: ['Standard'], defaultUom: 'Nos',
    glAccount: GL_ACCOUNTS[0], trackBatch: false, trackSerial: false, lowStockAlerts: true, ...p
  };
}

/** Twelve categories – the first eight are the rows in the design */
const BASE_CATEGORIES: Category[] = [
  cat({
    code: 'CAT-MEC', name: 'Mechanical', description: 'Mechanical components, parts and accessories.', icon: 'gear', items: 268,
    inactiveItems: 8, minStockAlerts: 5, reorderItems: 12, itemGroups: ['Bearings', 'Belts & Pulleys', 'Seals & Gaskets', 'Couplings'],
    attributes: ['Brand', 'Model', 'Material', 'Inner Diameter', 'Outer Diameter', 'Width', 'Load Rating', 'Rotating'],
    glAccount: '5200 – Spares & Parts', trackSerial: true
  }),
  cat({ code: 'CAT-ELE', name: 'Electrical', description: 'Electrical items, cables, fittings and accessories.', icon: 'bolt', items: 186, itemGroups: ['Cables', 'Fuses', 'Lighting', 'Switchgear'], attributes: ['Voltage', 'Current Rating', 'IP Rating', 'Brand'], glAccount: GL_ACCOUNTS[1] }),
  cat({ code: 'CAT-IT', name: 'IT & Networking', description: 'IT equipment, networking devices and accessories.', icon: 'monitor', items: 124, itemGroups: ['Network', 'Peripherals'], attributes: ['Brand', 'Model', 'Serial No.'], glAccount: GL_ACCOUNTS[2], trackSerial: true }),
  cat({ code: 'CAT-HVAC', name: 'HVAC', description: 'Heating, ventilation and air conditioning items.', icon: 'fan', items: 98, itemGroups: ['Filters', 'Motors', 'Refrigerants'], attributes: ['Capacity', 'Filter Class', 'Brand'] }),
  cat({ code: 'CAT-PPE', name: 'Safety (PPE)', description: 'Personal protective equipment and safety items.', icon: 'helmet', items: 76, itemGroups: ['Head Protection', 'Hand Protection', 'Body Protection'], attributes: ['Size', 'Standard', 'Colour'], glAccount: GL_ACCOUNTS[3], trackBatch: true }),
  cat({ code: 'CAT-CON', name: 'Consumables', description: 'General consumables and operational supplies.', icon: 'flask', items: 164, itemGroups: ['Lubricants', 'Cleaning', 'Adhesives'], attributes: ['Pack Size', 'Shelf Life'], defaultUom: 'Ltr', glAccount: GL_ACCOUNTS[4], trackBatch: true }),
  cat({ code: 'CAT-TOOL', name: 'Tools', description: 'Hand tools, power tools and maintenance tools.', icon: 'tools', items: 58, itemGroups: ['Hand Tools', 'Power Tools'], attributes: ['Brand', 'Power', 'Calibration Due'], glAccount: GL_ACCOUNTS[5], trackSerial: true }),
  cat({ code: 'CAT-GEN', name: 'General', description: 'Miscellaneous and general inventory items.', icon: 'box', items: 74, active: false, itemGroups: ['Miscellaneous'], attributes: ['Remarks'] }),
  cat({ code: 'CAT-LUB', name: 'Lubricants', description: 'Oils, greases and hydraulic fluids.', icon: 'drop', items: 42, parent: 'CAT-CON', itemGroups: ['Oils', 'Greases'], attributes: ['Grade', 'Viscosity'], defaultUom: 'Ltr', glAccount: GL_ACCOUNTS[4], trackBatch: true }),
  cat({ code: 'CAT-CLN', name: 'Cleaning', description: 'Cleaning chemicals, sprays and janitorial supplies.', icon: 'spray', items: 36, parent: 'CAT-CON', itemGroups: ['Chemicals', 'Janitorial'], attributes: ['Pack Size'], glAccount: GL_ACCOUNTS[4] }),
  cat({ code: 'CAT-LGT', name: 'Lighting', description: 'Lamps, luminaires and lighting accessories.', icon: 'bulb', items: 54, parent: 'CAT-ELE', itemGroups: ['LED', 'Fittings'], attributes: ['Wattage', 'Colour Temp.'], glAccount: GL_ACCOUNTS[1] }),
  cat({ code: 'CAT-UTL', name: 'Utilities', description: 'Water treatment and utility consumables.', icon: 'drop', items: 28, itemGroups: ['Water Filters'], attributes: ['Micron Rating'] })
];

/** Sample catalog categories (item category name used by the catalog → category code). */
const CATALOG_CAT: Record<string, string> = { Mechanical: 'CAT-MEC', Electrical: 'CAT-ELE', HVAC: 'CAT-HVAC', 'Safety (PPE)': 'CAT-PPE', Consumables: 'CAT-CON', Cleaning: 'CAT-CLN', Utilities: 'CAT-UTL', Chemicals: 'CAT-CHM' };

const CHEMICALS: Category = cat({ code: 'CAT-CHM', name: 'Chemicals', description: 'Coolants, solvents and treatment chemicals.', icon: 'flask', items: 1, itemGroups: ['Coolants', 'Solvents'], defaultUom: 'Ltr' });

/** Categories of the shared sample catalog, with item counts and alert counts taken from the catalog (api mode: empty). */
export const SEED_CATEGORIES: Category[] = mockOnly(
  () => [...BASE_CATEGORIES, CHEMICALS]
    .filter((c) => Object.values(CATALOG_CAT).includes(c.code))
    .map((c) => {
      const mine = SAMPLE_INV_ITEMS.filter((i) => CATALOG_CAT[i.category] === c.code);
      const low = mine.filter((i) => sampleItemStock(i) <= i.reorderLevel).length;
      return { ...c, parent: '', items: mine.length, inactiveItems: 0, minStockAlerts: Math.min(low, 1), reorderItems: low, itemGroups: [...new Set(mine.map((i) => i.group))] };
    }),
  [],
);


/** Items of the shared catalog that belong to a category. */
export function assignedItems(c: Category): AssignedItem[] {
  return SAMPLE_INV_ITEMS.filter((i) => CATALOG_CAT[i.category] === c.code).map((i) => ({
    code: i.code, name: i.name, uom: i.uom, stock: sampleItemStock(i), reorderLevel: i.reorderLevel, active: true,
  }));
}
