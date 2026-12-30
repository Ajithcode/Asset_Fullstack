import { AfterViewInit, Component, DestroyRef, ElementRef, HostListener, NgZone, OnDestroy, OnInit, ViewChild, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowUp,
  CalendarDays,
  ChartColumn,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  Clock,
  Database,
  Download,
  Ellipsis,
  Eye,
  FilePlus,
  FileText,
  History,
  House,
  LayoutTemplate,
  Lightbulb,
  PieChart,
  Plus,
  Search,
  Settings,
  ShieldCheck,
  Star,
  TriangleAlert,
  Upload,
  Users,
  CalendarClock,
  CircleCheck,
  Box,
  Heart,
} from 'lucide-angular';
import { ActivityPoint, CHANNEL_COLORS, MODULES, MODULE_PALETTE, SERIES, SeriesKey, isoDate } from './report-data';
import {
  LibraryTab, REPORTS_MAX_PAGE, ReportsActivityRowDto, ReportsDashboardApi, ReportsFiltersDto, ReportsMostViewedDto, ReportsOverviewDto, ReportsPreviewDto, ReportsQuery,
  ReportsRowDto, ReportsScheduleRowDto, saveBlob,
} from './reports-api';
import { DrillDialog } from '../shared/drill-dialog/drill-dialog';
import { Drill, DrillColumn, DrillRow, pct } from '../shared/drill-dialog/drill';

/** A row of the Report Library (GET …/reports/library), with its dates in local time. */
interface LibRow {
  source: string;
  id: string;
  code: string;
  name: string;
  description: string;
  module: string;
  owner: string;
  /** PDF, XLSX or CSV; '' when the report has neither a schedule nor an export */
  type: string;
  status: string;
  views: number;
  favorite: boolean;
  canFavorite: boolean;
  /** Local "YYYY-MM-DD" / "HH:mm" of lastUpdated ('' when unknown) */
  date: string;
  time: string;
}

/** A Scheduled Reports row (GET …/reports or …/reports/schedules). */
interface SchedRow {
  source: string;
  id: string;
  code: string;
  name: string;
  cadence: string;
  recipients: number;
  /** Local "YYYY-MM-DD" of the next run ('' when paused or unknown) */
  nextRun: string;
  lastRun: string;
  lastStatus: string;
  active: boolean;
  stale: boolean;
  /** Only Reporting Engine schedules can be paused / resumed from here. */
  canToggle: boolean;
  icon: 'file' | 'alert' | 'chart' | 'shield';
  tone: 'blue' | 'red' | 'violet';
}

interface RecentRow {
  owner: string;
  action: string;
  message: string;
  at: string;
}

interface TopRow {
  source: string;
  code: string;
  name: string;
  views: number;
  color: string;
}

type InsightKey = 'pending-approval' | 'failed-deliveries' | 'active-schedules' | 'stale-data';
type KpiKind = 'total' | 'scheduled' | 'generated' | 'freshness' | 'pending';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
// Activity chart geometry (SVG user units); the width follows the card's width (1 unit = 1px)
const CW = 640;
const CW_MIN = 280;
const CH = 200;
const CP = { l: 30, r: 8, t: 10, b: 22 };
const TYPE_COLORS: Record<string, string> = { PDF: '#dc2626', XLSX: '#15803d', CSV: '#1d4ed8' };
const DATA_COLORS: Record<string, string> = { Fresh: '#16a34a', Stale: '#dc2626' };
const NEEDS_REVIEW = 'needs review';
const INSIGHTS: Record<InsightKey, { label: string; icon: typeof Star; tone: string }> = {
  'pending-approval': { label: 'reports awaiting approval', icon: FileText, tone: 'amber' },
  'failed-deliveries': { label: 'failed deliveries', icon: TriangleAlert, tone: 'red' },
  'active-schedules': { label: 'active schedules', icon: CalendarDays, tone: 'blue' },
  'stale-data': { label: 'reports with stale data', icon: Database, tone: 'violet' },
};

/** Local "YYYY-MM-DD" and "HH:mm" of an API date-time ('' when missing). */
function local(v: string | null | undefined): { date: string; time: string } {
  if (!v) return { date: '', time: '' };
  const d = new Date(v);
  if (isNaN(d.getTime())) return { date: '', time: '' };
  return { date: isoDate(d), time: `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}` };
}

/** First validation error, the server's message, or a fallback. */
function apiError(err: unknown, fallback: string): string {
  if (!(err instanceof HttpErrorResponse)) return fallback;
  const e = err.error as { errors?: Record<string, string[]>; message?: string; detail?: string; title?: string } | null;
  const first = e?.errors ? Object.values(e.errors)[0]?.[0] : undefined;
  return first || e?.message || e?.detail || (err.status === 0 ? 'The reports service is not reachable.' : fallback);
}

