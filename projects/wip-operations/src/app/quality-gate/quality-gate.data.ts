/**
 * Data types for Quality Gate & Rework. Lists start empty until the WIP quality API is wired up.
 * Jobs, work centers and WIP items come from ../shared/wip-reference.data and are referred to by ID.
 */
import { DataSource, QualityStatus } from '../shared/wip-reference.data';

export type GateResult = 'Pending' | 'Pass' | 'Fail' | 'Hold' | 'Conditional Pass';
export type Decision = Exclude<GateResult, 'Pending'>;
export type NcrSeverity = 'Minor' | 'Major' | 'Critical';
export type RootCause = 'Man' | 'Machine' | 'Method' | 'Material' | 'Measurement' | 'Environment';
export type Disposition = 'Rework' | 'Scrap' | 'Use-as-is' | 'Return to supplier';
export type ReworkStatus = 'Open' | 'In Progress' | 'Awaiting Re-inspection' | 'Closed' | 'Escalated';
export type ReinspectResult = 'Pending' | 'Pass' | 'Fail' | 'N/A';
export type VisualResult = '' | 'Pass' | 'Fail';

/** Current time as "YYYY-MM-DDTHH:MM" (local), used to measure dwell at a gate. */
const pad = (n: number) => String(n).padStart(2, '0');
const NOW = new Date();
export const QG_NOW = `${NOW.getFullYear()}-${pad(NOW.getMonth() + 1)}-${pad(NOW.getDate())}T${pad(NOW.getHours())}:${pad(NOW.getMinutes())}`;

/** Quality gate (inspection checkpoint) on a process stage */
export interface GateDef {
  /** Server id */
  uid?: string;
  code: string;
  name: string;
  stage: string;
  station: string;
  workCenter: string;
  /** Rework route used when a failed item is dispositioned to Rework */
  reworkRoute: string[];
  /** Checklist as stored on the gate (GateCheck); sent back in full on edit */
  checklist?: GateCheckInput[];
}

/** GateCheckInput of POST / PUT /api/quality-gates/gates */
export interface GateCheckInput {
  parameter: string;
  spec: string;
  kind: 'Numeric' | 'Visual';
  min: number | null;
  max: number | null;
  unit: string;
  source: string;
  defectCode: string;
}

export const GATES: GateDef[] = [];

/** One checklist parameter. Numeric parameters are auto-evaluated against min / max; visual ones are judged by the inspector. */
export interface CheckDef {
  param: string;
  spec: string;
  kind: 'num' | 'visual';
  min: number | null;
  max: number | null;
  unit: string;
  /** Who supplies the measured value: FD = test rig / gauge, FE = inspector */
  src: DataSource;
  /** Defect code suggested for the NCR when this check fails */
  defect: string;
}

export interface Check extends CheckDef {
  measured: string;
  visual: VisualResult;
}

export const GATE_CHECKS: Record<string, CheckDef[]> = {};

export interface DefectCode {
  /** Server id */
  uid?: string;
  code: string;
  name: string;
  category?: string;
  /** NCRs in the last 30 days (history from the QMS) */
  history: number;
}

export const DEFECT_CODES: DefectCode[] = [];

/** First-pass history per gate (last 30 days) */
export const GATE_HISTORY: Record<string, { inspected: number; firstPass: number; failed: number }> = {};

export interface GateInspection {
  id: string;
  gate: string;
  jobCode: string;
  itemId: string;
  product: string;
  qty: number;
  uom: string;
  inspector: string;
  /** Arrival at the gate, from IoT & Tracking (FD) */
  arrived: string;
  result: GateResult;
  quality: QualityStatus;
  remarks: string;
  decidedAt: string;
  ncr: string;
  evidence: string[];
  checks: Check[];
}

export const INSPECTIONS: GateInspection[] = [];

export interface Ncr {
  /** Server id */
  uid?: string;
  id: string;
  inspection: string;
  itemId: string;
  gate: string;
  defect: string;
  severity: NcrSeverity;
  rootCause: RootCause;
  disposition: Disposition;
  qty: number;
  uom: string;
  status: 'Open' | 'Closed';
  raised: string;
}

export const NCRS: Ncr[] = [];

export interface ReworkOrder {
  id: string;
  itemId: string;
  jobCode: string;
  ncr: string;
  gate: string;
  reason: string;
  steps: string[];
  /** Index of the current route step (steps.length = route finished) */
  step: number;
  workCenter: string;
  status: ReworkStatus;
  reinspect: ReinspectResult;
  /** How many times the item has been sent to rework */
  count: number;
}

export const REWORK_ORDERS: ReworkOrder[] = [];
