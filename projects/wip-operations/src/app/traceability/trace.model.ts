/** End-to-end traceability of batches: lineage, production history and outputs. */
export type TraceStatus = 'Complete' | 'Partial' | 'Exception';
export type TraceType = 'Batch Trace' | 'Lot Trace' | 'Serial Trace' | 'Material Trace';

export interface FlowStep {
  label: string;
  sub: string;
  done: boolean;
}

export interface BomLine {
  material: string;
  lot: string;
  qty: number;
  uom: string;
}

export interface TraceEvent {
  stage: string;
  /** Local date-time yyyy-MM-ddTHH:mm */
  at: string;
  by: string;
}

export interface TraceDoc {
  /** Document id from the API (used to remove it) */
  id?: string;
  name: string;
  url?: string | null;
}

/** A logged exception of the trace (open until resolved). */
export interface TraceExceptionItem {
  sequence: number;
  description: string;
  raisedBy: string;
  raisedAt: string;
  resolvedBy: string;
  resolvedAt: string;
  resolution: string;
}

/** A dispatch of (part of) the batch to a customer / site. */
export interface TraceDispatchItem {
  ref: string;
  name: string;
  qty: number;
  at: string;
  by: string;
}

export interface TraceLink {
  ref: string;
  name: string;
  detail: string;
}

export interface QualityCheck {
  name: string;
  result: 'Pass' | 'Fail' | 'Pending';
  at: string;
  by: string;
}

export interface Coverage {
  materials: boolean;
  process: boolean;
  quality: boolean;
  output: boolean;
  documents: boolean;
}

export interface Trace {
  id: string;
  type: TraceType;
  batch: string;
  product: string;
  job: string;
  process: string;
  qty: number;
  unit: string;
  status: TraceStatus;
  createdOn: string;
  productionDate: string;
  serial: string;
  createdBy: string;
  flow: FlowStep[];
  bom: BomLine[];
  events: TraceEvent[];
  docs: TraceDoc[];
  forward: TraceLink[];
  backward: TraceLink[];
  quality: QualityCheck[];
  coverage: Coverage;
  exceptions?: TraceExceptionItem[];
  dispatches?: TraceDispatchItem[];
}
