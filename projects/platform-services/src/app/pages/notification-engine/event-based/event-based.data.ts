import { mockOnly, sampleDMY } from 'shared-ui';
import { Channel } from '../common/notification-common.data';

export type EventRuleStatus = 'Active' | 'Paused' | 'Inactive' | 'Draft';
export type Priority = 'Critical' | 'High' | 'Medium' | 'Low';
export type Operator = '=' | '!=' | '>' | '>=' | '<' | '<=' | 'is';

export interface Condition {
  field: string;
  op: Operator;
  value: string;
  /** Time window, e.g. "5 min sustained" */
  window: string;
}

export interface ChannelAction {
  on: boolean;
  to: string;
}

export type Actions = Record<Channel, ChannelAction>;

export interface HistoryEntry {
  time: string;
  text: string;
  ok: boolean;
}

export interface EventRule {
  id: string;
  /** Number shown for it (api mode, where `id` is the record's key) */
  no?: string;
  /** What the server keeps for it and this page doesn't show (api mode) */
  kept?: { execution: string; template: string | null; retryPolicy: string };
  name: string;
  event: string;
  eventType: string;
  module: string;
  conditions: Condition[];
  actions: Actions;
  status: EventRuleStatus;
  priority: Priority;
  description: string;
  /** Suppress repeat notifications for the same record */
  throttle: string;
  lastTriggered: string;
  executions7d: number;
  failures7d: number;
  history: HistoryEntry[];
}

const c = (field: string, op: Operator, value: string, window = ''): Condition => ({ field, op, value, window });
const act = (email: string, sms: string, inApp: string): Actions => ({
  Email: { on: !!email, to: email },
  SMS: { on: !!sms, to: sms },
  'In-App': { on: !!inApp, to: inApp }
});
const hist = (...entries: [string, string, boolean][]): HistoryEntry[] => entries.map(([time, text, ok]) => ({ time, text, ok }));

