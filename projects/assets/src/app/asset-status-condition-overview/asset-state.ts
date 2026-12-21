/**
 * Asset state model shared by Asset Status & Condition, Asset Criticality and Asset Health Score (static demo data).
 *
 * - The 8 separate state dimensions of an asset (review 4.13): Lifecycle Stage, Operational Status, Physical Condition,
 *   Health Score, Criticality, Custody Status, Tracking Status, Verification Status. Each has one owner module.
 * - One assessment register with ONE counting rule, so every screen shows the same assessment counts:
 *   due = in-service asset whose next assessment / review is overdue or falls within DUE_WINDOW_DAYS;
 *   overdue = next date before today; disposed / retired assets are never counted.
 */
import { ASSET_RECORDS, TODAY, toIsoDate } from 'shared-ui';
import { CRITICALITY_SEED } from '../asset-criticality/criticality.data';
import { STATUS_CONDITION_ASSETS } from './status-condition.data';

// ===== Data-source tags (Common rules) =====

export type DataSourceCode = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export const DATA_SOURCES: { code: DataSourceCode; label: string; meaning: string }[] = [
  { code: 'FE', label: 'Frontend Input', meaning: 'Entered or configured by a user' },
  { code: 'LM', label: 'Linked Master', meaning: 'Selected from another module’s master' },
  { code: 'BE', label: 'Backend Processing', meaning: 'Generated, calculated or aggregated' },
  { code: 'FD', label: 'Field Device', meaning: 'RFID / BLE / GPS / sensors / PLC' },
  { code: 'EXT', label: 'External Integration', meaning: 'ERP / HRMS / MES / BMS' },
];

// ===== State dimensions =====

export type LifecycleStage = 'Procured' | 'Installed' | 'In Service' | 'Retired' | 'Disposed';
export type CustodyStatus = 'Available' | 'Assigned' | 'Checked Out' | 'In Transit';
export type TrackingStatus = 'Online' | 'Offline' | 'Stale' | 'Not Tracked';
export type VerificationStatus = 'Verified' | 'Unverified' | 'Missing' | 'Discrepancy';

/** Read-only dimensions owned by other modules (sample values per asset; anything not listed uses the default). */
const CUSTODY: Record<string, CustodyStatus> = {
  'AST-0051': 'Checked Out', 'AST-0010': 'In Transit', 'AST-0048': 'Available', 'AST-0024': 'Available', 'AST-0014': 'Available',
};
const TRACKING: Record<string, TrackingStatus> = {
  'AST-0010': 'Offline', 'AST-0007': 'Stale', 'AST-0014': 'Offline',
  'AST-0055': 'Not Tracked', 'AST-0048': 'Not Tracked', 'AST-0030': 'Not Tracked', 'AST-0024': 'Not Tracked', 'AST-0027': 'Not Tracked',
};
const VERIFICATION: Record<string, VerificationStatus> = {
  'AST-0044': 'Discrepancy', 'AST-0048': 'Unverified', 'AST-0014': 'Unverified', 'AST-0051': 'Unverified',
};

/** Asset types with condition-monitoring sensors (Sensor Condition input of the Health Score). */
const SENSOR_TYPES = ['Generator', 'Transformer', 'UPS', 'Chiller', 'AHU', 'Fire System', 'Forklift', 'Pallet Jack'];

export interface AssetStateDimensions {
  lifecycleStage: LifecycleStage;
  operationalStatus: string;
  physicalCondition: string;
  healthScore: number | null;
  criticality: string;
  custodyStatus: CustodyStatus;
  trackingStatus: TrackingStatus;
  verificationStatus: VerificationStatus;
}

/** The 8 state dimensions of one asset. */
export function stateDimensionsOf(tag: string | null | undefined): AssetStateDimensions | null {
  const a = STATUS_CONDITION_ASSETS.find((x) => x.assetTag === tag);
  if (!a || !tag) return null;
  return {
    lifecycleStage: a.lifecycleState === 'Disposed' ? 'Disposed' : a.lifecycleState === 'Retired' ? 'Retired' : 'In Service',
    operationalStatus: a.status ?? 'Active',
    physicalCondition: a.condition ?? 'Not Assessed',
    healthScore: a.lifecycleState === 'In Service' ? a.healthScore : null,
    criticality: a.criticality ?? 'Not Assessed',
    custodyStatus: CUSTODY[tag] ?? 'Assigned',
    trackingStatus: TRACKING[tag] ?? 'Online',
    verificationStatus: VERIFICATION[tag] ?? 'Verified',
  };
}

