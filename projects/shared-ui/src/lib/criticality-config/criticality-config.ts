import { Injectable, WritableSignal, computed, signal } from '@angular/core';

/**
 * Asset Criticality Configuration (Master Data Management → Asset Criticality Configuration), shared by every module.
 *
 * Criticality measures the consequence of an asset failing (and whether there is an alternative), not its condition
 * or health. Assets → Asset Criticality scores each criterion 1–5 against a weighted template:
 *   score = Σ (rating ÷ 5 × weight)  → 20 (all ratings 1) … 100 (all ratings 5)
 * and maps the score to a level through the score bands. Mandatory overrides force a level for safety-critical or
 * legally essential assets, the approval matrix routes the assessment, and the reassessment rules set the next review.
 *
 * The criticality levels themselves (names, colours, maintenance priority) are the Criticality master.
 */

export type CriticalityLevelName = 'Critical' | 'High' | 'Medium' | 'Low';
export type ConfigStatus = 'Active' | 'Inactive';

/** Levels from most to least critical. */
export const CRITICALITY_LEVEL_NAMES: CriticalityLevelName[] = ['Critical', 'High', 'Medium', 'Low'];

export const CRITICALITY_LEVEL_COLORS: Record<CriticalityLevelName, string> = {
  Critical: '#C62828',
  High: '#EF6C00',
  Medium: '#F9A825',
  Low: '#2E7D32',
};

/** 4 = Critical … 1 = Low (0 = unknown). */
export function criticalityRank(level: string | null | undefined): number {
  const i = CRITICALITY_LEVEL_NAMES.indexOf(level as CriticalityLevelName);
  return i < 0 ? 0 : CRITICALITY_LEVEL_NAMES.length - i;
}

// ===== Masters =====

/** Assessment Criteria master: one consequence dimension rated 1 (lowest impact) to 5 (highest). */
export interface CriticalityCriterionDef {
  key: string;
  name: string;
  description: string;
  /** What ratings 1…5 mean, index 0 = rating 1. */
  guide: string[];
  status: ConfigStatus;
}

export interface TemplateCriterion {
  key: string;
  /** Percent; a template's weights total 100. */
  weight: number;
  mandatory: boolean;
}

/** Assessment Template: industry-specific criteria and weightages. Saving a change creates a new version. */
export interface CriticalityTemplate {
  code: string;
  name: string;
  industry: string;
  description: string;
  /** Asset categories that use this template by default; empty = any category. */
  categories: string[];
  criteria: TemplateCriterion[];
  version: number;
  isDefault: boolean;
  status: ConfigStatus;
}

/** Score band: scores from `min` (inclusive) up to the next band's min map to `level`. */
export interface ScoreBand {
  level: CriticalityLevelName;
  min: number;
}

/** Scoring rule that forces a level regardless of the weighted total (approved organisational policy). */
export interface MandatoryOverride {
  id: string;
  label: string;
  /** Applies to these categories / asset types (either list may match; both empty = never). */
  categories: string[];
  assetTypes: string[];
  level: CriticalityLevelName;
  status: ConfigStatus;
}

export type ApprovalScenario =
  | 'initial-low-medium'
  | 'initial-high'
  | 'initial-critical'
  | 'downgrade-from-critical'
  | 'downgrade-from-high'
  | 'downgrade-other'
  | 'no-change';

/** Approval Matrix row: who approves an assessment in this scenario (one approval step per role, in order). */
export interface ApprovalRule {
  scenario: ApprovalScenario;
  label: string;
  approvers: string[];
  justificationRequired: boolean;
}

export interface ReassessmentTrigger {
  key: string;
  label: string;
  status: ConfigStatus;
}

export interface CriticalityConfig {
  criteria: CriticalityCriterionDef[];
  templates: CriticalityTemplate[];
  /** Highest band first. */
  bands: ScoreBand[];
  /** Increases whenever the bands change; stored on each assessment. */
  scoringVersion: number;
  overrides: MandatoryOverride[];
  approvals: ApprovalRule[];
  /** Months until the next review, per level. */
  reviewMonths: Record<CriticalityLevelName, number>;
  triggers: ReassessmentTrigger[];
  /** Roles that may create assessments. */
  assessorRoles: string[];
  /** Roles that may approve assessments. */
  approverRoles: string[];
  /** Designated roles may publish without approval (only when enabled; overrides and downgrades always need approval). */
  directPublish: { enabled: boolean; roles: string[] };
}

