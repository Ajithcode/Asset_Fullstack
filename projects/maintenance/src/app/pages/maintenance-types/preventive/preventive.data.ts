import { sampleStamp, sampleDay, mockOnly } from 'shared-ui';
import { TypeForm } from './type-form';

export interface Frequency {
  label: string;
  months: number;
}

export interface MeterParameter {
  name: string;
  unit: string;
}

export interface PmAsset {
  id: string;
  name: string;
  location: string;
  meterSource: string;
  reading: number;
}

export interface TaskTemplate {
  name: string;
  tasks: string[];
}

export interface SpareLine {
  part: string;
  code: string;
  qty: number;
  unitCost: number;
}

export interface NotificationRule {
  event: string;
  recipients: string;
  channel: string;
  enabled: boolean;
}

export interface HistoryEntry {
  date: string;
  title: string;
  detail: string;
  by: string;
}

export const PM_FORM: TypeForm = {
  type: 'Preventive (Time/Meter)',
  code: 'MT-PM',
  name: 'Chiller – Quarterly PM',
  description: 'Periodic preventive maintenance for chiller including inspection, cleaning, filter replacement and performance check.',
  category: 'HVAC',
  priority: 'Medium',
  active: true
};

/** Today for the demo; occurrences on or before it count as completed */
export const TODAY = sampleDay(0);
/** First occurrence of the time-based series; later ones step by the frequency */
export const SERIES_START = '2025-12-27';

export const FREQUENCIES: Frequency[] = [
  { label: 'Monthly (Every Month)', months: 1 },
  { label: 'Bi-Monthly (Every 2 Months)', months: 2 },
  { label: 'Quarterly (Every 3 Months)', months: 3 },
  { label: 'Half-Yearly (Every 6 Months)', months: 6 },
  { label: 'Yearly (Every 12 Months)', months: 12 }
];

export const METER_PARAMETERS: MeterParameter[] = [
  { name: 'Operating Hours', unit: 'Hours' },
  { name: 'Start / Stop Cycles', unit: 'Cycles' },
  { name: 'Energy Consumed', unit: 'kWh' }
];

export const PM_TRIGGER = { timeBased: true, frequencyMonths: 3, meterBased: true, meterParameter: 'Operating Hours', interval: 1000 };

export const APPLICABLE_ASSETS: PmAsset[] = mockOnly(() => [
  { id: 'AST-0004', name: 'HVAC Chiller 120 TR', location: 'Riverside Plant › Zone A', meterSource: 'BMS (Runtime)', reading: 4560 },
  { id: 'AST-0005', name: 'HVAC Chiller 120 TR', location: 'Riverside Plant › Zone B', meterSource: 'BMS (Runtime)', reading: 4492 },
  { id: 'AST-0002', name: 'Diesel Generator 500 kVA', location: 'Riverside Plant › Zone B', meterSource: 'BMS (Runtime)', reading: 4605 }
], [] as never[]);

/** Assets that can be added through Add Assets / Bulk Add */
export const ASSET_POOL: PmAsset[] = mockOnly(() => [
  ...APPLICABLE_ASSETS,
  { id: 'AST-0003', name: 'Diesel Generator 250 kVA', location: 'Riverside Plant › Zone C', meterSource: 'BMS (Runtime)', reading: 3980 },
  { id: 'AST-0001', name: 'Diesel Generator 250 kVA', location: 'Riverside Plant › Zone A', meterSource: 'BMS (Runtime)', reading: 2215 },
  { id: 'AST-0006', name: 'Air Handling Unit', location: 'Riverside Plant › Zone C', meterSource: 'BMS (Runtime)', reading: 6120 },
  { id: 'AST-0007', name: 'Air Handling Unit', location: 'Riverside Plant › Zone D', meterSource: 'BMS (Runtime)', reading: 5874 },
  { id: 'CT-00031', name: 'Cooling Tower – CT1', location: 'Roof', meterSource: 'Manual Reading', reading: 3302 },
  { id: 'AST-0025', name: 'Fire Pump', location: 'Riverside Plant › Zone B', meterSource: 'IoT Sensor', reading: 7410 }
], [] as never[]);

export const TASK_TEMPLATES: TaskTemplate[] = [
  {
    name: 'Chiller – PM Checklist (Standard)',
    tasks: ['Check refrigerant pressure and level', 'Inspect and clean condenser coils', 'Replace air / oil filters', 'Check compressor oil level', 'Verify electrical connections and tighten terminals', 'Record approach temperatures and performance']
  },
  {
    name: 'Chiller – Annual Overhaul',
    tasks: ['Eddy current test of tubes', 'Compressor vibration analysis', 'Replace refrigerant drier', 'Calibrate sensors and controls', 'Full performance test at design load']
  },
  {
    name: 'AHU – PM Checklist (Standard)',
    tasks: ['Replace pre and bag filters', 'Check belt tension and alignment', 'Clean coil and drain pan', 'Lubricate fan bearings']
  }
];

/** INR per labour hour used for the labour cost */
export const LABOR_RATE = 2800;
export const EST_LABOR_HOURS = 4;

export const SPARES: SpareLine[] = mockOnly(() => [
  { part: 'Air / Oil Filter Set', code: 'SP-FLT-220', qty: 2, unitCost: 6050 },
  { part: 'Compressor Oil (5 L)', code: 'SP-OIL-105', qty: 1, unitCost: 8800 },
  { part: 'Gasket & O-Ring Kit', code: 'SP-GSK-031', qty: 1, unitCost: 6600 }
], [] as never[]);

export const TEAMS = ['HVAC Team A', 'HVAC Team B', 'Mechanical Team', 'Vendor – Summit Service Partners'];
export const TECHNICIANS = ['Rohan Desai', 'Kabir Shah', 'Rohan Desai', 'Meera Iyer'];
export const SUPERVISORS = ['Isha Verma', 'Aarav Mehta', 'Sanjay Patil'];

export const PM_ASSIGNMENT = { team: 'HVAC Team A', technician: 'Rohan Desai', supervisor: 'Isha Verma', leadDays: 7, autoAssign: true };

export const NOTIFICATIONS: NotificationRule[] = mockOnly(() => [
  { event: 'Work order generated', recipients: 'Assigned technician, Supervisor', channel: 'Email + In-app', enabled: true },
  { event: 'Due in 7 days', recipients: 'Assigned team', channel: 'In-app', enabled: true },
  { event: 'Meter threshold reached', recipients: 'Supervisor', channel: 'Email', enabled: true },
  { event: 'Work order overdue', recipients: 'Supervisor, Facility Manager', channel: 'Email + SMS', enabled: false }
], [] as never[]);

export const PM_HISTORY: HistoryEntry[] = mockOnly(() => [
  { date: sampleStamp(-65), title: 'Q3 PM completed', detail: 'WO-0008 closed for AST-0004, AST-0005, AST-0002', by: 'Rohan Desai' },
  { date: sampleStamp(-111), title: 'Meter interval changed', detail: 'Interval updated from 1,200 to 1,000 Hours', by: 'Isha Verma' },
  { date: sampleStamp(-157), title: 'Q2 PM completed', detail: 'WO-0013 closed with 2 findings', by: 'Kabir Shah' },
  { date: sampleStamp(-249), title: 'Q1 PM completed', detail: 'WO-0002 closed', by: 'Rohan Desai' },
  { date: sampleStamp(-320), title: 'Maintenance type created', detail: 'Chiller – Quarterly PM (MT-PM) created from template', by: 'Isha Verma' }
], [] as never[]);
