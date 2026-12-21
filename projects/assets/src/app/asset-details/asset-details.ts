/**
 * Detail data for each register asset (DEMO MODE): one JSON template per asset TYPE (templates/), filled with the asset's
 * own values from the shared sample dataset. A template is loaded on demand, so only the asset being viewed is downloaded.
 * The pages copy what they load, so edits stay in the page and never change these files.
 */

import { SAMPLE_ASSETS, SampleAsset, isMockMode, sampleAssetByTag } from 'shared-ui';

// ===== Documents =====

/** One uploaded file of a document; the last entry is the current version. */
export interface DocVersion {
  version: string;
  /** Local date-time, yyyy-MM-ddTHH:mm. */
  uploadedAt: string;
  uploadedBy: string;
  /** Bytes. */
  size: number;
  note: string;
  /** Present for files uploaded in this session; the sample records have none. */
  file?: File;
}

export interface AssetDocument {
  id: number;
  name: string;
  type: string;
  stage: string;
  description: string;
  tags: string[];
  /** yyyy-MM-dd, or '' when the document does not expire. */
  expiryDate: string;
  draft: boolean;
  /** Empty for a draft that has no file yet. */
  versions: DocVersion[];
  /** Sample preview only: page count and the cover wording. */
  pages: number;
  issuer: string;
  coverTitle: string;
  coverSubtitle: string;
  showAssetImage: boolean;
  /** Asset the document belongs to; set when loaded, so documents of several assets can be listed together. */
  assetTag?: string;
}

// ===== Images =====

export interface ImageEvent {
  action: string;
  by: string;
  /** Local date-time, yyyy-MM-ddTHH:mm. */
  at: string;
}

export interface AssetImage {
  id: number;
  title: string;
  description: string;
  type: string;
  tags: string[];
  uploadedBy: string;
  /** Local date-time, yyyy-MM-ddTHH:mm. */
  uploadedAt: string;
  location: string;
  fileName: string;
  /** Bytes. */
  size: number;
  width: number;
  height: number;
  remarks: string;
  /** Public path of a sample image, or a blob: URL of a file uploaded in this session. */
  src: string;
  file?: File;
  history: ImageEvent[];
  /** Asset the image belongs to; set when loaded, so images of several assets can be listed together. */
  assetTag?: string;
  /** Upload the image came in with; images uploaded together share it. */
  batch?: string;
}

// ===== Status & condition =====

export type Condition = 'Excellent' | 'Good' | 'Fair' | 'Poor' | 'Critical';
export type AlertSeverity = 'Critical' | 'Warning';
export type AlertStatus = 'Open' | 'Monitoring' | 'Acknowledged' | 'Resolved';

export interface Assessment {
  id: number;
  /** yyyy-MM-dd */
  date: string;
  assessedBy: string;
  overall: Condition;
  healthScore: number;
  physical: Condition;
  performance: Condition;
  safety: Condition;
  remarks: string;
}

export interface TimelineEvent {
  date: string;
  title: string;
  by?: string;
  status?: string;
  condition?: Condition;
}

export interface Reading {
  label: string;
  value: number;
  unit: string;
  /** Normal operating band; outside it the reading is a warning. */
  min?: number;
  max?: number;
  /** Gauge scale for the bar; readings without one show no bar. */
  scaleMax?: number;
  decimals?: number;
}

export interface AlertItem {
  id: number;
  severity: AlertSeverity;
  message: string;
  raisedAt: string;
  status: AlertStatus;
}

export interface EnvReading {
  parameter: string;
  value: number;
  unit: string;
  limit: number;
  /** 'max': value must stay at or below the limit; 'min': at or above. */
  limitType: 'max' | 'min';
  measuredOn: string;
}

export interface MonthMetric {
  month: string;
  availability: number;
  utilization: number;
  runningHours: number;
  /** Fuel, energy or output for the month; the column heading is StatusData.consumptionLabel. */
  consumption: number;
  downtime: number;
  failures: number;
}

export interface OperationalDetails {
  status: string;
  statusSince: string;
  operatingMode: string;
  /** What the load figure measures for this kind of asset, e.g. "Current Load" (kW) or "Supply Airflow" (m³/h). */
  loadLabel: string;
  currentLoad: number;
  loadUnit: string;
  capacityLabel: string;
  ratedCapacity: number;
  ratedUnit: string;
  /**
   * Converts the rated capacity into load units for the "% of rated" figure (0.8 turns a generator's kVA into kW).
   * Null when the two cannot be compared, e.g. a laptop's battery charge against its capacity in Wh.
   */
  capacityFactor: number | null;
  runningHours: number;
  lastStart: string;
  lastStop: string;
  location: string;
  controlledBy: string;
  remarks: string;
}

export interface LifecycleInfo {
  stage: string;
  commissionedOn: string;
  expectedLifeYears: number;
  /** yyyy-MM-dd, or '' when none is planned. */
  nextAssessment: string;
  nextMaintenance: string;
}

