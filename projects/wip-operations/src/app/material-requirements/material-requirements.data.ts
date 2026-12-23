/**
 * Bill of materials / material requirement types for Material Requirements. Records come from the ERP BOM and
 * WMS stock APIs. Jobs come from ../shared/wip-reference.data (WIP_JOBS) and are looked up by code.
 *
 * Source per field: qty per unit, on-hand, warehouse / bin, PO = EXT (ERP / WMS); scrap allowance = CM (Job Master);
 * reserved / issued and all derived figures = BE; consumed = FD (scans / scales); requests and substitutions = FE.
 */
import { DataSource } from '../shared/wip-reference.data';

export type MatCategory = 'Electronic Component' | 'PCB / Substrate' | 'Sub-assembly' | 'Raw Material' | 'Consumable' | 'Mechanical' | 'Packaging';

export const MAT_CATEGORIES: MatCategory[] = ['Electronic Component', 'PCB / Substrate', 'Sub-assembly', 'Raw Material', 'Consumable', 'Mechanical', 'Packaging'];

export interface BomLine {
  id: string;
  jobCode: string;
  /** BOM level (1 = direct child of the job's product) */
  level: number;
  /** Parent line id ('' for level 1) */
  parent: string;
  code: string;
  description: string;
  uom: string;
  category: MatCategory;
  /** Quantity per unit of the parent (job product for level 1) */
  qtyPerUnit: number;
  /** Scrap allowance % added to the requirement */
  scrapPct: number;
  /** Unrestricted stock in the source warehouse, not yet reserved for this job */
  onHand: number;
  /** Reserved for this job, not yet issued */
  reserved: number;
  issued: number;
  consumed: number;
  warehouse: string;
  bin: string;
  /** Approved alternate material code ('' when none) */
  alternate: string;
  /** Process stage that consumes the material */
  stage: string;
  /** Open purchase order / expected receipt for shortages */
  po: string;
  poEta: string;
  supplier: string;
  /** Set by actions on this screen */
  pr: string;
  mir: string;
  substitutedFrom: string;
}

export interface AlternateMaterial {
  code: string;
  description: string;
  onHand: number;
  warehouse: string;
  bin: string;
  note: string;
}

export interface JobStagePlan {
  stage: string;
  station: string;
  /** Scheduled start of the stage (material need-by) */
  start: string;
}

export interface JobMaterialPlan {
  jobCode: string;
  scheduledStart: string;
  bomRev: string;
  stages: JobStagePlan[];
}

/** Current local time as 'YYYY-MM-DDTHH:MM' (the reference point for need-by / ETA impact). */
const pad2 = (n: number) => String(n).padStart(2, '0');
const nowD = new Date();
export const MR_NOW = `${nowD.getFullYear()}-${pad2(nowD.getMonth() + 1)}-${pad2(nowD.getDate())}T${pad2(nowD.getHours())}:${pad2(nowD.getMinutes())}`;

/** Job material plans (stage need-by dates); empty until the ERP BOM / WIP planning API is connected. */
export const JOB_PLANS: JobMaterialPlan[] = [];

/** Approved alternate materials; empty until the ERP / WMS API is connected. */
export const ALTERNATES: AlternateMaterial[] = [];

/** BOM lines per job; empty until the ERP BOM and WMS stock APIs are connected. */
export const BOM_LINES: BomLine[] = [];

/** Where each BOM column comes from (shown as tags in the table header). */
export const COLUMN_SOURCE: Record<string, DataSource> = {
  qtyPerUnit: 'EXT',
  scrapPct: 'CM',
  required: 'BE',
  onHand: 'EXT',
  reserved: 'BE',
  issued: 'BE',
  consumed: 'FD',
  shortage: 'BE',
  location: 'EXT'
};
