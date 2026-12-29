import { InventoryApi, fill } from '../../api/inventory-api';
import { appendMissing, unitCodes } from '../../api/lookups';
import { AssignedItem, CATEGORY_ICONS, Category, GL_ACCOUNTS, SEED_CATEGORIES, UOMS } from './item-category.data';

interface CategoryDto {
  id: string; code: string; name: string; description: string | null; icon: string; status: string; itemCount: number; parentCategoryId: string | null;
  defaultUom: string | null; glAccount: string | null; trackBatch: boolean; trackSerial: boolean; lowStockAlerts: boolean; inactiveItems: number;
  minStockAlerts: number; reorderItems: number; itemGroups: string[] | null; attributes: string[] | null;
}

/** Icon names of the service's own default categories → the icons this screen offers */
const ICON_ALIAS: Record<string, string> = {
  settings: 'gear', zap: 'bolt', 'hard-hat': 'helmet', droplet: 'drop', 'spray-can': 'spray', package: 'box', wrench: 'tools', filter: 'fan', gauge: 'monitor',
};
const iconKey = (icon: string) => (icon in CATEGORY_ICONS ? icon : ICON_ALIAS[icon] ?? 'generic');

export async function loadCategories(api: InventoryApi): Promise<void> {
  const [rows, units] = await Promise.all([
    api.all<CategoryDto>('item-categories'), unitCodes(api), api.loadSettings(),
    appendMissing(GL_ACCOUNTS, api.get<{ glAccounts: string[] }>('item-categories/form-options').then((o) => o.glAccounts)),
  ]);
  fill(UOMS, units);
  const codes = new Map(rows.map((c) => [c.id, c.code]));
  fill(SEED_CATEGORIES, rows.map((c): Category => ({
    id: c.id, code: c.code, name: c.name, description: c.description ?? '', parent: codes.get(c.parentCategoryId ?? '') ?? '', active: c.status !== 'Inactive',
    icon: iconKey(c.icon), items: c.itemCount, inactiveItems: c.inactiveItems, minStockAlerts: c.minStockAlerts, reorderItems: c.reorderItems,
    itemGroups: c.itemGroups ?? [], attributes: c.attributes ?? [], defaultUom: c.defaultUom ?? '', glAccount: c.glAccount ?? '', trackBatch: c.trackBatch,
    trackSerial: c.trackSerial, lowStockAlerts: c.lowStockAlerts,
  })));
}

/** Creates (no id) or updates a category. */
export function saveCategory(api: InventoryApi, c: Category): Promise<unknown> {
  const body = {
    code: c.code, name: c.name, description: c.description, icon: c.icon, status: c.active ? 'Active' : 'Inactive',
    parentCategoryId: SEED_CATEGORIES.find((p) => p.code === c.parent)?.id ?? null, defaultUom: c.defaultUom, glAccount: c.glAccount,
    trackBatch: c.trackBatch, trackSerial: c.trackSerial, lowStockAlerts: c.lowStockAlerts, attributes: c.attributes,
  };
  return c.id ? api.put(`item-categories/${c.id}`, body) : api.post('item-categories', body);
}

export async function categoryItems(api: InventoryApi, id: string): Promise<AssignedItem[]> {
  const rows = await api.all<{ itemCode: string; itemName: string; uom: string; currentStock: number; reorderLevel: number; status: string }>(`item-categories/${id}/items`);
  return rows.map((i) => ({ code: i.itemCode, name: i.itemName, uom: i.uom, stock: i.currentStock, reorderLevel: i.reorderLevel, active: i.status !== 'Inactive' }));
}

/** GET item-categories/summary (ItemCategoryListSummary): counts for the list header. */
export interface CategoryListSummary { total: number; active: number; inactive: number; topLevel: number }
export function categorySummary(api: InventoryApi): Promise<CategoryListSummary> {
  return api.get<CategoryListSummary>('item-categories/summary');
}

/** GET item-categories/{id} (ItemCategoryDetailResponse): the category's figures as saved now. */
export interface CategoryFigures { totalItems: number; activeItems: number; inactiveItems: number; minStockAlerts: number; reorderItems: number; stockValue: number }
export async function categoryFigures(api: InventoryApi, id: string): Promise<CategoryFigures> {
  return (await api.get<{ summary: CategoryFigures }>(`item-categories/${id}`)).summary;
}

/** GET item-categories/{id}/attributes (CategoryAttributeResponse): attribute definitions used by the category's items. */
export interface CategoryAttribute { id: string; code: string; name: string; dataType: string; unit: string | null; options: string[]; isRequired: boolean; allCategories: boolean; status: string }
export function categoryAttributes(api: InventoryApi, id: string): Promise<CategoryAttribute[]> {
  return api.get<CategoryAttribute[]>(`item-categories/${id}/attributes`);
}

/** PUT item-categories/{id}/attributes: the ids replace the category's linked attributes (all-category ones stay as they are). */
export function setCategoryAttributes(api: InventoryApi, id: string, attributeIds: string[]): Promise<CategoryAttribute[]> {
  return api.put<CategoryAttribute[]>(`item-categories/${id}/attributes`, { attributeIds });
}