export const EVENT_RULES: EventRule[] = mockOnly<EventRule[]>(() => [
  {
    id: 'ER-001', name: 'Asset Out of Geofence', event: 'Geofence Exit', eventType: 'Location', module: 'IoT & Tracking',
    conditions: [c('Asset Type', '=', 'Vehicle'), c('Zone', '=', 'Yard')], actions: act('operations@company.com', '+91 50 123 4567', 'Asset Operations Team'),
    status: 'Active', priority: 'High', description: 'Sends an alert when an asset moves outside the defined geofence zone.', throttle: '15 min',
    lastTriggered: `${sampleDMY(0)} 10:41`, executions7d: 214, failures7d: 1,
    history: hist([`${sampleDMY(0)} 10:41`, 'Triggered by VH-0142 leaving Yard – 3 notifications sent', true], [`${sampleDMY(-1)} 22:05`, 'Triggered by VH-0087 – SMS failed, retried OK', false], [`${sampleDMY(-7)} 09:12`, 'Rule updated by Demo Admin (zone changed to Yard)', true])
  },
  {
    id: 'ER-002', name: 'Maintenance Overdue', event: 'WO Due / Overdue', eventType: 'Due Date', module: 'Maintenance',
    conditions: [c('WO Due Date', '<=', 'Today')], actions: act('maintenance@company.com', '', 'Maintenance Supervisors'),
    status: 'Active', priority: 'Medium', description: 'Notifies the supervisor when a work order passes its due date without completion.', throttle: '24 hours',
    lastTriggered: `${sampleDMY(0)} 08:00`, executions7d: 96, failures7d: 0,
    history: hist([`${sampleDMY(0)} 08:00`, '12 overdue work orders – 24 notifications sent', true], [`${sampleDMY(-1)} 08:00`, '9 overdue work orders – 18 notifications sent', true])
  },
  {
    id: 'ER-003', name: 'Inspection Failed', event: 'Inspection Result = Fail', eventType: 'Status Change', module: 'Inspection',
    conditions: [c('Result', '=', 'Fail'), c('Severity', '>=', 'Major')], actions: act('qhse@company.com', '+91 55 210 3344', ''),
    status: 'Active', priority: 'High', description: 'Alerts QHSE when an inspection fails with major or critical severity.', throttle: 'None',
    lastTriggered: `${sampleDMY(-1)} 15:22`, executions7d: 7, failures7d: 0,
    history: hist([`${sampleDMY(-1)} 15:22`, 'INSP-00871 failed (Major) – 2 notifications sent', true])
  },
  {
    id: 'ER-004', name: 'Low Stock Alert', event: 'Stock Below Reorder', eventType: 'Threshold', module: 'Inventory',
    conditions: [c('Current Qty', '<=', 'Reorder Level')], actions: act('stores@company.com', '', 'Inventory Team'),
    status: 'Active', priority: 'Medium', description: 'Raised when stock on hand falls to or below the reorder level.', throttle: '24 hours',
    lastTriggered: `${sampleDMY(-2)} 14:08`, executions7d: 31, failures7d: 1,
    history: hist([`${sampleDMY(-2)} 14:08`, 'V-Belt B54 at 3 – email bounced (mailbox unavailable)', false], [`${sampleDMY(-3)} 11:40`, 'Filter F-220 at 5 – 2 notifications sent', true])
  },
  {
    id: 'ER-005', name: 'High Temperature Alert', event: 'Sensor Threshold Breach', eventType: 'Threshold', module: 'Environment',
    conditions: [c('Temperature', '>', '30 °C', '5 min sustained')], actions: act('facilities@company.com', '+91 50 778 9012', 'Facilities Team'),
    status: 'Active', priority: 'High', description: 'Alerts facilities when a room temperature stays above 30 °C for five minutes.', throttle: '30 min',
    lastTriggered: `${sampleDMY(0)} 13:16`, executions7d: 18, failures7d: 0,
    history: hist([`${sampleDMY(0)} 13:16`, 'Server Room B at 31.4 °C – 3 notifications sent', true])
  },
  {
    id: 'ER-006', name: 'Access Denied Alert', event: 'Access Denied', eventType: 'Security', module: 'Access Control',
    conditions: [c('Access Result', '=', 'Denied'), c('Count', '>=', '3', '10 min')], actions: act('security@company.com', '', 'Security Desk'),
    status: 'Active', priority: 'Medium', description: 'Notifies security after repeated denied access attempts at the same door.', throttle: '15 min',
    lastTriggered: `${sampleDMY(-1)} 19:48`, executions7d: 5, failures7d: 0,
    history: hist([`${sampleDMY(-1)} 19:48`, 'Gate 3 – 3 denied attempts – 2 notifications sent', true])
  },
  {
    id: 'ER-007', name: 'Visitor Overstay', event: 'Visit Time Exceeded', eventType: 'Time Exceeded', module: 'Visitor Mgmt',
    conditions: [c('Check-out', 'is', 'Not Done'), c('Elapsed', '>', '2 hrs')], actions: act('reception@company.com', '+91 52 440 9021', ''),
    status: 'Active', priority: 'Medium', description: 'Reminds the host and reception when a visitor has not checked out after two hours.', throttle: '1 hour',
    lastTriggered: `${sampleDMY(0)} 12:30`, executions7d: 11, failures7d: 0,
    history: hist([`${sampleDMY(0)} 12:30`, 'Visitor V-3321 overstay – 2 notifications sent', true])
  },
  {
    id: 'ER-008', name: 'Compressor High Usage', event: 'Usage Threshold', eventType: 'Threshold', module: 'Operations',
    conditions: [c('Usage', '>', '80%', '1 hr'), c('Asset Type', '=', 'Compressor')], actions: act('operations@company.com', '', 'Asset Operations Team'),
    status: 'Active', priority: 'Medium', description: 'Flags compressors running above 80% load for more than an hour.', throttle: '4 hours',
    lastTriggered: `${sampleDMY(-1)} 16:02`, executions7d: 9, failures7d: 1,
    history: hist([`${sampleDMY(-1)} 16:02`, 'CMP-04 at 86% – in-app delivery delayed', false])
  },
  {
    id: 'ER-009', name: 'Fire Alarm Activated', event: 'Alarm Raised', eventType: 'Security', module: 'Environment',
    conditions: [c('Alarm Type', '=', 'Fire')], actions: act('emergency@company.com', '+91 50 900 1000', 'Emergency Response Team'),
    status: 'Active', priority: 'High', description: 'Immediate alert to the emergency response team when a fire alarm is raised.', throttle: 'None',
    lastTriggered: `${sampleDMY(-13)} 03:12`, executions7d: 0, failures7d: 0,
    history: hist([`${sampleDMY(-13)} 03:12`, 'Drill – Building A – 3 notifications sent', true])
  },
  {
    id: 'ER-010', name: 'Vehicle Idling', event: 'Engine Idle', eventType: 'Threshold', module: 'IoT & Tracking',
    conditions: [c('Idle Time', '>', '20 min')], actions: act('fleet@company.com', '', ''),
    status: 'Paused', priority: 'Low', description: 'Reports vehicles idling for more than twenty minutes.', throttle: '1 hour',
    lastTriggered: `${sampleDMY(-9)} 11:25`, executions7d: 0, failures7d: 0,
    history: hist([`${sampleDMY(-6)} 09:00`, 'Rule paused by Sara Ali', true], [`${sampleDMY(-9)} 11:25`, 'VH-0099 idle 26 min – 1 notification sent', true])
  }
], []);