export interface StatusData {
  availability: number;
  utilization: number;
  lastMaintenance: string;
  operational: OperationalDetails;
  operatingModes: string[];
  lifecycle: LifecycleInfo;
  readingsUpdatedAt: string;
  readings: Reading[];
  alerts: AlertItem[];
  environment: EnvReading[];
  consumptionLabel: string;
  performance: MonthMetric[];
  assessments: Assessment[];
  timeline: TimelineEvent[];
}

// ===== Relationships =====

/** Equipment linked to the asset that is not itself in the register (its location, parts, connected plant). */
export interface RelatedPart {
  tag: string;
  name: string;
  category: string;
  location: string;
  condition: 'Good' | 'Fair' | 'Poor' | '';
  /** Icon name from the Relationships page's icon set. */
  icon: string;
}

export interface RelationshipLink {
  id: number;
  /** Tag of a RelatedPart or of another register asset. */
  tag: string;
  type: 'Parent Asset' | 'Connected Asset' | 'Supporting Asset' | 'Component';
  direction: 'Parent' | 'Child' | 'Sibling';
  /** ISO dates (yyyy-mm-dd); `to` is empty while the link is open. */
  since: string;
  to: string;
  status: 'Active' | 'Inactive';
  description: string;
  reference: string;
  remarks: string;
}

// ===== Criticality =====

export type CriticalityLevel = 'Critical' | 'High' | 'Medium' | 'Low';
export type MitigationStatus = 'Open' | 'In Progress' | 'Completed';

/** One weighted criterion. Weighted score = weight × score ÷ 5, so the weights (summing to 100) give a total out of 100. */
export interface CriticalityCriterion {
  key: string;
  name: string;
  /** Percent. */
  weight: number;
  /** 1-5 in half steps. */
  score: number;
  justification: string;
}

export interface CriticalityImpact {
  downtimeCostPerHour: number;
  currency: string;
  /** Mean time to repair. */
  mttrHours: number;
  redundancy: string;
  spares: string;
  failureScenario: string;
  affectedServices: string[];
}

export interface Mitigation {
  id: number;
  action: string;
  owner: string;
  /** yyyy-MM-dd */
  dueDate: string;
  status: MitigationStatus;
  /** Criticality expected once the action is in place. */
  reducesTo: CriticalityLevel;
}

export interface CriticalityReview {
  date: string;
  score: number;
  level: CriticalityLevel;
  likelihood: number;
  consequence: number;
  assessedBy: string;
  approvedBy: string;
  remarks: string;
}

export interface CriticalityData {
  level: CriticalityLevel;
  /** Out of 100. */
  score: number;
  assessmentDate: string;
  validUntil: string;
  /** yyyy-MM-dd, or '' when no review is planned (e.g. a disposed asset). */
  nextReview: string;
  assessedBy: string;
  approvedBy: string;
  method: string;
  reviewFrequency: string;
  department: string;
  assetGroup: string;
  remarks: string;
  /** Position on the 5 × 5 risk matrix, 1 (very low) to 5 (very high). */
  likelihood: number;
  consequence: number;
  criteria: CriticalityCriterion[];
  impact: CriticalityImpact;
  mitigations: Mitigation[];
  /** Earlier assessments, newest first. */
  history: CriticalityReview[];
}

// ===== Health score =====

export type HealthStatus = 'Healthy' | 'Good' | 'Fair' | 'Poor' | 'Critical';

/** One part of the health score. The score is the weighted average of the parts (weights sum to 100). */
export interface HealthComponent {
  key: string;
  name: string;
  weight: number;
  /** Percent. */
  score: number;
}

export interface HealthRecord {
  /** yyyy-MM-dd */
  date: string;
  score: number;
  status: HealthStatus;
  trigger: 'Scheduled' | 'Event' | 'Manual';
  comments: string;
  assessedBy: string;
}

export interface HealthInsight {
  type: 'success' | 'info' | 'warning';
  text: string;
}

export interface MaintenanceTask {
  task: string;
  frequency: string;
  lastDone: string;
  /** yyyy-MM-dd, or '' when nothing is scheduled (asset stored or disposed). */
  nextDue: string;
  owner: string;
}

export interface HealthData {
  /** Out of 100. */
  score: number;
  status: HealthStatus;
  grade: string;
  assessmentDate: string;
  /** yyyy-MM-dd, or '' when none is planned. */
  nextAssessment: string;
  assessedBy: string;
  method: string;
  remarks: string;
  breakdown: HealthComponent[];
  /** Monthly assessments, newest first. */
  history: HealthRecord[];
  insights: HealthInsight[];
  maintenancePlan: MaintenanceTask[];
}

// ===== The file =====

export interface AssetDetail {
  tag: string;
  documents: AssetDocument[];
  /** Document opened in the preview pane on arrival. */
  previewDocumentId: number | null;
  images: AssetImage[];
  /** Image used as the asset photo in the Images page header. */
  headerImageId: number;
  status: StatusData;
  relationships: { parts: RelatedPart[]; links: RelationshipLink[] };
  criticality: CriticalityData;
  health: HealthData;
}

