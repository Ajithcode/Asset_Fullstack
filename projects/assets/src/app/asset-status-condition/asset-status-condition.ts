import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  Activity,
  CalendarDays,
  ChartColumn,
  ChevronDown,
  ClipboardCheck,
  ClipboardList,
  Download,
  Gauge,
  HeartPulse,
  Pencil,
  Plus,
  Power,
  Printer,
  ScrollText,
  Timer,
  TriangleAlert,
  Wrench,
  X,
} from 'lucide-angular';
import { Subscription, forkJoin, from } from 'rxjs';
import {
  ASSET_TYPE_ICONS,
  AssetHeader,
  AssetTabLink,
  AuthService,
  assetTabs,
  conditionPill,
  criticalityPill,
  statusPill, pushToast } from 'shared-ui';
import { apiErrorMessage } from '../services/asset-api';
import { AssetLookupService, EMPTY_HEADER } from './asset-lookup.service';
import { AssetConditionService, ConditionAssessment, ConditionAssessmentFields } from './asset-condition.service';
import {
  AlertItem,
  AlertStatus,
  Condition,
  EnvReading,
  LifecycleInfo,
  MonthMetric,
  OperationalDetails,
  Reading,
  TimelineEvent,
  cloneDetail,
  loadAssetDetail,
} from '../asset-details/asset-details';
import { ExportMenu, ExportRequest } from 'shared-ui';

type SubTab = 'operational' | 'assessment' | 'performance' | 'environment' | 'alarms';
type TrendRange = 'all' | '3y' | '1y';
type ReadingState = 'Normal' | 'Warning' | 'Critical';

interface ChartPoint {
  a: ConditionAssessment;
  x: number;
  y: number;
}

const CONDITIONS: Condition[] = ['Excellent', 'Good', 'Fair', 'Poor', 'Critical'];
/** Health score drawn at each condition gridline of the trend chart (evenly spaced). */
const LEVEL_SCORE: Record<Condition, number> = { Excellent: 100, Good: 85, Fair: 70, Poor: 55, Critical: 40 };
const SCORE_MIN = 40;
const SCORE_MAX = 100;

/** Chart geometry in SVG user units; the SVG scales to its container width. */
const CHART = { w: 560, h: 210, left: 64, right: 18, top: 14, bottom: 30 };

const MONTH = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

@Component({
  selector: 'app-asset-status-condition',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-status-condition.html',
  // Split to keep each stylesheet under the anyComponentStyle budget
  styleUrls: ['./asset-status-condition.css', './asset-status-condition-panels.css'],
})
export class AssetStatusCondition implements OnDestroy {
  readonly icons = {
    Activity, CalendarDays, ChartColumn, ChevronDown, ClipboardCheck, ClipboardList, Download, Gauge, HeartPulse,
    Pencil, Plus, Power, Printer, ScrollText, Timer, TriangleAlert, Wrench, X,
  };

  private readonly lookup = inject(AssetLookupService);
  private readonly conditionApi = inject(AssetConditionService);
  private readonly auth = inject(AuthService);
  private loadSub?: Subscription;

  /** The asset named by ?tag=; when it is missing or unknown the page shows a "not found" message. */
  asset: AssetHeader = EMPTY_HEADER;
  /** assetRegistrationId of the asset, the key of the Asset API. */
  assetId = '';
  notFound = false;
  /** Set when the Asset API could not be read. */
  loadError = '';
  /** True while an assessment is being saved. */
  saving = false;
  requestedTag = '';
  readonly tabs: AssetTabLink[] = assetTabs('Status & Condition');
  readonly typeIcons = ASSET_TYPE_ICONS;
  readonly statusPill = statusPill;
  readonly conditionPill = conditionPill;
  readonly criticalityPill = criticalityPill;

  /** False until the asset's data file has loaded, or when it has none (the page then says so). */
  hasData = false;
  loading = false;

  readonly subTabs: { key: SubTab; label: string }[] = [
    { key: 'operational', label: 'Operational Status' },
    { key: 'assessment', label: 'Condition Assessment' },
    { key: 'performance', label: 'Performance Metrics' },
    { key: 'environment', label: 'Environmental Readings' },
    { key: 'alarms', label: 'Alarms & Events' },
  ];
  subTab: SubTab = 'operational';