/** Approver roles offered in the approval matrix. 'Asset Owner' is the asset's custodian. */
export const CRITICALITY_APPROVER_ROLES = [
  'Asset Owner',
  'Authorized Assessor',
  'Maintenance Manager',
  'Risk / Operations Authority',
  'Operations Director',
  'HSE Manager',
];

/** People who can be named as approvers (demo directory). */
export const CRITICALITY_PEOPLE: { name: string; role: string }[] = [
  { name: 'Imran Shaikh', role: 'Maintenance Manager' },
  { name: 'Layla Hassan', role: 'Risk / Operations Authority' },
  { name: 'Isha Vermai', role: 'Operations Director' },
  { name: 'Meera Iyer', role: 'HSE Manager' },
  { name: 'Demo Admin', role: 'Authorized Assessor' },
  { name: 'Kabir Shah', role: 'Authorized Assessor' },
  { name: 'Kabir Shah', role: 'Asset Owner' },
  { name: 'Vikram Joshi', role: 'Asset Owner' },
  { name: 'Kabir Shah', role: 'Asset Owner' },
];

const guide = (...g: string[]) => g;

export const DEFAULT_CRITICALITY_CONFIG: CriticalityConfig = {
  criteria: [
    {
      key: 'safety', name: 'Safety & Human Impact', status: 'Active',
      description: 'Harm to people (staff, patients, public) if the asset fails or is unavailable.',
      guide: guide('No safety effect', 'Minor first-aid injury possible', 'Medical treatment injury possible', 'Serious injury or loss of a life-safety function', 'Fatality or loss of essential life-safety service'),
    },
    {
      key: 'operational', name: 'Operational / Production Impact', status: 'Active',
      description: 'Interruption of operations, production or essential services.',
      guide: guide('No effect on operations', 'Minor delay, easily worked around', 'Partial loss of a process or service', 'Stops a production line or key service', 'Stops the site or an essential service'),
    },
    {
      key: 'financial', name: 'Financial Impact', status: 'Active',
      description: 'Lost revenue, repair cost, penalties and downtime cost.',
      guide: guide('Negligible cost', 'Up to INR 10k', 'INR 10k – 100k', 'INR 100k – 1M', 'Over INR 1M'),
    },
    {
      key: 'environmental', name: 'Environmental Impact', status: 'Active',
      description: 'Release, spill, emission or other environmental harm.',
      guide: guide('No environmental effect', 'Contained, no report needed', 'Local release, reportable', 'Significant release, clean-up required', 'Major incident, regulator action'),
    },
    {
      key: 'compliance', name: 'Regulatory / Compliance Impact', status: 'Active',
      description: 'Breach of a law, licence, standard or certification.',
      guide: guide('No requirement affected', 'Internal policy deviation', 'Minor non-conformance', 'Reportable breach / audit finding', 'Licence at risk or legal action'),
    },
    {
      key: 'redundancy', name: 'Redundancy / Alternative Availability', status: 'Active',
      description: 'Lack of redundancy: 1 = full standby available, 5 = no alternative at all.',
      guide: guide('Full standby (N+1) in place', 'Alternative available within the shift', 'Alternative within a day', 'Alternative takes days or weeks', 'No alternative available'),
    },
    {
      key: 'customer', name: 'Customer / Service Impact', status: 'Active',
      description: 'Effect on customers, patients or service levels (SLA).',
      guide: guide('Not noticed by customers', 'Minor inconvenience', 'Noticeable service degradation', 'SLA breach or complaints', 'Major service outage / reputational damage'),
    },
    {
      key: 'patient', name: 'Patient Care Continuity', status: 'Active',
      description: 'Healthcare: interruption of clinical or patient-care services.',
      guide: guide('No effect on care', 'Minor scheduling delay', 'Procedures postponed', 'Patient transfer or diversion needed', 'Life-sustaining care interrupted'),
    },
  ],
  templates: [
    {
      code: 'STD-WEIGHTED', name: 'Standard Weighted Assessment', industry: 'General', version: 1, isDefault: true, status: 'Active',
      description: 'Consequence-based weighted model for most asset categories.', categories: [],
      criteria: [
        { key: 'safety', weight: 25, mandatory: true },
        { key: 'operational', weight: 25, mandatory: true },
        { key: 'financial', weight: 15, mandatory: true },
        { key: 'environmental', weight: 10, mandatory: true },
        { key: 'compliance', weight: 10, mandatory: true },
        { key: 'redundancy', weight: 10, mandatory: true },
        { key: 'customer', weight: 5, mandatory: true },
      ],
    },
    {
      code: 'HEALTHCARE', name: 'Healthcare Facilities', industry: 'Healthcare', version: 1, isDefault: false, status: 'Active',
      description: 'Prioritises patient safety and service continuity.', categories: ['Medical Equipment'],
      criteria: [
        { key: 'safety', weight: 25, mandatory: true },
        { key: 'patient', weight: 25, mandatory: true },
        { key: 'operational', weight: 15, mandatory: true },
        { key: 'compliance', weight: 15, mandatory: true },
        { key: 'redundancy', weight: 10, mandatory: true },
        { key: 'financial', weight: 5, mandatory: true },
        { key: 'environmental', weight: 5, mandatory: true },
      ],
    },
    {
      code: 'MANUFACTURING', name: 'Manufacturing & Production', industry: 'Manufacturing', version: 1, isDefault: false, status: 'Active',
      description: 'Prioritises production downtime, safety and financial loss.', categories: ['Production', 'Material Handling'],
      criteria: [
        { key: 'operational', weight: 30, mandatory: true },
        { key: 'safety', weight: 25, mandatory: true },
        { key: 'financial', weight: 20, mandatory: true },
        { key: 'redundancy', weight: 10, mandatory: true },
        { key: 'environmental', weight: 5, mandatory: true },
        { key: 'compliance', weight: 5, mandatory: true },
        { key: 'customer', weight: 5, mandatory: true },
      ],
    },
  ],
  bands: [
    { level: 'Critical', min: 85 },
    { level: 'High', min: 65 },
    { level: 'Medium', min: 40 },
    { level: 'Low', min: 20 },
  ],
  scoringVersion: 2,
  overrides: [
    { id: 'OVR-1', label: 'Fire protection and life-safety systems are always Critical', categories: ['Safety & Security'], assetTypes: ['Fire System'], level: 'Critical', status: 'Active' },
    { id: 'OVR-2', label: 'Life-support medical equipment is always Critical', categories: [], assetTypes: ['Ventilator', 'Defibrillator'], level: 'Critical', status: 'Active' },
  ],
  approvals: [
    { scenario: 'initial-low-medium', label: 'Initial Low / Medium assessment', approvers: ['Asset Owner'], justificationRequired: false },
    { scenario: 'initial-high', label: 'Initial High assessment (or raised to High)', approvers: ['Maintenance Manager'], justificationRequired: false },
    { scenario: 'initial-critical', label: 'Initial Critical assessment (or raised to Critical)', approvers: ['Maintenance Manager', 'Risk / Operations Authority'], justificationRequired: true },
    { scenario: 'downgrade-from-critical', label: 'Critical → High or lower', approvers: ['Maintenance Manager', 'Operations Director'], justificationRequired: true },
    { scenario: 'downgrade-from-high', label: 'High → Medium or Low', approvers: ['Maintenance Manager'], justificationRequired: true },
    { scenario: 'downgrade-other', label: 'Medium → Low', approvers: ['Asset Owner'], justificationRequired: true },
    { scenario: 'no-change', label: 'Periodic reassessment with no change', approvers: ['Asset Owner'], justificationRequired: false },
  ],
  reviewMonths: { Critical: 6, High: 12, Medium: 24, Low: 36 },
  triggers: [
    { key: 'periodic', label: 'Periodic review due', status: 'Active' },
    { key: 'redundancy-loss', label: 'Loss of redundancy / standby', status: 'Active' },
    { key: 'process-change', label: 'Major process or service change', status: 'Active' },
    { key: 'dependency-change', label: 'Significant dependency change (Asset Relationships)', status: 'Active' },
    { key: 'relocation', label: 'Relocation to a different site or service', status: 'Active' },
    { key: 'incident', label: 'Failure incident or near miss', status: 'Active' },
    { key: 'regulatory', label: 'New regulatory requirement', status: 'Active' },
  ],
  assessorRoles: ['Administrator', 'Asset Manager', 'Maintenance Technician'],
  approverRoles: ['Administrator', 'Asset Manager'],
  directPublish: { enabled: false, roles: ['Administrator'] },
};

