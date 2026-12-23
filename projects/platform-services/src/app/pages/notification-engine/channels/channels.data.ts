import { mockOnly, sampleDMY } from 'shared-ui';
import { Channel } from '../common/notification-common.data';

export type RuleStatus = 'Active' | 'Draft' | 'Inactive';

export interface NotificationRule {
  id: string;
  name: string;
  event: string;
  /** The event's module (api mode) */
  module?: string;
  channels: Channel[];
  template: string;
  status: RuleStatus;
  lastExecuted: string;
  recipients: string[];
  execution: string;
  retryPolicy: string;
  description: string;
}

const STD_RETRY = '3 retries (5 min, 15 min, 30 min)';
const REAL_TIME = 'Real-time (immediate)';

export const RULES: NotificationRule[] = mockOnly<NotificationRule[]>(() => [
  { id: 'NR-001', name: 'Work Order Created Alert', event: 'Work Order – Created', channels: ['Email', 'SMS', 'In-App'], template: 'WO_Created_v1', status: 'Active', lastExecuted: `${sampleDMY(0)} 10:24`, recipients: ['Requestor', 'Assignee', 'Supervisor'], execution: REAL_TIME, retryPolicy: STD_RETRY, description: 'Sends notification when a new work order is created in the system.' },
  { id: 'NR-002', name: 'Inspection Due Reminder', event: 'Inspection – Due (T-3 Days)', channels: ['Email', 'In-App'], template: 'Inspection_Due_v1', status: 'Active', lastExecuted: `${sampleDMY(0)} 09:10`, recipients: ['Assignee', 'Inspection Team'], execution: 'Daily digest (08:00)', retryPolicy: STD_RETRY, description: 'Reminds the inspector three days before a scheduled inspection is due.' },
  { id: 'NR-003', name: 'SLA Breach Notification', event: 'SLA – Breach', channels: ['Email', 'SMS', 'In-App'], template: 'SLA_Breach_v2', status: 'Active', lastExecuted: `${sampleDMY(-1)} 18:42`, recipients: ['Assignee', 'Supervisor', 'Head of Maintenance'], execution: REAL_TIME, retryPolicy: STD_RETRY, description: 'Alerts the owner and supervisor as soon as a service level target is breached.' },
  { id: 'NR-004', name: 'Asset Calibration Reminder', event: 'Calibration – Due (T-7 Days)', channels: ['Email', 'SMS'], template: 'Calibration_Reminder', status: 'Active', lastExecuted: `${sampleDMY(-1)} 16:15`, recipients: ['Assignee', 'Inspection Team'], execution: 'Daily digest (08:00)', retryPolicy: '1 retry (10 min)', description: 'Notifies the calibration team a week before an instrument calibration expires.' },
  { id: 'NR-005', name: 'Low Stock Alert', event: 'Inventory – Below Reorder', channels: ['Email', 'In-App'], template: 'LowStock_Alert_v1', status: 'Active', lastExecuted: `${sampleDMY(-2)} 14:08`, recipients: ['Inventory Team'], execution: 'Batched (every 15 min)', retryPolicy: STD_RETRY, description: 'Raised when the on-hand quantity of a stock item drops below its reorder level.' },
  { id: 'NR-006', name: 'Preventive Maintenance Due', event: 'PM – Due (T-3 Days)', channels: ['Email', 'SMS', 'In-App'], template: 'PM_Due_v1', status: 'Draft', lastExecuted: `${sampleDMY(-2)} 11:05`, recipients: ['Assignee', 'Supervisor'], execution: 'Daily digest (08:00)', retryPolicy: STD_RETRY, description: 'Reminds technicians of upcoming preventive maintenance tasks.' },
  { id: 'NR-007', name: 'Approval Request', event: 'Workflow – Approval Pending', channels: ['Email', 'In-App'], template: 'Approval_Request_v1', status: 'Active', lastExecuted: `${sampleDMY(-3)} 17:27`, recipients: ['Supervisor'], execution: REAL_TIME, retryPolicy: STD_RETRY, description: 'Asks the approver to act on a pending workflow step.' },
  { id: 'NR-008', name: 'Approval Outcome', event: 'Workflow – Approved / Rejected', channels: ['Email', 'SMS', 'In-App'], template: 'Approval_Outcome_v1', status: 'Active', lastExecuted: `${sampleDMY(-3)} 12:20`, recipients: ['Requestor'], execution: REAL_TIME, retryPolicy: STD_RETRY, description: 'Tells the requestor whether the request was approved or rejected.' },
  { id: 'NR-009', name: 'Contract Expiry Notice', event: 'Contract – Expiry (T-30 Days)', channels: ['Email'], template: 'Contract_Expiry_v1', status: 'Active', lastExecuted: `${sampleDMY(-4)} 08:00`, recipients: ['Head of Maintenance'], execution: 'Daily digest (08:00)', retryPolicy: '1 retry (10 min)', description: 'Warns contract owners 30 days before a service contract expires.' },
  { id: 'NR-010', name: 'Meter Reading Overdue', event: 'Meter – Reading Overdue', channels: ['Email', 'In-App'], template: 'Meter_Overdue_v1', status: 'Inactive', lastExecuted: `${sampleDMY(-5)} 15:41`, recipients: ['Assignee'], execution: 'Batched (every 15 min)', retryPolicy: 'No retry', description: 'Flags meters that have not been read within their reading interval.' },
  { id: 'NR-011', name: 'Work Order Completed', event: 'Work Order – Completed', channels: ['Email', 'In-App'], template: 'WO_Completed_v1', status: 'Active', lastExecuted: `${sampleDMY(-5)} 11:12`, recipients: ['Requestor', 'Supervisor'], execution: REAL_TIME, retryPolicy: STD_RETRY, description: 'Confirms to the requestor that the work order has been completed.' },
  { id: 'NR-012', name: 'Permit to Work Expiring', event: 'Permit – Expiring (T-1 Day)', channels: ['Email', 'SMS'], template: 'Permit_Expiry_v1', status: 'Draft', lastExecuted: `${sampleDMY(-6)} 09:30`, recipients: ['Assignee', 'Supervisor'], execution: REAL_TIME, retryPolicy: STD_RETRY, description: 'Warns permit holders the day before a permit to work expires.' }
], []);

