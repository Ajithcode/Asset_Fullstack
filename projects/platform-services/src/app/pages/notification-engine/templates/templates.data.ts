import { mockOnly, sampleDMY } from 'shared-ui';
import { Channel } from '../common/notification-common.data';

export type TemplateStatus = 'Active' | 'Draft' | 'Archived';

export interface NotificationTemplate {
  /** The record's key (api mode) */
  id?: string;
  code: string;
  name: string;
  channel: Channel;
  category: string;
  /** Email subject / In-App title; empty for SMS */
  subject: string;
  /** Email: simple HTML; SMS / In-App: plain text */
  body: string;
  status: TemplateStatus;
  lastUpdated: string;
  version: number;
  /** Notification rules that use this template */
  usedBy: string[];
  sentLast30: number;
}

export const TEMPLATES: NotificationTemplate[] = mockOnly<NotificationTemplate[]>(() => [
  { code: 'TPL-EMAIL-001', name: 'Work Order Created', channel: 'Email', category: 'Maintenance', subject: 'New Work Order {{WO_No}} has been created', body: 'Dear {{Assignee_Name}},<br>A new work order has been created in Asset360.<br>Work Order: {{WO_No}} · Asset: {{Asset_Name}} · Priority: {{Priority}} · Due: {{Due_Date}}', status: 'Active', lastUpdated: `${sampleDMY(0)} 10:24`, version: 3, usedBy: ['Work Order Created Alert'], sentLast30: 1842 },
  { code: 'TPL-SMS-002', name: 'Inspection Due Reminder', channel: 'SMS', category: 'Inspection', subject: '', body: 'Inspection {{INSP_No}} is due on {{Due_Date}}.', status: 'Active', lastUpdated: `${sampleDMY(0)} 09:10`, version: 2, usedBy: ['Inspection Due Reminder'], sentLast30: 655 },
  { code: 'TPL-APP-003', name: 'Approval Request', channel: 'In-App', category: 'Workflow', subject: 'Approval required', body: 'Approval required for {{Request_Type}} – {{Request_No}}.', status: 'Active', lastUpdated: `${sampleDMY(-1)} 18:42`, version: 4, usedBy: ['Approval Request'], sentLast30: 921 },
  { code: 'TPL-EMAIL-004', name: 'SLA Breach Alert', channel: 'Email', category: 'Operations', subject: 'SLA Breach: {{Service}} has exceeded the defined SLA.', body: 'Dear {{Assignee_Name}},<br>SLA Breach: {{Service}} has exceeded the defined SLA. Please act immediately.', status: 'Active', lastUpdated: `${sampleDMY(-1)} 16:15`, version: 2, usedBy: ['SLA Breach Notification'], sentLast30: 214 },
  { code: 'TPL-SMS-005', name: 'Low Stock Alert', channel: 'SMS', category: 'Inventory', subject: '', body: 'Low stock alert: {{Item_Name}} – Current Qty: {{Qty}}.', status: 'Active', lastUpdated: `${sampleDMY(-2)} 14:08`, version: 1, usedBy: ['Low Stock Alert'], sentLast30: 388 },
  { code: 'TPL-EMAIL-006', name: 'Preventive Maintenance Due', channel: 'Email', category: 'Maintenance', subject: 'Preventive maintenance for {{Asset_Name}} is due on {{Due_Date}}.', body: 'Dear {{Assignee_Name}},<br>Preventive maintenance for {{Asset_Name}} is due on {{Due_Date}}.', status: 'Draft', lastUpdated: `${sampleDMY(-2)} 11:05`, version: 1, usedBy: [], sentLast30: 0 },
  { code: 'TPL-APP-007', name: 'Task Assigned', channel: 'In-App', category: 'Operations', subject: 'New task', body: 'A new task {{Task_No}} has been assigned to you.', status: 'Active', lastUpdated: `${sampleDMY(-3)} 17:27`, version: 2, usedBy: ['Work Order Created Alert'], sentLast30: 1210 },
  { code: 'TPL-EMAIL-008', name: 'Asset Warranty Expiry', channel: 'Email', category: 'Asset', subject: 'Warranty for {{Asset_Name}} will expire on {{Expiry_Date}}.', body: 'Dear {{Assignee_Name}},<br>Warranty for {{Asset_Name}} will expire on {{Expiry_Date}}. Please review renewal options.', status: 'Active', lastUpdated: `${sampleDMY(-3)} 12:20`, version: 1, usedBy: ['Contract Expiry Notice'], sentLast30: 46 },
  { code: 'TPL-EMAIL-009', name: 'Approval Outcome', channel: 'Email', category: 'Workflow', subject: 'Your request {{Request_No}} was {{Outcome}}', body: 'Dear {{Requestor_Name}},<br>Your request {{Request_No}} was {{Outcome}}.', status: 'Active', lastUpdated: `${sampleDMY(-4)} 16:02`, version: 2, usedBy: ['Approval Outcome'], sentLast30: 532 },
  { code: 'TPL-SMS-010', name: 'Calibration Reminder', channel: 'SMS', category: 'Inspection', subject: '', body: 'Calibration of {{Asset_Name}} is due on {{Due_Date}}.', status: 'Active', lastUpdated: `${sampleDMY(-5)} 10:44`, version: 1, usedBy: ['Asset Calibration Reminder'], sentLast30: 97 }
], []);

