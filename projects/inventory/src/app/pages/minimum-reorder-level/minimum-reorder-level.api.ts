import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from 'shared-ui';
import { InventoryApi, fill } from '../../api/inventory-api';
import { appendMissing, loadCatalog, loadPlaces } from '../../api/lookups';
import { WAREHOUSES as PLACES } from '../warehouse-store-bin/warehouse-store-bin.data';
import { METHODS, ReorderItem, ReorderMethod, WAREHOUSES } from './minimum-reorder-level.data';

interface LevelDto {
  id: string; itemId: string; itemCode: string; itemName: string | null; specification: string | null; category: string | null; warehouseId: string;
  warehouseCode: string | null; binId: string | null; binCode: string | null; currentStock: number; minimumLevel: number; reorderLevel: number; maximumLevel: number | null;
  reorderQuantity: number; leadTimeDays: number; reorderMethod: ReorderMethod; openRequestNumber: string | null;
}
const ROOT = 'minimum-reorder-level';

/** GET minimum-reorder-level/summary (ReorderSummary). */
export interface ReorderSummaryDto {
  total: number; belowMinimum: number; atReorderLevel: number; adequate: number; overstock: number; suggestions: number; onOrder: number; suggestedValue: number;
}
/** GET minimum-reorder-level/suggestions (ReorderSuggestionRow): rows at or below their reorder level, Below Minimum first. */
export interface ReorderSuggestionDto {
  id: string; itemCode: string; itemName: string | null; location: string; currentStock: number; minimumLevel: number; reorderLevel: number; reorderQty: number;
  reorderMethod: string; status: string; severity: string; unitCost: number; estimatedCost: number; supplier: string | null; leadTimeDays: number; openRequestNumber: string | null;
}
/** GET minimum-reorder-level/chart (ReorderChartPoint). */
export interface ReorderChartPointDto {
  id: string; label: string; location: string; currentStock: number; reorderLevel: number; minimumLevel: number; maximumLevel: number | null; status: string;
}
/** Purchase request raised from the reorder rows (PurchaseRequestResponse). */
export interface PurchaseRequestDto {
  id: string; requestNumber: string; status: string; requiredBy: string | null; remarks: string | null;
  lines: { reorderLevelId: string | null; itemId: string; itemCode: string; itemName: string | null; warehouseCode: string | null; currentStock: number; quantity: number;
    uom: string | null; unitCost: number; supplier: string | null }[];
  lineCount: number; totalQuantity: number; totalCost: number; createdBy: string | null; createdAt: string | null; updatedBy: string | null; updatedAt: string | null;
}
/** Statuses a request can be moved to (PurchaseRequestStatuses; Requested is where it starts). */
export const PR_STATUSES = ['Approved', 'Ordered', 'Received', 'Cancelled'];

/** List / chart / export filters as the service takes them (codes are turned into ids). */
export interface ReorderFilters { search?: string; warehouseCode?: string; status?: string; category?: string }
function filterQuery(f: ReorderFilters): Record<string, string | undefined> {
  return { search: f.search || undefined, warehouseId: f.warehouseCode ? warehouseIdOf(f.warehouseCode) || undefined : undefined, status: f.status || undefined,
    category: f.category || undefined };
}

export interface ReorderPrefs { defaultLeadTimeDays: number; defaultReorderMethod: ReorderMethod; rowsPerPage: number }

export const LIVE_LEVELS: ReorderItem[] = [];
export const LIVE_PREFS: ReorderPrefs = { defaultLeadTimeDays: 7, defaultReorderMethod: 'By Quantity', rowsPerPage: 5 };

/** The page keys its rows by number; each level keeps its number while the app is open */
const NUMBERS = new Map<string, number>();
function numberOf(id: string): number {
  const n = NUMBERS.get(id) ?? NUMBERS.size + 1;
  NUMBERS.set(id, n);
  return n;
}

export async function loadReorderLevels(api: InventoryApi): Promise<void> {
  fill(WAREHOUSES, []); // nothing of the demo is left when the service cannot be read
  const [rows, prefs] = await Promise.all([
    api.all<LevelDto>('minimum-reorder-level'), api.get<ReorderPrefs>('minimum-reorder-level/settings'), loadCatalog(api), loadPlaces(api),
    appendMissing(METHODS, api.get<{ reorderMethods: string[] }>('minimum-reorder-level/form-options').then((o) => o.reorderMethods)),
  ]);
  Object.assign(LIVE_PREFS, prefs);
  fill(WAREHOUSES, PLACES.map((w) => w.code));
  fill(LIVE_LEVELS, rows.map(levelOf));
}

