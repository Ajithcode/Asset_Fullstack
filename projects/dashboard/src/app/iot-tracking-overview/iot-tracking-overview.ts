import { AfterViewInit, Component, DestroyRef, ElementRef, HostListener, NgZone, OnDestroy, ViewChild, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import L from 'leaflet';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  Bell,
  BellRing,
  CalendarDays,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ClipboardList,
  Cog,
  Database,
  Download,
  Ellipsis,
  ExternalLink,
  FileText,
  Heart,
  House,
  Maximize,
  MapPin,
  Minus,
  Plus,
  Power,
  Radio,
  TriangleAlert,
  Warehouse,
  Wifi,
  WifiOff,
  Zap,
} from 'lucide-angular';
import { DeviceStatus, EventDay, EventSeries, HEALTH_COLORS, HealthBand, MapAsset, SERIES, STATUSES, STATUS_COLORS, deviceStatus } from './iot-overview-data';
import { DrillDialog } from '../shared/drill-dialog/drill-dialog';
import { Drill, DrillColumn, DrillRow, pct } from '../shared/drill-dialog/drill';
import { Dashboard } from '../services/dashboard/dashboard';
import {
  IotAlertRow, IotFilters, IotOverview, IotQuery, IotQuickView, IotSensorRow, IotTimeline, IotTrackingApi, LiveState, NetworkStatusCounts, saveBlobResponse,
} from '../services/dashboard/iot-tracking-api';
import { DateScopeService, SiteScopeService } from 'shared-ui';

type QuickTab = 'overview' | 'location' | 'telemetry' | 'maintenance';
type AlertSort = 'time' | 'asset';
/** A widget source: null while loading, 'error' when the call failed. */
type Source<T> = T | null | 'error';

/** A row of "Recent Alerts & Exceptions" (IotAlertRow with the asset label the table shows). */
interface AlertRow extends IotAlertRow {
  tag: string;
}

/** The Asset Quick View card's fields, from GET …/iot-tracking-overview/quick-view. */
interface QuickAsset {
  id: string;
  registrationId: string;
  tag: string;
  name: string;
  status: string;
  criticality: string;
  image: string | null;
  type: string | null;
  site: string | null;
  manufacturer: string | null;
  commissioned: string | null;
  model: string | null;
  connectivity: string;
  lastSeen: string | null;
  serial: string | null;
  lastUpdate: string | null;
  building: string | null;
  floor: string | null;
  zone: string | null;
  room: string | null;
  custodian: string | null;
  health: string;
  condition: string | null;
  lastService: string | null;
  nextService: string | null;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
// Event timeline geometry (SVG user units); the width follows the card's width (1 unit = 1px)
const TW = 520;
const TW_MIN = 280;
const TH = 170;
const TP = { l: 30, r: 8, t: 10, b: 22 };
/** Rows of the alert / sensor lists opened in the popup. */
const LIST_SIZE = 100;
const SEVERITY_COLORS: Record<string, string> = { Critical: '#dc2626', Warning: '#d97706', Info: '#2563eb' };
const YES_NO: Record<string, string> = { Yes: '#16a34a', No: '#dc2626' };
const HEALTH_BANDS: HealthBand[] = ['Healthy', 'Warning', 'Critical', 'Unknown'];
const GATEWAY_COLORS: Record<string, string> = { Online: '#16a34a', Idle: '#2563eb', Offline: '#dc2626' };

/**
 * Dashboard › IoT & Tracking Overview. Every widget comes from GET {dashboardApiUrl}api/dashboards/iot-tracking-overview;
 * the dropdowns from …/filters, the timeline's own period from …/timeline, the lists behind View All from …/alerts and
 * …/sensors, the Quick View from …/quick-view and Export from …/export. The tag network counts come from
 * …/network-status (live over …/network-status/live), with …/network-status/gateways and …/tags behind them.
 */
@Component({
  selector: 'app-iot-tracking-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, DrillDialog],
  templateUrl: './iot-tracking-overview.html',
  styleUrls: ['./iot-tracking-overview.css', './iot-tracking-overview-panels.css'],
})
export class IotTrackingOverview implements AfterViewInit, OnDestroy {
  readonly icons = {
    ArrowDown, ArrowUp, ArrowUpDown, Bell, BellRing, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, ClipboardList, Cog, Database, Download, Ellipsis, ExternalLink, FileText,
    Heart, House, Maximize, MapPin, Minus, Plus, Power, Radio, TriangleAlert, Warehouse, Wifi, WifiOff, Zap,
  };
  readonly statuses = STATUSES;
  readonly statusColors = STATUS_COLORS;
  readonly healthColors = HEALTH_COLORS;
  readonly series = SERIES;
  tw = TW;
  readonly th = TH;
  readonly tp = TP;
  readonly Math = Math;

  /** Options of the period, Site, Asset Type and Status dropdowns (GET …/filters). */
  filterOptions: IotFilters | null = null;

  // Filters
  period = '30';
  /** Site id ('' = all sites). */
  site = '';
  type = '';
  /** Asset (registration) status. */
  status = '';
  periodOpen = false;

  // Cards
  showAllSites = false;
  hiddenSeries = new Set<EventSeries>();
  timelinePeriod = '30';
  hoverDay: number | null = null;
  hoverStatus: DeviceStatus | null = null;
  hoverHealth: HealthBand | null = null;
  alertSort: AlertSort = 'time';
  alertDesc = true;
  showAllAlerts = false;
  alertPage = 0;
  readonly alertPageSize = 10;
  menuOpen = '';
  selectedId = '';
  quickTab: QuickTab = 'overview';
  toast = '';
  /** Drill-down popup for the clicked widget element. */
  drill: Drill | null = null;

  /** Every widget of the page; null while loading, 'error' when the call failed. */
  data: Source<IotOverview> = null;
  /** Connected assets with a position (the map), from data.locations.assets. */
  devices: MapAsset[] = [];

  /** IoT Events Timeline: the overview's timeline, or GET …/timeline when its own period differs. */
  timelineData: Source<IotTimeline> = null;
  eventDays: EventDay[] | null = null;
  /** Series the timeline has data for. */
  eventSeries: EventSeries[] = [];

  /** "View All" page of GET …/alerts (server paging); null until opened or while loading. */
  allAlerts: AlertRow[] | null = null;
  allAlertsTotal = 0;
  allAlertsError = false;

  /** Asset Quick View: GET …/quick-view (the filtered list, one asset at a time). */
  quick: IotQuickView | null = null;
  quickLoading = false;
  quickError = '';

  /** Tags online / offline on the network: GET …/network-status, then pushed by …/network-status/live. */
  net: NetworkStatusCounts | null = null;
  netState: LiveState | 'off' = 'connecting';

