import { InventoryApi, fill, whenLabelOf } from '../../api/inventory-api';
import { loadPlaces, warehouseLabelOf } from '../../api/lookups';
import { catalogIcon } from '../../kit';
import { Item, ItemDoc, LedgerRow, MasterEntry, MasterKey } from './item-master.data';

export interface DocDto { id: string; name: string; type: string; url: string | null; addedAt: string | null }

interface ItemDto {
  id: string; itemCode: string; itemName: string; category: string | null; itemGroup: string | null; uom: string; currentStock: number; reservedStock: number;
  onOrder: number; reorderLevel: number; reorderQty: number; leadTimeDays: number | null; unitPrice: number; status: string; description: string | null;
  brand: string | null; model: string | null; attributes: { name: string; value: string | null }[]; attributeTags: string[]; remarks: string | null; documents: DocDto[];
}
interface EntryDto { id: string; code: string; name: string; description: string | null; status: string }

export interface MovementDto {
  transactionNumber: string; transactionType: string; transactionDate: string; quantity: number; signedQuantity: number; warehouseCode: string | null;
  binCode: string | null; toWarehouseCode: string | null; toBinCode: string | null; referenceNumber: string | null; remarks: string | null;
}
export interface BalanceDto { warehouseCode: string | null; binCode: string | null; quantityOnHand: number }

/** Path of each list under the service's root */
const LIST_PATH: Record<MasterKey, string> = {
  categories: 'item-master/categories', uoms: 'item-master/units', attributes: 'item-master/attributes', groups: 'item-master/item-groups',
};

/** What the page starts from (api mode) */
export const LIVE_ITEMS: Item[] = [];
export const LIVE_MASTERS: Record<MasterKey, MasterEntry[]> = { categories: [], uoms: [], attributes: [], groups: [] };
export const NEXT_ITEM = { code: '' };

export const docOf = (d: DocDto): ItemDoc => ({ id: d.id, name: d.name, type: d.type, added: whenLabelOf(d.addedAt) });

export async function loadItemMaster(api: InventoryApi): Promise<void> {
  const keys = Object.keys(LIST_PATH) as MasterKey[];
  const [items, options, , , ...lists] = await Promise.all([
    api.all<ItemDto>('item-master'), api.get<{ nextItemCode: string | null }>('item-master/form-options'), api.loadSettings(), loadPlaces(api),
    ...keys.map((k) => api.all<EntryDto>(LIST_PATH[k], { status: 'Active' })),
  ]);
  NEXT_ITEM.code = options.nextItemCode ?? '';
  // Items store a unit by its code (Nos), everything else by name
  keys.forEach((k, i) => fill(LIVE_MASTERS[k], lists[i].map((e) => (k === 'uoms'
    ? { id: e.id, name: e.code, description: e.description ?? e.name } : { id: e.id, name: e.name, description: e.description ?? '' }))));
  fill(LIVE_ITEMS, items.map((i): Item => ({
    id: i.id, code: i.itemCode, name: i.itemName, category: i.category ?? '', group: i.itemGroup ?? '', uom: i.uom, stock: i.currentStock, reserved: i.reservedStock,
    onOrder: i.onOrder, reorderLevel: i.reorderLevel, reorderQty: i.reorderQty, leadDays: i.leadTimeDays ?? 0, unitPrice: i.unitPrice, active: i.status !== 'Inactive',
    description: i.description ?? '', brand: i.brand ?? '', model: i.model ?? '', specs: i.attributes.map((a) => ({ label: a.name, value: a.value ?? '' })),
    attributes: i.attributeTags, remarks: i.remarks ?? '', docs: i.documents.map(docOf), icon: catalogIcon(i.itemName, i.category ?? ''),
  })));
}

/** Creates (no id) or updates an item. The stock is sent only when it was changed on the form. */
export function saveItemMaster(api: InventoryApi, item: Item, before?: Item): Promise<{ item?: { itemCode: string }; itemCode?: string }> {
  const body = {
    itemCode: before ? item.code : undefined, itemName: item.name, category: item.category, itemGroup: item.group, uom: item.uom,
    currentStock: before && before.stock === item.stock ? undefined : item.stock, reorderLevel: item.reorderLevel, reorderQty: item.reorderQty,
    leadTimeDays: item.leadDays, unitPrice: item.unitPrice, brand: item.brand, model: item.model, description: item.description,
    attributes: item.specs.map((s) => ({ name: s.label, value: s.value })), attributeTags: item.attributes, remarks: item.remarks,
    status: item.active ? 'Active' : 'Inactive',
  };
  return before ? api.put(`item-master/${before.id}`, body) : api.post('item-master', body);
}

export function addMasterEntry(api: InventoryApi, key: MasterKey, e: MasterEntry): Promise<unknown> {
  const body = key === 'uoms' ? { code: e.name, name: e.description || e.name, description: e.description }
    : { name: e.name, description: e.description, ...(key === 'attributes' ? { dataType: 'Text' } : {}) };
  return api.post(LIST_PATH[key], body);
}

export const removeMasterEntry = (api: InventoryApi, key: MasterKey, id: string) => api.delete(`${LIST_PATH[key]}/${id}`);

export interface ItemDetail { ledger: LedgerRow[]; locations: { location: string; bin: string; qty: number }[] }

/** Stock per warehouse and the latest movements of an item. */
export async function itemDetail(api: InventoryApi, id: string): Promise<ItemDetail> {
  const d = await api.get<{ item: ItemDto; balances: BalanceDto[]; recentTransactions: MovementDto[] }>(`item-master/${id}`);
  let balance = d.item.currentStock;
  const ledger = d.recentTransactions.map((t): LedgerRow => {
    const transfer = t.transactionType === 'Transfer';
    const row: LedgerRow = {
      date: whenLabelOf(t.transactionDate), type: t.transactionType, ref: t.transactionNumber,
      location: transfer ? `${placeOf(t)} → ${placeOf({ warehouseCode: t.toWarehouseCode, binCode: t.toBinCode })}` : placeOf(t),
      qtyIn: transfer ? t.quantity : Math.max(0, t.signedQuantity), qtyOut: transfer ? t.quantity : Math.max(0, -t.signedQuantity), balance,
    };
    balance -= t.signedQuantity;
    return row;
  });
  const byWarehouse = new Map<string, { bins: string[]; qty: number }>();
  for (const b of d.balances) {
    const w = byWarehouse.get(b.warehouseCode ?? '') ?? { bins: [], qty: 0 };
    if (b.binCode && !w.bins.includes(b.binCode)) w.bins.push(b.binCode);
    w.qty += b.quantityOnHand;
    byWarehouse.set(b.warehouseCode ?? '', w);
  }
  return { ledger, locations: [...byWarehouse].map(([code, w]) => ({ location: warehouseLabelOf(code), bin: w.bins.join(', ') || '–', qty: w.qty })) };
}

/** "WH-01 / BIN-A11" */
export function placeOf(p: { warehouseCode: string | null; binCode: string | null }): string {
  return [p.warehouseCode, p.binCode].filter(Boolean).join(' / ');
}

/** Uploads a file and attaches it to an item (Item Master and Spare Parts share the item's documents). */
export async function attachItemDoc(api: InventoryApi, itemId: string, file: File): Promise<void> {
  const url = await api.upload(file);
  await api.post(`item-master/${itemId}/documents`, { name: file.name, type: 'Attachment', url, sizeBytes: file.size });
}
