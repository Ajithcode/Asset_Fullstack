/** Production output records for WIP jobs. */
export type ProductionStatus = 'Completed' | 'In Progress' | 'At Risk' | 'Planned' | 'On Hold' | 'Cancelled';

export interface TrendPoint {
  day: string;
  planned: number;
  actual: number;
}

export interface ResourceUse {
  resource: string;
  planned: number;
  actual: number;
}

export interface MaterialUse {
  material: string;
  planned: number;
  used: number;
  uom: string;
}

export interface RejectEntry {
  at: string;
  reason: string;
  qty: number;
  by: string;
}

export interface Production {
  id: string;
  job: string;
  product: string;
  process: string;
  line: string;
  planned: number;
  /** Good (accepted) units */
  actual: number;
  rejects: number;
  status: ProductionStatus;
  /** Local date-time yyyy-MM-ddTHH:mm; end empty while running */
  start: string;
  end: string;
  expectedEnd: string;
  owner: string;
  unit: string;
  trend: TrendPoint[];
  resources: ResourceUse[];
  materials: MaterialUse[];
  rejectLog: RejectEntry[];
  oee: { availability: number; performance: number; quality: number };
  cost: { material: number; labor: number; overhead: number };
  attachments: string[];
  history: { at: string; by: string; text: string }[];
}
