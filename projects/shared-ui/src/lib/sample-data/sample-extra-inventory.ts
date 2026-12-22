/**
 * Extra sample data for Inventory and Audit & Compliance (pass 2): item catalog, warehouses and suppliers that fit the 60 sample
 * assets of sample-data.ts. Additive; reads must go through mockOnly() / isMockMode(). Prices are in INR.
 */
import { SAMPLE_ASSETS, SAMPLE_SITES, sampleNoise } from './sample-data';

// ---------------------------------------------------------------- dates: pages written against a late-Nov-2026 "today"

const DAY = 86_400_000;
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const p2 = (n: number) => String(n).padStart(2, '0');
/** The day the hand-typed page dates were written for. Dates are shifted so that day always means "today". */
const DESIGN_TODAY = Date.UTC(2026, 10, 27);
const TODAY_UTC = (() => {
  const n = new Date();
  return Date.UTC(n.getFullYear(), n.getMonth(), n.getDate());
})();
const SHIFT_DAYS = Math.round((TODAY_UTC - DESIGN_TODAY) / DAY);

function shifted(utc: number): Date {
  return new Date(utc + SHIFT_DAYS * DAY);
}

/** 'YYYY-MM-DD' (or 'YYYY-MM-DDTHH:MM') written for the design day, moved so the design day is today. */
export function rdIso(s: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})(.*)$/.exec(s);
  if (!m) return s;
  const d = shifted(Date.UTC(+m[1], +m[2] - 1, +m[3]));
  return `${d.getUTCFullYear()}-${p2(d.getUTCMonth() + 1)}-${p2(d.getUTCDate())}${m[4]}`;
}

/** '26 Nov 2026' written for the design day, moved so the design day is today. */
export function rdLabel(s: string): string {
  const m = /^(\d{1,2}) ([A-Za-z]{3}) (\d{4})$/.exec(s);
  const mi = m ? MON.indexOf(m[2]) : -1;
  if (!m || mi < 0) return s;
  const d = shifted(Date.UTC(+m[3], mi, +m[1]));
  return `${p2(d.getUTCDate())} ${MON[d.getUTCMonth()]} ${d.getUTCFullYear()}`;
}

// ---------------------------------------------------------------- warehouses

export interface SampleWarehouse {
  code: string;
  name: string;
  siteName: string;
  city: string;
  inCharge: string;
}

/** One store per sample site. */
export const SAMPLE_WAREHOUSES: SampleWarehouse[] = [
  { code: 'WH-01', name: 'Central Warehouse', siteName: SAMPLE_SITES[1].name, city: SAMPLE_SITES[1].city, inCharge: 'Vikram Joshi' },
  { code: 'WH-02', name: 'Riverside Plant Store', siteName: SAMPLE_SITES[0].name, city: SAMPLE_SITES[0].city, inCharge: 'Rohan Desai' },
  { code: 'WH-03', name: 'Tech Park Store', siteName: SAMPLE_SITES[2].name, city: SAMPLE_SITES[2].city, inCharge: 'Ananya Rao' },
];

/** "WH-01 – Central Warehouse" */
export const warehouseLabel = (w: SampleWarehouse) => `${w.code} – ${w.name}`;

// ---------------------------------------------------------------- suppliers (external companies, India, fictional)

export interface SampleSupplier {
  code: string;
  name: string;
  /** Supplier category (Inventory > Supplier). */
  category: string;
  contact: string;
  phone: string;
  email: string;
  address: string;
  city: string;
  /** Tax id in GSTIN format (fictional). */
  gstin: string;
}

