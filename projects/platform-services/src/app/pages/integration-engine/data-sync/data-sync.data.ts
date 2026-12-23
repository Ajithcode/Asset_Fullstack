import { mockOnly } from 'shared-ui';
import type { ApiJobRow } from '../integration-api';
/** Seed data for Integration Engine – Data Sync (design: "PurpleIQ Integration Engine Dashboard"). */

export type SyncDirection = 'Bi-directional' | 'Inbound' | 'Outbound';
export type SyncResult = 'Success' | 'Running' | 'Failed' | 'Partial' | 'Never Run';
export type JobIcon = 'people' | 'asset' | 'location' | 'workorder' | 'attendance' | 'finance' | 'inventory' | 'environment' | 'security';

export interface SyncJob {
  id: string;
  name: string;
  icon: JobIcon;
  /** Logo key: SAP / Oracle / Microsoft render as brand badges, anything else as text */
  source: string;
  target: string;
  direction: SyncDirection;
  schedule: string;
  lastRun: string;
  result: SyncResult;
  enabled: boolean;
  conflictRule: string;
  dataScope: string;
  fields: number;
  filters: string;
  retryPolicy: string;
  /** The server's row (api mode) */
  row?: ApiJobRow;
}

export interface SyncRun {
  time: string;
  job: string;
  records: number;
  result: SyncResult;
  seconds: number;
  /** What went wrong */
  message?: string | null;
}

export const SOURCE_SYSTEMS: Record<string, string> = {
  SAP: 'SAP S/4HANA',
  Oracle: 'Oracle ERP Cloud',
  Microsoft: 'Microsoft Dynamics 365',
  ACS: 'ACS (Access Control)',
  BMS: 'BMS (Building Mgmt.)',
  VMS: 'VMS (Video Management)',
  GIS: 'GIS (Mapping & Location)',
  Maximo: 'IBM Maximo'
};
export const TARGET_MODULES: Record<string, string> = {
  People360: 'People360 – People & Identity',
  Asset360: 'Asset360 – Asset Management',
  Environment360: 'Environment360 – ESG & Energy'
};
export const SCHEDULES = ['Real-time', 'Every 5 min', 'Every 15 min', 'Every 30 min', 'Hourly', 'Every 6 hours', 'Daily (01:00)', 'Weekly (Sun 02:00)', 'Monthly'];
export const DIRECTIONS: SyncDirection[] = ['Bi-directional', 'Inbound', 'Outbound'];
export const CONFLICT_RULES = ['Source of Truth – SAP', 'Source of Truth – Source', 'Source of Truth – Asset360', 'Latest Update Wins', 'Manual Review'];
export const RETRY_POLICIES = ['3 Retries (5 min, 15 min, 30 min)', '5 Retries (1 min backoff)', 'No Retry'];
export const ICON_CHOICES: { key: JobIcon; label: string }[] = [
  { key: 'people', label: 'People' }, { key: 'asset', label: 'Asset' }, { key: 'location', label: 'Location' }, { key: 'workorder', label: 'Work Order' },
  { key: 'attendance', label: 'Attendance' }, { key: 'finance', label: 'Finance' }, { key: 'inventory', label: 'Inventory' },
  { key: 'environment', label: 'Environment' }, { key: 'security', label: 'Security' }
];

const RETRY = RETRY_POLICIES[0];
function job(
  id: number, name: string, icon: JobIcon, source: string, target: string, direction: SyncDirection, schedule: string, lastRun: string,
  result: SyncResult, enabled: boolean, extra: Partial<SyncJob> = {}
): SyncJob {
  return {
    id: `SYN-${String(id).padStart(3, '0')}`, name, icon, source, target, direction, schedule, lastRun, result, enabled,
    conflictRule: source === 'SAP' ? 'Source of Truth – SAP' : 'Source of Truth – Source', dataScope: 'All Records', fields: 12, filters: 'None', retryPolicy: RETRY,
    ...extra
  };
}

