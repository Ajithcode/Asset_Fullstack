import { rd } from './wip-dates';
import { mockOnly } from 'shared-ui';
/**
 * Shared WIP / Operations reference data (sample data until the WIP API is wired up).
 *
 * One place for job templates, job orders, work centers, carriers and WIP items, so every screen shows the same
 * job title, template, process and location for a given ID instead of typing them in separately.
 * Screens look records up by ID (jobRef, templateRef, workCenterRef, carrierRef) rather than copying names.
 *
 * Data-source tags used in comments: FE = entered by user, BE = generated/calculated, FD = field device,
 * CM = other Asset360 module, EXT = ERP / MES / WMS.
 */

export type DataSource = 'FE' | 'BE' | 'FD' | 'CM' | 'EXT';

/* ===== Job templates (Job Master) ===== */

export interface WipTemplateRef {
  code: string;
  name: string;
  category: string;
  operationType: string;
  /** Process Master the template runs on */
  processCode: string;
  version: string;
  status: 'Draft' | 'Active' | 'Inactive' | 'Retired';
  /** How progress is calculated for jobs created from this template */
  progressMethod: 'Stage-weighted' | 'Quantity-based' | 'Task-based';
}

export const WIP_TEMPLATES: WipTemplateRef[] = [
  { code: 'JOB-TMP-001', name: 'Assembly Line Setup', category: 'Production', operationType: 'Setup', processCode: 'PRC-001', version: 'v1.3', status: 'Active', progressMethod: 'Stage-weighted' },
  { code: 'JOB-TMP-002', name: 'Batch Processing', category: 'Production', operationType: 'Operation', processCode: 'PRC-003', version: 'v2.0', status: 'Active', progressMethod: 'Quantity-based' },
  { code: 'JOB-TMP-003', name: 'Material Replenishment', category: 'Logistics', operationType: 'Material Handling', processCode: 'PRC-003', version: 'v1.1', status: 'Active', progressMethod: 'Task-based' },
  { code: 'JOB-TMP-004', name: 'Quality Inspection', category: 'Quality', operationType: 'Inspection', processCode: 'PRC-004', version: 'v1.2', status: 'Active', progressMethod: 'Task-based' },
  { code: 'JOB-TMP-005', name: 'Packaging & Dispatch', category: 'Production', operationType: 'Operation', processCode: 'PRC-003', version: 'v1.0', status: 'Draft', progressMethod: 'Quantity-based' },
  { code: 'JOB-TMP-006', name: 'Equipment Changeover (CoC)', category: 'Production', operationType: 'Changeover', processCode: 'PRC-006', version: 'v1.0', status: 'Active', progressMethod: 'Stage-weighted' },
  { code: 'JOB-TMP-007', name: 'PCB Assembly', category: 'Production', operationType: 'Assembly', processCode: 'PRC-007', version: 'v1.0', status: 'Active', progressMethod: 'Quantity-based' }
];

/* ===== Job orders (instances) ===== */

export type WipJobStatus = 'Draft' | 'Scheduled' | 'Not Started' | 'In Progress' | 'On Hold' | 'Blocked' | 'Rework' | 'Completed' | 'Cancelled';
/** Schedule health is separate from lifecycle status */
export type ScheduleHealth = 'On Track' | 'At Risk' | 'Overdue';

export interface WipJobRef {
  code: string;
  name: string;
  templateCode: string;
  /** Template version the job was released on (kept even if the template changes later) */
  templateVersion: string;
  processCode: string;
  location: string;
  workCenter: string;
  product: string;
  batch: string;
  plannedQty: number;
  uom: string;
  status: WipJobStatus;
  externalRef: string;
}