export const SAMPLE_SUPPLIER_LIST: SampleSupplier[] = [
  { code: 'SUP-0001', name: 'Apex Industrial Supplies', category: 'Mechanical Spares', contact: 'Ramesh Nambiar', phone: '+91 20 4100 2201', email: 'sales@apex-industrial.example', address: 'Plot 14, Bhosari MIDC, Pune 411026', city: 'Pune', gstin: '27AAAPA1234B1Z5' },
  { code: 'SUP-0002', name: 'Orion Electricals', category: 'Electrical Spares', contact: 'Sunita Deshpande', phone: '+91 80 4110 3302', email: 'orders@orion-electricals.example', address: '22 Peenya Industrial Area, Bengaluru 560058', city: 'Bengaluru', gstin: '29AAACO5678C1Z2' },
  { code: 'SUP-0003', name: 'Northwind Equipment Co.', category: 'HVAC Spares', contact: 'Manoj Kulkarni', phone: '+91 22 4120 4403', email: 'info@northwind-equipment.example', address: 'Unit 7, Kalher Industrial Estate, Bhiwandi 421302', city: 'Bhiwandi', gstin: '27AAACN9012D1Z8' },
  { code: 'SUP-0004', name: 'Summit Service Partners', category: 'Tools & Equipment', contact: 'Pallavi Joshi', phone: '+91 20 4130 5504', email: 'support@summit-service.example', address: '5th Floor, Baner Road, Pune 411045', city: 'Pune', gstin: '27AAACS3456E1Z1' },
  { code: 'SUP-0005', name: 'Greenfield Lubricants', category: 'Chemicals & Fluids', contact: 'Anil Bhatt', phone: '+91 22 4140 6605', email: 'sales@greenfield-lubricants.example', address: 'Gala 3, Vashind Road, Bhiwandi 421302', city: 'Bhiwandi', gstin: '27AAACG7890F1Z4' },
  { code: 'SUP-0006', name: 'SafeGuard Industrial Safety', category: 'PPE & Safety', contact: 'Farah Sheikh', phone: '+91 80 4150 7706', email: 'hello@safeguard-safety.example', address: '18 Whitefield Main Road, Bengaluru 560066', city: 'Bengaluru', gstin: '29AAACS2468G1Z7' },
  { code: 'SUP-0007', name: 'PowerCell Batteries', category: 'Electrical Spares', contact: 'Deepak Menon', phone: '+91 20 4160 8807', email: 'orders@powercell-batteries.example', address: 'Sector 10, Chakan MIDC, Pune 410501', city: 'Pune', gstin: '27AAACP1357H1Z0' },
  { code: 'SUP-0008', name: 'CleanWorks Supplies', category: 'Cleaning Supplies', contact: 'Kavita Rane', phone: '+91 22 4170 9908', email: 'sales@cleanworks-supplies.example', address: 'Shop 4, Mankoli Naka, Bhiwandi 421302', city: 'Bhiwandi', gstin: '27AAACC8642J1Z3' },
];

const SUPPLIER_BY_CATEGORY: Record<string, string> = {
  Mechanical: 'Apex Industrial Supplies',
  Electrical: 'Orion Electricals',
  HVAC: 'Northwind Equipment Co.',
  Chemicals: 'Greenfield Lubricants',
  Consumables: 'Greenfield Lubricants',
  'Safety (PPE)': 'SafeGuard Industrial Safety',
  Cleaning: 'CleanWorks Supplies',
  Utilities: 'Summit Service Partners',
};

// ---------------------------------------------------------------- item catalog

export type SampleItemType = 'Spare Part' | 'Consumable';

export interface SampleInvItem {
  code: string;
  name: string;
  spec: string;
  uom: string;
  category: string;
  type: SampleItemType;
  /** Item group (Item Master). */
  group: string;
  brand: string;
  /** Unit cost in INR. */
  unitCost: number;
  reorderLevel: number;
  reorderQty: number;
  leadDays: number;
  supplier: string;
  /** Asset type keys (SAMPLE_TYPES) the part fits; empty for general stores. */
  fits: string[];
  /** On hand per warehouse, in SAMPLE_WAREHOUSES order. */
  stock: [number, number, number];
}

// code, name, spec, uom, category, type, group, brand, unitCost, reorderLevel, leadDays, fits
type ItemRow = [string, string, string, string, string, SampleItemType, string, string, number, number, number, string[]];
const SP: SampleItemType = 'Spare Part';
const CS: SampleItemType = 'Consumable';

