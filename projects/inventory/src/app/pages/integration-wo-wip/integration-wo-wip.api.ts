import { InventoryApi, fill, idNumbers, localDayOf } from '../../api/inventory-api';
import { MaterialRequest, REQUESTS, Source, TRANSACTIONS, Txn, TxnStatus, TxnType } from './integration-wo-wip.data';

const ROOT = 'integration-wo-wip';
const numberOf = idNumbers();

interface TxnDto {
  id: string; date: string; source: Source; referenceNo: string; transactionType: TxnType; itemCode: string; itemName: string | null; quantity: number;
  uom: string | null; unitCost: number; status: string; postedBy: string | null;
}
interface RequestDto {
  id: string; requestNumber: string; source: Source; referenceNo: string; assetJob: string | null; stageWorkCell: string | null; itemCode: string; itemName: string | null;
  quantity: number; uom: string | null; unitCost: number; requestedBy: string | null; requestDate: string; postAs: MaterialRequest['action']; status: MaterialRequest['status'];
}

export async function loadIntegration(api: InventoryApi): Promise<void> {
  const [txns, requests] = await Promise.all([api.all<TxnDto>(`${ROOT}/transactions`), api.all<RequestDto>(`${ROOT}/material-requests`), api.loadSettings()]);
  // An issued reservation is listed as the issue it became, so that nothing counts twice
  fill(TRANSACTIONS, txns.filter((t) => t.status !== 'Issued').map((t): Txn => ({
    id: numberOf(t.id), dbId: t.id, date: localDayOf(t.date), source: t.source, ref: t.referenceNo, type: t.transactionType, code: t.itemCode, name: t.itemName ?? '',
    qty: t.quantity, uom: t.uom ?? '', unitCost: t.unitCost, status: statusOf(t.status), by: t.postedBy ?? '',
  })));
  fill(REQUESTS, requests.map((r): MaterialRequest => ({
    id: r.requestNumber, dbId: r.id, source: r.source, ref: r.referenceNo, context: (r.source === 'WIP' ? r.stageWorkCell ?? r.assetJob : r.assetJob ?? r.stageWorkCell) ?? '',
    code: r.itemCode, name: r.itemName ?? '', qty: r.quantity, uom: r.uom ?? '', unitCost: r.unitCost, requestedBy: r.requestedBy ?? '', date: localDayOf(r.requestDate),
    action: r.postAs, status: r.status,
  })));
}

/** A released reservation, or an entry that was reversed, put its stock back. */
function statusOf(status: string): TxnStatus {
  return status === 'Released' || status === 'Reversed' ? 'Returned' : (status as TxnStatus);
}

export const completeTxn = (api: InventoryApi, id: string) => api.post(`${ROOT}/transactions/${id}/complete`);
export const returnToStock = (api: InventoryApi, id: string) => api.post(`${ROOT}/transactions/${id}/return`);
export const decideRequest = (api: InventoryApi, id: string, decision: 'approve' | 'reject') => api.post(`${ROOT}/material-requests/${id}/${decision}`);
