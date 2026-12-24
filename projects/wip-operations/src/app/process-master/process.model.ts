export type ProcessStatus = 'Active' | 'Draft' | 'Inactive';
export type StageType = 'Activity' | 'Operation' | 'Inspection' | 'Recording' | 'Closure';
export type RoutingMode = 'Automatic' | 'Conditional' | 'Approval Based';

export interface ProcessRecord {
  /** API record id (set once loaded from /api/process-masters) */
  id?: string;
  code: string;
  name: string;
  category: string;
  operationType: string;
  assetType: string;
  description: string;
  estHours: number;
  slaHours: number;
  version: string;
  status: ProcessStatus;
  priority: string;
  recurrence: string;
  stageBased: boolean;
  enforceTasks: boolean;
  autoCreateJob: boolean;
  requireMaterial: boolean;
  captureOutput: boolean;
  requireQc: boolean;
  applicability: Record<string, boolean>;
  tags: string[];
  totalTasks: number;
  approvalLevels: number;
  /** Stage count from the API (falls back to the local stage list) */
  stageCount?: number;
}

export interface StageRecord {
  processCode: string;
  no: string;
  name: string;
  type: StageType;
  sequence: number;
  duration: string;
  entry: string;
  exit: string;
  nextStage: string;
  routingMode: RoutingMode;
  routingNote: string;
  status: 'Active' | 'Inactive';
  ownerRole: string;
  description: string;
  tags: string[];
  entryCriteria: string[];
  exitCriteria: string[];
  slaTarget: string;
  escalation1: string;
  escalation2: string;
}