  @ViewChild('mapEl') private mapEl?: ElementRef<HTMLDivElement>;
  @ViewChild('chartEl') private chartEl?: ElementRef<HTMLDivElement>;
  private resizeObserver?: ResizeObserver;
  private resizeTimer?: number;
  private map?: L.Map;
  private markerLayer?: L.LayerGroup;
  private selectedRing?: L.CircleMarker;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private readonly router = inject(Router);
  private readonly zone = inject(NgZone);
  private readonly api = inject(IotTrackingApi);
  /** PATCH {tracking}api/iot-alerts/{id}/status only. */
  private readonly dashboardApi = inject(Dashboard);
  private readonly destroyRef = inject(DestroyRef);
  private loadSub?: Subscription;
  private timelineSub?: Subscription;
  private alertsSub?: Subscription;
  private quickSub?: Subscription;

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header */
  private readonly dateScope = inject(DateScopeService);

  constructor() {
    this.loadFilters();
    this.load();
    this.watchNetwork();
    // refetch every widget when the header's site or date range changes
    let first = true;
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      if (first) {
        first = false;
        return;
      }
      untracked(() => {
        if (this.site && !this.siteOptions.some((s) => s.id === this.site)) this.site = '';
        this.apply();
      });
    });
  }

  // ===== Loading =====

  /** The filter bar as the API takes it. */
  private get query(): IotQuery {
    return { days: Number(this.period) || undefined, siteId: this.site || undefined, assetType: this.type || undefined, status: this.status || undefined };
  }

  /** Period choices (days) from GET …/filters. */
  get periodOptions(): string[] {
    return (this.filterOptions?.days?.length ? this.filterOptions.days : [7, 30, 90]).map(String);
  }

  /** Site dropdown: the API's sites, within the header's site. */
  get siteOptions(): { id: string; name: string }[] {
    return (this.filterOptions?.sites ?? []).filter((s) => this.siteScope.matches(s.name)).map((s) => ({ id: s.id, name: s.name }));
  }

  get typeOptions(): string[] {
    return (this.filterOptions?.assetTypes ?? []).map((t) => t.name);
  }

  get statusOptions(): string[] {
    return (this.filterOptions?.statuses ?? []).map((s) => s.name);
  }

  private loadFilters(): void {
    this.api
      .filters()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (f) => {
          this.filterOptions = f;
          const def = String(f?.defaultDays ?? '');
          if (def && def !== this.period && this.periodOptions.includes(def)) {
            this.period = def;
            this.timelinePeriod = def;
            this.load();
          }
        },
        error: () => this.showToast('Could not load the filter options'),
      });
  }

  /** GET …/iot-tracking-overview: every widget for the filters. */
  load(): void {
    this.loadSub?.unsubscribe();
    this.data = null;
    this.timelineData = null;
    this.eventDays = null;
    this.loadSub = this.api
      .overview(this.query)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (v) => {
          this.data = v;
          this.devices = (v.locations?.assets ?? []).map((a) => ({
            id: a.assetRegistrationId || a.id, tag: a.assetTag || a.assetRegistrationId || a.id, name: a.assetName || '-', type: a.assetType || '-', site: a.site || '-',
            status: deviceStatus(a.state), lat: a.latitude ?? null, lng: a.longitude ?? null, lastSeen: a.lastSeenAt, hasAlert: !!a.hasAlert,
          }));
          this.timelinePeriod = this.period;
          this.applyTimeline(v.timeline);
          this.drawMarkers();
          this.fitToFilter();
          if (this.showAllAlerts) this.loadAlertPage();
        },
        error: () => {
          this.data = 'error';
          this.devices = [];
          this.timelineData = 'error';
          this.eventDays = null;
          this.drawMarkers();
          this.showToast('Could not load the IoT & Tracking overview');
        },
      });
    this.loadQuick(1, this.quick?.asset?.assetRegistrationId ?? undefined);
  }

  /** GET …/timeline for the timeline's own period (the overview already carries the page period's). */
  loadTimeline(): void {
    const d = this.ok(this.data);
    if (d && this.timelinePeriod === this.period) {
      this.applyTimeline(d.timeline);
      return;
    }
    this.timelineSub?.unsubscribe();
    this.timelineData = null;
    this.timelineSub = this.api
      .timeline({ ...this.query, days: Number(this.timelinePeriod) || undefined })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (t) => this.applyTimeline(t),
        error: () => {
          this.timelineData = 'error';
          this.eventDays = null;
          this.eventSeries = [];
          this.showToast('Could not load the events timeline');
        },
      });
  }

  private applyTimeline(t: IotTimeline | null | undefined): void {
    this.timelineData = t ?? 'error';
    // only the days in the header's date range
    this.eventDays = (t?.points ?? [])
      .map((p) => ({ date: String(p.day).slice(0, 10), telemetry: p.telemetryData, location: p.locationUpdates, geofence: p.geofenceEvents, alerts: p.alerts }))
      .filter((d) => this.dateScope.matches(d.date));
    const tot = t?.totals;
    this.eventSeries = ['location', ...(tot?.telemetryData ? ['telemetry' as const] : []), ...(tot?.geofenceEvents ? ['geofence' as const] : []), ...(tot?.alerts ? ['alerts' as const] : [])];
    this.hoverDay = null;
  }

  /** Tag network counts: one read, then the live WebSocket keeps them current. */
  private watchNetwork(): void {
    this.api
      .networkCounts()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (c) => (this.net = this.net ?? c), error: () => (this.netState = this.net ? this.netState : 'off') });
    this.api
      .networkCountsLive()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (m) => {
          this.netState = m.state;
          if (m.data) this.net = m.data;
        },
      });
  }

  /** The value of a loaded source, or null while loading / on error. */
  ok<T>(s: Source<T>): T | null {
    return s === 'error' ? null : s;
  }

  /** Empty-state text of a widget: loading, failed, or loaded with nothing to show. */
  emptyText(s: Source<unknown>): string {
    return s === null ? 'Loading…' : s === 'error' ? 'Could not load' : 'No data available';
  }

  get timelineLoading(): boolean {
    return this.timelineData === null;
  }

  ngAfterViewInit(): void {
    this.initMap();
    this.observeSizes();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
    clearTimeout(this.resizeTimer);
    this.resizeObserver?.disconnect();
    this.map?.remove();
  }

  /** The grid columns change width on window resize, breakpoints and sidebar collapse: keep the map tiles and the timeline in step. */
  private observeSizes(): void {
    // debounced: a resize burst (window drag, sidebar collapse) redraws the map tiles and the timeline once, not on every frame
    this.resizeObserver = new ResizeObserver(() => {
      clearTimeout(this.resizeTimer);
      this.resizeTimer = window.setTimeout(() => {
        this.map?.invalidateSize();
        const width = this.chartEl?.nativeElement.clientWidth;
        if (!width) return;
        const tw = Math.max(TW_MIN, Math.round(width));
        // runs outside Angular's zone
        if (tw !== this.tw) this.zone.run(() => (this.tw = tw));
      }, 120);
    });
    if (this.mapEl) this.resizeObserver.observe(this.mapEl.nativeElement);
    if (this.chartEl) this.resizeObserver.observe(this.chartEl.nativeElement);
  }

  apply(): void {
    this.alertPage = 0;
    this.load();
  }

  setPeriod(p: string): void {
    this.period = p;
    this.periodOpen = false;
    this.apply();
  }

  get periodLabel(): string {
    return `Last ${this.period} Days`;
  }

  get filtered(): boolean {
    return !!(this.site || this.type || this.status);
  }

  private get siteName(): string {
    return this.filterOptions?.sites.find((s) => s.id === this.site)?.name ?? this.site;
  }

  // ===== KPIs =====

  get kpis() {
    const c = this.ok(this.data)?.cards;
    const r1 = (v: number | null | undefined) => (v === null || v === undefined ? null : Math.round(v * 10) / 10);
    const unit = (u: string | null | undefined) => (u === 'pts' ? ' pts' : '%');
    return {
      connected: c?.connectedAssets.value ?? 0,
      connectedChange: r1(c?.connectedAssets.change),
      connectedUnit: unit(c?.connectedAssets.changeUnit),
      online: c?.onlineNow.value ?? 0,
      onlinePct: r1(c?.onlineNow.percentOfConnected) ?? 0,
      alerts: c?.alerts.value ?? 0,
      critical: c?.alerts.critical ?? 0,
      unresolved: c?.alerts.unresolved ?? 0,
      coverage: r1(c?.coverage.value) ?? 0,
      coverageChange: r1(c?.coverage.change),
      coverageUnit: unit(c?.coverage.changeUnit),
      freshness: r1(c?.dataFreshness.value) ?? 0,
      freshnessChange: r1(c?.dataFreshness.change),
      freshnessUnit: unit(c?.dataFreshness.changeUnit),
      slaHours: c?.freshnessSlaHours ?? 0,
    };
  }

  /** Note under the connected-asset lists: assets without coordinates are not on the map, so not listed. */
  private get unplacedNote(): string {
    const n = this.ok(this.data)?.locations.withoutPosition ?? 0;
    return n ? ` · ${n} connected asset(s) without coordinates are not listed` : '';
  }

  private connectedColumns(...extra: DrillColumn[]): DrillColumn[] {
    return [
      { key: 'tag', label: 'Asset Tag' }, { key: 'name', label: 'Asset Name' }, { key: 'type', label: 'Type' }, { key: 'site', label: 'Site' },
      { key: 'network', label: 'Network', pill: STATUS_COLORS }, { key: 'lastSeen', label: 'Last Seen' }, ...extra,
    ];
  }

  private connectedRows(list: MapAsset[], extra: (d: MapAsset) => Record<string, string | number> = () => ({})): DrillRow[] {
    return list.map((d) => ({
      cells: { tag: d.tag, name: d.name, type: d.type, site: d.site, network: d.status, lastSeen: d.lastSeen ? this.fmtDateTime(d.lastSeen) : '-', ...extra(d) },
      open: () => this.deviceDrill(d),
    }));
  }

  // ===== Sites =====

  get siteStats() {
    const rows = (this.ok(this.data)?.sites ?? []).map((t) => ({
      site: { id: t.id ?? 'unassigned', name: t.name, color: '#2563eb' },
      total: t.assets, online: t.online, idle: t.idle, offline: t.offline + t.unknown,
      onlinePct: Math.round((t.onlinePercent ?? 0) * 10) / 10,
    }));
    return this.showAllSites ? rows : rows.slice(0, 3);
  }

  get sitesLoading(): boolean {
    return this.data === null;
  }

  filterSite(id: string): void {
    this.site = this.site === id ? '' : id;
    this.apply();
  }

  // ===== Tracking health =====

  get connectivity() {
    const th = this.ok(this.data)?.trackingHealth;
    const bands = th?.connectivity ?? [];
    const total = th?.devices ?? 0;
    const C = 2 * Math.PI * 48;
    let acc = 0;
    const rows = STATUSES.map((s) => {
      const band = bands.find((b) => b.name.toLowerCase() === s.toLowerCase());
      const count = band?.count ?? 0;
      const percent = Math.round((band?.percent ?? 0) * 10) / 10;
      const len = total ? (count / total) * C : 0;
      const row = { status: s, count, percent, color: STATUS_COLORS[s], dash: `${Math.max(0, len - (count ? 2 : 0))} ${C}`, offset: -acc };
      acc += len;
      return row;
    });
    return { total, centrePercent: rows[0].percent, rows };
  }

  /** Firmware of the devices whose model has a latest version recorded; null while loading, on error or with no such device. */
  get firmware() {
    const f = this.ok(this.data)?.trackingHealth.firmware;
    if (!f?.checked) return null;
    return { total: f.checked, latest: f.upToDate, pct: Math.round(f.percent ?? 0), devices: f.totalDevices };
  }

  /** Sensors with an abnormal reading; null while loading or on error. */
  get attention(): number | null {
    return this.ok(this.data)?.sensorsRequiringAttention ?? null;
  }

  // ===== Asset health & utilization =====

  get health() {
    const ah = this.ok(this.data)?.assetHealth;
    const total = ah?.assets ?? 0;
    const C = 2 * Math.PI * 48;
    let acc = 0;
    const rows = HEALTH_BANDS.map((b) => {
      const count = ah?.health.find((x) => x.name.toLowerCase() === b.toLowerCase())?.count ?? 0;
      const len = total ? (count / total) * C : 0;
      const row = { band: b, count, pct: total ? Math.round((count / total) * 100) : 0, color: HEALTH_COLORS[b], dash: `${Math.max(0, len - (count ? 2 : 0))} ${C}`, offset: -acc };
      acc += len;
      return row;
    });
    return { total, rows, healthyPct: rows[0].pct };
  }

  /** The donut needs at least one asset with a known (assessed) score; all-Unknown would draw a meaningless ring. */
  get hasHealthData(): boolean {
    const h = this.health;
    return h.total > 0 && h.rows.some((r) => r.band !== 'Unknown' && r.count > 0);
  }

  /** Running share (blue) and idle share (amber) per asset type. */
  get utilizationRows() {
    return (this.ok(this.data)?.utilization ?? []).map((i) => ({
      type: i.assetType, running: Math.round(i.runningPercent), idle: Math.round(i.idlePercent), count: i.assets, runningHours: i.runningHours, idleHours: i.idleHours,
    }));
  }

  // ===== Events timeline =====

  /** Legend entries: only the series the API returned. */
  get timelineSeries() {
    // memoised: the template reads this on every change-detection pass, so a fresh array each time would rebuild the legend
    if (this.tlSeriesFor !== this.eventSeries) {
      this.tlSeriesFor = this.eventSeries;
      this.tlSeries = SERIES.filter((s) => this.eventSeries.includes(s.key));
    }
    return this.tlSeries;
  }
  private tlSeriesFor: EventSeries[] | null = null;
  private tlSeries: (typeof SERIES)[number][] = [];
  private tlMemo: { days: EventDay[] | null; tw: number; hidden: string; series: unknown; value: unknown } | null = null;
  /** Stable identity for *ngFor: rows are updated in place instead of being destroyed and recreated. */
  readonly byIdx = (i: number) => i;

  /** Chart geometry; null while there is nothing to draw (no response, no dated rows, or no events in the window). */
  get timeline() {
    // memoised on its inputs (days, width, hidden series, series list): the template reads it several times per change-detection pass
    const hidden = [...this.hiddenSeries].join(',');
    const m = this.tlMemo;
    if (m && m.days === this.eventDays && m.tw === this.tw && m.hidden === hidden && m.series === this.timelineSeries) return m.value as ReturnType<IotTrackingOverview['buildTimeline']>;
    const value = this.buildTimeline();
    this.tlMemo = { days: this.eventDays, tw: this.tw, hidden, series: this.timelineSeries, value };
    return value;
  }

  buildTimeline() {
    const vals = this.eventDays ?? [];
    const shown = this.timelineSeries;
    if (!vals.length || !shown.length || vals.every((v) => shown.every((s) => !v[s.key]))) return null;
    const visible = shown.filter((s) => !this.hiddenSeries.has(s.key));
    const max = Math.max(10, ...vals.flatMap((v) => visible.map((s) => v[s.key])));
    // A "nice" step giving about 5 axis labels at any scale (10, 20, 50, 100, 200, 500 …), so labels never pile up
    const raw = max / 5;
    const mag = 10 ** Math.floor(Math.log10(raw));
    const step = Math.max(1, [1, 2, 5, 10].map((m) => m * mag).find((s) => s >= raw) ?? 10 * mag);
    const top = Math.ceil(max / step) * step;
    const plotW = this.tw - TP.l - TP.r;
    const plotH = TH - TP.t - TP.b;
    const x = (i: number) => TP.l + (vals.length > 1 ? (i / (vals.length - 1)) * plotW : plotW / 2);
    const y = (v: number) => TH - TP.b - (v / top) * plotH;
    const lines = visible.map((s) => ({ ...s, d: vals.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)},${y(v[s.key]).toFixed(1)}`).join(''), pts: vals.map((v, i) => ({ x: x(i), y: y(v[s.key]) })) }));
    // thousands written compactly (1.5k) so every label fits the left margin
    const fmt = (n: number) => (n >= 1000 ? `${Math.round((n / 1000) * 10) / 10}k` : String(n));
    const ticks = Array.from({ length: Math.round(top / step) + 1 }, (_, i) => ({ y: y(i * step), label: fmt(i * step) }));
    const every = Math.max(1, Math.round(vals.length / 7));
    const labels = vals.map((v, i) => ({ x: x(i), label: this.shortDate(v.date), show: i % every === 0 })).filter((l) => l.show);
    const slot = plotW / Math.max(1, vals.length - 1);
    return { vals, lines, ticks, labels, x, slot };
  }

  toggleSeries(key: EventSeries): void {
    this.hiddenSeries.has(key) ? this.hiddenSeries.delete(key) : this.hiddenSeries.add(key);
    // keep at least one line
    if (this.timelineSeries.every((s) => this.hiddenSeries.has(s.key))) this.hiddenSeries.delete(key);
  }

  // ===== Alerts =====

  private alertRow(a: IotAlertRow): AlertRow {
    return { ...a, tag: a.assetTag || a.assetRegistrationId || a.deviceId || '-' };
  }

  /** The newest alerts of the period (the overview's recentAlerts). */
  get recentAlerts(): AlertRow[] {
    return (this.ok(this.data)?.recentAlerts ?? []).map((a) => this.alertRow(a));
  }

  /** Recent alerts, or the current View All page; sorted in the table's order. */
  get alertRows(): AlertRow[] {
    const dir = this.alertDesc ? -1 : 1;
    const list = this.showAllAlerts ? this.allAlerts ?? [] : this.recentAlerts;
    return [...list].sort((a, b) => dir * (this.alertSort === 'time' ? a.raisedAt.localeCompare(b.raisedAt) : a.tag.localeCompare(b.tag)));
  }

  get alertPageRows(): AlertRow[] {
    return this.showAllAlerts ? this.alertRows : this.alertRows.slice(0, 5);
  }

  get alertPages(): number {
    return Math.max(1, Math.ceil(this.allAlertsTotal / this.alertPageSize));
  }

  get alertEmpty(): string {
    if (this.showAllAlerts) return this.allAlertsError ? 'Could not load alerts.' : this.allAlerts === null ? 'Loading…' : 'No alerts in this period.';
    return this.data === null ? 'Loading…' : this.data === 'error' ? 'Could not load alerts.' : 'No alerts in this period.';
  }

  /** View All / Show Recent. */
  toggleAllAlerts(): void {
    this.showAllAlerts = !this.showAllAlerts;
    this.alertPage = 0;
    if (this.showAllAlerts) this.loadAlertPage();
  }

  goAlertPage(page: number): void {
    this.alertPage = Math.max(0, Math.min(page, this.alertPages - 1));
    this.loadAlertPage();
  }

  /** GET …/alerts?view=all&page=&pageSize= for the View All table. */
  private loadAlertPage(): void {
    this.alertsSub?.unsubscribe();
    this.allAlerts = null;
    this.allAlertsError = false;
    this.alertsSub = this.api
      .alerts(this.query, 'all', this.alertPage + 1, this.alertPageSize)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (p) => {
          this.allAlerts = (p.items ?? []).map((a) => this.alertRow(a));
          this.allAlertsTotal = p.total ?? 0;
        },
        error: () => {
          this.allAlerts = [];
          this.allAlertsError = true;
        },
      });
  }

  sortAlerts(by: AlertSort): void {
    if (this.alertSort === by) this.alertDesc = !this.alertDesc;
    else {
      this.alertSort = by;
      this.alertDesc = by === 'time';
    }
  }

  /** PATCH api/iot-alerts/{alertId}/status (Tracking service), then reloads the page. */
  setAlertStatus(a: AlertRow, status: string): void {
    this.menuOpen = '';
    this.dashboardApi
      .setAlertStatus(a.alertId || a.id, status)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.showToast(`${a.eventType ?? 'Alert'} on ${a.tag} marked ${status.toLowerCase()}.`);
          this.load();
        },
        error: () => this.showToast('Could not update the alert status.'),
      });
  }

  // ===== Quick view =====

  /** GET …/quick-view: the asset at `index` (from 1) of the filtered list, or the one with `assetId`. */
  loadQuick(index: number, assetId?: string): void {
    this.quickSub?.unsubscribe();
    this.quickLoading = true;
    this.quickError = '';
    this.quickSub = this.api
      .quickView(this.query, index, assetId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (v) => {
          this.quick = v;
          this.quickLoading = false;
        },
        error: () => {
          this.quickLoading = false;
          // an asset outside the filtered list: fall back to the first one
          if (assetId) this.loadQuick(1);
          else this.quickError = 'Could not load the asset.';
        },
      });
  }

  /** Previous / next asset of the filtered list. */
  stepQuick(delta: number): void {
    const q = this.quick;
    if (!q?.total) return;
    this.quickTab = 'overview';
    this.loadQuick(((q.index - 1 + delta + q.total) % q.total) + 1);
  }

  get qa(): QuickAsset | null {
    const a = this.quick?.asset;
    if (!a) return null;
    const o: Partial<typeof a.overview> = a.overview ?? {};
    const l: Partial<typeof a.location> = a.location ?? {};
    const m: Partial<typeof a.maintenance> = a.maintenance ?? {};
    return {
      id: a.id, registrationId: a.assetRegistrationId ?? a.id, tag: a.assetTag || a.assetRegistrationId || a.id, name: a.assetName ?? '-', status: a.status, criticality: a.criticality ?? '',
      image: a.imageUrl ?? null, type: o.assetType ?? null, site: o.site ?? l.site ?? null, manufacturer: o.manufacturer ?? null, commissioned: o.commissioned ?? null,
      model: o.model ?? null, connectivity: o.connectivity ?? 'Not connected', lastSeen: o.lastSeenAt ?? null, serial: o.serialNumber ?? null, lastUpdate: o.lastUpdate ?? null,
      building: l.building ?? null, floor: l.floor ?? null, zone: l.zone ?? null, room: l.room ?? null, custodian: l.custodian ?? null,
      health: m.health ?? '-', condition: m.condition ?? null, lastService: m.lastMaintenance ?? null, nextService: m.nextMaintenance ?? null,
    };
  }

  /** Whether the Quick View's asset is connected (has a device or tag). */
  get qaConnected(): boolean {
    const c = this.qa?.connectivity ?? '';
    return !!c && c.toLowerCase() !== 'not connected';
  }

  /** Shows a registered asset in the Quick View. */
  showQuick(assetRegistrationId: string): void {
    this.quickTab = 'overview';
    this.loadQuick(1, assetRegistrationId);
  }

  get selected(): MapAsset | null {
    return this.devices.find((d) => d.id === this.selectedId) ?? null;
  }

  /** Highlights the asset on the map and shows it in the Quick View. */
  select(id: string | null, pan = false): void {
    if (!id) return;
    this.menuOpen = '';
    this.selectedId = id;
    this.markSelected(pan);
    this.showQuick(id);
  }

  /** Pill colour of a registration status. */
  pillOf(status: string): string {
    const k = (status ?? '').toLowerCase();
    return k === 'active' ? 'online' : /maintenance|repair|idle|transit/.test(k) ? 'idle' : /disposed|retired|inactive/.test(k) ? 'offline' : 'unknown';
  }

  /** Opens the asset's detail page in the Assets app. */
  openDetails(a: QuickAsset): void {
    this.router.navigate(['/assets/overview'], { queryParams: { id: a.registrationId, tag: a.tag } });
  }

  /** Alerts on the asset among those loaded (recent ones and the open View All page). */
  alertsOf(id: string): AlertRow[] {
    const seen = new Set<string>();
    return [...this.recentAlerts, ...(this.allAlerts ?? [])].filter((a) => {
      if ((a.assetRegistrationId ?? '').toLowerCase() !== id.toLowerCase() || seen.has(a.id)) return false;
      seen.add(a.id);
      return true;
    });
  }

  locate(d: MapAsset): void {
    this.select(d.id, true);
    this.mapEl?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }

  // ===== Map =====

  private initMap(): void {
    const el = this.mapEl?.nativeElement;
    if (!el) return;
    this.map = L.map(el, { zoomControl: false, attributionControl: true, preferCanvas: true, scrollWheelZoom: false });
    L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', {
      maxZoom: 19,
      attribution: 'Imagery &copy; Esri',
    }).addTo(this.map);
    this.markerLayer = L.layerGroup().addTo(this.map);
    this.drawMarkers();
    this.fitToFilter();
    // the card can resize after first paint (fonts, sidebar)
    setTimeout(() => this.map?.invalidateSize());
  }

  /** Assets with a position. */
  get pinned(): MapAsset[] {
    return this.devices.filter((d) => d.lat !== null && d.lng !== null && !(d.lat === 0 && d.lng === 0));
  }

  private drawMarkers(): void {
    if (!this.map || !this.markerLayer) return;
    this.markerLayer.clearLayers();
    const esc = (v: string) => v.replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
    for (const d of this.pinned) {
      const alert = d.hasAlert;
      L.circleMarker([d.lat!, d.lng!], {
        radius: alert ? 7 : 5, weight: alert ? 2 : 1.5, color: '#fff', fillColor: alert ? '#f59e0b' : STATUS_COLORS[d.status], fillOpacity: 1,
      })
        .bindTooltip(`<strong>${esc(d.tag)}</strong><br>${esc(d.name)}<br>${d.status}${alert ? ' · Alert' : ''}`, { direction: 'top' })
        .on('click', () => this.zone.run(() => this.openDevice(d.id)))
        .addTo(this.markerLayer);
    }
    this.markSelected(false);
  }

  private markSelected(pan: boolean): void {
    const d = this.selected;
    this.selectedRing?.remove();
    if (!this.map || !d || d.lat === null || d.lng === null) return;
    this.selectedRing = L.circleMarker([d.lat, d.lng], { radius: 12, weight: 3, color: '#4f2bd8', fill: false, interactive: false }).addTo(this.map);
    if (pan) this.map.setView([d.lat, d.lng], Math.max(this.map.getZoom(), 18));
  }

  /** Fits the map to the pinned assets; a world view when none has a position. */
  private fitToFilter(): void {
    if (!this.map) return;
    const pts = this.pinned.map((d) => [d.lat!, d.lng!] as [number, number]);
    if (!pts.length) {
      this.map.setView([20, 0], 2);
      return;
    }
    this.map.fitBounds(L.latLngBounds(pts), { padding: [24, 24], maxZoom: 18 });
  }

  zoom(delta: number): void {
    delta > 0 ? this.map?.zoomIn() : this.map?.zoomOut();
  }

  resetView(): void {
    this.site = '';
    this.apply();
  }

  /** Map legend: every connected asset by state (also those without a position), plus those with an unresolved alert. */
  get legend() {
    const loc = this.ok(this.data)?.locations;
    const count = (s: DeviceStatus) => loc?.states.find((x) => x.name.toLowerCase() === s.toLowerCase())?.count ?? 0;
    return [
      ...(['Online', 'Idle', 'Offline'] as DeviceStatus[]).map((s) => ({ label: s, count: count(s), color: STATUS_COLORS[s], alert: false })),
      { label: 'Alert', count: loc?.withAlert ?? 0, color: '#f59e0b', alert: true },
    ];
  }

  /** Map note when there is nothing to pin. */
  get mapNote(): string {
    if (this.data === null) return 'Loading assets…';
    if (this.data === 'error') return 'Could not load asset locations.';
    const without = this.data.locations?.withoutPosition ?? 0;
    if (!this.devices.length) return without ? `${without} connected asset(s) have no map coordinates.` : 'No data available';
    return this.pinned.length ? '' : `${this.devices.length} asset(s) have no map coordinates.`;
  }

  // ===== Drill-down popup =====

  private get scope(): string {
    return `${this.periodLabel} · ${[this.siteName, this.type, this.status].filter(Boolean).join(' · ') || 'All sites, types and statuses'}`;
  }

  private alertColumns(withAsset: boolean): DrillColumn[] {
    return [
      { key: 'time', label: 'Time' },
      ...(withAsset ? [{ key: 'id', label: 'Asset' }, { key: 'name', label: 'Asset Name' }, { key: 'site', label: 'Site' }] : []),
      { key: 'event', label: 'Event Type' }, { key: 'severity', label: 'Severity', pill: SEVERITY_COLORS }, { key: 'status', label: 'Status' },
    ];
  }

  private alertRowsOf(list: AlertRow[]): DrillRow[] {
    return [...list].sort((a, b) => b.raisedAt.localeCompare(a.raisedAt)).map((a) => ({
      cells: { time: this.fmtDateTime(a.raisedAt), id: a.tag, name: a.assetName ?? '-', site: a.site ?? '-', event: a.eventType ?? '-', severity: a.severity ?? '-', status: a.status ?? '-' },
      open: () => this.alertDrill(a),
    }));
  }

  /** Opens GET …/alerts?view= (first LIST_SIZE rows) in the popup. */
  private openAlertList(title: string, view: 'all' | 'critical' | 'unresolved'): void {
    const k = this.kpis;
    this.api
      .alerts(this.query, view, 1, LIST_SIZE)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (p) => {
          const rows = (p.items ?? []).map((a) => this.alertRow(a));
          this.drill = {
            title, subtitle: `${this.scope}${p.total > rows.length ? ` · newest ${rows.length} of ${p.total}` : ''}`,
            stats: [
              { label: 'Alerts', value: p.total ?? rows.length },
              ...(view === 'all' ? [{ label: 'Critical', value: k.critical, color: SEVERITY_COLORS['Critical'] }, { label: 'Unresolved', value: k.unresolved }] : []),
            ],
            columns: this.alertColumns(true), rows: this.alertRowsOf(rows), empty: 'No alerts in this period.',
          };
        },
        error: () => this.showToast('Could not load the alerts.'),
      });
  }

  private deviceDrill(d: MapAsset): Drill {
    const alerts = this.alertsOf(d.id);
    this.showQuick(d.id);
    return {
      title: `${d.tag} · ${d.name}`,
      subtitle: `${d.type} · ${d.site}`,
      stats: [
        { label: 'Network', value: d.status, color: STATUS_COLORS[d.status] },
        { label: 'Unresolved alert', value: d.hasAlert ? 'Yes' : 'No', color: d.hasAlert ? '#f59e0b' : undefined },
      ],
      fields: [
        { label: 'Last Seen', value: d.lastSeen ? this.fmtDateTime(d.lastSeen) : '-' },
        { label: 'Position', value: d.lat !== null && d.lng !== null ? `${d.lat.toFixed(5)}, ${d.lng.toFixed(5)}` : '-' },
      ],
      tableTitle: 'Recent alerts',
      columns: this.alertColumns(false),
      rows: this.alertRowsOf(alerts),
      empty: 'No recent alerts on this asset.',
      actions: d.lat !== null ? [{ label: 'Show on map', run: () => this.locate(d) }] : [],
    };
  }

  private alertDrill(a: AlertRow): Drill {
    const sev = Object.keys(SEVERITY_COLORS).find((s) => s.toLowerCase() === (a.severity ?? '').toLowerCase());
    return {
      title: a.eventType ?? 'Alert',
      subtitle: [a.tag, a.assetName, a.site].filter(Boolean).join(' · '),
      stats: [
        { label: 'Severity', value: a.severity ?? '-', color: sev ? SEVERITY_COLORS[sev] : undefined },
        { label: 'Status', value: a.status ?? '-' },
        { label: 'Raised', value: this.ago(a.raisedAt) },
      ],
      fields: [
        { label: 'Time', value: this.fmtDateTime(a.raisedAt) }, { label: 'Alert', value: a.alertId ?? '-' }, { label: 'Device', value: a.deviceId ?? '-' },
        { label: 'Message', value: a.message ?? '-' },
      ],
      tableTitle: `Other recent alerts on ${a.tag}`,
      columns: this.alertColumns(false),
      rows: this.alertRowsOf(a.assetRegistrationId ? this.alertsOf(a.assetRegistrationId).filter((x) => x.id !== a.id) : []),
      empty: 'No other recent alerts on this asset.',
      actions: [
        ...(a.status !== 'Resolved' ? [{ label: 'Mark resolved', run: () => this.setAlertStatus(a, 'Resolved') }] : []),
        ...(a.assetRegistrationId ? [{ label: 'Show asset', run: () => this.select(a.assetRegistrationId, true) }] : []),
      ],
    };
  }

  openKpi(kind: 'connected' | 'online' | 'alerts' | 'coverage' | 'freshness'): void {
    const k = this.kpis;
    const d = this.ok(this.data);
    const yesNo = (v: boolean) => (v ? 'Yes' : 'No');
    if (kind === 'alerts') {
      this.openAlertList('Alerts', 'all');
      return;
    }
    if (kind === 'connected') {
      this.drill = {
        title: 'Connected Assets', subtitle: `Assets with an IoT device or a transmitting tag · ${this.scope}${this.unplacedNote}`,
        stats: [{ label: 'Connected', value: k.connected }, ...(k.connectedChange !== null ? [{ label: 'Change', value: `${k.connectedChange}${k.connectedUnit}` }] : [])],
        columns: this.connectedColumns(), rows: this.connectedRows(this.devices), empty: 'No connected assets.',
      };
    } else if (kind === 'online') {
      const online = this.devices.filter((x) => x.status === 'Online');
      this.drill = {
        title: 'Online Now', subtitle: `Heard within the last 2 minutes · ${this.scope}${this.unplacedNote}`,
        stats: [{ label: 'Online', value: k.online, color: STATUS_COLORS.Online }, { label: 'Of connected assets', value: `${k.onlinePct}%` }],
        columns: this.connectedColumns(), rows: this.connectedRows(online), empty: 'No assets online.',
      };
    } else if (kind === 'coverage') {
      const from = d ? new Date(d.from).getTime() : 0;
      const heard = (x: MapAsset) => !!x.lastSeen && new Date(x.lastSeen).getTime() >= from;
      const n = this.devices.filter(heard).length;
      this.drill = {
        title: 'Coverage', subtitle: `Connected assets heard at least once in the period · ${this.scope}${this.unplacedNote}`,
        stats: [{ label: 'Coverage', value: `${k.coverage}%` }, { label: 'Heard', value: n, color: '#16a34a' }, { label: 'Not heard', value: this.devices.length - n, color: '#dc2626' }],
        columns: this.connectedColumns({ key: 'heard', label: 'Heard', pill: YES_NO }),
        rows: this.connectedRows([...this.devices].sort((a, b) => Number(heard(a)) - Number(heard(b))), (x) => ({ heard: yesNo(heard(x)) })),
        empty: 'No connected assets.',
      };
    } else {
      const end = d ? new Date(d.to).getTime() : Date.now();
      const since = end - k.slaHours * 3_600_000;
      const fresh = (x: MapAsset) => !!x.lastSeen && new Date(x.lastSeen).getTime() >= since;
      const n = this.devices.filter(fresh).length;
      this.drill = {
        title: 'Data Freshness', subtitle: `Connected assets heard in the last ${k.slaHours} hours of the period · ${this.scope}${this.unplacedNote}`,
        stats: [{ label: 'Freshness', value: `${k.freshness}%` }, { label: `Fresh (${k.slaHours} h)`, value: n, color: '#16a34a' }, { label: 'Stale', value: this.devices.length - n, color: '#dc2626' }],
        columns: this.connectedColumns({ key: 'fresh', label: 'Within SLA', pill: YES_NO }),
        rows: this.connectedRows([...this.devices].sort((a, b) => Number(fresh(a)) - Number(fresh(b))), (x) => ({ fresh: yesNo(fresh(x)) })),
        empty: 'No connected assets.',
      };
    }
  }

  /** Site popup: the site's counts, and its connected assets that are on the map. */
  openSite(name: string, id: string): void {
    const row = (this.ok(this.data)?.sites ?? []).find((s) => (s.id ?? 'unassigned') === id);
    const on = this.site === id;
    const assets = this.devices.filter((d) => d.site === name);
    this.drill = {
      title: name, subtitle: `Site · connected assets${this.unplacedNote}`,
      stats: [
        { label: 'Assets', value: row?.assets ?? assets.length },
        { label: 'Online', value: row?.online ?? 0, color: STATUS_COLORS.Online },
        { label: 'Idle', value: row?.idle ?? 0, color: STATUS_COLORS.Idle },
        { label: 'Offline', value: row?.offline ?? 0, color: STATUS_COLORS.Offline },
        { label: 'Unknown', value: row?.unknown ?? 0, color: STATUS_COLORS.Unknown },
        { label: 'Online %', value: `${Math.round((row?.onlinePercent ?? 0) * 10) / 10}%` },
      ],
      columns: this.connectedColumns(), rows: this.connectedRows(assets), empty: 'No connected assets with a position at this site.',
      actions: [{ label: on ? 'Clear site filter' : `Filter dashboard to ${name}`, run: () => this.filterSite(id) }],
    };
  }

  openStatus(s: DeviceStatus): void {
    const list = this.devices.filter((d) => d.status === s);
    this.drill = {
      title: `${s} Assets`, subtitle: `${this.scope}${this.unplacedNote}`,
      stats: [{ label: s, value: list.length, color: STATUS_COLORS[s] }, { label: 'Of connected assets on the map', value: `${pct(list.length, this.devices.length)}%` }],
      columns: this.connectedColumns(), rows: this.connectedRows(list), empty: this.data === 'error' ? 'Could not load the assets.' : 'No assets.',
    };
  }

  /** Map legend "Alert": unresolved alerts of the period (GET …/alerts?view=unresolved). */
  openAlerting(): void {
    this.openAlertList('Unresolved Alerts', 'unresolved');
  }

  openFirmware(): void {
    const f = this.firmware;
    if (!f) return;
    this.drill = {
      title: 'Firmware Updates', subtitle: `IoT devices whose model has a latest version recorded · ${this.scope}`,
      stats: [
        { label: 'On latest', value: f.latest, color: '#16a34a' }, { label: 'Update available', value: f.total - f.latest, color: '#dc2626' },
        { label: 'Up to date', value: `${f.pct}%` }, { label: 'Devices not checked', value: f.devices - f.total },
      ],
    };
  }

  /** Sensors Requiring Attention: GET …/sensors?view=attention. */
  openAttention(): void {
    this.api
      .sensors(this.query, 'attention', 1, LIST_SIZE)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (p) => {
          this.drill = {
            title: 'Sensors Requiring Attention', subtitle: `Readings outside the alarm limits or marked for attention · ${this.scope}`,
            stats: [{ label: 'Sensors', value: p.total ?? p.items.length, color: '#ea580c' }],
            columns: [
              { key: 'sensor', label: 'Sensor' }, { key: 'type', label: 'Type' }, { key: 'param', label: 'Parameter' }, { key: 'reading', label: 'Reading' },
              { key: 'reason', label: 'Reason' }, { key: 'asset', label: 'Asset' }, { key: 'site', label: 'Site' }, { key: 'device', label: 'Device' },
            ],
            rows: (p.items ?? []).map((s: IotSensorRow) => ({
              cells: {
                sensor: s.name ?? s.sensorId ?? s.id, type: s.sensorType ?? '-', param: s.parameter ?? '-',
                reading: s.liveReading === null ? '-' : `${s.liveReading}${s.unit ? ' ' + s.unit : ''}`, reason: s.reason ?? '-',
                asset: s.assetTag ?? s.assetName ?? s.assetRegistrationId ?? '-', site: s.site ?? '-', device: s.deviceId ?? '-',
              },
            })),
            empty: 'No sensors require attention.',
          };
        },
        error: () => this.showToast('Could not load the sensors.'),
      });
  }

  /** Health band popup: the API returns counts per band only (no asset list). */
  openHealth(band: HealthBand): void {
    const row = this.health.rows.find((r) => r.band === band);
    if (!row) return;
    this.drill = {
      title: `${band} Assets`, subtitle: `Asset health · ${[this.siteName, this.type, this.status].filter(Boolean).join(' · ') || 'All sites, types and statuses'}`,
      stats: [
        { label: band, value: row.count, color: HEALTH_COLORS[band] }, { label: 'Of assets', value: `${row.pct}%` },
        { label: band === 'Unknown' ? 'Rule' : 'Score', value: { Healthy: '70-100', Warning: '40-69', Critical: 'below 40', Unknown: 'never assessed' }[band] },
      ],
      actions: [{ label: 'Open Asset Health Review', run: () => this.go('/assets/health-score') }],
    };
  }

  openType(t: string): void {
    const u = this.utilizationRows.find((x) => x.type === t);
    const on = this.type === t;
    this.drill = {
      title: t, subtitle: `Utilization by asset type · ${this.scope}`,
      stats: [
        { label: 'Assets', value: u?.count ?? 0 }, { label: 'Running', value: `${u?.running ?? 0}%`, color: '#2f6fe4' }, { label: 'Idle', value: `${u?.idle ?? 0}%`, color: '#d97706' },
        { label: 'Running hours', value: u?.runningHours ?? 0 }, { label: 'Idle hours', value: u?.idleHours ?? 0 },
      ],
      actions: [{ label: on ? 'Clear type filter' : `Filter dashboard to ${t}`, run: () => { this.type = on ? '' : t; this.apply(); } }],
    };
  }

  openDay(i: number): void {
    const v = this.timeline?.vals[i];
    if (!v) return;
    this.drill = {
      title: `IoT Events · ${this.fmtDate(v.date)}`, subtitle: this.scope,
      stats: this.timelineSeries.map((s) => ({ label: s.label, value: v[s.key], color: s.color })),
    };
  }

  openDevice(id: string | null): void {
    const d = this.devices.find((x) => x.id === id);
    if (!d) {
      if (id) this.showQuick(id);
      return;
    }
    this.selectedId = d.id;
    this.markSelected(false);
    this.drill = this.deviceDrill(d);
  }

  openAlert(a: AlertRow): void {
    if (a.assetRegistrationId) {
      this.selectedId = a.assetRegistrationId;
      this.markSelected(false);
      this.showQuick(a.assetRegistrationId);
    }
    this.drill = this.alertDrill(a);
  }

  // ===== Tag network (network-status) =====

  get netLabel(): string {
    return this.netState === 'live' ? 'Live' : this.netState === 'off' ? 'Unavailable' : this.netState === 'reconnecting' ? 'Reconnecting…' : 'Connecting…';
  }

  /** Gateways and the assets they hear now: GET …/network-status/gateways. */
  openNetwork(): void {
    this.api
      .gateways()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => {
          this.drill = {
            title: 'Tag Network', subtitle: 'Tags online / offline on the network, and the gateways hearing them now',
            stats: [
              { label: 'Tags online', value: this.net?.totalOnline ?? '-', color: STATUS_COLORS.Online },
              { label: 'Tags offline', value: this.net?.totalOffline ?? '-', color: STATUS_COLORS.Offline },
              { label: 'Gateways', value: list.length },
            ],
            tableTitle: 'Gateways',
            columns: [
              { key: 'gateway', label: 'Gateway' }, { key: 'type', label: 'Type' }, { key: 'status', label: 'Status', pill: GATEWAY_COLORS },
              { key: 'assets', label: 'Assets', num: true }, { key: 'tags', label: 'Tags', num: true }, { key: 'lastSeen', label: 'Last Seen' },
            ],
            rows: [...list]
              .sort((a, b) => b.assetCount - a.assetCount)
              .map((g) => ({
                cells: {
                  gateway: g.name ? `${g.name} (${g.gatewayId})` : g.gatewayId, type: g.type ?? '-', status: g.status ?? '-', assets: g.assetCount, tags: g.tagCount,
                  lastSeen: g.lastSeenAt ? this.fmtDateTime(g.lastSeenAt) : '-',
                },
              })),
            empty: 'No gateway has reported.',
          };
        },
        error: () => this.showToast('Could not load the gateways.'),
      });
  }

  /** Readings per tag: GET …/network-status/tags. */
  openTags(): void {
    this.api
      .tagRecordCounts()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => {
          this.drill = {
            title: 'Readings per Tag', subtitle: 'Tags by how many network readings they have, highest first',
            stats: [{ label: 'Tags', value: list.length }, { label: 'Readings', value: list.reduce((s, t) => s + (t.count ?? 0), 0) }],
            columns: [{ key: 'tag', label: 'Tag ID' }, { key: 'count', label: 'Readings', num: true }, { key: 'asset', label: 'Asset' }, { key: 'name', label: 'Asset Name' }],
            rows: list.map((t) => ({ cells: { tag: t.tagId, count: t.count, asset: t.assetId ?? t.assetRegistrationId ?? 'Not linked', name: t.assetName ?? '-' } })),
            empty: 'No tag has reported.',
          };
        },
        error: () => this.showToast('Could not load the tag readings.'),
      });
  }

  // ===== Navigation, export =====

  go(path: string): void {
    this.router.navigate([path]);
  }

  /** Export Report: GET …/export (Excel built by the server for the current filters). */
  exportReport(): void {
    this.api
      .export(this.query)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => saveBlobResponse(res, `iot-tracking-overview-${new Date().toISOString().slice(0, 10)}.xlsx`),
        error: () => this.showToast('Could not export the report.'),
      });
  }

  // ===== Formatting =====

  shortDate(iso: string): string {
    return `${MONTHS[Number(iso.slice(5, 7)) - 1]} ${Number(iso.slice(8, 10))}`;
  }

  /** Local date and time of an ISO timestamp. */
  fmtDateTime(v: string): string {
    const d = new Date(v);
    if (Number.isNaN(d.getTime())) return v;
    const p = (n: number) => String(n).padStart(2, '0');
    return `${MONTHS[d.getMonth()]} ${d.getDate()}, ${d.getFullYear()} ${p(d.getHours())}:${p(d.getMinutes())}`;
  }

  fmtDate(iso: string): string {
    return `${MONTHS[Number(iso.slice(5, 7)) - 1]} ${Number(iso.slice(8, 10))}, ${iso.slice(0, 4)}`;
  }

  /** "15 Dec 2026", or "-" when empty. */
  qvDate(v: string | null | undefined): string {
    if (!v) return '-';
    const d = new Date(v);
    return Number.isNaN(d.getTime()) ? v : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  /** Local date and time, or "-" when empty. */
  qvDateTime(v: string | null | undefined): string {
    return v ? this.fmtDateTime(v) : '-';
  }

  ago(v: string): string {
    const m = Math.round((Date.now() - new Date(v).getTime()) / 60_000);
    return m < 60 ? `${m} min ago` : m < 1440 ? `${Math.round(m / 60)} h ago` : `${Math.round(m / 1440)} d ago`;
  }

  sevClass(s: string | null): string {
    return 'sev--' + (s ?? 'info').toLowerCase();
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
