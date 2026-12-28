import { InventoryApi, dayOf, fill, utcDay } from '../../api/inventory-api';
import { loadCatalog, loadPlaces, supplierNames, unitCodes, categoryNames } from '../../api/lookups';
import { loadStock, mainPlaceOf } from '../../api/stock-docs';
import { catalogItem, dateTimeLabel } from '../../kit';
import { BINS as PLACES, WAREHOUSES } from '../warehouse-store-bin/warehouse-store-bin.data';
import { BATCHES, BINS, Batch, CATEGORIES, HistoryEvent, ItemInfo, SERIAL_STATUSES, SUPPLIERS, Serial, SerialStatus, TRACKING_METHODS, UOMS } from './batch-lot-serial.data';

const ROOT = 'batch-lot-serial';

interface BatchDto {
  id: string; itemCode: string; batchNo: string; manufacturingDate: string | null; expiryDate: string | null; receivedQty: number; availableQty: number; reserved: number;
  supplier: string | null; poNo: string | null; serialCount: number;
}
interface SerialDto { id: string; batchNo: string; serialNumber: string; status: string; location: string | null; linkedTo: string | null; warrantyUntil: string | null }
interface InfoDto { itemCode: string; category: string | null; uom: string; trackingMethod: string; serialPrefix: string }
/** GET batch-lot-serial/summary (BatchSerialSummary). */
export interface BatchSummaryDto {
  batches: number; serials: number; expiredBatches: number; expiringSoon: number; quarantined: number; serialsByStatus: Record<string, number>;
  receivedQty: number; availableQty: number; reservedQty: number; issuedQty: number;
}
/** GET batch-lot-serial/form-options (BatchSerialFormOptions); itemId / batchId fill the next numbers. */
export interface BatchFormOptionsDto {
  nextBatchNo: string; nextSerialNumber: string | null; serialPrefix: string | null; items: { value: string; label: string }[]; batches: { value: string; label: string }[];
  suppliers: string[]; locations: { value: string; label: string }[]; batchStatuses: string[]; serialStatuses: string[]; expiryFilters: string[]; trackingMethods: string[];
}
interface EventDto { at: string; event: string; reference: string | null; batchNo: string | null; serialNumber: string | null; quantity: number | null }

/** What the screen shows of the selected item besides its batches. */
export interface ItemDetails {
  info: ItemInfo;
  serials: Serial[];
  events: HistoryEvent[];
  counts: { receipts: number; issues: number; workOrders: number; assetUsage: number };
}

export async function loadBatchScreen(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  for (const list of [SUPPLIERS, UOMS, CATEGORIES, BINS]) fill(list, []);
  const [suppliers, units, categories, , , , , , options] = await Promise.all([
    supplierNames(api), unitCodes(api), categoryNames(api), loadBatches(api), loadCatalog(api), loadPlaces(api), loadStock(api), api.loadSettings(), batchFormOptions(api),
  ]);
  // Status and tracking lists as the service defines them
  fill(SERIAL_STATUSES, options.serialStatuses as SerialStatus[]);
  fill(TRACKING_METHODS, options.trackingMethods);
  fill(SUPPLIERS, [...new Set([...suppliers, ...BATCHES.map((b) => b.supplier).filter(Boolean)])]);
  fill(UOMS, units);
  fill(CATEGORIES, categories);
  fill(BINS, PLACES.filter((b) => b.status === 'Active').map((b) => `${b.warehouse} / ${b.code}`));
}

const batchOf = (b: BatchDto): Batch => ({
  id: b.batchNo, dbId: b.id, itemCode: b.itemCode, mfg: dayOf(b.manufacturingDate), exp: dayOf(b.expiryDate), received: b.receivedQty, available: b.availableQty,
  reserved: b.reserved, supplier: b.supplier ?? '', po: b.poNo ?? '',
});

export async function loadBatches(api: InventoryApi): Promise<void> {
  fill(BATCHES, (await api.all<BatchDto>(`${ROOT}/batches`)).map(batchOf));
}

/** GET batch-lot-serial/batches/{id}: the batch as saved now (before it is edited). */
export async function getBatch(api: InventoryApi, dbId: string): Promise<Batch> {
  return batchOf(await api.get<BatchDto>(`${ROOT}/batches/${encodeURIComponent(dbId)}`));
}

/** GET batch-lot-serial/summary: batch / serial counts and stock quantities, for one item when itemId is given. */
export function batchSummary(api: InventoryApi, itemId?: string): Promise<BatchSummaryDto> {
  return api.get<BatchSummaryDto>(`${ROOT}/summary`, itemId ? { itemId } : {});
}

