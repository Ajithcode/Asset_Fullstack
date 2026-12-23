import { sampleDMY, sampleDay } from 'shared-ui';
import type { FileRef } from '../workflow-api';
export type InstanceStatus = 'In Progress' | 'Pending' | 'Overdue' | 'Completed' | 'Rejected' | 'Cancelled';
export type Priority = 'Critical' | 'High' | 'Medium' | 'Low';
export type RelatedKind = 'wrench' | 'package' | 'laptop' | 'cart' | 'gear' | 'file' | 'zap' | 'box' | 'clipboard' | 'users';

export interface ActivityEntry {
  label: string;
  at: string;
  state: 'done' | 'current' | 'todo';
}

export interface TaskComment {
  by: string;
  at: string;
  text: string;
}

export interface WorkflowInstance {
  id: string;
  /** The number shown (in mock mode the id) */
  no: string;
  workflow: string;
  task: string;
  module: string;
  relatedCode: string;
  relatedName: string;
  relatedKind: RelatedKind;
  assignee: string;
  assigneeRole: string;
  requester: string;
  status: InstanceStatus;
  priority: Priority;
  /** ISO local date time; empty: no due time */
  due: string;
  created: string;
  workOrder: string;
  stages: string[];
  /** Index into `stages` of the step in progress */
  stageIndex: number;
  description: string;
  attachments: FileRef[];
  comments: TaskComment[];
  // Of the server (api mode)
  /** A workflow run, or a task made on this page */
  source?: 'run' | 'task';
  completed?: string;
  steps?: ActivityEntry[];
  /** Waiting for the user */
  mine?: boolean;
  /** Open workflow task of a run */
  taskId?: string | null;
  outcomes?: string[];
  /** What the user may do now; `decide`: an approval, done on the Approvals page */
  can?: { advance: boolean; complete: boolean; reassign: boolean; cancel: boolean; decide: boolean };
}

/** The design's "now": SLA remaining / overdue figures are measured from here */
export const REF_NOW = `${sampleDay(31)}T11:00`;

/** Headline figures from the design (the table shows the latest 10 of 1,248 instances) */
export const INSTANCE_KPI_BASE = { total: 1248, inProgress: 326, completed: 872, overdue: 28, dueToday: 42, slaCompliance: 97.8 };

export const MODULES = ['Maintenance', 'Inventory', 'Asset Lifecycle', 'Financial', 'Inspection', 'Contract', 'Assets', 'Vendor / AMC'];
export const STATUSES: InstanceStatus[] = ['In Progress', 'Pending', 'Overdue', 'Completed'];
export const PRIORITIES: Priority[] = ['High', 'Medium', 'Low'];
export const ASSIGNEES = ['Aarav Mehta S.', 'Isha Verma K.', 'Kabir Shah K.', 'Neha Kulkarni A.', 'Rohan Desai', 'Vikram Joshi M.', 'Linsa N.', 'Kabir Shah R.', 'Bharadwaj R.', 'Siraj I.'];

function stagesFor(task: string): string[] {
  return ['Task Created', 'System Validation', task, 'Final Review', 'Closed'];
}

type Row = [string, string, string, string, string, string, RelatedKind, string, InstanceStatus, Priority, string, string];

