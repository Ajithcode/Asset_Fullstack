import { mockOnly, sampleDMY } from 'shared-ui';
import type { ApiStep } from '../workflow-api';
export type NodeKind =
  | 'start' | 'end' | 'user' | 'system' | 'service' | 'decision' | 'parallel' | 'exclusive' | 'join'
  | 'timer' | 'notification' | 'integration' | 'data';
export type Side = 'top' | 'bottom' | 'left' | 'right';
export type Priority = 'Critical' | 'High' | 'Medium' | 'Low';

/** What a decision checks: a value of the run, e.g. estimatedCost gt 10000 */
export interface WfCondition { field: string; operator: string; value: string | null }

export interface WfNode {
  id: string;
  kind: NodeKind;
  name: string;
  /** Second line, e.g. "(User Task)" or the start trigger */
  sub: string;
  /** Centre x and top y on the canvas */
  x: number;
  y: number;
  w: number;
  h: number;
  description: string;
  priority: Priority;
  dueIn: string;
  enableEscalation: boolean;
  sendNotification: boolean;
  allowReassignment: boolean;
  assigneeType: string;
  assignee: string;
  actions: string[];
  reminderHrs: number;
  escalateTo: string;
  /** The saved step (api mode): what the canvas doesn't show is sent back unchanged */
  step?: ApiStep;
}

export interface WfEdge {
  from: string;
  to: string;
  fromSide: Side;
  toSide: Side;
  label?: string;
  /** Decision of the approval / task this arrow follows, e.g. "Rejected" */
  outcome?: string;
  condition?: WfCondition;
}

export interface PaletteItem {
  kind: NodeKind;
  label: string;
}

export interface PaletteGroup {
  title: string;
  items: PaletteItem[];
}

export interface WorkflowSummary {
  id: string;
  name: string;
  module: string;
  type: string;
  version: string;
  status: 'Published' | 'Draft' | 'Inactive';
  instances: number;
  updated: string;
}

export const MODULES = ['Maintenance', 'Assets', 'Inventory', 'Financial', 'Inspection', 'Contract', 'Vendor / AMC', 'People360'];
export const WORKFLOW_TYPES = ['Approval Workflow', 'Process Workflow', 'Notification Workflow', 'Integration Workflow'];
export const PRIORITIES: Priority[] = ['High', 'Medium', 'Low'];
export const DUE_OPTIONS = ['4 Hours', '8 Hours', '1 Business Day', '2 Business Days', '3 Business Days', '5 Business Days'];
export const ASSIGNEE_TYPES = ['Role', 'User', 'User Group', 'Requester\'s Manager'];
export const ROLES = ['Maintenance Supervisor', 'Maintenance Manager', 'Finance Manager', 'Store Keeper', 'Operations Head'];
export const TASK_ACTIONS = ['Approve', 'Reject', 'Send Back', 'Delegate', 'Request Info'];

export const PALETTE: PaletteGroup[] = [
  { title: 'Events', items: [{ kind: 'start', label: 'Start' }, { kind: 'end', label: 'End' }] },
  { title: 'Tasks', items: [{ kind: 'user', label: 'User Task' }, { kind: 'system', label: 'System Task' }, { kind: 'service', label: 'Service Task' }] },
  { title: 'Logic', items: [{ kind: 'decision', label: 'Decision' }, { kind: 'parallel', label: 'Parallel Gateway' }, { kind: 'exclusive', label: 'Exclusive Gateway' }] },
  {
    title: 'Flow & Integration',
    items: [{ kind: 'timer', label: 'Timer' }, { kind: 'notification', label: 'Notification' }, { kind: 'integration', label: 'Integration' }, { kind: 'data', label: 'Data Update' }]
  }
];

/** Type label shown under a node's name */
export const KIND_LABEL: Record<NodeKind, string> = {
  start: 'Start Event', end: 'End Event', user: 'User Task', system: 'System Task', service: 'Service Task', decision: 'Decision',
  parallel: 'Parallel Gateway', exclusive: 'Exclusive Gateway', join: 'Merge', timer: 'Timer', notification: 'Notification',
  integration: 'Integration', data: 'Data Update'
};

const DEFAULTS = {
  description: '', priority: 'Medium' as Priority, dueIn: '1 Business Day', enableEscalation: false, sendNotification: true, allowReassignment: true,
  assigneeType: 'Role', assignee: 'Maintenance Supervisor', actions: ['Approve', 'Reject'], reminderHrs: 4, escalateTo: 'Operations Head'
};

export function makeNode(id: string, kind: NodeKind, name: string, sub: string, x: number, y: number, w = 270, h = 52, extra: Partial<WfNode> = {}): WfNode {
  return { id, kind, name, sub, x, y, w, h, ...DEFAULTS, ...extra };
}

