/**
 * Asset state model shared by Asset Status & Condition, Asset Criticality and Asset Health Score.
 *
 * - The 8 separate state dimensions of an asset: Lifecycle Stage, Operational Status, Physical Condition,
 *   Health Score, Criticality, Custody Status, Tracking Status, Verification Status. Each has one owner module.
 *   Values come from the Asset Status & Condition API row; dimensions it does not return show '–'.
 * - One counting rule for assessments: due = in-service asset whose next assessment / review is overdue or falls
 *   within DUE_WINDOW_DAYS; overdue = next date before today.
 */
import type { StatusConditionAsset } from './status-condition.service';

/** Shown for a value the API does not return. */
export const NO_VALUE = '–';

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

export interface AssetStateDimensions {
  lifecycleStage: string;
  operationalStatus: string;
  physicalCondition: string;
  healthScore: number | null;
  criticality: string;
  /** Owned by Movement & Custody: not returned by the Status & Condition API. */
  custodyStatus: string;
  /** Owned by Tracking & IoT: not returned by the Status & Condition API. */
  trackingStatus: string;
  /** Owned by Audit & Verification: not returned by the Status & Condition API. */
  verificationStatus: string;
}

/** The 8 state dimensions of one asset, from its Status & Condition API row. */
export function stateDimensionsOf(a: StatusConditionAsset | null | undefined): AssetStateDimensions | null {
  if (!a) return null;
  return {
    lifecycleStage: a.lifecycleState || NO_VALUE,
    operationalStatus: a.status || NO_VALUE,
    physicalCondition: a.condition || 'Not Assessed',
    healthScore: a.healthScore ?? null,
    criticality: a.criticality || 'Not Assessed',
    custodyStatus: NO_VALUE,
    trackingStatus: NO_VALUE,
    verificationStatus: NO_VALUE,
  };
}

// ===== Assessment counting rule =====

export const DUE_WINDOW_DAYS = 30;

export type AssessmentKind = 'Condition' | 'Criticality' | 'Health';

export interface AssessmentCount {
  kind: AssessmentKind;
  label: string;
  /** In-service assets with a current assessment (null when the API gives no count). */
  assessed: number | null;
  /** Overdue or due within DUE_WINDOW_DAYS (includes overdue). */
  due: number | null;
  overdue: number | null;
  definition: string;
}

export type DueBand = 'Overdue' | 'Due Soon' | 'Not Due' | 'Not Scheduled';

function isoDay(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

/** Same rule as dueState() on the Status & Condition page. nextDue is an ISO date / date-time. */
export function dueBand(nextDue: string | null | undefined, inService = true, windowDays = DUE_WINDOW_DAYS): DueBand {
  if (!nextDue || !inService) return 'Not Scheduled';
  const due = nextDue.slice(0, 10);
  const today = new Date();
  const soon = new Date();
  soon.setDate(soon.getDate() + windowDays);
  return due < isoDay(today) ? 'Overdue' : due <= isoDay(soon) ? 'Due Soon' : 'Not Due';
}
