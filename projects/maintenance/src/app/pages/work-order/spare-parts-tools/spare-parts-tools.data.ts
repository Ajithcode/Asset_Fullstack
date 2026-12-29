/** Seed data for the Spare Parts / Tools page of a work order of the shared dataset (design: Asset360 Spare Parts Work Order Dashboard). */
import { SAMPLE_WORK_ORDERS, mockOnly, sampleAsset, sampleAssetLocation, sampleDay } from 'shared-ui';

export type ItemCategory = 'Spare Part' | 'Tool';
export type Reservation = 'Reserved' | 'Not Reserved';
export type ReturnStatus = 'N/A' | 'Pending' | 'Returned';
export type StockStatus = 'In Stock' | 'Low Stock' | 'Out of Stock';

export interface PartItem {
  code: string;
  description: string;
  category: ItemCategory;
  /** Quantity available in the selected warehouse */
  stock: number;
  /** Minimum stock level; below it the item is low */
  min: number;
  unit: string;
  qtyPlanned: number;
  qtyIssued: number;
  unitCost: number;
  warehouse: string;
  reservation: Reservation;
  returnStatus: ReturnStatus;
}

export interface CatalogItem {
  code: string;
  description: string;
  category: ItemCategory;
  stock: number;
  min: number;
  unit: string;
  unitCost: number;
  warehouse: string;
  /** api mode: the Maintenance service spare part behind this catalog entry */
  apiId?: string;
  supplier?: string;
  assetId?: string;
  assetName?: string;
}

export interface HistoryEntry {
  at: string;
  by: string;
  text: string;
}

export interface DocItem {
  name: string;
  type: string;
  size: string;
  by: string;
  at: string;
}

/** The work order shown: an open work order on a fire pump of the shared register (falls back to the first in-progress one). */
const WO_SRC = SAMPLE_WORK_ORDERS.find((w) => w.status === 'In Progress' && sampleAsset(w.assetTag)?.type === 'Fire Pump')
  ?? SAMPLE_WORK_ORDERS.find((w) => w.status === 'In Progress') ?? SAMPLE_WORK_ORDERS[0];
const WO_ASSET = sampleAsset(WO_SRC?.assetTag ?? '');
const at = (offset: number, time: string) => `${new Date(sampleDay(offset) + 'T00:00:00').toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })}, ${time}`;

export const WO = mockOnly(
  () => ({
    no: WO_SRC.code,
    workType: WO_SRC.kind,
    asset: WO_SRC.assetTag,
    assetName: WO_ASSET ? WO_ASSET.name : '',
    location: WO_ASSET ? sampleAssetLocation(WO_ASSET) : '',
    priority: WO_SRC.priority,
    status: WO_SRC.status,
    assignedTo: WO_SRC.assignee,
    scheduled: at(0, '09:00'),
    dueDate: at(0, '17:00'),
    description: WO_SRC.title,
    progress: 65,
    plan: 'PM-PLAN-001',
    planType: WO_SRC.kind,
    laborHours: 6.5,
    laborRate: 3800,
    otherCost: 5200,
  }),
  { no: '', workType: '', asset: '', assetName: '', location: '', priority: '', status: '', assignedTo: '', scheduled: '', dueDate: '', description: '', progress: 0, plan: '', planType: '', laborHours: 0, laborRate: 0, otherCost: 0 },
);

export const STATUSES = ['Open', 'In Progress', 'On Hold', 'Completed'];
export const WAREHOUSES = ['Main Store - Riverside', 'Tool Crib - Riverside', 'Main Store - Bhiwandi', 'Site Store - Bengaluru'];
export const CATEGORIES: ItemCategory[] = ['Spare Part', 'Tool'];

export const SEED_ITEMS: PartItem[] = mockOnly(() => [
  { code: 'SP-IMP-001', description: 'Impeller – SS316 (Ø200 mm)', category: 'Spare Part', stock: 4, min: 2, unit: 'pcs', qtyPlanned: 1, qtyIssued: 1, unitCost: 27500, warehouse: 'Main Store - Riverside', reservation: 'Reserved', returnStatus: 'N/A' },
  { code: 'SP-SEAL-045', description: 'Mechanical Seal Kit (Type 21)', category: 'Spare Part', stock: 8, min: 3, unit: 'pcs', qtyPlanned: 1, qtyIssued: 1, unitCost: 10500, warehouse: 'Main Store - Riverside', reservation: 'Reserved', returnStatus: 'N/A' },
  { code: 'SP-BRG-6207', description: 'Bearing 6207 (C3)', category: 'Spare Part', stock: 2, min: 4, unit: 'pcs', qtyPlanned: 2, qtyIssued: 2, unitCost: 4000, warehouse: 'Main Store - Riverside', reservation: 'Reserved', returnStatus: 'N/A' },
  { code: 'SP-GSK-003', description: 'Gasket Set – Pump (Complete)', category: 'Spare Part', stock: 15, min: 5, unit: 'sets', qtyPlanned: 1, qtyIssued: 1, unitCost: 1500, warehouse: 'Main Store - Riverside', reservation: 'Reserved', returnStatus: 'N/A' },
  { code: 'TL-TORQ-001', description: 'Torque Wrench (40–200 Nm)', category: 'Tool', stock: 3, min: 1, unit: 'nos', qtyPlanned: 1, qtyIssued: 1, unitCost: 10000, warehouse: 'Tool Crib - Riverside', reservation: 'Reserved', returnStatus: 'Returned' },
  { code: 'TL-PULL-002', description: 'Bearing Puller – 3 Jaw (8")', category: 'Tool', stock: 1, min: 2, unit: 'no', qtyPlanned: 1, qtyIssued: 1, unitCost: 7000, warehouse: 'Tool Crib - Riverside', reservation: 'Reserved', returnStatus: 'Returned' }
], [] as PartItem[]);

