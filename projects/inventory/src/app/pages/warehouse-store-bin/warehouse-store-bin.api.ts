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

/** Utilization of a warehouse, store or bin (Utilization). */
export interface UtilizationDto {
  capacityItems: number | null; itemsStored: number; itemUtilizationPercent: number | null; capacityVolume: number | null; occupiedVolume: number;
  volumeUtilizationPercent: number | null; status: string;
}

/** GET warehouses/summary (WarehouseSummary): totals over every warehouse. */
export interface WarehouseTotals { total: number; active: number; inactive: number; stores: number; bins: number; totalQuantity: number; stockValue: number }
export function warehouseSummary(api: InventoryApi): Promise<WarehouseTotals> {
  return api.get<WarehouseTotals>('warehouses/summary');
}

/** GET warehouses/hierarchy (HierarchyNode tree): Warehouse › Store › Bin. */
export interface HierarchyNodeDto {
  type: 'Warehouse' | 'Store' | 'Bin'; id: string; code: string; name: string; label: string; status: string; itemsStored: number;
  utilization: UtilizationDto; children: HierarchyNodeDto[];
}
export function locationHierarchy(api: InventoryApi): Promise<HierarchyNodeDto[]> {
  return api.get<HierarchyNodeDto[]>('warehouses/hierarchy');
}

/** GET warehouses/capacity (CapacityReport): how full every warehouse, store and bin is. */
export interface CapacityReportDto {
  overall: UtilizationDto; full: number; nearFull: number; empty: number;
  rows: { level: 'Warehouse' | 'Store' | 'Bin'; id: string; code: string; name: string; parent: string | null; utilization: UtilizationDto }[];
}
export function capacityReport(api: InventoryApi): Promise<CapacityReportDto> {
  return api.get<CapacityReportDto>('warehouses/capacity');
}

/** GET warehouses/{id} (WarehouseDetailResponse): the warehouse as saved now. */
export interface WarehouseDto {
  id: string; code: string; name: string; location: string | null; warehouseType: string | null; inCharge: string | null; contact: string | null;
  capacityVolume: number | null; capacityItems: number | null; status: string; imageUrl: string | null;
}
export async function fetchWarehouse(api: InventoryApi, id: string): Promise<WarehouseDto> {
  return (await api.get<{ warehouse: WarehouseDto }>(`warehouses/${id}`)).warehouse;
}

/** StoreResponse (GET warehouses/{id}/stores, GET stores/{id}) */
export interface StoreDto {
  id: string; warehouseId: string; warehouseCode: string | null; warehouseName: string | null; code: string; name: string; storeType: string | null; inCharge: string | null;
  description: string | null; status: string; binCount: number; stock: { totalQuantity: number; distinctItems: number; stockValue: number }; utilization: UtilizationDto;
}
/** BinResponse (GET warehouses/{id}/bins, GET bins/{id}) */
export interface BinDto {
  id: string; warehouseId: string; warehouseCode: string | null; storeId: string | null; storeCode: string | null; code: string; name: string | null; capacity: number | null;
  currentItemCount: number; occupiedVolume: number; quantityOnHand: number; availableCapacity: number | null; utilization: UtilizationDto; zone: string | null;
  aisle: string | null; rack: string | null; shelf: string | null; description: string | null; status: string;
}

/** The warehouse's stores and bins: GET warehouses/{id}/stores and GET warehouses/{id}/bins. */
export async function warehousePlaces(api: InventoryApi, id: string): Promise<{ stores: StoreDto[]; bins: BinDto[] }> {
  const [stores, bins] = await Promise.all([api.all<StoreDto>(`warehouses/${id}/stores`), api.all<BinDto>(`warehouses/${id}/bins`)]);
  return { stores, bins };
}

/** GET stores/{id}: one store with its stock and utilization. */
export function fetchStore(api: InventoryApi, id: string): Promise<StoreDto> {
  return api.get<StoreDto>(`stores/${id}`);
}

/** GET bins/{id}: one bin with its stock, capacity and position. */
export function fetchBin(api: InventoryApi, id: string): Promise<BinDto> {
  return api.get<BinDto>(`bins/${id}`);
}