export const SYNC_JOBS: SyncJob[] = [
  job(1, 'Employee Master Sync', 'people', 'SAP', 'People360', 'Bi-directional', 'Every 15 min', '20 Nov, 14:30', 'Success', true,
    { dataScope: 'Active Employees', fields: 24, filters: 'Employment Status = Active' }),
  job(2, 'Asset Master Sync', 'asset', 'Oracle', 'Asset360', 'Inbound', 'Hourly', '20 Nov, 14:00', 'Success', true, { fields: 31, dataScope: 'In-service Assets' }),
  job(3, 'Location / Site Sync', 'location', 'Microsoft', 'Asset360', 'Bi-directional', 'Daily (01:00)', '20 Nov, 01:00', 'Success', true, { fields: 14 }),
  job(4, 'Work Order Sync', 'workorder', 'SAP', 'Asset360', 'Inbound', 'Every 30 min', '20 Nov, 14:15', 'Success', true, { fields: 22, filters: 'Status ≠ Closed' }),
  job(5, 'Attendance Sync', 'attendance', 'ACS', 'People360', 'Inbound', 'Every 5 min', '20 Nov, 14:28', 'Success', true, { fields: 8, dataScope: 'Badge Events' }),
  job(6, 'Cost Center Sync', 'finance', 'Microsoft', 'Asset360', 'Inbound', 'Daily (01:00)', '20 Nov, 01:00', 'Success', true, { fields: 6 }),
  job(7, 'Inventory Sync', 'inventory', 'SAP', 'Asset360', 'Bi-directional', 'Every 30 min', '20 Nov, 14:31', 'Running', true, { fields: 18 }),
  job(8, 'Spare Parts Catalogue Sync', 'inventory', 'Oracle', 'Asset360', 'Inbound', 'Daily (01:00)', '20 Nov, 01:00', 'Success', true, { fields: 16 }),
  job(9, 'Vendor Master Sync', 'finance', 'Oracle', 'Asset360', 'Inbound', 'Daily (01:00)', '20 Nov, 01:00', 'Success', true, { fields: 11 }),
  job(10, 'Purchase Order Sync', 'finance', 'SAP', 'Asset360', 'Bi-directional', 'Hourly', '20 Nov, 14:00', 'Success', true, { fields: 20 }),
  job(11, 'Department / Org Unit Sync', 'people', 'SAP', 'People360', 'Inbound', 'Daily (01:00)', '20 Nov, 01:00', 'Success', true, { fields: 7 }),
  job(12, 'Contractor Sync', 'people', 'Microsoft', 'People360', 'Inbound', 'Every 6 hours', '20 Nov, 12:00', 'Success', true, { fields: 15 }),
  job(13, 'Access Card Holder Sync', 'security', 'ACS', 'People360', 'Outbound', 'Every 15 min', '20 Nov, 14:30', 'Running', true, { fields: 9 }),
  job(14, 'Visitor Sync', 'security', 'ACS', 'People360', 'Inbound', 'Every 5 min', '20 Nov, 14:28', 'Success', true, { fields: 8 }),
  job(15, 'BMS Meter Readings', 'environment', 'BMS', 'Environment360', 'Inbound', 'Every 15 min', '20 Nov, 14:30', 'Running', true, { fields: 5 }),
  job(16, 'Energy Consumption Sync', 'environment', 'BMS', 'Environment360', 'Inbound', 'Hourly', '20 Nov, 14:00', 'Success', true, { fields: 6 }),
  job(17, 'Waste Records Sync', 'environment', 'Oracle', 'Environment360', 'Inbound', 'Daily (01:00)', '12 Nov, 01:00', 'Success', false, { fields: 9 }),
  job(18, 'Fire Alarm Events', 'security', 'BMS', 'Asset360', 'Inbound', 'Real-time', '20 Nov, 14:22', 'Success', true, { fields: 7 }),
  job(19, 'Camera Inventory Sync', 'asset', 'VMS', 'Asset360', 'Inbound', 'Daily (01:00)', '20 Nov, 01:00', 'Success', true, { fields: 10 }),
  job(20, 'GIS Site Boundaries', 'location', 'GIS', 'Asset360', 'Inbound', 'Weekly (Sun 02:00)', '08 Nov, 02:00', 'Success', false, { fields: 4 }),
  job(21, 'Payroll Hours Export', 'attendance', 'SAP', 'People360', 'Outbound', 'Daily (01:00)', '19 Nov, 23:00', 'Failed', true, { fields: 12 }),
  job(22, 'Leave Balance Sync', 'people', 'SAP', 'People360', 'Inbound', 'Daily (01:00)', '14 Nov, 01:30', 'Success', false, { fields: 6 }),
  job(23, 'Warranty Contracts Sync', 'asset', 'Oracle', 'Asset360', 'Inbound', 'Weekly (Sun 02:00)', '16 Nov, 02:00', 'Success', true, { fields: 13 }),
  job(24, 'Legacy CMMS History', 'workorder', 'Maximo', 'Asset360', 'Inbound', 'Monthly', '01 Nov, 03:00', 'Success', false, { fields: 28 })
];

