import { SAMPLE_ASSETS, SAMPLE_WORK_ORDER_COUNTS, mockOnly, sampleDay, sampleStamp, sampleIso } from 'shared-ui';

/** Seed data for Work Order – Create / Schedule (designs: Work Order Dashboard + Work Order Scheduling Dashboard). */

export type View = 'wo' | 'calendar';
export type CalMode = 'Day' | 'Week' | 'Month';

export interface AssetInfo {
  id: string;
  code: string;
  name: string;
  type: string;
  model: string;
  serial: string;
  manufacturer: string;
  warranty: string;
  condition: string;
  health: number;
  location: string;
  runtime: string;
  lastMaintenance: string;
  lastMaintenanceNote: string;
  nextPm: string;
  icon: 'ahu' | 'chiller' | 'pump' | 'generator';
}

export interface Technician {
  name: string;
  empId: string;
  role: string;
  available: boolean;
}

export interface TaskRow {
  id: number;
  task: string;
  type: 'Checklist' | 'Task';
  hours: number;
  done: boolean;
}

export interface PartRow {
  code: string;
  description: string;
  qty: number;
  unitCost: number;
}

/** The draft work order edited by both views */
export interface DraftWo {
  no: string;
  title: string;
  type: string;
  priority: string;
  category: string;
  status: string;
  source: string;
  location: string;
  dueBy: string;
  description: string;
  assetId: string;
  /** 'YYYY-MM-DDTHH:mm' */
  plannedStart: string;
  plannedEnd: string;
  team: string;
  technician: string;
  additional: string[];
  vendor: string;
  workType: string;
  service: string;
  recurrence: string;
  recurEvery: number;
  recurUnit: string;
  recurEnd: string;
  safety: string[];
  risk: string;
  approvals: string[];
  laborRate: number;
  toolsCost: number;
  vendorFee: number;
  createdAt: string;
  scheduledAt: string;
}

export interface Closure {
  notes: string;
  actualStart: string;
  actualEnd: string;
  finalStatus: string;
  attachment: string;
  approval: string;
}

export interface CalEvent {
  no: string;
  title: string;
  start: string;
  end: string;
  tone: 'blue' | 'green' | 'purple' | 'amber';
}

export interface CreatedWo {
  no: string;
  title: string;
  asset: string;
  priority: string;
  status: string;
  plannedStart: string;
  plannedEnd: string;
  cost: number;
  at: string;
}

const WO = SAMPLE_WORK_ORDER_COUNTS;
/** Work-order tiles: computed from the shared sample dataset (api mode: zeros). */
export const KPI_BASE = mockOnly(
  () => ({ total: WO.total, open: WO.open + WO.inProgress + WO.onHold, scheduled: WO.open, inProgress: WO.inProgress, completed: WO.completed, overdue: WO.overdue, onTime: 100 }),
  { total: 0, open: 0, scheduled: 0, inProgress: 0, completed: 0, overdue: 0, onTime: 0 },
);

export const STEPS = [
  { no: 1, label: 'Create / Schedule', section: 'sec-details' },
  { no: 2, label: 'Tasks / Checklist', section: 'sec-tasks' },
  { no: 3, label: 'Spare Parts / Tools', section: 'sec-parts' },
  { no: 4, label: 'Labor / Cost', section: 'sec-labor' },
  { no: 5, label: 'Closure / Approval', section: 'sec-closure' }
];

