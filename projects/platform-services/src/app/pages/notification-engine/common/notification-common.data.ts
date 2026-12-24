import { mockOnly, sampleDMY } from 'shared-ui';
/** Seed data shared by the Notification Engine pages (delivery logs, scheduled notifications, lookups). */

export type Channel = 'Email' | 'SMS' | 'In-App';
export const CHANNELS: Channel[] = ['Email', 'SMS', 'In-App'];

export type DeliveryStatus = 'Delivered' | 'Failed' | 'Pending';

export interface DeliveryLog {
  id: string;
  /** Number shown for it (api mode, where `id` is the record's key) */
  no?: string;
  /** Send time as the server gives it (api mode) */
  at?: string;
  /** What can be done about it (api mode) */
  again?: 'Retry' | 'Send now' | null;
  time: string;
  rule: string;
  channel: Channel;
  recipient: string;
  status: DeliveryStatus;
  /** Provider response or failure reason */
  detail: string;
  attempts: number;
}

export const DELIVERY_LOGS: DeliveryLog[] = mockOnly<DeliveryLog[]>(() => [
  { id: 'DL-10482', time: `${sampleDMY(0)} 10:24`, rule: 'Work Order Created Alert', channel: 'Email', recipient: 'ahmed.k@company.com', status: 'Delivered', detail: '250 OK – queued as 8F21A', attempts: 1 },
  { id: 'DL-10481', time: `${sampleDMY(0)} 10:24`, rule: 'Work Order Created Alert', channel: 'SMS', recipient: '+91 50 123 4567', status: 'Delivered', detail: 'DELIVRD', attempts: 1 },
  { id: 'DL-10480', time: `${sampleDMY(0)} 10:24`, rule: 'Work Order Created Alert', channel: 'In-App', recipient: 'Maintenance Supervisors', status: 'Delivered', detail: 'Pushed to 6 users', attempts: 1 },
  { id: 'DL-10479', time: `${sampleDMY(0)} 09:10`, rule: 'Inspection Due Reminder', channel: 'Email', recipient: 'inspections@company.com', status: 'Delivered', detail: '250 OK – queued as 7C02B', attempts: 1 },
  { id: 'DL-10478', time: `${sampleDMY(0)} 09:10`, rule: 'Inspection Due Reminder', channel: 'In-App', recipient: 'Inspection Team', status: 'Pending', detail: 'Awaiting next push window', attempts: 0 },
  { id: 'DL-10477', time: `${sampleDMY(-1)} 18:42`, rule: 'SLA Breach Notification', channel: 'SMS', recipient: '+91 55 987 1122', status: 'Failed', detail: 'Undeliverable – handset off', attempts: 3 },
  { id: 'DL-10476', time: `${sampleDMY(-1)} 18:42`, rule: 'SLA Breach Notification', channel: 'Email', recipient: 'ops.manager@company.com', status: 'Delivered', detail: '250 OK – queued as 6A99D', attempts: 1 },
  { id: 'DL-10475', time: `${sampleDMY(-1)} 16:15`, rule: 'Asset Calibration Reminder', channel: 'Email', recipient: 'calibration@company.com', status: 'Delivered', detail: '250 OK – queued as 5E10F', attempts: 1 },
  { id: 'DL-10474', time: `${sampleDMY(-2)} 14:08`, rule: 'Low Stock Alert', channel: 'Email', recipient: 'stores@company.com', status: 'Failed', detail: '550 Mailbox unavailable', attempts: 3 },
  { id: 'DL-10473', time: `${sampleDMY(-2)} 14:08`, rule: 'Low Stock Alert', channel: 'In-App', recipient: 'Inventory Team', status: 'Delivered', detail: 'Pushed to 4 users', attempts: 1 },
  { id: 'DL-10472', time: `${sampleDMY(-3)} 17:27`, rule: 'Approval Request', channel: 'Email', recipient: 'finance.approver@company.com', status: 'Delivered', detail: '250 OK – queued as 4D73C', attempts: 1 },
  { id: 'DL-10471', time: `${sampleDMY(-3)} 12:20`, rule: 'Approval Outcome', channel: 'SMS', recipient: '+91 52 440 9021', status: 'Delivered', detail: 'DELIVRD', attempts: 2 }
], []);

export type ScheduleFrequency = 'Daily' | 'Weekly' | 'Monthly';

export interface ScheduledNotification {
  id: string;
  /** Number shown for it (api mode, where `id` is the record's key) */
  no?: string;
  /** Weekday or day of the month (api mode) */
  day?: string;
  /** What the last run did (api mode) */
  last?: string;
  name: string;
  module: string;
  frequency: ScheduleFrequency;
  /** "08:00" */
  time: string;
  nextRun: string;
  channels: Channel[];
  recipients: string;
  status: 'Active' | 'Paused';
}

export const SCHEDULES: ScheduledNotification[] = mockOnly<ScheduledNotification[]>(() => [
  { id: 'SCH-001', name: 'Daily Open Work Orders Digest', module: 'Maintenance', frequency: 'Daily', time: '07:30', nextRun: `${sampleDMY(5)} 07:30`, channels: ['Email'], recipients: 'Maintenance Supervisors', status: 'Active' },
  { id: 'SCH-002', name: 'Weekly PM Compliance Summary', module: 'Maintenance', frequency: 'Weekly', time: '08:00', nextRun: `${sampleDMY(9)} 08:00`, channels: ['Email', 'In-App'], recipients: 'Head of Maintenance', status: 'Active' },
  { id: 'SCH-003', name: 'Calibration Due (Next 30 Days)', module: 'Inspection', frequency: 'Weekly', time: '09:00', nextRun: `${sampleDMY(10)} 09:00`, channels: ['Email'], recipients: 'Calibration Team', status: 'Active' },
  { id: 'SCH-004', name: 'Stock Reorder Report', module: 'Inventory', frequency: 'Daily', time: '18:00', nextRun: `${sampleDMY(4)} 18:00`, channels: ['Email', 'SMS'], recipients: 'Stores Manager', status: 'Paused' },
  { id: 'SCH-005', name: 'Monthly SLA Performance', module: 'Operations', frequency: 'Monthly', time: '06:00', nextRun: `${sampleDMY(35)} 06:00`, channels: ['Email'], recipients: 'Operations Leadership', status: 'Active' },
  { id: 'SCH-006', name: 'Warranty Expiry Reminder', module: 'Asset', frequency: 'Monthly', time: '10:00', nextRun: `${sampleDMY(35)} 10:00`, channels: ['Email', 'In-App'], recipients: 'Asset Owners', status: 'Active' }
], []);

export const MODULES = ['Maintenance', 'IoT & Tracking', 'Inspection', 'Inventory', 'Environment', 'Access Control', 'Visitor Mgmt', 'Operations', 'Workflow', 'Asset'];

/** Recipient groups offered in selects */
export const RECIPIENT_GROUPS = ['Requestor', 'Assignee', 'Supervisor', 'Head of Maintenance', 'Asset Operations Team', 'Inventory Team', 'Inspection Team', 'Operations Leadership'];
