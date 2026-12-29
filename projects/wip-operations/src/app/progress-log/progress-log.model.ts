/** Progress tracking for a job order, shown on the Progress Log page. */

export type LogStatus = 'Not Started' | 'On Track' | 'In Progress' | 'At Risk' | 'Delayed' | 'On Hold' | 'Completed';

export type StageState = 'done' | 'now' | 'todo';

export interface ProgressEntry {
  /** Server id of the update */
  id?: string;
  /** Status the update reported */
  status?: string;
  /** User / System / Device; System and Device rows are read-only history */
  source?: string;
  /** Local date-time yyyy-MM-ddTHH:mm */
  at: string;
  stage: string;
  task: string;
  progress: number;
  remarks: string;
  /** Initials of the person who logged it */
  by: string;
}

export interface Evidence {
  kind: 'photo' | 'video' | 'document';
  label: string;
}

export interface ProgressJob {
  /** Job order id (Mongo id) */
  uid: string;
  code: string;
  title: string;
  process: string;
  asset: string;
  /** Server id of the linked asset */
  assetId?: string;
  location: string;
  owner: string;
  /** Index into stageNames of the stage currently running */
  stage: number;
  /** Name of the stage currently running */
  stageName: string;
  /** The job's stages (from its process, or the master stage list) */
  stageNames: string[];
  /** Completion % of each stage */
  stagePct: number[];
  /** done / now / todo of each stage */
  stageStates: StageState[];
  plannedStart: string;
  plannedEnd: string;
  progress: number;
  status: LogStatus;
  lastUpdate: string;
  tasksDone: number;
  tasksInProgress: number;
  tasksPending: number;
  entries: ProgressEntry[];
  evidence: Evidence[];
}
