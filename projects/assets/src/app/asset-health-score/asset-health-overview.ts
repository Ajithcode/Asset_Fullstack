import { Component, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { LucideAngularModule, Activity, CalendarClock, Eye, HeartPulse, Inbox, Search, TriangleAlert, Wrench, X } from 'lucide-angular';
import { Observable, forkJoin, map, of, switchMap } from 'rxjs';
import { ASSET_TYPE_ICONS, AssetIconKey } from 'shared-ui';
import { apiErrorMessage } from '../services/asset-api';
import { iconFor } from '../asset-status-condition/asset-lookup.service';
import { StatusConditionAsset, StatusConditionService } from '../asset-status-condition-overview/status-condition.service';
import { AssessmentCount, DUE_WINDOW_DAYS, dueBand } from '../asset-status-condition-overview/asset-state';
import { HealthReviewPanel } from './health-review-panel/health-review-panel';
import { gradeFor, rowHealthStatus } from './health-model';

/** Health Status = action band (plus Not Assessed); Grade is the separate A–E score band. */
const STATUS_ORDER = ['Healthy', 'Monitor', 'Action Required', 'Critical', 'Not Assessed'];

/** Largest page of GET /api/asset-status-condition/assets, and how many pages are read at most. */
const PAGE_MAX = 100;
const MAX_PAGES = 20;

/** One asset's health summary, from GET /api/asset-status-condition/assets. */
interface HealthRow {
  tag: string;
  name: string;
  category: string;
  location: string;
  icon: AssetIconKey;
  /** 0-100, or null when the asset has no health score. */
  score: number | null;
  /** Action band: Healthy / Monitor / Action Required / Critical, or Not Assessed */
  status: string;
  statusTone: string;
  /** A–E score band */
  grade: string;
  /** yyyy-mm-dd, or '' */
  assessmentDate: string;
  nextAssessment: string;
  inService: boolean;
}

/**
 * Menu page (Assets > Asset Health Score): health score of every asset.
 * One asset's full Health Score tab (with the asset header and tab bar) is /assets/health-score?tag=...
 */
@Component({
  selector: 'app-asset-health-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, HealthReviewPanel],
  templateUrl: './asset-health-overview.html',
  styleUrls: [
    '../asset-status-condition/asset-status-condition.css',
    '../asset-status-condition/asset-status-condition-panels.css',
    '../asset-status-condition/asset-status-overview.css',
    '../asset-status-condition-overview/review/review.css',
    './asset-health-overview.css',
  ],
})
export class AssetHealthOverview {
  /** Stable identity for *ngFor. */
  readonly byIdx = (i: number) => i;
  readonly icons = { Activity, CalendarClock, Eye, HeartPulse, Inbox, Search, TriangleAlert, Wrench, X };
  readonly typeIcons = ASSET_TYPE_ICONS;
  readonly statuses = STATUS_ORDER;
  private readonly today = new Date().toISOString().slice(0, 10);
  private readonly api = inject(StatusConditionService);
  private readonly destroyRef = inject(DestroyRef);

  rows: HealthRow[] = [];
  loading = true;
  loadError = '';
  /** Health assessment counts for the model panel. */
  counts: AssessmentCount[] = [];

  search = '';
  statusFilter = '';

  /** Table pagination (filters reset it to page 1) */
  page = 1;
  pageSize = 10;
  readonly pageSizeOptions = [10, 20, 50];

  constructor(private readonly router: Router) {
    this.load();
  }

  /** Every asset with its health score: the list API pages are read in turn. */
  load(): void {
    this.loading = true;
    this.loadError = '';
    this.api
      .assets({ page: 1, pageSize: PAGE_MAX })
      .pipe(
        switchMap((first) => {
          const pages = Math.min(MAX_PAGES, Math.ceil(first.totalCount / PAGE_MAX));
          const rest: Observable<StatusConditionAsset[]>[] = [];
          for (let p = 2; p <= pages; p++) rest.push(this.api.assets({ page: p, pageSize: PAGE_MAX }).pipe(map((r) => r.items)));
          return rest.length ? forkJoin(rest).pipe(map((more) => [first.items, ...more].flat())) : of(first.items);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (items) => {
          // Lowest health first, so the assets that need attention are on top; assets without a score last
          this.rows = items.map((a) => this.toRow(a)).sort((a, b) => (a.score ?? 101) - (b.score ?? 101));
          this.counts = this.countHealth(this.rows);
          this.loading = false;
        },
        error: (err) => {
          this.loading = false;
          this.loadError = apiErrorMessage(err, 'Could not load the asset health scores.');
        },
      });
  }

  private toRow(a: StatusConditionAsset): HealthRow {
    const inService = !a.lifecycleState || a.lifecycleState === 'In Service';
    const score = a.healthScore !== null && a.healthScore !== undefined ? Math.round(a.healthScore) : null;
    const s = rowHealthStatus(score, inService);
    return {
      tag: a.assetTag || a.assetRegistrationId,
      name: a.assetName ?? '',
      category: a.category ?? '',
      location: [a.siteName, a.locationPath].filter(Boolean).join(' · '),
      icon: iconFor(a.category, a.assetType),
      score: inService ? score : null,
      status: s.status,
      statusTone: s.tone,
      grade: inService ? gradeFor(score) : '-',
      assessmentDate: (a.lastAssessmentDate ?? '').slice(0, 10),
      nextAssessment: inService ? (a.nextAssessmentDue ?? '').slice(0, 10) : '',
      inService,
    };
  }

  private countHealth(rows: HealthRow[]): AssessmentCount[] {
    const live = rows.filter((r) => r.inService);
    const bands = live.map((r) => dueBand(r.nextAssessment));
    return [
      {
        kind: 'Health',
        label: 'Health assessments',
        assessed: live.filter((r) => !!r.assessmentDate).length,
        due: bands.filter((b) => b === 'Overdue' || b === 'Due Soon').length,
        overdue: bands.filter((b) => b === 'Overdue').length,
        definition: `Condition assessment that feeds the health score: next assessment overdue or due within ${DUE_WINDOW_DAYS} days`,
      },
    ];
  }

  // ===== Filters =====

  get filtered(): HealthRow[] {
    const term = this.search.trim().toLowerCase();
    return this.rows.filter(
      (r) =>
        (!term || [r.tag, r.name, r.category, r.location].some((v) => v.toLowerCase().includes(term))) &&
        (!this.statusFilter || r.status === this.statusFilter),
    );
  }

  get hasFilters(): boolean {
    return !!(this.search.trim() || this.statusFilter);
  }

  resetFilters(): void {
    this.search = '';
    this.statusFilter = '';
    this.page = 1;
  }

  // ===== Pagination =====

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  /** Current page, kept in range when the filters shrink the list */
  get currentPage(): number {
    return Math.min(this.page, this.pageCount);
  }

  /** Rows shown on the current page */
  get pageRows(): HealthRow[] {
    const start = (this.currentPage - 1) * this.pageSize;
    return this.filtered.slice(start, start + this.pageSize);
  }

  get rangeLabel(): string {
    const total = this.filtered.length;
    if (!total) return '0 assets';
    const from = (this.currentPage - 1) * this.pageSize + 1;
    const to = Math.min(total, this.currentPage * this.pageSize);
    return `Showing ${from}–${to} of ${total} assets`;
  }

  goToPage(p: number): void {
    this.page = Math.max(1, Math.min(p, this.pageCount));
  }

  // ===== KPIs (over the filtered assets) =====

  get avgScore(): number | null {
    const known = this.filtered.map((r) => r.score).filter((v): v is number => v !== null);
    return known.length ? Math.round(known.reduce((a, b) => a + b, 0) / known.length) : null;
  }

  countStatus(...statuses: string[]): number {
    return this.filtered.filter((r) => statuses.includes(r.status)).length;
  }

  get overdueAssessments(): number {
    return this.filtered.filter((r) => this.isPast(r.nextAssessment)).length;
  }

  // ===== Display =====

  isPast(date: string): boolean {
    return !!date && date < this.today;
  }

  statusTone(row: HealthRow): string {
    return row.statusTone ? 'pill--' + row.statusTone : '';
  }

  scoreTone(score: number): string {
    return score >= 75 ? 'good' : score >= 50 ? 'warn' : 'critical';
  }

  /** Opens the asset's Health Score tab (asset header and tab bar). */
  open(row: HealthRow): void {
    this.router.navigate(['/assets/health-score'], { queryParams: { tag: row.tag } });
  }

  trackByTag(_: number, row: HealthRow): string {
    return row.tag;
  }
}
