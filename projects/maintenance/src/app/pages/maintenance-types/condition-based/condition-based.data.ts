import { sampleStamp, sampleShort, mockOnly } from 'shared-ui';
import { TypeForm } from '../preventive/type-form';

export type ParamKey = 'inletTemp' | 'outletTemp' | 'diffPressure' | 'vibration' | 'motorCurrent' | 'dischargePressure';

export interface ConditionParam {
  key: ParamKey;
  /** Name in the monitored list */
  label: string;
  /** Name in the rules table */
  ruleLabel: string;
  /** Unit of the live reading */
  unit: string;
  /** Unit used in rule conditions (motor current is a share of rated current) */
  ruleUnit: string;
  decimals: number;
  /** Range the Refresh button keeps the simulated reading in */
  range: [number, number];
  /** Rated value when rules use "% of rated" */
  rated?: number;
}

export interface ConditionRule {
  id: number;
  param: ParamKey;
  op: '>' | '<';
  value: number;
  /** Minutes the condition must hold; 0 = immediately */
  duration: number;
  severity: string;
  action: string;
}

export interface WoRule {
  name: string;
  severity: string;
  priority: string;
  team: string;
  escalate: boolean;
}

export interface LinkedAsset {
  id: string;
  name: string;
  location: string;
  type: string;
  criticality: string;
  status: string;
}

export interface HistoryEntry {
  date: string;
  title: string;
  detail: string;
  by: string;
}

export const CB_FORM: TypeForm = {
  type: 'Condition-Based',
  code: 'MT-CB',
  name: 'Chiller – Condition-Based',
  description: 'Initiate maintenance when asset operating condition crosses defined thresholds (e.g., temperature, vibration, pressure, current, etc.).',
  category: 'HVAC',
  priority: 'Medium',
  active: true
};

export const CB_ASSET = { id: 'AST-0004', name: 'HVAC Chiller 120 TR', location: 'Riverside Plant › Zone A', type: 'Chiller', criticality: 'High' };

export const PARAMS: ConditionParam[] = mockOnly(() => [
  { key: 'inletTemp', label: 'Inlet Water Temperature (°C)', ruleLabel: 'Inlet Water Temperature', unit: '°C', ruleUnit: '°C', decimals: 1, range: [10, 16] },
  { key: 'outletTemp', label: 'Outlet Water Temperature (°C)', ruleLabel: 'Outlet Water Temperature', unit: '°C', ruleUnit: '°C', decimals: 1, range: [6, 13.5] },
  { key: 'diffPressure', label: 'Differential Pressure (bar)', ruleLabel: 'Differential Pressure', unit: 'bar', ruleUnit: 'bar', decimals: 1, range: [0.6, 6.5] },
  { key: 'vibration', label: 'Vibration (mm/s)', ruleLabel: 'Vibration (RMS)', unit: 'mm/s', ruleUnit: 'mm/s', decimals: 1, range: [2, 8.5] },
  { key: 'motorCurrent', label: 'Motor Current (A)', ruleLabel: 'Motor Current', unit: 'A', ruleUnit: '% of rated', decimals: 0, range: [80, 118], rated: 100 },
  { key: 'dischargePressure', label: 'Compressor Discharge Pressure (bar)', ruleLabel: 'Compressor Discharge Pressure', unit: 'bar', ruleUnit: 'bar', decimals: 1, range: [9, 15] }
], [] as never[]);

export const LIVE_VALUES: Record<ParamKey, number> = {
  inletTemp: 12.4,
  outletTemp: 7.1,
  diffPressure: 5.2,
  vibration: 3.6,
  motorCurrent: 98,
  dischargePressure: 11.8
};

/** The four Real-Time Condition tiles */
export const TILES: { key: ParamKey; caption: string }[] = [
  { key: 'outletTemp', caption: 'Outlet Temp' },
  { key: 'diffPressure', caption: 'Diff. Pressure' },
  { key: 'vibration', caption: 'Vibration' },
  { key: 'motorCurrent', caption: 'Motor Current' }
];

export const RULES: ConditionRule[] = mockOnly(() => [
  { id: 1, param: 'outletTemp', op: '>', value: 12, duration: 15, severity: 'High', action: 'Auto Create Work Order' },
  { id: 2, param: 'vibration', op: '>', value: 7, duration: 0, severity: 'Medium', action: 'Create Work Order & Notify' },
  { id: 3, param: 'motorCurrent', op: '>', value: 110, duration: 10, severity: 'High', action: 'Create Work Order & Escalate' },
  { id: 4, param: 'diffPressure', op: '<', value: 1, duration: 0, severity: 'Medium', action: 'Create Work Order' }
], [] as never[]);

export const SEVERITIES = ['Low', 'Medium', 'High', 'Critical'];
export const RULE_ACTIONS = ['Auto Create Work Order', 'Create Work Order', 'Create Work Order & Notify', 'Create Work Order & Escalate', 'Notify Only'];
export const TEAMS = ['HVAC Team A', 'HVAC Team B', 'Mechanical Team', 'Electrical Team'];
export const WO_PRIORITIES = ['Low', 'Medium', 'High', 'Critical'];

export const TREND_LABELS = [sampleShort(-11), sampleShort(-10), sampleShort(-9), sampleShort(-8), sampleShort(-7), sampleShort(-6), sampleShort(-5), sampleShort(-4)];
export const OUTLET_TREND = [7.6, 8.2, 7.2, 8.1, 7.7, 8.3, 6.7, 8.1];

export const OUTCOMES = mockOnly(() => [
  'Continuous monitoring of asset condition (IoT/BMS).',
  'Automatic work order creation when thresholds are breached.',
  'Priority and escalation based on severity.',
  'Reduces unplanned downtime and optimizes maintenance cost.'
], [] as never[]);

export const WO_RULES: WoRule[] = mockOnly(() => [
  { name: 'High severity breach', severity: 'High', priority: 'High', team: 'HVAC Team A', escalate: true },
  { name: 'Medium severity breach', severity: 'Medium', priority: 'Medium', team: 'HVAC Team B', escalate: false }
], [] as never[]);

export const LINKED_ASSETS: LinkedAsset[] = mockOnly(() => [
  { id: 'AST-0004', name: 'HVAC Chiller 120 TR', location: 'Riverside Plant › Zone A', type: 'Chiller', criticality: 'High', status: 'Monitoring' },
  { id: 'AST-0005', name: 'HVAC Chiller 120 TR', location: 'Riverside Plant › Zone B', type: 'Chiller', criticality: 'High', status: 'Monitoring' },
  { id: 'AST-0002', name: 'Diesel Generator 500 kVA', location: 'Riverside Plant › Zone B', type: 'Chiller', criticality: 'Medium', status: 'Paused' }
], [] as never[]);

export const CB_HISTORY: HistoryEntry[] = mockOnly(() => [
  { date: sampleStamp(-5), title: 'Threshold breach cleared', detail: 'Outlet Water Temperature back within limits on AST-0004', by: 'Monitoring' },
  { date: sampleStamp(-12), title: 'Work order auto-created', detail: 'WO-0021 – Vibration (RMS) > 7 mm/s on AST-0005', by: 'Automation' },
  { date: sampleStamp(-27), title: 'Rule updated', detail: 'Motor Current threshold changed from 115% to 110% of rated', by: 'Isha Verma' },
  { date: sampleStamp(-52), title: 'Maintenance type created', detail: 'Chiller – Condition-Based (MT-CB)', by: 'Isha Verma' }
], [] as never[]);
