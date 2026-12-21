import { mockOnly, sampleDay } from 'shared-ui';
import { VENDOR_PALETTE, blankAddress, blankVendorBase, demoDocuments, vendorPhone } from './vendor.legacy';
import { AmcVendorRecord } from '../../../vendor/amc-vendor/amc-vendor.model';

/* DEMO MODE: one AMC vendor per manufacturer of the sample register. */

export const AMC_ASSET_TYPES = ['Generators', 'HVAC', 'Power & UPS', 'Fire Safety', 'Security Systems', 'IT Hardware', 'Vehicles'];
export const CONTRACT_TYPES = ['Comprehensive AMC', 'Non-Comprehensive AMC', 'Preventive Maintenance', 'Support & Maintenance', 'On-call Support', 'Warranty Extension'];
export const BILLING_CYCLES = ['Monthly', 'Quarterly', 'Half-yearly', 'Yearly', 'Upfront'];

// Asset types on the Asset Model page that each AMC asset type usually covers
export const MODEL_TYPES_FOR: Record<string, string[]> = {
  Generators: ['Generator'],
  HVAC: ['Air Conditioner', 'Chiller', 'AHU'],
  'Power & UPS': ['UPS', 'Transformer', 'Solar Panel'],
  'Fire Safety': ['Fire Alarm Panel', 'Fire Pump'],
  'Security Systems': ['CCTV Camera'],
  'IT Hardware': ['Laptop'],
  Vehicles: ['Forklift', 'Pallet Jack', 'Trolley']
};

// [code, name, asset type, contract type, start, end, contact, phone, inactive?, colour, country, manufacturer whose models are covered]
type Seed = [string, string, string, string, string, string, string, string, boolean, string, string, string];
// One AMC per manufacturer of the sample register: [name, asset type, contract type, start offset, end offset, contact, inactive?]
const OEM_AMCS: [string, string, string, number, number, string, boolean][] = [
  ['Meridian Power', 'Generators', 'Comprehensive AMC', -1030, 65, 'Aarav Mehta', false],
  ['Vertex Climate', 'HVAC', 'Comprehensive AMC', -985, 110, 'Isha Verma', false],
  ['Altair Controls', 'Power & UPS', 'Preventive Maintenance', -961, 133, 'Rohan Desai', false],
  ['Flameguard', 'Fire Safety', 'Comprehensive AMC', -939, 34, 'Neha Kulkarni', false],
  ['Sentinel Systems', 'Security Systems', 'Support & Maintenance', -890, 204, 'Vikram Joshi', false],
  ['Ironclad Handling', 'Vehicles', 'Preventive Maintenance', -700, 395, 'Ananya Rao', false],
  ['Helios Solar', 'Power & UPS', 'On-call Support', -420, 675, 'Kabir Shah', false],
  ['Quanta Devices', 'IT Hardware', 'Warranty Extension', -1200, -119, 'Meera Iyer', true]
];
const SEEDS: Seed[] = mockOnly(
  () => OEM_AMCS.map(([name, assetType, contractType, s0, e0, contact, inactive], i): Seed => [
    `AMC-${String(i + 1).padStart(3, '0')}`, name, assetType, contractType, sampleDay(s0), sampleDay(e0), contact, vendorPhone('India', i + 70), inactive, VENDOR_PALETTE[i % VENDOR_PALETTE.length], 'India', name
  ]),
  [] as Seed[],
);

/** Whose models a seeded contract covers; the service turns this into model codes. */
export interface AmcSeedCoverage {
  manufacturer: string;
  assetType: string;
}

function addYears(date: string, years: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCFullYear(d.getUTCFullYear() + years);
  d.setUTCDate(d.getUTCDate() - 1);
  return d.toISOString().slice(0, 10);
}

function build(i: number, [code, name, assetType, contractType, startDate, endDate, contactPerson, phone, inactive, brandColor]: Seed): AmcVendorRecord {
  const domain = `${name.toLowerCase().replace(/[^a-z0-9]/g, '')}.example.com`;
  const comprehensive = contractType === 'Comprehensive AMC';
  return {
    ...blankVendorBase(),
    code,
    name,
    brandColor,
    website: `https://www.${domain}`,
    contactPerson,
    email: `service@${domain}`,
    phone,
    status: inactive ? 'Inactive' : 'Active',
    address: { ...blankAddress('India'), line1: `${name} Service Centre, MIDC Industrial Area`, city: 'Pune', state: 'Maharashtra' },
    alternateContact: 'Service Desk',
    alternateEmail: `support@${domain}`,
    documents: demoDocuments(i, ['Contract', 'Insurance']),
    assetType,
    contractType,
    startDate,
    endDate,
    contractNo: `AMC/${startDate.slice(0, 4)}/${String(101 + i)}`,
    contractValue: 250000 + ((i * 37) % 20) * 50000,
    currency: 'INR - Indian Rupee',
    billingCycle: BILLING_CYCLES[i % 4],
    renewalNoticeDays: [30, 60, 90][i % 3],
    autoRenew: i % 3 === 0,
    coveredModels: [],
    visitsPerYear: comprehensive ? 12 : contractType === 'Preventive Maintenance' ? 4 : 2,
    responseHours: comprehensive ? 4 : 8,
    resolutionHours: comprehensive ? 24 : 48,
    uptimePercent: comprehensive ? 99.5 : 98,
    penaltyPerHour: comprehensive ? 5000 : null,
    notifyBeforeExpiry: true,
    serviceReportRequired: true,
    createdOn: new Date(`${startDate}T09:00:00Z`).toISOString().slice(0, 16),
    updatedOn: `${sampleDay(-60 + i * 6)}T09:00`
  };
}

export function initialAmcVendors(): { records: AmcVendorRecord[]; coverage: AmcSeedCoverage[] } {
  return {
    records: SEEDS.map((seed, i) => build(i, seed)),
    coverage: SEEDS.map((seed) => ({ manufacturer: seed[11], assetType: seed[2] }))
  };
}

export function blankAmcVendor(): AmcVendorRecord {
  const today = new Date().toISOString().slice(0, 10);
  return {
    ...blankVendorBase(),
    assetType: '',
    contractType: '',
    startDate: today,
    endDate: addYears(today, 1),
    contractNo: '',
    contractValue: null,
    currency: 'INR - Indian Rupee',
    billingCycle: 'Yearly',
    renewalNoticeDays: 60,
    autoRenew: false,
    coveredModels: [],
    visitsPerYear: 4,
    responseHours: 8,
    resolutionHours: 48,
    uptimePercent: 98,
    penaltyPerHour: null,
    notifyBeforeExpiry: true,
    serviceReportRequired: true
  };
}
