import { InventoryApi } from '../../api/inventory-api';
import { loadPlaces } from '../../api/lookups';
import { Bin, Store, Warehouse } from './warehouse-store-bin.data';

export const NEXT_WAREHOUSE = { code: '' };

export async function loadWarehouses(api: InventoryApi): Promise<void> {
  const [options] = await Promise.all([
    api.get<{ nextWarehouseCode: string }>('warehouses/form-options'), loadPlaces(api), api.loadSettings(),
  ]);
  NEXT_WAREHOUSE.code = options.nextWarehouseCode;
}

/** Creates (no id) or updates a warehouse. */
export function saveWarehouse(api: InventoryApi, w: Omit<Warehouse, 'status' | 'belowReorder' | 'outOfStock'>): Promise<{ code: string }> {
  const body = {
    code: w.code, name: w.name, location: w.location, warehouseType: w.type, inCharge: w.inCharge, contact: w.contact, capacityVolume: w.capacityVolume,
    capacityItems: w.capacityItems, imageUrl: w.image || undefined,
  };
  return w.id ? api.put(`warehouses/${w.id}`, body) : api.post('warehouses', { ...body, code: undefined });
}

/** Adds a store to a warehouse (by id); the service gives it the next code. */
export function addStore(api: InventoryApi, warehouseId: string, s: Pick<Store, 'name' | 'type' | 'inCharge'>): Promise<{ code: string }> {
  return api.post('stores', { warehouseId, name: s.name, storeType: s.type, inCharge: s.inCharge });
}

export function addBin(api: InventoryApi, warehouseId: string, storeId: string, b: Bin): Promise<{ code: string }> {
  return api.post('bins', {
    warehouseId, storeId, code: b.code, name: b.name, capacity: b.capacity, currentItemCount: b.itemCount, occupiedVolume: b.volume, status: b.status,
  });
}