const ITEM_ROWS: ItemRow[] = [
  ['SP-000184', 'Ball Bearing 6205', 'Deep groove, 25 mm (ID) × 52 mm (OD)', 'Nos', 'Mechanical', SP, 'Bearings', 'Meridian', 240, 100, 7, ['gen', 'chl', 'ahu', 'flt']],
  ['CS-000321', 'Engine Oil 5L', 'SAE 15W-40, 5 Liter', 'Ltr', 'Consumables', CS, 'Lubricants', 'Greenfield', 1850, 20, 7, ['gen', 'flt']],
  ['SP-000186', 'Air Filter AF-200', 'For HVAC units', 'Nos', 'HVAC', SP, 'Filters', 'Vertex', 1250, 30, 10, ['ahu', 'chl', 'ac']],
  ['CS-000322', 'Nitrile Gloves (Box)', 'Powder-free, Size L (100 pcs)', 'Box', 'Safety (PPE)', CS, 'Body Protection', 'SafeGuard', 480, 40, 5, []],
  ['SP-000187', 'V-Belt A42', 'Industrial V-Belt, A42', 'Nos', 'Mechanical', SP, 'Bearings', 'Meridian', 380, 15, 7, ['ahu', 'chl']],
  ['FL-000144', 'Fuel Filter FF-120', 'For Diesel Engines', 'Nos', 'Mechanical', SP, 'Filters', 'Meridian', 760, 20, 7, ['gen']],
  ['CH-000077', 'Coolant 20L', 'Pre-mixed, Long Life', 'Ltr', 'Chemicals', CS, 'Lubricants', 'Greenfield', 2600, 10, 10, ['gen', 'chl']],
  ['CS-000323', 'Cleaning Spray (500 ml)', 'Multi-surface degreaser', 'Nos', 'Cleaning', CS, 'Lubricants', 'CleanWorks', 340, 40, 5, []],
  ['SP-000188', 'Fuse 10A (HRC)', 'HRC cartridge fuse, 10 A', 'Nos', 'Electrical', SP, 'Fuses', 'Altair', 55, 50, 5, ['ups', 'trf', 'ac']],
  ['CS-000324', 'Water Filter Cartridge', '10 inch, 5 micron', 'Nos', 'Utilities', CS, 'Filters', 'Summit', 620, 20, 7, ['chl']],
  ['SP-000190', 'Cable 4C x 2.5 mm²', 'Copper, armoured', 'Meter', 'Electrical', SP, 'Cables', 'Altair', 210, 300, 7, ['gen', 'trf', 'ups']],
  ['SP-000191', 'Fan Motor 0.5 HP', 'For AHU / FCU', 'Nos', 'HVAC', SP, 'Filters', 'Vertex', 6800, 4, 14, ['ahu', 'ac']],
  ['CS-000325', 'Reflective Vest', 'Hi-vis, Class 2', 'Nos', 'Safety (PPE)', CS, 'Body Protection', 'SafeGuard', 220, 40, 5, []],
  ['SP-000192', 'Generator Oil Filter', 'Spin-on, 250/500 kVA sets', 'Nos', 'Mechanical', SP, 'Filters', 'Meridian', 850, 12, 7, ['gen']],
  ['SP-000193', 'Starter Battery 12V 100Ah', 'Maintenance-free, for generator sets', 'Nos', 'Electrical', SP, 'Fuses', 'PowerCell', 9800, 4, 10, ['gen']],
  ['SP-000194', 'Chiller Compressor Contactor', '3-pole, 80 A', 'Nos', 'Electrical', SP, 'Fuses', 'Vertex', 4200, 3, 14, ['chl']],
  ['SP-000195', 'AHU Pre-filter G4', '592 × 592 × 48 mm', 'Nos', 'HVAC', SP, 'Filters', 'Vertex', 950, 24, 10, ['ahu']],
  ['SP-000196', 'UPS Battery 12V 9Ah', 'VRLA, for 60/100 kVA UPS strings', 'Nos', 'Electrical', SP, 'Fuses', 'PowerCell', 1650, 32, 10, ['ups']],
  ['SP-000197', 'UPS Cooling Fan 120 mm', '24 V DC axial fan', 'Nos', 'Electrical', SP, 'Fuses', 'Altair', 1100, 6, 10, ['ups']],
  ['SP-000198', 'Forklift Battery Cell 2V', 'Traction cell, 400 Ah', 'Nos', 'Electrical', SP, 'Fuses', 'PowerCell', 14500, 6, 21, ['flt']],
  ['SP-000199', 'Hydraulic Hose 1/2 in', 'High pressure, 1.5 m', 'Nos', 'Mechanical', SP, 'Bearings', 'Ironclad', 2300, 6, 10, ['flt', 'pjk']],
  ['SP-000200', 'Polyurethane Wheel 80 mm', 'For electric pallet jacks', 'Nos', 'Mechanical', SP, 'Bearings', 'Ironclad', 1400, 8, 10, ['pjk']],
  ['SP-000201', 'Caster Wheel 150 mm', 'Swivel with brake, for trolleys', 'Nos', 'Mechanical', SP, 'Bearings', 'Ironclad', 780, 20, 7, ['trl']],
  ['SP-000202', 'Fire Pump Mechanical Seal', 'For NK-150 end-suction pumps', 'Nos', 'Mechanical', SP, 'Bearings', 'Flameguard', 6200, 2, 21, ['fpm']],
  ['SP-000203', 'Smoke Detector', 'Addressable optical detector', 'Nos', 'Electrical', SP, 'Fuses', 'Flameguard', 1350, 12, 10, ['fap']],
  ['SP-000204', 'Alarm Panel Backup Battery', '12V 7Ah sealed lead acid', 'Nos', 'Electrical', SP, 'Fuses', 'PowerCell', 900, 8, 7, ['fap']],
  ['SP-000205', 'CCTV Dome Lens 2.8 mm', 'Varifocal, 4 MP', 'Nos', 'Electrical', SP, 'Lighting', 'Sentinel', 2100, 4, 14, ['cdm', 'cbl']],
  ['SP-000206', 'Camera Power Adapter 12V', '12 V DC, 2 A', 'Nos', 'Electrical', SP, 'Cables', 'Sentinel', 450, 10, 7, ['cdm', 'cbl']],
  ['SP-000207', 'Transformer Silica Gel Breather', 'For oil-type distribution transformers', 'Nos', 'Electrical', SP, 'Fuses', 'Meridian', 1950, 3, 14, ['trf']],
  ['CH-000078', 'Transformer Oil 20L', 'Mineral insulating oil', 'Ltr', 'Chemicals', CS, 'Lubricants', 'Greenfield', 3600, 5, 14, ['trf']],
  ['SP-000208', 'Split AC Capacitor 35 µF', 'Run capacitor, 440 V', 'Nos', 'HVAC', SP, 'Fuses', 'Vertex', 520, 10, 7, ['ac']],
  ['SP-000209', 'Refrigerant R-134a (13.6 kg)', 'Cylinder, for chillers', 'Nos', 'Chemicals', CS, 'Lubricants', 'Northwind', 7500, 4, 14, ['chl', 'ac']],
  ['SP-000210', 'MC4 Connector Pair', 'Solar DC connector, IP67', 'Nos', 'Electrical', SP, 'Cables', 'Helios', 120, 40, 7, ['sol']],
  ['SP-000211', 'Laptop Battery Pack 14 in', '3-cell Li-ion', 'Nos', 'Electrical', SP, 'Fuses', 'Quanta', 4600, 4, 10, ['lap']],
  ['SP-000212', 'Laptop Charger 65 W', 'USB-C power adapter', 'Nos', 'Electrical', SP, 'Cables', 'Quanta', 1850, 6, 7, ['lap']],
  ['CS-000326', 'Grease EP2', 'Lithium complex, 1 kg cartridge', 'Kg', 'Consumables', CS, 'Lubricants', 'Greenfield', 420, 20, 7, ['gen', 'flt', 'pjk']],
  ['CS-000327', 'Safety Goggles', 'Anti-fog, polycarbonate', 'Nos', 'Safety (PPE)', CS, 'Head Protection', 'SafeGuard', 260, 30, 5, []],
  ['CS-000328', 'Shop Towels Pack', 'Lint-free, 100 sheets', 'Box', 'Cleaning', CS, 'Lubricants', 'CleanWorks', 380, 20, 5, []],
  ['CS-000329', 'Cable Ties 200 mm', 'Nylon, pack of 100', 'Box', 'Electrical', CS, 'Cables', 'Altair', 95, 40, 5, []],
  ['CS-000330', 'Hand Cleaner 1L', 'Industrial hand wash', 'Ltr', 'Cleaning', CS, 'Lubricants', 'CleanWorks', 240, 15, 5, []],
  ['CS-000331', 'Hydraulic Oil 20L', 'ISO VG 46', 'Ltr', 'Consumables', CS, 'Lubricants', 'Greenfield', 3200, 6, 7, ['flt', 'pjk']],
  ['CS-000332', 'Distilled Water 5L', 'For batteries', 'Ltr', 'Utilities', CS, 'Lubricants', 'Summit', 90, 30, 5, ['ups', 'flt']],
];

