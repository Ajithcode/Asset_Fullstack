import { InventoryApi, dayOf, fill, whenLabelOf } from '../../api/inventory-api';
import { appendMissing } from '../../api/lookups';
import { CatalogItem, catalogIcon } from '../../kit';
import { CATEGORIES, CURRENCIES, Contact, MONTHS, PAYMENT_TERMS, PurchaseOrder, SUPPLIERS, Supplier, SupplierStatus } from './supplier.data';

interface ContactDto { name: string; designation: string | null; phone: string | null; email: string | null; isPrimary: boolean }
interface SupplierDto {
  id: string; code: string; supplierName: string; category: string | null; status: string; contactPerson: string | null; phone: string | null; email: string | null;
  address: string | null; contractNo: string | null; paymentTerms: string | null; contractStart: string | null; contractEnd: string | null; currency: string | null;
  contacts: ContactDto[]; spendYtd: number | null; totalOrders: number | null; onTimeDelivery: number | null; quality: number | null; price: number | null; rating: number | null;
}
interface OptionsDto { categories: string[]; paymentTerms: string[]; currencies: string[] }

const CONTACTS = new Map<string, ContactDto[]>();

export async function loadSuppliers(api: InventoryApi): Promise<void> {
  const [rows, options] = await Promise.all([api.all<SupplierDto>('suppliers'), api.get<OptionsDto>('suppliers/form-options'), api.loadSettings()]);
  await appendMissing(CATEGORIES, Promise.resolve(options.categories));
  await appendMissing(PAYMENT_TERMS, Promise.resolve(options.paymentTerms));
  await appendMissing(CURRENCIES, Promise.resolve(options.currencies));
  const now = new Date();
  fill(MONTHS, Array.from({ length: 12 }, (_, i) => new Date(now.getFullYear(), now.getMonth() - 11 + i, 1).toLocaleDateString('en-GB', { month: 'short' }).slice(0, 3)));
  CONTACTS.clear();
  rows.forEach((s) => CONTACTS.set(s.id, s.contacts));
  fill(SUPPLIERS, rows.map(supplierOf));
}

function supplierOf(s: SupplierDto): Supplier {
  return {
    id: s.id, code: s.code, name: s.supplierName, category: s.category ?? '', contact: s.contactPerson ?? '', phone: s.phone ?? '', email: s.email ?? '',
    address: s.address ?? '', status: s.status as SupplierStatus, contractNo: s.contractNo ?? '', contractStart: dayOf(s.contractStart), contractEnd: dayOf(s.contractEnd),
    paymentTerms: s.paymentTerms ?? '', currency: s.currency ?? '', spendYtd: s.spendYtd ?? 0, totalOrders: s.totalOrders ?? 0, onTime: s.onTimeDelivery ?? 0,
    quality: s.quality ?? 0, price: s.price ?? 0, rating: s.rating ?? 0,
  };
}

/** GET suppliers/{id} (SupplierDetail): the supplier as saved now, e.g. before editing it. */
export async function fetchSupplier(api: InventoryApi, id: string): Promise<Supplier> {
  const d = await api.get<{ supplier: SupplierDto }>(`suppliers/${id}`);
  CONTACTS.set(d.supplier.id, d.supplier.contacts);
  return supplierOf(d.supplier);
}

/** GET suppliers/summary (SupplierSummary): the KPI figures, counted by the service. */
export interface SupplierSummary {
  totalSuppliers: number; activeSuppliers: number; withContract: number; contractsExpiring: number; contractsExpired: number; onHold: number; inactive: number;
  blacklisted: number; totalSpendYtd: number;
}
export function supplierSummary(api: InventoryApi): Promise<SupplierSummary> {
  return api.get<SupplierSummary>('suppliers/summary');
}

export type SupplierFormData = Pick<Supplier, 'name' | 'category' | 'contact' | 'phone' | 'email' | 'address' | 'status' | 'contractNo' | 'contractStart' | 'contractEnd'
  | 'paymentTerms' | 'currency'>;

/** Creates (no id) or updates a supplier. */
export function saveSupplier(api: InventoryApi, f: SupplierFormData, id?: string, code?: string): Promise<{ code: string }> {
  // Without a contract number the dates mean nothing: the service would otherwise make a contract out of them
  const day = (d: string) => (f.contractNo && d ? `${d}T00:00:00Z` : null);
  const body = {
    code, supplierName: f.name, category: f.category, contactPerson: f.contact, email: f.email, phone: f.phone, address: f.address, status: f.status,
    contractNo: f.contractNo, contractStart: day(f.contractStart), contractEnd: day(f.contractEnd), paymentTerms: f.paymentTerms, currency: f.currency,
  };
  return id ? api.put(`suppliers/${id}`, body) : api.post('suppliers', body);
}

export interface SupplierDetail {
  orders: PurchaseOrder[];
  trend: { delivery: number[]; quality: number[] };
  items: { item: CatalogItem; price: number; leadDays: number }[];
}
export const NO_DETAIL: SupplierDetail = { orders: [], trend: { delivery: [], quality: [] }, items: [] };

/** Purchase orders, 12-month performance and supplied items. */
export async function supplierDetail(api: InventoryApi, id: string): Promise<SupplierDetail> {
  const [orders, performance, items] = await Promise.all([
    api.get<{ number: string; date: string; items: number; amount: number; status: PurchaseOrder['status'] }[]>(`suppliers/${id}/orders`),
    api.get<{ trend: { onTime: number | null; quality: number | null }[] }>(`suppliers/${id}/performance`),
    api.get<{ itemId: string; itemCode: string; itemName: string; category: string | null; uom: string; unitCost: number; lastPrice: number; leadDays: number | null }[]>(`suppliers/${id}/items`),
  ]);
  return {
    orders: orders.map((o) => ({ no: o.number, date: whenLabelOf(o.date), items: o.items, amount: o.amount, status: o.status })),
    trend: { delivery: performance.trend.map((t) => t.onTime ?? 0), quality: performance.trend.map((t) => t.quality ?? 0) },
    items: items.map((i) => ({
      item: { id: i.itemId, code: i.itemCode, name: i.itemName, spec: '', uom: i.uom, category: i.category ?? '', type: 'Spare Part', unitCost: i.unitCost, icon: catalogIcon(i.itemName, i.category ?? '') },
      price: i.lastPrice, leadDays: i.leadDays ?? 0,
    })),
  };
}

/** The supplier's contacts; the contact person on the form is the primary one when no list was kept. */
export function supplierContacts(s: Supplier): Contact[] {
  const kept = CONTACTS.get(s.id ?? '') ?? [];
  if (!kept.length) return s.contact ? [{ name: s.contact, role: 'Primary Contact', phone: s.phone, email: s.email, primary: true }] : [];
  return kept.map((c) => ({ name: c.name, role: c.designation ?? '', phone: c.phone ?? '', email: c.email ?? '', primary: c.isPrimary }));
}
