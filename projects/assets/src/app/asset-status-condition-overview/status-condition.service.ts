import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { ASSET_API, MEDIA_API } from '../services/asset-api';
import { dueBand } from './asset-state';

/** Statuses an asset can be given on the Asset Status & Condition pages. */
export const OPERATIONAL_STATUSES = ['Active', 'Under Maintenance', 'Out of Service'] as const;
export const PHYSICAL_CONDITIONS = ['Excellent', 'Good', 'Fair', 'Poor', 'Critical'] as const;

/** Operational Status Master row (Administration › Master Data › Asset Status & Condition). */
export interface StatusMasterRow {
  code: string;
  name: string;
  meaning: string;
  color: string;
  sortOrder: number;
  /** Counts as available for operation (Operational Assets KPI). */
  operational: boolean;
}

/** The statuses the API accepts (GET /options statuses), with their meaning. */
export const STATUS_MASTER: StatusMasterRow[] = [
  { code: 'ACT', name: 'Active', meaning: 'Available for intended operation', color: '#16a34a', sortOrder: 1, operational: true },
  { code: 'UMT', name: 'Under Maintenance', meaning: 'Temporarily unavailable due to planned / corrective maintenance', color: '#d97706', sortOrder: 2, operational: false },
  { code: 'OOS', name: 'Out of Service', meaning: 'Unavailable for operation', color: '#dc2626', sortOrder: 3, operational: false },
];

/** Condition Master: score ranges are illustrative; they are not Health Score ranges. */
export const CONDITION_MASTER: { name: string; min: number; max: number; meaning: string; color: string }[] = [
  { name: 'Excellent', min: 90, max: 100, meaning: 'Near-new or exceptionally good condition', color: '#15803d' },
  { name: 'Good', min: 75, max: 89, meaning: 'Normal operating condition', color: '#16a34a' },
  { name: 'Fair', min: 50, max: 74, meaning: 'Some deterioration', color: '#d97706' },
  { name: 'Poor', min: 25, max: 49, meaning: 'Significant deterioration', color: '#ea580c' },
  { name: 'Critical', min: 0, max: 24, meaning: 'Severe deterioration or immediate attention required', color: '#dc2626' },
];

/** Status Transition Rules: the statuses each status may change to. */
export const STATUS_TRANSITIONS: Record<string, string[]> = {
  Active: ['Under Maintenance', 'Out of Service'],
  'Under Maintenance': ['Active', 'Out of Service'],
  'Out of Service': ['Active', 'Under Maintenance'],
};

/** One row of the Status Transition Rules table: from → to, allowed, approval and what triggers it. */
export interface StatusTransitionRule {
  from: string;
  to: string;
  allowed: boolean;
  requiresApproval: boolean;
  trigger: string;
}

/** Every submitted status change goes through the approval levels (the API's rule); high-impact moves also need a justification. */
export const STATUS_TRANSITION_RULES: StatusTransitionRule[] = [
  { from: 'Active', to: 'Under Maintenance', allowed: true, requiresApproval: true, trigger: 'Maintenance work order started' },
  { from: 'Active', to: 'Out of Service', allowed: true, requiresApproval: true, trigger: 'Manual (Critical & High assets need a justification)' },
  { from: 'Under Maintenance', to: 'Active', allowed: true, requiresApproval: true, trigger: 'Work order completed + functional test' },
  { from: 'Under Maintenance', to: 'Out of Service', allowed: true, requiresApproval: true, trigger: 'Fault found during maintenance' },
  { from: 'Out of Service', to: 'Active', allowed: true, requiresApproval: true, trigger: 'Return to service after verification (justification required)' },
  { from: 'Out of Service', to: 'Under Maintenance', allowed: true, requiresApproval: true, trigger: 'Corrective work order raised' },
  { from: 'Any', to: 'Disposed', allowed: false, requiresApproval: false, trigger: 'Not an operational status: Disposed is a Lifecycle Stage (Asset Disposal workflow)' },
  { from: 'Any', to: 'Retired', allowed: false, requiresApproval: false, trigger: 'Not an operational status: Retired is a Lifecycle Stage (Asset Lifecycle)' },
  { from: 'Tracking Status', to: 'Operational Status', allowed: false, requiresApproval: false, trigger: 'Tracker offline / stale updates Tracking Status only' },
];