export const SAMPLE_INV_ITEMS: SampleInvItem[] = ITEM_ROWS.map((r, i): SampleInvItem => {
  const [code, name, spec, uom, category, type, group, brand, unitCost, reorderLevel, leadDays, fits] = r;
  const n = i + 1;
  // every 8th item sits below its reorder level in total, the rest are comfortably stocked
  const low = n % 8 === 5;
  const total = low ? Math.max(0, Math.floor(reorderLevel * (0.2 + sampleNoise(n, 21) * 0.5))) : Math.round(reorderLevel * (1.3 + sampleNoise(n, 22) * 2.2));
  const a = Math.round(total * 0.5);
  const b = Math.round(total * 0.35);
  return {
    code, name, spec, uom, category, type, group, brand, unitCost, reorderLevel, reorderQty: reorderLevel * 2, leadDays,
    supplier: SUPPLIER_BY_CATEGORY[category] ?? 'Apex Industrial Supplies', fits,
    stock: [a, b, total - a - b],
  };
});

export const sampleInvItem = (code: string): SampleInvItem | undefined => SAMPLE_INV_ITEMS.find((i) => i.code.toLowerCase() === code.trim().toLowerCase());
export const sampleItemStock = (it: SampleInvItem) => it.stock[0] + it.stock[1] + it.stock[2];

