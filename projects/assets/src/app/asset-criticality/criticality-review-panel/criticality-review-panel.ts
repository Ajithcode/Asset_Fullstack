import { Component, Input, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import {
  CRITICALITY_LEVEL_COLORS,
  CRITICALITY_LEVEL_NAMES,
  CriticalityConfigService,
  CriticalityLevelName,
  CriticalityTemplate,
  ScoreBand,
  approvalRule,
  bandErrors,
  criterionDef,
  templateErrors,
  templateWeightTotal,
} from 'shared-ui';
import { CRITICALITY_SEED, OPEN_ASSESSMENTS } from '../criticality.data';
import { REVIEW_CRITICALITY_WEIGHTS } from '../criticality-api.service';
import { STATUS_CONDITION_ASSETS } from '../../asset-status-condition-overview/status-condition.data';
import { AssessmentCountsStrip, SourceLegend, SourceTag } from '../../asset-status-condition-overview/review/review-bits';

type Tab = 'weights' | 'influence' | 'override' | 'templates';

/** Review 4.14 fields of one asset's criticality. */
interface CriticalityAssetInfo {
  tag: string;
  name: string;
  level: string;
  score: number | null;
  assessor: string;
  assessmentDate: string;
  nextReview: string;
  approval: string;
  history: number;
  health: number | null;
}

interface WeightRow {
  key: string;
  name: string;
  weight: number;
}

/** How the criticality level drives other modules (read by Maintenance, Inspection, Alerts, Inventory, Lifecycle). */
export const CRITICALITY_INFLUENCE: { level: CriticalityLevelName; maintenance: string; inspection: string; escalation: string; spares: string; replacement: string }[] = [
  { level: 'Critical', maintenance: 'P1 – respond within 4 h', inspection: 'Monthly', escalation: 'Immediate: Maintenance Manager + Operations (15 min)', spares: 'Critical spares held on site (min stock ≥ 1)', replacement: 'Plan 24 months ahead; capex priority 1' },
  { level: 'High', maintenance: 'P2 – respond within 24 h', inspection: 'Quarterly', escalation: 'Escalate after 1 h unacknowledged', spares: 'Stocked at regional store', replacement: 'Plan 12 months ahead' },
  { level: 'Medium', maintenance: 'P3 – within 3 days', inspection: 'Semi-annual', escalation: 'Escalate after 8 h', spares: 'Order on demand, lead-time checked', replacement: 'Replace at end of useful life' },
  { level: 'Low', maintenance: 'P4 – planned backlog', inspection: 'Annual', escalation: 'Next business day', spares: 'Order on demand', replacement: 'Run to failure' },
];

const OPEN_LABEL: Record<string, string> = { Draft: 'Draft', Submitted: 'Submitted', PendingApproval: 'Pending Approval', Rejected: 'Rejected' };

/**
 * Asset Criticality (review 4.14): configurable criteria weights (must total 100 %) and level thresholds, the
 * influence of each level on other modules, mandatory safety-critical overrides (justification + approval) and the
 * Criticality Assessment Templates (P1). With [tag] it also shows that asset's assessment fields.
 */
@Component({
  selector: 'app-criticality-review-panel',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, SourceTag, SourceLegend, AssessmentCountsStrip],
  templateUrl: './criticality-review-panel.html',
  styleUrls: [
    '../../asset-status-condition/asset-status-condition.css',
    '../../asset-status-condition/asset-status-condition-panels.css',
    '../../asset-status-condition-overview/review/review.css',
  ],
})
export class CriticalityReviewPanel {
  /** Asset whose assessment fields and level are shown (optional). */
  @Input() tag: string | null = null;
  @Input() tab: Tab = 'weights';

  private readonly configService = inject(CriticalityConfigService);
  readonly levels = CRITICALITY_LEVEL_NAMES;
  readonly colors = CRITICALITY_LEVEL_COLORS;
  readonly influence = CRITICALITY_INFLUENCE;

  weights: WeightRow[] = [];
  bands: ScoreBand[] = [];
  saved = '';

  constructor() {
    this.resetDraft();
  }

  // ===== Weights & thresholds =====

  get template(): CriticalityTemplate | null {
    const t = this.configService.config().templates;
    return t.find((x) => x.isDefault) ?? t[0] ?? null;
  }

