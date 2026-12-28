import { Component, DestroyRef, ElementRef, HostListener, OnDestroy, ViewChild, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  Activity,
  ArrowDown,
  ArrowRight,
  ArrowUp,
  CalendarCheck,
  CalendarDays,
  ChartColumn,
  ChartPie,
  ChevronDown,
  CircleCheck,
  ClipboardList,
  Download,
  HeartPulse,
  Info,
  Lightbulb,
  Pencil,
  Play,
  Printer,
  ShieldCheck,
  TrendingUp,
  TriangleAlert,
  X,
} from 'lucide-angular';
import { Subscription, forkJoin, from } from 'rxjs';
import { ASSET_TYPE_ICONS, AssetHeader, AssetTabLink, AuthService, Criticality, assetTabs, pushToast } from 'shared-ui';
import { HealthData, HealthRecord, HealthStatus, MaintenanceTask, cloneDetail, loadAssetDetail } from '../asset-details/asset-details';
import { apiErrorMessage } from '../services/asset-api';
import { AssetLookupService, EMPTY_HEADER } from '../asset-status-condition/asset-lookup.service';
import { ConditionAssessment } from '../asset-status-condition/asset-condition.service';
import { CriticalityAssessment } from '../asset-criticality/asset-criticality.service';
import { AssetHealthScoreService, HealthOverrides, buildHealth, healthStatus } from './asset-health-score.service';
import { ExportMenu, ExportRequest } from 'shared-ui';
import { HealthResult, healthConfigVersion, healthOf, healthWeights } from './health-model';
import { HealthReviewPanel } from './health-review-panel/health-review-panel';

export { healthStatus } from './asset-health-score.service';

type Range = 6 | 12;

type DetailsForm = Pick<HealthData, 'method' | 'assessedBy' | 'nextAssessment' | 'remarks'>;

interface TrendPoint {
  x: number;
  y: number;
  r: HealthRecord;
}


/** Trend chart geometry in SVG user units; the SVG scales to its container. */
const CHART = { w: 600, h: 230, left: 40, right: 20, top: 20, bottom: 30 };
/** Score ring and breakdown donut radii. */
const RING_R = 30;
const DONUT_R = 50;

/** Shown under the health status. */
const STATUS_ADVICE: Record<HealthStatus, string> = {
  Healthy: 'No immediate action required',
  Good: 'Monitor at the next assessment',
  Fair: 'Plan corrective maintenance',
  Poor: 'Corrective action required',
  Critical: 'Immediate action required',
};

/** Method / next assessment edited on the page; the Asset API has no field for them, so they are kept in memory per asset. */
const OVERRIDES = new Map<string, HealthOverrides>();

function toIsoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function parseDate(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d);
}


@Component({
  selector: 'app-asset-health-score',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu, HealthReviewPanel],
  templateUrl: './asset-health-score.html',
  // Shares the Status & Condition page's header, tab, table and modal styles
  styleUrls: [
    '../asset-status-condition/asset-status-condition.css',
    '../asset-status-condition/asset-status-condition-panels.css',
    './asset-health-score.css',
  ],
})
export class AssetHealthScore implements OnDestroy {
  readonly icons = {
    Activity, ArrowDown, ArrowRight, ArrowUp, CalendarCheck, CalendarDays, ChartColumn, ChartPie, ChevronDown, CircleCheck, ClipboardList,
    Download, HeartPulse, Info, Lightbulb, Pencil, Play, Printer, ShieldCheck, TrendingUp, TriangleAlert, X,
  };
  readonly typeIcons = ASSET_TYPE_ICONS;
  readonly chart = CHART;
  readonly ringR = RING_R;
  readonly donutR = DONUT_R;
  readonly ringLength = 2 * Math.PI * RING_R;
  readonly donutLength = 2 * Math.PI * DONUT_R;
  readonly yTicks = [0, 25, 50, 75, 100];

  @ViewChild('historyEl') private historyEl?: ElementRef<HTMLElement>;

  private readonly lookup = inject(AssetLookupService);
  private readonly api = inject(AssetHealthScoreService);
  private readonly auth = inject(AuthService);
  private loadSub?: Subscription;

