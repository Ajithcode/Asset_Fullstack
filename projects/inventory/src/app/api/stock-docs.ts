import { signal } from '@angular/core';
import { BINS, STORES, WAREHOUSES } from '../pages/warehouse-store-bin/warehouse-store-bin.data';
import { LOCATIONS, WAREHOUSE_NAMES } from '../pages/stock-management/stock-receipt/stock-doc';
import { InventoryApi, fill, utcDay } from './inventory-api';
import { loadCatalog, loadPlaces } from './lookups';

/** What the five Stock Management screens share in api mode: places, stock levels, and saving a document. */

export type DocPath = 'stock-receipts' | 'stock-issues' | 'stock-transfers' | 'stock-adjustments' | 'reservations';

export interface PlaceDto {
  warehouseId: string; warehouseCode: string | null; warehouseName: string | null; storeId: string | null; storeCode: string | null; storeName: string | null;
  binId: string | null; binCode: string | null; binName: string | null;
}
export interface DocLineDto {
  itemId: string; itemCode: string; itemName: string; specification: string | null; uom: string; orderedQty: number | null; quantity: number;
  systemQty: number | null; availableQty: number; unitCost: number; remarks: string | null;
}
export interface DocDto {
  id: string; documentNumber: string; documentDate: string; type: string | null; reasonCategory: string | null; referenceNo: string | null; supplier: string | null;
  warehouse: PlaceDto | null; toWarehouse: PlaceDto | null; issueToType: string | null; issueTo: string | null; requestedBy: string | null;
  department: string | null; project: string | null; requiredFrom: string | null; requiredTo: string | null; remarks: string | null; status: string;
  items: DocLineDto[]; summary: { totalItems: number; totalQuantity: number; totalValue: number };
  attachments: { id: string; fileName: string; url: string | null; sizeBytes: number | null }[];
  history: { action: string; status?: string; by: string | null; at: string; comment?: string | null }[];
  createdAt: string | null; displayStatus: string; stage: number | null;
  /** Buttons the document's state allows (StockManagementEndpoints.Actions): edit, delete, post, submit, approve, reject, cancel, verify, return, reverse, issue, release, attach */
  allowedActions?: string[];
}
/** GET stock-management/{path}/summary (StockDocumentListSummary) */
export interface DocSummaryDto { total: number; byStatus: Record<string, number>; postedValue: number; thisMonth: number }
/** One row of GET stock-management/summary */
export interface DocOverviewDto { screen: string; route: string; total: number; draft: number; pendingApproval: number }
/** GET stock-management/availability (StockAvailabilityResponse) */
export interface AvailabilityDto {
  itemId: string; itemCode: string; itemName: string; uom: string; onHand: number; reserved: number; available: number;
  requestedQty: number; balanceQty: number; status: 'Out of Stock' | 'Insufficient' | 'Sufficient' | string; onOrder: number;
}
export interface DocOptionsDto { nextNumber: string | null; projects: OptionDto[]; workOrders: OptionDto[]; people: OptionDto[] }
interface OptionDto { value: string; label: string }

/** A file of a document: one stored with it (id, url) or one picked now (file). */
export interface FileRef { name: string; sizeKb: number; file?: File; id?: string; url?: string }

/** A warehouse, or a store or bin in it. */
export interface Place { warehouseId?: string; storeId?: string; binId?: string }

// ===== Places =====

const named = (x: { code: string; name: string }) => (x.name && x.name !== x.code ? `${x.code} – ${x.name}` : x.code);
const active = <T extends { status: string }>(rows: T[]) => rows.filter((r) => r.status === 'Active');

/** Warehouses, stores and bins for the pickers (what the demo works out when it starts). */
export async function loadLocations(api: InventoryApi): Promise<void> {
  await loadPlaces(api);
  fill(LOCATIONS, active(WAREHOUSES).map((w) => ({
    name: `${w.code} – ${w.name}`,
    stores: active(STORES).filter((s) => s.warehouse === w.code).map((s) => ({
      name: named(s), bins: active(BINS).filter((b) => b.warehouse === w.code && b.store === s.code).map(named),
    })),
  })));
  fill(WAREHOUSE_NAMES, LOCATIONS.map((w) => w.name));
}

/** The records behind the labels picked on a form. */
export function placeOf(warehouse: string, store = '', bin = ''): Place {
  const w = WAREHOUSES.find((x) => `${x.code} – ${x.name}` === warehouse);
  const s = w && store ? STORES.find((x) => x.warehouse === w.code && named(x) === store) : undefined;
  const b = w && s && bin ? BINS.find((x) => x.warehouse === w.code && x.store === s.code && named(x) === bin) : undefined;
  return { warehouseId: w?.id, storeId: s?.id, binId: b?.id };
}