export const WIP_JOBS: WipJobRef[] = mockOnly(() => [
  { code: 'JO-000785', name: 'PCB Assembly – Batch B27', templateCode: 'JOB-TMP-007', templateVersion: 'v1.0', processCode: 'PRC-007', location: 'Electronics Floor', workCenter: 'WC-ASM-01', product: 'PCB-CTRL-220', batch: 'B27', plannedQty: 100, uom: 'pcs', status: 'In Progress', externalRef: 'MES-PO-55120' },
  { code: 'JO-000784', name: 'Conveyor Line Changeover', templateCode: 'JOB-TMP-006', templateVersion: 'v1.0', processCode: 'PRC-006', location: 'Production Line A', workCenter: 'WC-LINE-A', product: '—', batch: '—', plannedQty: 1, uom: 'job', status: 'In Progress', externalRef: 'ERP-WO-02456' },
  { code: 'JO-000783', name: 'Batch Processing – Lot B27', templateCode: 'JOB-TMP-002', templateVersion: 'v2.0', processCode: 'PRC-003', location: 'Processing Area', workCenter: 'WC-MIX-01', product: 'CMP-RESIN-40', batch: 'B27', plannedQty: 2400, uom: 'kg', status: 'In Progress', externalRef: 'ERP-PO-88213' },
  { code: 'JO-000782', name: 'Quality Inspection – Batch B27', templateCode: 'JOB-TMP-004', templateVersion: 'v1.2', processCode: 'PRC-004', location: 'QC Lab', workCenter: 'WC-QC-01', product: 'CMP-RESIN-40', batch: 'B27', plannedQty: 24, uom: 'samples', status: 'Not Started', externalRef: '' },
  { code: 'JO-000781', name: 'Material Replenishment', templateCode: 'JOB-TMP-003', templateVersion: 'v1.1', processCode: 'PRC-003', location: 'Main Warehouse', workCenter: 'WC-WH-01', product: '—', batch: '—', plannedQty: 12, uom: 'pallets', status: 'Completed', externalRef: 'WMS-TR-4410' },
  { code: 'JO-000780', name: 'Packaging & Dispatch – Lot A15', templateCode: 'JOB-TMP-005', templateVersion: 'v1.0', processCode: 'PRC-003', location: 'Packaging Line', workCenter: 'WC-PKG-01', product: 'FG-BOX-A15', batch: 'A15', plannedQty: 1200, uom: 'boxes', status: 'Completed', externalRef: 'ERP-SO-30017' }
], []);

/* ===== Work centers / stations (WIP owns these; physical location comes from Administration) ===== */

export interface WorkCenterRef {
  code: string;
  name: string;
  line: string;
  stations: string[];
  /** Physical location ID + zone ID from Administration / Maps & Floor Plans */
  locationId: string;
  zoneId: string;
  maxWip: number;
}

export const WORK_CENTERS: WorkCenterRef[] = [
  { code: 'WC-ASM-01', name: 'PCB Assembly Cell', line: 'Electronics Line 1', stations: ['ST-01 Receiving', 'ST-02 Kitting', 'ST-03 Assembly', 'ST-04 Testing', 'ST-05 QC', 'ST-06 Packing'], locationId: 'LOC-HQ-F2-EL', zoneId: 'ZN-EL-ASM', maxWip: 120 },
  { code: 'WC-LINE-A', name: 'Production Line A', line: 'Line A', stations: ['ST-A1 Infeed', 'ST-A2 Conveyor', 'ST-A3 Outfeed'], locationId: 'LOC-PLA-L1', zoneId: 'ZN-LINE-A', maxWip: 60 },
  { code: 'WC-MIX-01', name: 'Mixing & Processing', line: 'Process Line 2', stations: ['ST-M1 Charging', 'ST-M2 Mixing', 'ST-M3 Discharge'], locationId: 'LOC-PLA-PRC', zoneId: 'ZN-PRC-01', maxWip: 8 },
  { code: 'WC-QC-01', name: 'QC Lab', line: 'Quality', stations: ['ST-Q1 Sampling', 'ST-Q2 Testing'], locationId: 'LOC-PLA-QC', zoneId: 'ZN-QC-LAB', maxWip: 40 },
  { code: 'WC-WH-01', name: 'Main Warehouse Dock', line: 'Logistics', stations: ['ST-W1 Pick', 'ST-W2 Stage'], locationId: 'LOC-WH-MAIN', zoneId: 'ZN-WH-DOCK', maxWip: 30 },
  { code: 'WC-PKG-01', name: 'Packaging Line', line: 'Packing', stations: ['ST-P1 Pack', 'ST-P2 Label', 'ST-P3 Palletise'], locationId: 'LOC-PLA-PKG', zoneId: 'ZN-PKG-01', maxWip: 200 }
];

/* ===== Carriers (reusable trolleys / containers are Assets; trackers belong to IoT & Tracking) ===== */

export interface CarrierRef {
  /** Asset ID in Asset Master */
  assetId: string;
  type: 'Trolley' | 'Tote' | 'Pallet';
  /** Tracker mapped to the carrier by IoT & Tracking */
  trackerId: string;
  trackerTech: 'BLE' | 'BLE AoA' | 'RFID' | 'UWB';
  station: string;
  workCenter: string;
  battery: number | null;
}

