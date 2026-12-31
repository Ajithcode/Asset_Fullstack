import { SAMPLE_AMCS, SAMPLE_MNT_VENDORS, SAMPLE_WORK_ORDERS, mockOnly, sampleAsset, sampleVendorCategoryOf, type SampleMntVendor } from 'shared-ui';

/** Seed data for the Vendor / AMC Management screen (figures from the design). */

export type VendorStatus = 'Active' | 'Expiring' | 'Inactive';
export type AmcStatus = 'Active' | 'Expiring' | 'Expired';

export interface Vendor {
  id: string;
  name: string;
  category: string;
  type: string;
  contact: string;
  phone: string;
  email: string;
  location: string;
  /** Site the vendor mainly serves (one of the three sample sites). */
  siteName?: string;
  /** Registration / trade licence status of the vendor itself */
  status: VendorStatus;
  openWorkOrders: number;
  /** SLA compliance in % */
  sla: number;
  /** Average response time in hours */
  avgResponse: number;
}

export interface AmcContract {
  id: string;
  vendorId: string;
  /** "Chillers (4 Units)" */
  assetGroup: string;
  /** Short system name used in the renewal alerts, e.g. "Fire Alarm System" */
  system: string;
  /** ISO dates (yyyy-mm-dd) */
  start: string;
  end: string;
  /** Annual value in INR */
  value: number;
  coverage: string[];
  /** Site the covered assets are at. */
  siteName?: string;
  /** Maintenance service id (api mode). */
  apiId?: string;
  /** Covered asset tag and list (api mode). */
  assetId?: string;
  assetsCovered?: string[];
}

/** "Today" for the status / days-left calculations */
export const TODAY = new Date(new Date().getFullYear(), new Date().getMonth(), new Date().getDate());
/** A contract is "Expiring" when it ends within this many days */
export const EXPIRY_WINDOW_DAYS = 90;
export const REMINDERS_SENT = 3;

export const VENDOR_CATEGORIES = ['HVAC', 'Generators', 'Elevators', 'Fire & Safety', 'Pumps & Water', 'Electrical', 'Pest Control', 'Cleaning', 'Civil', 'IT & Low Current', 'Landscaping', 'Security', 'Material Handling'];
export const VENDOR_TYPES = ['Service Provider', 'OEM', 'Supplier', 'Subcontractor'];
export const COVERAGE_OPTIONS = ['Preventive Maintenance (Quarterly)', 'Corrective Maintenance (On-Demand)', 'Spares (As per Contract)', 'Emergency Response (24x7)', 'Annual Inspection & Certification'];

const STD = COVERAGE_OPTIONS.slice(0, 3);

/** Open work orders (not completed) on assets this vendor's category services, at the vendor's site. */
function openWorkOrders(v: SampleMntVendor): number {
  return SAMPLE_WORK_ORDERS.filter((w) => {
    if (w.status === 'Completed') return false;
    const a = sampleAsset(w.assetTag);
    return !!a && sampleVendorCategoryOf(a.typeKey) === v.category && a.siteName === v.siteName;
  }).length;
}

/** Vendors of the shared sample dataset (api mode: none). */
export const VENDORS: Vendor[] = mockOnly(
  () => SAMPLE_MNT_VENDORS.map((v) => ({
    id: v.id, name: v.name, category: v.category, type: v.type, contact: v.contact, phone: v.phone, email: v.email,
    location: `${v.city}, India`, siteName: v.siteName, status: v.status, openWorkOrders: openWorkOrders(v), sla: v.sla, avgResponse: v.avgResponse,
  })),
  [],
);

/** AMC contracts: one per site and equipment group, valued at about 2.2 % of the covered assets' cost (api mode: none). */
export const CONTRACTS: AmcContract[] = mockOnly(
  () => SAMPLE_AMCS.map((c, i) => ({
    id: c.id, vendorId: c.vendorId, assetGroup: c.assetGroup, system: c.system, start: c.start, end: c.end, value: c.value,
    siteName: c.siteName, coverage: i % 3 === 0 ? STD.slice(0, 2) : STD,
  })),
  [],
);