/** Headline figures from the design (whole engine) */
export const HEADLINE = { total: 124, active: 112, paused: 6, failedExecutions: 3, events7d: 48320, sent: 47981 };

export const EVENTS_BY_MODULE: Record<string, string[]> = {
  'IoT & Tracking': ['Geofence Exit', 'Geofence Entry', 'Engine Idle', 'Device Offline'],
  Maintenance: ['WO Due / Overdue', 'WO Created', 'WO Completed'],
  Inspection: ['Inspection Result = Fail', 'Inspection Due'],
  Inventory: ['Stock Below Reorder', 'Goods Received'],
  Environment: ['Sensor Threshold Breach', 'Alarm Raised'],
  'Access Control': ['Access Denied', 'Door Held Open'],
  'Visitor Mgmt': ['Visit Time Exceeded', 'Visitor Checked In'],
  Operations: ['Usage Threshold', 'Downtime Started']
};
export const EVENT_TYPES = ['Location', 'Due Date', 'Status Change', 'Threshold', 'Security', 'Time Exceeded'];
export const OPERATORS: Operator[] = ['=', '!=', '>', '>=', '<', '<=', 'is'];
export const CONDITION_FIELDS = [
  'Asset Type', 'Zone', 'WO Due Date', 'Result', 'Severity', 'Current Qty', 'Temperature', 'Access Result', 'Count', 'Check-out', 'Elapsed', 'Usage',
  'Alarm Type', 'Idle Time', 'Priority', 'Site'
];
export const VALUE_SUGGESTIONS = ['Vehicle', 'Compressor', 'Yard', 'Today', 'Fail', 'Major', 'Critical', 'Denied', 'Not Done', 'Reorder Level', 'Fire'];
export const THROTTLES = ['None', '15 min', '30 min', '1 hour', '4 hours', '24 hours'];
export const RECIPIENTS: Record<Channel, string[]> = {
  Email: ['operations@company.com', 'maintenance@company.com', 'qhse@company.com', 'stores@company.com', 'security@company.com', 'facilities@company.com'],
  SMS: ['+91 50 123 4567', '+91 55 210 3344', '+91 50 778 9012', '+91 52 440 9021'],
  'In-App': ['Asset Operations Team', 'Maintenance Supervisors', 'Inventory Team', 'Facilities Team', 'Security Desk', 'Emergency Response Team']
};
