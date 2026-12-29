/** Material consumption records posted against job orders. */

export type ConsumptionStatus = 'Posted' | 'Pending' | 'Rejected';
export type IssueType = 'Against Job' | 'Against Work Order' | 'Against Task' | 'Production Order';

export interface ConsumptionLine {
  code: string;
  description: string;
  uom: string;
  plannedQty: number;
  consumedQty: number;
  unitCost: number;
  batch: string;
  inventoryAfter: number;
  remarks: string;
}

export interface ConsumptionRecord {
  /** Server id of the consumption record. */
  id?: string;
  /** Server id of the job order (for the job-level material calls). */
  jobId?: string;
  /** Server id of the linked asset. */
  assetId?: string;
  ref: string;
  jobCode: string;
  jobName: string;
  process: string;
  stage: string;
  linkedAsset: string;
  location: string;
  /** Local date-time yyyy-MM-ddTHH:mm. */
  consumedAt: string;
  consumedBy: string;
  issueType: IssueType;
  remarks: string;
  status: ConsumptionStatus;
  product: string;
  plannedQty: string;
  /** Planned material cost (INR); variance is measured against it. */
  plannedCost: number;
  lines: ConsumptionLine[];
  /** Requested, Approved, Issued, Posted timestamps ('' = not reached). */
  workflow: [string, string, string, string];
}
