import { SAMPLE_INV_ITEMS, SAMPLE_WORK_ORDERS, mockOnly, sampleItemStock, rdIso, rdStamp  } from 'shared-ui';
/** Seed data for the Reservation screen (figures from the design). */

export type RsvStatus = 'Draft' | 'Pending Approval' | 'Approved' | 'Issued';

export interface RsvHeader {
  no: string;
  /** Dates are yyyy-mm-dd */
  date: string;
  type: string;
  from: string;
  to: string;
  requestedBy: string;
  department: string;
  project: string;
  warehouse: string;
  purpose: string;
}

export interface RsvLine {
  code: string;
  name: string;
  spec: string;
  uom: string;
  /** Unreserved stock before this reservation; the Available Qty column shows onHand − reserveQty */
  onHand: number;
  reserveQty: number;
}

export interface Attachment {
  name: string;
  sizeKb: number;
  /** Stored with the document (api mode) */
  id?: string;
  url?: string;
}

export interface WorkflowStamps {
  requestedAt: string;
  approvedAt: string;
  issuedAt: string;
}

export const RSV_TYPES = ['Project', 'Work Order', 'Preventive Maintenance', 'Emergency'];
export const DEPARTMENTS = ['Operations', 'Maintenance', 'Facilities', 'Projects', 'HSE'];
const OPEN_WOS = mockOnly(() => SAMPLE_WORK_ORDERS.filter((w) => w.status !== 'Completed').slice(0, 2), []);
export const PROJECTS = ['PRJ-2026-015 – Plant Shutdown', 'PRJ-2026-018 – Chiller Upgrade', ...OPEN_WOS.map((w) => `${w.code} – ${w.title}`)];
export const WAREHOUSES = ['WH-01 – Central Warehouse', 'WH-02 – Riverside Plant Store', 'WH-03 – Tech Park Store'];

/** Unreserved stock per item (catalog items added to a reservation) */
export const FREE_STOCK: Record<string, number> = mockOnly(() => Object.fromEntries(SAMPLE_INV_ITEMS.map((i) => [i.code, Math.max(0, i.stock[0] - Math.floor(i.stock[0] * 0.08))])), {});

/** Quantity on open purchase orders per item */
export const ON_ORDER: Record<string, number> = mockOnly(() => Object.fromEntries(SAMPLE_INV_ITEMS.filter((i) => sampleItemStock(i) <= i.reorderLevel).map((i) => [i.code, i.reorderQty])), {});

export const RESERVATION = {
  /** Server id once saved (api mode) */
  id: undefined as string | undefined,
  header: {
    no: 'RSV-000428',
    date: rdIso('2026-11-27'),
    type: 'Project',
    from: rdIso('2026-12-01'),
    to: rdIso('2026-12-10'),
    requestedBy: 'Aarav Mehta',
    department: 'Operations',
    project: PROJECTS[0],
    warehouse: WAREHOUSES[0],
    purpose: 'Reserve critical spares for 10-day plant shutdown maintenance.'
  } satisfies RsvHeader,
  items: [
    { code: 'SP-000184', name: 'Ball Bearing 6205', spec: 'Deep groove, 25 mm (ID) × 52 mm (OD)', uom: 'Nos', onHand: 140, reserveQty: 20 },
    { code: 'CS-000321', name: 'Engine Oil 5L', spec: 'SAE 15W-40, 5 Liter', uom: 'Ltr', onHand: 280, reserveQty: 40 },
    { code: 'SP-000186', name: 'Air Filter AF-200', spec: 'For HVAC units', uom: 'Nos', onHand: 80, reserveQty: 10 }
  ] as RsvLine[],
  attachments: [{ name: 'Project_Requirement.pdf', sizeKb: 482 }] as Attachment[],
  status: 'Approved' as RsvStatus,
  stamps: { requestedAt: rdStamp('27 Nov 2026, 10:15'), approvedAt: rdStamp('27 Nov 2026, 14:32'), issuedAt: '' } as WorkflowStamps,
  approver: 'Operations Manager'
};