/** Headline figures from the design (whole library, not only the rows loaded here) */
export const HEADLINE = { total: 54, active: 48, draft: 4, email: 28, sms: 14, inApp: 12 };

export interface TemplateCategory {
  name: string;
  description: string;
}

export const CATEGORIES: TemplateCategory[] = [
  { name: 'Maintenance', description: 'Work orders, preventive maintenance and job updates' },
  { name: 'Inspection', description: 'Inspection schedules, results and calibration' },
  { name: 'Workflow', description: 'Approvals, tasks and workflow transitions' },
  { name: 'Operations', description: 'SLA, task assignment and operational alerts' },
  { name: 'Inventory', description: 'Stock levels, reorders and goods receipt' },
  { name: 'Asset', description: 'Warranty, lifecycle and asset register events' }
];

export interface Placeholder {
  token: string;
  label: string;
  description: string;
  sample: string;
  module: string;
}

export const PLACEHOLDERS: Placeholder[] = [
  { token: 'WO_No', label: 'Work Order No.', description: 'Work order number', sample: 'WO-2026-01452', module: 'Maintenance' },
  { token: 'Asset_Name', label: 'Asset', description: 'Asset name and tag', sample: 'Chiller CH-02', module: 'Asset' },
  { token: 'Priority', label: 'Priority', description: 'Priority of the record', sample: 'High', module: 'Common' },
  { token: 'Due_Date', label: 'Due Date', description: 'Due date of the record', sample: `${sampleDMY(3)}`, module: 'Common' },
  { token: 'Assignee_Name', label: 'Assignee', description: 'Full name of the assignee', sample: 'Rohan Desai', module: 'Common' },
  { token: 'Requestor_Name', label: 'Requestor', description: 'Full name of the requestor', sample: 'Sara Ali', module: 'Common' },
  { token: 'INSP_No', label: 'Inspection No.', description: 'Inspection number', sample: 'INSP-00871', module: 'Inspection' },
  { token: 'Request_Type', label: 'Request Type', description: 'Type of request awaiting approval', sample: 'Purchase Request', module: 'Workflow' },
  { token: 'Request_No', label: 'Request No.', description: 'Request number', sample: 'PR-2026-0331', module: 'Workflow' },
  { token: 'Outcome', label: 'Outcome', description: 'Approved or Rejected', sample: 'Approved', module: 'Workflow' },
  { token: 'Service', label: 'Service', description: 'Service / SLA name', sample: 'HVAC Breakdown Response', module: 'Operations' },
  { token: 'Item_Name', label: 'Item', description: 'Stock item name', sample: 'V-Belt B54', module: 'Inventory' },
  { token: 'Qty', label: 'Current Qty', description: 'Quantity on hand', sample: '3', module: 'Inventory' },
  { token: 'Task_No', label: 'Task No.', description: 'Task number', sample: 'TSK-01032', module: 'Workflow' },
  { token: 'Expiry_Date', label: 'Expiry Date', description: 'Warranty / contract expiry date', sample: `${sampleDMY(34)}`, module: 'Asset' }
];