  get templates(): CriticalityTemplate[] {
    return this.configService.config().templates;
  }

  resetDraft(): void {
    const t = this.template;
    this.weights = (t?.criteria ?? []).map((c) => ({ key: c.key, name: criterionDef(c.key)?.name ?? c.key, weight: c.weight }));
    this.bands = [...this.configService.config().bands].sort((a, b) => b.min - a.min).map((b) => ({ ...b }));
  }

  /** Puts the review's example weights in the draft (Safety 25, Operational 25, Financial 15, Regulatory 15, Environmental 10, Redundancy 10). */
  useReviewWeights(): void {
    this.weights = REVIEW_CRITICALITY_WEIGHTS.map((w) => ({ key: w.key, name: criterionDef(w.key)?.name ?? w.key, weight: w.weight }));
    this.saved = '';
  }

  get weightTotal(): number {
    return this.weights.reduce((s, w) => s + (Number(w.weight) || 0), 0);
  }

  get weightErrors(): string[] {
    const t = this.template;
    if (!t) return ['No assessment template is configured.'];
    return templateErrors({ ...t, criteria: this.weights.map((w) => ({ key: w.key, weight: Number(w.weight) || 0, mandatory: true })) });
  }

  get thresholdErrors(): string[] {
    return bandErrors(this.bands.map((b) => ({ ...b, min: Number(b.min) || 0 })));
  }

  /** Score range of a band in the draft, e.g. "65 – 84.9". */
  range(i: number): string {
    const b = this.bands[i];
    const upper = i === 0 ? 100 : (Number(this.bands[i - 1].min) || 0) - 0.1;
    return `${b.min} – ${Math.round(upper * 10) / 10}`;
  }

  save(): void {
    const t = this.template;
    if (!t || this.weightErrors.length || this.thresholdErrors.length) return;
    const templates = this.templates.map((x) =>
      x.code === t.code ? { ...x, criteria: this.weights.map((w) => ({ key: w.key, weight: Number(w.weight) || 0, mandatory: true })) } : x,
    );
    this.configService.update({ templates, bands: this.bands.map((b) => ({ level: b.level, min: Number(b.min) || 0 })) });
    this.resetDraft();
    this.saved = `Saved. ${this.template?.name} is now version ${this.template?.version}; new assessments use these weights and thresholds.`;
  }

  // ===== Overrides & templates =====

  get overrides() {
    return this.configService.config().overrides;
  }

  get overrideApprovers(): string {
    return approvalRule('initial-critical').approvers.join(' → ');
  }

  criteriaOf(t: CriticalityTemplate): string {
    return t.criteria.map((c) => `${criterionDef(c.key)?.name ?? c.key} ${c.weight}%`).join(' · ');
  }

  totalOf(t: CriticalityTemplate): number {
    return templateWeightTotal(t);
  }

  // ===== Selected asset (review 4.14 fields) =====

  private assetCache: { tag: string | null; value: CriticalityAssetInfo | null } | null = null;

  get asset(): CriticalityAssetInfo | null {
    if (this.assetCache?.tag !== this.tag) this.assetCache = { tag: this.tag, value: this.buildAsset() };
    return this.assetCache.value;
  }

  private buildAsset(): CriticalityAssetInfo | null {
    const tag = this.tag;
    if (!tag) return null;
    const seed = CRITICALITY_SEED.find((s) => s.tag === tag);
    const sc = STATUS_CONDITION_ASSETS.find((a) => a.assetTag === tag);
    const open = OPEN_ASSESSMENTS.find((o) => o.tag === tag);
    return {
      tag,
      name: sc?.assetName ?? tag,
      level: sc?.criticality ?? 'Not Assessed',
      score: seed?.score ?? null,
      assessor: 'Demo Admin',
      assessmentDate: seed?.assessmentDate ?? '',
      nextReview: seed?.nextReview ?? '',
      approval: open ? `${OPEN_LABEL[open.status] ?? open.status} (${open.date} reassessment by ${open.assessedBy})` : seed ? `Approved by ${seed.approvedBy}` : 'Unassessed',
      history: seed ? seed.history.length + 1 : 0,
      health: sc?.healthScore ?? null,
    };
  }

  isLevel(level: string): boolean {
    return !!this.tag && this.asset?.level === level;
  }
}
