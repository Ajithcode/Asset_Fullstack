import { InventoryApi } from '../../api/inventory-api';
import { MasterKey } from './item-master.data';

// Shapes below follow the Inventory service contracts (DashboardResponse, StockTransactionResponse, ItemMasterListContracts).

/** GET /dashboard (DashboardResponse) – the headline figures shown on the Item Master landing. */
export interface DashboardDto {
  totalItems: number; totalStockValue: number; lowStockItems: number; outOfStockItems: number; openReservations: number; transactionsToday: number; warehouses: number;
}

/** One stock movement (StockTransactionResponse). */
export interface TxDto {
  id: string; transactionNumber: string; transactionType: string; direction: string; transactionDate: string; itemId: string; itemCode: string | null;
  itemName: string | null; uom: string | null; quantity: number; unitCost: number; totalCost: number; warehouseCode: string | null; binCode: string | null;
  toWarehouseCode: string | null; toBinCode: string | null; batchNo: string | null; referenceType: string | null; referenceNumber: string | null;
  sourceModule: string | null; externalReference: string | null; supplier: string | null; reason: string | null; remarks: string | null;
  balanceAfter: number | null; status: string; reversalOfId: string | null; reversedById: string | null; reversedAt: string | null; reversedBy: string | null;
  createdBy: string | null; createdAt: string | null; signedQuantity: number;
}
export interface TxPage { items: TxDto[]; total: number; page: number; pageSize: number }
/** GET /transactions/summary (TransactionSummary): every item, last 30 days unless from / to are given. */
export interface TxSummary { from: string; to: string; total: number; receivedValue: number; issuedValue: number; reversed: number }
/** GET /transactions/form-options (TransactionFormOptions) – the filter lists. */
export interface TxOptions { transactionTypes: string[]; statuses: string[] }
export interface TxQuery { itemId: string; transactionType?: string; status?: string; page: number; pageSize: number }

export const dashboard = (api: InventoryApi) => api.get<DashboardDto>('dashboard');
export const txList = (api: InventoryApi, q: TxQuery) => api.get<TxPage>('transactions', { ...q });
export const txSummary = (api: InventoryApi) => api.get<TxSummary>('transactions/summary');
export const txOptions = (api: InventoryApi) => api.get<TxOptions>('transactions/form-options');
export const txGet = (api: InventoryApi, id: string) => api.get<TxDto>(`transactions/${id}`);
/** POST /transactions/{id}/reverse – a reason is required; a reversal or an already reversed entry is refused by the service. */
export const txReverse = (api: InventoryApi, id: string, reason: string) => api.post<TxDto>(`transactions/${id}/reverse`, { reason });

/** GET /item-master/by-code/{code}: the item's detail, or 404. */
export const itemByCode = (api: InventoryApi, code: string) =>
  api.get<{ item: { id: string; itemCode: string } }>(`item-master/by-code/${encodeURIComponent(code)}`);

// ---------------------------------------------------------------- Item Master tabs (Categories, Units, Attributes, Item Groups)

/** GET /item-master/lists/form-options (ListEntryFormOptions). */
export interface ListOptions { statuses: string[]; uomTypes: string[]; attributeDataTypes: string[]; categories: string[]; icons: string[] }
export const listOptions = (api: InventoryApi) => api.get<ListOptions>('item-master/lists/form-options');

/** Path of each tab under /api/inventory/item-master. */
export const TAB_PATH: Record<MasterKey, string> = {
  categories: 'item-master/categories', uoms: 'item-master/units', attributes: 'item-master/attributes', groups: 'item-master/item-groups',
};

/** The Edit form of one tab entry: the fields every tab shares, plus each tab's own. */
export interface EntryForm {
  code: string; name: string; description: string; status: string;
  // Units of Measure
  uomType: string; decimalPlaces: number | null;
  // Attributes
  dataType: string; unit: string; options: string; categories: string[]; isRequired: boolean;
  // Categories
  parentCategoryId: string; defaultUom: string; glAccount: string; trackBatch: boolean; trackSerial: boolean; lowStockAlerts: boolean;
  /** Kept as read so a save does not change them */
  sortOrder: number | null; color: string | null; icon: string | null;
}

