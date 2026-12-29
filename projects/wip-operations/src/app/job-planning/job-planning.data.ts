/**
 * Planning data for Job Planning & Scheduling. Lists start empty until the planning API is wired up.
 * Jobs and work centers come from ../shared/wip-reference.data; this file only adds what planning needs on top:
 * daily capacity, scheduled bars, reservable resources (Assets / People360) and permits (Permit & Compliance).
 */
import { DataSource, WIP_JOBS } from '../shared/wip-reference.data';

export type BarStatus = 'Scheduled' | 'Not Started' | 'In Progress' | 'On Hold' | 'Blocked' | 'Completed' | 'Cancelled';

export interface PlanJob {
  code: string;
  name: string;
  workCenter: string;
  /** EXT when the job came from ERP / MES / WMS, FE when planned here */
  source: Extract<DataSource, 'FE' | 'EXT'>;
  extRef: string;
}

export interface PlanBar {
  id: string;
  jobCode: string;
  workCenter: string;
  /** ISO local start, e.g. 2026-11-18T06:00 */
  start: string;
  /** Duration in hours */
  dur: number;
  status: BarStatus;
  resources: string[];
  /** Predecessor job code (finish-to-start), '' when none */
  pred: string;
  /** Permit-to-work required for the job, '' when none */
  permit: string;
  source: Extract<DataSource, 'FE' | 'EXT'>;
  /** External order ref and remarks of the bar (kept when the bar is edited) */
  extRef?: string;
  remarks?: string;
}

export interface ResourceBlock {
  /** Resource block id from the API */
  id?: string;
  from: string;
  to: string;
  reason: 'Leave' | 'Maintenance';
  ref: string;
}

export interface PlanResource {
  id: string;
  name: string;
  kind: 'Asset' | 'Operator';
  /** Asset ID (Assets) or Employee ID (People360 / HRMS) */
  ref: string;
  role: string;
  blocks: ResourceBlock[];
}

export interface PlanPermit {
  id: string;
  title: string;
  validFrom: string;
  validTo: string;
}

/** Planning week shown on the screen (Mon–Sun, the current week) and "now", as local ISO strings. */
const pad = (n: number) => String(n).padStart(2, '0');
const ymd = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const NOW = new Date();
const MONDAY = new Date(NOW.getFullYear(), NOW.getMonth(), NOW.getDate() - ((NOW.getDay() + 6) % 7));
export const WEEK_START = ymd(MONDAY);
export const PLAN_NOW = `${ymd(NOW)}T${pad(NOW.getHours())}:${pad(NOW.getMinutes())}`;

/** Available hours per day (2 × 8 h shifts unless stated) */
export const WC_CAPACITY: Record<string, number> = {};

export const PLAN_JOBS: PlanJob[] = WIP_JOBS.map((j): PlanJob => ({ code: j.code, name: j.name, workCenter: j.workCenter, source: j.externalRef ? 'EXT' : 'FE', extRef: j.externalRef }));

export const PLAN_RESOURCES: PlanResource[] = [];

export const PLAN_PERMITS: PlanPermit[] = [];

export const PLAN_BARS: PlanBar[] = [];