// ===== Store (one configuration for the shell and every remote module) =====

const GLOBAL_KEY = '__a360CriticalityConfig';
const STORAGE_KEY = 'a360.criticalityConfig';

function clone<T>(v: T): T {
  return JSON.parse(JSON.stringify(v)) as T;
}

function readStored(): CriticalityConfig {
  try {
    const v = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null') as Partial<CriticalityConfig> | null;
    if (v && Array.isArray(v.templates) && Array.isArray(v.criteria)) return { ...clone(DEFAULT_CRITICALITY_CONFIG), ...v };
  } catch {
    /* storage unavailable */
  }
  return clone(DEFAULT_CRITICALITY_CONFIG);
}

function sharedConfig(): WritableSignal<CriticalityConfig> {
  const g = globalThis as unknown as Record<string, WritableSignal<CriticalityConfig> | undefined>;
  return (g[GLOBAL_KEY] ??= signal(readStored()));
}

/** Current configuration (plain read for services and data files). */
export function criticalityConfig(): CriticalityConfig {
  return sharedConfig()();
}

// ===== Scoring helpers =====

export function criterionDef(key: string): CriticalityCriterionDef | undefined {
  return criticalityConfig().criteria.find((c) => c.key === key);
}

export function templateWeightTotal(t: Pick<CriticalityTemplate, 'criteria'>): number {
  return t.criteria.reduce((s, c) => s + (Number(c.weight) || 0), 0);
}

