import { SAMPLE_INV_ITEMS, rdIso, rdStamp, sampleUnitCost  } from 'shared-ui';
import { mockOnly } from 'shared-ui';
/** Seed data for the Stock Adjustment screen (figures from the design). */

export type AdjStatus = 'Draft' | 'Pending Approval' | 'Approved' | 'Rejected';

export interface AdjHeader {
  no: string;
  /** yyyy-mm-dd */
  date: string;
  warehouse: string;
  store: string;
  type: string;
  reason: string;
  refNo: string;
  remarks: string;
}

export interface AdjLine {
  code: string;
  name: string;
  spec: string;
  uom: string;
  systemQty: number;
  /** Signed change: negative = decrease, positive = increase */
  adjQty: number;
  unitCost: number;
  remarks: string;
}

export interface Attachment {
  name: string;
  sizeKb: number;
  /** Stored with the document (api mode) */
  id?: string;
  url?: string;
}

export interface Adjustment {
  /** Server id once saved (api mode) */
  id?: string;
  header: AdjHeader;
  items: AdjLine[];
  attachments: Attachment[];
  status: AdjStatus;
  createdAt: string;
  submittedAt?: string;
  approvedAt?: string;
}

export const WAREHOUSES = ['WH-01 – Central Warehouse', 'WH-02 – Riverside Plant Store', 'WH-03 – Tech Park Store'];
export const STORES = ['ST-01 – Spare Parts Store', 'ST-02 – Consumables Store'];
export const ADJ_TYPES = ['Quantity Adjustment', 'Value Adjustment', 'Write-off', 'Physical Count Variance'];
export const REASONS = ['Damage / Expiry', 'Physical Count Variance', 'Theft / Loss', 'Data Entry Correction', 'Obsolete Stock'];

/** On-hand quantity in the selected store, used when an item is added from the catalog */
export const SYSTEM_STOCK: Record<string, number> = mockOnly(() => Object.fromEntries(SAMPLE_INV_ITEMS.map((i) => [i.code, i.stock[0]])), {});

export const CURRENT_ADJUSTMENT: Adjustment = {
  header: {
    no: 'ADJ-000236',
    date: rdIso('2026-11-27'),
    warehouse: WAREHOUSES[0],
    store: STORES[0],
    type: 'Quantity Adjustment',
    reason: 'Damage / Expiry',
    refNo: 'PC-2026-0112',
    remarks: 'Adjustment for damaged and expired items after physical verification.'
  },
  items: [
    { code: 'SP-000184', name: 'Ball Bearing 6205', spec: 'Deep groove, 25 mm (ID) × 52 mm (OD)', uom: 'Nos', systemQty: 125, adjQty: -5, unitCost: sampleUnitCost('SP-000184'), remarks: 'Damaged items' },
    { code: 'CS-000321', name: 'Engine Oil 5L', spec: 'SAE 15W-40, 5 Liter', uom: 'Ltr', systemQty: 240, adjQty: -20, unitCost: sampleUnitCost('CS-000321'), remarks: 'Expired (shelf life)' },
    { code: 'SP-000186', name: 'Air Filter AF-200', spec: 'For HVAC units', uom: 'Nos', systemQty: 60, adjQty: 10, unitCost: sampleUnitCost('SP-000186'), remarks: 'Count variance (found)' }
  ],
  attachments: [{ name: 'Physical_Count_Sheet.pdf', sizeKb: 612 }],
  status: 'Draft',
  createdAt: rdStamp('27 Nov 2026, 09:40')
};

/** Earlier adjustments, listed in the "View history" drawer */
export const PAST_ADJUSTMENTS: Adjustment[] = mockOnly(() => [
  {
    header: { no: 'ADJ-000235', date: rdIso('2026-11-20'), warehouse: WAREHOUSES[0], store: STORES[2], type: 'Write-off', reason: 'Damage / Expiry', refNo: 'PC-2026-0109', remarks: 'Leaking coolant drums written off.' },
    items: [{ code: 'CH-000077', name: 'Coolant 20L', spec: 'Pre-mixed, Long Life', uom: 'Ltr', systemQty: 22, adjQty: -2, unitCost: sampleUnitCost('CH-000077'), remarks: 'Leaking drums' }],
    attachments: [],
    status: 'Approved',
    createdAt: rdStamp('20 Nov 2026, 11:05'),
    submittedAt: rdStamp('20 Nov 2026, 11:20'),
    approvedAt: rdStamp('21 Nov 2026, 09:10')
  },
  {
    header: { no: 'ADJ-000234', date: rdIso('2026-11-12'), warehouse: WAREHOUSES[1], store: STORES[0], type: 'Physical Count Variance', reason: 'Physical Count Variance', refNo: 'PC-2026-0104', remarks: 'Quarterly cycle count.' },
    items: [
      { code: 'SP-000188', name: 'Fuse 10A (HRC)', spec: 'HRC cartridge fuse, 10 A', uom: 'Nos', systemQty: 300, adjQty: 12, unitCost: sampleUnitCost('SP-000188'), remarks: 'Found in bin B-04' },
      { code: 'SP-000187', name: 'V-Belt A42', spec: 'Industrial V-Belt, A42', uom: 'Nos', systemQty: 40, adjQty: -3, unitCost: sampleUnitCost('SP-000187'), remarks: 'Short count' }
    ],
    attachments: [{ name: 'Cycle_Count_Q4.xlsx', sizeKb: 88 }],
    status: 'Approved',
    createdAt: rdStamp('12 Nov 2026, 15:30'),
    submittedAt: rdStamp('12 Nov 2026, 16:00'),
    approvedAt: rdStamp('13 Nov 2026, 10:45')
  },
  {
    header: { no: 'ADJ-000233', date: rdIso('2026-11-05'), warehouse: WAREHOUSES[2], store: STORES[0], type: 'Quantity Adjustment', reason: 'Data Entry Correction', refNo: 'GRN-2026-0871', remarks: 'GRN keyed with wrong quantity.' },
    items: [{ code: 'CS-000322', name: 'Nitrile Gloves (Box)', spec: 'Powder-free, Size L (100 pcs)', uom: 'Box', systemQty: 85, adjQty: -10, unitCost: sampleUnitCost('CS-000322'), remarks: 'GRN correction' }],
    attachments: [],
    status: 'Rejected',
    createdAt: rdStamp('05 Nov 2026, 10:12'),
    submittedAt: rdStamp('05 Nov 2026, 10:30')
  }
], []);
