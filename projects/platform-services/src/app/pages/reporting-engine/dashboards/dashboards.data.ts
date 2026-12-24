import { SAMPLE_ASSETS, SAMPLE_COUNTS, SAMPLE_SITES, SAMPLE_STAFF, SAMPLE_WORK_ORDER_COUNTS, sampleDMY } from 'shared-ui';
import { RA_COLORS } from '../../../kit';

export type WidgetKey = 'utilization' | 'workOrders' | 'attendance' | 'alerts' | 'kpis' | 'locations';
export type Visibility = 'Private' | 'Team' | 'Public';
export type Permission = 'None' | 'View' | 'Edit';

export interface WidgetDef {
  /** WidgetKey in the sample data, the library code with a server */
  key: string;
  title: string;
  type: string;
  module: string;
  description: string;
}

export interface Dashboard {
  id: string;
  name: string;
  module: string;
  widgets: string[];
  owner: string;
  visibility: Visibility;
  updated: string;
  code?: string;
  canEdit?: boolean;
}

export interface KpiDef {
  name: string;
  module: string;
  current: number;
  target: number;
  unit: string;
  /** Whether a higher value is better (≥ target) or a lower one (≤ target) */
  higherIsBetter: boolean;
}

export interface AlertItem {
  id: string;
  category: string;
  title: string;
  site: string;
  raised: string;
}

export interface SiteInfo {
  name: string;
  assets: number;
  /** Pin position on the map, in % of the map box */
  x: number;
  y: number;
}

export const HEADLINE = {
  totalAssets: SAMPLE_COUNTS.assets,
  totalAssetsDelta: '+5.2%',
  people: SAMPLE_STAFF.length,
  peopleDelta: '+3.1%',
  workOrdersDelta: '+12.4%',
  inspections: 96,
  inspectionsDelta: '+8.1%',
  alertsDelta: '+14.3%'
};

export const MODULES = ['Assets', 'Maintenance', 'Inspection', 'People360', 'Access Control', 'Environment'];

const pctOf = (n: number): number => Math.round((n / SAMPLE_COUNTS.assets) * 100);
const STATUS_N = SAMPLE_COUNTS.byStatus as Record<string, number>;
export const UTILIZATION = [
  { name: 'In Use', value: pctOf(STATUS_N['Active'] ?? 0), color: '#16a34a' },
  { name: 'Idle', value: pctOf((STATUS_N['In Storage'] ?? 0) + (STATUS_N['Checked Out'] ?? 0)), color: RA_COLORS.sky },
  { name: 'Under Maintenance', value: pctOf((STATUS_N['Under Maintenance'] ?? 0) + (STATUS_N['In Repair'] ?? 0)), color: '#facc15' },
  { name: 'Not Available', value: pctOf(STATUS_N['Disposed'] ?? 0), color: '#d1d5db' }
];

export const WORK_ORDER_STATUS = [
  { name: 'Open', value: SAMPLE_WORK_ORDER_COUNTS.open, color: '#22c55e' },
  { name: 'In Progress', value: SAMPLE_WORK_ORDER_COUNTS.inProgress, color: RA_COLORS.sky },
  { name: 'On Hold', value: SAMPLE_WORK_ORDER_COUNTS.onHold, color: '#c084fc' },
  { name: 'Completed', value: SAMPLE_WORK_ORDER_COUNTS.completed, color: RA_COLORS.orange }
];

export const ATTENDANCE = [
  { name: 'Present', value: 95, color: '#16a34a' },
  { name: 'Absent', value: 3, color: '#f87171' },
  { name: 'On Leave', value: 2, color: '#facc15' }
];

export const ALERT_CATEGORIES = [
  { name: 'Asset', color: '#a855f7' },
  { name: 'Maintenance', color: RA_COLORS.blue },
  { name: 'Inspection', color: RA_COLORS.sky },
  { name: 'Access Control', color: '#a855f7' },
  { name: 'Environment', color: '#67e8f9' }
];

const ALERT_TITLES: Record<string, string[]> = {
  Asset: ['Vibration above threshold', 'Asset offline', 'Geofence exit', 'Runtime limit reached', 'Temperature high', 'Battery low', 'Unauthorised movement', 'Tamper detected', 'Calibration overdue', 'Warranty expiring'],
  Maintenance: ['PM overdue', 'Work order SLA breach', 'Spare part shortage', 'Repeat breakdown', 'Permit pending', 'Technician unavailable'],
  Inspection: ['Inspection overdue', 'Failed checklist', 'Safety finding open', 'Audit due'],
  'Access Control': ['Door forced open', 'Tailgating detected', 'Invalid badge attempts'],
  Environment: ['CO₂ level high']
};
const SITES = SAMPLE_SITES.map((x) => x.name);

