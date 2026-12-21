/** Progress tracking for a job order, shown on the Progress Log page. */

export type LogStatus = 'On Track' | 'In Progress' | 'At Risk' | 'Delayed' | 'Completed';

export interface ProgressEntry {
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
  kind: 'photo' | 'video';
  label: string;
}

export interface ProgressJob {
  code: string;
  title: string;
  process: string;
  asset: string;
  location: string;
  owner: string;
  /** Index into the stage list of the stage currently running */
  stage: number;
  /** Completion % of each stage */
  stagePct: number[];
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