/** Active templates; the one for the category first, then the default. */
export function templatesFor(category?: string | null): CriticalityTemplate[] {
  const active = criticalityConfig().templates.filter((t) => t.status === 'Active');
  const rank = (t: CriticalityTemplate) => (category && t.categories.includes(category) ? 0 : t.isDefault ? 1 : 2);
  return [...active].sort((a, b) => rank(a) - rank(b) || a.name.localeCompare(b.name));
}

export function templateByCode(code: string): CriticalityTemplate | undefined {
  return criticalityConfig().templates.find((t) => t.code === code);
}

/** Σ (rating ÷ 5 × weight), one decimal; null while a weighted criterion is unrated. */
export function weightedScore(criteria: { weight: number; rating: number | null }[]): number | null {
  if (!criteria.length || criteria.some((c) => c.weight > 0 && !c.rating)) return null;
  const total = criteria.reduce((s, c) => s + ((c.rating ?? 0) / 5) * c.weight, 0);
  return Math.round(total * 10) / 10;
}

export function levelForScore(score: number, bands: ScoreBand[] = criticalityConfig().bands): CriticalityLevelName {
  const sorted = [...bands].sort((a, b) => b.min - a.min);
  return (sorted.find((b) => score >= b.min) ?? sorted[sorted.length - 1]).level;
}

/** Score range of a band, e.g. "65–84". */
export function bandRange(band: ScoreBand, bands: ScoreBand[] = criticalityConfig().bands): string {
  const sorted = [...bands].sort((a, b) => b.min - a.min);
  const i = sorted.findIndex((b) => b.level === band.level);
  const max = i <= 0 ? 100 : Math.ceil(sorted[i - 1].min) - 1;
  return `${band.min}–${max}`;
}

/** Active mandatory override for the asset, highest level first. */
export function mandatoryOverrideFor(category: string | null | undefined, assetType: string | null | undefined): MandatoryOverride | null {
  const hits = criticalityConfig().overrides.filter(
    (o) => o.status === 'Active' && ((!!category && o.categories.includes(category)) || (!!assetType && o.assetTypes.includes(assetType))),
  );
  return hits.sort((a, b) => criticalityRank(b.level) - criticalityRank(a.level))[0] ?? null;
}