export const SYNC_RUNS: SyncRun[] = mockOnly<SyncRun[]>(() => [
  { time: '20 Nov, 14:30', job: 'Employee Master Sync', records: 24_520, result: 'Success', seconds: 192 },
  { time: '20 Nov, 14:15', job: 'Work Order Sync', records: 4_892, result: 'Success', seconds: 107 },
  { time: '20 Nov, 14:00', job: 'Asset Master Sync', records: 82_340, result: 'Success', seconds: 266 },
  { time: '20 Nov, 13:45', job: 'Attendance Sync', records: 12_960, result: 'Success', seconds: 131 },
  { time: '20 Nov, 01:00', job: 'Location / Site Sync', records: 320, result: 'Success', seconds: 56 },
  { time: '20 Nov, 01:00', job: 'Cost Center Sync', records: 1_184, result: 'Success', seconds: 41 },
  { time: '19 Nov, 23:00', job: 'Payroll Hours Export', records: 0, result: 'Failed', seconds: 18 }
], []);

/** Headline figures from the design (24 h totals that cover runs not listed on the page) */
export const COMPLETED_24H = 3_620;
export const FAILED_24H = 18;
export const SYNCED_24H = '12.8M';
export const SUCCESS_RATE = '99.50%';

/** Sync Monitoring (Last 7 Days) */
export const MONITOR_LABELS = ['14 Nov', '15 Nov', '16 Nov', '17 Nov', '18 Nov', '19 Nov', '20 Nov'];
export const MONITOR_RECORDS = [1_900_000, 2_050_000, 2_250_000, 2_500_000, 2_650_000, 2_900_000, 3_950_000];
export const MONITOR_SUCCESS = [99.4, 99.5, 99.5, 99.4, 99.6, 99.5, 99.6];

/** Sync Summary (Last 7 Days) */
export const SUMMARY = [
  { label: 'Records Synced', value: '87.4M', sub: '', tone: 'purple' },
  { label: 'Successful', value: '86.9M', sub: '(99.43%)', tone: 'green' },
  { label: 'Failed', value: '432K', sub: '(0.49%)', tone: 'red' },
  { label: 'Retries', value: '6,420', sub: '', tone: 'blue' },
  { label: 'Avg. Sync Time', value: '2.3 min', sub: '', tone: 'blue' }
] as const;

export const FLOW_STEPS = ['Extract / Capture Changes', 'Transform & Map Data', 'Validate & Apply Business Rules', 'Sync to Target (Real-time / Scheduled)', 'Handle Conflicts & Retries', 'Audit & Notify'];