/** The 8 separate state dimensions of an asset and their value sets. */
export const STATE_DIMENSIONS: { name: string; owner: string; source: string; values: string[]; note: string }[] = [
  { name: 'Lifecycle Stage', owner: 'Asset Lifecycle', source: 'BE', values: ['Procured', 'Installed', 'In Service', 'Retired', 'Disposed'], note: 'Disposed / Retired live here, never in Operational Status' },
  { name: 'Operational Status', owner: 'Status & Condition', source: 'FE', values: ['Active', 'Under Maintenance', 'Out of Service'], note: 'Changed via Status Transition Rules' },
  { name: 'Physical Condition', owner: 'Condition Service', source: 'FE', values: ['Excellent', 'Good', 'Fair', 'Poor', 'Critical'], note: 'From Inspection / Maintenance assessments' },
  { name: 'Health Score', owner: 'Health Calculation Engine', source: 'BE', values: ['0–100', 'Not Assessed'], note: 'Calculated; missing inputs never count as healthy' },
  { name: 'Criticality', owner: 'Asset Criticality', source: 'BE', values: ['Critical', 'High', 'Medium', 'Low'], note: 'Weighted assessment; separate from health' },
  { name: 'Custody Status', owner: 'Assignment / Movement & Custody', source: 'LM', values: ['Available', 'Assigned', 'Checked Out', 'In Transit'], note: 'Read-only here' },
  { name: 'Tracking Status', owner: 'Tracking & IoT', source: 'FD', values: ['Online', 'Offline', 'Stale', 'Not Tracked'], note: 'Tracker offline changes this only' },
  { name: 'Verification Status', owner: 'Audit & Verification', source: 'BE', values: ['Verified', 'Unverified', 'Missing', 'Discrepancy'], note: 'From the last physical verification' },
];

/** What a submitted change must satisfy (shown in the Update form; the API validates the same on save). */
export interface ChangeRuleInput {
  newStatus: string | null;
  newCondition: string | null;
  reasonCode: string | null;
  remarks: string | null;
  assessmentMethod: string | null;
  assessmentSource: string | null;
  assessedBy: string | null;
  conditionAssessmentDate: string | null;
  evidenceCount: number;
}

/**
 * Status and condition are updated independently: either or both. Returns blocking errors and, when the change is
 * high impact (same rule as the API's HighImpactReasons), why it needs a justification.
 */
export function changeRules(asset: StatusConditionAsset, c: ChangeRuleInput): { errors: string[]; approvalReasons: string[] } {
  const errors: string[] = [];
  const approvalReasons: string[] = [];
  const statusChange = !!c.newStatus && c.newStatus !== asset.status;
  const conditionGiven = !!c.newCondition;
  if (!c.newStatus && !conditionGiven) errors.push('Choose a new operational status, a new condition, or both.');
  if (statusChange && asset.lifecycleState && asset.lifecycleState !== 'In Service') {
    errors.push(`The asset is ${asset.lifecycleState.toLowerCase()} (a lifecycle state); its operational status can't be changed here.`);
  }
  if (statusChange && !c.reasonCode) errors.push('Choose the reason / failure code for the status change.');
  if (conditionGiven) {
    if (!c.assessmentMethod) errors.push('Choose the assessment method for the condition assessment.');
    if (!c.assessmentSource) errors.push('Choose the assessment source.');
    if (!c.assessedBy && c.assessmentSource !== 'IoT') errors.push('Enter who assessed the condition (needed for manual assessments).');
  }
  const critical = asset.criticality === 'Critical' || asset.criticality === 'High';
  if (statusChange && c.newStatus === 'Out of Service' && critical) approvalReasons.push(`${asset.criticality} asset taken out of service`);
  if (statusChange && asset.status === 'Out of Service' && c.newStatus === 'Active') approvalReasons.push('Return to service needs verification');
  if (statusChange && asset.status === 'In Repair' && c.newStatus === 'Out of Service') approvalReasons.push('Repair not possible: asset taken out of service');
  if (c.newCondition === 'Critical' && asset.condition !== 'Critical') approvalReasons.push('Condition downgraded to Critical');
  if (approvalReasons.length && !(c.remarks ?? '').trim()) errors.push('Enter the justification for this high-impact change.');
  return { errors, approvalReasons };
}

export type DueState = 'Overdue' | 'Due Soon' | 'Not Due' | 'Not Scheduled';

/** Assessment due status: overdue, due within 30 days, not due, or not scheduled (same rule as the API's due filter). */
export function dueState(a: StatusConditionAsset): DueState {
  return dueBand(a.nextAssessmentDue, !a.lifecycleState || a.lifecycleState === 'In Service');
}


export type ChangeState = 'Draft' | 'Pending Approval' | 'Approved' | 'Rejected';
export type ApprovalStatus = 'Not Started' | 'Pending' | 'Approved' | 'Rejected';

