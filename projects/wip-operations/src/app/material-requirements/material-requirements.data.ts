/**
 * Sample bill of materials / material requirement data for Material Requirements (until the ERP BOM and
 * WMS stock APIs are wired up). Jobs come from ../shared/wip-reference.data (WIP_JOBS) and are looked up by code.
 *
 * Source per field: qty per unit, on-hand, warehouse / bin, PO = EXT (ERP / WMS); scrap allowance = CM (Job Master);
 * reserved / issued and all derived figures = BE; consumed = FD (scans / scales); requests and substitutions = FE.
 */
import { DataSource } from '../shared/wip-reference.data';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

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

/** Simulated "now" for the sample data (same clock as the other WIP review screens). */
export const MR_NOW = rd('2026-11-18T08:41');

export const JOB_PLANS: JobMaterialPlan[] = mockOnly(() => [
  {
    jobCode: 'JO-000785', scheduledStart: rd('2026-11-17T08:00'), bomRev: 'BOM-PCB220 rev C',
    stages: [
      { stage: 'STG-01 Kitting', station: 'ST-02 Kitting', start: rd('2026-11-17T08:00') },
      { stage: 'STG-02 Assembly', station: 'ST-03 Assembly', start: rd('2026-11-18T06:00') },
      { stage: 'STG-03 Functional Test', station: 'ST-04 Testing', start: rd('2026-11-19T08:00') },
      { stage: 'STG-04 Quality Inspection', station: 'ST-05 QC', start: rd('2026-11-19T14:00') },
      { stage: 'STG-05 Packing', station: 'ST-06 Packing', start: rd('2026-11-20T08:00') }
    ]
  },
  {
    jobCode: 'JO-000784', scheduledStart: rd('2026-11-18T06:00'), bomRev: 'Changeover kit CK-LA-02',
    stages: [
      { stage: 'STG-01 Dismantle', station: 'ST-A2 Conveyor', start: rd('2026-11-18T06:00') },
      { stage: 'STG-02 Install', station: 'ST-A2 Conveyor', start: rd('2026-11-18T09:00') },
      { stage: 'STG-03 Trial Run', station: 'ST-A3 Outfeed', start: rd('2026-11-18T13:00') }
    ]
  },
  {
    jobCode: 'JO-000783', scheduledStart: rd('2026-11-18T07:00'), bomRev: 'BOM-RES40 rev B',
    stages: [
      { stage: 'STG-01 Charging', station: 'ST-M1 Charging', start: rd('2026-11-18T07:00') },
      { stage: 'STG-02 Mixing', station: 'ST-M2 Mixing', start: rd('2026-11-18T10:00') },
      { stage: 'STG-03 Discharge', station: 'ST-M3 Discharge', start: rd('2026-11-18T14:00') }
    ]
  },
  {
    jobCode: 'JO-000782', scheduledStart: rd('2026-11-21T08:00'), bomRev: 'QC kit QK-RES40',
    stages: [
      { stage: 'STG-01 Sampling', station: 'ST-Q1 Sampling', start: rd('2026-11-21T08:00') },
      { stage: 'STG-02 Testing', station: 'ST-Q2 Testing', start: rd('2026-11-21T10:00') }
    ]
  },
  {
    jobCode: 'JO-000780', scheduledStart: rd('2026-11-14T08:00'), bomRev: 'BOM-FGA15 rev A',
    stages: [
      { stage: 'STG-01 Pack', station: 'ST-P1 Pack', start: rd('2026-11-14T08:00') },
      { stage: 'STG-02 Label', station: 'ST-P2 Label', start: rd('2026-11-14T08:30') },
      { stage: 'STG-03 Palletise', station: 'ST-P3 Palletise', start: rd('2026-11-14T09:00') }
    ]
  }
], []);

export const ALTERNATES: AlternateMaterial[] = [
  { code: 'EC-MCU-F405', description: 'MCU STM32F405RGT6 (pin-compatible)', onHand: 140, warehouse: 'WH-EL-01', bin: 'EL-B04-02', note: 'Approved ECN-2291, firmware v4.2+' },
  { code: 'EC-CON-USBC-B', description: 'USB-C receptacle 16-pin (2nd source)', onHand: 80, warehouse: 'WH-EL-01', bin: 'EL-C11-03', note: 'Approved 2nd source' },
  { code: 'BRG-6205-2RS', description: 'Bearing 6205-2RS sealed', onHand: 30, warehouse: 'WH-MRO-01', bin: 'MRO-07-12', note: 'Sealed variant, same fit' },
  { code: 'RM-FILLER-TALC', description: 'Filler – talc micronised', onHand: 900, warehouse: 'WH-RM-01', bin: 'RM-SILO-03', note: 'QA approval per batch' },
  { code: 'CN-COAT-SIL', description: 'Conformal coating – silicone', onHand: 4, warehouse: 'WH-EL-01', bin: 'EL-CH-02', note: 'Longer cure time (+30 min)' }
];