  /** The asset named by ?tag=; when it is missing or unknown the page shows a "not found" message. */
  asset: AssetHeader = EMPTY_HEADER;
  /** assetRegistrationId of the asset, the key of the Asset API. */
  assetId = '';
  notFound = false;
  /** Set when the Asset API could not be read. */
  loadError = '';
  saving = false;
  /** Data the health is worked out from. */
  private assessments: ConditionAssessment[] = [];
  private criticality: CriticalityAssessment | null = null;
  /** No maintenance plan API in this module yet; empty until one serves it. */
  private maintenancePlan: MaintenanceTask[] = [];
  requestedTag = '';
  readonly tabs: AssetTabLink[] = assetTabs('Asset Health Score');

  loading = false;
  health: HealthData | null = null;
  /** Share of register assets that are Healthy or Good; null until every asset has loaded. */
  healthIndex: number | null = null;

  trendRange: Range = 6;
  historyRange: Range = 12;
  /** History shows six rows until "View All". */
  historyAll = false;
  insightsAll = false;
  hoverIndex: number | null = null;

  actionsOpen = false;
  detailsForm: DetailsForm | null = null;
  planOpen = false;
  formError = '';

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  readonly today = toIsoDate(new Date());

  constructor() {
    inject(ActivatedRoute)
      .queryParamMap.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((params) => this.load(params.get('tag')));
    this.loadIndex();
  }

  ngOnDestroy(): void {
    this.loadSub?.unsubscribe();
    clearTimeout(this.toastTimer);
  }

  // ===== Loading =====

  private load(tag: string | null): void {
    this.requestedTag = tag ?? '';
    this.notFound = false;
    this.loadError = '';
    this.health = null;
    this.historyAll = this.insightsAll = false;
    this.hoverIndex = null;
    this.detailsForm = null;
    this.planOpen = false;
    this.closeMenus();
    this.loading = true;
    this.loadSub?.unsubscribe();
    this.loadSub = this.lookup.resolve(tag).subscribe({
      next: (found) => {
        if (!found) {
          this.loading = false;
          this.notFound = true;
          return;
        }
        this.asset = found.header;
        this.assetId = found.id;
        this.loadSub = forkJoin({ source: this.api.load(found.id), detail: from(loadAssetDetail(found.header.tag)) }).subscribe({
          next: ({ source, detail }) => {
            this.loading = false;
            this.assessments = source.assessments;
            this.criticality = source.criticality;
            if (source.criticality) this.asset = { ...this.asset, criticality: source.criticality.level as Criticality };
            this.maintenancePlan = detail ? cloneDetail(detail.health.maintenancePlan) : [];
            this.rebuild();
          },
          error: (err) => this.failLoad(err),
        });
      },
      error: (err) => this.failLoad(err),
    });
  }

  private failLoad(err: unknown): void {
    this.loading = false;
    this.loadError = apiErrorMessage(err, 'Could not load the health data.');
    this.showToast(this.loadError);
  }

  /** Works the health out again from the loaded assessments. */
  private rebuild(): void {
    this.health = buildHealth(this.assessments, this.criticality, this.maintenancePlan, OVERRIDES.get(this.assetId) ?? {}, this.today);
  }

  /** Health model (action band, A–E grade, input coverage) of the loaded health; recalculated when the weights change. */
  private modelCache: { health: HealthData; version: number; value: HealthResult } | null = null;
  get model(): HealthResult | null {
    const h = this.health;
    if (!h) return null;
    healthWeights();
    const version = healthConfigVersion();
    if (this.modelCache?.health !== h || this.modelCache.version !== version) this.modelCache = { health: h, version, value: healthOf(h) };
    return this.modelCache.value;
  }

  /** Latest condition assessment (by date). */
  private get latest(): ConditionAssessment | undefined {
    return [...this.assessments].sort((a, b) => b.date.localeCompare(a.date))[0];
  }

  /** Health Index card, from the latest assessment of every asset. */
  private loadIndex(): void {
    this.api.healthIndex().subscribe({ next: (v) => (this.healthIndex = v), error: () => (this.healthIndex = null) });
  }

  private refreshIndex(): void {
    this.loadIndex();
  }

  private get currentUser(): string {
    return this.auth.getUserEmail() ?? '';
  }