/** The labels of a document's place, as the pickers show them. */
export function labelsOf(p: PlaceDto | null): { warehouse: string; store: string; bin: string } {
  const label = (code: string | null, name: string | null) => (code ? named({ code, name: name ?? '' }) : '');
  return { warehouse: p?.warehouseCode ? `${p.warehouseCode} – ${p.warehouseName ?? ''}` : '', store: label(p?.storeCode ?? null, p?.storeName ?? null), bin: label(p?.binCode ?? null, p?.binName ?? null) };
}

const POINTS = new Map<string, Place>();

/** Warehouses and their stores in one list (Stock Transfer). A store name used in two warehouses gets its warehouse added. */
export function transferPoints(): string[] {
  POINTS.clear();
  for (const w of active(WAREHOUSES)) {
    POINTS.set(`${w.code} – ${w.name}`, { warehouseId: w.id });
    for (const s of active(STORES).filter((x) => x.warehouse === w.code)) {
      const label = named(s);
      POINTS.set(POINTS.has(label) ? `${label} (${w.code})` : label, { warehouseId: w.id, storeId: s.id });
    }
  }
  return [...POINTS.keys()];
}

export function pointOf(label: string): Place {
  return POINTS.get(label) ?? {};
}

export function pointLabelOf(p: PlaceDto | null): string {
  if (!p) return '';
  const known = [...POINTS].find(([, x]) => x.warehouseId === p.warehouseId && (x.storeId ?? null) === p.storeId);
  const l = labelsOf(p);
  return known?.[0] ?? (l.store || l.warehouse);
}

// ===== Stock levels =====

interface BalanceDto { itemCode: string | null; warehouseId: string; binId: string | null; quantityOnHand: number; quantityAvailable: number }
const STOCK = signal(new Map<string, BalanceDto[]>());

/** Every stock balance, by item code, so that the forms can check quantities while they are filled in. */
export async function loadStock(api: InventoryApi): Promise<void> {
  const byItem = new Map<string, BalanceDto[]>();
  for (const b of await api.all<BalanceDto>('stock')) {
    const code = b.itemCode ?? '';
    byItem.set(code, [...(byItem.get(code) ?? []), b]);
  }
  STOCK.set(byItem);
}

/** On hand and available (not reserved) quantity of an item in a warehouse, store or bin. */
export function stockAt(place: Place, code: string): { onHand: number; available: number } {
  const total = { onHand: 0, available: 0 };
  if (!place.warehouseId) return total;
  const store = place.storeId ? STORES.find((s) => s.id === place.storeId) : undefined;
  const bins = place.binId ? [place.binId] : store ? BINS.filter((b) => b.store === store.code && b.warehouse === store.warehouse).map((b) => b.id) : null;
  for (const b of STOCK().get(code) ?? []) {
    if (b.warehouseId !== place.warehouseId || (bins && !bins.includes(b.binId ?? ''))) continue;
    total.onHand += b.quantityOnHand;
    total.available += b.quantityAvailable;
  }
  return total;
}

/** Where most of an item lies; undefined when there is none. */
export function mainPlaceOf(code: string): { warehouseId: string; binId?: string } | undefined {
  const [most] = [...(STOCK().get(code) ?? [])].sort((a, b) => b.quantityOnHand - a.quantityOnHand);
  return most && most.quantityOnHand > 0 ? { warehouseId: most.warehouseId, binId: most.binId ?? undefined } : undefined;
}

/** Items, places, stock and settings: what every stock form needs. */
export async function loadStockForm(api: InventoryApi): Promise<void> {
  await Promise.all([loadCatalog(api), loadLocations(api), loadStock(api), api.loadSettings()]);
}

// ===== Documents =====

const url = (path: DocPath, rest = '') => `stock-management/${path}${rest}`;

export function docOptions(api: InventoryApi, path: DocPath): Promise<DocOptionsDto> {
  return api.get<DocOptionsDto>(url(path, '/form-options'));
}

/** Every document of a kind with its lines and files, newest first. Cancelled and reversed ones have no place on the screens. */
export async function listDocs(api: InventoryApi, path: DocPath): Promise<DocDto[]> {
  return (await api.all<DocDto>(url(path), { details: true })).filter((d) => d.status !== 'Cancelled' && d.status !== 'Reversed');
}