@Component({
  selector: 'app-report',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, DrillDialog],
  templateUrl: './report.html',
  // header, filters, KPI cards, menus, tables and charts come from the IoT and Asset overviews
  styleUrls: ['../iot-tracking-overview/iot-tracking-overview.css', '../iot-tracking-overview/iot-tracking-overview-panels.css', '../asset-overview/asset-overview.css', './report.css'],
})
export class Report implements OnInit, AfterViewInit, OnDestroy {
  /** Stable identity for *ngFor: rows are updated in place instead of being destroyed and recreated on every change-detection pass. */
  readonly byIdx = (i: number) => i;
  readonly icons = {
    ArrowDown, ArrowUp, Box, CalendarClock, CalendarDays, ChartColumn, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, Clock, Database, Download, Ellipsis, Eye, FilePlus,
    FileText, Heart, History, House, LayoutTemplate, Lightbulb, PieChart, Plus, Search, Settings, ShieldCheck, Star, TriangleAlert, Upload, Users,
  };
  readonly scheduleIcons: Record<SchedRow['icon'], typeof Star> = { file: FileText, alert: TriangleAlert, chart: ChartColumn, shield: ShieldCheck };
  readonly previewIcons = { blue: Box, green: Heart, red: TriangleAlert };
  readonly series = SERIES;
  cw = CW;
  readonly ch = CH;
  readonly cp = CP;

  // Filter options (GET …/reports/filters)
  periods: number[] = [7, 30, 90];
  moduleOptions: string[] = [];
  fileTypes: string[] = [];
  owners: string[] = [];

  // Page filters
  period = 30;
  periodOpen = false;
  module = '';
  fileType = '';
  owner = '';

  // Dashboard (GET …/reports)
  overview: ReportsOverviewDto | null = null;
  loading = false;

  // Activity chart
  hiddenSeries = new Set<SeriesKey>();
  hoverDay: number | null = null;
  hoverModule: string | null = null;

  // Library (GET …/reports/library, paged on the server)
  tab: LibraryTab = 'all';
  search = '';
  libModule = '';
  libType = '';
  page = 0;
  readonly pageSize = 6;
  pageRows: LibRow[] = [];
  libTotal = 0;
  libLoading = false;
  menuOpen = '';

  // Preview (GET …/reports/preview)
  preview: ReportsPreviewDto | null = null;
  selectedKey = '';

  // Schedules / recent activity: the dashboard's first rows, or every row after View All
  showAllSchedules = false;
  showAllRecent = false;
  private allSchedules: SchedRow[] | null = null;
  private allRecent: RecentRow[] | null = null;

  toast = '';
  /** Drill-down popup for the clicked widget element. */
  drill: Drill | null = null;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private searchTimer?: ReturnType<typeof setTimeout>;
  private overviewSub?: Subscription;
  private librarySub?: Subscription;
  private previewSub?: Subscription;
  private readonly moduleColors = new Map<string, string>(MODULES.map((m) => [m.name.toLowerCase(), m.color]));
  @ViewChild('chartEl') private chartEl?: ElementRef<HTMLDivElement>;
  private chartResize?: ResizeObserver;
  private readonly api = inject(ReportsDashboardApi);
  private readonly router = inject(Router);
  private readonly zone = inject(NgZone);
  private readonly destroyRef = inject(DestroyRef);
  private readonly today = new Date();