  // ===== Tones =====

  statusTone(status: string): string {
    return status === 'Active' || status === 'Checked Out' ? 'good' : status === 'Disposed' ? 'critical' : 'warn';
  }

  conditionTone(condition: string): string {
    return condition === 'Good' ? 'good' : condition === 'Fair' ? 'warn' : 'critical';
  }

  criticalityTone(level: string): string {
    return level === 'Critical' ? 'critical' : level === 'High' ? 'serious' : level === 'Medium' ? 'warn' : 'good';
  }

  healthTone(status: string): string {
    return status === 'Healthy' || status === 'Good' ? 'good' : status === 'Fair' ? 'warn' : status === 'Poor' ? 'serious' : 'critical';
  }

  scoreTone(score: number): string {
    return this.healthTone(healthStatus(score));
  }

  advice(status: HealthStatus): string {
    return STATUS_ADVICE[status];
  }

  // ===== KPI cards =====

  /** Stroke dash for the score ring. */
  ringDash(score: number): string {
    const on = (score / 100) * this.ringLength;
    return `${on.toFixed(1)} ${(this.ringLength - on).toFixed(1)}`;
  }

  /** Change against the previous monthly assessment, in percent. */
  get monthChange(): number | null {
    const h = this.health?.history;
    if (!h || h.length < 2 || !h[1].score) return null;
    return Math.round(((h[0].score - h[1].score) / h[1].score) * 1000) / 10;
  }

  /** Small sparkline of the last eight scores, oldest first. */
  get sparkline(): string {
    const pts = (this.health?.history ?? []).slice(0, 8).reverse();
    if (pts.length < 2) return '';
    const lo = Math.min(...pts.map((p) => p.score)) - 2;
    const hi = Math.max(...pts.map((p) => p.score)) + 2;
    return pts.map((p, i) => `${((i / (pts.length - 1)) * 150).toFixed(1)},${(36 - ((p.score - lo) / (hi - lo)) * 32).toFixed(1)}`).join(' ');
  }

  get daysToNextAssessment(): number | null {
    const next = this.health?.nextAssessment;
    if (!next) return null;
    return Math.round((parseDate(next).getTime() - parseDate(this.today).getTime()) / 86_400_000);
  }

  // ===== Trend chart =====

  get trendPoints(): TrendPoint[] {
    const recs = (this.health?.history ?? []).slice(0, this.trendRange).reverse();
    const plotW = CHART.w - CHART.left - CHART.right;
    const plotH = CHART.h - CHART.top - CHART.bottom;
    return recs.map((r, i) => ({
      r,
      x: CHART.left + (recs.length > 1 ? (i / (recs.length - 1)) * plotW : plotW / 2),
      y: CHART.top + (1 - r.score / 100) * plotH,
    }));
  }

  yFor(score: number): number {
    return CHART.top + (1 - score / 100) * (CHART.h - CHART.top - CHART.bottom);
  }

  get trendLine(): string {
    return this.trendPoints.map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(' ');
  }

  get trendArea(): string {
    const p = this.trendPoints;
    if (!p.length) return '';
    const base = this.yFor(0);
    return `M${p[0].x.toFixed(1)},${base} ` + p.map((q) => `L${q.x.toFixed(1)},${q.y.toFixed(1)}`).join(' ') + ` L${p[p.length - 1].x.toFixed(1)},${base} Z`;
  }

  get hoverPoint(): TrendPoint | null {
    return this.hoverIndex === null ? null : this.trendPoints[this.hoverIndex] ?? null;
  }

  // ===== Breakdown donut =====

  /** One arc per component, sized by its weight. */
  get donutArcs(): { dash: string; offset: number; key: string }[] {
    let start = 0;
    return (this.health?.breakdown ?? []).map((c) => {
      const len = (c.weight / 100) * this.donutLength;
      const gap = 2;
      const arc = { key: c.key, dash: `${Math.max(0, len - gap).toFixed(1)} ${(this.donutLength - len + gap).toFixed(1)}`, offset: -start };
      start += len;
      return arc;
    });
  }

  // ===== History =====

