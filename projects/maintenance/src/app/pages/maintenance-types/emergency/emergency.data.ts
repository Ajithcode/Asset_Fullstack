import { sampleStamp, sampleDate, sampleShort, mockOnly } from 'shared-ui';
import { Snowflake } from 'lucide-angular';
import { AssetInfo, HistoryEntry } from '../corrective/mt-common';

export type Priority = 'Low' | 'Medium' | 'High' | 'Critical';
export type EmStatus = 'Created' | 'Assigned' | 'On Site' | 'Active – In Response' | 'Resolved' | 'Closed';

export interface EmergencyForm {
  type: string;
  woNo: string;
  priority: Priority;
  title: string;
  description: string;
  category: string;
  status: EmStatus;
  emergency: boolean;
  team: string;
  /** Response target in minutes */
  responseTarget: number;
  /** On-site ETA, "HH:MM" */
  eta: string;
  summary: string;
  recommendation: string;
}

export interface PlanItem {
  id: string;
  text: string;
  done: boolean;
}

export interface EscalationRow {
  level: string;
  role: string;
  name: string;
  responseMins: number;
  notified: string;
}

export interface EmResource {
  id: string;
  type: 'Technician' | 'Spare Part' | 'Tool';
  name: string;
  qty: number;
  status: 'Assigned' | 'Available' | 'Picking' | 'Requested';
}

export interface Message {
  at: string;
  from: string;
  to: string;
  channel: 'SMS' | 'Email' | 'Call' | 'App';
  text: string;
}

export const MAINTENANCE_TYPES = ['Emergency', 'Breakdown', 'Corrective', 'Preventive', 'Predictive', 'Condition Based'];
export const CATEGORIES = ['HVAC', 'Electrical', 'Mechanical', 'Plumbing', 'Fire Safety'];
export const PRIORITIES: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
export const STATUSES: EmStatus[] = ['Created', 'Assigned', 'On Site', 'Active – In Response', 'Resolved', 'Closed'];
export const TEAMS = ['HVAC – Emergency Team', 'Electrical – Emergency Team', 'Mechanical – Rapid Response', 'Facility Night Shift'];
export const TECHNICIANS = ['Rohan D.', 'Kabir S.', 'Isha V.', 'Aditya N.', 'Kavya M.'];
export const RESPONSE_TARGETS = [15, 30, 45, 60];
export const CHANNELS: Message['channel'][] = ['App', 'SMS', 'Email', 'Call'];
export const RESOURCE_TYPES: EmResource['type'][] = ['Technician', 'Spare Part', 'Tool'];

export const TIMELINE_LABELS = ['Created', 'Assigned', 'On Site', 'In Progress', 'Resolved', 'Closure'];
export const TIMELINE_TIMES = ['10:02', '10:05', '10:20', '10:35', '', ''];

export const DETECTED_AT = sampleDate(0, 10, 2);
/** Technician arrival on site (actual response = 18 min) */
export const ON_SITE_AT = sampleDate(0, 10, 20);
/** Fixed "now" of the design: resolution time so far 1 h 12 min */
export const NOW = sampleDate(0, 11, 14);

export const TRIGGER = { temperature: '95.8 °C', limit: '≤ 85 °C', detected: sampleStamp(0, '10:02'), source: 'BMS / IoT Sensor' };

export const ASSET: AssetInfo = {
  code: 'AST-0004',
  name: 'HVAC Chiller 120 TR',
  location: 'Riverside Plant › Zone A',
  type: 'Chiller',
  criticality: 'Critical',
  icon: Snowflake
};

export const FORM_SEED: EmergencyForm = {
  type: 'Emergency',
  woNo: 'WO-EM-0041',
  priority: 'Critical',
  title: 'Chiller – Critical Overheating',
  description: 'Chiller temperature exceeded safe limit (≥ 95°C). Immediate intervention required to prevent asset damage and facility shutdown.',
  category: 'HVAC',
  status: 'Active – In Response',
  emergency: true,
  team: 'HVAC – Emergency Team',
  responseTarget: 30,
  eta: '10:28',
  summary: '',
  recommendation: ''
};

export const TECH_SEED = ['Rohan D.', 'Kabir S.'];

export const PLAN: PlanItem[] = mockOnly(() => [
  { id: 'P1', text: 'Acknowledge & mobilize emergency team.', done: true },
  { id: 'P2', text: 'Isolate and make asset safe.', done: true },
  { id: 'P3', text: 'Diagnose root cause (overheating).', done: true },
  { id: 'P4', text: 'Restore operation and verify stability.', done: true },
  { id: 'P5', text: 'Submit incident report and corrective recommendation.', done: false }
], [] as never[]);

export const ESCALATION: EscalationRow[] = mockOnly(() => [
  { level: 'L1', role: 'Facility Supervisor', name: 'Aditya Nair', responseMins: 10, notified: '10:03' },
  { level: 'L2', role: 'Maintenance Manager', name: 'Isha Verma', responseMins: 15, notified: '' },
  { level: 'L3', role: 'Operations Head', name: 'Isha Verma', responseMins: 30, notified: '' }
], [] as never[]);

export const RESOURCES: EmResource[] = mockOnly(() => [
  { id: 'R1', type: 'Technician', name: 'HVAC Technician (x2)', qty: 2, status: 'Assigned' },
  { id: 'R2', type: 'Spare Part', name: 'Condenser Fan Motor', qty: 1, status: 'Available' },
  { id: 'R3', type: 'Spare Part', name: 'Temperature Sensor', qty: 1, status: 'Picking' },
  { id: 'R4', type: 'Tool', name: 'Thermal Imaging Camera', qty: 1, status: 'Assigned' }
], [] as never[]);

export const MESSAGES: Message[] = mockOnly(() => [
  { at: '10:35', from: 'Rohan D.', to: 'Control Room', channel: 'App', text: 'Fan motor failure confirmed. Replacing motor, load shifted to standby chiller.' },
  { at: '10:20', from: 'Rohan D.', to: 'Control Room', channel: 'Call', text: 'Team on site, asset isolated.' },
  { at: '10:05', from: 'Control Room', to: 'HVAC – Emergency Team', channel: 'SMS', text: 'EMERGENCY: AST-0004 at 95.8 °C. Respond immediately to Riverside Plant › Zone A.' },
  { at: '10:03', from: 'System', to: 'Aditya Nair (L1)', channel: 'Email', text: 'Emergency WO-EM-0041 raised for AST-0004.' }
], [] as never[]);

export const HISTORY: HistoryEntry[] = mockOnly(() => [
  { at: sampleShort(0, '10:35'), by: 'Rohan D.', text: 'Repair in progress: condenser fan motor replacement' },
  { at: sampleShort(0, '10:20'), by: 'Rohan D.', text: 'Team arrived on site (response 18 min)' },
  { at: sampleShort(0, '10:05'), by: 'Control Room', text: 'Assigned to HVAC – Emergency Team, team dispatched' },
  { at: sampleShort(0, '10:02'), by: 'BMS / IoT Sensor', text: 'Emergency triggered: temperature 95.8 °C (limit ≤ 85 °C)' }
], [] as never[]);
