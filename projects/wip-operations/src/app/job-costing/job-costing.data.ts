/**
 * Job Costing types and configuration. Cost records come from the WIP costing API.
 * Jobs, templates and work centers come from ../shared/wip-reference.data; this file only holds the cost lines.
 * Standards are per unit of the job's UoM, so the estimate for the job = standard x planned qty and the
 * standard for work done = standard x equivalent units (planned qty x % complete).
 */
import { DataSource } from '../shared/wip-reference.data';

export type CostElement = 'Material' | 'Labour' | 'Machine' | 'Overhead' | 'Rework & Scrap';
export type CostStatus = 'Open' | 'Locked' | 'Posted';

export const COST_ELEMENTS: CostElement[] = ['Material', 'Labour', 'Machine', 'Overhead', 'Rework & Scrap'];

/** Where each element's actuals come from (shown as data-source tags) */
export const ELEMENT_SOURCE: Record<CostElement, DataSource[]> = {
  Material: ['CM', 'EXT'],
  Labour: ['FE', 'FD'],
  Machine: ['FD', 'CM'],
  Overhead: ['BE'],
  'Rework & Scrap': ['FE', 'BE']
};

/** Material issued to the job (from Material Consumption / ERP goods issue) */
export interface MaterialLine {
  item: string;
  desc: string;
  uom: string;
  stage: string;
  /** Standard qty per unit of output (BOM) */
  perUnit: number;
  stdPrice: number;
  actQty: number;
  actPrice: number;
}

/** Labour booked to the job (Operator Console / time clock) */
export interface LabourLine {
  operator: string;
  role: string;
  stage: string;
  /** Standard hours per unit of output (routing) */
  perUnit: number;
  stdRate: number;
  hours: number;
  rate: number;
}

/** Machine / asset run hours (IoT runtime) x hourly rate (Asset Master) */
export interface MachineLine {
  assetId: string;
  name: string;
  stage: string;
  perUnit: number;
  stdRate: number;
  hours: number;
  rate: number;
}

export interface QualityLoss {
  kind: 'Rework' | 'Scrap';
  ref: string;
  stage: string;
  qty: number;
  cost: number;
  reason: string;
}

export interface OverheadRule {
  basis: 'Labour hours' | 'Machine hours';
  /** INR per basis hour */
  stdRate: number;
  rate: number;
  pool: string;
}

export interface JobCost {
  jobCode: string;
  period: string;
  completedQty: number;
  pctComplete: number;
  /** Allowance for rework & scrap in the estimate */
  qualityAllowance: number;
  /** Open purchase orders / reservations still to be received (ERP) */
  committed: number;
  start: string;
  plannedDays: number;
  /** Relative spend per worked day, for the cost trend */
  daily: number[];
  status: CostStatus;
  lastCalc: string;
  erpDoc: string;
  materials: MaterialLine[];
  labour: LabourLine[];
  machines: MachineLine[];
  losses: QualityLoss[];
  overhead: OverheadRule;
}

/** Job cost records; empty until the WIP costing API is connected. */
export const JOB_COSTS: JobCost[] = [];
