import { mockOnly, sampleDMY } from 'shared-ui';
export type PolicyIcon = 'wrench' | 'alert' | 'box' | 'file' | 'users' | 'target' | 'trash';
export type PolicyStatus = 'Active' | 'Inactive';

export interface EscalationLevel {
  role: string;
  /** Upper bound in hours; null for the last, open-ended level */
  upTo: number | null;
}

export interface SlaPolicy {
  id: string;
  name: string;
  icon: PolicyIcon;
  status: PolicyStatus;
  module: string;
  workflow: string;
  targetHrs: number;
  startEvent: string;
  stopEvent: string;
  /** Workflow and calendar codes (api mode) */
  workflowCode?: string;
  calendarCode?: string;
  warnAtPct: number;
  businessHours: string;
  exclude: string;
  autoEscalation: boolean;
  notifyOnBreach: boolean;
  channels: string[];
  recipients: string;
  levels: EscalationLevel[];
}

export type ViolationStatus = 'Escalated' | 'Breached' | 'At Risk' | 'Resolved';

export interface Violation {
  id: string;
  instance: string;
  workflow: string;
  due: string;
  delayHrs: number;
  level: number;
  status: ViolationStatus;
  // Of the server (api mode)
  levelName?: string;
  canEscalate?: boolean;
  canResolve?: boolean;
}

/** Escalation ladder used by the alerts table: L1..L5 short names */
export const LADDER = ['Assignee', 'Team Lead', 'Manager', 'Dept. Head', 'Ops Head'];

/** Design figures; breach / at-risk counts move with the alerts table */
export const SLA_KPI_BASE = { compliance: 97.8, completedWithin: 1220, breach: 28, atRisk: 42, avgResolutionHrs: 6.2, improvement: 3.6 };

export const MODULES = ['Maintenance', 'Incident', 'Assets', 'Inspection', 'Vendor / AMC', 'Calibration', 'Asset Lifecycle', 'Financial', 'Inventory'];
export const CHANNELS = ['Email', 'SMS', 'In-App', 'Microsoft Teams'];
export const START_EVENTS = ['Record created', 'Task assigned', 'Status changed to Open', 'Approval requested'];
export const STOP_EVENTS = ['Record closed', 'Task completed', 'Approval decided', 'Status changed to Resolved'];

const FIVE_LEVELS: EscalationLevel[] = [
  { role: 'Assignee', upTo: 4 },
  { role: 'Team Lead', upTo: 8 },
  { role: 'Manager', upTo: 16 },
  { role: 'Department Head', upTo: 24 },
  { role: 'Operations Head', upTo: null }
];

function policy(id: string, name: string, icon: PolicyIcon, module: string, workflow: string, targetHrs: number, levels: EscalationLevel[]): SlaPolicy {
  return {
    id, name, icon, status: 'Active', module, workflow, targetHrs, startEvent: 'Record created', stopEvent: 'Record closed', warnAtPct: 80,
    businessHours: 'Sun – Thu, 08:00 – 18:00', exclude: 'Weekends, Public Holidays', autoEscalation: true, notifyOnBreach: true,
    channels: ['Email', 'In-App'], recipients: 'Assignee, Line Manager', levels
  };
}

export function seedPolicies(): SlaPolicy[] {
  return [
    policy('SLA-001', 'Maintenance Work Order SLA', 'wrench', 'Maintenance', 'Maintenance Work Order', 24, FIVE_LEVELS),
    policy('SLA-002', 'Incident Resolution SLA', 'alert', 'Incident', 'Incident Management', 8, [
      { role: 'Assignee', upTo: 2 }, { role: 'Team Lead', upTo: 4 }, { role: 'Manager', upTo: 8 }, { role: 'Operations Head', upTo: null }
    ]),
    policy('SLA-003', 'Asset Request SLA', 'box', 'Assets', 'Asset Request', 48, [
      { role: 'Assignee', upTo: 16 }, { role: 'Manager', upTo: 32 }, { role: 'Department Head', upTo: null }
    ]),
    policy('SLA-004', 'Inspection Closure SLA', 'file', 'Inspection', 'Inspection NCR Closure', 72, [
      { role: 'Inspector', upTo: 24 }, { role: 'QA Lead', upTo: 48 }, { role: 'HOD', upTo: null }
    ]),
    policy('SLA-005', 'Vendor Service SLA', 'users', 'Vendor / AMC', 'Vendor Service Request', 12, [
      { role: 'Vendor Coordinator', upTo: 4 }, { role: 'Contracts Manager', upTo: 12 }, { role: 'Procurement Head', upTo: null }
    ]),
    policy('SLA-006', 'Calibration SLA', 'target', 'Calibration', 'Calibration Work', 48, [
      { role: 'Technician', upTo: 24 }, { role: 'QA Lead', upTo: null }
    ]),
    policy('SLA-007', 'Disposal Approval SLA', 'trash', 'Asset Lifecycle', 'Asset Disposal', 96, [
      { role: 'Asset Officer', upTo: 48 }, { role: 'Finance Manager', upTo: 72 }, { role: 'CFO', upTo: null }
    ])
  ];
}

export const SEED_VIOLATIONS: Violation[] = mockOnly<Violation[]>(() => ([
  { instance: 'WI-001756', workflow: 'Maintenance WO', due: `${sampleDMY(0)} 17:00`, delayHrs: 6, level: 3, status: 'Escalated' },
  { instance: 'WI-001752', workflow: 'Calibration Work', due: `${sampleDMY(2)} 10:00`, delayHrs: 4, level: 2, status: 'Escalated' },
  { instance: 'WI-001749', workflow: 'Asset Registration', due: `${sampleDMY(-1)} 15:20`, delayHrs: 2, level: 1, status: 'At Risk' },
  { instance: 'WI-001747', workflow: 'Vendor Onboarding', due: `${sampleDMY(1)} 11:00`, delayHrs: 10, level: 4, status: 'Escalated' },
  { instance: 'WI-001743', workflow: 'Inspection Closure', due: `${sampleDMY(0)} 16:00`, delayHrs: 1, level: 1, status: 'At Risk' }
] as Omit<Violation, 'id'>[]).map((v) => ({ ...v, id: v.instance })), []);

/** Ready-made SLA targets offered by the SLA Library */
export const SLA_LIBRARY = [
  { name: 'Critical Breakdown SLA', module: 'Maintenance', targetHrs: 4, note: 'P1 breakdowns of critical assets' },
  { name: 'Preventive Maintenance SLA', module: 'Maintenance', targetHrs: 72, note: 'PM work orders from schedule' },
  { name: 'Purchase Approval SLA', module: 'Financial', targetHrs: 48, note: 'PR / PO approvals' },
  { name: 'Spare Issue SLA', module: 'Inventory', targetHrs: 8, note: 'Store issue requests' }
];

/** Escalation ladders offered by Escalation Templates */
export const ESCALATION_TEMPLATES: { name: string; levels: EscalationLevel[] }[] = [
  { name: '5-Level Operations Ladder', levels: FIVE_LEVELS },
  { name: '3-Level Standard', levels: [{ role: 'Assignee', upTo: 8 }, { role: 'Manager', upTo: 16 }, { role: 'Department Head', upTo: null }] },
  { name: '2-Level Fast Track', levels: [{ role: 'Assignee', upTo: 2 }, { role: 'Operations Head', upTo: null }] }
];

/** Monthly compliance for the Reports tab */
export const COMPLIANCE_TREND = {
  labels: ['Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'],
  compliance: [92.4, 93.1, 94.0, 93.6, 94.2, 97.8],
  breaches: [61, 55, 48, 52, 44, 28]
};
