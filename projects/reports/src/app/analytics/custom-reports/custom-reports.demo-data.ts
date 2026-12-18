import { SAMPLE_ASSETS, SAMPLE_INSPECTIONS, SAMPLE_SITES, SAMPLE_WORK_ORDERS, finDepreciation, finLedger, mockOnly, sampleDay } from 'shared-ui';
import { CURRENT_USER } from '../shared/analytics-common';
import { DEMO_ASSETS } from '../shared/analytics-demo';
import { SCHEDULES, blankDefinition } from './custom-reports.data';
import { CustomReport, FieldKind, ReportDefinition, ReportRow, ReportStatus, ReportVisibility } from './custom-reports.model';

// Static demo data for Custom Reports (no backend): the field catalogue the service turns into DATA_SOURCES / FIELD_GROUPS,
// the asset rows every report runs against in the browser, and the saved reports the library starts with.

/** The signed-in demo user (owner of "my" reports). */
export const DEMO_USER = { id: 'USR-000101', name: CURRENT_USER.name || 'Demo User' };

/** Library Module filter (stands in for the API options modules). */
export const DEMO_MODULES = [
  'Assets', 'WIP / Operations', 'Maintenance', 'Inspection', 'Inventory', 'Movement & Custody', 'Audit & Compliance', 'Financial'
];

/** A data source reports join on the asset; assets is always included. */
export interface SourceSpec { key: string; label: string; description: string; required: boolean }
export interface FieldSpec { key: string; label: string; kind: FieldKind; dataSource: string; values?: string[] }
export interface FieldGroupSpec { group: string; fields: FieldSpec[] }

export const SOURCE_SPECS: SourceSpec[] = [
  { key: 'assets', label: 'Assets', description: 'Asset register: category, location, condition, status and cost', required: true },
  { key: 'maintenance', label: 'Maintenance', description: 'Work orders, maintenance cost and reliability (MTBF / MTTR)', required: false },
  { key: 'inspection', label: 'Inspection', description: 'Inspection results, scores, findings and the next due date', required: false }
];

const CONDITIONS = ['Good', 'Fair', 'Poor'];
const ASSET_STATUSES = ['Active', 'Under Maintenance', 'In Repair', 'Checked Out', 'In Storage', 'Disposed'];
const RESULTS = ['Pass', 'Pass with remarks', 'Fail'];
const SITES = SAMPLE_SITES.map((s) => s.name);

const CATEGORIES: string[] = mockOnly(() => [...new Set(SAMPLE_ASSETS.map((a) => a.category))].sort(), [] as string[]);

export const FIELD_GROUP_SPECS: FieldGroupSpec[] = [
  {
    group: 'Asset Information',
    fields: [
      { key: 'asset_id', label: 'Asset ID', kind: 'text', dataSource: 'assets' },
      { key: 'asset_name', label: 'Asset Name', kind: 'text', dataSource: 'assets' },
      { key: 'asset_category', label: 'Asset Category', kind: 'text', dataSource: 'assets', values: CATEGORIES },
      { key: 'location', label: 'Location', kind: 'text', dataSource: 'assets', values: SITES },
      { key: 'condition', label: 'Condition', kind: 'text', dataSource: 'assets', values: CONDITIONS },
      { key: 'asset_status', label: 'Asset Status', kind: 'text', dataSource: 'assets', values: ASSET_STATUSES },
      { key: 'manufacturer', label: 'Manufacturer', kind: 'text', dataSource: 'assets' },
      { key: 'purchase_date', label: 'Purchase Date', kind: 'date', dataSource: 'assets' }
    ]
  },
  {
    group: 'Financial',
    fields: [
      { key: 'purchase_cost', label: 'Purchase Cost', kind: 'money', dataSource: 'assets' },
      { key: 'book_value', label: 'Net Book Value', kind: 'money', dataSource: 'assets' },
      { key: 'depreciation_ytd', label: 'Depreciation (YTD)', kind: 'money', dataSource: 'assets' },
      { key: 'utilization_pct', label: 'Utilization', kind: 'percent', dataSource: 'assets' }
    ]
  },
  {
    group: 'Maintenance',
    fields: [
      { key: 'maintenance_cost', label: 'Maintenance Cost', kind: 'money', dataSource: 'maintenance' },
      { key: 'open_work_orders', label: 'Open Work Orders', kind: 'number', dataSource: 'maintenance' },
      { key: 'total_work_orders', label: 'Total Work Orders', kind: 'number', dataSource: 'maintenance' },
      { key: 'last_service_date', label: 'Last Service Date', kind: 'date', dataSource: 'maintenance' },
      { key: 'mtbf_hours', label: 'MTBF (hours)', kind: 'number', dataSource: 'maintenance' },
      { key: 'mttr_hours', label: 'MTTR (hours)', kind: 'number', dataSource: 'maintenance' },
      { key: 'pm_compliance', label: 'PM Compliance', kind: 'percent', dataSource: 'maintenance' },
      { key: 'technician', label: 'Assigned Technician', kind: 'text', dataSource: 'maintenance' }
    ]
  },
  {
    group: 'Inspection',
    fields: [
      { key: 'last_inspection_date', label: 'Last Inspection Date', kind: 'date', dataSource: 'inspection' },
      { key: 'last_inspection_result', label: 'Last Inspection Result', kind: 'text', dataSource: 'inspection', values: RESULTS },
      { key: 'inspection_score', label: 'Inspection Score', kind: 'percent', dataSource: 'inspection' },
      { key: 'failed_inspections', label: 'Failed Inspections', kind: 'number', dataSource: 'inspection' },
      { key: 'open_findings', label: 'Open Findings', kind: 'number', dataSource: 'inspection' },
      { key: 'next_inspection_date', label: 'Next Inspection Date', kind: 'date', dataSource: 'inspection' },
      { key: 'inspector', label: 'Inspector', kind: 'text', dataSource: 'inspection' }
    ]
  }
];

