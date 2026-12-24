import { mockOnly, sampleDMY } from 'shared-ui';
import { REPORT_MODULES, ReportModule } from '../reporting-common';
import type { ApiFilter } from '../reporting-store';

export type ReportType = 'Standard' | 'Custom';
export type ReportKind = 'Tabular' | 'Summary' | 'Analytical';
export type ChartKind = 'Donut + Bar' | 'Bar' | 'Line' | 'Table only';
export type GroupBy = 'Location' | 'Category' | 'Department' | 'Status';

export interface ReportRow {
  id: string;
  name: string;
  module: string;
  type: ReportType;
  owner: string;
  updated: string;
  runs: number;
  code?: string;
  canRun?: boolean;
  canEdit?: boolean;
}

export interface Schedule {
  id: string;
  report: string;
  frequency: string;
  nextRun: string;
  format: string;
  recipients: number;
  active: boolean;
  code?: string;
  last?: string;
  failed?: boolean;
}

export interface Distribution {
  name: string;
  channel: 'Email' | 'Microsoft Teams' | 'SFTP' | 'Webhook' | 'Asset360';
  recipients: number;
  reports: number;
  lastSent: string;
  id?: string;
  /** "User:key" / "Role:name" */
  members?: string[];
  canEdit?: boolean;
  canDelete?: boolean;
}

export interface ReportTemplate {
  name: string;
  module: string;
  kind: ReportKind;
  fields: number;
  createdBy: string;
  id?: string;
  canUse?: boolean;
  canEdit?: boolean;
}

export interface FilterRule {
  field: string;
  operator: string;
  value: string;
  /** The filter as the server has it, sent back when unchanged */
  raw?: ApiFilter;
}

const OWNERS = ['Demo Admin', 'Isha Verma', 'Meera Iyer', 'Isha Verma', 'Kabir Shah'];

/** The 8 standard reports on page one of the design */
const DESIGN_STANDARD: [string, ReportModule][] = [
  ['Asset Register', 'Assets'],
  ['Maintenance Compliance', 'Maintenance'],
  ['Work Order Summary', 'Maintenance'],
  ['Inspection Status', 'Inspection'],
  ['Inventory Stock Status', 'Inventory'],
  ['People Attendance Summary', 'People360'],
  ['Access Control Events', 'People360'],
  ['Visitor Summary', 'People360']
];

const TOPICS: Record<ReportModule, string[]> = {
  Assets: ['Asset Utilization', 'Asset Depreciation', 'Asset Movement', 'Warranty Expiry', 'Asset Condition', 'Asset Age Profile', 'Idle Assets', 'Asset Transfers', 'Critical Assets', 'Asset Audit'],
  Maintenance: ['PM Schedule', 'MTTR Analysis', 'MTBF Analysis', 'Backlog Ageing', 'Technician Productivity', 'Breakdown History', 'Spare Parts Usage', 'Maintenance Cost', 'SLA Performance', 'Downtime'],
  Inspection: ['Inspection Findings', 'Checklist Compliance', 'Overdue Inspections', 'Safety Observations', 'Audit Results', 'Non-Conformance', 'Inspector Workload', 'Inspection Trend', 'Corrective Actions', 'Permit Inspections'],
  Inventory: ['Stock Valuation', 'Reorder Levels', 'Stock Movement', 'Slow Moving Items', 'Goods Receipt', 'Material Issue', 'Stock Ageing', 'Cycle Count', 'Supplier Lead Time', 'Warehouse Capacity'],
  People360: ['Shift Roster', 'Overtime', 'Leave Balance', 'Contractor Hours', 'Training Compliance', 'Headcount', 'Late Arrivals', 'Badge Usage', 'Visitor Trend', 'Workforce Skills'],
  Financial: ['Budget vs Actual', 'Cost Centre Spend', 'Capex Tracking', 'Invoice Ageing', 'Vendor Spend', 'Opex Trend', 'Asset Book Value', 'Purchase Orders', 'Cost per Asset', 'Lifecycle Cost']
};