/** GET /api/asset-status-condition/options */
export interface StatusConditionOptions {
  statuses: string[];
  conditions: string[];
  states: string[];
  reasons: string[];
  assessmentMethods: string[];
  assessmentSources: string[];
  operationalImpacts: string[];
  downtimeUnits: string[];
  approvalLevels: { level: number; role: string }[];
  /** Narrows the Reason dropdown to the chosen new status. */
  reasonsByStatus: Record<string, string[]>;
  /** Narrows the Operational Impact dropdown to the chosen new status. */
  impactsByStatus: Record<string, string[]>;
  /** Narrows the Assessment Method dropdown to the chosen source. */
  methodsBySource: Record<string, string[]>;
}

/** GET /api/asset-status-condition/assets/{id}/lookups: dropdown data tied to one asset. */
export interface StatusConditionLookups {
  workOrders: { workOrderId: string; title: string | null; workType: string | null; priority: string | null; status: string | null; scheduledDate: string | null }[];
  inspections: { code: string; name: string; kind: string }[];
  failureReasons: { code: string; name: string; category: string; severity: string }[];
}

/** GET /api/asset-status-condition/summary */
export interface StatusConditionSummary {
  totalAssets: number;
  operationalAssets: number;
  underMaintenance: number;
  outOfService: number;
  poorOrCritical: number;
  assessmentsDue: number;
  pendingApprovals: number;
  assessmentDueWithinDays: number;
}

/** A registered asset with its current status and condition. */
export interface StatusConditionAsset {
  assetRegistrationId: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  siteName: string | null;
  locationPath: string | null;
  criticality: string | null;
  imageUrl: string | null;
  manufacturer: string | null;
  model: string | null;
  status: string | null;
  condition: string | null;
  healthScore: number | null;
  lastAssessmentDate: string | null;
  lastAssessmentSource: string | null;
  nextAssessmentDue: string | null;
  pendingChangeId: string | null;
  pendingChangeNumber: string | null;
  /** Lifecycle state (In Service, Retired, Disposed), separate from the operational status. */
  lifecycleState: string | null;
  /** User or system that made the latest applied change. */
  lastUpdatedBy: string | null;
}

export interface Evidence {
  name: string;
  url: string | null;
  kind: 'File' | 'Link';
  sizeBytes: number | null;
  addedBy?: string | null;
  addedAt?: string | null;
}

export interface Approval {
  level: number;
  role: string;
  approver: string | null;
  status: ApprovalStatus;
  actedBy: string | null;
  actedAt: string | null;
  comments: string | null;
}

export interface StatusConditionChange {
  id: string;
  changeNumber: string;
  assetRegistrationId: string;
  assetTag: string | null;
  assetName: string | null;
  siteName: string | null;
  previousStatus: string | null;
  newStatus: string;
  statusEffectiveFrom: string | null;
  previousCondition: string | null;
  newCondition: string;
  conditionAssessmentDate: string | null;
  reasonCode: string | null;
  assessmentMethod: string | null;
  assessmentSource: string | null;
  assessedBy: string | null;
  nextAssessmentDue: string | null;
  remarks: string | null;
  operationalImpact: string | null;
  relatedWorkOrder: string | null;
  relatedInspection: string | null;
  downtimeEstimate: number | null;
  downtimeUnit: string | null;
  evidence: Evidence[];
  state: ChangeState;
  submittedBy: string | null;
  submittedAt: string | null;
  approvals: Approval[];
  appliedAt: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
}

/** Body of POST / PUT /changes. */
export interface SaveChangeRequest {
  assetRegistrationId: string;
  newStatus: string | null;
  statusEffectiveFrom: string | null;
  newCondition: string | null;
  conditionAssessmentDate: string | null;
  reasonCode: string | null;
  assessmentMethod: string | null;
  assessmentSource: string | null;
  assessedBy: string | null;
  nextAssessmentDue: string | null;
  remarks: string | null;
  operationalImpact: string | null;
  relatedWorkOrder: string | null;
  relatedInspection: string | null;
  downtimeEstimate: number | null;
  downtimeUnit: string | null;
  evidence: Evidence[];
  approvers: (string | null)[];
  submit: boolean;
}

export interface Paged<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface ListFilters {
  search?: string;
  site?: string;
  category?: string;
  assetType?: string;
  criticality?: string;
  /** Source of the last assessment. */
  source?: string;
  /** Overdue | Due Soon | Not Due | Not Scheduled */
  due?: string;
  /** Last assessment (assets) or change date (changes) range, yyyy-mm-dd. */
  from?: string;
  to?: string;
  /** Change history: status changes or condition assessments. */
  kind?: 'status' | 'condition';
  status?: string;
  condition?: string;
  state?: string;
  assetRegistrationId?: string;
  page?: number;
  pageSize?: number;
}