  get historyRows(): HealthRecord[] {
    const rows = (this.health?.history ?? []).slice(0, this.historyRange);
    return this.historyAll ? rows : rows.slice(0, 6);
  }

  get historyTotal(): number {
    return Math.min(this.historyRange, this.health?.history.length ?? 0);
  }

  viewTrendDetails(): void {
    this.historyAll = true;
    this.historyEl?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  // ===== Actions =====

  /** Records a manual health check now (the score comes from the current breakdown). */
  runHealthCheck(): void {
    this.closeMenus();
    const h = this.health;
    const latest = this.latest;
    if (!h || !latest || this.saving) return;
    if (this.asset.status === 'Disposed') {
      this.showToast('This asset has been disposed; health checks are no longer recorded.');
      return;
    }
    const score = Math.round(h.breakdown.reduce((s, c) => s + (c.score * c.weight) / 100, 0));
    const status = healthStatus(score);
    this.saving = true;
    this.api.recordHealthCheck(this.assetId, latest, score, this.currentUser, this.today).subscribe({
      next: (saved) => {
        this.saving = false;
        this.assessments = [...this.assessments, saved];
        // A new assessment is scheduled from this one
        const o = OVERRIDES.get(this.assetId);
        if (o) delete o.nextAssessment;
        this.rebuild();
        this.refreshIndex();
        this.showToast(`Health check recorded: ${score} / 100 (${status}).`);
      },
      error: (err) => {
        this.saving = false;
        this.showToast(apiErrorMessage(err, 'The health check could not be recorded.'));
      },
    });
  }

  openDetailsEdit(): void {
    this.closeMenus();
    if (!this.health) return;
    this.formError = '';
    const { method, assessedBy, nextAssessment, remarks } = this.health;
    this.detailsForm = { method, assessedBy, nextAssessment, remarks };
  }

  saveDetails(): void {
    const f = this.detailsForm;
    const latest = this.latest;
    if (!f || !this.health || !latest || this.saving) return;
    if (!f.method.trim() || !f.assessedBy.trim()) {
      this.formError = 'Enter the assessment method and who assessed the asset.';
      return;
    }
    const done = () => {
      OVERRIDES.set(this.assetId, { method: f.method.trim(), nextAssessment: f.nextAssessment });
      this.rebuild();
      this.detailsForm = null;
      this.showToast('Asset health details saved.');
    };
    const assessedBy = f.assessedBy.trim();
    const remarks = f.remarks.trim();
    if (assessedBy === latest.assessedBy && remarks === latest.remarks) {
      done();
      return;
    }
    // Assessed By and Remarks belong to the latest condition assessment
    this.saving = true;
    this.formError = '';
    this.api.updateLatest(latest, assessedBy, remarks).subscribe({
      next: (saved) => {
        this.saving = false;
        this.assessments = this.assessments.map((a) => (a.id === saved.id ? saved : a));
        done();
      },
      error: (err) => {
        this.saving = false;
        this.formError = apiErrorMessage(err, 'The health details could not be saved.');
      },
    });
  }

  openPlan(): void {
    this.closeMenus();
    this.planOpen = true;
  }

  isOverdue(date: string): boolean {
    return !!date && date < this.today;
  }

  exportRequest = (): ExportRequest => ({
    title: 'Asset Health Score History',
    fileBase: `${this.asset.tag}-health-history`,
    columns: [
      { label: 'Date', key: 'date' }, { label: 'Health Score', key: 'score', align: 'right' }, { label: 'Status', key: 'status' },
      { label: 'Trigger', key: 'trigger' }, { label: 'Comments', key: 'comments', width: 3 }, { label: 'Assessed By', key: 'assessedBy' },
    ],
    filters: { Asset: `${this.asset.name} (${this.asset.tag})` },
    rows: () => this.health?.history ?? [],
  });

  print(): void {
    this.closeMenus();
    window.print();
  }

  // ===== Menus =====

  toggleActions(event: Event): void {
    event.stopPropagation();
    this.actionsOpen = !this.actionsOpen;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.actionsOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
    this.detailsForm = null;
    this.planOpen = false;
  }

  tabClick(tab: AssetTabLink): void {
    if (!tab.path && !tab.active) this.showToast(`${tab.label} is not available in this demo.`);
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
