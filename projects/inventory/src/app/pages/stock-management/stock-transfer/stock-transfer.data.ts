import { DocFile, LOCATIONS, WorkflowStage } from '../stock-receipt/stock-doc';
import { rdIso } from 'shared-ui';

export interface TransferLine {
  code: string;
  name: string;
  spec: string;
  uom: string;
  qty: number;
  remarks: string;
}

export type TransferStatus = 'Draft' | 'Pending Approval' | 'Approved';

export interface TransferDoc {
  /** Server id once saved (api mode) */
  id?: string;
  no: string;
  date: string;
  from: string;
  to: string;
  type: string;
  reference: string;
  remarks: string;
  lines: TransferLine[];
  files: DocFile[];
  status: TransferStatus;
}

export interface TransferSettings {
  requireApproval: boolean;
  showAvailableTo: boolean;
  defaultType: string;
}

export const TRANSFER_TYPES = ['Internal Transfer', 'Inter-Warehouse Transfer', 'Site Transfer', 'Return to Main Store'];

/** Warehouses and their stores, as "From / To Warehouse/Store" options */
export const TRANSFER_POINTS: string[] = LOCATIONS.flatMap((w) => [w.name, ...w.stores.map((s) => s.name)]);

export const WORKFLOW: WorkflowStage[] = [
  { label: 'Created', role: 'Requester' },
  { label: 'Pending', role: 'Approver' },
  { label: 'Approved', role: 'Manager' }
];

/** Stock on hand at a location; other combinations get a stable generated level */
export const SEED_STOCK: Record<string, number> = {
  'WH-01 – Central Warehouse|SP-000184': 200,
  'WH-01 – Central Warehouse|CS-000321': 80,
  'WH-01 – Central Warehouse|SP-000186': 40,
  'ST-01 – Spare Parts Store|SP-000184': 120,
  'ST-01 – Spare Parts Store|CS-000321': 60,
  'ST-01 – Spare Parts Store|SP-000186': 30
};

export const SEED_DOC: TransferDoc = {
  no: 'ST-000184',
  date: rdIso('2026-11-27'),
  from: 'WH-01 – Central Warehouse',
  to: 'ST-01 – Spare Parts Store',
  type: 'Internal Transfer',
  reference: 'PO-004392',
  remarks: 'Stock transfer for maintenance team',
  lines: [
    { code: 'SP-000184', name: 'Ball Bearing 6205', spec: 'Deep groove, 25 mm (ID) × 52 mm (OD)', uom: 'Nos', qty: 50, remarks: 'For maintenance' },
    { code: 'CS-000321', name: 'Engine Oil 5L', spec: 'SAE 15W-40, 5 Liter', uom: 'Ltr', qty: 20, remarks: 'Urgent' },
    { code: 'SP-000186', name: 'Air Filter AF-200', spec: 'For HVAC units', uom: 'Nos', qty: 10, remarks: 'As per plan' }
  ],
  files: [],
  status: 'Draft'
};

export const DEFAULT_SETTINGS: TransferSettings = { requireApproval: true, showAvailableTo: true, defaultType: 'Internal Transfer' };

/** Earlier transfer numbers (for the next number) */
export const USED_NUMBERS = ['ST-000181', 'ST-000182', 'ST-000183', 'ST-000184'];
