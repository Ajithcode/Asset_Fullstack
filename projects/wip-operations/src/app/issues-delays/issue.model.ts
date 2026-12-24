/** Issues and job delays raised against WIP and operations work. */
export type IssueStatus = 'Open' | 'Assigned' | 'In Progress' | 'Resolved' | 'Closed';
export type IssuePriority = 'Critical' | 'High' | 'Medium' | 'Low';
export type ActionStatus = 'Completed' | 'In Progress' | 'Pending';
export type SlaState = 'On Track' | 'At Risk' | 'Breached';

export interface ActionItem {
  /** Item number on the issue (API key) */
  no?: number;
  item: string;
  owner: string;
  /** Local date-time yyyy-MM-ddTHH:mm */
  target: string;
  status: ActionStatus;
}

export interface Issue {
  id: string;
  title: string;
  type: string;
  source: string;
  job: string;
  jobTitle: string;
  asset: string;
  assetName: string;
  location: string;
  priority: IssuePriority;
  /** Estimated delay in hours */
  delay: number;
  status: IssueStatus;
  slaDue: string;
  reportedBy: string;
  reportedOn: string;
  description: string;
  productionImpact: string;
  revisedCompletion: string;
  costImpact: number;
  rootCause: string;
  /** Time each workflow step was reached; empty if not yet */
  steps: { status: IssueStatus; at: string; reached?: boolean }[];
  actions: ActionItem[];
  slaTargetHrs: number;
  elapsedHrs: number;
  attachments: string[];
  history: { at: string; by: string; text: string }[];
}
