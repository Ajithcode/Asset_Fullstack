import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { ExportMenu, ExportRequest, pushToast } from 'shared-ui';
import {
  LucideAngularModule,
  Activity,
  ArrowRight,
  Bookmark,
  CalendarDays,
  ChevronDown,
  Database,
  Download,
  Info,
  Lightbulb,
  MapPin,
  ShieldCheck,
  Trash2,
  TrendingUp,
  TriangleAlert,
  X,
} from 'lucide-angular';
import { apiErrorMessage } from '../shared/tracking-api';
import { AnalyticsApi, AnalyticsInsightsDto, InsightsLowBattery } from './analytics-api';
import { Analytics, Conn, Filters, HEALTHS, Health, LOW_BATTERY, TODAY, fromServer, isoOf } from './analytics-data';

type RangePreset = '7' | '30' | 'month' | 'custom';

interface SavedView {
  name: string;
  site: string;
  preset: RangePreset;
  from: string;
  to: string;
  assetType: string;
  tech: string;
}

interface BatteryList {
  title: string;
  note: string;
  rows: InsightsLowBattery[];
}

/** The analytics API covers the last 30 local days at most (and always ends today). */
const MAX_DAYS = 30;
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const VIEWS_KEY = 'a360.iotAnalytics.views';
/** Status colours ship with a legend and a tooltip, never colour alone. */
const CONN_COLORS: Record<Conn, string> = { Online: '#0d9488', Warning: '#f59e0b', Offline: '#dc2626' };
const HEALTH_COLORS: Record<Health, string> = { Online: '#0d9488', Idle: '#f59e0b', Offline: '#dc2626' };
const ALERT_COLORS = ['#6d5df6', '#14b8a6', '#fb923c', '#a5a9d6'];
/** Sequential single-hue ramp for the heatmap, light → dark. */
const HEAT_STEPS = ['#eef8f6', '#c8ece6', '#97d8ce', '#5dbcb0', '#22998d', '#0b6b63'];

// SVG geometry (user units)
const LW = 460;
const LH = 210;
const LPAD = { l: 44, r: 10, t: 10, b: 26 };

@Component({
  selector: 'app-analytics-insights',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './analytics-insights.html',
  styleUrls: ['./analytics-insights.css', './analytics-insights-charts.css', '../shared/iot-purple-theme.css'],
})
export class AnalyticsInsights implements OnDestroy {
  readonly icons = { Activity, ArrowRight, Bookmark, CalendarDays, ChevronDown, Database, Download, Info, Lightbulb, MapPin, ShieldCheck, Trash2, TrendingUp, TriangleAlert, X };
  readonly healths = HEALTHS;
  readonly connColors = CONN_COLORS;
  readonly healthColors = HEALTH_COLORS;
  readonly alertColors = ALERT_COLORS;
  readonly heatSteps = HEAT_STEPS;
  readonly lw = LW;
  readonly lh = LH;
  readonly pad = LPAD;
  readonly weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  readonly bucketLabels = ['12 AM', '', '4 AM', '', '8 AM', '', '12 PM', '', '4 PM', '', '8 PM', ''];
  readonly hourIdx = Array.from({ length: 24 }, (_, i) => i);
  readonly Math = Math;

  // filters
  site = '';
  preset: RangePreset = '7';
  from = '';
  to = TODAY;
  assetType = '';
  tech = '';
  rangeOpen = false;

  menuOpen = '';
  viewName = '';
  savedViews: SavedView[] = this.readViews();
  list: BatteryList | null = null;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  hoverDay: number | null = null;
  hoverCell: { b: number; d: number } | null = null;
  hoverHealth: Health | null = null;
  hoverAlert: number | null = null;
  hoverHour: number | null = null;

  /** True while the API data loads. */
  loading = true;
  /** Message of the last failed load ('' once a load succeeds). */
  error = '';

  private readonly api = inject(AnalyticsApi);
  private readonly destroyRef = inject(DestroyRef);
  private src: AnalyticsInsightsDto | null = null;
  private loadSub?: Subscription;
  /** Filter choices seen so far (a filtered response only holds the selection, so the options are collected across loads). */
  private siteOptions = new Set<string>();
  private typeOptions = new Set<string>();
  private techOptions = new Set<string>(['BLE']);
  private cache: Analytics = fromServer(null);
  private cacheSrc: AnalyticsInsightsDto | null | undefined;

  constructor() {
    this.setPreset('7');
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
    this.loadSub?.unsubscribe();
  }

  // ===== Filters =====