export function seedNodes(): WfNode[] {
  return [
    makeNode('n1', 'start', 'Start', 'Work Order Created', 360, 10, 220, 50),
    makeNode('n2', 'system', 'Validate Work Order', 'System Task', 360, 88, 276, 52, { description: 'Check mandatory fields, asset and cost centre.' }),
    makeNode('n3', 'decision', 'Cost > INR 10,000?', 'Decision', 360, 166, 190, 84),
    makeNode('n4', 'user', 'Supervisor Approval', 'User Task', 170, 276, 250, 52, {
      description: 'Review and approve work order (cost ≤ INR 10,000).', priority: 'Medium', dueIn: '1 Business Day'
    }),
    makeNode('n5', 'user', 'Manager Approval', 'User Task', 550, 276, 250, 52, {
      description: 'Review and approve work order (cost > INR 10,000).', priority: 'High', dueIn: '2 Business Days', enableEscalation: true,
      sendNotification: true, allowReassignment: false, assignee: 'Maintenance Manager', actions: ['Approve', 'Reject', 'Send Back']
    }),
    makeNode('n6', 'join', '', 'Merge', 360, 352, 30, 30),
    makeNode('n7', 'system', 'Update WO Status', 'System Task', 360, 410, 280, 52),
    makeNode('n8', 'notification', 'Notify Requester', 'Notification', 360, 490, 284, 52),
    makeNode('n9', 'end', 'End', 'WO Approved', 360, 570, 220, 52)
  ];
}

export function seedEdges(): WfEdge[] {
  return [
    { from: 'n1', to: 'n2', fromSide: 'bottom', toSide: 'top' },
    { from: 'n2', to: 'n3', fromSide: 'bottom', toSide: 'top' },
    { from: 'n3', to: 'n4', fromSide: 'left', toSide: 'top', label: 'No' },
    { from: 'n3', to: 'n5', fromSide: 'right', toSide: 'top', label: 'Yes' },
    { from: 'n4', to: 'n6', fromSide: 'bottom', toSide: 'left' },
    { from: 'n5', to: 'n6', fromSide: 'bottom', toSide: 'right' },
    { from: 'n6', to: 'n7', fromSide: 'bottom', toSide: 'top' },
    { from: 'n7', to: 'n8', fromSide: 'bottom', toSide: 'top' },
    { from: 'n8', to: 'n9', fromSide: 'bottom', toSide: 'top' }
  ];
}

export const WORKFLOW_FORM = {
  name: 'Maintenance Work Order Approval',
  module: 'Maintenance',
  type: 'Approval Workflow',
  description: 'Create, review and approve maintenance work orders.'
};

export const SEED_WORKFLOWS: WorkflowSummary[] = mockOnly<WorkflowSummary[]>(() => ([
  { name: 'Maintenance Work Order Approval', module: 'Maintenance', type: 'Approval Workflow', version: 'v1.0', status: 'Draft', instances: 0, updated: `${sampleDMY(0)}` },
  { name: 'Spare Parts Release', module: 'Inventory', type: 'Approval Workflow', version: 'v2.1', status: 'Published', instances: 214, updated: `${sampleDMY(-9)}` },
  { name: 'Asset Disposal', module: 'Assets', type: 'Approval Workflow', version: 'v1.3', status: 'Published', instances: 37, updated: `${sampleDMY(-25)}` },
  { name: 'CAPEX Purchase', module: 'Financial', type: 'Approval Workflow', version: 'v3.0', status: 'Published', instances: 128, updated: `${sampleDMY(-29)}` },
  { name: 'Calibration Work', module: 'Inspection', type: 'Process Workflow', version: 'v1.1', status: 'Published', instances: 96, updated: `${sampleDMY(-37)}` },
  { name: 'Contract Renewal', module: 'Contract', type: 'Approval Workflow', version: 'v1.0', status: 'Published', instances: 41, updated: `${sampleDMY(-48)}` },
  { name: 'Vendor Onboarding', module: 'Vendor / AMC', type: 'Process Workflow', version: 'v2.0', status: 'Published', instances: 58, updated: `${sampleDMY(-54)}` },
  { name: 'Breakdown Alert Escalation', module: 'Maintenance', type: 'Notification Workflow', version: 'v1.2', status: 'Inactive', instances: 312, updated: `${sampleDMY(-73)}` }
] as Omit<WorkflowSummary, 'id'>[]).map((w) => ({ ...w, id: w.name })), []);

export const SETTINGS = {
  defaultSla: '2 Business Days',
  calendar: 'National Working Calendar (Sun – Thu)',
  numberPrefix: 'WI-',
  retainDays: 365,
  allowParallelVersions: false,
  autoArchive: true,
  notifyOnStart: true,
  notifyOnComplete: true,
  auditTrail: true
};
export type WorkflowSettings = typeof SETTINGS;
export const CALENDARS = ['National Working Calendar (Sun – Thu)', 'Standard Calendar (Mon – Fri)', '24 x 7 Operations'];