/** GET batch-lot-serial/form-options: lists plus the next batch no. (for itemId) and next serial no. (for batchId). */
export function batchFormOptions(api: InventoryApi, query: { itemId?: string; batchId?: string } = {}): Promise<BatchFormOptionsDto> {
  return api.get<BatchFormOptionsDto>(`${ROOT}/form-options`, query);
}

export async function itemDetails(api: InventoryApi, code: string): Promise<ItemDetails | null> {
  const itemId = catalogItem(code)?.id;
  if (!itemId) return null;
  const [i, serials, events, counts] = await Promise.all([
    api.get<InfoDto>(`${ROOT}/item-info`, { itemId }),
    api.all<SerialDto>(`${ROOT}/serials`, { itemId }),
    api.get<EventDto[]>(`${ROOT}/traceability`, { itemId, limit: 1000 }),
    api.get<ItemDetails['counts']>(`${ROOT}/traceability/summary`, { itemId }),
  ]);
  return {
    info: { code, category: i.category ?? '', tracking: i.trackingMethod, uom: i.uom, serialPrefix: i.serialPrefix },
    serials: serials.map(serialOf),
    events: events.map((e) => ({
      itemCode: code, when: dateTimeLabel(new Date(e.at)), event: e.event, reference: e.reference ?? e.serialNumber ?? '', batchId: e.batchNo ?? '', qty: e.quantity ?? 0,
    })),
    counts,
  };
}

export function saveItemInfo(api: InventoryApi, code: string, field: 'category' | 'tracking' | 'uom', value: string): Promise<unknown> {
  return api.put(`${ROOT}/items/${catalogItem(code)?.id}/tracking`, { [field === 'tracking' ? 'trackingMethod' : field]: value });
}

/** "WH-01 / BIN-A11" as ids. */
function placeOf(location: string): { warehouseId?: string; binId?: string } {
  const [warehouse, bin] = location.split(' / ').map((x) => x.trim());
  return { warehouseId: WAREHOUSES.find((w) => w.code === warehouse)?.id, binId: PLACES.find((b) => b.warehouse === warehouse && b.code === bin)?.id };
}

/** Creates or updates a batch; how many serial numbers it has. Those made for a new batch are placed where the item is kept. */
export async function saveBatch(api: InventoryApi, b: Batch, dbId?: string): Promise<number> {
  const body = {
    itemId: catalogItem(b.itemCode)?.id, batchNo: b.id, manufacturingDate: utcDay(b.mfg), expiryDate: utcDay(b.exp), receivedQty: b.received, availableQty: b.available,
    supplier: b.supplier, poNo: b.po,
  };
  const saved = dbId ? await api.put<BatchDto>(`${ROOT}/batches/${dbId}`, body)
    : await api.post<BatchDto>(`${ROOT}/batches`, { ...body, ...(mainPlaceOf(b.itemCode) ?? placeOf(BINS[0] ?? '')) });
  return saved.serialCount;
}

export const deleteBatch = (api: InventoryApi, id: string) => api.delete(`${ROOT}/batches/${id}`);

/** Registers a serial number, or updates it when it has a server id. */
export function saveSerial(api: InventoryApi, s: Serial, batchDbId: string): Promise<unknown> {
  const body = { batchId: batchDbId, serialNumber: s.serial, status: s.status, ...placeOf(s.location), linkedTo: s.linkedTo, warrantyUntil: utcDay(s.warranty) };
  return s.dbId ? api.put(`${ROOT}/serials/${s.dbId}`, body) : api.post(`${ROOT}/serials`, body);
}

const serialOf = (s: SerialDto): Serial => ({
  dbId: s.id, serial: s.serialNumber, batchId: s.batchNo, status: s.status as SerialStatus, location: s.location ?? '', linkedTo: s.linkedTo ?? '', warranty: dayOf(s.warrantyUntil),
});

/** GET batch-lot-serial/serials/{id}: the serial number as saved now. */
export async function getSerial(api: InventoryApi, dbId: string): Promise<Serial> {
  return serialOf(await api.get<SerialDto>(`${ROOT}/serials/${encodeURIComponent(dbId)}`));
}

/** DELETE batch-lot-serial/serials/{id}; the service refuses issued / installed / linked serials (kept for traceability). */
export const deleteSerial = (api: InventoryApi, dbId: string) => api.delete(`${ROOT}/serials/${encodeURIComponent(dbId)}`);

export function saveWarranty(api: InventoryApi, until: string, target: { serialIds?: string[]; batchId?: string }): Promise<unknown> {
  return api.put(`${ROOT}/serials/warranty`, { warrantyUntil: utcDay(until), ...target });
}
