import { sampleDay, mockOnly, SAMPLE_SUPPLIER_ROWS } from 'shared-ui';
import { VENDOR_PALETTE, blankAddress, blankVendorBase, demoDocuments, domainFor } from './vendor.legacy';
import { SupplierRecord } from '../../../vendor/supplier/supplier.model';

/* DEMO MODE: the sample suppliers (SAMPLE_SUPPLIER_ROWS); empty in api mode. */

export const SUPPLIER_CATEGORIES = [
  'IT Hardware', 'Network Equipment', 'Electrical Equipment', 'Spare Parts', 'HVAC Equipment', 'Safety Equipment',
  'Office Supplies', 'Tools & Hardware', 'Consumables', 'Software', 'Furniture', 'Vehicles & Fleet'
];
export const PAYMENT_TERMS = ['Advance', 'Net 15', 'Net 30', 'Net 45', 'Net 60', 'Net 90'];

// [code, name, category, country, contact, phone, email, rating, colour, brands, city]
type Seed = [string, string, string, string, string, string, string, number, string, string[], string];
const SEEDS: Seed[] = mockOnly(
  () => SAMPLE_SUPPLIER_ROWS.map(([name, category, city, contact, phone, local, rating, brands], i): Seed => [
    `SUP-${String(i + 1).padStart(3, '0')}`, name, category, 'India', contact, phone, `${local}@${domainFor(name)}`, rating, VENDOR_PALETTE[i % VENDOR_PALETTE.length], brands, city,
  ]),
  [] as Seed[],
);

function stamp(day: number): string {
  return `${sampleDay(-Math.max(1, 900 - day))}T${String(8 + (day % 9)).padStart(2, '0')}:30`;
}

function build(i: number, [code, name, category, country, contactPerson, phone, email, rating, brandColor, brands, city]: Seed): SupplierRecord {
  const domain = email.split('@')[1];
  const inactive = i >= SEEDS.length && i % 11 === 4;
  return {
    ...blankVendorBase(),
    code,
    name,
    logo: null,
    brandColor,
    website: `https://www.${domain}`,
    contactPerson,
    email,
    phone,
    status: inactive ? 'Inactive' : 'Active',
    address: { ...blankAddress(country), line1: `${10 + (i % 90)} MIDC Industrial Area`, city, state: city === 'Bengaluru' ? 'Karnataka' : 'Maharashtra', postalCode: city === 'Bengaluru' ? '560001' : '411019' },
    alternateContact: 'Accounts Team',
    alternateEmail: `accounts@${domain}`,
    alternatePhone: '',
    documents: demoDocuments(i, ['Business Registration', 'GST Certificate']),
    category,
    country,
    rating,
    products: [`${category} items`],
    assetCategories: [],
    brands,
    currency: 'INR - Indian Rupee',
    paymentTerms: PAYMENT_TERMS[2 + (i % 3)],
    creditLimit: 50000 + (i % 8) * 25000,
    trn: `27ABCDE${String(1000 + i * 37).slice(0, 4)}F1Z${i % 10}`,
    bankName: ['HDFC Bank', 'ICICI Bank', 'State Bank of India', 'Axis Bank', 'Kotak Mahindra Bank'][i % 5],
    iban: `5010${String(2345678901 + i * 7919).slice(0, 10)}`,
    preferred: i < SEEDS.length || i % 5 === 0,
    approved: !inactive,
    portalAccess: i % 3 !== 2,
    emailPurchaseOrders: true,
    createdOn: stamp(i * 4),
    updatedOn: stamp(500 + i * 3)
  };
}

export function initialSuppliers(): SupplierRecord[] {
  return SEEDS.map((seed, i) => build(i, seed));
}

export function blankSupplier(): SupplierRecord {
  return {
    ...blankVendorBase(),
    category: '',
    country: '',
    rating: 0,
    products: [],
    assetCategories: [],
    brands: [],
    currency: 'INR - Indian Rupee',
    paymentTerms: 'Net 30',
    creditLimit: null,
    trn: '',
    bankName: '',
    iban: '',
    preferred: false,
    approved: false,
    portalAccess: false,
    emailPurchaseOrders: true
  };
}
