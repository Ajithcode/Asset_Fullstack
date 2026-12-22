import { sampleStamp, SAMPLE_WORK_ORDERS, mockOnly } from 'shared-ui';
/** Seed data for the Failure Codes / RCA screen (figures from the design). */

export type Severity = 'High' | 'Medium' | 'Low';
export type CodeStatus = 'Active' | 'Inactive';
export type RcaStatus = 'Pending' | 'In Progress' | 'Completed';
export type CauseCategory = 'Man' | 'Machine' | 'Method' | 'Material' | 'Environment';
export type ActionType = 'Corrective' | 'Preventive';
export type ActionStatus = 'In Progress' | 'Completed';

export interface FailureCode {
  code: string;
  description: string;
  category: string;
  severity: Severity;
  status: CodeStatus;
  /** Failures recorded against this code in the period (drives the Pareto) */
  count: number;
}

export interface RcaRecord {
  workOrder: string;
  asset: string;
  /** Asset type, picks the thumb icon */
  assetKind: 'pump' | 'motor' | 'sensor' | 'power';
  failureDate: string;
  status: RcaStatus;
  method: string;
  rootCause: string;
  /** Number of RCA workflow steps completed (0..5) */
  stepsDone: number;
  causes: Record<CauseCategory, string[]>;
}

export interface CapaAction {
  id: string;
  code: string;
  type: ActionType;
  description: string;
  owner: string;
  targetDate: string;
  status: ActionStatus;
}

export const CATEGORIES = ['Mechanical', 'Electrical', 'Instrumentation', 'Civil', 'HVAC'];
export const SEVERITIES: Severity[] = ['High', 'Medium', 'Low'];
export const RCA_METHODS = ['5 Whys', 'Fishbone (Ishikawa)', 'Fault Tree Analysis', 'FMEA'];
export const RCA_STATUSES: RcaStatus[] = ['Pending', 'In Progress', 'Completed'];
export const CAUSE_CATEGORIES: CauseCategory[] = ['Man', 'Machine', 'Method', 'Material', 'Environment'];
export const WORKFLOW_STEPS = ['Record Failure', 'Analyze (RCA)', 'Define Corrective Action', 'Define Preventive Action', 'Close & Verify'];
export const OWNERS = ['Maintenance Team', 'Reliability Eng.', 'Electrical Team', 'Instrumentation Team', 'Facility Manager'];