export interface LibraryItem {
  name: string;
  channel: Channel;
  category: string;
  description: string;
  subject: string;
  body: string;
}

export const LIBRARY: LibraryItem[] = [
  { name: 'Work Order Assigned', channel: 'Email', category: 'Maintenance', description: 'Tells a technician a work order has been assigned.', subject: 'Work Order {{WO_No}} assigned to you', body: 'Dear {{Assignee_Name}},<br>Work order {{WO_No}} for {{Asset_Name}} has been assigned to you. Due: {{Due_Date}}.' },
  { name: 'Work Order Overdue', channel: 'SMS', category: 'Maintenance', description: 'Short overdue reminder for field staff.', subject: '', body: 'WO {{WO_No}} is overdue since {{Due_Date}}.' },
  { name: 'Inspection Failed', channel: 'Email', category: 'Inspection', description: 'Inspection result notice with severity.', subject: 'Inspection {{INSP_No}} failed', body: 'Inspection {{INSP_No}} for {{Asset_Name}} failed. Please review the findings.' },
  { name: 'Approval Reminder', channel: 'In-App', category: 'Workflow', description: 'Nudges an approver about a pending request.', subject: 'Reminder: approval pending', body: '{{Request_Type}} {{Request_No}} is still waiting for your approval.' },
  { name: 'Reorder Raised', channel: 'Email', category: 'Inventory', description: 'Confirms a purchase requisition was raised for low stock.', subject: 'Reorder raised for {{Item_Name}}', body: 'A reorder has been raised for {{Item_Name}} (current qty {{Qty}}).' },
  { name: 'Warranty Expired', channel: 'In-App', category: 'Asset', description: 'In-app notice when an asset warranty has expired.', subject: 'Warranty expired', body: 'The warranty for {{Asset_Name}} expired on {{Expiry_Date}}.' }
];

export interface VersionEntry {
  templateId?: string;
  code: string;
  version: number;
  changedBy: string;
  date: string;
  note: string;
}

export const VERSIONS: VersionEntry[] = mockOnly<VersionEntry[]>(() => [
  { code: 'TPL-EMAIL-001', version: 3, changedBy: 'Demo Admin', date: `${sampleDMY(0)} 10:24`, note: 'Added priority and due date table' },
  { code: 'TPL-SMS-002', version: 2, changedBy: 'Sara Ali', date: `${sampleDMY(0)} 09:10`, note: 'Shortened message to one SMS segment' },
  { code: 'TPL-APP-003', version: 4, changedBy: 'Demo Admin', date: `${sampleDMY(-1)} 18:42`, note: 'Included request type' },
  { code: 'TPL-EMAIL-004', version: 2, changedBy: 'Rohan Desai', date: `${sampleDMY(-1)} 16:15`, note: 'Changed subject wording' },
  { code: 'TPL-EMAIL-001', version: 2, changedBy: 'Sara Ali', date: `${sampleDMY(-15)} 14:02`, note: 'New Asset360 header banner' },
  { code: 'TPL-APP-003', version: 3, changedBy: 'Rohan Desai', date: `${sampleDMY(-19)} 11:30`, note: 'Added request number' },
  { code: 'TPL-EMAIL-001', version: 1, changedBy: 'Demo Admin', date: `${sampleDMY(-56)} 09:00`, note: 'Initial version' }
], []);

export const FONTS = ['Segoe UI', 'Arial', 'Georgia', 'Verdana'];
export const FONT_SIZES = [12, 14, 16, 18];
export const CSV_SAMPLE = 'Template Name,Channel,Category,Subject,Message,Status\nWork Order Closed,Email,Maintenance,Work Order {{WO_No}} closed,Work order {{WO_No}} has been closed.,Draft';
