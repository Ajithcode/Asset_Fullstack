import { Priority, RecStatus, RecType } from '../iee-data';

/** Design headline figures minus the seeded rows, so the KPIs add up to the design values and move with page edits */
export const INCIDENT_KPI_BASE = { total: 2410, open: 433, inProgress: 310, overdue: 68, resolved: 1548 };
export const AVG_RESOLUTION = '6.8 hrs';

export type IncidentTab = RecType | 'All' | 'sla' | 'reports';
export type DetailTab = 'summary' | 'workflow' | 'sla' | 'attachments';

export const DETAIL_TABS: { key: DetailTab; label: string }[] = [
  { key: 'summary', label: 'Summary' },
  { key: 'workflow', label: 'Workflow' },
  { key: 'sla', label: 'SLA & Escalation' },
  { key: 'attachments', label: 'Attachments' }
];

/** Status path shown on the Workflow tab */
export const WORKFLOW_STEPS: RecStatus[] = ['Open', 'In Progress', 'Pending Action', 'Resolved', 'Closed'];

/** SLA targets (hours) by priority, used for new records and the SLA tab */
export const SLA_HOURS: Record<Priority, number> = { Critical: 2, High: 4, Medium: 8, Low: 48 };

/** Escalation matrix shown on the SLA & Escalation tabs */
export const ESCALATION_LEVELS = [
  { level: 'L1', when: 'At creation', notify: 'Assigned technician' },
  { level: 'L2', when: '< 2 h to SLA', notify: 'Maintenance supervisor' },
  { level: 'L3', when: 'SLA breached', notify: 'Maintenance manager & asset owner' }
];

export interface IncidentForm {
  type: RecType | '';
  title: string;
  category: string;
  priority: Priority | '';
  status: RecStatus;
  asset: string;
  location: string;
  assignee: string;
  description: string;
}

export const EMPTY_FORM: IncidentForm = {
  type: '', title: '', category: '', priority: '', status: 'Open', asset: '', location: '', assignee: '', description: ''
};
