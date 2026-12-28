import { InventoryApi, dayOf, fill } from '../../../api/inventory-api';
import { DocDto, actOn, deleteDoc, docOptions, filesOf, labelsOf, listDocs, loadStockForm, placeOf, saveDoc } from '../../../api/stock-docs';
import { DocFile, isoDate } from './stock-doc';
import { GRN_LIST, GrnRecord, PURCHASE_ORDERS, RECEIPT_HISTORY, ReceiptDoc, ReceiptRecord, SEED_DOC, SUPPLIERS } from './stock-receipt.data';

interface GrnDto { id: string; grnNumber: string; date: string; receiptNumber: string; referenceNo: string | null; supplier: string | null; warehouse: string | null; items: number; value: number; status: GrnRecord['status'] }
interface OrderDto { number: string; supplier: string | null; lines: { itemCode: string; ordered: number; received: number; unitCost: number }[] }

export async function loadReceipts(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  Object.assign(SEED_DOC, {
    id: undefined, no: '', date: isoDate(), type: 'Purchase Receipt', po: '', supplier: '', warehouse: '', store: '', bin: '', remarks: '', lines: [], files: [],
  } satisfies ReceiptDoc);
  const [docs, grns, orders, suppliers, options] = await Promise.all([
    listDocs(api, 'stock-receipts'),
    api.all<GrnDto>('stock-management/stock-receipts/grn'),
    api.get<OrderDto[]>('stock-management/stock-receipts/purchase-orders'),
    api.all<{ supplierName: string; category: string | null; status: string }>('suppliers'),
    docOptions(api, 'stock-receipts'),
    loadStockForm(api),
  ]);
  fill(SUPPLIERS, suppliers.filter((s) => s.status === 'Active').map((s) => ({ value: s.supplierName, label: s.category ?? '' })));
  // What is still to come on each order
  fill(PURCHASE_ORDERS, orders.map((o) => ({
    no: o.number, supplier: o.supplier ?? '',
    lines: o.lines.filter((l) => l.ordered > l.received).map((l) => ({ code: l.itemCode, ordered: l.ordered - l.received, unitCost: l.unitCost })),
  })).filter((o) => o.lines.length));
  fill(RECEIPT_HISTORY, docs.map(recordOf));
  fill(GRN_LIST, grns.map((g): GrnRecord => ({
    id: g.id, no: g.grnNumber, date: dayOf(g.date), receipt: g.receiptNumber, po: g.referenceNo ?? '', supplier: g.supplier ?? '',
    warehouse: g.warehouse?.split(' / ')[0] ?? '', items: g.items, value: g.value, status: g.status,
  })));
  SEED_DOC.no = options.nextNumber ?? '';
}

export function receiptOf(d: DocDto): ReceiptDoc {
  const po = PURCHASE_ORDERS.filter((p) => p.no === d.referenceNo).flatMap((p) => p.lines.map((l) => l.code));
  return {
    id: d.id, no: d.documentNumber, date: dayOf(d.documentDate), type: d.type ?? '', po: d.referenceNo ?? '', supplier: d.supplier ?? '', ...labelsOf(d.warehouse),
    remarks: d.remarks ?? '', files: filesOf(d),
    lines: d.items.map((l) => ({
      code: l.itemCode, name: l.itemName, spec: l.specification ?? '', uom: l.uom, ordered: l.orderedQty ?? l.quantity, received: l.quantity, unitCost: l.unitCost,
      extra: !po.includes(l.itemCode),
    })),
  };
}

function recordOf(d: DocDto): ReceiptRecord {
  const status = d.displayStatus === 'Posted' || d.displayStatus === 'Approved' ? d.displayStatus : 'Draft';
  return {
    id: d.id, no: d.documentNumber, date: dayOf(d.documentDate), type: d.type ?? '', po: d.referenceNo ?? '', supplier: d.supplier ?? '', warehouse: labelsOf(d.warehouse).warehouse,
    items: d.summary.totalItems, qty: d.summary.totalQuantity, value: d.summary.totalValue, status, stage: d.stage ?? 0, doc: status === 'Draft' ? receiptOf(d) : undefined,
  };
}

export async function saveReceipt(api: InventoryApi, d: ReceiptDoc, stored: DocFile[]): Promise<ReceiptDoc> {
  return receiptOf(await saveDoc(api, 'stock-receipts', d.id, {
    date: d.date, type: d.type, referenceNo: d.po, supplier: d.supplier, remarks: d.remarks, from: placeOf(d.warehouse, d.store, d.bin),
    items: d.lines.map((l) => ({ itemCode: l.code, quantity: l.received, orderedQty: l.ordered, unitCost: l.unitCost })),
  }, d.files, stored));
}

export const postReceipt = (api: InventoryApi, id: string) => actOn(api, 'stock-receipts', id, 'post');
/** Supervisor's verification, then Inventory's approval. */
export const advanceReceipt = (api: InventoryApi, id: string, stage: number) => actOn(api, 'stock-receipts', id, stage === 2 ? 'approve' : 'verification/approve');
export const advanceGrn = (api: InventoryApi, id: string) => actOn(api, 'stock-receipts', id, 'grn/advance');
export const deleteReceipt = (api: InventoryApi, id: string) => deleteDoc(api, 'stock-receipts', id);
