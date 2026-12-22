import { sampleIso, sampleDate, sampleShort, mockOnly } from 'shared-ui';
import { CircleCheck, ClipboardCheck, LucideIconData, Settings, Snowflake, Wrench } from 'lucide-angular';
import { ApprovalStep, AssetInfo, Attachment, HistoryEntry } from './mt-common';

export type Priority = 'Low' | 'Medium' | 'High' | 'Critical';

export interface CorrectiveForm {
  type: string;
  code: string;
  name: string;
  description: string;
  category: string;
  priority: Priority;
  active: boolean;
  issueSource: string;
  reportedBy: string;
  /** datetime-local value */
  reportedAt: string;
  issueDescription: string;
}

export interface WorkTask {
  id: string;
  task: string;
  assignee: string;
  hours: number;
  done: boolean;
}

export interface Resource {
  id: string;
  type: 'Technician' | 'Spare Part' | 'Tool';
  name: string;
  qty: number;
  unitCost: number;
  status: 'Assigned' | 'Available' | 'Requested' | 'Picking';
}

export const MAINTENANCE_TYPES = ['Corrective', 'Preventive', 'Predictive', 'Condition Based', 'Breakdown', 'Emergency'];
export const CATEGORIES = ['HVAC', 'Electrical', 'Mechanical', 'Plumbing', 'Fire Safety'];
export const PRIORITIES: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
export const ISSUE_SOURCES = ['Work Order / Request', 'Inspection Finding', 'BMS / IoT Alarm', 'Operator Report', 'Customer Complaint'];
export const RESOURCE_TYPES: Resource['type'][] = ['Technician', 'Spare Part', 'Tool'];
export const RESOURCE_STATUSES: Resource['status'][] = ['Assigned', 'Available', 'Requested', 'Picking'];
export const TECHNICIANS = ['Rohan Desai', 'Kabir Shah', 'Aarav Mehta', 'Kabir S.'];

/** SLA target hours per priority */
export const SLA_HOURS: Record<Priority, number> = { Low: 48, Medium: 8, High: 4, Critical: 2 };

/** Labour rate used for the cost tab (INR / hour) */
export const LABOR_RATE = 3500;

/** Fixed "now" of the design, so the remaining time reads 5 h 42 min for Medium (10:24 + 8 h − 12:42) */
export const NOW = sampleDate(0, 12, 42);

export const FORM_SEED: CorrectiveForm = {
  type: 'Corrective',
  code: 'MT-CM',
  name: 'Chiller – Corrective Repair',
  description: 'Repair and restore the chiller after a reported fault (e.g., low cooling performance, abnormal noise, or component failure).',
  category: 'HVAC',
  priority: 'Medium',
  active: true,
  issueSource: 'Work Order / Request',
  reportedBy: 'Rohan Desai',
  reportedAt: sampleIso(0, '10:24'),
  issueDescription: 'Chiller not reaching set temperature, cooling capacity reduced.'
};

export const ASSET: AssetInfo = {
  code: 'AST-0004',
  name: 'HVAC Chiller 120 TR',
  location: 'Riverside Plant › Zone A',
  type: 'Chiller',
  criticality: 'High',
  icon: Snowflake
};

export const STAGES: { label: string; icon: LucideIconData }[] = [
  { label: 'Request Created', icon: CircleCheck },
  { label: 'Diagnose & Plan', icon: Wrench },
  { label: 'Repair / Execute', icon: Settings },
  { label: 'Test & Verify', icon: ClipboardCheck },
  { label: 'Close / Approve', icon: CircleCheck }
];
/** Stage shown as active in the design (Diagnose & Plan) */
export const STAGE_SEED = 1;

export const TIMELINE_LABELS = ['Reported', 'Assigned', 'In Progress', 'Testing', 'Closure'];
export const TIMELINE_TIMES = [sampleShort(0, '10:24'), sampleShort(0, '11:05'), sampleShort(0, '11:30'), '', ''];
/** Which timeline step is current for each stage; the last stage completes every step */
export const STAGE_TO_STEP = [1, 2, 2, 3, 5];

export const TASKS: WorkTask[] = mockOnly(() => [
  { id: 'T1', task: 'Check refrigerant charge and pressures', assignee: 'Rohan Desai', hours: 1.5, done: true },
  { id: 'T2', task: 'Inspect condenser coils and fans', assignee: 'Kabir Shah', hours: 1, done: true },
  { id: 'T3', task: 'Replace faulty expansion valve', assignee: 'Rohan Desai', hours: 2.5, done: false },
  { id: 'T4', task: 'Run performance test and record readings', assignee: 'Aarav Mehta', hours: 1, done: false }
], [] as never[]);

export const RESOURCES: Resource[] = mockOnly(() => [
  { id: 'R1', type: 'Technician', name: 'HVAC Technician', qty: 1, unitCost: 0, status: 'Assigned' },
  { id: 'R2', type: 'Spare Part', name: 'Expansion Valve', qty: 1, unitCost: 31900, status: 'Available' },
  { id: 'R3', type: 'Spare Part', name: 'Refrigerant R-134a (kg)', qty: 4, unitCost: 2100, status: 'Picking' },
  { id: 'R4', type: 'Tool', name: 'Manifold Gauge Set', qty: 1, unitCost: 0, status: 'Available' }
], [] as never[]);

export const ATTACHMENTS: Attachment[] = mockOnly(() => [
  { name: 'chiller-alarm-log.pdf', size: '214 KB', by: 'Rohan Desai', at: sampleShort(0, '10:30') },
  { name: 'condenser-photo.jpg', size: '1,380 KB', by: 'Kabir Shah', at: sampleShort(0, '11:20') }
], [] as never[]);

export const APPROVALS: ApprovalStep[] = mockOnly(() => [
  { role: 'Maintenance Supervisor', name: 'Aditya Nair', state: 'Approved', at: sampleShort(0, '11:02'), comment: 'Proceed with diagnosis.' },
  { role: 'Maintenance Manager', name: 'Isha Verma', state: 'Pending', at: '', comment: '' },
  { role: 'Facility Manager', name: 'Isha Verma', state: 'Waiting', at: '', comment: '' }
], [] as never[]);

export const HISTORY: HistoryEntry[] = mockOnly(() => [
  { at: sampleShort(0, '11:30'), by: 'Rohan Desai', text: 'Diagnosis started on site' },
  { at: sampleShort(0, '11:05'), by: 'Aditya Nair', text: 'Assigned to HVAC Maintenance – Rohan Desai' },
  { at: sampleShort(0, '10:24'), by: 'Rohan Desai', text: 'Issue reported: chiller not reaching set temperature' }
], [] as never[]);
