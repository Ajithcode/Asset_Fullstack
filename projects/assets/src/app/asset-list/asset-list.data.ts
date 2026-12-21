import { AssetRecord, SAMPLE_ASSETS, SAMPLE_INSPECTIONS, SAMPLE_WORK_ORDERS, mockOnly, sampleDay } from 'shared-ui';

/*
 * Asset List view model (review §4.2 / §4.13 / §11).
 * The register (ASSET_RECORDS) keeps the master fields; the list adds the consolidated, read-only values owned by
 * other modules (Location Engine, Tracking & IoT, Health engine, Maintenance, Inspection, Warranty, Audit) and splits
 * the separate state dimensions. "Disposed" is a lifecycle stage, never an operational status.
 */

export type LifecycleStage = 'Procured' | 'Installed' | 'In Service' | 'Retired' | 'Disposed';
export type OperationalStatus = 'Active' | 'Standby' | 'Under Maintenance' | 'In Repair' | 'Out of Service';
export type PhysicalCondition = 'Excellent' | 'Good' | 'Fair' | 'Poor' | 'Critical';
export type TrackingStatus = 'Online' | 'Offline' | 'Stale' | 'Not Tracked';
export type VerificationStatus = 'Verified' | 'Unverified' | 'Missing' | 'Discrepancy';
export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const LIFECYCLE_STAGES: LifecycleStage[] = ['Procured', 'Installed', 'In Service', 'Retired', 'Disposed'];
export const OPERATIONAL_STATUSES: OperationalStatus[] = ['Active', 'Standby', 'Under Maintenance', 'In Repair', 'Out of Service'];
export const CONDITIONS: PhysicalCondition[] = ['Excellent', 'Good', 'Fair', 'Poor', 'Critical'];
export const TRACKING_STATUSES: TrackingStatus[] = ['Online', 'Offline', 'Stale', 'Not Tracked'];
export const VERIFICATION_STATUSES: VerificationStatus[] = ['Verified', 'Unverified', 'Missing', 'Discrepancy'];

export const DATA_SOURCES: { code: DataSource; label: string }[] = [
  { code: 'FE', label: 'Frontend Input (manual / configured)' },
  { code: 'LM', label: 'Linked Master (selected from another module)' },
  { code: 'BE', label: 'Backend Processing (generated / calculated / aggregated)' },
  { code: 'FD', label: 'Field Device (RFID / BLE / GPS / sensors / PLC)' },
  { code: 'EXT', label: 'External Integration (ERP / HRMS / MES / BMS)' },
];

export interface AssetListRow extends AssetRecord {
  /** Top-level category from Asset Categories (e.g. Machinery & Equipment). */
  categoryGroup: string;
  /** Subcategory (e.g. Power Generation). */
  subcategory: string;
  opStatus: OperationalStatus;
  lifecycle: LifecycleStage;
  condition: PhysicalCondition;
  /** 0–100, or null when not assessed. */
  healthScore: number | null;
  tracking: TrackingStatus;
  /** Observed physical location from the Location Engine (null when not tracked). */
  lastKnownLocation: string | null;
  /** Minutes since the last tracker read (null when not tracked). */
  lastSeenMins: number | null;
  /** ISO date, from Inspection. */
  nextInspection: string | null;
  /** ISO date, from Warranty & Contracts. */
  warrantyExpiry: string | null;
  /** Open work orders, from Maintenance. */
  openWorkOrders: number;
  verification: VerificationStatus;
  archived: boolean;
  archivedReason?: string;
  /** Set on rows created with Clone Asset in this session. */
  clonedFrom?: string;
}

/** One classification structure: register category → top-level category + subcategory (types stay types). */
const CATEGORY_MAP: Record<string, [string, string]> = {
  'Power Generation': ['Machinery & Equipment', 'Power Generation'],
  HVAC: ['Building Services', 'HVAC'],
  Electrical: ['Electrical Infrastructure', 'Power Distribution'],
  'Material Handling': ['Vehicles & Mobile Equipment', 'Material Handling'],
  'Safety & Security': ['Safety & Security', 'Fire Protection'],
  Security: ['Safety & Security', 'Surveillance'],
  'IT Equipment': ['IT Equipment', 'End-User Devices'],
  'Renewable Energy': ['Energy Systems', 'Solar PV'],
};

type Extra = Pick<
  AssetListRow,
  'condition' | 'healthScore' | 'tracking' | 'lastKnownLocation' | 'lastSeenMins' | 'nextInspection' | 'warrantyExpiry' | 'openWorkOrders' | 'verification'
> & { lifecycle?: LifecycleStage; model?: string };

/**
 * Consolidated values per asset tag (sample data, consistent with the 360° view), built from the shared sample dataset:
 * condition / health from the Health engine, tracking from the asset's IoT device, next inspection from Inspection,
 * open work orders from Maintenance, warranty end from Warranty & Contracts.
 */