export function filesOf(d: DocDto): FileRef[] {
  return d.attachments.map((a) => ({ id: a.id, name: a.fileName, url: a.url ?? undefined, sizeKb: Math.max(1, Math.round((a.sizeBytes ?? 0) / 1024)) }));
}

/** When the document last went through a step; '' when it did not. */
export function stepAt(d: DocDto, ...actions: string[]): string {
  return [...d.history].reverse().find((h) => actions.includes(h.action))?.at ?? '';
}

export interface DocForm {
  date: string; type?: string; referenceNo?: string; supplier?: string; reasonCategory?: string; issueToType?: string; issueTo?: string; requestedBy?: string;
  department?: string; project?: string; requiredFrom?: string; requiredTo?: string; remarks?: string; from: Place; to?: Place;
  items: { itemCode: string; quantity: number; orderedQty?: number; unitCost?: number; remarks?: string }[];
}

/**
 * Saves the form as a draft: a new document, or the one with `id`. `stored` are the files it had when it was opened;
 * those no longer in `files` are taken off, newly picked ones are uploaded.
 */
export async function saveDoc(api: InventoryApi, path: DocPath, id: string | undefined, form: DocForm, files: FileRef[] = [], stored: FileRef[] = []): Promise<DocDto> {
  for (const f of files) if (f.file && !f.url) f.url = await api.upload(f.file);
  if (id) {
    for (const gone of stored.filter((s) => s.id && !files.some((f) => f.id === s.id))) {
      await api.delete(url(path, `/${id}/attachments/${gone.id}`));
      stored.splice(stored.indexOf(gone), 1);
    }
  }
  const { from, to, date, requiredFrom, requiredTo, ...rest } = form;
  const body = {
    ...rest, date: utcDay(date), requiredFrom: utcDay(requiredFrom), requiredTo: utcDay(requiredTo), ...from,
    toWarehouseId: to?.warehouseId, toStoreId: to?.storeId, toBinId: to?.binId,
    attachments: files.filter((f) => !f.id && f.url).map((f) => ({ fileName: f.name, url: f.url, sizeBytes: f.file?.size ?? f.sizeKb * 1024 })),
  };
  return id ? api.put<DocDto>(url(path, `/${id}`), body) : api.post<DocDto>(url(path), body);
}

/** A workflow button: post, submit, approve, reject, withdraw, cancel, reverse, release … `comment` goes as StockDocumentActionRequest. */
export function actOn(api: InventoryApi, path: DocPath, id: string, action: string, comment?: string): Promise<DocDto> {
  return api.post<DocDto>(url(path, `/${id}/${action}`), comment?.trim() ? { comment: comment.trim() } : {});
}

/** GET stock-management/{path}/{id}: the whole document as stored now (lines, files, workflow, allowed actions). */
export function getDoc(api: InventoryApi, path: DocPath, id: string): Promise<DocDto> {
  return api.get<DocDto>(url(path, `/${id}`));
}

/** GET stock-management/{path}/summary: counts by status, posted value and this month's documents (KPI cards). */
export function docSummary(api: InventoryApi, path: DocPath): Promise<DocSummaryDto> {
  return api.get<DocSummaryDto>(url(path, '/summary'));
}

/** GET stock-management/summary: totals, drafts and documents awaiting approval for each Stock Management screen. */
export function stockOverview(api: InventoryApi): Promise<DocOverviewDto[]> {
  return api.get<DocOverviewDto[]>('stock-management/summary');
}

/** GET stock-management/availability: on hand, reserved and available stock of an item at a place, against a quantity. */
export function availability(api: InventoryApi, itemId: string, place: Place, quantity: number): Promise<AvailabilityDto> {
  return api.get<AvailabilityDto>('stock-management/availability', { itemId, warehouseId: place.warehouseId, storeId: place.storeId, binId: place.binId, quantity });
}

/** Uploads a file to Media and adds it to a stored document (POST stock-management/{path}/{id}/attachments). */
export async function attachFile(api: InventoryApi, path: DocPath, id: string, file: File): Promise<DocDto> {
  const fileUrl = await api.upload(file);
  return api.post<DocDto>(url(path, `/${id}/attachments`), { fileName: file.name, url: fileUrl, sizeBytes: file.size, contentType: file.type || null });
}

export function deleteDoc(api: InventoryApi, path: DocPath, id: string): Promise<unknown> {
  return api.delete(url(path, `/${id}`));
}

/** Opens a stored file in a new tab; false when it has no address. */
export function openStored(f: FileRef): boolean {
  if (!f.url) return false;
  window.open(f.url, '_blank', 'noopener');
  return true;
}