/** 24 open alerts from the last 7 days (10 / 6 / 4 / 3 / 1 by category, as in the design) */
export const ALERTS: AlertItem[] = Object.entries(ALERT_TITLES).flatMap(([category, titles], c) =>
  titles.map((title, i) => ({
    id: `ALT-${3100 + c * 20 + i}`,
    category,
    title,
    site: SITES[(c + i) % SITES.length],
    raised: `${sampleDMY(-((c + i) % 7))}, ${String(8 + ((c * 3 + i) % 10)).padStart(2, '0')}:${String((i * 13) % 60).padStart(2, '0')}`
  }))
);

export const KPI_DEFS: KpiDef[] = [
  { name: 'Asset Availability', module: 'Assets', current: 98.2, target: 98, unit: '%', higherIsBetter: true },
  { name: 'Work Order Closure (AVG)', module: 'Maintenance', current: 2.4, target: 3, unit: ' Days', higherIsBetter: false },
  { name: 'Inspection Compliance', module: 'Inspection', current: 96.5, target: 95, unit: '%', higherIsBetter: true },
  { name: 'Access Success Rate', module: 'Access Control', current: 99.7, target: 99, unit: '%', higherIsBetter: true },
  { name: 'SLA Compliance', module: 'Maintenance', current: 99.1, target: 98, unit: '%', higherIsBetter: true },
  { name: 'Mean Time to Repair', module: 'Maintenance', current: 4.6, target: 4, unit: ' h', higherIsBetter: false },
  { name: 'Attendance Rate', module: 'People360', current: 95, target: 93, unit: '%', higherIsBetter: true },
  { name: 'Energy Intensity', module: 'Environment', current: 182, target: 175, unit: ' kWh/m²', higherIsBetter: false }
];

const SITE_PINS: [number, number][] = [[40, 70], [62, 52], [78, 28]];
export const SITES_INFO: SiteInfo[] = SAMPLE_SITES.map((site, i) => ({
  name: site.name,
  assets: SAMPLE_ASSETS.filter((a) => a.siteId === site.id).length,
  x: SITE_PINS[i % SITE_PINS.length][0],
  y: SITE_PINS[i % SITE_PINS.length][1]
}));

export const WIDGETS: WidgetDef[] = [
  { key: 'utilization', title: 'Asset Utilization', type: 'Donut', module: 'Assets', description: 'In use, idle, under maintenance and unavailable assets' },
  { key: 'workOrders', title: 'Work Orders by Status', type: 'Column chart', module: 'Maintenance', description: 'Open, in progress, on hold and completed work orders' },
  { key: 'attendance', title: 'People Attendance (Today)', type: 'Donut', module: 'People360', description: 'Present, absent and on-leave share for today' },
  { key: 'alerts', title: 'Alerts by Category (Last 7 Days)', type: 'Bar chart', module: 'All', description: 'Open alerts grouped by category with drill-down' },
  { key: 'kpis', title: 'Key KPIs', type: 'KPI table', module: 'All', description: 'Current value against target with status' },
  { key: 'locations', title: 'Location Overview', type: 'Map', module: 'Assets', description: 'Sites on a map with asset counts' }
];

export const DASHBOARDS: Dashboard[] = [
  { id: 'DSH-001', name: 'Operations Overview', module: 'All Modules', widgets: ['utilization', 'workOrders', 'attendance', 'alerts', 'kpis', 'locations'], owner: 'Demo Admin', visibility: 'Public', updated: `${sampleDMY(0)}` },
  { id: 'DSH-002', name: 'Maintenance Control Room', module: 'Maintenance', widgets: ['workOrders', 'kpis', 'alerts'], owner: 'Meera Iyer', visibility: 'Team', updated: `${sampleDMY(-1)}` },
  { id: 'DSH-003', name: 'Asset Health', module: 'Assets', widgets: ['utilization', 'locations', 'kpis'], owner: 'Demo Admin', visibility: 'Team', updated: `${sampleDMY(-3)}` },
  { id: 'DSH-004', name: 'Workforce Today', module: 'People360', widgets: ['attendance', 'kpis'], owner: 'Isha Verma', visibility: 'Private', updated: `${sampleDMY(-5)}` },
  { id: 'DSH-005', name: 'HSE Alerts Watch', module: 'Environment', widgets: ['alerts', 'locations'], owner: 'Isha Verma', visibility: 'Public', updated: `${sampleDMY(-8)}` }
];

export const ROLES = ['Administrator', 'Operations Manager', 'Maintenance Supervisor', 'Technician', 'HR Manager', 'Viewer'];

/** Default permission per role (the Access & Sharing grid starts from these for every dashboard) */
export const ROLE_DEFAULTS: Record<string, Permission> = {
  Administrator: 'Edit', 'Operations Manager': 'Edit', 'Maintenance Supervisor': 'View', Technician: 'View', 'HR Manager': 'View', Viewer: 'None'
};

export const REFRESH_INTERVALS = ['Manual', 'Every 1 minute', 'Every 5 minutes', 'Every 15 minutes', 'Every hour'];
export const CACHE_OPTIONS = ['No cache', '1 minute', '5 minutes', '15 minutes'];