  ngOnInit(): void {
    this.api.filters().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (f) => this.applyFilterOptions(f),
      error: (err) => console.warn('[reports] filters failed', err),
    });
    this.reload();
  }

  /** Redraws the activity chart at its card's width as the grid columns change (window, breakpoints, sidebar). */
  ngAfterViewInit(): void {
    const el = this.chartEl?.nativeElement;
    if (!el) return;
    this.chartResize = new ResizeObserver(() => {
      if (!el.clientWidth) return;
      const cw = Math.max(CW_MIN, Math.round(el.clientWidth));
      // ResizeObserver callbacks run outside Angular's zone
      if (cw !== this.cw) this.zone.run(() => (this.cw = cw));
    });
    this.chartResize.observe(el);
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
    clearTimeout(this.searchTimer);
    this.chartResize?.disconnect();
    this.overviewSub?.unsubscribe();
    this.librarySub?.unsubscribe();
    this.previewSub?.unsubscribe();
  }

  // ===== Loading =====

  private applyFilterOptions(f: ReportsFiltersDto): void {
    this.moduleOptions = f.modules ?? [];
    this.fileTypes = f.types ?? [];
    this.owners = f.owners ?? [];
    if (f.days?.length) this.periods = f.days;
    if (f.defaultDays && f.defaultDays !== this.period && this.periods.includes(f.defaultDays)) {
      this.period = f.defaultDays;
      this.reload();
    }
  }

  private get query(): ReportsQuery {
    return { days: this.period, module: this.module || undefined, type: this.fileType || undefined, owner: this.owner || undefined };
  }

  /** The library's own Module / File Type pickers narrow the page filters. */
  private get libraryQuery(): ReportsQuery {
    return { ...this.query, module: this.libModule || this.query.module, type: this.libType || this.query.type };
  }

  /** Reloads the dashboard and the library for the filters. */
  reload(): void {
    this.hoverDay = null;
    this.allSchedules = null;
    this.allRecent = null;
    this.loading = true;
    this.overviewSub?.unsubscribe();
    this.overviewSub = this.api.overview(this.query).subscribe({
      next: (o) => {
        this.loading = false;
        this.overview = o;
        if (this.showAllSchedules) this.loadAllSchedules();
        if (this.showAllRecent) this.loadAllRecent();
        // keep the report picked in the library; otherwise show the dashboard's featured one
        if (!this.selectedKey || !this.preview) {
          this.preview = o.preview;
          this.selectedKey = o.preview ? this.keyOf(o.preview.report) : '';
        }
      },
      error: (err) => {
        this.loading = false;
        this.overview = null;
        this.showToast(apiError(err, 'Could not load the reports dashboard.'));
      },
    });
    this.page = 0;
    this.loadLibrary();
  }

  loadLibrary(): void {
    this.libLoading = true;
    this.librarySub?.unsubscribe();
    this.librarySub = this.api.library(this.libraryQuery, this.tab, this.search, this.page + 1, this.pageSize).subscribe({
      next: (res) => {
        this.libLoading = false;
        this.pageRows = (res.items ?? []).map((r) => this.toRow(r));
        this.libTotal = res.total ?? this.pageRows.length;
      },
      error: (err) => {
        this.libLoading = false;
        this.pageRows = [];
        this.libTotal = 0;
        this.showToast(apiError(err, 'Could not load the report library.'));
      },
    });
  }

  private toRow(r: ReportsRowDto): LibRow {
    const { date, time } = local(r.lastUpdated);
    return {
      source: r.source, id: r.id, code: r.code, name: r.name, description: r.description ?? '', module: r.module, owner: r.owner, type: (r.type ?? '').toUpperCase(),
      status: r.status ?? '', views: r.views ?? 0, favorite: !!r.isFavorite, canFavorite: !!r.canFavorite, date, time,
    };
  }

  private toSchedule(s: ReportsScheduleRowDto): SchedRow {
    const failed = (s.lastStatus ?? '').toLowerCase() === 'failed';
    return {
      source: s.source, id: s.id, code: s.reportCode, name: s.name, cadence: s.schedule, recipients: s.recipients ?? 0,
      nextRun: local(s.nextRunAt).date, lastRun: local(s.lastRunAt).date, lastStatus: s.lastStatus ?? '', active: s.isActive, stale: s.isStale,
      canToggle: s.source === 'engine',
      icon: failed ? 'alert' : s.isStale ? 'shield' : s.source === 'engine' ? 'chart' : 'file',
      tone: failed ? 'red' : s.isStale ? 'violet' : 'blue',
    };
  }

  private toRecent(e: ReportsActivityRowDto): RecentRow {
    return { owner: e.user || 'System', action: e.action, message: e.message, at: e.at };
  }

  private loadAllSchedules(): void {
    this.api.schedules(this.query).subscribe({
      next: (res) => (this.allSchedules = (res.items ?? []).map((s) => this.toSchedule(s))),
      error: (err) => this.showToast(apiError(err, 'Could not load the scheduled reports.')),
    });
  }

  private loadAllRecent(): void {
    this.api.activity(this.query).subscribe({
      next: (res) => (this.allRecent = (res.items ?? []).map((e) => this.toRecent(e))),
      error: (err) => this.showToast(apiError(err, 'Could not load the recent activity.')),
    });
  }

  // ===== Filters =====

  get periodLabel(): string {
    return `Last ${this.period} Days`;
  }

  setPeriod(v: number): void {
    this.period = v;
    this.periodOpen = false;
    this.reload();
  }

  onFilter(): void {
    this.reload();
  }

  onLibraryFilter(): void {
    this.page = 0;
    this.loadLibrary();
  }

  onSearch(): void {
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.onLibraryFilter(), 300);
  }

  // ===== KPIs =====

  get kpis() {
    const c = this.overview?.cards;
    const f = c?.dataFreshness;
    return {
      total: c?.totalReports.value ?? 0,
      totalChange: c?.totalReports.change ?? null,
      scheduled: c?.scheduledReports.value ?? 0,
      scheduledPct: c?.scheduledReports.percent ?? 0,
      generated: c?.reportsGenerated.value ?? 0,
      generatedChange: c?.reportsGenerated.change ?? null,
      top: c?.mostViewed ?? null,
      freshness: f?.value ?? null,
      freshnessTarget: f?.target ?? 95,
      freshnessStatus: f?.status ?? null,
      freshnessOk: f?.value !== null && f?.value !== undefined && f.value >= (f.target ?? 95),
      pending: c?.pendingApprovals ?? 0,
    };
  }

  // ===== Reporting activity =====

  toggleSeries(key: SeriesKey): void {
    if (this.hiddenSeries.has(key)) this.hiddenSeries.delete(key);
    else this.hiddenSeries.add(key);
  }

  get activity() {
    const vals: ActivityPoint[] = this.overview?.activity ?? [];
    const bars = SERIES.filter((s) => s.key !== 'scheduled' && !this.hiddenSeries.has(s.key));
    const showLine = !this.hiddenSeries.has('scheduled');
    const max = Math.max(1, ...vals.flatMap((v) => [...bars.map((s) => v[s.key]), showLine ? v.scheduled : 0]));
    const step = max > 200 ? 50 : max > 80 ? 20 : max > 40 ? 10 : 5;
    const top = Math.ceil(max / step) * step;
    const plotH = CH - CP.t - CP.b;
    const slot = (this.cw - CP.l - CP.r) / Math.max(1, vals.length);
    const groupW = slot * 0.78;
    const barW = bars.length ? groupW / bars.length : 0;
    const x = (i: number) => CP.l + slot * i + slot / 2;
    const y = (v: number) => CH - CP.b - (v / top) * plotH;
    const rects = vals.flatMap((v, i) => bars.map((s, j) => ({
      x: x(i) - groupW / 2 + j * barW, y: y(v[s.key]), w: Math.max(0.6, barW - (barW > 3 ? 0.8 : 0.2)), h: CH - CP.b - y(v[s.key]), color: s.color,
    })));
    const pts = vals.map((v, i) => ({ x: x(i), y: y(v.scheduled) }));
    const ticks = Array.from({ length: top / step + 1 }, (_, i) => ({ y: y(i * step), label: String(i * step) }));
    const every = Math.ceil(vals.length / 10);
    const labels = vals.map((v, i) => ({ i, v })).filter(({ i }) => i % every === 0).map(({ i, v }) => ({ x: x(i), label: v.label }));
    return { vals, rects, line: showLine ? pts.map((p, i) => `${i ? 'L' : 'M'}${p.x},${p.y}`).join(' ') : '', pts: showLine && vals.length <= 31 ? pts : [], ticks, labels, slot, x };
  }

  // ===== Reports by module =====

  moduleColor(name: string): string {
    const key = (name ?? '').toLowerCase();
    let color = this.moduleColors.get(key);
    if (!color) {
      color = MODULE_PALETTE[(this.moduleColors.size - MODULES.length) % MODULE_PALETTE.length];
      this.moduleColors.set(key, color);
    }
    return color;
  }

  get byModule() {
    const slices = this.overview?.byModule ?? [];
    const total = slices.reduce((s, m) => s + m.count, 0);
    const C = 2 * Math.PI * 46;
    let acc = 0;
    const rows = slices.map((m) => {
      const len = total ? (m.count / total) * C : 0;
      const row = { name: m.name, color: this.moduleColor(m.name), count: m.count, pct: m.percent, dash: `${Math.max(0, len - (m.count && m.count < total ? 1.5 : 0))} ${C}`, offset: -acc };
      acc += len;
      return row;
    });
    return { total, rows };
  }

  moduleCount(name: string): number {
    return this.overview?.byModule.find((m) => m.name === name)?.count ?? 0;
  }

  pickModule(name: string): void {
    this.module = this.module === name ? '' : name;
    this.onFilter();
  }

  // ===== Insights =====

  get insights(): { key: InsightKey; count: number; label: string; icon: typeof Star; tone: string }[] {
    return (this.overview?.insights ?? [])
      .filter((i) => i.key in INSIGHTS)
      .map((i) => ({ key: i.key as InsightKey, count: i.count, ...INSIGHTS[i.key as InsightKey] }));
  }

  // ===== Library =====

  setTab(t: LibraryTab): void {
    this.tab = t;
    this.onLibraryFilter();
  }

  get pages(): number {
    return Math.max(1, Math.ceil(this.libTotal / this.pageSize));
  }

  setPage(p: number): void {
    this.page = Math.min(Math.max(0, p), this.pages - 1);
    this.loadLibrary();
  }

  typeClass(type: string): string {
    return 'ty--' + (type === 'XLSX' ? 'xls' : type.toLowerCase());
  }

  /** Custom reports only: PUT api/custom-reports/{code}/favorite (Report Analytics). */
  toggleFavorite(r: LibRow): void {
    this.menuOpen = '';
    if (!r.canFavorite) {
      this.showToast('Only custom reports can be added to favorites.');
      return;
    }
    const next = !r.favorite;
    r.favorite = next;
    this.api.setFavorite(r.code, next).subscribe({
      next: () => {
        if (this.tab === 'favorites') this.loadLibrary();
      },
      error: (err) => {
        r.favorite = !next;
        this.showToast(apiError(err, 'Could not update the favorite.'));
      },
    });
  }

  private keyOf(r: { source: string; code: string }): string {
    return `${r.source}:${r.code}`;
  }

  isSelected(r: { source: string; code: string }): boolean {
    return this.selectedKey === this.keyOf(r);
  }

  /** Shows the report in Report Preview (GET …/reports/preview). */
  select(r: { source: string; code: string }): void {
    const key = this.keyOf(r);
    if (key === this.selectedKey && this.preview) return;
    this.selectedKey = key;
    this.previewSub?.unsubscribe();
    this.previewSub = this.api.preview(r.code, r.source).subscribe({
      next: (p) => (this.preview = p),
      error: (err) => {
        this.preview = null;
        this.showToast(apiError(err, 'Could not load the report preview.'));
      },
    });
  }

  get selected() {
    const p = this.preview;
    if (!p) return null;
    const g = local(p.generatedAt ?? p.report.lastUpdated);
    return { ...this.toRow(p.report), generatedDate: g.date, generatedTime: g.time, canDownload: !!p.downloadUrl };
  }

  /** Headline figures of the previewed report (asset reports only). */
  get previewStats(): { label: string; value: string; tone: 'blue' | 'green' | 'red' }[] {
    const a = this.preview?.assets;
    if (!a) return [];
    return [
      { label: 'Total Assets', value: a.totalAssets.toLocaleString(), tone: 'blue' },
      { label: 'Active', value: a.activePercent === null ? '-' : `${a.activePercent}%`, tone: 'green' },
      { label: 'Critical', value: a.critical.toLocaleString(), tone: 'red' },
    ];
  }

  // ===== Performance, delivery, schedules, recent =====

  get topViewed(): TopRow[] {
    return (this.overview?.mostViewed ?? []).map((m, i) => ({ ...m, color: MODULE_PALETTE[i % MODULE_PALETTE.length] }));
  }

  get topMax(): number {
    return Math.max(1, ...this.topViewed.map((r) => r.views));
  }

  get delivery() {
    const d = this.overview?.delivery;
    const C = 2 * Math.PI * 16;
    const rows = (d?.channels ?? []).map((c) => {
      const rate = c.successRate;
      return {
        key: c.key, channel: c.name, color: CHANNEL_COLORS[c.key] ?? '#64748b', count: c.count,
        // file exports record no failures: their count is shown as exported
        ok: c.succeeded ?? c.count, caption: c.succeeded === null ? 'exported' : 'successful',
        rate, dash: `${((rate ?? 0) / 100) * C} ${C}`,
      };
    });
    const CB = 2 * Math.PI * 30;
    const rate = d?.successRate ?? null;
    return { rows, ok: d?.succeeded ?? 0, all: d?.total ?? 0, rate, dash: `${((rate ?? 0) / 100) * CB} ${CB}` };
  }

  get scheduleRows(): SchedRow[] {
    return this.showAllSchedules && this.allSchedules ? this.allSchedules : (this.overview?.schedules ?? []).map((s) => this.toSchedule(s));
  }

  toggleAllSchedules(): void {
    this.showAllSchedules = !this.showAllSchedules;
    if (this.showAllSchedules && !this.allSchedules) this.loadAllSchedules();
  }

  /** Reporting Engine schedules: POST api/reporting-engine/schedules/{id}/pause|resume (Shared Platform). */
  toggleSchedule(s: SchedRow, input?: HTMLInputElement): void {
    if (!s.canToggle) {
      if (input) input.checked = s.active;
      this.showToast(`${s.name} is scheduled in ${s.source === 'standard' ? 'Standard Reports' : 'Custom Reports'}; change it there.`);
      return;
    }
    const next = !s.active;
    this.api.setEngineSchedule(s.id, next).subscribe({
      next: () => {
        this.showToast(`${s.name} ${next ? 'resumed' : 'paused'}.`);
        this.reload();
      },
      error: (err) => {
        if (input) input.checked = s.active;
        this.showToast(apiError(err, `Could not ${next ? 'resume' : 'pause'} the schedule.`));
      },
    });
  }

  get recent(): RecentRow[] {
    return this.showAllRecent && this.allRecent ? this.allRecent : (this.overview?.recentActivity ?? []).map((e) => this.toRecent(e));
  }

  toggleAllRecent(): void {
    this.showAllRecent = !this.showAllRecent;
    if (this.showAllRecent && !this.allRecent) this.loadAllRecent();
  }

  // ===== Drill-down popup =====

  private get scope(): string {
    return `${this.periodLabel} · ${[this.module, this.fileType, this.owner].filter(Boolean).join(' · ') || 'All modules, types and owners'}`;
  }

  private reportColumns(...extra: DrillColumn[]): DrillColumn[] {
    return [
      { key: 'id', label: 'Report ID' }, { key: 'name', label: 'Report Name' }, { key: 'module', label: 'Module' },
      { key: 'owner', label: 'Owner' }, { key: 'type', label: 'Type', pill: TYPE_COLORS }, ...extra, { key: 'views', label: 'Views', num: true }, { key: 'updated', label: 'Last Updated' },
    ];
  }

  private reportRows(list: LibRow[], extra: (r: LibRow) => Record<string, string | number> = () => ({})): DrillRow[] {
    return list.map((r) => ({
      cells: { id: r.code, name: r.name, module: r.module, owner: r.owner, type: r.type || '-', views: r.views, updated: r.date ? `${r.date} ${r.time}` : '-', ...extra(r) },
      open: () => this.reportDrill(r),
    }));
  }

  private reportDrill(r: LibRow): Drill {
    const pending = r.status.toLowerCase() === NEEDS_REVIEW;
    return {
      title: r.name,
      subtitle: `${r.code} · ${r.module}`,
      stats: [
        { label: 'Views', value: r.views.toLocaleString() },
        { label: 'Type', value: r.type || '-', color: TYPE_COLORS[r.type] },
        ...(r.status ? [{ label: 'Status', value: r.status, color: pending ? '#d97706' : undefined }] : []),
      ],
      fields: [
        { label: 'Owner', value: r.owner }, { label: 'Source', value: this.sourceLabel(r.source) },
        { label: 'Last Updated', value: r.date ? this.fmtDateTime(r.date, r.time) : '-' }, { label: 'Favorite', value: r.favorite ? 'Yes' : 'No' },
        ...(r.description ? [{ label: 'Description', value: r.description }] : []),
      ],
      actions: [
        ...(r.source !== 'standard' ? [{ label: `Download ${r.type || 'file'}`, run: () => this.download(r) }] : []),
        { label: 'Show in Preview', run: () => this.select(r) },
        { label: 'View Report', run: () => this.viewReport(r) },
      ],
    };
  }

  private scheduleColumns(): DrillColumn[] {
    return [
      { key: 'name', label: 'Report' }, { key: 'cadence', label: 'Schedule' }, { key: 'recipients', label: 'Recipients', num: true },
      { key: 'next', label: 'Next Run' }, { key: 'last', label: 'Last Status' }, { key: 'data', label: 'Data', pill: DATA_COLORS }, { key: 'state', label: 'Status' },
    ];
  }

  private scheduleDrillRows(list: SchedRow[]): DrillRow[] {
    return list.map((s) => ({
      cells: {
        name: s.name, cadence: s.cadence, recipients: s.recipients, next: s.nextRun || '-', last: s.lastStatus || '-', data: s.stale ? 'Stale' : 'Fresh', state: s.active ? 'Active' : 'Paused',
      },
      open: () => this.scheduleDrill(s),
    }));
  }

  /** Loads up to the service's largest page of the library for a popup. */
  private libraryDrill(build: (rows: LibRow[], total: number) => Drill, module?: string): void {
    const q = { ...this.query, ...(module ? { module } : {}) };
    this.api.library(q, 'all', '', 1, REPORTS_MAX_PAGE).subscribe({
      next: (res) => (this.drill = build((res.items ?? []).map((r) => this.toRow(r)), res.total ?? 0)),
      error: (err) => this.showToast(apiError(err, 'Could not load the reports.')),
    });
  }

  private schedulesDrill(build: (rows: SchedRow[]) => Drill): void {
    this.api.schedules(this.query).subscribe({
      next: (res) => (this.drill = build((res.items ?? []).map((s) => this.toSchedule(s)))),
      error: (err) => this.showToast(apiError(err, 'Could not load the scheduled reports.')),
    });
  }

  openKpi(kind: KpiKind): void {
    const k = this.kpis;
    if (kind === 'total') {
      this.libraryDrill((rows, total) => ({
        title: 'Total Reports', subtitle: this.scope,
        stats: [{ label: 'Reports', value: k.total }, ...this.fileTypes.map((t) => ({ label: t, value: rows.filter((r) => r.type === t.toUpperCase()).length, color: TYPE_COLORS[t.toUpperCase()] }))],
        tableTitle: total > rows.length ? `Latest ${rows.length} of ${total}` : undefined,
        columns: this.reportColumns(), rows: this.reportRows(rows),
      }));
    } else if (kind === 'scheduled') {
      this.schedulesDrill((list) => ({
        title: 'Scheduled Reports', subtitle: this.scope,
        stats: [{ label: 'Scheduled', value: k.scheduled, color: '#16a34a' }, { label: 'Of all reports', value: `${k.scheduledPct}%` }, { label: 'Active schedules', value: list.filter((s) => s.active).length }],
        columns: this.scheduleColumns(), rows: this.scheduleDrillRows(list), empty: 'No scheduled reports.',
      }));
    } else if (kind === 'generated') {
      const vals = this.activity.vals;
      const sum = (key: SeriesKey) => vals.reduce((s, v) => s + v[key], 0);
      this.drill = {
        title: 'Reports Generated', subtitle: this.scope,
        stats: SERIES.map((s) => ({ label: s.label, value: sum(s.key).toLocaleString(), color: s.color })),
        tableTitle: 'Per period',
        columns: [{ key: 'label', label: 'Period' }, ...SERIES.map((s) => ({ key: s.key, label: s.label, num: true }))],
        rows: [...vals].reverse().map((v) => ({ cells: { label: v.label, generated: v.generated, viewed: v.viewed, exported: v.exported, scheduled: v.scheduled } })),
        empty: 'No reporting activity in the period.',
      };
    } else if (kind === 'freshness') {
      const f = this.overview?.cards.dataFreshness;
      this.schedulesDrill((list) => ({
        title: 'Data Freshness', subtitle: `Active schedules whose last run succeeded and whose next run is not late · ${this.scope}`,
        stats: [
          { label: 'Freshness', value: k.freshness === null ? '-' : `${k.freshness}%` }, { label: 'Fresh', value: f?.fresh ?? 0, color: '#16a34a' },
          { label: 'Stale', value: Math.max(0, (f?.schedules ?? 0) - (f?.fresh ?? 0)), color: '#dc2626' }, { label: 'Target', value: `${k.freshnessTarget}%` },
        ],
        columns: this.scheduleColumns(), rows: this.scheduleDrillRows([...list.filter((s) => s.active)].sort((a, b) => Number(b.stale) - Number(a.stale))),
        empty: 'No active schedules.',
      }));
    } else {
      this.openPending();
    }
  }

  private openPending(): void {
    const k = this.kpis;
    this.libraryDrill((rows) => {
      const pending = rows.filter((r) => r.status.toLowerCase() === NEEDS_REVIEW);
      return {
        title: 'Pending Approvals', subtitle: this.scope,
        stats: [{ label: 'Awaiting review', value: k.pending, color: '#d97706' }, { label: 'Of all reports', value: `${pct(k.pending, k.total)}%` }],
        columns: this.reportColumns({ key: 'status', label: 'Status' }), rows: this.reportRows(pending, (r) => ({ status: r.status })), empty: 'No reports awaiting approval.',
        actions: [{ label: 'Open Standard Reports', run: () => this.go('/reports-analytics/standard-reports') }],
      };
    });
  }

  openDay(i: number): void {
    const v = this.activity.vals[i];
    if (!v) return;
    this.drill = {
      title: `Reporting Activity · ${v.label}`, subtitle: this.scope,
      stats: SERIES.map((s) => ({ label: s.label, value: v[s.key], color: s.color })),
      fields: [{ label: 'From', value: this.fmtDateTime(local(v.from).date, local(v.from).time) }, { label: 'To', value: this.fmtDateTime(local(v.to).date, local(v.to).time) }],
    };
  }

  openModule(name: string): void {
    const on = this.module === name;
    const slice = this.overview?.byModule.find((m) => m.name === name);
    this.libraryDrill((rows) => ({
      title: `${name} Reports`, subtitle: `Reports by module · ${this.scope}`,
      stats: [
        { label: 'Reports', value: slice?.count ?? rows.length, color: this.moduleColor(name) }, { label: 'Of all reports', value: `${slice?.percent ?? 0}%` },
        { label: 'Views', value: rows.reduce((s, r) => s + r.views, 0).toLocaleString() },
      ],
      columns: this.reportColumns(), rows: this.reportRows([...rows].sort((a, b) => b.views - a.views)),
      actions: [{ label: on ? 'Clear module filter' : `Filter dashboard to ${name}`, run: () => this.pickModule(name) }],
    }), name);
  }

  openInsightDrill(key: InsightKey): void {
    if (key === 'failed-deliveries') this.openDelivery('', true);
    else if (key === 'pending-approval') this.openPending();
    else {
      const stale = key === 'stale-data';
      const i = this.insights.find((x) => x.key === key);
      this.schedulesDrill((list) => {
        const rows = list.filter((s) => s.active && (!stale || s.stale));
        return {
          title: (i?.label ?? '').replace(/^./, (c) => c.toUpperCase()), subtitle: this.scope,
          stats: [{ label: stale ? 'Stale' : 'Active', value: i?.count ?? rows.length, color: stale ? '#dc2626' : '#16a34a' }],
          columns: this.scheduleColumns(), rows: this.scheduleDrillRows(rows), empty: 'No schedules.',
        };
      });
    }
  }

  /** Export & Delivery: one channel, or all channels (failed: the failed email deliveries in the period). */
  openDelivery(channelKey = '', failed = false): void {
    const d = this.delivery;
    const c = d.rows.find((r) => r.key === channelKey);
    const rate = (v: number | null) => (v === null ? '-' : `${v}%`);
    this.drill = {
      title: failed ? 'Failed Deliveries' : c ? `${c.channel} Delivery` : 'Export & Delivery',
      subtitle: this.scope,
      stats: failed
        ? [{ label: `Failed in the ${this.periodLabel.toLowerCase()}`, value: d.all - d.ok, color: '#dc2626' }, { label: 'Sent', value: d.ok.toLocaleString(), color: '#16a34a' }, { label: 'Success rate', value: rate(d.rate) }]
        : c
          ? [{ label: c.caption === 'exported' ? 'Exported' : 'Successful', value: c.ok.toLocaleString(), color: '#16a34a' }, { label: 'Total', value: c.count.toLocaleString() }, { label: 'Success rate', value: rate(c.rate) }]
          : [{ label: 'Email sent', value: d.ok.toLocaleString(), color: '#16a34a' }, { label: 'Email failed', value: (d.all - d.ok).toLocaleString(), color: '#dc2626' }, { label: 'Success rate', value: rate(d.rate) }],
      tableTitle: 'By channel',
      columns: [{ key: 'channel', label: 'Channel' }, { key: 'count', label: 'Total', num: true }, { key: 'ok', label: 'Successful', num: true }, { key: 'rate', label: 'Success %' }],
      rows: d.rows.map((r) => ({ cells: { channel: r.channel, count: r.count, ok: r.caption === 'exported' ? '-' : r.ok, rate: rate(r.rate) } })),
    };
  }

  private scheduleDrill(s: SchedRow): Drill {
    return {
      title: s.name, subtitle: `${this.sourceLabel(s.source)} · ${s.cadence}`,
      stats: [
        { label: 'Status', value: s.active ? 'Active' : 'Paused', color: s.active ? '#16a34a' : '#6b7280' },
        { label: 'Next run', value: s.active && s.nextRun ? this.fmtDate(s.nextRun) : '-' }, { label: 'Recipients', value: s.recipients },
        { label: 'Data', value: s.stale ? 'Stale' : 'Fresh', color: DATA_COLORS[s.stale ? 'Stale' : 'Fresh'] },
      ],
      fields: [
        { label: 'Report', value: s.code }, { label: 'Last run', value: s.lastRun ? this.fmtDate(s.lastRun) : '-' }, { label: 'Last status', value: s.lastStatus || '-' },
      ],
      actions: [
        ...(s.canToggle ? [{ label: s.active ? 'Pause schedule' : 'Resume schedule', run: () => this.toggleSchedule(s) }] : []),
        { label: 'Show in Preview', run: () => this.select({ source: s.source, code: s.code }) },
      ],
    };
  }

  openSchedule(s: SchedRow): void {
    this.drill = this.scheduleDrill(s);
  }

  openRecent(e: RecentRow): void {
    const t = local(e.at);
    this.drill = {
      title: e.message, subtitle: `${e.owner} · ${this.ago(e.at)}`,
      fields: [{ label: 'User', value: e.owner }, { label: 'Action', value: e.action }, { label: 'When', value: this.fmtDateTime(t.date, t.time) }],
    };
  }

  openReport(r: LibRow): void {
    this.select(r);
    this.drill = this.reportDrill(r);
  }

  /** Most Viewed: shows the report in the preview. */
  openTop(t: ReportsMostViewedDto): void {
    this.select(t);
  }

  // ===== Actions =====

  go(path: string): void {
    this.router.navigate([path]);
  }

  private sourceLabel(source: string): string {
    return source === 'standard' ? 'Standard Reports' : source === 'custom' ? 'Custom Reports' : 'Reporting Engine';
  }

  /** Opens the screen of the service that holds the report. */
  viewReport(r: { source: string }): void {
    this.menuOpen = '';
    this.router.navigateByUrl(
      r.source === 'standard' ? '/reports-analytics/standard-reports' : r.source === 'custom' ? '/reports-analytics/custom-reports' : '/platform-services/reporting-engine/standard-custom',
    );
  }

  /** Downloads the report's file from its service (the preview's downloadUrl); standard reports have none. */
  download(r: { source: string; code: string; name: string }): void {
    this.menuOpen = '';
    const fetchFile = (p: ReportsPreviewDto) => {
      if (!p.downloadUrl) {
        this.showToast(`${r.name} has no download; open it in ${this.sourceLabel(r.source)}.`);
        return;
      }
      this.api.download(r.source, p.downloadUrl).subscribe({
        next: (res) => saveBlob(res, `${r.code}`),
        error: (err) => this.showToast(apiError(err, 'Could not download the report.')),
      });
    };
    const p = this.preview;
    if (p && this.keyOf(p.report) === this.keyOf(r)) fetchFile(p);
    else this.api.preview(r.code, r.source).subscribe({ next: fetchFile, error: (err) => this.showToast(apiError(err, 'Could not download the report.')) });
  }

  /** Export: GET …/reports/export (dashboard, library and schedules as Excel) for the filters. */
  exportAll(): void {
    this.api.export(this.query).subscribe({
      next: (res) => saveBlob(res, `reports-${isoDate(this.today)}.xlsx`),
      error: (err) => this.showToast(apiError(err, 'Could not export the reports.')),
    });
  }

  // ===== Formatting =====

  initials(name: string): string {
    return name.split(/\s+/).filter(Boolean).map((p) => p[0]).join('').slice(0, 2).toUpperCase() || '?';
  }

  avatarTone(name: string): string {
    let h = 0;
    for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    return 'av--' + (h % 3);
  }

  fmtDate(iso: string): string {
    return iso ? `${MONTHS[Number(iso.slice(5, 7)) - 1]} ${Number(iso.slice(8, 10))}, ${iso.slice(0, 4)}` : '-';
  }

  fmtDateTime(date: string, time: string): string {
    return date ? `${this.fmtDate(date)} ${time}`.trim() : '-';
  }

  ago(v: string): string {
    const h = Math.max(0, Math.round((Date.now() - new Date(v).getTime()) / 3_600_000));
    return h < 1 ? 'Just now' : h < 24 ? `${h} hour${h === 1 ? '' : 's'} ago` : `${Math.round(h / 24)} day${h < 36 ? '' : 's'} ago`;
  }

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.menuOpen = this.menuOpen === name ? '' : name;
    this.periodOpen = false;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuOpen = '';
    this.periodOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
