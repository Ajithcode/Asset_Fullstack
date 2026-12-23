export type TaskStatus = 'Active' | 'Draft' | 'Inactive';
export type Criticality = 'Low' | 'Medium' | 'High';

/** A reusable task definition used by Job Templates, Processes and Checklists. */
export interface TaskRecord {
  /** API record id (set once saved) */
  id?: string;
  code: string;
  name: string;
  category: string;
  taskType: string;
  assetType: string;
  criticality: Criticality;
  status: TaskStatus;
  description: string;
  tags: string[];
  /** Estimated time in hours. */
  estHours: number;
  frequency: string;
  skill: string;
  teamSize: number;
  requiresDowntime: boolean;
  captureOutput: boolean;
  requirePhoto: boolean;
  requireApproval: boolean;
  checklistTemplate: string;
  referenceDoc: string;
  workAid: string;
  /** SLA target in hours. */
  slaHours: number;
  escalation1: string;
  escalation2: string;
  instructions: string[];
  ppe: string[];
  permitRequired: boolean;
  updatedOn: string;
  updatedBy: string;
}
