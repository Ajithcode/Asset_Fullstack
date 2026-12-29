import { InventoryApi, fill, idNumbers, localDayOf, utcDay } from '../../api/inventory-api';
import { MaterialRequest, REQUESTS, Source, TRANSACTIONS, Txn, TxnStatus, TxnType } from './integration-wo-wip.data';

const ROOT = 'integration-wo-wip';
const numberOf = idNumbers();

/** IntegrationTransactionRow */
interface TxnDto {
  id: string; kind: string; date: string; source: Source; referenceNo: string; transactionType: TxnType; number: string | null; itemCode: string; itemName: string | null;
  quantity: number; uom: string | null; unitCost: number; status: string; location: string | null; postedBy: string | null; requestNumber: string | null; remarks: string | null;
}
/** MaterialRequestResponse */
interface RequestDto {
  id: string; requestNumber: string; source: Source; referenceNo: string; assetJob: string | null; stage: string | null; workCell: string | null; stageWorkCell: string | null;
  itemId: string; itemCode: string; itemName: string | null; quantity: number; uom: string | null; unitCost: number; requestedBy: string | null; requestDate: string;
  postAs: MaterialRequest['action']; status: MaterialRequest['status']; warehouseId: string | null; requiredBy: string | null; remarks: string | null;
  decidedBy: string | null; decidedAt: string | null; decisionComment: string | null; transactionNumber: string | null; reservationNumber: string | null;
  actions: string[]; postingPending: boolean;
}

/** Option (value / label) */
export interface IntegrationOption { value: string; label: string; }
/** IntegrationFormOptions: dropdown values of the filters and the Post Transaction / Material Request forms. */
export interface IntegrationFormOptions {
  sources: string[]; transactionTypes: string[]; statuses: string[]; requestStatuses: string[]; postTypes: string[];
  items: IntegrationOption[]; warehouses: IntegrationOption[]; defaultFrom: string; defaultTo: string;
}
/** IntegrationSummary: tab badges and the last-30-days figures. */
export interface IntegrationSummary {
  pendingWoRequests: number; pendingWipRequests: number; openReservations: number; transactionsLast30Days: number; issuedValueLast30Days: number;
  consumedValueLast30Days: number; returnedValueLast30Days: number;
}
/** ConsumptionHistory */
export interface ConsumptionHistory {
  totalConsumption: number; againstWorkOrders: number; againstWip: number; currency: string; total: number;
  items: { id: string; date: string; source: Source; referenceNo: string; itemCode: string | null; itemName: string | null; postedBy: string | null; quantity: number; uom: string | null; total: number; status: string }[];
}

/** Post Transaction form (PostIntegrationTransaction): Issue, Consumption or Return (Unused) against a WO / WIP job. */
export interface PostTxnForm {
  source: Source; referenceNo: string; transactionType: string; itemId: string; quantity: number | null; warehouseId: string; transactionDate: string; postedBy: string; remarks: string;
}
/** Material Request form (SaveMaterialRequest). */
export interface RequestForm {
  source: Source; referenceNo: string; itemId: string; quantity: number | null; postAs: string; assetJob: string; stage: string; workCell: string; warehouseId: string;
  requiredBy: string; requestedBy: string; remarks: string;
}

function txnOf(t: TxnDto): Txn {
  return {
    id: numberOf(t.id), dbId: t.id, kind: t.kind, date: localDayOf(t.date), source: t.source, ref: t.referenceNo, type: t.transactionType, code: t.itemCode, name: t.itemName ?? '',
    qty: t.quantity, uom: t.uom ?? '', unitCost: t.unitCost, status: statusOf(t.status), by: t.postedBy ?? '', number: t.number ?? '', location: t.location ?? '',
    requestNumber: t.requestNumber ?? '', remarks: t.remarks ?? '',
  };
}

function requestOf(r: RequestDto): MaterialRequest {
  return {
    id: r.requestNumber, dbId: r.id, source: r.source, ref: r.referenceNo, context: (r.source === 'WIP' ? r.stageWorkCell ?? r.assetJob : r.assetJob ?? r.stageWorkCell) ?? '',
    code: r.itemCode, name: r.itemName ?? '', qty: r.quantity, uom: r.uom ?? '', unitCost: r.unitCost, requestedBy: r.requestedBy ?? '', date: localDayOf(r.requestDate),
    action: r.postAs, status: r.status, actions: r.actions ?? [], itemId: r.itemId, assetJob: r.assetJob ?? '', stage: r.stage ?? '', workCell: r.workCell ?? '',
    warehouseId: r.warehouseId ?? '', requiredBy: localDayOf(r.requiredBy), remarks: r.remarks ?? '', decidedBy: r.decidedBy ?? '', decidedAt: localDayOf(r.decidedAt),
    decisionComment: r.decisionComment ?? '', postedAs: r.transactionNumber ?? r.reservationNumber ?? '', postingPending: r.postingPending,
  };
}

