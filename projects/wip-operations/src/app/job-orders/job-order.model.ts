/** One execution of a job template, listed on the Job Order (Instance) page. */

/** Lifecycle statuses from the API; Overdue is shown while an open order is past its due date. */
export type OrderStatus = 'Not Started' | 'In Progress' | 'On Hold' | 'Completed' | 'Cancelled' | 'Overdue';
export type Priority = 'Low' | 'Medium' | 'High' | 'Critical';

export interface JobOrder {
  code: string;
  name: string;
  templateCode: string;
  templateName: string;
  operationType: string;
  category: string;
  assetCode: string;
  assetName: string;
  location: string;
  priority: Priority;
  /** Local date-time yyyy-MM-ddTHH:mm */
  plannedStart: string;
  plannedEnd: string;
  actualStart: string;
  actualEnd: string;
  progress: number;
  status: OrderStatus;
  description: string;
  estHours: number;
  elapsedHours: number;
  slaHours: number;
  tasksDone: number;
  tasksTotal: number;
  tasksInProgress: number;
  tasksNotStarted: number;
  issues: number;
  team: string;
  assignedTo: string;
  supportingTeam: string;
  resources: string;
  materials: string;
  tools: string;
  workOrder: string;
  linkedIssue: string;
  estCost: number;
  actualCost: number;
  remarks: string;
  /** Timeline stage reached: 0 Created .. 4 Completed */
  stage: number;
  createdAt: string;
  assignedAt: string;
}
