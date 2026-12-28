/** Supplier register from the shared sample dataset (fictional Indian suppliers, INR). */
import { SAMPLE_SUPPLIER_LIST, mockOnly, sampleDay } from 'shared-ui';

export type SupplierStatus = 'Active' | 'On Hold' | 'Inactive';

export interface Supplier {
  /** From the Inventory service (api mode) */
  id?: string;
  code: string;
  name: string;
  category: string;
  contact: string;
  phone: string;
  email: string;
  address: string;
  status: SupplierStatus;
  /** Empty when the supplier works without a framework contract */
  contractNo: string;
  /** ISO dates (yyyy-mm-dd) */
  contractStart: string;
  contractEnd: string;
  paymentTerms: string;
  currency: string;
  spendYtd: number;
  totalOrders: number;
  /** Percentages, 0–100 */
  onTime: number;
  quality: number;
  price: number;
  /** Out of 5 */
  rating: number;
}

export interface PurchaseOrder {
  no: string;
  date: string;
  items: number;
  amount: number;
  status: 'Received' | 'Closed' | 'Open' | 'Partially Received';
}

export interface Contact {
  name: string;
  role: string;
  phone: string;
  email: string;
  primary: boolean;
}

/** Today, for contract expiry. */
export const TODAY = (() => { const n = new Date(); return new Date(n.getFullYear(), n.getMonth(), n.getDate()); })();

export const CATEGORIES = ['Mechanical Spares', 'Electrical Spares', 'HVAC Spares', 'Chemicals & Fluids', 'PPE & Safety', 'Plumbing Supplies', 'Tools & Equipment', 'Cleaning Supplies'];
export const STATUSES: SupplierStatus[] = ['Active', 'On Hold', 'Inactive'];
export const PAYMENT_TERMS = ['15 Days', '30 Days', '45 Days', '60 Days', 'Advance'];
export const CURRENCIES = ['INR', 'USD', 'EUR'];
export const MONTHS = ['Dec', 'Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'];

/** Which item-catalog categories each supplier category supplies */
export const CATEGORY_ITEMS: Record<string, string[]> = {
  'Mechanical Spares': ['Mechanical'],
  'Electrical Spares': ['Electrical'],
  'HVAC Spares': ['HVAC'],
  'Chemicals & Fluids': ['Chemicals', 'Consumables'],
  'PPE & Safety': ['Safety (PPE)'],
  'Plumbing Supplies': ['Utilities'],
  'Tools & Equipment': ['Mechanical', 'Electrical'],
  'Cleaning Supplies': ['Cleaning']
};

const PEOPLE = SAMPLE_SUPPLIER_LIST.map((x) => x.contact);
const iso = (offset: number) => sampleDay(offset);

/** The supplier register: the shared sample suppliers (api mode: empty). Contract end dates are relative to today (two expire within 60 days). */
export const SUPPLIERS: Supplier[] = mockOnly(
  () => SAMPLE_SUPPLIER_LIST.map((x, i): Supplier => {
    const status: SupplierStatus = i === 3 ? 'On Hold' : i === 7 ? 'Inactive' : 'Active';
    const hasContract = i !== 7;
    const endOffset = [380, 45, 210, 28, 300, 520, 160, -20][i]!;
    return {
      code: x.code, name: x.name, category: x.category, contact: x.contact, phone: x.phone, email: x.email, address: x.address, status,
      contractNo: hasContract ? `CONT-${new Date().getFullYear() - (i % 2)}-${String(14 + i * 7).padStart(3, '0')}` : '',
      contractStart: hasContract ? iso(endOffset - 365) : '', contractEnd: hasContract ? iso(endOffset) : '',
      paymentTerms: PAYMENT_TERMS[i % 4]!, currency: 'INR',
      spendYtd: 260_000 + ((i * 7919) % 9) * 85_000, totalOrders: 6 + ((i * 5) % 11), onTime: 84 + ((i * 7) % 15), quality: 88 + ((i * 3) % 11),
      price: 80 + ((i * 11) % 18), rating: Math.round((3.8 + ((i * 13) % 12) / 10) * 10) / 10,
    };
  }),
  [],
);

export const TOTAL_SPEND_YTD = SUPPLIERS.reduce((t, s) => t + s.spendYtd, 0);

const PO_OFFSETS = [-9, -25, -38, -55, -76, -97];

export function purchaseOrders(s: Supplier): PurchaseOrder[] {
  const seed = Number(s.code.replace(/\D/g, ''));
  const count = Math.min(6, Math.max(3, s.totalOrders % 7));
  return PO_OFFSETS.slice(0, count).map((off, k) => ({
    no: `PO-${String(1300 - seed * 7 - k * 41).padStart(6, '0')}`,
    date: new Date(Date.now() + off * 86_400_000).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }).replace(',', ''),
    items: 2 + ((seed + k * 3) % 8),
    amount: 38_000 + ((seed * 131 + k * 977) % 30) * 6_500,
    status: k === 0 ? (seed % 2 ? 'Open' : 'Partially Received') : k === 1 ? 'Received' : 'Closed'
  }));
}

export function contacts(s: Supplier): Contact[] {
  const domain = s.email.split('@')[1] ?? 'supplier.example';
  const seed = Number(s.code.replace(/\D/g, ''));
  return [
    { name: s.contact, role: 'Sales Manager', phone: s.phone, email: s.email, primary: true },
    { name: PEOPLE[(seed + 3) % PEOPLE.length]!, role: 'Accounts', phone: s.phone.replace(/\d{4}$/, String(2000 + ((seed * 17) % 7000))), email: `accounts@${domain}`, primary: false },
    { name: PEOPLE[(seed + 5) % PEOPLE.length]!, role: 'Logistics Coordinator', phone: s.phone.replace(/\d{4}$/, String(3000 + ((seed * 29) % 6000))), email: `logistics@${domain}`, primary: false }
  ];
}

/** 12-month delivery / quality trend ending in the supplier's current figures */
export function performanceTrend(s: Supplier): { delivery: number[]; quality: number[] } {
  const wave = (base: number, k: number) => Math.max(60, Math.min(100, base - 4 + ((k * 7 + base) % 6)));
  return {
    delivery: MONTHS.map((_, k) => (k === 11 ? s.onTime : wave(s.onTime, k))),
    quality: MONTHS.map((_, k) => (k === 11 ? s.quality : wave(s.quality, k + 3)))
  };
}
