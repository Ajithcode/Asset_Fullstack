import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from 'shared-ui';
import { InventoryApi, dayOf, fill, idNumbers, utcDay } from '../../api/inventory-api';
import { loadCatalog, loadPlaces } from '../../api/lookups';
import { catalogItem } from '../../kit';
import { WAREHOUSES as PLACES } from '../warehouse-store-bin/warehouse-store-bin.data';
import { DEFAULT_THRESHOLDS, ExpiryCategory, ExpiryItem, Thresholds, WAREHOUSES } from './expiry-management.data';

const ROOT = 'expiry-management';
const EMAIL = 'Email';
const numberOf = idNumbers();

interface ExpiryDto {
  id: string; itemCode: string; itemName: string | null; specification: string | null; category: string | null; batchNo: string; expiryDate: string;
  availableQty: number; warehouseCode: string | null; binCode: string | null; disposition: string; history: { action: string; quantity: number | null }[];
}
/** GET expiry-management/summary (ExpirySummary): open lots by state, as the service counts them. */
export interface ExpirySummaryDto {
  totalItems: number; expired: number; expiringSoon: number; critical: number; upcoming: number; valid: number; quarantined: number; disposed: number;
  expiredValue: number; valueAtRisk: number; warningDays: number;
}
/** GET expiry-management/alerts (ExpiryAlert): open lots that crossed one of the alert days. */
export interface ExpiryAlertDto {
  id: string; itemCode: string; itemName: string | null; batchNo: string; location: string; expiryDate: string; daysToExpiry: number; severity: string; alertDay: number;
  availableQty: number; message: string;
}
interface Option { value: string; label: string }
/** GET expiry-management/form-options (ExpiryFormOptions): batches of the picked item, bins of the picked warehouse. */
export interface ExpiryFormOptionsDto {
  batchNoPlaceholder: string; items: Option[]; batches: Option[]; warehouses: Option[]; bins: Option[]; categories: string[]; expiryStates: string[];
  dispositions: string[]; actions: string[]; alertChannels: string[];
}
interface SettingsDto { criticalDays: number; warningDays: number; noticeDays: number; channels: string[]; rowsPerPage: number; hideClosed: boolean }

/** What the screen opens with. */
export const LIVE_ITEMS: ExpiryItem[] = [];
export const LIVE_SETTINGS = { pageSize: 5, hideClosed: false, email: true };
let channels: string[] = [];

export async function loadExpiry(api: InventoryApi): Promise<void> {
  // Nothing of the demo is left when the service cannot be read
  fill(WAREHOUSES, []);
  // Batches in stock that got an expiry date since the last visit. Who may only view sees what is there already.
  await api.post(`${ROOT}/sync`).catch(() => undefined);
  const [settings] = await Promise.all([api.get<SettingsDto>(`${ROOT}/settings`), loadExpiryItems(api), loadCatalog(api), loadPlaces(api)]);
  useSettings(settings);
  fill(WAREHOUSES, PLACES.filter((w) => w.status === 'Active').map((w) => w.code));
}

function itemOf(d: ExpiryDto): ExpiryItem {
  const state = d.disposition === 'Disposed' ? 'Disposed' : d.disposition === 'Returned to Supplier' ? 'Returned' : 'Active';
  // A closed row shows what was disposed of or returned
  const gone = state === 'Active' ? null : [...d.history].reverse().find((h) => h.action === 'Dispose' || h.action === 'Return')?.quantity;
  return {
    id: numberOf(d.id), dbId: d.id, code: d.itemCode, name: d.itemName ?? '', spec: d.specification ?? '', category: groupOf(d.category ?? ''), batch: d.batchNo,
    expiry: dayOf(d.expiryDate), qty: d.availableQty || (gone ?? 0), warehouse: d.warehouseCode ?? '', bin: d.binCode ?? '', state,
  };
}

export async function loadExpiryItems(api: InventoryApi): Promise<void> {
  fill(LIVE_ITEMS, (await api.all<ExpiryDto>(ROOT)).map(itemOf));
}

/** GET expiry-management/{id}: one lot as saved now (keeps the row's screen number). */
export async function getExpiry(api: InventoryApi, row: ExpiryItem): Promise<ExpiryItem> {
  return { ...itemOf(await api.get<ExpiryDto>(`${ROOT}/${encodeURIComponent(row.dbId!)}`)), id: row.id };
}