/** [id, workflow, task, module, relatedCode, relatedName, kind, assignee, status, priority, due, created] */
const ROWS: Row[] = [
  ['WI-001756', 'Maintenance WO Approval', 'Manager Approval', 'Maintenance', 'AST-0004', 'Chiller – 300 TR', 'wrench', 'Aarav Mehta S.', 'In Progress', 'High', `${sampleDay(31)}T17:00`, `${sampleDay(31)}T10:24`],
  ['WI-001755', 'Spare Parts Release', 'Store Approval', 'Inventory', 'SP-000872', 'Filter Kit', 'package', 'Isha Verma K.', 'In Progress', 'Medium', `${sampleDay(31)}T18:00`, `${sampleDay(31)}T09:15`],
  ['WI-001754', 'Asset Disposal', 'Finance Approval', 'Asset Lifecycle', 'AST-0006', 'AHU Unit – 03', 'laptop', 'Kabir Shah K.', 'Pending', 'Medium', `${sampleDay(32)}T12:00`, `${sampleDay(30)}T17:30`],
  ['WI-001753', 'CAPEX Purchase', 'Budget Approval', 'Financial', 'PR-000446', 'Network Switch', 'cart', 'Neha Kulkarni A.', 'Pending', 'High', `${sampleDay(32)}T17:00`, `${sampleDay(31)}T09:40`],
  ['WI-001752', 'Calibration Work', 'QA Review', 'Inspection', 'CAL-000189', 'Flow Meter', 'gear', 'Rohan Desai', 'In Progress', 'Low', `${sampleDay(33)}T10:00`, `${sampleDay(30)}T14:10`],
  ['WI-001751', 'Contract Renewal', 'Management Approval', 'Contract', 'CN-000233', 'AMC – HVAC', 'file', 'Vikram Joshi M.', 'Overdue', 'High', `${sampleDay(29)}T17:00`, `${sampleDay(28)}T16:05`],
  ['WI-001750', 'Energy Budget', 'Finance Approval', 'Financial', 'EN-2026-047', 'Facility – Block A', 'zap', 'Linsa N.', 'In Progress', 'Medium', `${sampleDay(31)}T16:00`, `${sampleDay(30)}T15:20`],
  ['WI-001749', 'New Asset Registration', 'Verification', 'Assets', 'AST-0011', 'Air Compressor', 'box', 'Kabir Shah R.', 'Completed', 'Low', `${sampleDay(30)}T15:20`, `${sampleDay(30)}T11:50`],
  ['WI-001748', 'Inspection NCR Closure', 'HOD Approval', 'Inspection', 'INS-000566', 'Fire System', 'clipboard', 'Bharadwaj R.', 'Completed', 'Medium', `${sampleDay(30)}T14:05`, `${sampleDay(29)}T17:30`],
  ['WI-001747', 'Vendor Onboarding', 'Compliance Approval', 'Vendor / AMC', 'VEN-000112', 'Service Vendor', 'users', 'Siraj I.', 'In Progress', 'High', `${sampleDay(32)}T11:00`, `${sampleDay(29)}T16:05`]
];

const ROLES: Record<string, string> = {
  'Aarav Mehta S.': 'Manager', 'Isha Verma K.': 'Store Keeper', 'Kabir Shah K.': 'Finance Officer', 'Neha Kulkarni A.': 'Budget Controller', 'Rohan Desai': 'QA Engineer',
  'Vikram Joshi M.': 'Contracts Manager', 'Linsa N.': 'Finance Officer', 'Kabir Shah R.': 'Asset Officer', 'Bharadwaj R.': 'HOD – Operations', 'Siraj I.': 'Compliance Officer'
};

export function roleOf(name: string): string {
  return ROLES[name] ?? 'Assignee';
}

export function seedInstances(): WorkflowInstance[] {
  return ROWS.map(([id, workflow, task, module, relatedCode, relatedName, relatedKind, assignee, status, priority, due, created], i) => ({
    id, no: id, workflow, task, module, relatedCode, relatedName, relatedKind, assignee, status, priority, due, created,
    assigneeRole: roleOf(assignee),
    requester: i === 0 ? 'Aarav Mehta S.' : ASSIGNEES[(i + 3) % ASSIGNEES.length],
    workOrder: i === 0 ? 'WO-2026-03421' : `WO-2026-03${410 - i}`,
    stages: stagesFor(task),
    stageIndex: status === 'Completed' ? 4 : status === 'Pending' ? 1 : 2,
    description:
      i === 0
        ? 'Review and approve the maintenance work order for chiller (300 TR) – corrective maintenance.'
        : `${task} for ${workflow.toLowerCase()} – ${relatedName}.`,
    attachments: (i === 0 ? ['WO-2026-03421.pdf', 'Chiller-inspection-photos.zip'] : [`${relatedCode}-details.pdf`, 'Supporting-document.pdf']).map((name) => ({ id: name, name })),
    comments: i === 0 ? [{ by: 'Aarav Mehta S.', at: `${sampleDMY(0)} 10:32`, text: 'Vendor quotation attached, please review.' }] : []
  }));
}

/** Weekly volumes for the Reports tab */
export const WEEKLY = {
  labels: ['W40', 'W41', 'W42', 'W43', 'W44', 'W45', 'W46', 'W47'],
  created: [142, 156, 149, 171, 160, 168, 175, 182],
  completed: [131, 148, 151, 158, 163, 159, 170, 176]
};