export async function loadIntegration(api: InventoryApi): Promise<void> {
  const [txns, requests] = await Promise.all([api.all<TxnDto>(`${ROOT}/transactions`), api.all<RequestDto>(`${ROOT}/material-requests`), api.loadSettings()]);
  // An issued reservation is listed as the issue it became, so that nothing counts twice
  fill(TRANSACTIONS, txns.filter((t) => t.status !== 'Issued').map(txnOf));
  fill(REQUESTS, requests.map(requestOf));
}

/** A released reservation, or an entry that was reversed, put its stock back. */
function statusOf(status: string): TxnStatus {
  return status === 'Released' || status === 'Reversed' ? 'Returned' : (status as TxnStatus);
}

/** GET integration-wo-wip/summary */
export const loadSummary = (api: InventoryApi) => api.get<IntegrationSummary>(`${ROOT}/summary`);
/** GET integration-wo-wip/form-options */
export const loadFormOptions = (api: InventoryApi) => api.get<IntegrationFormOptions>(`${ROOT}/form-options`);
/** GET integration-wo-wip/consumption, every page; the totals (reversed consumption left out) come with each page. */
export async function loadConsumption(api: InventoryApi): Promise<ConsumptionHistory> {
  const first = await api.get<ConsumptionHistory>(`${ROOT}/consumption`, { page: 1, pageSize: 200 });
  const items = [...first.items];
  for (let page = 2; items.length < first.total; page++) {
    const next = await api.get<ConsumptionHistory>(`${ROOT}/consumption`, { page, pageSize: 200 });
    if (!next.items.length) break;
    items.push(...next.items);
  }
  return { ...first, items };
}

/** Consumption History rows in the shape of the transactions table (unit cost = total / quantity). */
export function consumptionRows(h: ConsumptionHistory): Txn[] {
  return h.items.map((c): Txn => ({
    id: numberOf(c.id), dbId: c.id, date: localDayOf(c.date), source: c.source, ref: c.referenceNo, type: 'Consumption', code: c.itemCode ?? '', name: c.itemName ?? '',
    qty: c.quantity, uom: c.uom ?? '', unitCost: c.quantity ? c.total / c.quantity : 0, status: statusOf(c.status), by: c.postedBy ?? '',
  }));
}

/** GET integration-wo-wip/transactions/{id}: the row as it stands now (number, location, remarks). */
export async function loadTxn(api: InventoryApi, id: string): Promise<Txn> {
  return txnOf(await api.get<TxnDto>(`${ROOT}/transactions/${id}`));
}

/** POST integration-wo-wip/transactions */
export function postTxn(api: InventoryApi, f: PostTxnForm): Promise<TxnDto> {
  return api.post<TxnDto>(`${ROOT}/transactions`, {
    source: f.source, referenceNo: f.referenceNo.trim(), transactionType: f.transactionType, itemId: f.itemId, quantity: f.quantity,
    warehouseId: f.warehouseId || null, postedBy: f.postedBy.trim() || null, remarks: f.remarks.trim() || null, transactionDate: utcDay(f.transactionDate),
  });
}

/** DELETE integration-wo-wip/transactions/{id}: drops a held (Pending) posting that moved no stock. */
export const discardTxn = (api: InventoryApi, id: string) => api.delete(`${ROOT}/transactions/${id}`);

/** GET integration-wo-wip/wo-material-requests or wip-material-requests (every page). */
export async function loadRequests(api: InventoryApi, source: Source): Promise<MaterialRequest[]> {
  return (await api.all<RequestDto>(`${ROOT}/${source === 'WO' ? 'wo' : 'wip'}-material-requests`)).map(requestOf);
}

/** GET integration-wo-wip/material-requests/{id} */
export async function loadRequest(api: InventoryApi, id: string): Promise<MaterialRequest> {
  return requestOf(await api.get<RequestDto>(`${ROOT}/material-requests/${id}`));
}

function requestBody(f: RequestForm) {
  const wip = f.source === 'WIP';
  return {
    source: f.source, referenceNo: f.referenceNo.trim(), itemId: f.itemId, quantity: f.quantity, postAs: f.postAs || null,
    assetJob: wip ? null : f.assetJob.trim() || null, stage: wip ? f.stage.trim() || null : null, workCell: wip ? f.workCell.trim() || null : null,
    warehouseId: f.warehouseId || null, requiredBy: utcDay(f.requiredBy), requestedBy: f.requestedBy.trim() || null, remarks: f.remarks.trim() || null,
  };
}

/**
 * New material request. From the WO / WIP tab it goes to that tab's route (POST wo-material-requests /
 * wip-material-requests, source fixed); from the header, with the source picked, to POST material-requests.
 */