export const WO_TYPES = ['Corrective (Breakdown)', 'Preventive', 'Predictive', 'Inspection', 'Emergency'];
export const PRIORITIES = ['Critical', 'High', 'Medium', 'Low'];
export const CATEGORIES = ['Mechanical', 'HVAC', 'Electrical', 'Plumbing', 'Civil'];
export const STATUSES = ['Draft', 'Open', 'Scheduled', 'In Progress', 'On Hold'];
export const SOURCES = ['Issue Report', 'PM Schedule', 'BMS Alarm', 'Inspection', 'Service Request'];
export const WORK_TYPES = ['Corrective Maintenance', 'Preventive Maintenance', 'Predictive Maintenance', 'Inspection'];
export const SERVICES = ['Inspection & Fault Rectification', 'Filter Replacement', 'Coil Cleaning', 'Overhaul', 'Performance Test'];
export const TEAMS = ['HVAC Maintenance Team', 'Mechanical Team', 'Electrical Team', 'Utilities Team'];
export const VENDORS = ['Summit Service Partners (AMC)', 'Apex Industrial Supplies', 'Orion Electricals', 'None'];
export const RECURRENCES = ['No Recurrence', 'Daily', 'Weekly', 'Monthly', 'Quarterly'];
export const RECUR_UNITS = ['Day(s)', 'Week(s)', 'Month(s)'];
export const RISK_LEVELS = ['Low', 'Medium', 'High', 'Critical'];
export const SAFETY_ITEMS = ['Lockout / Tagout (LOTO)', 'Permit to Work (PTW)', 'PPE (Helmet, Gloves, Eye Protection)', 'Working at Height', 'Hot Work Permit', 'Confined Space Permit'];
export const APPROVERS = ['Maintenance Manager', 'HSE Officer', 'Operations Manager'];
export const FINAL_STATUSES = ['Completed', 'Partially Completed', 'Not Completed'];
export const APPROVAL_STATES = ['Approved', 'Pending', 'Rejected'];

const sampleOf = (key: string, n = 0) => SAMPLE_ASSETS.filter((x) => x.typeKey === key && x.status === 'Active')[n];
const fmtDay = (iso: string) => (iso ? new Date(iso + 'T00:00:00').toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : '-');
function info(key: string, icon: AssetInfo['icon'], n = 0): AssetInfo[] {
  const x = sampleOf(key, n);
  if (!x) return [];
  return [{
    id: x.tag, code: x.tag, name: `${x.name} (${x.tag})`, type: `${x.category} - ${x.type}`, model: x.model, serial: x.serial, manufacturer: x.manufacturer,
    warranty: x.warrantyEnd >= sampleDay(0) ? `Active (till ${fmtDay(x.warrantyEnd)})` : `Expired (${fmtDay(x.warrantyEnd)})`,
    condition: x.condition, health: x.health, location: `${x.siteName} › ${x.building} › ${x.zone}`, runtime: `${(8000 + x.id * 413).toLocaleString('en-US')} hrs`,
    lastMaintenance: fmtDay(x.lastService), lastMaintenanceNote: 'PM', nextPm: fmtDay(x.nextService), icon,
  }];
}

/** Assets offered by the work-order form: real entries of the shared sample register (api mode: none). */
export const ASSETS: AssetInfo[] = mockOnly(() => [...info('ahu', 'ahu'), ...info('chl', 'chiller'), ...info('gen', 'generator'), ...info('fpm', 'pump')], []);

export const TECHNICIANS: Technician[] = [
  { name: 'Rohan Desai', empId: 'EMP-0110', role: 'HVAC Lead Technician', available: true },
  { name: 'Isha Verma', empId: 'EMP-0124', role: 'HVAC Technician', available: true },
  { name: 'Kabir Shah', empId: 'EMP-0142', role: 'HVAC Technician', available: true },
  { name: 'Harsh Vyas', empId: 'EMP-0178', role: 'HVAC Technician', available: true },
  { name: 'Aarav Mehta', empId: 'EMP-0201', role: 'Mechanical Technician', available: true },
  { name: 'Sanjay Patil', empId: 'EMP-0215', role: 'Mechanical Technician', available: false }
];

/** Parts that can be added to the Spare Parts / Tools mini table */
export const PART_CATALOG: PartRow[] = [
  { code: 'SP-FLT-001', description: 'AHU Air Filter (MERV 13)', qty: 1, unitCost: 180 },
  { code: 'SP-BLT-002', description: 'Fan Drive Belt (A-78)', qty: 1, unitCost: 95 },
  { code: 'SP-BRG-6207', description: 'Bearing 6207 (C3)', qty: 1, unitCost: 185 },
  { code: 'SP-CLN-010', description: 'Coil Cleaner (5 L)', qty: 1, unitCost: 120 },
  { code: 'SP-REF-134', description: 'Refrigerant R-134a (13.6 kg)', qty: 1, unitCost: 640 }
];

export const SEED_TASKS: TaskRow[] = [
  { id: 1, task: 'Safety check & LOTO', type: 'Checklist', hours: 0.5, done: true },
  { id: 2, task: 'Inspect air filters & replace (if required)', type: 'Task', hours: 2, done: false },
  { id: 3, task: 'Clean cooling coil and drain line', type: 'Task', hours: 2, done: false },
  { id: 4, task: 'Check fan, belt tension & vibration', type: 'Task', hours: 1, done: false },
  { id: 5, task: 'Test run & verify performance', type: 'Checklist', hours: 0.5, done: false }
];

