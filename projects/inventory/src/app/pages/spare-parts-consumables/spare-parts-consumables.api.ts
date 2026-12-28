import { InventoryApi, fill, whenLabelOf } from '../../api/inventory-api';
import { appendMissing, loadPlaces, supplierNames, warehouseLabelOf } from '../../api/lookups';
import { DocDto, MovementDto, docOf } from '../item-master/item-master.api';
import { CONSUMABLE_CATEGORIES, MONTHS, MONTH_YEARS, Movement, Part, PartType, PurchaseRequest, SPARE_CATEGORIES, SUPPLIERS, UOMS } from './spare-parts-consumables.data';

interface PartDto {
  id: string; itemCode: string; partNumber: string | null; itemName: string; type: PartType; category: string | null; uom: string; currentStock: number;
  reservedStock: number; onOrder: number; reorderLevel: number; reorderQty: number; leadTimeDays: number | null; preferredSupplier: string | null; unitCost: number;
  description: string | null; status: string; documents: DocDto[];
}
interface RequestDto {
  id: string; requestNumber: string; itemCode: string; itemName: string | null; quantity: number; uom: string | null; supplier: string | null; date: string | null; status: string;
}
interface OptionsDto { nextSparePartCode: string | null; nextConsumableCode: string | null; categories: string[]; units: string[]; suppliers: string[] }

export const LIVE_PARTS: Part[] = [];
export const LIVE_PRS: PurchaseRequest[] = [];
export const NEXT_CODE: Record<PartType, string> = { 'Spare Part': '', Consumable: '' };

export async function loadSpareParts(api: InventoryApi): Promise<void> {
  const [parts, requests, options, suppliers] = await Promise.all([
    api.all<PartDto>('spare-parts'), api.all<RequestDto>('spare-parts/purchase-requests'), api.get<OptionsDto>('spare-parts/form-options'), supplierNames(api),
    api.loadSettings(), loadPlaces(api),
  ]);
  NEXT_CODE['Spare Part'] = options.nextSparePartCode ?? '';
  NEXT_CODE.Consumable = options.nextConsumableCode ?? '';
  // Any category can hold either type
  fill(SPARE_CATEGORIES, options.categories);
  fill(CONSUMABLE_CATEGORIES, options.categories);
  fill(UOMS, options.units);
  fill(SUPPLIERS, suppliers);
  await appendMissing(SUPPLIERS, Promise.resolve(options.suppliers));
  const now = new Date();
  const months = Array.from({ length: 6 }, (_, i) => new Date(now.getFullYear(), now.getMonth() - 5 + i, 1));
  fill(MONTHS, months.map((m) => m.toLocaleDateString('en-GB', { month: 'short' }).slice(0, 3)));
  fill(MONTH_YEARS, months.map((m) => m.getFullYear()));
  fill(LIVE_PARTS, parts.map((p): Part => ({
    id: p.id, code: p.itemCode, name: p.itemName, partNo: p.partNumber ?? '', type: p.type, category: p.category ?? '', uom: p.uom, stock: p.currentStock,
    reserved: p.reservedStock, onOrder: p.onOrder, reorderLevel: p.reorderLevel, reorderQty: p.reorderQty, leadDays: p.leadTimeDays ?? 0,
    supplier: p.preferredSupplier ?? '', unitCost: p.unitCost, active: p.status !== 'Inactive', description: p.description ?? '',
    consumption: [0, 0, 0, 0, 0, 0], docs: p.documents.map(docOf),
  })));
  fill(LIVE_PRS, requests.filter((r) => r.status !== 'Received' && r.status !== 'Cancelled').map((r): PurchaseRequest => ({
    requestId: r.id, id: r.requestNumber, code: r.itemCode, name: r.itemName ?? '', qty: r.quantity, uom: r.uom ?? '', supplier: r.supplier ?? '',
    date: whenLabelOf(r.date), status: r.status as PurchaseRequest['status'],
  })));
}

/** Creates (no `before`) or updates a part. The stock is sent only when it was changed on the form. */
export function savePart(api: InventoryApi, p: Part, before?: Part): Promise<{ itemCode: string }> {
  const body = {
    type: p.type, itemCode: before ? p.code : undefined, partNumber: p.partNo, itemName: p.name, category: p.category, uom: p.uom,
    currentStock: before && before.stock === p.stock ? undefined : p.stock, reorderLevel: p.reorderLevel, reorderQty: p.reorderQty, leadTimeDays: p.leadDays,
    preferredSupplier: p.supplier, unitCost: p.unitCost, description: p.description, status: p.active ? 'Active' : 'Inactive',
  };
  return before ? api.put(`spare-parts/${before.id}`, body) : api.post('spare-parts', body);
}

export interface PartDetail { consumption: number[]; movements: Movement[] }

export async function partDetail(api: InventoryApi, id: string): Promise<PartDetail> {
  const d = await api.get<{ consumption: { quantity: number }[]; recentTransactions: MovementDto[] }>(`spare-parts/${id}`);
  return {
    consumption: d.consumption.map((c) => c.quantity),
    movements: d.recentTransactions.map((t) => ({
      date: whenLabelOf(t.transactionDate), type: t.transactionType, ref: t.transactionNumber,
      qty: t.transactionType === 'Transfer' ? t.quantity : t.signedQuantity, location: warehouseLabelOf(t.warehouseCode),
    })),
  };
}

/** Uploads a file and attaches it to the spare part: POST spare-parts/{id}/documents (ItemDocumentRequest). */
export async function attachSparePartDoc(api: InventoryApi, id: string, file: File): Promise<void> {
  const url = await api.upload(file);
  await api.post(`spare-parts/${id}/documents`, { name: file.name, type: 'Attachment', url, sizeBytes: file.size });
}