function toParams(filters: ListFilters): HttpParams {
  let params = new HttpParams();
  for (const [key, value] of Object.entries(filters)) {
    if (value !== undefined && value !== null && `${value}`.trim() !== '') params = params.set(key, `${value}`.trim());
  }
  return params;
}

/** Asset Status & Condition API (/api/asset-status-condition) through the gateway. */
@Injectable({ providedIn: 'root' })
export class StatusConditionService {
  private readonly api = `${ASSET_API}asset-status-condition`;

  constructor(private http: HttpClient) {}

  options(): Observable<StatusConditionOptions> {
    return this.http.get<StatusConditionOptions>(`${this.api}/options`);
  }

  summary(): Observable<StatusConditionSummary> {
    return this.http.get<StatusConditionSummary>(`${this.api}/summary`);
  }

  assets(filters: ListFilters): Observable<Paged<StatusConditionAsset>> {
    return this.http.get<Paged<StatusConditionAsset>>(`${this.api}/assets`, { params: toParams(filters) });
  }

  /** By asset registration id or asset tag. */
  asset(idOrTag: string): Observable<StatusConditionAsset> {
    return this.http.get<StatusConditionAsset>(`${this.api}/assets/${encodeURIComponent(idOrTag)}`);
  }

  /** The asset's work orders and inspections, and the failure reasons master data. */
  lookups(idOrTag: string): Observable<StatusConditionLookups> {
    return this.http.get<StatusConditionLookups>(`${this.api}/assets/${encodeURIComponent(idOrTag)}/lookups`);
  }

  changes(filters: ListFilters): Observable<Paged<StatusConditionChange>> {
    return this.http.get<Paged<StatusConditionChange>>(`${this.api}/changes`, { params: toParams(filters) });
  }

  change(id: string): Observable<StatusConditionChange> {
    return this.http.get<StatusConditionChange>(`${this.api}/changes/${encodeURIComponent(id)}`);
  }

  /** Creates the change, or updates it when an id is given (drafts and rejected changes only). */
  save(id: string | null, body: SaveChangeRequest): Observable<StatusConditionChange> {
    return id
      ? this.http.put<StatusConditionChange>(`${this.api}/changes/${encodeURIComponent(id)}`, body)
      : this.http.post<StatusConditionChange>(`${this.api}/changes`, body);
  }

  deleteDraft(id: string): Observable<void> {
    return this.http.delete<void>(`${this.api}/changes/${encodeURIComponent(id)}`);
  }

  approve(id: string, comments: string): Observable<StatusConditionChange> {
    return this.http.post<StatusConditionChange>(`${this.api}/changes/${encodeURIComponent(id)}/approve`, { comments });
  }

  reject(id: string, comments: string): Observable<StatusConditionChange> {
    return this.http.post<StatusConditionChange>(`${this.api}/changes/${encodeURIComponent(id)}/reject`, { comments });
  }

  /** POST to the Media service's /api/media/upload; resolves to the stored file's URL. */
  upload(file: File): Observable<string> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('category', 'asset-documents');
    return this.http.post<{ url: string }>(`${MEDIA_API}upload`, form).pipe(map((res) => res.url));
  }
}

/** Pill colour class (from the Status & Condition stylesheet) of a status. */
export function statusTone(status: string | null | undefined): string {
  if (status === 'Active') return 'pill--good';
  if (status === 'Under Maintenance') return 'pill--warn';
  if (status === 'Out of Service' || status === 'Disposed') return 'pill--critical';
  return 'pill--serious';
}

/** Pill colour class of a condition. */
export function conditionTone(condition: string | null | undefined): string {
  if (condition === 'Excellent' || condition === 'Good') return 'pill--good';
  if (condition === 'Fair') return 'pill--warn';
  if (condition === 'Poor') return 'pill--serious';
  if (condition === 'Critical') return 'pill--critical';
  return '';
}

export function stateTone(state: string | null | undefined): string {
  if (state === 'Approved') return 'pill--good';
  if (state === 'Pending Approval') return 'pill--warn';
  if (state === 'Rejected') return 'pill--critical';
  return '';
}

/** "15 Nov 2026" in the viewer's time zone; "-" when empty. */
export function formatDate(iso: string | null | undefined): string {
  if (!iso) return '-';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '-';
  return d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** "15 Nov 2026, 10:30". */
export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return '-';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '-';
  return `${formatDate(iso)}, ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}