/** Items that can be added by Add Item or by scanning their code (api mode: the spare parts of the Maintenance service instead) */
export const CATALOG: CatalogItem[] = mockOnly(() => [
  ...SEED_ITEMS.map(({ code, description, category, stock, min, unit, unitCost, warehouse }) => ({ code, description, category, stock, min, unit, unitCost, warehouse })),
  { code: 'SP-ORG-110', description: 'O-Ring Kit – Viton (110 pcs)', category: 'Spare Part', stock: 12, min: 4, unit: 'kits', unitCost: 2100, warehouse: 'Main Store - Riverside' },
  { code: 'SP-CPL-028', description: 'Coupling Insert – Jaw Type (L-100)', category: 'Spare Part', stock: 0, min: 2, unit: 'pcs', unitCost: 3100, warehouse: 'Main Store - Riverside' },
  { code: 'SP-LUB-220', description: 'Bearing Grease – EP2 (400 g)', category: 'Spare Part', stock: 24, min: 6, unit: 'tubes', unitCost: 850, warehouse: 'Main Store - Riverside' },
  { code: 'TL-ALGN-005', description: 'Laser Shaft Alignment Kit', category: 'Tool', stock: 1, min: 1, unit: 'no', unitCost: 13000, warehouse: 'Tool Crib - Riverside' },
  { code: 'TL-VIB-003', description: 'Vibration Analyzer (Handheld)', category: 'Tool', stock: 2, min: 1, unit: 'nos', unitCost: 8400, warehouse: 'Tool Crib - Riverside' }
] as CatalogItem[], [] as CatalogItem[]);

/** Stock per warehouse used by Check Availability */
export const WAREHOUSE_STOCK: Record<string, Record<string, number>> = mockOnly(() => ({
  'SP-IMP-001': { 'Main Store - Riverside': 4, 'Main Store - Bhiwandi': 2, 'Site Store - Bengaluru': 0 },
  'SP-SEAL-045': { 'Main Store - Riverside': 8, 'Main Store - Bhiwandi': 5, 'Site Store - Bengaluru': 1 },
  'SP-BRG-6207': { 'Main Store - Riverside': 2, 'Main Store - Bhiwandi': 6, 'Site Store - Bengaluru': 3 },
  'SP-GSK-003': { 'Main Store - Riverside': 15, 'Main Store - Bhiwandi': 4, 'Site Store - Bengaluru': 2 },
  'TL-TORQ-001': { 'Tool Crib - Riverside': 3, 'Main Store - Bhiwandi': 1 },
  'TL-PULL-002': { 'Tool Crib - Riverside': 1, 'Main Store - Bhiwandi': 2 }
}) as Record<string, Record<string, number>>, {});

export const SEED_DOCS: DocItem[] = mockOnly(() => [
  { name: 'Asset_Datasheet.pdf', type: 'Datasheet', size: '1.2 MB', by: 'Isha Verma', at: at(-1, '16:40') },
  { name: 'Seal_Replacement_SOP.pdf', type: 'SOP', size: '860 KB', by: WO.assignedTo, at: at(0, '08:50') },
  { name: 'Wear_Photo.jpg', type: 'Photo', size: '2.4 MB', by: WO.assignedTo, at: at(0, '10:15') }
], [] as DocItem[]);

export const SEED_HISTORY: HistoryEntry[] = mockOnly(() => [
  { at: at(0, '11:20'), by: WO.assignedTo, text: 'Issued 6 items from Main Store - Riverside and Tool Crib - Riverside.' },
  { at: at(0, '09:05'), by: 'Store Keeper', text: `Reserved 6 items for ${WO.no}.` },
  { at: at(0, '08:40'), by: WO.assignedTo, text: 'Work started. Status changed to In Progress.' },
  { at: at(-1, '16:30'), by: 'Isha Verma', text: `Work order created and assigned to ${WO.assignedTo}.` }
], [] as HistoryEntry[]);