export function hasConditionSensors(assetType: string | null | undefined): boolean {
  return !!assetType && SENSOR_TYPES.includes(assetType);
}

// ===== Assessment register: one counting rule for every screen =====

export const DUE_WINDOW_DAYS = 30;

export type AssessmentKind = 'Condition' | 'Criticality' | 'Health';

export interface AssessmentEntry {
  tag: string;
  site: string;
  kind: AssessmentKind;
  /** yyyy-mm-dd, or '' when never assessed. */
  lastDate: string;
  /** yyyy-mm-dd, or '' when no next assessment is scheduled. */
  nextDue: string;
  inService: boolean;
}

export interface AssessmentCount {
  kind: AssessmentKind;
  label: string;
  /** In-service assets with a current assessment. */
  assessed: number;
  /** Overdue or due within DUE_WINDOW_DAYS (includes overdue). */
  due: number;
  overdue: number;
  definition: string;
}

function iso(d: Date): string {
  return toIsoDate(d);
}

/** Every asset's current condition, criticality and health assessment (health follows the physical condition input). */
export function assessmentRegister(): AssessmentEntry[] {
  const out: AssessmentEntry[] = [];
  for (const r of ASSET_RECORDS) {
    const sc = STATUS_CONDITION_ASSETS.find((a) => a.assetTag === r.tag);
    const inService = (sc?.lifecycleState ?? 'In Service') === 'In Service';
    const condLast = (sc?.lastAssessmentDate ?? '').slice(0, 10);
    const condNext = (sc?.nextAssessmentDue ?? '').slice(0, 10);
    out.push({ tag: r.tag, site: r.site, kind: 'Condition', lastDate: condLast, nextDue: condNext, inService });
    const crit = CRITICALITY_SEED.find((c) => c.tag === r.tag);
    out.push({ tag: r.tag, site: r.site, kind: 'Criticality', lastDate: crit?.assessmentDate ?? '', nextDue: crit?.nextReview ?? '', inService });
    // The Health Score is recalculated monthly, but its manual input (Physical Condition) is reassessed on the condition schedule
    out.push({ tag: r.tag, site: r.site, kind: 'Health', lastDate: condLast, nextDue: condNext, inService });
  }
  return out;
}

export type DueBand = 'Overdue' | 'Due Soon' | 'Not Due' | 'Not Scheduled';

/** Same rule as dueState() on the Status & Condition page. */
export function dueBand(nextDue: string, inService = true): DueBand {
  if (!nextDue || !inService) return 'Not Scheduled';
  const today = iso(TODAY);
  const soon = new Date(TODAY);
  soon.setDate(soon.getDate() + DUE_WINDOW_DAYS);
  return nextDue < today ? 'Overdue' : nextDue <= iso(soon) ? 'Due Soon' : 'Not Due';
}

/** Counts per assessment kind, optionally for the sites the header scope allows. */
export function assessmentCounts(siteAllowed: (site: string) => boolean = () => true): AssessmentCount[] {
  const rows = assessmentRegister().filter((e) => e.inService && siteAllowed(e.site));
  const of = (kind: AssessmentKind, label: string, definition: string): AssessmentCount => {
    const list = rows.filter((e) => e.kind === kind);
    const bands = list.map((e) => dueBand(e.nextDue));
    return {
      kind,
      label,
      assessed: list.filter((e) => !!e.lastDate).length,
      due: bands.filter((b) => b === 'Overdue' || b === 'Due Soon').length,
      overdue: bands.filter((b) => b === 'Overdue').length,
      definition,
    };
  };
  return [
    of('Condition', 'Condition assessments', 'Physical condition (Status & Condition): next assessment due date'),
    of('Criticality', 'Criticality reviews', 'Approved criticality assessment: next review due date'),
    of('Health', 'Health assessments', 'Health Score physical-condition input: follows the condition schedule'),
  ];
}

/** Assessment due band of one asset and kind (for tables). */
export function assessmentOf(tag: string, kind: AssessmentKind): AssessmentEntry | null {
  return assessmentRegister().find((e) => e.tag === tag && e.kind === kind) ?? null;
}