export const CARRIERS: CarrierRef[] = mockOnly(() => [
  { assetId: 'AST-0017', type: 'Trolley', trackerId: 'TAG-0017', trackerTech: 'BLE AoA', station: 'ST-03 Assembly', workCenter: 'WC-ASM-01', battery: 82 },
  { assetId: 'AST-0018', type: 'Trolley', trackerId: 'TAG-0018', trackerTech: 'BLE AoA', station: 'ST-04 Testing', workCenter: 'WC-ASM-01', battery: 64 },
  { assetId: 'AST-0019', type: 'Trolley', trackerId: 'TAG-0019', trackerTech: 'BLE AoA', station: 'ST-02 Kitting', workCenter: 'WC-ASM-01', battery: 18 },
  { assetId: 'TOT-0112', type: 'Tote', trackerId: 'RFID-E2801160', trackerTech: 'RFID', station: 'ST-05 QC', workCenter: 'WC-ASM-01', battery: null },
  { assetId: 'PLT-0310', type: 'Pallet', trackerId: 'RFID-E2801188', trackerTech: 'RFID', station: 'ST-06 Packing', workCenter: 'WC-ASM-01', battery: null }
], []);

/* ===== WIP items (not fixed assets: products / components moving through the process) ===== */

export type WipItemStatus = 'Queued' | 'In Process' | 'Waiting' | 'On Hold' | 'Rework' | 'Completed' | 'Scrapped';
export type QualityStatus = 'Not Tested' | 'Passed' | 'Failed' | 'Rework' | 'Quarantine';

export interface WipItemRef {
  id: string;
  productCode: string;
  description: string;
  serial: string;
  batch: string;
  qty: number;
  uom: string;
  barcode: string;
  rfidEpc: string;
  jobCode: string;
  /** Active carrier link ('' when not on a carrier) */
  carrier: string;
  stage: string;
  station: string;
  nextStation: string;
  lastLocation: string;
  locationSource: 'BLE AoA (via carrier)' | 'RFID' | 'Barcode' | 'Operator' | 'MES API';
  lastSeen: string;
  stageEntry: string;
  dwellMin: number;
  /** Max dwell allowed at the stage before it is flagged */
  maxDwellMin: number;
  quality: QualityStatus;
  status: WipItemStatus;
  priority: 'High' | 'Medium' | 'Low';
  expectedCompletion: string;
  mesRef: string;
}