export const expirySummary = (api: InventoryApi) => api.get<ExpirySummaryDto>(`${ROOT}/summary`);
export const expiryAlerts = (api: InventoryApi) => api.get<ExpiryAlertDto[]>(`${ROOT}/alerts`);

/** Form lists: batches of the item (by code) and bins of the warehouse (by code). */
export function expiryFormOptions(api: InventoryApi, itemCode: string, warehouseCode: string): Promise<ExpiryFormOptionsDto> {
  return api.get<ExpiryFormOptionsDto>(`${ROOT}/form-options`, {
    itemId: catalogItem(itemCode)?.id, warehouseId: PLACES.find((w) => w.code === warehouseCode)?.id,
  });
}

/**
 * GET expiry-management/export: the service's CSV with the filters it supports (search, warehouse, expiry state).
 * Read as a file, so it goes through HttpClient directly (the auth interceptor still applies).
 */
export async function downloadExpiryExport(http: HttpClient, filters: { search?: string; warehouseCode?: string; state?: string }): Promise<void> {
  let params = new HttpParams();
  const warehouseId = filters.warehouseCode ? PLACES.find((w) => w.code === filters.warehouseCode)?.id : undefined;
  for (const [k, v] of Object.entries({ search: filters.search, warehouseId, state: filters.state })) if (v) params = params.set(k, v);
  const res = await firstValueFrom(http.get(`${environment.inventoryApiUrl}api/inventory/${ROOT}/export`, { params, responseType: 'blob', observe: 'response' }));
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(res.headers.get('content-disposition') ?? '')?.[1] ?? `expiry-items-${new Date().toISOString().slice(0, 10)}.csv`;
  const url = URL.createObjectURL(res.body!);
  const a = document.createElement('a');
  a.href = url;
  a.download = decodeURIComponent(name);
  a.click();
  URL.revokeObjectURL(url);
}

/** Item category → expiry reporting category. */
function groupOf(category: string): ExpiryCategory {
  const c = category.toLowerCase();
  if (/mechanic|hvac/.test(c)) return 'Mechanical Spares';
  if (c.includes('electric')) return 'Electrical Spares';
  if (/chemical|fluid|lubricant|oil/.test(c)) return 'Chemicals & Fluids';
  return /consumable|clean/.test(c) ? 'Consumables' : 'Others';
}

function useSettings(s: SettingsDto): void {
  Object.assign(DEFAULT_THRESHOLDS, { critical: s.criticalDays, warning: s.warningDays, notice: s.noticeDays } satisfies Thresholds);
  channels = s.channels;
  Object.assign(LIVE_SETTINGS, { pageSize: s.rowsPerPage, hideClosed: s.hideClosed, email: channels.includes(EMAIL) });
}

export async function saveThresholds(api: InventoryApi, t: Thresholds, email: boolean): Promise<void> {
  const others = channels.filter((c) => c !== EMAIL);
  useSettings(await api.put<SettingsDto>(`${ROOT}/settings`, {
    criticalDays: t.critical, warningDays: t.warning, noticeDays: t.notice, channels: email ? [...others, EMAIL] : others,
  }));
}

export async function saveTableSettings(api: InventoryApi, pageSize: number, hideClosed: boolean): Promise<void> {
  useSettings(await api.put<SettingsDto>(`${ROOT}/settings`, { rowsPerPage: pageSize, hideClosed }));
}

export function saveExpiry(api: InventoryApi, id: string | undefined, f: { code: string; batch: string; expiry: string; qty: number; warehouse: string; bin: string }): Promise<unknown> {
  const body = {
    itemId: catalogItem(f.code)?.id, batchNo: f.batch, expiryDate: utcDay(f.expiry), availableQty: f.qty, warehouseId: PLACES.find((w) => w.code === f.warehouse)?.id, binId: f.bin,
  };
  return id ? api.put(`${ROOT}/${id}`, body) : api.post(ROOT, body);
}

export function actOnExpiry(api: InventoryApi, id: string, action: 'Dispose' | 'Return' | 'Reopen'): Promise<unknown> {
  return api.post(`${ROOT}/${id}/actions`, { action });
}

/** DELETE expiry-management/{id}: removes a record; 409 when it was disposed / returned with stock entries (kept for the audit trail). */
export function deleteExpiry(api: InventoryApi, id: string): Promise<unknown> {
  return api.delete(`${ROOT}/${id}`);
}