/** Failures not mapped to one of the listed codes */
const FAILED = mockOnly(() => SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Corrective').length, 0);
const SHARES = [0.3, 0.22, 0.16, 0.12, 0.09];
const COUNTS = SHARES.map((sh) => Math.round(FAILED * sh));
export const OTHER_FAILURES = Math.max(0, FAILED - COUNTS.reduce((a, b) => a + b, 0));

export const HEADLINE = {
  rcaCompleted: mockOnly(() => SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Corrective' && w.status === 'Completed').length, 0),
  totalDelta: '-14.5%',
  avgTimeToRca: '6.4 h',
  avgTimeDelta: '-21.5%',
  repeatFailures: mockOnly(() => Math.max(1, Math.round(FAILED * 0.15)), 0),
  repeatDelta: '-40.0%',
  expectedImpact: 'Expected impact: ~40% reduction in repeat failures.'
};

export const FAILURE_CODES: FailureCode[] = mockOnly(() => [
  { code: 'FC-101', description: 'Bearing Failure', category: 'Mechanical', severity: 'High', status: 'Active', count: COUNTS[0] },
  { code: 'FC-102', description: 'Motor Overheating', category: 'Electrical', severity: 'High', status: 'Active', count: COUNTS[1] },
  { code: 'FC-103', description: 'Sensor Malfunction', category: 'Instrumentation', severity: 'Medium', status: 'Active', count: COUNTS[2] },
  { code: 'FC-104', description: 'Seal Leakage', category: 'Mechanical', severity: 'Medium', status: 'Active', count: COUNTS[3] },
  { code: 'FC-105', description: 'Power Supply Failure', category: 'Electrical', severity: 'High', status: 'Active', count: COUNTS[4] }
], [] as FailureCode[]);

export const RCA: Record<string, RcaRecord> = mockOnly(() => ({
  'FC-101': {
    workOrder: 'WO-0003', asset: 'AST-0025 – Fire Pump', assetKind: 'pump', failureDate: sampleStamp(-11, '10:24'),
    status: 'Completed', method: '5 Whys', rootCause: 'Inadequate lubrication due to missed PM', stepsDone: 5,
    causes: {
      Man: ['Inadequate lubrication', 'Improper handling'],
      Machine: ['Bearing wear & tear', 'Misalignment / vibration'],
      Method: ['Missed preventive maintenance', 'Inadequate inspection'],
      Material: ['Incorrect lubricant grade', 'Contaminated lubricant'],
      Environment: ['High ambient temperature', 'Dust / contamination']
    }
  },
  'FC-102': {
    workOrder: 'WO-0006', asset: 'AST-0006 – Air Handling Unit', assetKind: 'motor', failureDate: sampleStamp(-8, '14:05'),
    status: 'Completed', method: 'Fishbone (Ishikawa)', rootCause: 'Blocked cooling fins and overload on fan belt', stepsDone: 4,
    causes: {
      Man: ['Belt over-tensioned at last service'],
      Machine: ['Blocked cooling fins', 'Worn motor bearings'],
      Method: ['No thermal scan in PM checklist'],
      Material: ['Undersized drive belt'],
      Environment: ['Plant room above 45 °C', 'Poor ventilation']
    }
  },
  'FC-103': {
    workOrder: 'WO-0009', asset: 'AST-0004 – HVAC Chiller 120 TR', assetKind: 'sensor', failureDate: sampleStamp(-5, '08:40'),
    status: 'In Progress', method: '5 Whys', rootCause: 'Moisture ingress at sensor connector', stepsDone: 2,
    causes: {
      Man: ['Connector not sealed after calibration'],
      Machine: ['Sensor drift beyond tolerance'],
      Method: ['Calibration interval too long'],
      Material: ['Non-IP rated connector'],
      Environment: ['Condensation on chilled water line']
    }
  },
  'FC-104': {
    workOrder: 'WO-0014', asset: 'AST-0026 – Fire Pump', assetKind: 'pump', failureDate: sampleStamp(-3, '17:12'),
    status: 'In Progress', method: 'FMEA', rootCause: 'Mechanical seal face wear from dry running', stepsDone: 3,
    causes: {
      Man: ['Pump started without priming'],
      Machine: ['Seal face wear', 'Shaft run-out'],
      Method: ['No dry-run protection check'],
      Material: ['Seal elastomer not glycol rated'],
      Environment: ['Abrasive particles in water']
    }
  },
  'FC-105': {
    workOrder: 'WO-0019', asset: 'AST-0011 – UPS', assetKind: 'power', failureDate: sampleStamp(0, '11:30'),
    status: 'Pending', method: '5 Whys', rootCause: 'Under investigation', stepsDone: 1,
    causes: {
      Man: ['Loose termination after shutdown works'],
      Machine: ['Ageing MCCB'],
      Method: ['No IR scan in quarterly PM'],
      Material: ['Undersized neutral conductor'],
      Environment: ['Dust build-up in panel']
    }
  }
}), {} as Record<string, RcaRecord>);

export const ACTIONS: CapaAction[] = mockOnly(() => [
  { id: 'ACT-001', code: 'FC-101', type: 'Corrective', description: 'Replace bearing and realign pump', owner: 'Maintenance Team', targetDate: sampleStamp(-10), status: 'Completed' },
  { id: 'ACT-002', code: 'FC-101', type: 'Preventive', description: 'Revise PM schedule (lubrication – every 1,000 hrs)', owner: 'Reliability Eng.', targetDate: sampleStamp(4), status: 'In Progress' },
  { id: 'ACT-003', code: 'FC-102', type: 'Corrective', description: 'Clean cooling fins and replace drive belt', owner: 'Electrical Team', targetDate: sampleStamp(-7), status: 'Completed' },
  { id: 'ACT-004', code: 'FC-102', type: 'Preventive', description: 'Add thermal scan to quarterly PM checklist', owner: 'Reliability Eng.', targetDate: sampleStamp(8), status: 'In Progress' },
  { id: 'ACT-005', code: 'FC-103', type: 'Corrective', description: 'Replace sensor with IP67 connector', owner: 'Instrumentation Team', targetDate: sampleStamp(6), status: 'In Progress' },
  { id: 'ACT-006', code: 'FC-104', type: 'Corrective', description: 'Replace mechanical seal and prime pump', owner: 'Maintenance Team', targetDate: sampleStamp(-1), status: 'Completed' },
  { id: 'ACT-007', code: 'FC-104', type: 'Preventive', description: 'Install dry-run protection relay', owner: 'Electrical Team', targetDate: sampleStamp(13), status: 'In Progress' },
  { id: 'ACT-008', code: 'FC-105', type: 'Corrective', description: 'Re-torque terminations and replace MCCB', owner: 'Electrical Team', targetDate: sampleStamp(7), status: 'In Progress' }
], [] as CapaAction[]);