function buildReports(): ReportRow[] {
  const rows: ReportRow[] = [];
  const push = (name: string, module: ReportModule, type: ReportType) => {
    const n = rows.length;
    rows.push({
      id: `RPT-${String(n + 1).padStart(4, '0')}`,
      name,
      module,
      type,
      owner: type === 'Standard' ? 'System' : OWNERS[n % OWNERS.length],
      updated: `${String(1 + (n % 27)).padStart(2, '0')} Nov 2026`,
      runs: 40 + ((n * 37) % 460)
    });
  };
  DESIGN_STANDARD.forEach(([name, module]) => push(name, module, 'Standard'));
  // 60 more standard reports and 56 custom ones so the library totals 68 / 56 / 124 as in the design
  const combos: [string, ReportModule][] = [];
  for (let i = 0; i < 10; i++) REPORT_MODULES.forEach((m) => combos.push([TOPICS[m][i], m]));
  combos.slice(0, 60).forEach(([topic, m]) => push(`${topic} Report`, m, 'Standard'));
  combos.slice(0, 56).forEach(([topic, m], i) => push(`${topic} – ${['By Site', 'Monthly', 'Executive', 'Detailed'][i % 4]}`, m, 'Custom'));
  return rows;
}

export const REPORTS: ReportRow[] = buildReports();

const FREQS: Schedule['frequency'][] = ['Daily', 'Weekly', 'Monthly'];
/** 18 scheduled reports whose recipients add up to the design's 42 active subscriptions */
export const SCHEDULES: Schedule[] = Array.from({ length: 18 }, (_, i) => ({
  id: `SCH-${String(101 + i)}`,
  report: REPORTS[(i * 7) % REPORTS.length].name,
  frequency: FREQS[i % 3],
  nextRun: `${String(2 + (i % 26)).padStart(2, '0')} Dec 2026, ${String(6 + (i % 4) * 2).padStart(2, '0')}:00`,
  format: ['PDF', 'Excel', 'CSV'][i % 3],
  recipients: [3, 2, 2][i % 3],
  active: true
}));

export const DISTRIBUTIONS: Distribution[] = mockOnly<Distribution[]>(() => [
  { name: 'Executive Leadership', channel: 'Email', recipients: 8, reports: 6, lastSent: `${sampleDMY(0)}, 07:00` },
  { name: 'Maintenance Supervisors', channel: 'Microsoft Teams', recipients: 14, reports: 5, lastSent: `${sampleDMY(0)}, 06:30` },
  { name: 'Finance Controllers', channel: 'Email', recipients: 6, reports: 3, lastSent: `${sampleDMY(-1)}, 18:00` },
  { name: 'ERP Data Lake', channel: 'SFTP', recipients: 1, reports: 2, lastSent: `${sampleDMY(0)}, 02:00` },
  { name: 'HSE Committee', channel: 'Webhook', recipients: 3, reports: 2, lastSent: `${sampleDMY(-2)}, 09:00` }
], []);

export const TEMPLATES: ReportTemplate[] = [
  { name: 'Utilization by Location', module: 'Assets', kind: 'Analytical', fields: 8, createdBy: 'Demo Admin' },
  { name: 'Monthly PM Compliance', module: 'Maintenance', kind: 'Summary', fields: 6, createdBy: 'Meera Iyer' },
  { name: 'Inspection Findings Log', module: 'Inspection', kind: 'Tabular', fields: 10, createdBy: 'Isha Verma' },
  { name: 'Stock Below Reorder', module: 'Inventory', kind: 'Tabular', fields: 7, createdBy: 'Isha Verma' },
  { name: 'Attendance Exceptions', module: 'People360', kind: 'Summary', fields: 5, createdBy: 'Kabir Shah' }
];

export const BUILDER_STEPS = ['Report Details', 'Data Source', 'Select Fields', 'Filters & Conditions', 'Grouping & Summary', 'Visualization', 'Schedule & Share'];