export const WIP_ITEMS: WipItemRef[] = mockOnly(() => [
  { id: 'WIP-B27-0061', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0061', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270061', rfidEpc: '', jobCode: 'JO-000785', carrier: 'AST-0017', stage: 'STG-02 Assembly', station: 'ST-03 Assembly', nextStation: 'ST-04 Testing', lastLocation: 'Electronics Floor › Assembly Station 03', locationSource: 'BLE AoA (via carrier)', lastSeen: rd('2026-11-18T08:41'), stageEntry: rd('2026-11-18T08:15'), dwellMin: 26, maxDwellMin: 30, quality: 'Not Tested', status: 'In Process', priority: 'High', expectedCompletion: rd('2026-11-18T09:20'), mesRef: 'MES-SN-77120061' },
  { id: 'WIP-B27-0062', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0062', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270062', rfidEpc: '', jobCode: 'JO-000785', carrier: 'AST-0017', stage: 'STG-02 Assembly', station: 'ST-03 Assembly', nextStation: 'ST-04 Testing', lastLocation: 'Electronics Floor › Assembly Station 03', locationSource: 'BLE AoA (via carrier)', lastSeen: rd('2026-11-18T08:41'), stageEntry: rd('2026-11-18T08:15'), dwellMin: 26, maxDwellMin: 30, quality: 'Not Tested', status: 'In Process', priority: 'High', expectedCompletion: rd('2026-11-18T09:20'), mesRef: 'MES-SN-77120062' },
  { id: 'WIP-B27-0058', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0058', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270058', rfidEpc: '', jobCode: 'JO-000785', carrier: 'AST-0018', stage: 'STG-03 Functional Test', station: 'ST-04 Testing', nextStation: 'ST-05 QC', lastLocation: 'Electronics Floor › Test Station 04', locationSource: 'BLE AoA (via carrier)', lastSeen: rd('2026-11-18T08:40'), stageEntry: rd('2026-11-18T07:52'), dwellMin: 48, maxDwellMin: 30, quality: 'Not Tested', status: 'Waiting', priority: 'High', expectedCompletion: rd('2026-11-18T09:10'), mesRef: 'MES-SN-77120058' },
  { id: 'WIP-B27-0049', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0049', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270049', rfidEpc: '', jobCode: 'JO-000785', carrier: 'TOT-0112', stage: 'STG-04 Quality Inspection', station: 'ST-05 QC', nextStation: 'ST-03 Assembly (rework)', lastLocation: 'Electronics Floor › QC Station 05', locationSource: 'RFID', lastSeen: rd('2026-11-18T08:33'), stageEntry: rd('2026-11-18T08:20'), dwellMin: 21, maxDwellMin: 20, quality: 'Failed', status: 'Rework', priority: 'High', expectedCompletion: rd('2026-11-18T10:00'), mesRef: 'MES-SN-77120049' },
  { id: 'WIP-B27-0040', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0040', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270040', rfidEpc: '', jobCode: 'JO-000785', carrier: '', stage: 'STG-05 Packing', station: 'ST-06 Packing', nextStation: '—', lastLocation: 'Electronics Floor › Packing', locationSource: 'Barcode', lastSeen: rd('2026-11-18T08:12'), stageEntry: rd('2026-11-18T08:05'), dwellMin: 7, maxDwellMin: 15, quality: 'Passed', status: 'Completed', priority: 'Medium', expectedCompletion: rd('2026-11-18T08:15'), mesRef: 'MES-SN-77120040' },
  { id: 'WIP-B27-0071', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0071', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270071', rfidEpc: '', jobCode: 'JO-000785', carrier: 'AST-0019', stage: 'STG-01 Kitting', station: 'ST-02 Kitting', nextStation: 'ST-03 Assembly', lastLocation: 'Electronics Floor › Kitting Station 02', locationSource: 'BLE AoA (via carrier)', lastSeen: rd('2026-11-18T08:39'), stageEntry: rd('2026-11-18T08:30'), dwellMin: 9, maxDwellMin: 20, quality: 'Not Tested', status: 'Queued', priority: 'Medium', expectedCompletion: rd('2026-11-18T09:45'), mesRef: 'MES-SN-77120071' },
  { id: 'WIP-B27-0072', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0072', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270072', rfidEpc: '', jobCode: 'JO-000785', carrier: 'AST-0019', stage: 'STG-01 Kitting', station: 'ST-02 Kitting', nextStation: 'ST-03 Assembly', lastLocation: 'Electronics Floor › Kitting Station 02', locationSource: 'BLE AoA (via carrier)', lastSeen: rd('2026-11-18T08:39'), stageEntry: rd('2026-11-18T08:30'), dwellMin: 9, maxDwellMin: 20, quality: 'Not Tested', status: 'Queued', priority: 'Medium', expectedCompletion: rd('2026-11-18T09:45'), mesRef: 'MES-SN-77120072' },
  { id: 'WIP-B27-0035', productCode: 'PCB-CTRL-220', description: 'Controller PCB rev C', serial: 'PCB220-B27-0035', batch: 'B27', qty: 1, uom: 'pcs', barcode: '8901220270035', rfidEpc: '', jobCode: 'JO-000785', carrier: '', stage: 'STG-04 Quality Inspection', station: 'ST-05 QC', nextStation: '—', lastLocation: 'Electronics Floor › QC Station 05', locationSource: 'Operator', lastSeen: rd('2026-11-18T07:58'), stageEntry: rd('2026-11-18T07:40'), dwellMin: 18, maxDwellMin: 20, quality: 'Quarantine', status: 'On Hold', priority: 'Low', expectedCompletion: '—', mesRef: 'MES-SN-77120035' },
  { id: 'WIP-B27-L01', productCode: 'CMP-RESIN-40', description: 'Resin compound (lot)', serial: '—', batch: 'B27', qty: 600, uom: 'kg', barcode: '8904000270001', rfidEpc: 'E28011600000B27L01', jobCode: 'JO-000783', carrier: 'PLT-0310', stage: 'STG-02 Mixing', station: 'ST-M2 Mixing', nextStation: 'ST-M3 Discharge', lastLocation: 'Processing Area › Mixer 2', locationSource: 'RFID', lastSeen: rd('2026-11-18T08:20'), stageEntry: rd('2026-11-18T07:10'), dwellMin: 70, maxDwellMin: 90, quality: 'Not Tested', status: 'In Process', priority: 'Medium', expectedCompletion: rd('2026-11-18T12:00'), mesRef: '' }
], []);

/* ===== Lookups ===== */

export function jobRef(code: string): WipJobRef | undefined {
  return WIP_JOBS.find((j) => j.code === code);
}

/** Job title for an ID, so screens never type titles in separately. */
export function jobTitle(code: string): string {
  return jobRef(code)?.name ?? code;
}

export function templateRef(code: string): WipTemplateRef | undefined {
  return WIP_TEMPLATES.find((t) => t.code === code);
}

export function workCenterRef(code: string): WorkCenterRef | undefined {
  return WORK_CENTERS.find((w) => w.code === code);
}

export function carrierRef(assetId: string): CarrierRef | undefined {
  return CARRIERS.find((c) => c.assetId === assetId);
}

export function itemsOnCarrier(assetId: string): WipItemRef[] {
  return WIP_ITEMS.filter((i) => i.carrier === assetId);
}
