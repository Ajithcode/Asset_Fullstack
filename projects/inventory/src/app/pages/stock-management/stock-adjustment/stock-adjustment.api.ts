import { InventoryApi, dayOf, fill } from '../../../api/inventory-api';
import { DocDto, FileRef, actOn, docOptions, filesOf, labelsOf, listDocs, loadStockForm, placeOf, saveDoc, stepAt } from '../../../api/stock-docs';
import { dateTimeLabel } from '../../../kit';
import { WAREHOUSE_NAMES, isoDate } from '../stock-receipt/stock-doc';
import { Adjustment, CURRENT_ADJUSTMENT, PAST_ADJUSTMENTS, WAREHOUSES } from './stock-adjustment.data';

export async function loadAdjustments(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  fill(WAREHOUSES, []);
  Object.assign(CURRENT_ADJUSTMENT, blankDoc(null));
  const [docs] = await Promise.all([listDocs(api, 'stock-adjustments'), loadStockForm(api)]);
  fill(WAREHOUSES, WAREHOUSE_NAMES);
  fill(PAST_ADJUSTMENTS, docs.map(adjustmentOf));
  Object.assign(CURRENT_ADJUSTMENT, await blankAdjustment(api));
}

export async function blankAdjustment(api: InventoryApi): Promise<Adjustment> {
  return blankDoc((await docOptions(api, 'stock-adjustments')).nextNumber);
}

function blankDoc(nextNumber: string | null): Adjustment {
  return {
    id: undefined, header: { no: nextNumber ?? '', date: isoDate(), warehouse: WAREHOUSES[0] ?? '', store: '', type: '', reason: '', refNo: '', remarks: '' },
    items: [], attachments: [], status: 'Draft', createdAt: dateTimeLabel(),
  };
}

const at = (iso: string) => (iso ? dateTimeLabel(new Date(iso)) : '');

export function adjustmentOf(d: DocDto): Adjustment {
  const { warehouse, store } = labelsOf(d.warehouse);
  const status = d.status === 'Posted' ? 'Approved' : d.status === 'Pending Approval' || d.status === 'Rejected' ? d.status : 'Draft';
  return {
    id: d.id,
    header: { no: d.documentNumber, date: dayOf(d.documentDate), warehouse, store, type: d.type ?? '', reason: d.reasonCategory ?? '', refNo: d.referenceNo ?? '', remarks: d.remarks ?? '' },
    items: d.items.map((l) => ({
      code: l.itemCode, name: l.itemName, spec: l.specification ?? '', uom: l.uom, systemQty: l.systemQty ?? 0, adjQty: l.quantity, unitCost: l.unitCost, remarks: l.remarks ?? '',
    })),
    attachments: filesOf(d), status, createdAt: at(d.createdAt ?? ''),
    submittedAt: status === 'Draft' ? undefined : at(stepAt(d, 'Submitted')) || undefined, approvedAt: status === 'Approved' ? at(stepAt(d, 'Approved')) || undefined : undefined,
  };
}

export async function saveAdjustment(api: InventoryApi, a: Adjustment, files: FileRef[], stored: FileRef[]): Promise<Adjustment> {
  const h = a.header;
  return adjustmentOf(await saveDoc(api, 'stock-adjustments', a.id, {
    date: h.date, type: h.type, reasonCategory: h.reason, referenceNo: h.refNo, remarks: h.remarks, from: placeOf(h.warehouse, h.store),
    items: a.items.map((l) => ({ itemCode: l.code, quantity: l.adjQty, unitCost: l.unitCost, remarks: l.remarks })),
  }, files, stored));
}

export async function actOnAdjustment(api: InventoryApi, id: string, action: 'submit' | 'approve' | 'reject'): Promise<Adjustment> {
  return adjustmentOf(await actOn(api, 'stock-adjustments', id, action));
}
