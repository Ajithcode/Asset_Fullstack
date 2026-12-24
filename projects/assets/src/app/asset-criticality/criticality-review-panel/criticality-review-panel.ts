import { Component, DestroyRef, Input, OnInit, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { catchError, forkJoin, of } from 'rxjs';
import { AssessmentCountsStrip } from '../../asset-status-condition-overview/review/review-bits';
import type { AssessmentCount } from '../../asset-status-condition-overview/asset-state';
import {
  CriticalityApiService,
  CriticalityApprovalRule,
  CriticalityLevel,
  CriticalityReassessmentRule,
  CriticalityTemplateVersion,
} from '../criticality-api.service';

type Tab = 'weights' | 'influence' | 'override' | 'templates';

/** Criticality fields of one asset, given by the host page from its API data. */
export interface CriticalityPanelAsset {
  tag: string;
  name: string | null;
  level: string | null;
  score: number | null;
  assessor: string | null;
  assessmentDate: string | null;
  nextReview: string | null;
  approval: string | null;
  /** Number of approved assessments, or null when not known. */
  history: number | null;
  health: number | null;
}

/** Fallback colours of the four standard levels (the MDM master colour is used when it has one). */
const LEVEL_COLORS: Record<string, string> = { Critical: '#dc2626', High: '#ea580c', Medium: '#d97706', Low: '#16a34a' };

/**
 * Asset Criticality model: criteria weights of the default template and level thresholds (from the MDM criticality
 * configuration), the review interval of each level, the approval rules (overrides need a justification and approval)
 * and the assessment templates. Read-only here: changes are made in Settings (MDM › Criticality Configuration).
 */
@Component({
  selector: 'app-criticality-review-panel',
  standalone: true,
  imports: [CommonModule, RouterModule, AssessmentCountsStrip],
  templateUrl: './criticality-review-panel.html',
  styleUrls: [
    '../../asset-status-condition/asset-status-condition.css',
    '../../asset-status-condition/asset-status-condition-panels.css',
    '../../asset-status-condition-overview/review/review.css',
  ],
})
export class CriticalityReviewPanel implements OnInit {
  /** Asset whose assessment fields and level are shown (optional). */
  @Input() asset: CriticalityPanelAsset | null = null;
  /** Assessment counts from the host page's API data. */
  @Input() counts: AssessmentCount[] = [];
  @Input() tab: Tab = 'weights';
  /** MDM page where the configuration is edited. */
  @Input() settingsLink = '/master-data-management/asset/criticality-config';

  private readonly api = inject(CriticalityApiService);
  private readonly destroyRef = inject(DestroyRef);

  templates: CriticalityTemplateVersion[] = [];
  levels: CriticalityLevel[] = [];
  approvalRules: CriticalityApprovalRule[] = [];
  reassessment: CriticalityReassessmentRule[] = [];
  loading = true;
  loadError = '';

  ngOnInit(): void {
    forkJoin({
      templates: this.api.templates().pipe(catchError(() => of([] as CriticalityTemplateVersion[]))),
      options: this.api.filterOptions().pipe(catchError(() => of(null))),
      approvalRules: this.api.approvalRules().pipe(catchError(() => of([] as CriticalityApprovalRule[]))),
      reassessment: this.api.reassessmentRules().pipe(catchError(() => of([] as CriticalityReassessmentRule[]))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(({ templates, options, approvalRules, reassessment }) => {
        this.templates = templates;
        this.levels = [...(options?.levels ?? [])].sort((a, b) => b.rank - a.rank);
        this.approvalRules = approvalRules;
        this.reassessment = reassessment;
        this.loading = false;
        if (!templates.length && !options && !approvalRules.length && !reassessment.length) this.loadError = 'Could not load the criticality configuration.';
      });
  }

  /** Default template (or the first one). */
  get template(): CriticalityTemplateVersion | null {
    return this.templates.find((t) => t.isDefault) ?? this.templates[0] ?? null;
  }

  colorOf(level: CriticalityLevel | string): string {
    if (typeof level !== 'string' && level.color) return level.color;
    const name = typeof level === 'string' ? level : level.name;
    return LEVEL_COLORS[name] ?? '#6b7280';
  }

  /** Score range of a level from the MDM master, e.g. "65 – 84.9"; '–' when not set. */
  range(l: CriticalityLevel): string {
    if (l.minScore == null && l.maxScore == null) return '–';
    return `${l.minScore ?? '–'} – ${l.maxScore ?? '–'}`;
  }

  /** Review interval of a level, from the reassessment rules. */
  intervalOf(level: string): string {
    const r = this.reassessment.find((x) => x.levelName === level);
    return r ? `Every ${r.reviewIntervalMonths} month${r.reviewIntervalMonths === 1 ? '' : 's'}` : '–';
  }

  /** Levels shown on the Influence tab: the MDM levels, else those with a reassessment rule. */
  get influenceLevels(): string[] {
    const names = this.levels.length ? this.levels.map((l) => l.name) : this.reassessment.map((r) => r.levelName);
    return [...new Set(names)];
  }

  criteriaOf(t: CriticalityTemplateVersion): string {
    return t.criteria.map((c) => `${c.name} ${c.weight}%`).join(' · ') || '–';
  }

  isLevel(level: string): boolean {
    return !!this.asset && this.asset.level === level;
  }
}