type Loader = () => Promise<{ default: unknown }>;

/** One detail template per asset type (see SAMPLE_TYPES); a template is filled with the asset's own tag, name, site and dates. */
const TEMPLATES: Record<string, Loader> = {
  gen: () => import('./templates/gen.json'),
  chl: () => import('./templates/chl.json'),
  ahu: () => import('./templates/ahu.json'),
  ac: () => import('./templates/ac.json'),
  ups: () => import('./templates/ups.json'),
  trf: () => import('./templates/trf.json'),
  sol: () => import('./templates/sol.json'),
  flt: () => import('./templates/flt.json'),
  pjk: () => import('./templates/pjk.json'),
  trl: () => import('./templates/pjk.json'),
  fpm: () => import('./templates/fpm.json'),
  fap: () => import('./templates/fap.json'),
  cdm: () => import('./templates/cdm.json'),
  cbl: () => import('./templates/cbl.json'),
  lap: () => import('./templates/lap.json'),
};

/** The day the templates were written; every date in a template is shifted by (today - this) so it looks current. */
const TEMPLATE_ANCHOR = Date.UTC(2026, 9, 15);
const DAY_MS = 86_400_000;

const esc = (v: string) => JSON.stringify(v).slice(1, -1);

/** A same-site asset of the given type other than `self` (else any other of that type, else self): the target of relationship links. */
function relatedAsset(typeKey: string, self: SampleAsset): SampleAsset {
  const same = SAMPLE_ASSETS.filter((a) => a.typeKey === typeKey && a.id !== self.id && a.status !== 'Disposed');
  return same.find((a) => a.siteId === self.siteId) ?? same[0] ?? self;
}

function shiftDates(text: string, days: number): string {
  return text.replace(/"(\d{4})-(\d{2})-(\d{2})((?:T[\d:.]+Z?)?)"/g, (_m, y, mo, d, rest) => {
    const t = new Date(Date.UTC(+y, +mo - 1, +d) + days * DAY_MS);
    return `"${t.getUTCFullYear()}-${String(t.getUTCMonth() + 1).padStart(2, '0')}-${String(t.getUTCDate()).padStart(2, '0')}${rest}"`;
  });
}

function healthStatus(score: number): HealthStatus {
  return score >= 85 ? 'Healthy' : score >= 70 ? 'Good' : score >= 55 ? 'Fair' : score >= 40 ? 'Poor' : 'Critical';
}

function fill(template: unknown, a: SampleAsset): AssetDetail {
  const today = new Date();
  const shift = Math.round((Date.UTC(today.getFullYear(), today.getMonth(), today.getDate()) - TEMPLATE_ANCHOR) / DAY_MS);
  let text = JSON.stringify(template);
  text = text.replace(/\{\{rel:(\w+):(tag|name)\}\}/g, (_m, key: string, field: string) => esc(field === 'tag' ? relatedAsset(key, a).tag : relatedAsset(key, a).name));
  const values: Record<string, string> = {
    tag: a.tag, name: a.name, mf: a.manufacturer, model: a.model, serial: a.serial, vendor: a.vendor, site: a.siteName, building: a.building,
    location: `${a.siteName} - ${a.area}`, num: String(a.id).padStart(4, '0'), loc: a.siteName.replace(/[^A-Za-z]/g, '').toUpperCase().slice(0, 12),
  };
  text = text.replace(/\{\{(\w+)\}\}/g, (m, k: string) => (k in values ? esc(values[k]) : m));
  const d = JSON.parse(shiftDates(text, shift)) as AssetDetail;
  // the asset's own register values win over the template's
  d.tag = a.tag;
  d.status.lastMaintenance = a.lastService;
  d.status.operational.status = a.status;
  d.status.lifecycle.commissionedOn = a.purchaseDate;
  d.status.lifecycle.nextMaintenance = a.nextService;
  d.criticality.level = a.criticality;
  d.criticality.department = a.department;
  d.health.score = a.health;
  d.health.status = healthStatus(a.health);
  if (!a.nextService) d.health.nextAssessment = '';
  return d;
}

const cache = new Map<string, Promise<AssetDetail | null>>();

/** Loads an asset's detail data; resolves to null when the asset is unknown (or in api mode, which has no mock data). */
export function loadAssetDetail(tag: string): Promise<AssetDetail | null> {
  let pending = cache.get(tag);
  if (!pending) {
    const asset = isMockMode() ? sampleAssetByTag(tag) : undefined;
    const loader = asset ? TEMPLATES[asset.typeKey] : undefined;
    // Wrapped in the global Promise so the result is seen by Angular's change detection
    pending = loader
      ? Promise.resolve(loader()).then(
          (m) => fill(m.default, asset!),
          () => {
            cache.delete(tag); // let a later visit retry a failed download
            return null;
          },
        )
      : Promise.resolve(null);
    cache.set(tag, pending);
  }
  return pending;
}

/** A deep copy the pages can edit freely. */
export function cloneDetail<T>(value: T): T {
  return structuredClone(value);
}
