import { SAMPLE_INV_ITEMS, SAMPLE_SUPPLIER_LIST, SAMPLE_WAREHOUSES, mockOnly, rdIso, sampleInvItem, warehouseLabel } from 'shared-ui';
import { DocFile, LookupOption, WorkflowStage } from './stock-doc';

export interface ReceiptLine {
  code: string;
  name: string;
  spec: string;
  uom: string;
  ordered: number;
  received: number;
  unitCost: number;
  /** Added outside the PO: the ordered qty is editable */
  extra?: boolean;
}

export interface ReceiptDoc {
  /** Server id once saved (api mode) */
  id?: string;
  no: string;
  date: string;
  type: string;
  po: string;
  supplier: string;
  warehouse: string;
  store: string;
  bin: string;
  remarks: string;
  lines: ReceiptLine[];
  files: DocFile[];
}

export type ReceiptStatus = 'Draft' | 'Posted' | 'Approved';

export interface ReceiptRecord {
  id?: string;
  no: string;
  date: string;
  type: string;
  po: string;
  supplier: string;
  warehouse: string;
  items: number;
  qty: number;
  value: number;
  status: ReceiptStatus;
  /** Workflow step reached: 1 = Verified pending, 2 = Approval pending, 3 = all approved */
  stage: number;
  doc?: ReceiptDoc;
}

export interface GrnRecord {
  /** The receipt's server id (api mode) */
  id?: string;
  no: string;
  date: string;
  receipt: string;
  po: string;
  supplier: string;
  warehouse: string;
  items: number;
  value: number;
  status: 'Pending QC' | 'Inspected' | 'Completed';
}

export interface PurchaseOrder {
  no: string;
  supplier: string;
  lines: { code: string; ordered: number; unitCost: number }[];
}

export const RECEIPT_TYPES = ['Purchase Receipt', 'Transfer Receipt', 'Return Receipt', 'Opening Stock'];

export const WORKFLOW: WorkflowStage[] = [
  { label: 'Received', role: 'Stores' },
  { label: 'Verified', role: 'Supervisor' },
  { label: 'Approved', role: 'Inventory' }
];

export const SUPPLIERS: LookupOption[] = mockOnly(() => SAMPLE_SUPPLIER_LIST.slice(0, 5).map((x) => ({ value: x.name, label: `${x.category} · ${x.city}` })), []);

/** Open purchase orders: one per supplier, each ordering 2-5 catalog items of that supplier's categories. */
export const PURCHASE_ORDERS: PurchaseOrder[] = mockOnly(
  () => SAMPLE_SUPPLIER_LIST.slice(0, 4).map((sup, k): PurchaseOrder => ({
    no: `PO-${String(4392 + k * 9).padStart(6, '0')}`,
    supplier: sup.name,
    lines: SAMPLE_INV_ITEMS.filter((i) => i.supplier === sup.name).slice(0, 5).map((i) => ({ code: i.code, ordered: Math.max(2, Math.round(i.reorderQty / 3)), unitCost: i.unitCost })),
  })).filter((po) => po.lines.length > 0),
  [],
);

const PO0 = PURCHASE_ORDERS[0];
const lineOf = (l: { code: string; ordered: number; unitCost: number }): ReceiptLine => {
  const it = sampleInvItem(l.code)!;
  return { code: it.code, name: it.name, spec: it.spec, uom: it.uom, ordered: l.ordered, received: l.ordered, unitCost: l.unitCost };
};

export const SEED_DOC: ReceiptDoc = {
  no: 'SR-000568',
  date: rdIso('2026-11-27'),
  type: 'Purchase Receipt',
  po: PO0?.no ?? '',
  supplier: PO0?.supplier ?? '',
  warehouse: warehouseLabel(SAMPLE_WAREHOUSES[0]),
  store: 'ST-01 – Spare Parts Store',
  bin: 'BIN-A11 – Mechanical',
  remarks: `Received items as per ${PO0?.no ?? 'the PO'}.\nAll items inspected and in good condition.`,
  lines: mockOnly(() => (PO0 ? PO0.lines.map(lineOf) : []), []),
  files: [
    { name: `${PO0?.no ?? 'PO'}.pdf`, sizeKb: 406 },
    { name: 'Supplier_Invoice.pdf', sizeKb: 812 }
  ]
};

const WH = SAMPLE_WAREHOUSES.map(warehouseLabel);
const POS = PURCHASE_ORDERS;
const valueOf = (po: PurchaseOrder | undefined) => (po ? po.lines.reduce((t, l) => t + l.ordered * l.unitCost, 0) : 0);
const qtyOf = (po: PurchaseOrder | undefined) => (po ? po.lines.reduce((t, l) => t + l.ordered, 0) : 0);

export const RECEIPT_HISTORY: ReceiptRecord[] = mockOnly(() => [
  { no: 'SR-000567', date: rdIso('2026-11-26'), type: 'Purchase Receipt', po: POS[1]?.no ?? '', supplier: POS[1]?.supplier ?? '', warehouse: WH[0], items: POS[1]?.lines.length ?? 0, qty: qtyOf(POS[1]), value: valueOf(POS[1]), status: 'Approved', stage: 3 },
  { no: 'SR-000566', date: rdIso('2026-11-25'), type: 'Transfer Receipt', po: 'ST-000181', supplier: `Internal – ${WH[1]}`, warehouse: WH[0], items: 2, qty: 30, value: 30 * 240, status: 'Posted', stage: 2 },
  { no: 'SR-000565', date: rdIso('2026-11-24'), type: 'Purchase Receipt', po: POS[2]?.no ?? '', supplier: POS[2]?.supplier ?? '', warehouse: WH[1], items: POS[2]?.lines.length ?? 0, qty: qtyOf(POS[2]), value: valueOf(POS[2]), status: 'Approved', stage: 3 },
  { no: 'SR-000564', date: rdIso('2026-11-22'), type: 'Return Receipt', po: 'SI-000771', supplier: 'Maintenance Dept.', warehouse: WH[0], items: 1, qty: 6, value: 6 * 380, status: 'Posted', stage: 1 },
  { no: 'SR-000563', date: rdIso('2026-11-20'), type: 'Purchase Receipt', po: POS[3]?.no ?? '', supplier: POS[3]?.supplier ?? '', warehouse: WH[2], items: POS[3]?.lines.length ?? 0, qty: qtyOf(POS[3]), value: valueOf(POS[3]), status: 'Approved', stage: 3 },
] as ReceiptRecord[], []);

export const GRN_LIST: GrnRecord[] = mockOnly(() => RECEIPT_HISTORY.map((r, i): GrnRecord => ({
  no: `GRN-${String(2214 - i).padStart(6, '0')}`, date: r.date, receipt: r.no, po: r.po, supplier: r.supplier, warehouse: r.warehouse, items: r.items, value: r.value,
  status: r.stage === 3 ? 'Completed' : r.stage === 2 ? 'Inspected' : 'Pending QC',
})), []);