const EXTRAS: Record<string, Extra> = mockOnly(
  () =>
    Object.fromEntries(
      SAMPLE_ASSETS.map((a): [string, Extra] => {
        const disposed = a.status === 'Disposed';
        const tracking: TrackingStatus = !a.device ? 'Not Tracked' : a.device.network === 'Online' ? 'Online' : a.device.network === 'Idle' ? 'Stale' : 'Offline';
        const lastSeenMins = !a.device ? null : tracking === 'Online' ? 1 + (a.id % 9) : tracking === 'Stale' ? 1500 + a.id * 17 : 180 + a.id * 7;
        const next = SAMPLE_INSPECTIONS.filter((x) => x.assetTag === a.tag && x.status !== 'Completed').sort((x, y) => x.dayOffset - y.dayOffset)[0];
        const condition: PhysicalCondition = a.condition === 'Good' && a.health >= 90 ? 'Excellent' : a.condition === 'Poor' && a.health < 35 ? 'Critical' : a.condition;
        return [a.tag, {
          ...(disposed ? { lifecycle: 'Disposed' as LifecycleStage } : {}),
          condition,
          healthScore: disposed ? null : a.health,
          tracking,
          lastKnownLocation: a.device ? `${a.siteName} › ${a.building} › ${a.zone}` : null,
          lastSeenMins,
          nextInspection: next ? sampleDay(next.dayOffset) : null,
          warrantyExpiry: a.warrantyEnd || null,
          openWorkOrders: SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === a.tag && w.status !== 'Completed').length,
          verification: disposed ? 'Verified' : tracking === 'Offline' ? 'Unverified' : a.id % 11 === 0 ? 'Discrepancy' : 'Verified',
        }];
      }),
    ),
  {} as Record<string, Extra>,
);

const DEFAULT_EXTRA: Extra = {
  condition: 'Good', healthScore: null, tracking: 'Not Tracked', lastKnownLocation: null, lastSeenMins: null,
  nextInspection: null, warrantyExpiry: null, openWorkOrders: 0, verification: 'Unverified',
};

/** Register status → separate operational status + lifecycle stage. */
function splitStatus(record: AssetRecord): { opStatus: OperationalStatus; lifecycle: LifecycleStage } {
  switch (record.status) {
    case 'Under Maintenance':
    case 'In Repair':
      return { opStatus: record.status, lifecycle: 'In Service' };
    case 'Disposed':
      return { opStatus: 'Out of Service', lifecycle: 'Disposed' };
    case 'In Storage':
      return { opStatus: 'Standby', lifecycle: 'Installed' };
    default:
      // Active and Checked Out (custody is a separate dimension) are operationally Active.
      return { opStatus: 'Active', lifecycle: 'In Service' };
  }
}

export function toListRow(record: AssetRecord, archivedTags: ReadonlyMap<string, string>): AssetListRow {
  const extra = EXTRAS[record.tag] ?? DEFAULT_EXTRA;
  const [categoryGroup, subcategory] = CATEGORY_MAP[record.category] ?? [record.category, '—'];
  const split = splitStatus(record);
  const { model, lifecycle, ...rest } = extra;
  return {
    ...record,
    model: model ?? record.model,
    categoryGroup,
    subcategory,
    opStatus: split.opStatus,
    lifecycle: lifecycle ?? split.lifecycle,
    ...rest,
    archived: archivedTags.has(record.tag),
    archivedReason: archivedTags.get(record.tag),
  };
}

/** Archived asset tags (session). Archive never deletes: history stays and the asset can be restored. */
export const ARCHIVED = new Map<string, string>([['AST-0901', 'Replaced under laptop refresh 2026; kept for audit trail']]);

/** Rows that exist only in the list for this session: the archived sample and clones. */
export const LOCAL_ROWS: AssetListRow[] = [
  {
    id: 9001, name: 'Business Laptop 14" (previous model)', tag: 'AST-0901', category: 'IT Equipment', type: 'Laptop',
    site: 'Tech Park Office', area: 'IT Department', custodian: 'Ananya Rao', department: 'IT', status: 'Active',
    criticality: 'Low', manufacturer: 'Quanta Devices', model: 'QD-L5430', nextMaintenance: null, icon: 'laptop',
    image: 'asset-images/laptop-overview.svg', serialNumber: 'QDV-L5430-102',
    categoryGroup: 'IT Equipment', subcategory: 'End-User Devices', opStatus: 'Out of Service', lifecycle: 'Retired',
    condition: 'Fair', healthScore: null, tracking: 'Not Tracked', lastKnownLocation: null, lastSeenMins: null,
    nextInspection: null, warrantyExpiry: '2023-04-30', openWorkOrders: 0, verification: 'Verified',
    archived: true, archivedReason: 'Replaced under laptop refresh 2026; kept for audit trail',
  },
];

/** "AST-0045" → { prefix: "AST-", num: 45, width: 4 }. */
export function splitTag(tag: string): { prefix: string; num: number; width: number } {
  const m = /^(.*?)(\d+)$/.exec(tag);
  if (!m) return { prefix: tag + '-', num: 0, width: 5 };
  return { prefix: m[1], num: Number(m[2]), width: m[2].length };
}

/** Fills a serial pattern: the run of # is replaced by the zero-padded sequence number. */
export function fillSerial(pattern: string, n: number): string {
  return pattern.replace(/#+/, (hashes) => String(n).padStart(hashes.length, '0'));
}