export function createRequest(api: InventoryApi, f: RequestForm, fromTab: boolean): Promise<RequestDto> {
  const path = fromTab ? `${f.source === 'WO' ? 'wo' : 'wip'}-material-requests` : 'material-requests';
  return api.post<RequestDto>(`${ROOT}/${path}`, requestBody(f));
}

/** PUT integration-wo-wip/material-requests/{id} (pending requests only) */
export const updateRequest = (api: InventoryApi, id: string, f: RequestForm) => api.put<RequestDto>(`${ROOT}/material-requests/${id}`, requestBody(f));
/** DELETE integration-wo-wip/material-requests/{id} */
export const deleteRequest = (api: InventoryApi, id: string) => api.delete(`${ROOT}/material-requests/${id}`);

// ================================================================ Stock Holds (/api/inventory/reservations)
// Stock held for work orders / job orders (StockReservation): reserve, issue against, release.

/** ReservationResponse */
export interface StockHold {
  id: string; reservationNumber: string; itemId: string; itemCode: string | null; itemName: string | null; uom: string | null; warehouseId: string; warehouseCode: string | null;
  binCode: string | null; batchNo: string | null; quantity: number; quantityIssued: number; quantityReleased: number; quantityOpen: number; referenceType: string | null;
  referenceId: string | null; referenceNumber: string | null; sourceModule: string | null; requiredBy: string | null; overdue: boolean; requestedBy: string | null;
  remarks: string | null; status: string; closedAt: string | null; createdBy: string | null; createdAt: string | null;
}
/** ReservationSummary */
export interface HoldSummary { open: number; overdue: number; partiallyIssued: number; issuedLast30Days: number; openQuantityValue: number; }
/** ReservationFormOptions */
export interface HoldFormOptions { statuses: string[]; referenceTypes: string[]; warehouses: IntegrationOption[]; }
/** List filters the service takes (status, referenceType, overdue, search) and the page. */
export interface HoldQuery { status: string; referenceType: string; overdue: boolean; search: string; page: number; pageSize: number; }
/** New hold (CreateReservationRequest) */
export interface HoldForm {
  itemId: string; warehouseId: string; batchNo: string; quantity: number | null; referenceType: string; referenceNumber: string; requiredBy: string; requestedBy: string; remarks: string;
}

const HOLDS = 'reservations';

/** An open hold (Active / Partially Issued) can still be issued against or released. */
export const holdIsOpen = (h: StockHold) => h.status === 'Active' || h.status === 'Partially Issued';

/** GET reservations (one page, filtered by the service) */
export function loadHolds(api: InventoryApi, q: HoldQuery): Promise<{ items: StockHold[]; total: number }> {
  return api.get<{ items: StockHold[]; total: number }>(HOLDS, {
    status: q.status || undefined, referenceType: q.referenceType || undefined, overdue: q.overdue || undefined, search: q.search.trim() || undefined, page: q.page, pageSize: q.pageSize,
  });
}
/** GET reservations/summary */
export const loadHoldSummary = (api: InventoryApi) => api.get<HoldSummary>(`${HOLDS}/summary`);
/** GET reservations/form-options */
export const loadHoldOptions = (api: InventoryApi) => api.get<HoldFormOptions>(`${HOLDS}/form-options`);
/** GET reservations/{id} */
export const loadHold = (api: InventoryApi, id: string) => api.get<StockHold>(`${HOLDS}/${id}`);

/** POST reservations */
export function createHold(api: InventoryApi, f: HoldForm): Promise<StockHold> {
  return api.post<StockHold>(HOLDS, {
    itemId: f.itemId, warehouseId: f.warehouseId, batchNo: f.batchNo.trim() || null, quantity: f.quantity ?? 0, referenceType: f.referenceType || null,
    referenceNumber: f.referenceNumber.trim() || null, requiredBy: utcDay(f.requiredBy), requestedBy: f.requestedBy.trim() || null, remarks: f.remarks.trim() || null,
  });
}
/** POST reservations/{id}/issue: issues the quantity (all that is open when left empty) to the work order / job. */
export const issueHold = (api: InventoryApi, id: string, quantity: number | null, remarks: string) =>
  api.post(`${HOLDS}/${id}/issue`, { quantity: quantity || null, remarks: remarks.trim() || null });
/** POST reservations/{id}/release: lets go of the quantity (all that is open when left empty). */
export const releaseHold = (api: InventoryApi, id: string, quantity: number | null, reason: string) =>
  api.post<StockHold>(`${HOLDS}/${id}/release`, { quantity: quantity || null, reason: reason.trim() || null });

export const completeTxn = (api: InventoryApi, id: string) => api.post(`${ROOT}/transactions/${id}/complete`);
export const returnToStock = (api: InventoryApi, id: string) => api.post(`${ROOT}/transactions/${id}/return`);
export const decideRequest = (api: InventoryApi, id: string, decision: 'approve' | 'reject') => api.post(`${ROOT}/material-requests/${id}/${decision}`);
