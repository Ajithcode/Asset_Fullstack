import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AssessmentCount, AssessmentKind, DATA_SOURCES, DUE_WINDOW_DAYS, DataSourceCode } from '../asset-state';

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
 * Assessment counts with one counting rule (due = overdue or due within the window, in-service assets only).
 * The host page passes the counts it got from its API; a count the API does not give shows '–'.
 */
@Component({
  selector: 'app-assessment-counts',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div *ngIf="counts.length">
      <p class="rv-count-title">
        <span><b>Assessment counts</b></span>
        <span>Due = overdue or due within {{ window }} days · in-service assets only</span>
      </p>
      <div class="rv-counts">
        <div *ngFor="let c of counts" class="rv-count" [class.is-here]="c.kind === here" [attr.title]="c.definition">
          <strong>{{ c.label }}</strong>
          {{ c.assessed ?? '–' }} assessed · {{ c.due ?? '–' }} due ·
          <span [class.rv-err]="(c.overdue ?? 0) > 0">{{ c.overdue ?? '–' }} overdue</span>
          <small>{{ c.definition }}</small>
        </div>
      </div>
    </div>`,
  styleUrls: ['./review.css'],
})
export class AssessmentCountsStrip {
  @Input() here: AssessmentKind | '' = '';
  @Input() counts: AssessmentCount[] = [];
  @Input() window = DUE_WINDOW_DAYS;
}
