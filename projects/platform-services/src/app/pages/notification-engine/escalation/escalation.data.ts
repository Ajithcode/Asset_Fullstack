import { mockOnly } from 'shared-ui';
import { Channel } from '../common/notification-common.data';

export type EscalationStatus = 'Active' | 'Paused' | 'Inactive';
export type EscalationPriority = 'Critical' | 'High' | 'Medium' | 'Low';
export type WaitUnit = 'min' | 'hours';

export interface EscalationLevel {
  escalateTo: string;
  channels: Channel[];
  /** Upper bound of the wait window; null on the last level ("> n") */
  until: number | null;
  /** The level's own wording (api mode; not shown) */
  template?: string;
}

export interface EscalationSettings {
  type: string;
  resetOn: string;
  workHours: string;
  skipWeekends: boolean;
  notifyPrevious: boolean;
}

export interface EscalationRule {
  id: string;
  /** Number shown for it (api mode, where `id` is the record's key) */
  no?: string;
  description?: string;
  name: string;
  module: string;
  trigger: string;
  /** Example event shown at the top of the flow */
  event: string;
  priority: EscalationPriority;
  status: EscalationStatus;
  unit: WaitUnit;
  levels: EscalationLevel[];
  settings: EscalationSettings;
}

const ALL: Channel[] = ['Email', 'SMS', 'In-App'];
const BUSINESS = 'Business Hours (Sun – Thu, 08:00 – 18:00)';
const settings = (type: string, resetOn: string, workHours: string, skipWeekends: boolean, notifyPrevious: boolean): EscalationSettings =>
  ({ type, resetOn, workHours, skipWeekends, notifyPrevious });
const lvl = (escalateTo: string, until: number | null, channels: Channel[] = ALL): EscalationLevel => ({ escalateTo, channels: [...channels], until });

export const ESCALATION_RULES: EscalationRule[] = mockOnly<EscalationRule[]>(() => [
  {
    id: 'ESC-001', name: 'WO Approval Escalation', module: 'Maintenance', trigger: 'Approval not actioned within 4 hours', event: 'WO Approval Pending',
    priority: 'High', status: 'Active', unit: 'hours',
    levels: [lvl('Assignee (Work Order Owner)', 4), lvl('Supervisor (Maintenance Lead)', 8), lvl('Head of Maintenance', null)],
    settings: settings('Time-Based', 'Acknowledgement', BUSINESS, true, true)
  },
  {
    id: 'ESC-002', name: 'Critical Asset Alert', module: 'IoT & Tracking', trigger: 'Critical alert not acknowledged in 5 min', event: 'Critical Asset Alarm',
    priority: 'Critical', status: 'Active', unit: 'min',
    levels: [lvl('On-call Technician', 5), lvl('Control Room Supervisor', 15), lvl('Operations Manager', null)],
    settings: settings('Time-Based', 'Acknowledgement', '24 x 7', false, true)
  },
  {
    id: 'ESC-003', name: 'Inspection Overdue', module: 'Inspection', trigger: 'Inspection not completed by due date', event: 'Inspection Overdue',
    priority: 'Medium', status: 'Active', unit: 'hours',
    levels: [lvl('Inspector', 24, ['Email', 'In-App']), lvl('QHSE Manager', null, ['Email', 'In-App'])],
    settings: settings('Time-Based', 'Resolution', BUSINESS, true, false)
  },
  {
    id: 'ESC-004', name: 'Access Denied Repeated', module: 'Access Control', trigger: '≥ 3 access denied events in 10 min', event: 'Repeated Access Denied',
    priority: 'High', status: 'Active', unit: 'min',
    levels: [lvl('Security Desk', 10), lvl('Security Supervisor', 30), lvl('Facility Manager', null)],
    settings: settings('Event-Based', 'Acknowledgement', '24 x 7', false, true)
  },
  {
    id: 'ESC-005', name: 'Low Stock Escalation', module: 'Inventory', trigger: 'Stock below minimum level for 24 hours', event: 'Stock Below Minimum',
    priority: 'Medium', status: 'Active', unit: 'hours',
    levels: [lvl('Storekeeper', 24, ['Email', 'In-App']), lvl('Procurement Manager', null, ['Email'])],
    settings: settings('Time-Based', 'Resolution', BUSINESS, true, false)
  },
  {
    id: 'ESC-006', name: 'SLA Response Breach', module: 'Operations', trigger: 'Response SLA breached on a P1 ticket', event: 'SLA Breach',
    priority: 'Critical', status: 'Active', unit: 'hours',
    levels: [lvl('Assignee', 1), lvl('Team Lead', 4), lvl('Operations Director', null)],
    settings: settings('Hybrid', 'Resolution', '24 x 7', false, true)
  },
  {
    id: 'ESC-007', name: 'Visitor Overstay Escalation', module: 'Visitor Mgmt', trigger: 'Visitor not checked out 2 hours after visit end', event: 'Visitor Overstay',
    priority: 'Low', status: 'Paused', unit: 'min',
    levels: [lvl('Host Employee', 30, ['Email', 'SMS']), lvl('Reception Supervisor', null, ['Email', 'In-App'])],
    settings: settings('Time-Based', 'Acknowledgement', BUSINESS, true, false)
  },
  {
    id: 'ESC-008', name: 'Permit Renewal Escalation', module: 'Workflow', trigger: 'Permit not renewed 24 hours before expiry', event: 'Permit Expiring',
    priority: 'High', status: 'Paused', unit: 'hours',
    levels: [lvl('Permit Holder', 12), lvl('HSE Officer', null)],
    settings: settings('Time-Based', 'Resolution', BUSINESS, false, true)
  }
], []);

/** Headline figures from the design (whole engine) */
export const HEADLINE = { total: 48, active: 44, paused: 2, breached7d: 16, avgEscalation: '12 min', autoResolved: '92.6%' };

export const ESCALATION_TYPES = ['Time-Based', 'Event-Based', 'Hybrid'];
export const RESET_ON = ['Acknowledgement', 'Resolution', 'Manual Reset'];
export const WORK_HOURS = [BUSINESS, '24 x 7', 'Shift-Based (3 x 8 hours)'];
export const ESCALATION_MODULES = ['Maintenance', 'IoT & Tracking', 'Inspection', 'Access Control', 'Inventory', 'Operations', 'Visitor Mgmt', 'Workflow'];
export const ESCALATE_TO = [
  'Assignee (Work Order Owner)', 'Supervisor (Maintenance Lead)', 'Head of Maintenance', 'On-call Technician', 'Control Room Supervisor', 'Operations Manager',
  'Security Desk', 'Security Supervisor', 'Facility Manager', 'QHSE Manager', 'Procurement Manager'
];
