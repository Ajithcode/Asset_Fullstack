/**
 * Sample planning data for Job Planning & Scheduling (until the planning API is wired up).
 * Jobs and work centers come from ../shared/wip-reference.data; this file only adds what planning needs on top:
 * daily capacity, scheduled bars, reservable resources (Assets / People360) and permits (Permit & Compliance).
 */
import { DataSource, WIP_JOBS, WipJobStatus } from '../shared/wip-reference.data';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

export type BarStatus = Extract<WipJobStatus, 'Scheduled' | 'Not Started' | 'In Progress' | 'On Hold' | 'Blocked' | 'Completed'>;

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
}

export interface ResourceBlock {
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

/** Planning week shown on the screen (Mon–Sun) and the simulated "now". */
export const WEEK_START = rd('2026-11-16');
export const PLAN_NOW = rd('2026-11-18T08:41');

/** Available hours per day (2 × 8 h shifts unless stated) */
export const WC_CAPACITY: Record<string, number> = {
  'WC-ASM-01': 16,
  'WC-LINE-A': 16,
  'WC-MIX-01': 24,
  'WC-QC-01': 10,
  'WC-WH-01': 12,
  'WC-PKG-01': 16
};

export const PLAN_JOBS: PlanJob[] = mockOnly(() => [
  ...WIP_JOBS.map((j): PlanJob => ({ code: j.code, name: j.name, workCenter: j.workCenter, source: j.externalRef ? 'EXT' : 'FE', extRef: j.externalRef })),
  { code: 'JO-000786', name: 'PCB Assembly – Batch B28', workCenter: 'WC-ASM-01', source: 'EXT', extRef: 'MES-PO-55121' },
  { code: 'JO-000787', name: 'Quality Inspection – Batch B28', workCenter: 'WC-QC-01', source: 'FE', extRef: '' },
  { code: 'JO-000788', name: 'Packaging & Dispatch – Lot B27', workCenter: 'WC-PKG-01', source: 'EXT', extRef: 'ERP-SO-30022' },
  { code: 'JO-000789', name: 'Line A Preventive Clean-down', workCenter: 'WC-LINE-A', source: 'FE', extRef: '' }
], []);

export const PLAN_RESOURCES: PlanResource[] = mockOnly(() => [
  { id: 'Forklift-01', name: 'Forklift-01', kind: 'Asset', ref: 'AST-0012', role: 'Material handling', blocks: [{ from: rd('2026-11-19T08:00'), to: rd('2026-11-19T14:00'), reason: 'Maintenance', ref: 'PM WO-4471' }] },
  { id: 'SMT-PNP-01', name: 'Pick & Place Machine 01', kind: 'Asset', ref: 'AST-SMT-0012', role: 'SMT placement', blocks: [] },
  { id: 'MIX-02', name: 'Mixer 2', kind: 'Asset', ref: 'AST-MIX-0002', role: 'Mixing', blocks: [] },
  { id: 'TST-ICT-02', name: 'In-Circuit Tester 02', kind: 'Asset', ref: 'AST-TST-0022', role: 'Electrical test', blocks: [] },
  { id: 'EMP-1042', name: 'Aarav Mehta', kind: 'Operator', ref: 'EMP-1042', role: 'Assembly Lead', blocks: [] },
  { id: 'EMP-1077', name: 'Meera Iyer', kind: 'Operator', ref: 'EMP-1077', role: 'Packing Operator', blocks: [{ from: rd('2026-11-20T00:00'), to: rd('2026-11-21T00:00'), reason: 'Leave', ref: 'Annual leave LV-2291' }] },
  { id: 'EMP-1103', name: 'Ravi Menon', kind: 'Operator', ref: 'EMP-1103', role: 'QC Inspector', blocks: [] },
  { id: 'EMP-1120', name: 'Vikram Joshi', kind: 'Operator', ref: 'EMP-1120', role: 'Forklift Operator', blocks: [] },
  { id: 'EMP-1135', name: 'Maya Das', kind: 'Operator', ref: 'EMP-1135', role: 'Process Operator', blocks: [] }
], []);

export const PLAN_PERMITS: PlanPermit[] = mockOnly(() => [
  { id: 'PTW-2211', title: 'LOTO – Conveyor Line A', validFrom: rd('2026-11-18T06:00'), validTo: rd('2026-11-18T12:00') },
  { id: 'PTW-2215', title: 'Hot Work – Mixer 2', validFrom: rd('2026-11-17T06:00'), validTo: rd('2026-11-19T06:00') },
  { id: 'PTW-2230', title: 'Confined Space – Line A pit', validFrom: rd('2026-11-19T06:00'), validTo: rd('2026-11-19T18:00') }
], []);

export const PLAN_BARS: PlanBar[] = mockOnly(() => [
  { id: 'SB-001', jobCode: 'JO-000781', workCenter: 'WC-WH-01', start: rd('2026-11-16T08:00'), dur: 6, status: 'Completed', resources: ['Forklift-01', 'EMP-1120'], pred: '', permit: '', source: 'EXT' },
  { id: 'SB-002', jobCode: 'JO-000780', workCenter: 'WC-PKG-01', start: rd('2026-11-16T10:00'), dur: 10, status: 'Completed', resources: ['EMP-1077'], pred: '', permit: '', source: 'EXT' },
  { id: 'SB-003', jobCode: 'JO-000783', workCenter: 'WC-MIX-01', start: rd('2026-11-17T06:00'), dur: 30, status: 'In Progress', resources: ['MIX-02', 'EMP-1135'], pred: '', permit: 'PTW-2215', source: 'EXT' },
  { id: 'SB-004', jobCode: 'JO-000782', workCenter: 'WC-QC-01', start: rd('2026-11-18T10:00'), dur: 6, status: 'Not Started', resources: ['EMP-1103'], pred: 'JO-000783', permit: '', source: 'FE' },
  { id: 'SB-005', jobCode: 'JO-000785', workCenter: 'WC-ASM-01', start: rd('2026-11-18T06:00'), dur: 12, status: 'In Progress', resources: ['SMT-PNP-01', 'EMP-1042'], pred: '', permit: '', source: 'EXT' },
  { id: 'SB-006', jobCode: 'JO-000786', workCenter: 'WC-ASM-01', start: rd('2026-11-18T14:00'), dur: 8, status: 'Scheduled', resources: ['SMT-PNP-01'], pred: '', permit: '', source: 'EXT' },
  { id: 'SB-007', jobCode: 'JO-000784', workCenter: 'WC-LINE-A', start: rd('2026-11-18T07:00'), dur: 9, status: 'In Progress', resources: ['Forklift-01', 'EMP-1120'], pred: '', permit: 'PTW-2211', source: 'EXT' },
  { id: 'SB-008', jobCode: 'JO-000787', workCenter: 'WC-QC-01', start: rd('2026-11-19T09:00'), dur: 5, status: 'Scheduled', resources: ['EMP-1103', 'TST-ICT-02'], pred: 'JO-000786', permit: '', source: 'FE' },
  { id: 'SB-009', jobCode: 'JO-000789', workCenter: 'WC-LINE-A', start: rd('2026-11-19T08:00'), dur: 6, status: 'Scheduled', resources: ['Forklift-01'], pred: '', permit: 'PTW-2230', source: 'FE' },
  { id: 'SB-010', jobCode: 'JO-000788', workCenter: 'WC-PKG-01', start: rd('2026-11-20T08:00'), dur: 8, status: 'Scheduled', resources: ['EMP-1077'], pred: 'JO-000787', permit: '', source: 'EXT' }
], []);
