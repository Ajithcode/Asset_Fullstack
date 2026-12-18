import { blankVendorBase } from '../vendor.data';
import { AmcVendorRecord } from './amc-vendor.model';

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

function addYears(date: string, years: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCFullYear(d.getUTCFullYear() + years);
  d.setUTCDate(d.getUTCDate() - 1);
  return d.toISOString().slice(0, 10);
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
    currency: '',
    billingCycle: '',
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
