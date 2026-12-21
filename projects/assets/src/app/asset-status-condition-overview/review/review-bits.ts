import { Component, Input, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { SiteScopeService } from 'shared-ui';
import { AssessmentCount, AssessmentKind, DATA_SOURCES, DUE_WINDOW_DAYS, DataSourceCode, assessmentCounts } from '../asset-state';

const SOURCE_TITLE: Record<string, string> = Object.fromEntries(DATA_SOURCES.map((s) => [s.code, `${s.code} – ${s.label}: ${s.meaning}`]));

/** Small data-source tag (FE / LM / BE / FD / EXT) shown next to a field or column label. */
@Component({
  selector: 'app-src',
  standalone: true,
  template: `<span [class]="'rv-src rv-src--' + code" [attr.title]="title">{{ code }}</span>`,
  styleUrls: ['./review.css'],
})
export class SourceTag {
  @Input() code: DataSourceCode = 'FE';
  get title(): string {
    return SOURCE_TITLE[this.code] ?? this.code;
  }
}

/** Legend of the data-source tags. */
@Component({
  selector: 'app-src-legend',
  standalone: true,
  imports: [CommonModule, SourceTag],
  template: `
    <div class="rv-legend" aria-label="Data source legend">
      <b>Data source:</b>
      <span *ngFor="let s of sources"><app-src [code]="s.code"></app-src>{{ s.label }}</span>
    </div>`,
  styleUrls: ['./review.css'],
})
export class SourceLegend {
  readonly sources = DATA_SOURCES;
}

/**
 * Assessment counts with the one counting rule used on Status & Condition, Criticality and Health Score,
 * so the same numbers appear on every screen (header site scope applied).
 */
@Component({
  selector: 'app-assessment-counts',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div>
      <p class="rv-count-title">
        <span><b>Assessment counts</b> (same rule on every screen)</span>
        <span>Due = overdue or due within {{ window }} days · in-service assets only · header site applied</span>
      </p>
      <div class="rv-counts">
        <div *ngFor="let c of counts" class="rv-count" [class.is-here]="c.kind === here" [attr.title]="c.definition">
          <strong>{{ c.label }}</strong>
          {{ c.assessed }} assessed · {{ c.due }} due · <span [class.rv-err]="c.overdue > 0">{{ c.overdue }} overdue</span>
          <small>{{ c.definition }}</small>
        </div>
      </div>
    </div>`,
  styleUrls: ['./review.css'],
})
export class AssessmentCountsStrip {
  @Input() here: AssessmentKind | '' = '';
  readonly window = DUE_WINDOW_DAYS;
  private readonly siteScope = inject(SiteScopeService);

  private cache: { key: string; counts: AssessmentCount[] } | null = null;

  /** Recounted when the header site changes (same array otherwise, for change detection). */
  get counts(): AssessmentCount[] {
    const key = this.siteScope.selected();
    if (this.cache?.key !== key) this.cache = { key, counts: assessmentCounts((site) => this.siteScope.matches(site)) };
    return this.cache.counts;
  }
}