/** Approval scenario for a change from the current approved level (null = initial assessment) to the new one. */
export function approvalScenario(previous: string | null, next: CriticalityLevelName): ApprovalScenario {
  const from = criticalityRank(previous);
  const to = criticalityRank(next);
  if (previous && from === to) return 'no-change';
  if (previous && to < from) return previous === 'Critical' ? 'downgrade-from-critical' : previous === 'High' ? 'downgrade-from-high' : 'downgrade-other';
  return next === 'Critical' ? 'initial-critical' : next === 'High' ? 'initial-high' : 'initial-low-medium';
}

export function approvalRule(scenario: ApprovalScenario): ApprovalRule {
  return (
    criticalityConfig().approvals.find((a) => a.scenario === scenario) ??
    DEFAULT_CRITICALITY_CONFIG.approvals.find((a) => a.scenario === scenario)!
  );
}

/** Next review date (yyyy-MM-dd) for the level, counted from `fromIso`. */
export function nextReviewDate(level: CriticalityLevelName, fromIso: string): string {
  const months = criticalityConfig().reviewMonths[level] ?? 12;
  const [y, m, d] = fromIso.split('-').map(Number);
  const date = new Date(y, m - 1 + months, d);
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

/** Problems that stop a template from being used (weights must total 100 %). */
export function templateErrors(t: CriticalityTemplate): string[] {
  const errors: string[] = [];
  if (!t.criteria.length) errors.push('Add at least one criterion.');
  const total = templateWeightTotal(t);
  if (total !== 100) errors.push(`Criteria weights total ${total}%; they must total 100%.`);
  if (t.criteria.some((c) => c.weight <= 0)) errors.push('Every criterion needs a weight above 0%.');
  if (new Set(t.criteria.map((c) => c.key)).size !== t.criteria.length) errors.push('A criterion is listed twice.');
  return errors;
}

/** Problems with the score bands (descending, within 20–100, Low starting at the model minimum 20). */
export function bandErrors(bands: ScoreBand[]): string[] {
  const errors: string[] = [];
  const order = CRITICALITY_LEVEL_NAMES.map((l) => bands.find((b) => b.level === l));
  if (order.some((b) => !b)) return ['Every level needs a band.'];
  for (let i = 0; i < order.length - 1; i++) {
    if (!(order[i]!.min > order[i + 1]!.min)) errors.push(`${order[i]!.level} must start above ${order[i + 1]!.level}.`);
  }
  if (order.some((b) => b!.min < 20 || b!.min > 100)) errors.push('Band minimums must be between 20 and 100 (the model’s lowest score is 20).');
  if (order[order.length - 1]!.min !== 20) errors.push('Low must start at 20 so every score has a level.');
  return errors;
}

@Injectable({ providedIn: 'root' })
export class CriticalityConfigService {
  private readonly store = sharedConfig();
  readonly config = computed(() => this.store());

  /** Replaces part of the configuration. Changed templates get a new version; changed bands a new scoring version. */
  update(patch: Partial<CriticalityConfig>): void {
    const current = this.store();
    const next: CriticalityConfig = { ...current, ...clone(patch) };
    if (patch.templates) {
      next.templates = next.templates.map((t) => {
        const before = current.templates.find((o) => o.code === t.code);
        const changed = before && JSON.stringify({ ...before, version: 0 }) !== JSON.stringify({ ...t, version: 0 });
        return changed ? { ...t, version: before.version + 1 } : t;
      });
      // one default template
      const def = next.templates.filter((t) => t.isDefault);
      if (def.length > 1) next.templates = next.templates.map((t) => ({ ...t, isDefault: t.code === def[def.length - 1].code }));
    }
    if (patch.bands && JSON.stringify(patch.bands) !== JSON.stringify(current.bands)) next.scoringVersion = current.scoringVersion + 1;
    this.commit(next);
  }

  resetToDefaults(): void {
    this.commit(clone(DEFAULT_CRITICALITY_CONFIG));
  }

  private commit(config: CriticalityConfig): void {
    this.store.set(config);
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(config));
    } catch {
      /* storage unavailable */
    }
  }
}