  /** Ratings for the assessment form, from GET /api/asset-condition-assessments/ratings (in the API's order). */
  conditions: Condition[] = [];
  readonly operationalStatuses = ['Active', 'Standby', 'Under Maintenance', 'Out of Service', 'Inactive'];
  /** Modes that apply to this kind of asset, from its data file. */
  operatingModes: string[] = [];
  readonly lifecycleStages = ['Planned', 'Procured', 'Installed', 'In Operation', 'Under Overhaul', 'In Storage', 'Decommissioning', 'Disposed'];

  // ===== Data =====
  /** Condition assessments, from the Asset API. */
  assessments: ConditionAssessment[] = [];
  /** The asset's current (latest) assessment, from GET /api/asset-condition-assessments/current; null when none. */
  current: ConditionAssessment | null = null;
  // The rest (timeline, operational details, lifecycle, readings, alarms, performance) has no Asset API yet,
  // so it stays empty until one serves it.
  timeline: TimelineEvent[] = [];

  availability = 0;
  utilization = 0;
  lastMaintenance = '';

  operational: OperationalDetails = {
    status: '', statusSince: '', operatingMode: '', loadLabel: 'Current Load', currentLoad: 0, loadUnit: '', capacityLabel: 'Rated Capacity',
    ratedCapacity: 0, ratedUnit: '', capacityFactor: null, runningHours: 0, lastStart: '', lastStop: '', location: '', controlledBy: '', remarks: '',
  };

  lifecycle: LifecycleInfo = { stage: '', commissionedOn: '', expectedLifeYears: 0, nextAssessment: '', nextMaintenance: '' };

  readingsUpdatedAt = '';
  readings: Reading[] = [];
  alerts: AlertItem[] = [];
  environment: EnvReading[] = [];
  /** Heading of the performance table's consumption column, e.g. "Fuel Used (L)". */
  consumptionLabel = '';
  performance: MonthMetric[] = [];

  // ===== UI state =====
  trendRange: TrendRange = 'all';
  /** Index into chartPoints under the pointer / keyboard focus; null shows the latest point. */
  hoverIndex: number | null = null;
  actionsOpen = false;
  timelineOpen = false;
  readingsOpen = false;

  /** Assessment dialog: id null = new assessment. */
  assessmentForm: (ConditionAssessmentFields & { id: string | null }) | null = null;
  operationalForm: OperationalDetails | null = null;
  lifecycleForm: LifecycleInfo | null = null;
  formError = '';

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  /** Today as yyyy-MM-dd (local), for ages and overdue checks. */
  readonly today = toIsoDate(new Date());

  constructor() {
    this.conditionApi.getRatings().pipe(takeUntilDestroyed()).subscribe({
      next: (ratings) => (this.conditions = (ratings ?? []).map((r) => CONDITIONS.find((c) => c.toLowerCase() === r?.toLowerCase())).filter((c): c is Condition => !!c)),
      error: (err) => (this.formError = apiErrorMessage(err, 'Could not load the condition ratings.')),
    });
    inject(ActivatedRoute)
      .queryParamMap.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((params) => this.load(params.get('tag')));
  }

