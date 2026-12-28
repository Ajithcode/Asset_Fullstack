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

export async function loadExpiryItems(api: InventoryApi): Promise<void> {
  fill(LIVE_ITEMS, (await api.all<ExpiryDto>(ROOT)).map((d): ExpiryItem => {
    const state = d.disposition === 'Disposed' ? 'Disposed' : d.disposition === 'Returned to Supplier' ? 'Returned' : 'Active';
    // A closed row shows what was disposed of or returned
    const gone = state === 'Active' ? null : [...d.history].reverse().find((h) => h.action === 'Dispose' || h.action === 'Return')?.quantity;
    return {
      id: numberOf(d.id), dbId: d.id, code: d.itemCode, name: d.itemName ?? '', spec: d.specification ?? '', category: groupOf(d.category ?? ''), batch: d.batchNo,
      expiry: dayOf(d.expiryDate), qty: d.availableQty || (gone ?? 0), warehouse: d.warehouseCode ?? '', bin: d.binCode ?? '', state,
    };
  }));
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
