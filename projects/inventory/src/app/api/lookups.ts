import { ITEM_CATALOG, catalogIcon } from '../kit';
import { BINS, Bin, STORES, Store, WAREHOUSES, Warehouse } from '../pages/warehouse-store-bin/warehouse-store-bin.data';
import { InventoryApi, fill } from './inventory-api';

/** Lists several screens pick from, read from the service into the shared arrays. */

interface PickerItemDto {
  itemId: string; itemCode: string; itemName: string; specification: string | null; category: string | null; uom: string; unitCost: number;
  onHand: number; reserved: number; available: number; batchTracked: boolean; onOrder: number;
}

/** The item pickers, barcode scan and item icons. */
export async function loadCatalog(api: InventoryApi): Promise<void> {
  const rows = await api.all<PickerItemDto>('stock-management/items');
  fill(ITEM_CATALOG, rows.map((i) => ({
    id: i.itemId, code: i.itemCode, name: i.itemName, spec: i.specification ?? '', uom: i.uom, category: i.category ?? '', type: 'Spare Part' as const,
    unitCost: i.unitCost, icon: catalogIcon(i.itemName, i.category ?? ''), onHand: i.onHand, reserved: i.reserved, batchTracked: i.batchTracked, onOrder: i.onOrder,
  })));
}

interface FiguresDto { totalQuantity: number; lowStockItems: number; outOfStockItems: number }
interface WarehouseDto {
  id: string; code: string; name: string; location: string | null; warehouseType: string | null; inCharge: string | null; contact: string | null;
  capacityVolume: number | null; capacityItems: number | null; imageUrl: string | null; status: string; stock: FiguresDto;
}
interface StoreDto { id: string; code: string; name: string; warehouseCode: string | null; storeType: string | null; inCharge: string | null; status: string }
interface BinDto {
  id: string; code: string; name: string | null; storeCode: string | null; warehouseCode: string | null; capacity: number | null; currentItemCount: number;
  occupiedVolume: number; quantityOnHand: number; status: string;
}

const statusOf = (s: string) => (s === 'Inactive' ? 'Inactive' as const : 'Active' as const);

/** Warehouses, stores and bins. */
export async function loadPlaces(api: InventoryApi): Promise<void> {
  const [warehouses, stores, bins] = await Promise.all([api.all<WarehouseDto>('warehouses'), api.all<StoreDto>('stores'), api.all<BinDto>('bins')]);
  fill(WAREHOUSES, warehouses.map((w): Warehouse => ({
    id: w.id, code: w.code, name: w.name, location: w.location ?? '', type: w.warehouseType ?? '', inCharge: w.inCharge ?? '', contact: w.contact ?? '',
    capacityVolume: w.capacityVolume ?? 0, capacityItems: w.capacityItems ?? 0, status: statusOf(w.status), belowReorder: w.stock.lowStockItems,
    outOfStock: w.stock.outOfStockItems, image: w.imageUrl ?? '',
    // Stock kept in the warehouse but not in one of its bins
    unbinned: Math.max(0, w.stock.totalQuantity - bins.filter((b) => b.warehouseCode === w.code).reduce((t, b) => t + b.quantityOnHand, 0)),
  })));
  fill(STORES, stores.map((s): Store => ({
    id: s.id, code: s.code, name: s.name, warehouse: s.warehouseCode ?? '', type: s.storeType ?? '', inCharge: s.inCharge ?? '—', status: statusOf(s.status),
  })));
  fill(BINS, bins.map((b): Bin => ({
    id: b.id, code: b.code, name: b.name ?? b.code, store: b.storeCode ?? '', warehouse: b.warehouseCode ?? '', itemCount: b.currentItemCount,
    capacity: b.capacity ?? 0, volume: b.occupiedVolume, status: statusOf(b.status),
  })));
}

/** "WH-01 – Mumbai Main" for a warehouse code, as the pickers show it. */
export function warehouseLabelOf(code: string | null | undefined): string {
  const w = WAREHOUSES.find((x) => x.code === code);
  return w ? `${w.code} – ${w.name}` : code ?? '';
}

export async function supplierNames(api: InventoryApi): Promise<string[]> {
  return (await api.all<{ supplierName: string; status: string }>('suppliers')).filter((s) => s.status === 'Active').map((s) => s.supplierName);
}

/** Codes of the active units of measure. */
export async function unitCodes(api: InventoryApi): Promise<string[]> {
  return (await api.all<{ code: string }>('item-master/units', { status: 'Active' })).map((u) => u.code);
}

/** Names of the active item categories. */
export async function categoryNames(api: InventoryApi): Promise<string[]> {
  return (await api.all<{ name: string }>('item-categories', { status: 'Active' })).map((c) => c.name);
}

export async function appendMissing(target: string[], rows: Promise<string[]>): Promise<void> {
  for (const row of await rows) if (row && !target.includes(row)) target.push(row);
}