  setPreset(p: RangePreset): void {
    this.preset = p;
    if (p === 'custom') {
      this.rangeOpen = true;
      return;
    }
    const end = new Date(TODAY + 'T00:00');
    const start = new Date(end);
    if (p === 'month') start.setDate(1);
    else start.setDate(start.getDate() - (Number(p) - 1));
    this.from = isoOf(start);
    this.to = TODAY;
    this.rangeOpen = false;
    this.load(true);
  }

  onCustomRange(): void {
    this.preset = 'custom';
    if (this.from > this.to) [this.from, this.to] = [this.to, this.from];
    if (this.to !== TODAY) {
      this.to = TODAY;
      this.showToast('Analytics always end today.');
    }
    this.load(true);
  }

  setSite(name: string): void {
    this.site = name;
    this.load(true);
  }

  // ===== Data =====

  /** Number of local days (ending today) the selected range covers, 1 - 30. */
  private get windowDays(): number {
    const from = new Date(this.from + 'T00:00').getTime();
    const today = new Date(TODAY + 'T00:00').getTime();
    return Math.min(MAX_DAYS, Math.max(1, Math.round((today - from) / 86400000) + 1));
  }

  /** One batch call for the range and the site / asset type / technology filters. */
  load(force = false): void {
    if (!this.from) return;
    const days = this.windowDays;
    if (!force && this.src) return;
    if (days < Math.round((new Date(TODAY + 'T00:00').getTime() - new Date(this.from + 'T00:00').getTime()) / 86400000) + 1) {
      this.showToast(`Analytics cover the last ${MAX_DAYS} days at most.`);
      const start = new Date(TODAY + 'T00:00');
      start.setDate(start.getDate() - (MAX_DAYS - 1));
      this.from = isoOf(start);
    }
    this.loading = true;
    this.loadSub?.unsubscribe();
    this.loadSub = this.api
      .insights(days, this.site, this.assetType, this.tech)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (src) => {
          this.src = src;
          for (const s of src.sites) this.siteOptions.add(s.name);
          for (const z of src.zones) if (z.siteName) this.siteOptions.add(z.siteName);
          for (const u of [...src.utilisation, ...src.movesPerAsset]) if (u.assetType) this.typeOptions.add(u.assetType);
          this.loading = false;
          this.error = '';
        },
        error: (err) => {
          this.loading = false;
          this.error = apiErrorMessage(err, 'Could not load analytics data.');
          this.showToast(this.error);
        },
      });
  }

  get sites(): string[] {
    return [...this.siteOptions].sort();
  }

  get assetTypes(): string[] {
    return [...this.typeOptions].sort();
  }

  get techs(): string[] {
    return [...this.techOptions].sort();
  }

  get presetLabel(): string {
    return { '7': 'Last 7 days', '30': 'Last 30 days', month: 'This month', custom: 'Custom range' }[this.preset];
  }

  fmtDate(iso: string): string {
    return iso ? `${MONTHS[Number(iso.slice(5, 7)) - 1]} ${Number(iso.slice(8, 10))}, ${iso.slice(0, 4)}` : '';
  }

  get rangeLabel(): string {
    return `${this.fmtDate(this.from)} – ${this.fmtDate(this.to)}`;
  }

  get filters(): Filters {
    return { site: this.site, from: this.from, to: this.to, assetType: this.assetType, tech: this.tech };
  }

  /** View model of the loaded response (rebuilt only when a new response arrives). */
  get a(): Analytics {
    if (this.cacheSrc !== this.src) {
      this.cacheSrc = this.src;
      this.cache = fromServer(this.src);
    }
    return this.cache;
  }

  get hasDevices(): boolean {
    return this.a.deviceCount > 0 || !this.src;
  }

  // ===== Formatting =====

  fmtCompact(n: number): string {
    if (n >= 1e6) return `${(n / 1e6).toFixed(1)}M`;
    if (n >= 1e3) return `${(n / 1e3).toFixed(1)}K`;
    return String(Math.round(n));
  }

  fmtDelta(n: number | null): string {
    return n === null ? '' : `${n >= 0 ? '+' : '−'}${Math.abs(n).toFixed(1)}%`;
  }

  shortDate(iso: string): string {
    return `${MONTHS[Number(iso.slice(5, 7)) - 1]} ${Number(iso.slice(8, 10))}`;
  }

  // ===== Connectivity trend =====

  private xOf(i: number, n: number, w: number): number {
    return LPAD.l + 6 + (n > 1 ? (i / (n - 1)) * (w - LPAD.l - LPAD.r - 12) : (w - LPAD.l - LPAD.r) / 2);
  }

  private niceMax(v: number): { max: number; step: number } {
    if (v <= 0) return { max: 4, step: 1 };
    const raw = v / 4;
    const mag = 10 ** Math.floor(Math.log10(raw));
    const step = [1, 2, 2.5, 5, 10].map((m) => m * mag).find((s) => s >= raw)!;
    return { max: step * 4, step };
  }

  /** x-axis labels: about 7 evenly spaced days. */
  private xLabels(days: string[], w: number): { x: number; label: string }[] {
    const n = days.length;
    const every = Math.max(1, Math.ceil(n / 7));
    return days.map((d, i) => ({ i, d })).filter(({ i }) => i % every === 0 || i === n - 1)
      .filter(({ i }, k, arr) => !(i === n - 1 && k > 0 && n - 1 - arr[k - 1].i < every * 0.6))
      .map(({ i, d }) => ({ x: this.xOf(i, n, w), label: this.shortDate(d) }));
  }

  get conn(): { lines: { key: Conn; d: string; color: string }[]; area: string; ticks: { y: number; label: string }[]; xLabels: { x: number; label: string }[]; xs: number[] } | null {
    const c = this.a.connectivity;
    const n = c.days.length;
    if (!n) return null;
    const { max, step } = this.niceMax(Math.max(1, ...c.online, ...c.warning, ...c.offline));
    const yOf = (v: number) => LH - LPAD.b - (v / max) * (LH - LPAD.t - LPAD.b);
    const xs = c.days.map((_, i) => this.xOf(i, n, LW));
    const path = (vals: number[]) => vals.map((v, i) => `${i ? 'L' : 'M'}${xs[i].toFixed(1)},${yOf(v).toFixed(1)}`).join('');
    const online = path(c.online);
    return {
      lines: [
        { key: 'Online', d: online, color: CONN_COLORS.Online },
        { key: 'Warning', d: path(c.warning), color: CONN_COLORS.Warning },
        { key: 'Offline', d: path(c.offline), color: CONN_COLORS.Offline },
      ],
      area: `${online}L${xs[n - 1]},${LH - LPAD.b}L${xs[0]},${LH - LPAD.b}Z`,
      ticks: Array.from({ length: 5 }, (_, i) => ({ y: yOf(step * i), label: (step * i).toLocaleString() })),
      xLabels: this.xLabels(c.days, LW),
      xs,
    };
  }

  connY(v: number): number {
    const c = this.a.connectivity;
    const { max } = this.niceMax(Math.max(1, ...c.online, ...c.warning, ...c.offline));
    return LH - LPAD.b - (v / max) * (LH - LPAD.t - LPAD.b);
  }

  // ===== Heatmap =====

  get heatMax(): number {
    return Math.max(1, ...this.a.heat.flat());
  }

  heatColor(v: number): string {
    if (!v) return HEAT_STEPS[0];
    return HEAT_STEPS[Math.min(HEAT_STEPS.length - 1, 1 + Math.floor((v / this.heatMax) * (HEAT_STEPS.length - 1) * 0.999))];
  }

  bucketRange(b: number): string {
    const h = (x: number) => (x === 0 || x === 24 ? '12 AM' : x === 12 ? '12 PM' : x < 12 ? `${x} AM` : `${x - 12} PM`);
    return `${h(b * 2)} – ${h(b * 2 + 2)}`;
  }

  // ===== Health donut, alerts =====

  get donut(): { total: number; rows: { key: Health; count: number; pct: number; color: string; dash: string; offset: number; lx: number; ly: number }[] } {
    const total = this.a.deviceCount;
    const r = 56;
    const C = 2 * Math.PI * r;
    let acc = 0;
    const rows = HEALTHS.map((key) => {
      const count = this.a.health[key];
      const len = total ? (count / total) * C : 0;
      const mid = (acc + len / 2) / C; // fraction around the ring, from 12 o'clock
      const ang = mid * 2 * Math.PI - Math.PI / 2;
      const row = { key, count, pct: total ? Math.round((count / total) * 100) : 0, color: HEALTH_COLORS[key], dash: `${Math.max(0, len - 2)} ${C}`, offset: -acc, lx: 80 + Math.cos(ang) * r, ly: 80 + Math.sin(ang) * r };
      acc += len;
      return row;
    });
    return { total, rows };
  }

  get hoverHealthCount(): number | null {
    return this.hoverHealth ? this.a.health[this.hoverHealth] : null;
  }

  get alertBars(): { category: string; count: number; width: number; color: string }[] {
    const max = this.alertAxis.max;
    return this.a.alerts.map((x, i) => ({ ...x, width: max ? (x.count / max) * 100 : 0, color: ALERT_COLORS[i] }));
  }

  get alertAxis(): { max: number; ticks: { pct: number; label: string }[] } {
    const { max, step } = this.niceMax(Math.max(1, ...this.a.alerts.map((x) => x.count)));
    return { max, ticks: Array.from({ length: 5 }, (_, i) => ({ pct: (i / 4) * 100, label: String(step * i) })) };
  }

  uptimeClass(v: number | null): string {
    return v === null ? '' : v >= 97 ? 'good' : v >= 95 ? 'fair' : 'poor';
  }

  coverageClass(v: number | null): string {
    return v === null ? '' : v >= 90 ? 'good' : v >= 85 ? 'fair' : 'poor';
  }

  // ===== Zone cards =====

  get hourMax(): number {
    return Math.max(1, ...(this.src?.busiestHours ?? [0]));
  }

  hourLabel(h: number): string {
    return `${String(h).padStart(2, '0')}:00–${String((h + 1) % 24).padStart(2, '0')}:00`;
  }

  /** Bar height (%) of a per-day count against the largest count of the row set. */
  barPct(v: number, rows: { perDay: number[] }[]): number {
    const max = Math.max(1, ...rows.flatMap((r) => r.perDay));
    return v ? Math.max(8, (v / max) * 100) : 0;
  }

  // ===== Insights =====

  openBatteryAlert(): void {
    const rows = this.a.lowBattery;
    this.list = { title: 'Low battery tags', note: `${rows.length} tags are below ${LOW_BATTERY}% battery. Replace them before they stop reporting.`, rows };
  }

  exportListRequest = (): ExportRequest<InsightsLowBattery> => {
    const l = this.list;
    return {
      title: l?.title ?? 'Low battery tags', fileBase: 'low-battery-tags',
      columns: [{ label: 'Tag', key: 'tagId' }, { label: 'Asset', value: (r) => r.assetName ?? r.assetId ?? '' }, { label: 'Battery %', key: 'battery' }],
      filters: [this.scopeText()],
      rows: () => l?.rows ?? [],
    };
  };

  // ===== Saved views =====

  private readViews(): SavedView[] {
    try {
      return JSON.parse(localStorage.getItem(VIEWS_KEY) ?? '[]') as SavedView[];
    } catch {
      return [];
    }
  }

  private writeViews(): void {
    try {
      localStorage.setItem(VIEWS_KEY, JSON.stringify(this.savedViews));
    } catch {}
  }

  saveView(): void {
    const name = this.viewName.trim();
    if (!name) return;
    const v: SavedView = { name, site: this.site, preset: this.preset, from: this.from, to: this.to, assetType: this.assetType, tech: this.tech };
    this.savedViews = [v, ...this.savedViews.filter((x) => x.name.toLowerCase() !== name.toLowerCase())].slice(0, 10);
    this.writeViews();
    this.viewName = '';
    this.menuOpen = '';
    this.showToast(`View "${name}" saved.`);
  }

  applyView(v: SavedView): void {
    this.site = v.site;
    this.assetType = v.assetType;
    this.tech = v.tech;
    if (v.preset === 'custom') {
      this.preset = 'custom';
      this.from = v.from;
      this.to = v.to;
      this.load(true);
    } else this.setPreset(v.preset);
    this.menuOpen = '';
    this.showToast(`View "${v.name}" applied.`);
  }

  deleteView(v: SavedView, event: Event): void {
    event.stopPropagation();
    this.savedViews = this.savedViews.filter((x) => x !== v);
    this.writeViews();
  }

  // ===== Export =====

  private scopeText(): string {
    return [this.site || 'All sites', this.assetType || 'All asset types', this.tech || 'All technologies', this.rangeLabel].join(' · ');
  }

  /** Exports the Sites summary table for the current filters. */
  exportRequest = (): ExportRequest => {
    const num = (v: number | null) => (v === null ? '' : +v.toFixed(1));
    return {
      title: 'IoT Analytics & Insights - Sites', fileBase: 'iot-analytics-sites',
      columns: [{ label: 'Site', key: 'name' }, { label: 'Uptime %', value: (s: any) => num(s.uptime) }, { label: 'Devices', key: 'devices' }, { label: 'Alerts', key: 'alerts' }],
      filters: [this.scopeText()],
      rows: () => this.a.sites,
    };
  };

  print(): void {
    this.menuOpen = '';
    window.print();
  }

  // ===== Menus & toast =====

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuOpen = '';
    this.rangeOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
    this.list = null;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
