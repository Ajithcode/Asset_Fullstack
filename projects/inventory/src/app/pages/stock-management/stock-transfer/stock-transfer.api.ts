import { InventoryApi, dayOf, fill } from '../../../api/inventory-api';
import { DocDto, actOn, deleteDoc, docOptions, filesOf, listDocs, loadStockForm, pointLabelOf, pointOf, saveDoc, transferPoints } from '../../../api/stock-docs';
import { DocFile, isoDate } from '../stock-receipt/stock-doc';
import { DEFAULT_SETTINGS, SEED_DOC, TRANSFER_POINTS, TransferDoc, TransferSettings } from './stock-transfer.data';

/** The screen shows one transfer: the newest one still open, else a new one. */
export async function loadTransfer(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  Object.assign(SEED_DOC, { id: undefined }, blankDoc(null));
  fill(TRANSFER_POINTS, []);
  const [docs, blank] = await Promise.all([listDocs(api, 'stock-transfers'), blankTransfer(api), loadStockForm(api)]);
  fill(TRANSFER_POINTS, transferPoints());
  Object.assign(DEFAULT_SETTINGS, api.settings?.stockTransfer);
  const open = docs.find((d) => d.status !== 'Posted');
  Object.assign(SEED_DOC, { id: undefined }, open ? transferOf(open) : { ...blank, type: DEFAULT_SETTINGS.defaultType });
}

export async function blankTransfer(api: InventoryApi): Promise<TransferDoc> {
  return blankDoc((await docOptions(api, 'stock-transfers')).nextNumber);
}

function blankDoc(nextNumber: string | null): TransferDoc {
  return { no: nextNumber ?? '', date: isoDate(), from: '', to: '', type: DEFAULT_SETTINGS.defaultType, reference: '', remarks: '', lines: [], files: [], status: 'Draft' };
}

export function transferOf(d: DocDto): TransferDoc {
  return {
    id: d.id, no: d.documentNumber, date: dayOf(d.documentDate), from: pointLabelOf(d.warehouse), to: pointLabelOf(d.toWarehouse), type: d.type ?? '',
    reference: d.referenceNo ?? '', remarks: d.remarks ?? '', files: filesOf(d),
    lines: d.items.map((l) => ({ code: l.itemCode, name: l.itemName, spec: l.specification ?? '', uom: l.uom, qty: l.quantity, remarks: l.remarks ?? '' })),
    status: d.status === 'Posted' ? 'Approved' : d.status === 'Pending Approval' ? 'Pending Approval' : 'Draft',
  };
}

export async function saveTransfer(api: InventoryApi, d: TransferDoc, stored: DocFile[]): Promise<TransferDoc> {
  return transferOf(await saveDoc(api, 'stock-transfers', d.id, {
    date: d.date, type: d.type, referenceNo: d.reference, remarks: d.remarks, from: pointOf(d.from), to: pointOf(d.to),
    items: d.lines.map((l) => ({ itemCode: l.code, quantity: l.qty, remarks: l.remarks })),
  }, d.files, stored));
}

export async function actOnTransfer(api: InventoryApi, id: string, action: 'submit' | 'approve' | 'withdraw'): Promise<TransferDoc> {
  return transferOf(await actOn(api, 'stock-transfers', id, action));
}

export async function deleteTransfer(api: InventoryApi, d: TransferDoc): Promise<void> {
  if (!d.id) return;
  if (d.status === 'Pending Approval') await actOn(api, 'stock-transfers', d.id, 'withdraw');
  await deleteDoc(api, 'stock-transfers', d.id);
}

export const saveTransferSettings = (api: InventoryApi, s: TransferSettings) => api.saveSettings({ stockTransfer: s });