// ----- Asset rows (one per asset; maintenance and inspection figures are per asset) -----

/** 'YYYY-MM-DD' `days` from today (UTC). */
export function daysFromToday(days: number): string {
  const d = new Date();
  d.setUTCHours(0, 0, 0, 0);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/** One row per asset of the shared register; maintenance and inspection figures come from its work orders, inspections and the finance ledger. */
function buildAssetRows(): ReportRow[] {
  const ledger = finLedger('all');
  const maintCost = new Map(ledger.tco.map((t) => [t.tag, t.maintenance]));
  const demo = new Map(DEMO_ASSETS.map((d) => [d.assetId, d]));
  const today = sampleDay(0);
  return SAMPLE_ASSETS.map((a) => {
    const wos = SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === a.tag);
    const pm = wos.filter((w) => w.kind === 'Preventive' && (w.status === 'Completed' || w.overdue));
    const pmOnTime = pm.filter((w) => w.status === 'Completed' && (w.completed ?? '') <= w.due).length;
    const insp = SAMPLE_INSPECTIONS.filter((i) => i.assetTag === a.tag);
    const done = insp.filter((i) => i.status === 'Completed').sort((x, y) => y.dayOffset - x.dayOffset);
    const next = insp.filter((i) => i.status === 'Scheduled' || i.status === 'In Progress').sort((x, y) => x.dayOffset - y.dayOffset)[0];
    const last = done[0];
    const failed = insp.filter((i) => i.result === 'Fail').length;
    const score = last ? (last.result === 'Pass' ? 92 : last.result === 'Pass with remarks' ? 80 : 62) + (a.health % 7) : 0;
    const dep = a.status === 'Disposed' ? Math.round(a.cost * 0.9) : finDepreciation(a);
    const live = a.status !== 'Disposed' && (new Date(today).getTime() - new Date(a.purchaseDate).getTime()) / (365.25 * 86_400_000) < 8;
    const d = demo.get(a.tag);
    return {
      asset_id: a.tag,
      asset_name: a.name,
      asset_category: a.category,
      location: a.siteName,
      condition: a.condition,
      asset_status: a.status,
      manufacturer: a.manufacturer,
      purchase_date: a.purchaseDate,
      purchase_cost: a.cost,
      book_value: Math.max(a.cost - dep, Math.round(a.cost * 0.1)),
      depreciation_ytd: live ? Math.round((a.cost * 0.9) / 8) : 0,
      utilization_pct: a.utilization,
      maintenance_cost: maintCost.get(a.tag) ?? 0,
      open_work_orders: wos.filter((w) => w.status !== 'Completed').length,
      total_work_orders: wos.length,
      last_service_date: a.lastService,
      mtbf_hours: d?.mtbfHours ?? 0,
      mttr_hours: d?.mttrHours ?? 0,
      pm_compliance: pm.length ? Math.round((pmOnTime / pm.length) * 1000) / 10 : 100,
      technician: wos.find((w) => w.status !== 'Completed')?.assignee ?? wos[0]?.assignee ?? '-',
      last_inspection_date: last ? sampleDay(last.dayOffset) : '-',
      last_inspection_result: last?.result ?? '-',
      inspection_score: score,
      failed_inspections: failed,
      open_findings: last && last.result !== 'Pass' ? (last.result === 'Fail' ? 3 : 1) : 0,
      next_inspection_date: next ? sampleDay(next.dayOffset) : '-',
      inspector: (next ?? last)?.inspector ?? '-'
    };
  });
}

