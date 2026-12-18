/**
 * Sample cost data for Job Costing (until the WIP costing API is wired up).
 * Jobs, templates and work centers come from ../shared/wip-reference.data; this file only holds the cost lines.
 * Standards are per unit of the job's UoM, so the estimate for the job = standard x planned qty and the
 * standard for work done = standard x equivalent units (planned qty x % complete).
 */
import { DataSource } from '../shared/wip-reference.data';
import { rd, rdm } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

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

export const JOB_COSTS: JobCost[] = mockOnly(() => [
  {
    jobCode: 'JO-000785', period: 'Nov 2026', completedQty: 58, pctComplete: 62, qualityAllowance: 250, committed: 3150,
    start: rd('2026-11-12'), plannedDays: 9, daily: [0.8, 1.1, 1.2, 1, 1.3, 0.9, 1.1], status: 'Open', lastCalc: rdm('18-Nov-2026 08:30'), erpDoc: '',
    materials: [
      { item: 'PCB-BARE-220', desc: 'Bare PCB rev C', uom: 'pcs', stage: 'STG-01 Kitting', perUnit: 1, stdPrice: 42, actQty: 66, actPrice: 43.5 },
      { item: 'IC-MCU-32F4', desc: 'Microcontroller 32-bit', uom: 'pcs', stage: 'STG-01 Kitting', perUnit: 1, stdPrice: 58, actQty: 63, actPrice: 61.2 },
      { item: 'CMP-PASS-KIT', desc: 'Passive component kit', uom: 'kit', stage: 'STG-01 Kitting', perUnit: 1, stdPrice: 18, actQty: 64, actPrice: 18 },
      { item: 'CON-HDR-40', desc: '40-pin header', uom: 'pcs', stage: 'STG-02 Assembly', perUnit: 2, stdPrice: 4.2, actQty: 126, actPrice: 4.5 },
      { item: 'SLD-PASTE-500', desc: 'Solder paste SAC305', uom: 'g', stage: 'STG-02 Assembly', perUnit: 15, stdPrice: 0.12, actQty: 1010, actPrice: 0.12 },
      { item: 'ENC-ABS-220', desc: 'ABS enclosure', uom: 'pcs', stage: 'STG-05 Packing', perUnit: 1, stdPrice: 9.5, actQty: 62, actPrice: 9.1 }
    ],
    labour: [
      { operator: 'Aarav Mehta', role: 'Kitting operator', stage: 'STG-01 Kitting', perUnit: 0.1, stdRate: 55, hours: 6.8, rate: 55 },
      { operator: 'Ravi Menon', role: 'Assembler (overtime)', stage: 'STG-02 Assembly', perUnit: 0.35, stdRate: 65, hours: 24.5, rate: 68 },
      { operator: 'Sara Ali', role: 'Assembler', stage: 'STG-02 Assembly', perUnit: 0.15, stdRate: 65, hours: 10.2, rate: 65 },
      { operator: 'Kabir Shah', role: 'Test technician', stage: 'STG-03 Functional Test', perUnit: 0.12, stdRate: 75, hours: 8.9, rate: 75 },
      { operator: 'Fatima Noor', role: 'QC inspector', stage: 'STG-04 Quality Inspection', perUnit: 0.08, stdRate: 70, hours: 5.6, rate: 70 },
      { operator: 'Imran Sheikh', role: 'Packer', stage: 'STG-05 Packing', perUnit: 0.05, stdRate: 50, hours: 2.9, rate: 50 }
    ],
    machines: [
      { assetId: 'SMT-PNP-02', name: 'SMT pick & place', stage: 'STG-02 Assembly', perUnit: 0.06, stdRate: 180, hours: 4.1, rate: 180 },
      { assetId: 'RFL-OVN-01', name: 'Reflow oven', stage: 'STG-02 Assembly', perUnit: 0.05, stdRate: 140, hours: 3.4, rate: 152 },
      { assetId: 'AOI-CAM-01', name: 'AOI inspection', stage: 'STG-03 Functional Test', perUnit: 0.04, stdRate: 120, hours: 2.9, rate: 120 },
      { assetId: 'ICT-FIX-03', name: 'In-circuit tester', stage: 'STG-03 Functional Test', perUnit: 0.05, stdRate: 110, hours: 3.6, rate: 110 }
    ],
    losses: [
      { kind: 'Rework', ref: 'WIP-B27-0049', stage: 'STG-04 Quality Inspection', qty: 1, cost: 46, reason: 'Solder bridge on U3 – re-reflow' },
      { kind: 'Rework', ref: 'WIP-B27-0033', stage: 'STG-03 Functional Test', qty: 1, cost: 38, reason: 'Failed ICT – connector reseated' },
      { kind: 'Scrap', ref: 'WIP-B27-0021', stage: 'STG-02 Assembly', qty: 1, cost: 196, reason: 'Lifted pad after reflow' },
      { kind: 'Scrap', ref: 'WIP-B27-0027', stage: 'STG-03 Functional Test', qty: 1, cost: 210, reason: 'MCU damaged – ESD event' }
    ],
    overhead: { basis: 'Machine hours', stdRate: 85, rate: 88, pool: 'Electronics floor (power, clean room, supervision)' }
  },
  {
    jobCode: 'JO-000784', period: 'Nov 2026', completedQty: 0, pctComplete: 90, qualityAllowance: 0, committed: 0,
    start: rd('2026-11-17'), plannedDays: 2, daily: [1.4, 0.8], status: 'Open', lastCalc: rdm('18-Nov-2026 08:30'), erpDoc: '',
    materials: [
      { item: 'BLT-CNV-1200', desc: 'Conveyor belt 1200 mm', uom: 'pcs', stage: 'STG-02 Changeover', perUnit: 1, stdPrice: 2400, actQty: 1, actPrice: 2480 },
      { item: 'GDE-RAIL-KIT', desc: 'Guide rail kit', uom: 'kit', stage: 'STG-02 Changeover', perUnit: 1, stdPrice: 650, actQty: 1, actPrice: 650 },
      { item: 'FST-KIT-M8', desc: 'Fastener kit M8', uom: 'kit', stage: 'STG-02 Changeover', perUnit: 1, stdPrice: 85, actQty: 1, actPrice: 92 }
    ],
    labour: [
      { operator: 'Khalid Saeed', role: 'Maintenance fitter', stage: 'STG-02 Changeover', perUnit: 6, stdRate: 85, hours: 7.5, rate: 85 },
      { operator: 'Vijay Kumar', role: 'Electrician', stage: 'STG-03 Calibration', perUnit: 3, stdRate: 90, hours: 2.4, rate: 90 }
    ],
    machines: [{ assetId: 'CRN-OH-01', name: 'Overhead hoist', stage: 'STG-02 Changeover', perUnit: 2, stdRate: 60, hours: 1.6, rate: 60 }],
    losses: [],
    overhead: { basis: 'Labour hours', stdRate: 40, rate: 40, pool: 'Line A maintenance overhead' }
  },
  {
    jobCode: 'JO-000783', period: 'Nov 2026', completedQty: 600, pctComplete: 45, qualityAllowance: 400, committed: 6800,
    start: rd('2026-11-14'), plannedDays: 8, daily: [1, 1.2, 0.9, 1.1, 1], status: 'Open', lastCalc: rdm('18-Nov-2026 08:30'), erpDoc: '',
    materials: [
      { item: 'RSN-BASE-E40', desc: 'Epoxy base resin', uom: 'kg', stage: 'STG-01 Charging', perUnit: 0.72, stdPrice: 9.8, actQty: 790, actPrice: 10.6 },
      { item: 'HRD-AMN-12', desc: 'Amine hardener', uom: 'kg', stage: 'STG-01 Charging', perUnit: 0.22, stdPrice: 14.5, actQty: 236, actPrice: 14.5 },
      { item: 'FIL-SIL-03', desc: 'Silica filler', uom: 'kg', stage: 'STG-02 Mixing', perUnit: 0.06, stdPrice: 3.2, actQty: 66, actPrice: 3.1 }
    ],
    labour: [
      { operator: 'Ananya Rao', role: 'Charging operator', stage: 'STG-01 Charging', perUnit: 0.002, stdRate: 55, hours: 2, rate: 55 },
      { operator: 'Rohan Desai', role: 'Mixer operator', stage: 'STG-02 Mixing', perUnit: 0.004, stdRate: 60, hours: 4.9, rate: 60 }
    ],
    machines: [
      { assetId: 'CHG-PMP-01', name: 'Charging pump', stage: 'STG-01 Charging', perUnit: 0.001, stdRate: 60, hours: 1.1, rate: 60 },
      { assetId: 'MIX-HSD-02', name: 'High-shear mixer', stage: 'STG-02 Mixing', perUnit: 0.0035, stdRate: 220, hours: 4.4, rate: 220 }
    ],
    losses: [{ kind: 'Rework', ref: 'LOT-B27-L00', stage: 'STG-02 Mixing', qty: 50, cost: 310, reason: 'Viscosity out of spec – re-mixed' }],
    overhead: { basis: 'Machine hours', stdRate: 95, rate: 95, pool: 'Process line 2 (utilities, extraction)' }
  },
  {
    jobCode: 'JO-000782', period: 'Nov 2026', completedQty: 0, pctComplete: 0, qualityAllowance: 0, committed: 840,
    start: rd('2026-11-19'), plannedDays: 2, daily: [], status: 'Open', lastCalc: rdm('18-Nov-2026 08:30'), erpDoc: '',
    materials: [{ item: 'RGT-KIT-V', desc: 'Viscosity reagent kit', uom: 'kit', stage: 'STG-Q2 Testing', perUnit: 1, stdPrice: 35, actQty: 0, actPrice: 0 }],
    labour: [{ operator: 'Fatima Noor', role: 'Lab analyst', stage: 'STG-Q2 Testing', perUnit: 0.5, stdRate: 70, hours: 0, rate: 0 }],
    machines: [{ assetId: 'VIS-RHEO-01', name: 'Rheometer', stage: 'STG-Q2 Testing', perUnit: 0.3, stdRate: 90, hours: 0, rate: 0 }],
    losses: [],
    overhead: { basis: 'Labour hours', stdRate: 45, rate: 45, pool: 'QC lab overhead' }
  },
  {
    jobCode: 'JO-000781', period: 'Nov 2026', completedQty: 12, pctComplete: 100, qualityAllowance: 0, committed: 0,
    start: rd('2026-11-10'), plannedDays: 1, daily: [1], status: 'Posted', lastCalc: rdm('11-Nov-2026 18:05'), erpDoc: 'ERP-JV-26-10412',
    materials: [
      { item: 'WRP-STR-23', desc: 'Stretch wrap roll', uom: 'roll', stage: 'STG-W2 Stage', perUnit: 0.25, stdPrice: 28, actQty: 3.5, actPrice: 28 },
      { item: 'PLT-LBL-01', desc: 'Pallet label', uom: 'pcs', stage: 'STG-W2 Stage', perUnit: 2, stdPrice: 0.4, actQty: 24, actPrice: 0.4 }
    ],
    labour: [
      { operator: 'Hassan Ali', role: 'Forklift driver', stage: 'STG-W1 Pick', perUnit: 0.35, stdRate: 50, hours: 3.9, rate: 50 },
      { operator: 'Leo Fernandes', role: 'Warehouse operative', stage: 'STG-W2 Stage', perUnit: 0.15, stdRate: 50, hours: 1.6, rate: 50 }
    ],
    machines: [{ assetId: 'FLT-0012', name: 'Forklift 2.5 t', stage: 'STG-W1 Pick', perUnit: 0.3, stdRate: 45, hours: 3.3, rate: 45 }],
    losses: [],
    overhead: { basis: 'Labour hours', stdRate: 30, rate: 30, pool: 'Warehouse overhead' }
  },
  {
    jobCode: 'JO-000780', period: 'Oct 2026', completedQty: 1188, pctComplete: 100, qualityAllowance: 150, committed: 0,
    start: rd('2026-10-28'), plannedDays: 3, daily: [1, 1.2, 0.9], status: 'Locked', lastCalc: rdm('31-Oct-2026 17:40'), erpDoc: '',
    materials: [
      { item: 'BOX-CTN-A15', desc: 'Corrugated carton A15', uom: 'pcs', stage: 'STG-P1 Pack', perUnit: 1, stdPrice: 2.4, actQty: 1236, actPrice: 2.3 },
      { item: 'LBL-A15', desc: 'Product label A15', uom: 'pcs', stage: 'STG-P2 Label', perUnit: 1, stdPrice: 0.15, actQty: 1215, actPrice: 0.15 },
      { item: 'TAPE-48', desc: 'Packing tape 48 mm', uom: 'roll', stage: 'STG-P1 Pack', perUnit: 0.02, stdPrice: 6.5, actQty: 25, actPrice: 6.5 },
      { item: 'PLT-EUR', desc: 'EUR pallet', uom: 'pcs', stage: 'STG-P3 Palletise', perUnit: 0.025, stdPrice: 38, actQty: 31, actPrice: 38 }
    ],
    labour: [
      { operator: 'Nadia Rahman', role: 'Packer', stage: 'STG-P1 Pack', perUnit: 0.01, stdRate: 48, hours: 13.1, rate: 48 },
      { operator: 'Imran Sheikh', role: 'Labeller', stage: 'STG-P2 Label', perUnit: 0.004, stdRate: 48, hours: 5, rate: 48 },
      { operator: 'Leo Fernandes', role: 'Palletiser', stage: 'STG-P3 Palletise', perUnit: 0.003, stdRate: 50, hours: 3.4, rate: 50 }
    ],
    machines: [
      { assetId: 'PKG-CSE-01', name: 'Case erector', stage: 'STG-P1 Pack', perUnit: 0.006, stdRate: 75, hours: 7.6, rate: 75 },
      { assetId: 'WRP-AUTO-02', name: 'Stretch wrapper', stage: 'STG-P3 Palletise', perUnit: 0.002, stdRate: 60, hours: 2.3, rate: 60 }
    ],
    losses: [{ kind: 'Scrap', ref: 'A15-DMG-01', stage: 'STG-P1 Pack', qty: 12, cost: 58, reason: 'Crushed cartons – re-packed' }],
    overhead: { basis: 'Machine hours', stdRate: 70, rate: 72, pool: 'Packaging line overhead' }
  }
], []);