export const SEED_PARTS: PartRow[] = [
  { code: 'SP-FLT-001', description: 'AHU Air Filter (MERV 13)', qty: 4, unitCost: 180 },
  { code: 'SP-BLT-002', description: 'Fan Drive Belt (A-78)', qty: 1, unitCost: 95 }
];

// Design 1 shows 29 Nov; the planned day is moved to Tue 01 Dec so the draft lands in the design's calendar week.
export const SEED_DRAFT: DraftWo = {
  no: 'WO-0039',
  title: 'Air Handling Unit – Cooling Issue',
  type: 'Corrective (Breakdown)',
  priority: 'High',
  category: 'Mechanical',
  status: 'Scheduled',
  source: 'Issue Report',
  location: ASSETS[0] ? ASSETS[0].location : '',
  dueBy: sampleIso(1, '18:00'),
  description: 'The air handling unit is not cooling and showing high filter pressure. Requires inspection, filter cleaning and performance check.',
  assetId: ASSETS[0] ? ASSETS[0].id : '',
  plannedStart: sampleIso(0, '09:00'),
  plannedEnd: sampleIso(0, '17:00'),
  team: 'HVAC Maintenance Team',
  technician: 'Rohan Desai',
  additional: ['Isha Verma'],
  vendor: 'Summit Service Partners (AMC)',
  workType: 'Corrective Maintenance',
  service: 'Inspection & Fault Rectification',
  recurrence: 'No Recurrence',
  recurEvery: 1,
  recurUnit: 'Week(s)',
  recurEnd: '2027-03-31',
  safety: ['Lockout / Tagout (LOTO)', 'Permit to Work (PTW)', 'PPE (Helmet, Gloves, Eye Protection)'],
  risk: 'Medium',
  approvals: ['Maintenance Manager', 'HSE Officer'],
  laborRate: 250,
  toolsCost: 350,
  vendorFee: 1205,
  createdAt: `${sampleStamp(0, '10:15')} by Isha Verma`,
  scheduledAt: sampleStamp(-4, '10:20')
};

/** Blank draft used after a work order is created (number is set by the page) */
export const BLANK_DRAFT: Omit<DraftWo, 'no' | 'createdAt'> = {
  title: '', type: 'Corrective (Breakdown)', priority: 'Medium', category: 'Mechanical', status: 'Draft', source: 'Issue Report',
  location: '', dueBy: '', description: '', assetId: '', plannedStart: '', plannedEnd: '', team: '', technician: '', additional: [],
  vendor: 'None', workType: 'Corrective Maintenance', service: '', recurrence: 'No Recurrence', recurEvery: 1, recurUnit: 'Week(s)',
  recurEnd: '', safety: [], risk: 'Low', approvals: [], laborRate: 250, toolsCost: 0, vendorFee: 0, scheduledAt: ''
};

export const SEED_CLOSURE: Closure = {
  notes: 'Work completed. Filters replaced, coil cleaned, belt tension adjusted. Test run ok. Unit operating normally.',
  actualStart: sampleIso(-2, '09:10'),
  actualEnd: sampleIso(-2, '16:35'),
  finalStatus: 'Completed',
  attachment: 'Service_Report.pdf',
  approval: 'Approved'
};

export const CAL_EVENTS: CalEvent[] = [
  { no: 'PM-000983', title: 'AHU Service', start: sampleIso(1, '10:00'), end: sampleIso(1, '13:00'), tone: 'blue' },
  { no: 'WO-014521', title: 'Pump Overhaul', start: sampleIso(3, '14:00'), end: sampleIso(3, '17:00'), tone: 'green' },
  { no: 'PM-000977', title: 'Generator Load Test', start: sampleIso(-5, '08:00'), end: sampleIso(-5, '11:00'), tone: 'blue' },
  { no: 'WO-014498', title: 'Cooling Tower Fan', start: sampleIso(7, '13:00'), end: sampleIso(7, '16:00'), tone: 'green' },
  { no: 'PM-000990', title: 'Chiller Quarterly PM', start: sampleIso(9, '09:00'), end: sampleIso(9, '15:00'), tone: 'blue' }
];

export const CAL_HOURS = [8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18];