/** Headline inventory numbers, so every inventory page agrees. */
export const SAMPLE_INV_COUNTS = {
  items: SAMPLE_INV_ITEMS.length,
  spares: SAMPLE_INV_ITEMS.filter((i) => i.type === 'Spare Part').length,
  consumables: SAMPLE_INV_ITEMS.filter((i) => i.type === 'Consumable').length,
  belowReorder: SAMPLE_INV_ITEMS.filter((i) => sampleItemStock(i) <= i.reorderLevel).length,
  stockValue: SAMPLE_INV_ITEMS.reduce((t, i) => t + sampleItemStock(i) * i.unitCost, 0),
  suppliers: SAMPLE_SUPPLIER_LIST.length,
};

/** Asset tags that carry the part (for "used on" lists). */
export function assetsFittedBy(item: SampleInvItem): string[] {
  return SAMPLE_ASSETS.filter((a) => item.fits.includes(a.typeKey)).map((a) => a.tag);
}

/** Unit cost (INR) of a catalog item; 0 when unknown. */
export const sampleUnitCost = (code: string): number => sampleInvItem(code)?.unitCost ?? 0;

/** '27 Nov 2026, 09:40' (label with a time, written for the design day) moved so the design day is today. */
export function rdStamp(s: string): string {
  const i = s.indexOf(',');
  return i < 0 ? rdLabel(s) : rdLabel(s.slice(0, i)) + s.slice(i);
}

/** Site name of a location label such as 'Riverside Plant – Plant Room' or 'Tech Park Office - Floor 1'. */
export function siteOfLocation(loc: string | null | undefined): string {
  return (loc ?? '').split(/ [–-] |,/)[0]!.trim();
}