export const DATA_SOURCES: Record<ReportModule, string[]> = {
  Assets: ['Asset Register', 'Asset Utilization Log', 'Asset Movements'],
  Maintenance: ['Work Orders', 'PM Schedules', 'Downtime Log'],
  Inspection: ['Inspection Results', 'Checklists', 'Findings'],
  Inventory: ['Stock Ledger', 'Goods Receipts', 'Material Issues'],
  People360: ['Attendance', 'Access Events', 'Visitors'],
  Financial: ['General Ledger', 'Purchase Orders', 'Invoices']
};

export const FIELDS: Record<ReportModule, string[]> = {
  Assets: ['Asset ID', 'Asset Name', 'Category', 'Location', 'Status', 'Utilization %', 'Purchase Value', 'Criticality'],
  Maintenance: ['Work Order', 'Asset', 'Type', 'Priority', 'Status', 'Technician', 'Labour Hours', 'Cost'],
  Inspection: ['Inspection ID', 'Checklist', 'Inspector', 'Result', 'Score', 'Findings', 'Due Date'],
  Inventory: ['Item Code', 'Description', 'Central Warehouse', 'On Hand', 'Reorder Level', 'Unit Cost', 'Value'],
  People360: ['Employee', 'Department', 'Shift', 'Check-in', 'Check-out', 'Status', 'Hours'],
  Financial: ['Document', 'Cost Centre', 'Account', 'Amount', 'Vendor', 'Posting Date']
};

export const OPERATORS = ['equals', 'not equals', 'greater than', 'less than', 'contains'];
export const DATE_RANGES = ['Last 7 Days', 'Last 30 Days', 'This Month', 'Last Quarter', 'Year to Date'];
export const GROUP_BYS: GroupBy[] = ['Location', 'Category', 'Department', 'Status'];
export const SUMMARIES = ['Average', 'Sum', 'Count', 'Min', 'Max'];
export const CHART_KINDS: ChartKind[] = ['Donut + Bar', 'Bar', 'Line', 'Table only'];
export const FREQUENCIES = ['Daily', 'Weekly', 'Monthly'];
export const FORMATS = ['PDF', 'Excel', 'CSV'];

/** Preview buckets per grouping: label, base value (%) and record count (weights the overall figure) */
export const GROUP_DATA: Record<GroupBy, { label: string; value: number; records: number }[]> = {
  Location: [
    { label: 'Riverside Plant', value: 92, records: 12000 },
    { label: 'Central Warehouse', value: 78, records: 8650 },
    { label: 'Tech Park Office', value: 65, records: 5420 },
    { label: 'Central Warehouse', value: 60, records: 4980 }
  ],
  Category: [
    { label: 'HVAC', value: 86, records: 6400 },
    { label: 'Electrical', value: 74, records: 9200 },
    { label: 'Fleet', value: 69, records: 3100 },
    { label: 'IT Equipment', value: 81, records: 12350 }
  ],
  Department: [
    { label: 'Operations', value: 88, records: 11800 },
    { label: 'Facilities', value: 76, records: 7300 },
    { label: 'Logistics', value: 71, records: 6900 },
    { label: 'Admin', value: 58, records: 5050 }
  ],
  Status: [
    { label: 'In Use', value: 94, records: 18400 },
    { label: 'Idle', value: 41, records: 5600 },
    { label: 'Under Maint.', value: 22, records: 2900 },
    { label: 'Standby', value: 63, records: 4150 }
  ]
};

/** Metric shown in the preview for each module, and how far its values sit from the base buckets */
export const MODULE_METRIC: Record<ReportModule, { label: string; offset: number }> = {
  Assets: { label: 'Utilization', offset: 0 },
  Maintenance: { label: 'PM Compliance', offset: 4 },
  Inspection: { label: 'Pass Rate', offset: 6 },
  Inventory: { label: 'Stock Availability', offset: -3 },
  People360: { label: 'Attendance', offset: 8 },
  Financial: { label: 'Budget Utilization', offset: -6 }
};