/** The asset rows every custom report runs against (the shared register: 60 assets). */
export const ASSET_ROWS: ReportRow[] = mockOnly(() => buildAssetRows(), [] as ReportRow[]);

// ----- Saved reports -----

/** Owners of the seeded reports; reports of other owners are read-only (canEdit false). */
export const DEMO_OWNERS = [
  DEMO_USER,
  { id: 'USR-000134', name: 'Rohan Desai' },
  { id: 'USR-000142', name: 'Isha Verma' },
  { id: 'USR-000157', name: 'Meera Iyer' },
  { id: 'USR-000163', name: 'Sanjay Patil' }
];

/** 'YYYY-MM-DDTHH:mm' in Asia/Kolkata (UTC+5:30), `days` from now. */
export function istStamp(days = 0): string {
  return new Date(Date.now() + days * 86_400_000 + 5.5 * 3_600_000).toISOString().slice(0, 16);
}

interface Seed {
  id: string;
  name: string;
  description: string;
  owner: number;
  module: string;
  status: ReportStatus;
  visibility: ReportVisibility;
  schedule?: string;
  favourite?: boolean;
  /** Days since the last change */
  updated: number;
  def: Partial<ReportDefinition>;
}

const SEEDS: Seed[] = [
  {
    id: 'CR-1001', name: 'Maintenance Cost by Category', owner: 0, module: 'Maintenance', status: 'Scheduled', visibility: 'Organization',
    description: 'Total maintenance spend and open work orders per asset category.', schedule: 'Monthly – 1st day, 08:00', favourite: true, updated: 1.2,
    def: {
      sourceKey: 'assets+maintenance', fields: ['asset_category', 'maintenance_cost', 'open_work_orders'], groupBy: 'asset_category',
      sortBy: 'maintenance_cost', sortDir: 'desc', viz: 'Bar', chartValue: 'maintenance_cost'
    }
  },
  {
    id: 'CR-1002', name: 'Failed Inspections by Location', owner: 0, module: 'Inspection', status: 'Published', visibility: 'My team',
    description: 'Failed inspections and open findings per site.', favourite: true, updated: 3.5,
    def: {
      sourceKey: 'assets+inspection', fields: ['location', 'failed_inspections', 'open_findings'], groupBy: 'location',
      sortBy: 'failed_inspections', sortDir: 'desc', viz: 'Bar', chartValue: 'failed_inspections'
    }
  },
  {
    id: 'CR-1003', name: 'Assets in Fair or Poor Condition', owner: 1, module: 'Assets', status: 'Published', visibility: 'Organization',
    description: 'Ageing assets that are candidates for overhaul or replacement.', updated: 6.1,
    def: {
      sourceKey: 'assets', fields: ['asset_id', 'asset_name', 'asset_category', 'location', 'condition', 'purchase_date'],
      filters: [
        { field: 'condition', op: 'not equals', value: 'Good' }
      ],
      sortBy: 'purchase_date', sortDir: 'asc', rowLimit: 50
    }
  },
  {
    id: 'CR-1004', name: 'Net Book Value by Category', owner: 0, module: 'Financial', status: 'Scheduled', visibility: 'Organization',
    description: 'Purchase cost against current net book value for each category.', schedule: 'Quarterly – 1st day, 08:00', updated: 9.4,
    def: {
      sourceKey: 'assets', fields: ['asset_category', 'purchase_cost', 'book_value'], groupBy: 'asset_category',
      sortBy: 'book_value', sortDir: 'desc', viz: 'Donut', chartValue: 'book_value'
    }
  },
  {
    id: 'CR-1005', name: 'Assets with 2+ Open Work Orders', owner: 2, module: 'Maintenance', status: 'Draft', visibility: 'My team',
    description: 'Backlog hotspots by asset and technician.', updated: 12.3,
    def: {
      sourceKey: 'assets+maintenance', fields: ['asset_id', 'asset_name', 'location', 'open_work_orders', 'technician'],
      filters: [{ field: 'open_work_orders', op: '≥', value: '2' }], sortBy: 'open_work_orders', sortDir: 'desc'
    }
  },
  {
    id: 'CR-1006', name: 'Inspections Due in the Next 30 Days', owner: 0, module: 'Inspection', status: 'Scheduled', visibility: 'My team',
    description: 'Upcoming inspections with the last result and the assigned inspector.', schedule: 'Weekly – Monday, 08:00', updated: 2.7,
    def: {
      sourceKey: 'assets+inspection', fields: ['asset_id', 'asset_name', 'location', 'next_inspection_date', 'last_inspection_result', 'inspector'],
      filters: [
        { field: 'next_inspection_date', op: 'after', value: daysFromToday(-1) },
        { field: 'next_inspection_date', op: 'before', value: daysFromToday(31) }
      ],
      sortBy: 'next_inspection_date', sortDir: 'asc', rowLimit: 50
    }
  },
  {
    id: 'CR-1007', name: 'Maintenance Cost per Work Order', owner: 0, module: 'Maintenance', status: 'Draft', visibility: 'Only me',
    description: 'Average cost of each work order, highest first.', updated: 0.3,
    def: {
      sourceKey: 'assets+maintenance',
      calcFields: [{ key: 'calc_cost_per_work_order', label: 'Cost per Work Order', left: 'maintenance_cost', op: '÷', right: 'total_work_orders' }],
      fields: ['asset_id', 'asset_name', 'asset_category', 'maintenance_cost', 'total_work_orders', 'calc_cost_per_work_order'],
      sortBy: 'calc_cost_per_work_order', sortDir: 'desc'
    }
  },
  {
    id: 'CR-1008', name: 'PM Compliance and MTTR by Location', owner: 3, module: 'Maintenance', status: 'Published', visibility: 'Organization',
    description: 'Average preventive maintenance compliance and repair time per site.', updated: 18.6,
    def: {
      sourceKey: 'assets+maintenance', fields: ['location', 'pm_compliance', 'mttr_hours'], groupBy: 'location', aggregate: 'Average',
      sortBy: 'pm_compliance', sortDir: 'desc', viz: 'Bar', chartValue: 'pm_compliance'
    }
  },
  {
    id: 'CR-1009', name: 'Asset Health Overview', owner: 0, module: 'Assets', status: 'Published', visibility: 'Organization',
    description: 'Condition, maintenance spend and inspection score for every asset.', favourite: true, updated: 22.1,
    def: {
      sourceKey: 'assets+maintenance+inspection',
      fields: ['asset_id', 'asset_name', 'condition', 'maintenance_cost', 'inspection_score', 'last_inspection_result'],
      sortBy: 'inspection_score', sortDir: 'asc', rowLimit: 100
    }
  },
  {
    id: 'CR-1010', name: 'Depreciation YTD by Category', owner: 4, module: 'Financial', status: 'Draft', visibility: 'My team',
    description: 'Year-to-date depreciation charge split by asset category.', updated: 31.8,
    def: {
      sourceKey: 'assets', fields: ['asset_category', 'depreciation_ytd'], groupBy: 'asset_category',
      sortBy: 'depreciation_ytd', sortDir: 'desc', viz: 'Donut', chartValue: 'depreciation_ytd'
    }
  },
  {
    id: 'CR-1011', name: 'Assets Purchased in the Last 2 Years', owner: 0, module: 'Assets', status: 'Draft', visibility: 'Only me',
    description: 'Recent acquisitions with manufacturer and purchase cost.', updated: 44.5,
    def: {
      sourceKey: 'assets', fields: ['asset_id', 'asset_name', 'manufacturer', 'purchase_date', 'purchase_cost'],
      filters: [{ field: 'purchase_date', op: 'after', value: daysFromToday(-730) }], sortBy: 'purchase_date', sortDir: 'desc'
    }
  },
  {
    id: 'CR-1012', name: 'Monthly Utilization by Category', owner: 1, module: 'Assets', status: 'Scheduled', visibility: 'Organization',
    description: 'Average utilization of active assets per category.', schedule: 'Daily – 07:00', updated: 58.2,
    def: {
      sourceKey: 'assets', fields: ['asset_category', 'utilization_pct'], groupBy: 'asset_category', aggregate: 'Average',
      filters: [{ field: 'asset_status', op: 'equals', value: 'Active' }],
      sortBy: 'utilization_pct', sortDir: 'desc', viz: 'Line', chartValue: 'utilization_pct'
    }
  }
];

/** The saved custom reports the library starts with (full definitions). */
export function seedReports(): CustomReport[] {
  return SEEDS.map((s) => {
    const owner = DEMO_OWNERS[s.owner];
    return {
      ...blankDefinition(s.def.sourceKey),
      ...JSON.parse(JSON.stringify(s.def)) as Partial<ReportDefinition>,
      id: s.id,
      name: s.name,
      description: s.description,
      owner: owner.name,
      ownerId: owner.id,
      module: s.module,
      status: s.status,
      favourite: !!s.favourite,
      updatedAt: istStamp(-s.updated),
      visibility: s.visibility,
      schedule: s.schedule ?? SCHEDULES[0],
      canEdit: owner.id === DEMO_USER.id,
      loaded: true
    };
  });
}