/** GET /item-master/categories/{id} (ItemCategoryDetailResponse). */
export interface CategoryDetail {
  category: {
    id: string; code: string; name: string; description: string | null; color: string | null; icon: string; sortOrder: number; status: string;
    parentCategoryId: string | null; defaultUom: string | null; glAccount: string | null; trackBatch: boolean; trackSerial: boolean; lowStockAlerts: boolean;
  };
  summary: { totalItems: number; activeItems: number; inactiveItems: number; minStockAlerts: number; reorderItems: number; stockValue: number };
  links: { itemGroups: number; attributes: number; defaultUom: string; glAccount: string | null; subCategories: number };
}
/** GET /item-master/categories/form-options (ItemCategoryFormOptions). */
export interface CategoryOptions { codePrefix: string; parentCategories: { value: string; label: string }[]; units: string[]; glAccounts: string[] }
/** GET /item-master/categories/{id}/attributes (CategoryAttributeResponse). */
export interface CategoryAttr { id: string; code: string; name: string; dataType: string; isRequired: boolean; allCategories: boolean; status: string }
/** GET /item-master/categories/{id}/items – the category's items (ItemMasterResponse). */
export interface CategoryItem { id: string; itemCode: string; itemName: string; uom: string; currentStock: number; displayStatus?: string; status: string }
/** GET /item-master/categories/summary (ItemCategoryListSummary). */
export interface CategoriesSummary { total: number; active: number; inactive: number; topLevel: number }

export const categoriesSummary = (api: InventoryApi) => api.get<CategoriesSummary>('item-master/categories/summary');
export const categoryOptions = (api: InventoryApi, categoryId: string) => api.get<CategoryOptions>('item-master/categories/form-options', { categoryId });
export const categoryAttributes = (api: InventoryApi, id: string) => api.get<CategoryAttr[]>(`item-master/categories/${id}/attributes`);
export const categoryItems = (api: InventoryApi, id: string) =>
  api.get<{ items: CategoryItem[]; total: number }>(`item-master/categories/${id}/items`, { page: 1, pageSize: 50 });
/** PUT /item-master/categories/{id}/attributes – the ids replace the category's explicit links. */
export const setCategoryAttributes = (api: InventoryApi, id: string, attributeIds: string[]) =>
  api.put(`item-master/categories/${id}/attributes`, { attributeIds });

/** Reads one entry (GET <tab>/{id}) into the Edit form. */
export async function readEntry(api: InventoryApi, key: MasterKey, id: string): Promise<EntryForm> {
  const blank: EntryForm = {
    code: '', name: '', description: '', status: 'Active', uomType: '', decimalPlaces: null, dataType: 'Text', unit: '', options: '', categories: [],
    isRequired: false, parentCategoryId: '', defaultUom: '', glAccount: '', trackBatch: false, trackSerial: false, lowStockAlerts: true,
    sortOrder: null, color: null, icon: null,
  };
  if (key === 'categories') {
    const c = (await api.get<CategoryDetail>(`${TAB_PATH.categories}/${id}`)).category;
    return {
      ...blank, code: c.code, name: c.name, description: c.description ?? '', status: c.status, parentCategoryId: c.parentCategoryId ?? '',
      defaultUom: c.defaultUom ?? '', glAccount: c.glAccount ?? '', trackBatch: c.trackBatch, trackSerial: c.trackSerial, lowStockAlerts: c.lowStockAlerts,
      sortOrder: c.sortOrder, color: c.color, icon: c.icon,
    };
  }
  const e = await api.get<{
    code: string; name: string; description: string | null; status: string; sortOrder: number; uomType?: string | null; decimalPlaces?: number;
    dataType?: string; unit?: string | null; options?: string[]; categories?: string[]; isRequired?: boolean;
  }>(`${TAB_PATH[key]}/${id}`);
  return {
    ...blank, code: e.code, name: e.name, description: e.description ?? '', status: e.status, sortOrder: e.sortOrder, uomType: e.uomType ?? '',
    decimalPlaces: e.decimalPlaces ?? null, dataType: e.dataType ?? 'Text', unit: e.unit ?? '', options: (e.options ?? []).join(', '),
    categories: e.categories ?? [], isRequired: e.isRequired ?? false,
  };
}

/** PUT <tab>/{id} with every field of the form (the service clears a field that is left out). */
export function saveEntry(api: InventoryApi, key: MasterKey, id: string, f: EntryForm): Promise<unknown> {
  const common = { code: f.code.trim() || null, name: f.name.trim(), description: f.description.trim() || null, status: f.status, sortOrder: f.sortOrder };
  const body =
    key === 'uoms' ? { ...common, uomType: f.uomType || null, decimalPlaces: f.decimalPlaces }
    : key === 'attributes' ? {
        ...common, dataType: f.dataType, unit: f.unit.trim() || null, isRequired: f.isRequired, categories: f.categories,
        options: f.options.split(',').map((o) => o.trim()).filter(Boolean),
      }
    : key === 'categories' ? {
        ...common, color: f.color, icon: f.icon, parentCategoryId: f.parentCategoryId || null, defaultUom: f.defaultUom || null,
        glAccount: f.glAccount.trim() || null, trackBatch: f.trackBatch, trackSerial: f.trackSerial, lowStockAlerts: f.lowStockAlerts,
      }
    : common;
  return api.put(`${TAB_PATH[key]}/${id}`, body);
}