const base = { pr: '', mir: '', substitutedFrom: '', po: '', poEta: '', supplier: '', alternate: '' };

export const BOM_LINES: BomLine[] = [
  /* JO-000785 PCB Assembly – 100 pcs PCB-CTRL-220 */
  { ...base, id: '785-01', jobCode: 'JO-000785', level: 1, parent: '', code: 'PCB-BARE-220', description: 'Bare PCB rev C, 4-layer', uom: 'pcs', category: 'PCB / Substrate', qtyPerUnit: 1, scrapPct: 2, onHand: 40, reserved: 0, issued: 102, consumed: 96, warehouse: 'WH-EL-01', bin: 'EL-A01-01', stage: 'STG-01 Kitting' },
  { ...base, id: '785-02', jobCode: 'JO-000785', level: 1, parent: '', code: 'SA-PWR-220', description: 'Power sub-assembly', uom: 'pcs', category: 'Sub-assembly', qtyPerUnit: 1, scrapPct: 0, onHand: 0, reserved: 30, issued: 70, consumed: 66, warehouse: 'WH-EL-02', bin: 'SA-R02-01', stage: 'STG-02 Assembly' },
  { ...base, id: '785-03', jobCode: 'JO-000785', level: 2, parent: '785-02', code: 'EC-REG-3V3', description: 'LDO regulator 3.3 V 1 A', uom: 'pcs', category: 'Electronic Component', qtyPerUnit: 2, scrapPct: 2, onHand: 500, reserved: 60, issued: 144, consumed: 140, warehouse: 'WH-EL-01', bin: 'EL-B02-07', stage: 'STG-02 Assembly' },
  { ...base, id: '785-04', jobCode: 'JO-000785', level: 2, parent: '785-02', code: 'EC-CAP-470U', description: 'Electrolytic capacitor 470 µF 25 V', uom: 'pcs', category: 'Electronic Component', qtyPerUnit: 4, scrapPct: 3, onHand: 60, reserved: 70, issued: 288, consumed: 280, warehouse: 'WH-EL-01', bin: 'EL-B03-02', stage: 'STG-02 Assembly' },
  { ...base, id: '785-05', jobCode: 'JO-000785', level: 1, parent: '', code: 'EC-MCU-F407', description: 'MCU STM32F407VGT6', uom: 'pcs', category: 'Electronic Component', qtyPerUnit: 1, scrapPct: 1, onHand: 0, reserved: 0, issued: 60, consumed: 58, warehouse: 'WH-EL-01', bin: 'EL-B04-01', alternate: 'EC-MCU-F405', stage: 'STG-02 Assembly', po: 'PO-45120', poEta: rd('2026-11-20T10:00'), supplier: 'Arrow Electronics' },
  { ...base, id: '785-06', jobCode: 'JO-000785', level: 1, parent: '', code: 'EC-RES-0603', description: 'Resistor 10 kΩ 0603 1%', uom: 'pcs', category: 'Electronic Component', qtyPerUnit: 24, scrapPct: 5, onHand: 8000, reserved: 1000, issued: 1600, consumed: 1540, warehouse: 'WH-EL-01', bin: 'EL-R01-01', stage: 'STG-02 Assembly' },
  { ...base, id: '785-07', jobCode: 'JO-000785', level: 1, parent: '', code: 'EC-CON-USB', description: 'USB-C receptacle 16-pin', uom: 'pcs', category: 'Electronic Component', qtyPerUnit: 1, scrapPct: 2, onHand: 12, reserved: 0, issued: 70, consumed: 66, warehouse: 'WH-EL-01', bin: 'EL-C11-01', alternate: 'EC-CON-USBC-B', stage: 'STG-02 Assembly', po: 'PO-45133', poEta: rd('2026-11-18T16:00'), supplier: 'Mouser' },
  { ...base, id: '785-08', jobCode: 'JO-000785', level: 1, parent: '', code: 'CN-SOLDER-SAC', description: 'Solder paste SAC305', uom: 'kg', category: 'Consumable', qtyPerUnit: 0.012, scrapPct: 8, onHand: 3.5, reserved: 0.4, issued: 0.9, consumed: 0.78, warehouse: 'WH-EL-01', bin: 'EL-FRIDGE-01', stage: 'STG-02 Assembly' },
  { ...base, id: '785-09', jobCode: 'JO-000785', level: 1, parent: '', code: 'CN-COAT-ACR', description: 'Conformal coating – acrylic', uom: 'L', category: 'Consumable', qtyPerUnit: 0.006, scrapPct: 10, onHand: 0.2, reserved: 0, issued: 0, consumed: 0, warehouse: 'WH-EL-01', bin: 'EL-CH-01', alternate: 'CN-COAT-SIL', stage: 'STG-03 Functional Test', po: 'PO-45141', poEta: rd('2026-11-21T09:00'), supplier: 'Chemtronics' },
  { ...base, id: '785-10', jobCode: 'JO-000785', level: 1, parent: '', code: 'PK-ESD-BAG', description: 'ESD shielding bag 200×250', uom: 'pcs', category: 'Packaging', qtyPerUnit: 1, scrapPct: 2, onHand: 600, reserved: 102, issued: 0, consumed: 0, warehouse: 'WH-PK-01', bin: 'PK-02-04', stage: 'STG-05 Packing' },
  { ...base, id: '785-11', jobCode: 'JO-000785', level: 1, parent: '', code: 'PK-LABEL-SN', description: 'Serial label 40×20', uom: 'pcs', category: 'Packaging', qtyPerUnit: 2, scrapPct: 5, onHand: 1500, reserved: 0, issued: 0, consumed: 0, warehouse: 'WH-PK-01', bin: 'PK-05-01', stage: 'STG-04 Quality Inspection' },

  /* JO-000784 Conveyor Line Changeover – 1 job */
  { ...base, id: '784-01', jobCode: 'JO-000784', level: 1, parent: '', code: 'MAT-1001', description: 'Conveyor Belt – 600 mm', uom: 'm', category: 'Mechanical', qtyPerUnit: 10, scrapPct: 0, onHand: 120, reserved: 0, issued: 10, consumed: 10, warehouse: 'WH-MRO-01', bin: 'MRO-01-01', stage: 'STG-02 Install' },
  { ...base, id: '784-02', jobCode: 'JO-000784', level: 1, parent: '', code: 'MAT-1002', description: 'Roller – Standard (Ø50)', uom: 'pcs', category: 'Mechanical', qtyPerUnit: 8, scrapPct: 0, onHand: 240, reserved: 0, issued: 8, consumed: 8, warehouse: 'WH-MRO-01', bin: 'MRO-02-03', stage: 'STG-02 Install' },
  { ...base, id: '784-03', jobCode: 'JO-000784', level: 1, parent: '', code: 'MAT-1003', description: 'Bearing – 6205', uom: 'pcs', category: 'Mechanical', qtyPerUnit: 4, scrapPct: 0, onHand: 1, reserved: 2, issued: 0, consumed: 0, warehouse: 'WH-MRO-01', bin: 'MRO-07-11', alternate: 'BRG-6205-2RS', stage: 'STG-02 Install', po: 'PO-45155', poEta: rd('2026-11-19T12:00'), supplier: 'SKF Distribution' },
  { ...base, id: '784-04', jobCode: 'JO-000784', level: 1, parent: '', code: 'MAT-1004', description: 'Lubricant – Industrial Grade', uom: 'L', category: 'Consumable', qtyPerUnit: 5, scrapPct: 0, onHand: 75, reserved: 5, issued: 0, consumed: 0, warehouse: 'WH-MRO-01', bin: 'MRO-LUB-01', stage: 'STG-03 Trial Run' },
  { ...base, id: '784-05', jobCode: 'JO-000784', level: 1, parent: '', code: 'MAT-1005', description: 'Fastener Kit (Bolts & Nuts)', uom: 'set', category: 'Mechanical', qtyPerUnit: 2, scrapPct: 0, onHand: 38, reserved: 0, issued: 2, consumed: 1, warehouse: 'WH-MRO-01', bin: 'MRO-04-02', stage: 'STG-01 Dismantle' },

  /* JO-000783 Batch Processing – 2,400 kg CMP-RESIN-40 */
  { ...base, id: '783-01', jobCode: 'JO-000783', level: 1, parent: '', code: 'RM-RESIN-BASE', description: 'Base resin (epoxy)', uom: 'kg', category: 'Raw Material', qtyPerUnit: 0.82, scrapPct: 1.5, onHand: 4200, reserved: 0, issued: 1998, consumed: 1200, warehouse: 'WH-RM-01', bin: 'RM-TANK-01', stage: 'STG-01 Charging' },
  { ...base, id: '783-02', jobCode: 'JO-000783', level: 1, parent: '', code: 'RM-HARDENER', description: 'Hardener (amine)', uom: 'kg', category: 'Raw Material', qtyPerUnit: 0.12, scrapPct: 1.5, onHand: 800, reserved: 293, issued: 0, consumed: 0, warehouse: 'WH-RM-01', bin: 'RM-TANK-04', stage: 'STG-02 Mixing' },
  { ...base, id: '783-03', jobCode: 'JO-000783', level: 1, parent: '', code: 'RM-PIGMENT-BLK', description: 'Pigment – carbon black', uom: 'kg', category: 'Raw Material', qtyPerUnit: 0.015, scrapPct: 2, onHand: 12, reserved: 20, issued: 0, consumed: 0, warehouse: 'WH-RM-01', bin: 'RM-B12-02', stage: 'STG-02 Mixing' },
  { ...base, id: '783-04', jobCode: 'JO-000783', level: 1, parent: '', code: 'RM-FILLER-CACO3', description: 'Filler – calcium carbonate', uom: 'kg', category: 'Raw Material', qtyPerUnit: 0.05, scrapPct: 2, onHand: 0, reserved: 0, issued: 0, consumed: 0, warehouse: 'WH-RM-01', bin: 'RM-SILO-02', alternate: 'RM-FILLER-TALC', stage: 'STG-01 Charging' },
  { ...base, id: '783-05', jobCode: 'JO-000783', level: 1, parent: '', code: 'PK-DRUM-200', description: 'Steel drum 200 L', uom: 'pcs', category: 'Packaging', qtyPerUnit: 0.005, scrapPct: 0, onHand: 40, reserved: 12, issued: 0, consumed: 0, warehouse: 'WH-PK-01', bin: 'PK-YARD-01', stage: 'STG-03 Discharge' },

  /* JO-000782 Quality Inspection – 24 samples */
  { ...base, id: '782-01', jobCode: 'JO-000782', level: 1, parent: '', code: 'CN-SAMPLE-JAR', description: 'Sample jar 250 ml, sterile', uom: 'pcs', category: 'Consumable', qtyPerUnit: 1, scrapPct: 5, onHand: 300, reserved: 0, issued: 0, consumed: 0, warehouse: 'WH-QC-01', bin: 'QC-S01-01', stage: 'STG-01 Sampling' },
  { ...base, id: '782-02', jobCode: 'JO-000782', level: 1, parent: '', code: 'CN-REAGENT-TS', description: 'Titration reagent TS-40', uom: 'L', category: 'Consumable', qtyPerUnit: 0.05, scrapPct: 10, onHand: 0, reserved: 0.4, issued: 0, consumed: 0, warehouse: 'WH-QC-01', bin: 'QC-CH-03', stage: 'STG-02 Testing', po: 'PO-45160', poEta: rd('2026-11-20T15:00'), supplier: 'Merck' },

  /* JO-000780 Packaging & Dispatch – 1,200 boxes FG-BOX-A15 (completed) */
  { ...base, id: '780-01', jobCode: 'JO-000780', level: 1, parent: '', code: 'MAT-1007', description: 'Packing Carton – Large', uom: 'pcs', category: 'Packaging', qtyPerUnit: 1, scrapPct: 1, onHand: 800, reserved: 0, issued: 1212, consumed: 1206, warehouse: 'WH-PK-01', bin: 'PK-01-01', stage: 'STG-01 Pack' },
  { ...base, id: '780-02', jobCode: 'JO-000780', level: 1, parent: '', code: 'MAT-1008', description: 'Label Roll – 100 mm', uom: 'roll', category: 'Packaging', qtyPerUnit: 0.002, scrapPct: 5, onHand: 30, reserved: 0, issued: 3, consumed: 3, warehouse: 'WH-PK-01', bin: 'PK-05-02', stage: 'STG-02 Label' },
  { ...base, id: '780-03', jobCode: 'JO-000780', level: 1, parent: '', code: 'PK-STRETCH', description: 'Stretch film 500 mm', uom: 'kg', category: 'Packaging', qtyPerUnit: 0.01, scrapPct: 3, onHand: 95, reserved: 0, issued: 12.36, consumed: 12.1, warehouse: 'WH-PK-01', bin: 'PK-03-01', stage: 'STG-03 Palletise' },
  { ...base, id: '780-04', jobCode: 'JO-000780', level: 1, parent: '', code: 'PK-PALLET-EU', description: 'EUR pallet 1200×800', uom: 'pcs', category: 'Packaging', qtyPerUnit: 0.025, scrapPct: 0, onHand: 64, reserved: 0, issued: 30, consumed: 30, warehouse: 'WH-PK-01', bin: 'PK-YARD-02', stage: 'STG-03 Palletise' }
];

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