const levelOf = (r: LevelDto): ReorderItem => ({
  id: numberOf(r.id), levelId: r.id, itemId: r.itemId, warehouseId: r.warehouseId, binId: r.binId ?? '', onRequest: r.openRequestNumber ?? '', code: r.itemCode,
  iconCode: r.itemCode, name: r.itemName ?? '', spec: r.specification ?? '', category: r.category ?? '', warehouse: r.warehouseCode ?? '', bin: r.binCode ?? '',
  stock: r.currentStock, min: r.minimumLevel, reorder: r.reorderLevel, max: r.maximumLevel, reorderQty: r.reorderQuantity, leadTime: r.leadTimeDays, method: r.reorderMethod,
});

/** GET minimum-reorder-level/{id}: one row as saved now. */
export async function getLevel(api: InventoryApi, levelId: string): Promise<ReorderItem> {
  return levelOf(await api.get<LevelDto>(`${ROOT}/${encodeURIComponent(levelId)}`));
}

export const reorderSummary = (api: InventoryApi) => api.get<ReorderSummaryDto>(`${ROOT}/summary`);
export const reorderSuggestions = (api: InventoryApi) => api.get<ReorderSuggestionDto[]>(`${ROOT}/suggestions`);

/** GET minimum-reorder-level/chart: the rows of the list page with the same filters. */
export function reorderChart(api: InventoryApi, f: ReorderFilters, page: number, pageSize: number): Promise<ReorderChartPointDto[]> {
  return api.get<ReorderChartPointDto[]>(`${ROOT}/chart`, { ...filterQuery(f), page, pageSize });
}

/** GET minimum-reorder-level/export: the service's CSV (re-importable), same filters as the list. Read as a file through HttpClient. */
export async function downloadReorderExport(http: HttpClient, f: ReorderFilters): Promise<void> {
  let params = new HttpParams();
  for (const [k, v] of Object.entries(filterQuery(f))) if (v) params = params.set(k, v);
  const res = await firstValueFrom(http.get(`${environment.inventoryApiUrl}api/inventory/${ROOT}/export`, { params, responseType: 'blob', observe: 'response' }));
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(res.headers.get('content-disposition') ?? '')?.[1] ?? `reorder-levels-${new Date().toISOString().slice(0, 10)}.csv`;
  const url = URL.createObjectURL(res.body!);
  const a = document.createElement('a');
  a.href = url;
  a.download = decodeURIComponent(name);
  a.click();
  URL.revokeObjectURL(url);
}

// ---- Purchase requests raised from the reorder rows ----
export const listPurchaseRequests = (api: InventoryApi) => api.all<PurchaseRequestDto>(`${ROOT}/purchase-requests`);
export const getPurchaseRequest = (api: InventoryApi, id: string) => api.get<PurchaseRequestDto>(`${ROOT}/purchase-requests/${encodeURIComponent(id)}`);
/** PUT .../purchase-requests/{id}/status: Approved (from Requested), Ordered, Received or Cancelled; closing frees its rows. */
export const setPurchaseRequestStatus = (api: InventoryApi, id: string, status: string, remarks?: string) =>
  api.put<PurchaseRequestDto>(`${ROOT}/purchase-requests/${encodeURIComponent(id)}/status`, { status, remarks: remarks || null });
/** DELETE .../purchase-requests/{id}: only a request still at Requested (else cancel it). */
export const deletePurchaseRequest = (api: InventoryApi, id: string) => api.delete(`${ROOT}/purchase-requests/${encodeURIComponent(id)}`);

export interface LevelValues { stock: number; min: number; reorder: number; max: number | null; reorderQty: number; leadTime: number | null; method: ReorderMethod }

/** Sets the levels of an item in a warehouse (updates the row it already has there). */
export function saveLevel(api: InventoryApi, itemId: string, warehouseId: string, bin: string, v: LevelValues, levelId?: string): Promise<unknown> {
  const body = {
    itemId, warehouseId, binId: bin, currentStock: v.stock, minimumLevel: v.min, reorderLevel: v.reorder, maximumLevel: v.max, reorderQuantity: v.reorderQty,
    leadTimeDays: v.leadTime, reorderMethod: v.method,
  };
  return levelId ? api.put(`minimum-reorder-level/${levelId}`, body) : api.post('minimum-reorder-level', body);
}

export const warehouseIdOf = (code: string) => PLACES.find((w) => w.code === code)?.id ?? '';

export async function importLevels(api: InventoryApi, rows: ReorderItem[]): Promise<string> {
  const r = await api.post<{ added: number; updated: number; failed: { itemCode: string | null; errors: string[] }[] }>('minimum-reorder-level/import', {
    rows: rows.map((x) => ({
      itemCode: x.code, warehouseCode: x.warehouse, binCode: x.bin, currentStock: x.stock, minimumLevel: x.min, reorderLevel: x.reorder, maximumLevel: x.max,
      reorderQuantity: x.reorderQty, leadTimeDays: x.leadTime, reorderMethod: x.method,
    })),
  });
  const f = r.failed[0];
  return `Imported: ${r.updated} updated, ${r.added} added${f ? `, ${r.failed.length} refused (${f.itemCode}: ${f.errors[0]})` : ''}.`;
}
