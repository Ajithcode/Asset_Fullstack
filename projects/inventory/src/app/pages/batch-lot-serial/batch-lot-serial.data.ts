import { rdIso, rdStamp } from 'shared-ui';
import { mockOnly } from 'shared-ui';
/** Seed data for the Batch / Lot / Serial Number screen (figures from the design). */

export type BatchStatus = 'Active' | 'Near Expiry' | 'Expired';
export type SerialStatus = 'In Stock' | 'Issued' | 'Reserved' | 'Scrapped';

export interface ItemInfo {
  code: string;
  category: string;
  tracking: string;
  uom: string;
  /** Prefix used for generated serial numbers, e.g. BB6205 */
  serialPrefix: string;
}

export interface Batch {
  id: string;
  /** Server id (api mode); id is the batch / lot number */
  dbId?: string;
  itemCode: string;
  /** Dates are yyyy-mm-dd */
  mfg: string;
  exp: string;
  received: number;
  /** In stock and free */
  available: number;
  /** In stock but held for a reservation; issued = received − available − reserved */
  reserved: number;
  supplier: string;
  po: string;
}

export interface Serial {
  /** Server id (api mode) */
  dbId?: string;
  serial: string;
  batchId: string;
  status: SerialStatus;
  location: string;
  linkedTo: string;
  /** yyyy-mm-dd */
  warranty: string;
}

export interface TraceCounts {
  issues: number;
  workOrders: number;
  assetUsage: number;
}

export interface HistoryEvent {
  itemCode: string;
  when: string;
  event: string;
  reference: string;
  batchId: string;
  qty: number;
}

/** Statuses are computed against this date */
export const TODAY = rdIso('2026-11-27');

export const CATEGORIES = ['Mechanical Spares', 'Electrical Spares', 'HVAC Spares', 'Consumables', 'Chemicals', 'Safety (PPE)', 'Cleaning', 'Utilities'];
export const TRACKING_METHODS = ['Batch / Lot / Serial', 'Batch / Lot', 'Serial Only'];
export const UOMS = ['Nos', 'Ltr', 'Box', 'Meter', 'Kg', 'Set'];
export const SUPPLIERS = ['Apex Industrial Supplies', 'Orion Electricals', 'Summit Service Partners', 'Greenfield Lubricants', 'Northwind Equipment Co.'];
export const SERIAL_STATUSES: SerialStatus[] = ['In Stock', 'Issued', 'Reserved', 'Scrapped'];
export const BINS = ['WH-01 / BIN-A11', 'WH-01 / BIN-A12', 'WH-01 / BIN-A13', 'WH-02 / BIN-B11'];

export const ITEM_INFO: ItemInfo[] = mockOnly(() => [
  { code: 'SP-000184', category: 'Mechanical Spares', tracking: 'Batch / Lot / Serial', uom: 'Nos', serialPrefix: 'BB6205' },
  { code: 'CS-000321', category: 'Consumables', tracking: 'Batch / Lot', uom: 'Ltr', serialPrefix: 'EO5L' },
  { code: 'SP-000186', category: 'HVAC Spares', tracking: 'Batch / Lot / Serial', uom: 'Nos', serialPrefix: 'AF200' },
  { code: 'CH-000077', category: 'Chemicals', tracking: 'Batch / Lot', uom: 'Ltr', serialPrefix: 'CL20' }
], []);

export const BATCHES: Batch[] = mockOnly(() => [
  { id: 'LOT-2026-001', itemCode: 'SP-000184', mfg: rdIso('2026-09-15'), exp: rdIso('2028-09-15'), received: 100, available: 80, reserved: 10, supplier: 'Apex Industrial Supplies', po: 'PO-001256' },
  { id: 'LOT-2026-002', itemCode: 'SP-000184', mfg: rdIso('2026-10-10'), exp: rdIso('2028-10-10'), received: 50, available: 50, reserved: 0, supplier: 'Orion Electricals', po: 'PO-001278' },
  { id: 'LOT-2026-003', itemCode: 'SP-000184', mfg: rdIso('2026-11-01'), exp: rdIso('2027-11-01'), received: 200, available: 120, reserved: 10, supplier: 'Summit Service Partners', po: 'PO-001345' },
  { id: 'LOT-2025-118', itemCode: 'CS-000321', mfg: rdIso('2024-11-15'), exp: rdIso('2026-11-15'), received: 40, available: 12, reserved: 0, supplier: 'Greenfield Lubricants', po: 'PO-000984' },
  { id: 'LOT-2026-004', itemCode: 'CS-000321', mfg: rdIso('2026-08-20'), exp: rdIso('2029-08-20'), received: 60, available: 45, reserved: 5, supplier: 'Greenfield Lubricants', po: 'PO-001199' },
  { id: 'LOT-2026-005', itemCode: 'SP-000186', mfg: rdIso('2026-07-05'), exp: rdIso('2029-07-05'), received: 30, available: 22, reserved: 4, supplier: 'Northwind Equipment Co.', po: 'PO-001150' },
  { id: 'LOT-2026-006', itemCode: 'CH-000077', mfg: rdIso('2026-02-12'), exp: rdIso('2027-05-12'), received: 20, available: 14, reserved: 0, supplier: 'Orion Electricals', po: 'PO-001034' }
], []);

/** Serials that differ from the generated defaults (first rows of the design) */
export const SERIAL_LINKS: Record<string, string> = {
  'BB6205-001-0003': 'WO-0003',
  'BB6205-001-0004': 'PR-000789'
};

export const TRACE_COUNTS: Record<string, TraceCounts> = {
  'SP-000184': { issues: 12, workOrders: 5, assetUsage: 8 },
  'CS-000321': { issues: 9, workOrders: 4, assetUsage: 6 },
  'SP-000186': { issues: 3, workOrders: 2, assetUsage: 2 },
  'CH-000077': { issues: 2, workOrders: 1, assetUsage: 1 }
};

export const HISTORY: HistoryEvent[] = [
  { itemCode: 'SP-000184', when: rdStamp('26 Nov 2026, 15:20'), event: 'Issued to work order', reference: 'WO-0003', batchId: 'LOT-2026-001', qty: 6 },
  { itemCode: 'SP-000184', when: rdStamp('24 Nov 2026, 11:05'), event: 'Reserved for plant shutdown', reference: 'PR-000789', batchId: 'LOT-2026-001', qty: 10 },
  { itemCode: 'SP-000184', when: rdStamp('18 Nov 2026, 09:40'), event: 'Issued to work order', reference: 'WO-0003', batchId: 'LOT-2026-003', qty: 40 },
  { itemCode: 'SP-000184', when: rdStamp('12 Nov 2026, 14:10'), event: 'Installed on asset', reference: 'AST-0012 / Fan bearing', batchId: 'LOT-2026-003', qty: 4 },
  { itemCode: 'CS-000321', when: rdStamp('20 Nov 2026, 10:00'), event: 'Issued to work order', reference: 'WO-0005', batchId: 'LOT-2026-004', qty: 10 },
  { itemCode: 'SP-000186', when: rdStamp('15 Nov 2026, 13:30'), event: 'Issued to work order', reference: 'WO-0008', batchId: 'LOT-2026-005', qty: 4 }
];