/** Headline figures from the design (whole engine, not only the rules on this page) */
export const HEADLINE = { total: 12480, delivered: 12192, failed: 288, scheduled: 106, activeRules: 28, templates: 54 };

export const EVENTS = [
  'Work Order – Created', 'Work Order – Completed', 'Inspection – Due (T-3 Days)', 'SLA – Breach', 'Calibration – Due (T-7 Days)', 'Inventory – Below Reorder',
  'PM – Due (T-3 Days)', 'Workflow – Approval Pending', 'Workflow – Approved / Rejected', 'Contract – Expiry (T-30 Days)', 'Meter – Reading Overdue', 'Permit – Expiring (T-1 Day)'
];
export const EXECUTIONS = ['Real-time (immediate)', 'Batched (every 15 min)', 'Daily digest (08:00)'];
export const RETRY_POLICIES = ['3 retries (5 min, 15 min, 30 min)', '1 retry (10 min)', 'No retry'];

/** Sample message per template, shown on the Template tab of the detail panel */
export const TEMPLATE_PREVIEWS: Record<string, { subject: string; body: string }> = {
  WO_Created_v1: { subject: 'New Work Order {{WO_No}} has been created', body: 'Dear {{Assignee_Name}}, a new work order has been created in Asset360 for {{Asset_Name}} (Priority {{Priority}}, due {{Due_Date}}).' },
  Inspection_Due_v1: { subject: 'Inspection {{INSP_No}} is due on {{Due_Date}}', body: 'Inspection {{INSP_No}} for {{Asset_Name}} is due on {{Due_Date}}. Please plan your visit.' },
  SLA_Breach_v2: { subject: 'SLA Breach: {{Service}}', body: 'SLA Breach: {{Service}} has exceeded the defined SLA. Escalation has started.' },
  LowStock_Alert_v1: { subject: 'Low stock: {{Item_Name}}', body: 'Low stock alert: {{Item_Name}} – Current Qty: {{Qty}}.' },
  Approval_Request_v1: { subject: 'Approval required: {{Request_No}}', body: 'Approval required for {{Request_Type}} – {{Request_No}}.' }
};

/** Settings form of the "Channels & Settings" tab */
export interface ChannelSettings {
  emailEnabled: boolean;
  smtpHost: string;
  smtpPort: number | null;
  senderName: string;
  senderEmail: string;
  useTls: boolean;
  smsEnabled: boolean;
  smsProvider: string;
  smsSenderId: string;
  smsDailyLimit: number | null;
  inAppEnabled: boolean;
  retentionDays: number | null;
  pushToMobile: boolean;
  quietStart: string;
  quietEnd: string;
}

export const CHANNEL_SETTINGS: ChannelSettings = {
  emailEnabled: true, smtpHost: 'smtp.office365.com', smtpPort: 587, senderName: 'Asset360 Notifications', senderEmail: 'no-reply@asset360.example.com', useTls: true,
  smsEnabled: true, smsProvider: 'Bharat Telecom Business SMS', smsSenderId: 'ASSET360', smsDailyLimit: 5000,
  inAppEnabled: true, retentionDays: 90, pushToMobile: true, quietStart: '22:00', quietEnd: '06:00'
};
export const SMS_PROVIDERS = ['Bharat Telecom Business SMS', 'Metro SMS Gateway', 'Twilio', 'Infobip'];

/** Reports tab: last 7 days by channel */
export const DAILY_LABELS = ['21 Nov', '22 Nov', '23 Nov', '24 Nov', '25 Nov', '26 Nov', '27 Nov'];
export const DAILY_BY_CHANNEL: Record<Channel, number[]> = {
  Email: [1010, 1145, 860, 1220, 1185, 1302, 1240],
  SMS: [310, 342, 255, 368, 352, 390, 371],
  'In-App': [480, 512, 401, 548, 530, 566, 552]
};
