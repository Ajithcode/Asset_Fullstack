/** Reusable job definition listed on the Job Master (Template) page. */

export type TemplateStatus = 'Active' | 'Draft' | 'Inactive';
export type JobType = 'Standard' | 'WIP' | 'Service' | 'Inspection';
export type Priority = 'Low' | 'Medium' | 'High' | 'Critical';
export type Recurrence = 'Non-Recurring' | 'Daily' | 'Weekly' | 'Monthly';

export interface JobTemplate {
  code: string;
  name: string;
  category: string;
  operationType: string;
  linkedAssetType: string;
  jobType: JobType;
  description: string;
  tags: string[];
  estHours: number;
  slaHours: number;
  priority: Priority;
  recurrence: Recurrence;
  /** yyyy-MM-dd, '' when open-ended */
  effectiveFrom: string;
  effectiveTo: string;
  version: string;
  status: TemplateStatus;
  useAsWorkOrder: boolean;
  allowAdHoc: boolean;
  captureActuals: boolean;
  tasksCount: number;
  resourcesCount: number;
  materialsCount: number;
  approvalLevels: number;
  lastUpdated: string;
  lastUpdatedBy: string;
}