  private load(tag: string | null): void {
    this.requestedTag = tag ?? '';
    this.notFound = false;
    this.loadError = '';
    this.hasData = false;
    this.current = null;
    this.closeMenus();
    this.trendRange = 'all';
    this.hoverIndex = null;
    this.assessmentForm = null;
    this.operationalForm = null;
    this.lifecycleForm = null;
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
        this.loadSub = forkJoin({
          assessments: this.conditionApi.getForAsset(found.id),
          current: this.conditionApi.getCurrent(found.id),
          detail: from(loadAssetDetail(found.header.tag)),
        }).subscribe({
          next: ({ assessments, current, detail }) => {
            this.loading = false;
            this.assessments = assessments;
            this.current = current;
            this.applySampleDetail(detail);
            this.hasData = true;
          },
          error: (err) => this.failLoad(err),
        });
      },
      error: (err) => this.failLoad(err),
    });
  }

  private failLoad(err: unknown): void {
    this.loading = false;
    this.loadError = apiErrorMessage(err, 'Could not load the condition assessments.');
    this.showToast(this.loadError);
  }

  /** Parts of the page without an Asset API yet; empty when no detail data is available. */
  private applySampleDetail(detail: Awaited<ReturnType<typeof loadAssetDetail>>): void {
    if (!detail) {
      this.timeline = [];
      this.availability = this.utilization = 0;
      this.lastMaintenance = '';
      this.operational = { ...this.operational, status: this.asset.status, statusSince: '', location: this.asset.location };
      this.operatingModes = [];
      this.lifecycle = { stage: '', commissionedOn: '', expectedLifeYears: 0, nextAssessment: '', nextMaintenance: '' };
      this.readingsUpdatedAt = '';
      this.readings = this.alerts = [];
      this.environment = [];
      this.consumptionLabel = '';
      this.performance = [];
      return;
    }
    const s = cloneDetail(detail.status);
    this.timeline = s.timeline;
    this.availability = s.availability;
    this.utilization = s.utilization;
    this.lastMaintenance = s.lastMaintenance;
    this.operational = s.operational;
    this.operatingModes = s.operatingModes;
    this.lifecycle = s.lifecycle;
    this.readingsUpdatedAt = s.readingsUpdatedAt;
    this.readings = s.readings;
    this.alerts = s.alerts;
    this.environment = s.environment;
    this.consumptionLabel = s.consumptionLabel;
    this.performance = s.performance;
  }

  ngOnDestroy(): void {
    this.loadSub?.unsubscribe();
    clearTimeout(this.toastTimer);
  }

  /** Pill tone for the header's criticality chip (classes from the panels stylesheet). */
  criticalityTone(criticality: string): string {
    return criticality === 'Critical' ? 'critical' : criticality === 'Low' ? 'good' : 'warn';
  }

  // ===== Derived values =====

  /** Assessments oldest first. */
  get sortedAssessments(): ConditionAssessment[] {
    return [...this.assessments].sort((a, b) => a.date.localeCompare(b.date));
  }

  /** Current Condition Assessment panel: the asset's latest assessment (GET /api/asset-condition-assessments/current). */
  get latest(): ConditionAssessment | undefined {
    return this.current ?? undefined;
  }

  /** Reloads the current assessment after one was recorded or changed. */
  private refreshCurrent(): void {
    if (!this.assetId) return;
    this.conditionApi.getCurrent(this.assetId).subscribe({
      next: (c) => (this.current = c),
      error: (err) => this.showToast(apiErrorMessage(err, 'Could not reload the current assessment.')),
    });
  }

  /** Newest first, for the assessment history table. */
  get assessmentHistory(): ConditionAssessment[] {
    return [...this.sortedAssessments].reverse();
  }

  get recentTimeline(): TimelineEvent[] {
    return this.sortedTimeline.slice(0, 4);
  }

  get sortedTimeline(): TimelineEvent[] {
    return [...this.timeline].sort((a, b) => b.date.localeCompare(a.date));
  }

  /** Load as a share of rated real power (kVA × power factor). */
  /** Load as a percentage of rated capacity, or null when the two are not comparable. */
  get loadPercent(): number | null {
    const { capacityFactor, ratedCapacity, currentLoad } = this.operational;
    if (capacityFactor === null) return null;
    const rated = ratedCapacity * capacityFactor;
    return rated ? Math.round((currentLoad / rated) * 100) : 0;
  }

  get ageText(): string {
    if (!this.lifecycle.commissionedOn) return '-';
    return formatMonths(monthsBetween(this.lifecycle.commissionedOn, this.today));
  }

  get remainingLifeText(): string {
    if (!this.lifecycle.commissionedOn || !this.lifecycle.expectedLifeYears) return '-';
    const left = this.lifecycle.expectedLifeYears * 12 - monthsBetween(this.lifecycle.commissionedOn, this.today);
    return left > 0 ? formatMonths(left) : 'End of expected life reached';
  }

  isOverdue(date: string): boolean {
    return !!date && date < this.today;
  }

  conditionTone(condition: Condition | string | undefined): string {
    switch (condition) {
      case 'Excellent':
      case 'Good':
        return 'good';
      case 'Fair':
        return 'warn';
      case 'Poor':
        return 'serious';
      default:
        return 'critical';
    }
  }

  statusTone(status: string): string {
    return status === 'Active' ? 'good' : status === 'Standby' || status === 'Under Maintenance' ? 'warn' : 'critical';
  }

  readingText(r: Reading): string {
    return r.value.toFixed(r.decimals ?? 0);
  }

  readingState(r: Reading): ReadingState {
    if (r.min !== undefined && r.value < r.min) return 'Warning';
    if (r.max !== undefined && r.value > r.max) return 'Warning';
    return 'Normal';
  }

  readingPercent(r: Reading): number {
    return r.scaleMax ? Math.min(100, Math.max(0, (r.value / r.scaleMax) * 100)) : 0;
  }

  readingRange(r: Reading): string {
    if (r.min !== undefined && r.max !== undefined) return `${r.min} – ${r.max} ${r.unit}`.trim();
    if (r.min !== undefined) return `≥ ${r.min} ${r.unit}`.trim();
    if (r.max !== undefined) return `≤ ${r.max} ${r.unit}`.trim();
    return '-';
  }

  envState(e: EnvReading): ReadingState {
    const ok = e.limitType === 'max' ? e.value <= e.limit : e.value >= e.limit;
    if (ok) return e.limitType === 'max' && e.value > e.limit * 0.9 ? 'Warning' : 'Normal';
    return 'Critical';
  }

  get activeAlerts(): AlertItem[] {
    return this.alerts.filter((a) => a.status !== 'Resolved');
  }

  get sortedAlerts(): AlertItem[] {
    return [...this.alerts].sort((a, b) => b.raisedAt.localeCompare(a.raisedAt));
  }

  // ===== Condition trend chart =====

  readonly chart = CHART;

  get plotWidth(): number {
    return CHART.w - CHART.left - CHART.right;
  }

  get plotBottom(): number {
    return CHART.h - CHART.bottom;
  }

  get rangedAssessments(): ConditionAssessment[] {
    if (this.trendRange === 'all') return this.sortedAssessments;
    const months = this.trendRange === '3y' ? 36 : 12;
    const since = toIsoDate(addMonths(new Date(), -months));
    return this.sortedAssessments.filter((a) => a.date >= since);
  }

  /** Time span shown on the x-axis, padded to whole half-years. */
  private get domain(): [number, number] {
    const list = this.rangedAssessments;
    if (!list.length) return [0, 1];
    const first = parseDate(list[0].date);
    const last = parseDate(list[list.length - 1].date);
    const start = new Date(first.getFullYear(), first.getMonth() < 6 ? 0 : 6, 1);
    const endMonth = last.getMonth() < 6 ? 6 : 12;
    const end = new Date(last.getFullYear(), endMonth, 1);
    return [start.getTime(), end.getTime()];
  }

  private xFor(date: string | Date): number {
    const [d0, d1] = this.domain;
    const t = (typeof date === 'string' ? parseDate(date) : date).getTime();
    return CHART.left + ((t - d0) / (d1 - d0 || 1)) * this.plotWidth;
  }

  yFor(score: number): number {
    const clamped = Math.min(SCORE_MAX, Math.max(SCORE_MIN, score));
    return CHART.top + ((SCORE_MAX - clamped) / (SCORE_MAX - SCORE_MIN)) * (this.plotBottom - CHART.top);
  }

  get chartPoints(): ChartPoint[] {
    return this.rangedAssessments.map((a) => ({ a, x: this.xFor(a.date), y: this.yFor(a.healthScore) }));
  }

  /** Line segments, each coloured by the condition it leads to. */
  get chartSegments(): { x1: number; y1: number; x2: number; y2: number; tone: string }[] {
    const p = this.chartPoints;
    return p.slice(1).map((pt, i) => ({ x1: p[i].x, y1: p[i].y, x2: pt.x, y2: pt.y, tone: this.conditionTone(pt.a.overall) }));
  }

  get yLevels(): { label: Condition; y: number }[] {
    return CONDITIONS.map((label) => ({ label, y: this.yFor(LEVEL_SCORE[label]) }));
  }

  /** Half-year ticks (Jan / Jul) across the domain. */
  get xTicks(): { label: string; x: number }[] {
    const [d0, d1] = this.domain;
    const ticks: { label: string; x: number }[] = [];
    for (let d = new Date(d0); d.getTime() < d1; d = addMonths(d, 6)) {
      ticks.push({ label: `${MONTH[d.getMonth()]} ${d.getFullYear()}`, x: this.xFor(d) });
    }
    return ticks;
  }

  /** Hit areas: each point owns the band halfway to its neighbours, so hovering anywhere in a column works. */
  get hitBands(): { x: number; w: number }[] {
    const p = this.chartPoints;
    return p.map((pt, i) => {
      const left = i === 0 ? CHART.left : (p[i - 1].x + pt.x) / 2;
      const right = i === p.length - 1 ? CHART.w - CHART.right : (pt.x + p[i + 1].x) / 2;
      return { x: left, w: Math.max(1, right - left) };
    });
  }

  get focusPoint(): ChartPoint | undefined {
    const p = this.chartPoints;
    return p[this.hoverIndex ?? p.length - 1];
  }

  /** Tooltip position as % of the chart box, flipped to the left near the right edge. */
  get tooltipStyle(): Record<string, string> {
    const pt = this.focusPoint;
    if (!pt) return {};
    const leftPct = (pt.x / CHART.w) * 100;
    const topPct = (pt.y / CHART.h) * 100;
    return {
      left: `${leftPct}%`,
      top: `${topPct}%`,
      transform: leftPct > 60 ? 'translate(calc(-100% - 12px), -110%)' : 'translate(12px, -110%)',
    };
  }

  onTrendRangeChange(): void {
    this.hoverIndex = null;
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
    this.timelineOpen = this.readingsOpen = false;
    this.assessmentForm = null;
    this.operationalForm = null;
    this.lifecycleForm = null;
  }

  tabClick(tab: AssetTabLink): void {
    if (!tab.path && !tab.active) this.showToast(`${tab.label} is not available in this demo.`);
  }

  // ===== Assessments =====

  openNewAssessment(): void {
    this.closeMenus();
    this.formError = '';
    if (!this.conditions.length) this.formError = 'Condition ratings could not be loaded from the server; reload the page to try again.';
    const base = this.latest;
    this.assessmentForm = {
      id: null,
      date: this.today,
      assessedBy: this.currentUser,
      overall: '' as Condition,
      healthScore: base?.healthScore ?? 85,
      physical: '' as Condition,
      performance: '' as Condition,
      safety: '' as Condition,
      remarks: '',
    };
  }

  openEditAssessment(a: ConditionAssessment | undefined): void {
    if (!a) return;
    this.formError = '';
    const { assetRegistrationId, ...fields } = a;
    this.assessmentForm = { ...fields };
    // Then the stored record (GET /api/asset-condition-assessments/{id}), unless the form was closed or switched meanwhile
    this.conditionApi.getById(a.id).subscribe({
      next: (stored) => {
        if (this.assessmentForm?.id !== a.id) return;
        const { assetRegistrationId: _, ...storedFields } = stored;
        this.assessmentForm = { ...storedFields };
      },
      error: (err) => (this.formError = apiErrorMessage(err, 'Could not load the latest assessment details.')),
    });
  }

  /** Signed-in user, the default "Assessed By". */
  private get currentUser(): string {
    return this.auth.getUserEmail() ?? '';
  }

  saveAssessment(): void {
    const f = this.assessmentForm;
    if (!f || this.saving) return;
    const score = Number(f.healthScore);
    if (!f.date || !f.assessedBy.trim()) {
      this.formError = 'Enter the assessment date and who assessed it.';
      return;
    }
    if (!f.overall) {
      this.formError = 'Select the overall condition.';
      return;
    }
    if (!(score >= 0 && score <= 100)) {
      this.formError = 'Health score must be between 0 and 100.';
      return;
    }
    if (f.date > this.today) {
      this.formError = 'The assessment date cannot be in the future.';
      return;
    }
    const previous = this.latest?.overall;
    const { id, ...fields } = f;
    const request = id === null ? this.conditionApi.create(this.assetId, fields) : this.conditionApi.update(id, fields);
    this.saving = true;
    this.formError = '';
    request.subscribe({
      next: (record) => {
        this.saving = false;
        if (id === null) {
          this.assessments = [...this.assessments, record];
          const changed = previous && previous !== record.overall;
          this.timeline = [
            ...this.timeline,
            {
              date: record.date,
              title: changed ? `Condition changed to ${record.overall}` : `Condition assessed as ${record.overall}`,
              by: record.assessedBy,
              condition: record.overall,
            },
          ];
          if (this.isOverdue(this.lifecycle.nextAssessment) || this.lifecycle.nextAssessment <= record.date) {
            // Schedule the next assessment six months on
            this.lifecycle.nextAssessment = toIsoDate(addMonths(parseDate(record.date), 6));
          }
          this.showToast('Assessment recorded.');
        } else {
          this.assessments = this.assessments.map((a) => (a.id === record.id ? record : a));
          this.showToast('Assessment updated.');
        }
        this.refreshCurrent();
        this.hoverIndex = null;
        this.assessmentForm = null;
      },
      error: (err) => {
        this.saving = false;
        this.formError = apiErrorMessage(err, 'The assessment could not be saved.');
      },
    });
  }

  // ===== Operational details / lifecycle =====

  openOperationalEdit(): void {
    this.formError = '';
    this.operationalForm = { ...this.operational };
  }

  saveOperational(): void {
    const f = this.operationalForm;
    if (!f) return;
    if (!f.status || !f.statusSince) {
      this.formError = 'Enter the operational status and since when it applies.';
      return;
    }
    if (f.currentLoad < 0 || f.ratedCapacity <= 0 || f.runningHours < 0) {
      this.formError = 'Load, rated capacity and running hours must be positive numbers.';
      return;
    }
    if (f.status !== this.operational.status) {
      this.timeline = [...this.timeline, { date: f.statusSince, title: `Status changed to ${f.status}`, by: this.currentUser, status: f.status }];
    }
    this.operational = { ...f, location: f.location.trim(), controlledBy: f.controlledBy.trim(), remarks: f.remarks.trim() };
    this.operationalForm = null;
    this.showToast('Operational details saved.');
  }

  openLifecycleEdit(): void {
    this.formError = '';
    this.lifecycleForm = { ...this.lifecycle };
  }

  saveLifecycle(): void {
    const f = this.lifecycleForm;
    if (!f) return;
    if (!f.stage || !(f.expectedLifeYears > 0)) {
      this.formError = 'Enter the lifecycle stage and an expected useful life above zero.';
      return;
    }
    this.lifecycle = { ...f };
    this.lifecycleForm = null;
    this.showToast('Lifecycle details saved.');
  }

  // ===== Alarms =====

  setAlertStatus(alert: AlertItem, status: AlertStatus): void {
    alert.status = status;
    this.showToast(`Alert marked ${status.toLowerCase()}.`);
  }

  // ===== Export / print =====

  exportRequest = (): ExportRequest<ConditionAssessment> => ({
    title: 'Condition Assessments',
    fileBase: `${this.asset.tag}-condition-assessments`,
    columns: [
      { label: 'Date', key: 'date' }, { label: 'Assessed By', key: 'assessedBy' }, { label: 'Overall Condition', key: 'overall' }, { label: 'Health Score', value: (a) => `${a.healthScore}%`, align: 'right' },
      { label: 'Physical', key: 'physical' }, { label: 'Performance', key: 'performance' }, { label: 'Safety', key: 'safety' }, { label: 'Remarks', key: 'remarks', width: 3 },
    ],
    filters: { Asset: `${this.asset.name} (${this.asset.tag})` },
    rows: () => this.assessmentHistory,
  });

  print(): void {
    this.closeMenus();
    window.print();
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}

// ===== Date helpers (local time, yyyy-MM-dd strings) =====

function pad(n: number): string {
  return String(n).padStart(2, '0');
}

function toIsoDate(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

function parseDate(iso: string): Date {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  return new Date(y, m - 1, d);
}

function addMonths(d: Date, months: number): Date {
  return new Date(d.getFullYear(), d.getMonth() + months, d.getDate());
}

/** Whole months from one date to another. */
function monthsBetween(fromIso: string, toIso: string): number {
  if (!fromIso || !toIso) return 0;
  const a = parseDate(fromIso);
  const b = parseDate(toIso);
  return Math.max(0, (b.getFullYear() - a.getFullYear()) * 12 + b.getMonth() - a.getMonth() - (b.getDate() < a.getDate() ? 1 : 0));
}

/** 44 -> "3 Years 8 Months". */
function formatMonths(total: number): string {
  const years = Math.floor(total / 12);
  const months = total % 12;
  const parts = [];
  if (years) parts.push(`${years} Year${years === 1 ? '' : 's'}`);
  if (months || !years) parts.push(`${months} Month${months === 1 ? '' : 's'}`);
  return parts.join(' ');
}
