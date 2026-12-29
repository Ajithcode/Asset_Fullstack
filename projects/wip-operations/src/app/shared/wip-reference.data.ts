/**
 * Shared WIP / Operations reference data (empty until the WIP API is wired up).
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

export const WIP_TEMPLATES: WipTemplateRef[] = [];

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

export const WIP_JOBS: WipJobRef[] = [];

/* ===== Work centers / stations (WIP owns these; physical location comes from Administration) ===== */

export interface WorkCenterRef {
  /** API record id (needed by PUT / DELETE /api/work-centers/{id}) */
  id?: string;
  code: string;
  name: string;
  line: string;
  stations: string[];
  /** Physical location ID + zone ID from Administration / Maps & Floor Plans */
  locationId: string;
  zoneId: string;
  maxWip: number;
}

export const WORK_CENTERS: WorkCenterRef[] = [];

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

export const CARRIERS: CarrierRef[] = [];

/* ===== WIP items (not fixed assets: products / components moving through the process) ===== */

/** WIP statuses (the API uses Registered / In Queue / Missing as well). */
export type WipItemStatus = 'Registered' | 'Queued' | 'In Queue' | 'In Process' | 'Waiting' | 'On Hold' | 'Rework' | 'Missing' | 'Completed' | 'Scrapped';
export type QualityStatus = 'Not Tested' | 'Pending' | 'Passed' | 'Failed' | 'Rework' | 'Quarantine' | 'Scrapped';

export interface WipItemRef {
  /** API record id (the WIP item no. is shown as uid=197609(Admin) gid=197121 groups=197121) */
  uid?: string;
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
  /** e.g. BLE AoA (via carrier), RFID, Barcode, Operator, MES API */
  locationSource: string;
  lastSeen: string;
  stageEntry: string;
  dwellMin: number;
  /** Max dwell allowed at the stage before it is flagged */
  maxDwellMin: number;
  /** Set by the API when the stage / station dwell limit is passed */
  dwellExceeded?: boolean;
  quality: QualityStatus;
  status: WipItemStatus;
  priority: 'High' | 'Medium' | 'Low';
  expectedCompletion: string;
  mesRef: string;
  /** Sent back unchanged by PUT /api/wip-items/{id} (from the API row) */
  jobOrderId?: string;
  externalSystem?: string;
  /** Expected completion as the API sent it (UTC ISO) */
  expectedCompletionAt?: string | null;
}

export const WIP_ITEMS: WipItemRef[] = [];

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
