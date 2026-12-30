import { AfterViewInit, Component, DestroyRef, ElementRef, HostListener, NgZone, OnDestroy, ViewChild, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription, catchError, forkJoin, map, of } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import L from 'leaflet';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowUp,
  Archive,
  Bell,
  Box,
  Building2,
  CalendarDays,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  CircleDollarSign,
  CirclePause,
  CirclePlay,
  ClipboardList,
  Cog,
  Database,
  ExternalLink,
  Factory,
  FileText,
  FileUp,
  HardHat,
  Heart,
  HeartPulse,
  House,
  Lightbulb,
  MapPin,
  Monitor,
  PieChart,
  Plus,
  Power,
  Settings,
  Trash2,
  TriangleAlert,
  Truck,
  Upload,
  Users,
  Radio,
  Wifi,
  WifiOff,
  Wrench,
} from 'lucide-angular';
import { AGE_COLORS, CATEGORIES, HEALTH_COLORS, HealthBand, PortfolioStatus, STATUSES, STATUS_COLORS, isoDate } from './asset-overview-data';
import {
  ASSET_PAGE_MAX, AssetOverviewApi, AssetOverviewFilters, AssetOverviewInsight, AssetOverviewQuery, AssetOverviewResponse, AssetOverviewRow, saveBlob,
} from './asset-overview-api';
import { DrillDialog } from '../shared/drill-dialog/drill-dialog';
import { Drill, DrillColumn, DrillRow, pct } from '../shared/drill-dialog/drill';
import { QuickViewAsset, qvDate, qvDateTime, statusKey } from '../shared/asset-quick-view/quick-view';
import { OverviewQuickView } from '../shared/asset-quick-view/overview-quick-view';
import { AssetAging, Dashboard, LocationUpdateTag, LocationUpdates } from '../services/dashboard/dashboard';
import { DateScopeService, SiteScopeService, drift } from 'shared-ui';
import { HttpClient } from '@angular/common/http';
import { environment } from '../../../../../src/environments/environment';

/** GET api/asset-dashboard/tags/{tagId} (TagDetailResponse): the tag's network readings and the assets mapped to it. */
interface TagDetail {
  tagId: string;
  isMapped: boolean;
  networkStatus: string;
  lastStatus: string | null;
  lastGatewayId: string | null;
  lastRssi: number | null;
  firstSeenAt: string | null;
  lastSeenAt: string | null;
  readingCount: number;
  recentReadings: { timestamp: string | null; gatewayId: string | null; status: string | null; rssi: number | null; raw: string | null }[];
  mappedAssets: { assetRegistrationId: string; assetTag: string | null; assetName: string | null; locationPath: string | null }[];
}

/** The Dashboard service compares every KPI with 30 days before. */
const KPI_DAYS = 30;

type KpiKind = 'total' | 'active' | 'maintenance' | 'critical' | 'health';
type KpiState = 'loading' | 'ok' | 'error';
/** A widget source: null while loading, 'error' when the call failed. */
type Source<T> = T | null | 'error';

type Insight = '' | 'critical' | 'maintenance' | 'owner' | 'documents';
type QuickTab = 'overview' | 'location' | 'maintenance' | 'financial' | 'documents';

/** The /assets `insight` value of each Quick Insight. */
const INSIGHT_API: Record<Exclude<Insight, ''>, AssetOverviewInsight> = {
  critical: 'critical', maintenance: 'due-maintenance', owner: 'without-custodian', documents: 'without-documents',
};

/** "As of" choices: days before today (the API takes asOf as a day). */
const AS_OF: { days: number; label: string }[] = [
  { days: 0, label: 'As of Today' }, { days: 30, label: '30 Days Ago' }, { days: 90, label: '90 Days Ago' },
];

/** A site on "Asset Distribution by Site": counts and position from the Dashboard service; movement from
 * GET api/asset-dashboard/location-updates?siteId= (Asset service; not part of the dashboard response). */
interface SiteMapRow {
  /** Site id, or "unassigned" for assets without a site. */
  siteId: string;
  name: string;
  lat: number | null;
  lng: number | null;
  totalAssets: number;
  onlinePercent: number;
  /** Location updates in the last KPI_DAYS days; null until loaded. */
  updates: number | null;
  tags: LocationUpdateTag[];
  /** Which side of the pin the card sits on. */
  card: 'left' | 'right';
}

/** A row of the assets table. */
interface TableRow {
  id: string;
  tag: string;
  name: string;
  category: string | null;
  site: string | null;
  criticality: string | null;
  status: string | null;
  /** Maintenance due date (due-for-maintenance list only). */
  due: string | null;
  open: () => Drill;
}

/** [lat, lng] when both are real coordinates (0,0 counts as unset). */
function point(lat: number | null | undefined, lng: number | null | undefined): [number, number] | null {
  if (lat == null || lng == null) return null;
  const a = Number(lat);
  const b = Number(lng);
  return Number.isFinite(a) && Number.isFinite(b) && Math.abs(a) <= 90 && Math.abs(b) <= 180 && !(a === 0 && b === 0) ? [a, b] : null;
}

/** Average of the given points; null when there are none. */
function centre(points: ([number, number] | null)[]): [number, number] | null {
  const ok = points.filter((p): p is [number, number] => !!p);
  if (!ok.length) return null;
  return [ok.reduce((s, p) => s + p[0], 0) / ok.length, ok.reduce((s, p) => s + p[1], 0) / ok.length];
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** Default "due for maintenance" window, until the API says its own (insights.dueDays). */
const DUE_DAYS = 30;
// Aging chart geometry (SVG user units); the width follows the card's width (1 unit = 1px)
const AW = 230;
const AW_MIN = 180;
const AH = 210;
const AP = { l: 36, r: 6, t: 22, b: 8 };
const HEALTH_BANDS: HealthBand[] = ['Healthy', 'Warning', 'Critical', 'Unknown'];
const CRIT_PILLS: Record<string, string> = { Critical: '#dc2626', High: '#f59e0b', Medium: '#2563eb', Low: '#16a34a' };
const TABLE_PAGE = 8;
const TABLE_TOP = 5;

@Component({
  selector: 'app-asset-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, DrillDialog],
  templateUrl: './asset-overview.html',
  // header, filters, KPI cards, menus, tables and quick view come from the IoT overview
  styleUrls: ['../iot-tracking-overview/iot-tracking-overview.css', '../iot-tracking-overview/iot-tracking-overview-panels.css', './asset-overview.css'],
})
export class AssetOverview implements AfterViewInit, OnDestroy {
  /** Stable identity for *ngFor: rows are updated in place instead of being destroyed and recreated on every change-detection pass. */
  readonly byIdx = (i: number) => i;
  readonly icons = {
    ArrowDown, ArrowUp, Archive, Bell, Box, Building2, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, CircleDollarSign, CirclePause, CirclePlay, ClipboardList, Cog, Database,
    ExternalLink, Factory, FileText, FileUp, HardHat, Heart, HeartPulse, House, Lightbulb, MapPin, Monitor, PieChart, Plus, Power, Radio, Settings, Trash2, TriangleAlert, Truck, Upload,
    Users, Wifi, WifiOff, Wrench,
  };
  readonly categoryIcons: Record<string, typeof Factory> = { factory: Factory, truck: Truck, building: Building2, monitor: Monitor, wrench: Wrench, 'hard-hat': HardHat };
  private readonly statusIconMap: Record<string, typeof Factory> = {
    Active: CirclePlay, Idle: CirclePause, 'In Transit': Truck, 'Under Maintenance': Wrench, Retired: Archive, Disposed: Trash2,
  };
  readonly healthColors: Partial<Record<string, string>> = HEALTH_COLORS;
  aw = AW;
  readonly ah = AH;
  readonly ap = AP;

  // Filters
  asOfOpen = false;
  readonly asOfChoices = AS_OF;
  /** Days before today the figures are for (0 = today). */
  asOfDays = 0;
  /** Site id ('' = all, "unassigned" = assets without a site). */
  site = '';
  category = '';
  type = '';
  status = '';

  // Cards
  hoverHealth: HealthBand | null = null;
  hoverAge: number | null = null;
  insight: Insight = '';
  showAllRows = false;
  rowPage = 0;
  readonly rowPageSize = TABLE_PAGE;
  showAllSites = false;
  quickTab: QuickTab = 'overview';
  menuOpen = '';
  /** Drill-down popup for the clicked widget element. */
  drill: Drill | null = null;
  exporting = false;

  @ViewChild('mapEl') private mapEl?: ElementRef<HTMLDivElement>;
  @ViewChild('agingEl') private agingEl?: ElementRef<HTMLDivElement>;
  private map?: L.Map;
  private siteLayer?: L.LayerGroup;
  private mapResize?: ResizeObserver;
  private agingResize?: ResizeObserver;
  private readonly router = inject(Router);
  private readonly zone = inject(NgZone);
  private readonly today = new Date();
  private readonly api = inject(AssetOverviewApi);
  /** Asset service calls for what the dashboard response does not carry: per-site location updates, assets per age band. */
  private readonly dashboardApi = inject(Dashboard);
  private readonly destroyRef = inject(DestroyRef);
  /** Asset Quick View: GET api/dashboards/asset-overview/quick-view, one asset of the filtered list at a time. */
  readonly qv = new OverviewQuickView(this.api, this.destroyRef);
  readonly statusKey = statusKey;
  readonly qvDate = qvDate;
  readonly qvDateTime = qvDateTime;

  readonly kpiDays = KPI_DAYS;
  /** Site, Category, Asset Type and Status options: GET api/dashboards/asset-overview/filters. */
  filterData: AssetOverviewFilters | null = null;
  /** Every widget: GET api/dashboards/asset-overview. */
  overview: Source<AssetOverviewResponse> = null;
  private overviewSub?: Subscription;

  /** The assets table: the default Critical Assets top 5 come with the overview, every other page from GET …/asset-overview/assets. */
  tableItems: AssetOverviewRow[] = [];
  tableTotal = 0;
  tableState: KpiState = 'loading';
  private tableSub?: Subscription;

  /** "Asset Distribution by Site". */
  siteRows: SiteMapRow[] = [];
  readonly siteDays = KPI_DAYS;
  /** Location updates per site + asset type, fetched once. */
  private updates = new Map<string, LocationUpdates | null>();
  private updatesSub?: Subscription;
  /** Assets per age band (GET api/asset-dashboard/aging), fetched the first time a band is opened. */
  private agingAssets: AssetAging | null = null;

  constructor() {
    this.loadFilterOptions();
    this.reload();
    // the header's site narrows the Site dropdown: refetch every widget when it or the date range changes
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
        this.updates.clear();
        this.agingAssets = null;
        this.reload();
      });
    });
  }

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header */
  private readonly dateScope = inject(DateScopeService);

  ngAfterViewInit(): void {
    this.initMap();
    this.observeAging();
  }

  ngOnDestroy(): void {
    this.mapResize?.disconnect();
    this.agingResize?.disconnect();
    this.map?.remove();
  }

  // ===== Filters =====

  get asOfLabel(): string {
    return AS_OF.find((a) => a.days === this.asOfDays)?.label ?? AS_OF[0].label;
  }

  pickAsOf(days: number): void {
    this.asOfOpen = false;
    if (days === this.asOfDays) return;
    this.asOfDays = days;
    this.apply();
  }

  /** The filters as the API's query (AssetOverviewQuery). */
  private get query(): AssetOverviewQuery {
    const asOf = this.asOfDays ? isoDate(new Date(this.today.getTime() - this.asOfDays * 86_400_000)) : undefined;
    return { asOf, siteId: this.site || undefined, category: this.category || undefined, assetType: this.type || undefined, status: this.status || undefined };
  }

  /** Site dropdown: the API's sites within the header's site. */
  get siteOptions(): { id: string; name: string }[] {
    return (this.filterData?.sites ?? []).filter((s) => this.siteScope.matches(s.name)).map((s) => ({ id: s.id, name: s.name }));
  }

  siteName(id: string): string {
    return this.filterData?.sites.find((s) => s.id === id)?.name ?? this.siteRows.find((s) => s.siteId === id)?.name ?? id;
  }

  /** Category dropdown, from the API. */
  get categories(): string[] {
    return (this.filterData?.categories ?? []).map((c) => c.name);
  }

  /** Asset Type dropdown: the API's types of the chosen category (all when none is chosen). */
  get types(): string[] {
    const list = (this.filterData?.assetTypes ?? []).filter((t) => !this.category || this.same(t.category, this.category));
    return [...new Set(list.map((t) => t.name))].sort((a, b) => a.localeCompare(b));
  }

  /** Status dropdown, from the API. */
  get statusOptions(): string[] {
    return (this.filterData?.statuses ?? []).map((s) => s.name);
  }

  /** "Asset Status Overview": the standard statuses plus any other the API counted. */
  get statuses(): string[] {
    const extra = (this.ok(this.overview)?.statuses ?? []).map((s) => s.name).filter((s) => !STATUSES.some((x) => this.same(x, s)));
    return [...STATUSES, ...new Set(extra)];
  }

  onCategory(): void {
    if (this.type && !this.types.includes(this.type)) this.type = '';
    this.apply();
  }

  /** Reloads every widget for the filters. */
  apply(): void {
    this.rowPage = 0;
    this.reload();
  }

  private reload(): void {
    this.loadOverview();
    this.qv.load(this.query);
    if (this.insight || this.showAllRows) this.loadTable();
  }

  get filtered(): boolean {
    return !!(this.site || this.category || this.type || this.status || this.asOfDays);
  }

  private same(a: string | null | undefined, b: string): boolean {
    return (a ?? '').trim().toLowerCase() === b.trim().toLowerCase();
  }

  /** The value of a loaded source, or null while loading / on error. */
  ok<T>(s: Source<T>): T | null {
    return s === 'error' ? null : s;
  }

  // ===== Loading =====

  /** GET api/dashboards/asset-overview/filters: the dropdowns' options. */
  loadFilterOptions(): void {
    this.api
      .filters()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (res) => (this.filterData = res), error: () => (this.filterData = { sites: [], categories: [], assetTypes: [], statuses: [] }) });
  }

  /** GET api/dashboards/asset-overview: every widget for the filters. */
  private loadOverview(): void {
    this.overviewSub?.unsubscribe();
    this.overview = null;
    this.overviewSub = this.api
      .overview(this.query)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.overview = res;
          this.buildSites(res);
          if (!this.insight && !this.showAllRows) this.loadTable();
        },
        error: () => {
          this.overview = 'error';
          this.siteRows = [];
          this.drawSites();
          if (!this.insight && !this.showAllRows) this.loadTable();
        },
      });
  }

  // ===== KPIs =====

  /** The KPI cards from the dashboard response; a figure is null while it loads or when the call failed. */
  get kpis() {
    const o = this.ok(this.overview);
    const c = o?.cards;
    const state: KpiState = o ? 'ok' : this.overview === 'error' ? 'error' : 'loading';
    const round = (v: number | null | undefined) => (v === null || v === undefined ? null : Math.round(v * 10) / 10);
    const share = (v: number | null | undefined) => round(v) ?? 0;
    const health = c?.averageHealthScore;
    return {
      total: c?.totalAssets.value ?? null, totalState: state, totalChange: round(c?.totalAssets.change),
      active: c?.activeAssets.value ?? null, activePct: share(c?.activeAssets.percent), activeState: state,
      maintenance: c?.underMaintenance.value ?? null, maintenancePct: share(c?.underMaintenance.percent), maintenanceState: state,
      critical: c?.criticalAssets.value ?? null, criticalPct: share(c?.criticalAssets.percent), criticalState: state,
      // null value with the overview loaded = no asset has a health score yet
      // live reading: moves a little while the header is Live (asset counts are a register and stay as they are)
      health: health?.value === null || health?.value === undefined ? null : drift('ao.health', round(health.value) ?? 0, { step: 0.3, spread: 0.9, min: 0, max: 100 }), healthState: state,
      healthChange: round(health?.change), healthUnit: health?.changeUnit === 'pts' ? ' pts' : '%',
      assessed: c?.assessedAssets ?? 0,
      lifecycle: c?.lifecycleValue?.value ?? null, lifecycleChange: round(c?.lifecycleValue?.change), lifecycleState: state,
      lifecycleCurrency: c?.lifecycleValue?.currency || 'INR',
    };
  }

  /** Compact amount for the Lifecycle Value tile (₹21.4L, ₹1.2Cr); follows the page language's digits. */
  money(v: number, currency = 'INR'): string {
    try {
      return new Intl.NumberFormat(document.documentElement.lang || 'en', { style: 'currency', currency, notation: 'compact', maximumFractionDigits: 1 }).format(v);
    } catch {
      return `${currency} ${new Intl.NumberFormat(document.documentElement.lang || 'en', { notation: 'compact', maximumFractionDigits: 1 }).format(v)}`;
    }
  }

  /** Placeholder for a figure that is not there: … while loading, – when it could not be loaded or has no data. */
  blank(s: KpiState): string {
    return s === 'loading' ? '…' : '–';
  }

  // ===== Portfolio, health, status =====

  get byCategory() {
    const rows = this.ok(this.overview)?.categories ?? [];
    const max = Math.max(1, ...rows.map((r) => r.count));
    return rows.map((r, i) => {
      // icon and colour from the local catalogue when the name matches, else cycle through it
      const local = CATEGORIES.find((c) => this.same(c.name, r.name)) ?? CATEGORIES[i % CATEGORIES.length] ?? { color: '#94a3b8', icon: 'factory' };
      return {
        name: r.name, color: local.color, icon: local.icon, count: r.count, pct: Math.round(r.percent * 10) / 10, bar: (r.count / max) * 100,
        // sub-category lines under the row: bar on the same scale as categories, % is the share of this category
        subs: (r.subCategories ?? []).map((sc) => ({ name: sc.name, count: sc.count, pct: Math.round(sc.percent * 10) / 10, bar: (sc.count / max) * 100 })),
      };
    });
  }

  pickCategory(name: string): void {
    this.category = this.category === name ? '' : name;
    this.onCategory();
  }

  /** Health donut from the dashboard response; null while loading or on error. */
  get health() {
    const slices = this.ok(this.overview)?.health;
    if (!slices) return null;
    const total = slices.reduce((s, x) => s + x.count, 0);
    const C = 2 * Math.PI * 46;
    let acc = 0;
    const rows = HEALTH_BANDS.map((b) => {
      const count = slices.find((x) => this.same(x.name, b))?.count ?? 0;
      const len = total ? (count / total) * C : 0;
      const mid = (acc + len / 2) / C;
      const row = {
        band: b, count, pct: pct(count, total), color: HEALTH_COLORS[b], dash: `${Math.max(0, len - (count ? 2 : 0))} ${C}`, offset: -acc,
        // label position just outside the ring, at the segment's middle
        lx: 70 + 64 * Math.sin(mid * 2 * Math.PI), ly: 70 - 64 * Math.cos(mid * 2 * Math.PI) + 3,
      };
      acc += len;
      return row;
    });
    return { total, rows };
  }

  statusIcon(s: string): typeof Factory {
    return this.statusIconMap[STATUSES.find((x) => this.same(x, s)) ?? ''] ?? Box;
  }

  statusColor(s: string): string {
    return STATUS_COLORS[STATUSES.find((x) => this.same(x, s)) as PortfolioStatus] ?? '#94a3b8';
  }

  get byStatus() {
    const api = this.ok(this.overview)?.statuses ?? [];
    const total = api.reduce((s, x) => s + x.count, 0);
    return this.statuses.map((s) => {
      const count = api.find((x) => this.same(x.name, s))?.count ?? 0;
      return { status: s, count, pct: pct(count, total), color: this.statusColor(s) };
    });
  }

  pickStatus(s: string): void {
    this.status = this.status === s ? '' : s;
    this.apply();
  }

  // ===== Insights =====

  private get dueDays(): number {
    return this.ok(this.overview)?.insights.dueDays ?? DUE_DAYS;
  }

  /** Count shown in Quick Insights; null while loading or when the call failed. */
  private insightCount(key: Insight): number | null {
    const i = this.ok(this.overview)?.insights;
    if (!i) return null;
    return { '': i.criticalAssets, critical: i.criticalAssets, maintenance: i.dueForMaintenance, owner: i.withoutCustodian, documents: i.withoutDocuments }[key];
  }

  get insights(): { key: Insight; count: number | null; failed: boolean; label: string; icon: typeof Factory; tone: string }[] {
    const failed = this.overview === 'error';
    const row = (key: Insight, label: string, icon: typeof Factory, tone: string) => ({ key, count: this.insightCount(key), failed, label, icon, tone });
    return [
      row('critical', 'critical assets', TriangleAlert, 'red'),
      row('maintenance', `due for maintenance (${this.dueDays} days)`, Wrench, 'amber'),
      row('owner', 'assets without custodian', Users, 'blue'),
      row('documents', 'assets with missing documents', FileText, 'violet'),
    ];
  }

  openInsight(key: Insight): void {
    this.insight = this.insight === key ? '' : key;
    this.showAllRows = !!this.insight;
    this.rowPage = 0;
    this.loadTable();
  }

  toggleAllRows(): void {
    this.showAllRows = !this.showAllRows;
    this.rowPage = 0;
    this.loadTable();
  }

  setRowPage(page: number): void {
    this.rowPage = Math.max(0, Math.min(page, this.rowPages - 1));
    this.loadTable();
  }

  get tableTitle(): string {
    return {
      '': 'Critical Assets', critical: 'Critical Assets', maintenance: `Due for Maintenance (next ${this.dueDays} days)`, owner: 'Assets Without Custodian', documents: 'Assets With Missing Documents',
    }[this.insight];
  }

  /** The table's insight: the selected one, Critical Assets by default. */
  private get tableKey(): Exclude<Insight, ''> {
    return this.insight || 'critical';
  }

  /**
   * The table's rows. Critical Assets' top 5 come with the overview; other pages and insights come from
   * GET api/dashboards/asset-overview/assets?insight=&page=&pageSize= for the same filters.
   */
  private loadTable(): void {
    this.tableSub?.unsubscribe();
    const o = this.ok(this.overview);
    if (!this.insight && !this.showAllRows) {
      this.tableItems = (o?.criticalAssets ?? []).slice(0, TABLE_TOP);
      this.tableTotal = o?.insights.criticalAssets ?? this.tableItems.length;
      this.tableState = o ? 'ok' : this.overview === 'error' ? 'error' : 'loading';
      return;
    }
    this.tableState = 'loading';
    const size = this.showAllRows ? TABLE_PAGE : TABLE_TOP;
    this.tableSub = this.api
      .assets(this.query, INSIGHT_API[this.tableKey], this.showAllRows ? this.rowPage + 1 : 1, size)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.tableItems = res.items ?? [];
          this.tableTotal = res.total ?? this.tableItems.length;
          this.tableState = 'ok';
        },
        error: () => {
          this.tableItems = [];
          this.tableTotal = 0;
          this.tableState = 'error';
        },
      });
  }

  get tableEmpty(): string {
    if (this.tableState === 'error') return 'Could not load the assets.';
    if (this.tableState === 'loading') return 'Loading…';
    return 'No data available';
  }

  get pageRows(): TableRow[] {
    const due = this.tableKey === 'maintenance';
    return this.tableItems.map((a) => ({
      id: a.id, tag: a.assetTag || a.assetRegistrationId || a.id, name: a.assetName || '-', category: a.category, site: a.site,
      criticality: a.criticality, status: a.status, due: due ? a.maintenanceDue : null, open: () => this.rowDrill(a),
    }));
  }

  get rowPages(): number {
    return Math.max(1, Math.ceil(this.tableTotal / TABLE_PAGE));
  }

  /** Pill class for an API criticality (Critical / High / Medium / Low). */
  critClass(c: string | null): string {
    return { critical: 'sev--critical', high: 'sev--warning', medium: 'sev--info' }[(c ?? '').toLowerCase()] ?? 'sev--low';
  }

  openRow(r: TableRow): void {
    this.drill = r.open();
  }

  /** Details of one asset row of the dashboard; shows it in Quick View too. */
  private rowDrill(a: AssetOverviewRow): Drill {
    this.showQuick(a.assetRegistrationId || a.id);
    const due = a.maintenanceDue;
    const overdue = !!due && new Date(due).getTime() < this.today.getTime();
    return {
      title: `${a.assetTag || a.assetRegistrationId || a.id} · ${a.assetName ?? ''}`,
      subtitle: [[a.category, a.subCategory].filter(Boolean).join(' / '), a.assetType, a.site].filter(Boolean).join(' · ') || 'Asset',
      stats: [
        { label: 'Criticality', value: a.criticality ?? '-', color: (a.criticality ?? '').toLowerCase() === 'critical' ? '#dc2626' : undefined },
        { label: 'Health', value: a.healthScore === null ? a.health : `${a.health} (${Math.round(a.healthScore)})`, color: HEALTH_COLORS[a.health as HealthBand] },
        { label: 'Documents', value: a.documents },
      ],
      fields: [
        { label: 'Status', value: a.status || '-' }, { label: 'Site', value: a.site ?? '-' },
        { label: 'Custodian', value: a.custodian || 'Not assigned', color: a.custodian ? undefined : '#dc2626' },
        { label: overdue ? 'Maintenance overdue since' : 'Maintenance due', value: due ? this.fmtDate(due) : '-', color: overdue ? '#dc2626' : undefined },
      ],
    };
  }

  // ===== Aging =====

  /** Age bands from the dashboard response; null while loading or on error. */
  get aging() {
    const api = this.ok(this.overview)?.aging;
    if (!api) return null;
    const counts = api.bands.map((b) => b.count);
    const total = counts.reduce((s, n) => s + n, 0);
    const max = Math.max(1, ...counts);
    const step = max > 1200 ? 400 : max > 600 ? 200 : max > 120 ? 50 : 10;
    const top = Math.ceil(max / step) * step;
    const plotH = AH - AP.t - AP.b;
    const slot = (this.aw - AP.l - AP.r) / Math.max(1, api.bands.length);
    const barW = slot * 0.66;
    const bars = api.bands.map((b, i) => {
      const h = (counts[i] / top) * plotH;
      return {
        band: b.name, label: b.label, color: AGE_COLORS[b.name] ?? '#94a3b8',
        count: counts[i], pct: Math.round(b.percent * 10) / 10, x: AP.l + slot * i + (slot - barW) / 2, y: AH - AP.b - h, h,
      };
    });
    const ticks = Array.from({ length: top / step + 1 }, (_, i) => ({ y: AH - AP.b - (i * step / top) * plotH, label: (i * step).toLocaleString() }));
    return { bars, ticks, barW, total, undated: api.withoutPurchaseDate };
  }

  /** Redraws the aging chart at its card's width as the grid columns change (window, breakpoints, sidebar). */
  private observeAging(): void {
    const el = this.agingEl?.nativeElement;
    if (!el) return;
    this.agingResize = new ResizeObserver(() => {
      if (!el.clientWidth) return;
      const aw = Math.max(AW_MIN, Math.round(el.clientWidth));
      // ResizeObserver callbacks run outside Angular's zone
      if (aw !== this.aw) this.zone.run(() => (this.aw = aw));
    });
    this.agingResize.observe(el);
  }

  // ===== Sites & map =====

  /** Sites that can be pinned on the map. */
  get pinnedSites(): SiteMapRow[] {
    return this.siteRows.filter((r) => r.lat !== null && r.lng !== null);
  }

  get sitesLoading(): boolean {
    return this.overview === null;
  }

  /** Site rows from the dashboard response, then each site's location updates (Asset service) for the site popup and table. */
  private buildSites(o: AssetOverviewResponse): void {
    const rows: SiteMapRow[] = (o.sites ?? []).map((s) => {
      const id = s.id ?? 'unassigned';
      const u = this.updates.get(this.updatesKey(id));
      const tags = u?.tags ?? [];
      const pos = point(s.latitude, s.longitude) ?? centre(tags.map((t) => point(t.lastToLatitude, t.lastToLongitude)));
      return {
        siteId: id, name: s.name || id, lat: pos?.[0] ?? null, lng: pos?.[1] ?? null, totalAssets: s.assets ?? 0,
        onlinePercent: Math.round((s.onlinePercent ?? 0) * 10) / 10, updates: u === undefined ? null : u?.totalCount ?? 0, tags, card: 'right',
      };
    });
    // cards sit right of their pin, except the easternmost site's, which opens to the left
    const east = rows.filter((r) => r.lng !== null).sort((a, b) => b.lng! - a.lng!)[0];
    if (east && rows.filter((r) => r.lng !== null).length > 1) east.card = 'left';
    this.siteRows = rows.sort((a, b) => b.totalAssets - a.totalAssets || a.name.localeCompare(b.name));
    this.fitSites();
    this.drawSites();
    this.loadSiteUpdates();
  }

  private updatesKey(siteId: string): string {
    return `${siteId}|${this.type}`;
  }

  /** GET api/asset-dashboard/location-updates?days=&siteId=&assetType= for the sites not fetched yet (assets without a site have none). */
  private loadSiteUpdates(): void {
    this.updatesSub?.unsubscribe();
    const missing = this.siteRows.filter((r) => r.siteId !== 'unassigned' && !this.updates.has(this.updatesKey(r.siteId)));
    if (!missing.length) return;
    const assetType = this.type || undefined;
    this.updatesSub = forkJoin(
      missing.map((r) =>
        this.dashboardApi.getLocationUpdates(KPI_DAYS, { siteId: r.siteId, assetType }).pipe(
          catchError(() => of(null)),
          map((u) => [r.siteId, u] as const),
        ),
      ),
    )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((list) => {
        for (const [id, u] of list) this.updates.set(this.updatesKey(id), u);
        this.siteRows = this.siteRows.map((r) => {
          const u = this.updates.get(this.updatesKey(r.siteId));
          if (u === undefined) return r;
          const tags = u?.tags ?? [];
          const pos = r.lat !== null ? null : centre(tags.map((t) => point(t.lastToLatitude, t.lastToLongitude)));
          return { ...r, updates: u?.totalCount ?? 0, tags, lat: pos?.[0] ?? r.lat, lng: pos?.[1] ?? r.lng };
        });
        this.fitSites();
        this.drawSites();
      });
  }

  private initMap(): void {
    const el = this.mapEl?.nativeElement;
    if (!el) return;
    this.map = L.map(el, { zoomControl: false, attributionControl: true, scrollWheelZoom: false });
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
    }).addTo(this.map);
    this.siteLayer = L.layerGroup().addTo(this.map);
    this.fitSites();
    this.drawSites();
    // Leaflet only measures on init: refit whenever the card is resized or un-hidden.
    this.mapResize = new ResizeObserver(() => {
      if (!el.clientWidth || !el.clientHeight) return;
      this.map?.invalidateSize();
      this.fitSites();
    });
    this.mapResize.observe(el);
  }

  /** Fits all pinned sites, with padding scaled to the map so small cards still get a usable zoom. */
  private fitSites(): void {
    const size = this.map?.getSize();
    if (!this.map || !size?.x || !size.y) return;
    const pins = this.pinnedSites;
    // No sites with coordinates: show a world view instead of fitting empty (invalid) bounds
    if (!pins.length) {
      this.map.setView([20, 0], 2);
      return;
    }
    const pad: [number, number] = [Math.min(120, size.x * 0.2), Math.min(70, size.y * 0.2)];
    this.map.fitBounds(L.latLngBounds(pins.map((s) => [s.lat!, s.lng!] as [number, number])), { padding: pad, maxZoom: 12 });
  }

  /** Each site: a pin plus a card with its asset count and online share (location updates are in the site popup). */
  private drawSites(): void {
    if (!this.map || !this.siteLayer) return;
    this.siteLayer.clearLayers();
    const esc = (v: string) => v.replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
    for (const s of this.pinnedSites) {
      const on = this.site === s.siteId;
      const dim = !!this.site && !on;
      const C = 2 * Math.PI * 9;
      const ring = `<svg viewBox="0 0 24 24" width="24" height="24"><circle cx="12" cy="12" r="9" fill="none" stroke="#e5e7eb" stroke-width="4"/><circle cx="12" cy="12" r="9" fill="none" stroke="#16a34a" stroke-width="4" stroke-dasharray="${(C * s.onlinePercent) / 100} ${C}" transform="rotate(-90 12 12)"/></svg>`;
      const html = `<div class="ao-site-card ao-site-card--${s.card}${on ? ' is-on' : ''}${dim ? ' is-dim' : ''}">
          <strong>${esc(s.name)}</strong><span>${s.totalAssets.toLocaleString()} assets</span>
          <span class="ao-site-health">${ring}<b>${s.onlinePercent}%</b> Online</span></div><i class="ao-site-pin"></i>`;
      L.marker([s.lat!, s.lng!], { icon: L.divIcon({ className: 'ao-site', html, iconSize: [0, 0] }), keyboard: true, title: s.name })
        .on('click', () => this.zone.run(() => this.openSite(s)))
        .addTo(this.siteLayer);
    }
  }

  pickSite(siteId: string): void {
    this.site = this.site === siteId ? '' : siteId;
    this.apply();
  }

  // ===== Quick view =====

  // Tag signal for the Quick View asset (Location tab), loaded on demand.
  private readonly http = inject(HttpClient);
  tagDetail: TagDetail | null = null;
  tagDetailFor = '';
  tagLoading = false;
  tagError = '';

  /** GET api/asset-dashboard/tags/{tagId} (Asset service): the tag's network signal, which the dashboard response does not carry. */
  loadTagDetail(tag: string): void {
    const id = tag?.trim();
    if (!id || this.tagLoading) return;
    this.tagDetailFor = id;
    this.tagDetail = null;
    this.tagError = '';
    this.tagLoading = true;
    this.http
      .get<TagDetail>(`${environment.assetDashboardApiUrl}api/asset-dashboard/tags/${encodeURIComponent(id)}`, { params: { readings: 5 } })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (t) => {
          this.tagLoading = false;
          if (this.tagDetailFor === id) this.tagDetail = t;
        },
        error: (err) => {
          this.tagLoading = false;
          if (this.tagDetailFor !== id) return;
          this.tagError = err?.status === 404 ? 'This tag has no network readings yet.' : 'Tag signal could not be loaded.';
        },
      });
  }

  /** Shows an asset of the filtered list in the Quick View. */
  showQuick(assetId: string): void {
    this.quickTab = 'overview';
    this.qv.show(assetId);
  }

  stepQuick(by: -1 | 1): void {
    this.quickTab = 'overview';
    this.qv.step(by);
  }

  // ===== Drill-down popup =====

  private get scope(): string {
    const asOf = this.asOfDays ? this.asOfLabel : '';
    return [this.site ? this.siteName(this.site) : '', this.category, this.type, this.status, asOf].filter(Boolean).join(' · ') || 'All sites, categories, types and statuses';
  }

  private readonly assetColumns: DrillColumn[] = [
    { key: 'tag', label: 'Asset Tag' }, { key: 'name', label: 'Asset Name' }, { key: 'category', label: 'Category' }, { key: 'type', label: 'Type' },
    { key: 'site', label: 'Site' }, { key: 'criticality', label: 'Criticality', pill: CRIT_PILLS }, { key: 'status', label: 'Status' },
  ];

  private assetRows(list: AssetOverviewRow[]): DrillRow[] {
    return list.map((a) => ({
      cells: {
        tag: a.assetTag || a.assetRegistrationId || a.id, name: a.assetName || '-', category: [a.category, a.subCategory].filter(Boolean).join(' / ') || '-',
        type: a.assetType ?? '-', site: a.site ?? '-', criticality: a.criticality ?? '-', status: a.status || '-',
        custodian: a.custodian || 'Not assigned', docs: a.documents, due: a.maintenanceDue ? this.fmtDate(a.maintenanceDue) : '-',
      },
      open: () => this.rowDrill(a),
    }));
  }

  /**
   * Opens a popup and fills its asset table from GET api/dashboards/asset-overview/assets (first ASSET_PAGE_MAX rows).
   * The popup is replaced only while it is still the one on show.
   */
  private openAssetList(base: Drill, insight: AssetOverviewInsight | null, query: AssetOverviewQuery, columns: DrillColumn[] = this.assetColumns): void {
    const shown: Drill = { ...base, columns, rows: [], empty: 'Loading assets…' };
    this.drill = shown;
    this.api
      .assets(query, insight, 1, ASSET_PAGE_MAX)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          if (this.drill !== shown) return;
          const more = res.total > res.items.length ? ` (first ${res.items.length} of ${res.total.toLocaleString()})` : '';
          this.drill = { ...shown, tableTitle: `${base.tableTitle ?? 'Assets'}${more}`, rows: this.assetRows(res.items ?? []), empty: base.empty ?? 'No data available' };
        },
        error: () => {
          if (this.drill === shown) this.drill = { ...shown, empty: 'Could not load the assets.' };
        },
      });
  }

  /** Drill-down of a KPI card. */
  openKpi(kind: KpiKind): void {
    const k = this.kpis;
    const change = (v: number | null, unit = '%') => (v === null ? [] : [{ label: `vs. ${KPI_DAYS} days before`, value: `${v > 0 ? '+' : ''}${v}${unit}` }]);
    const o = this.ok(this.overview);

    if (kind === 'total') {
      const total = (o?.statuses ?? []).reduce((s, x) => s + x.count, 0);
      this.drill = {
        title: 'Total Assets', subtitle: `Registered assets by status · ${this.scope}`,
        stats: [{ label: 'Registered', value: k.total ?? '-' }, ...change(k.totalChange)],
        tableTitle: 'Assets by status',
        columns: [{ key: 'status', label: 'Status' }, { key: 'count', label: 'Assets', num: true }, { key: 'pct', label: 'Of total', num: true }],
        rows: (o?.statuses ?? []).map((s) => ({ cells: { status: s.name, count: s.count, pct: `${Math.round(s.percent * 10) / 10 || pct(s.count, total)}%` } })),
        empty: o ? 'No assets.' : this.overview === 'error' ? 'Could not load the statuses.' : 'Loading statuses…',
      };
    } else if (kind === 'active') {
      this.openStatusList('Active Assets', 'Active', [{ label: 'Active', value: k.active ?? '-', color: '#16a34a' }, { label: 'Of total assets', value: `${k.activePct}%` }]);
    } else if (kind === 'maintenance') {
      this.openStatusList('Assets Under Maintenance', 'Under Maintenance', [
        { label: 'Under maintenance', value: k.maintenance ?? '-', color: '#d97706' }, { label: 'Of total assets', value: `${k.maintenancePct}%` },
      ]);
    } else if (kind === 'critical') {
      this.openAssetList(
        {
          title: 'Critical Assets', subtitle: `Assets with criticality Critical · ${this.scope}`,
          stats: [{ label: 'Critical', value: k.critical ?? '-', color: '#dc2626' }, { label: 'Of total assets', value: `${k.criticalPct}%` }],
          tableTitle: 'Critical assets', empty: 'No critical assets.',
        },
        'critical',
        this.query,
      );
    } else {
      this.drill = {
        title: 'Avg Asset Health Score', subtitle: `Average health score of the assessed assets · ${this.scope}`,
        stats: [{ label: 'Average score', value: k.health === null ? '-' : `${k.health}%` }, { label: 'Assessed assets', value: k.assessed }, ...change(k.healthChange, k.healthUnit)],
        actions: [{ label: 'Open Asset Health Review', run: () => this.go('/assets/health-score') }],
      };
    }
  }

  /** The assets with this status (and the other filters). */
  private openStatusList(title: string, status: string, stats: Drill['stats']): void {
    this.openAssetList({ title, subtitle: `Asset status · ${this.scope}`, stats, tableTitle: `${status} assets`, empty: `No ${status.toLowerCase()} assets.` }, null, { ...this.query, status });
  }

  openCategory(name: string): void {
    const c = this.byCategory.find((r) => r.name === name);
    if (!c) return;
    const on = this.category === name;
    this.drill = {
      title: name, subtitle: 'Asset category',
      stats: [{ label: 'Assets', value: c.count }, { label: 'Of portfolio', value: `${c.pct}%` }, { label: 'Sub-categories', value: c.subs.length }],
      tableTitle: 'Sub-categories',
      columns: [{ key: 'sub', label: 'Sub-category' }, { key: 'count', label: 'Assets', num: true }, { key: 'pct', label: 'Of category', num: true }],
      rows: c.subs.map((s) => ({ cells: { sub: s.name, count: s.count, pct: `${s.pct}%` } })),
      empty: 'No sub-categories.',
      actions: [{ label: on ? 'Clear category filter' : `Filter dashboard to ${name}`, run: () => this.pickCategory(name) }],
    };
  }

  /** Health band popup: the API returns counts per band only (no asset list). */
  openHealthBand(band: HealthBand): void {
    const h = this.health;
    const row = h?.rows.find((r) => r.band === band);
    if (!h || !row) return;
    this.drill = {
      title: `${band} Assets`,
      subtitle: `Health score per asset · ${this.scope}`,
      stats: [
        { label: band, value: row.count, color: HEALTH_COLORS[band] }, { label: 'Of assets', value: `${row.pct}%` },
        { label: band === 'Unknown' ? 'Rule' : 'Score', value: { Healthy: '70-100', Warning: '40-69', Critical: 'below 40', Unknown: 'never assessed' }[band] },
      ],
      actions: [{ label: 'Open Asset Health Review', run: () => this.go('/assets/health-score') }],
    };
  }

  openStatus(s: string): void {
    const row = this.byStatus.find((x) => x.status === s);
    const on = this.status === s;
    this.openAssetList(
      {
        title: `${s} Assets`, subtitle: `Asset status · ${this.scope}`,
        stats: [{ label: s, value: row?.count ?? 0, color: this.statusColor(s) }, { label: 'Of portfolio', value: `${row?.pct ?? 0}%` }],
        tableTitle: `${s} assets`, empty: 'No assets.',
        actions: [{ label: on ? 'Clear status filter' : `Filter dashboard to ${s}`, run: () => this.pickStatus(s) }],
      },
      null,
      { ...this.query, status: s },
    );
  }

  openInsightDrill(key: Insight): void {
    if (!key) return;
    const i = this.insights.find((x) => x.key === key);
    const total = this.kpis.total ?? 0;
    const count = i?.count ?? 0;
    const columns: DrillColumn[] =
      key === 'maintenance'
        ? [...this.assetColumns.filter((c) => c.key !== 'type'), { key: 'due', label: 'Due' }]
        : [...this.assetColumns, { key: 'custodian', label: 'Custodian' }, { key: 'docs', label: 'Documents', num: true }];
    this.openAssetList(
      {
        title: this.capitalize(i?.label ?? ''),
        subtitle: key === 'maintenance' ? `Next maintenance or open work order due within ${this.dueDays} days (overdue included) · ${this.scope}` : this.scope,
        stats: [{ label: 'Assets', value: count }, { label: 'Of portfolio', value: `${pct(count, total)}%` }],
        tableTitle: 'Assets', empty: 'No data available',
        actions: [{ label: this.insight === key ? 'Clear table filter' : 'Show in table', run: () => this.openInsight(key) }],
      },
      INSIGHT_API[key],
      this.query,
      columns,
    );
  }

  openSite(s: SiteMapRow): void {
    const on = this.site === s.siteId;
    const fmt = (iso: string | null) => (iso ? new Date(iso).toLocaleString() : '-');
    this.drill = {
      title: s.name, subtitle: `Site · last ${KPI_DAYS} days${this.type ? ` · ${this.type}` : ''}`,
      stats: [
        { label: 'Assets', value: s.totalAssets }, { label: 'Online', value: `${s.onlinePercent}%`, color: HEALTH_COLORS.Healthy },
        { label: 'Location Updates', value: s.updates ?? '-' }, { label: 'Tags Moved', value: s.tags.length },
      ],
      tableTitle: 'Location updates per tag',
      columns: [
        { key: 'tag', label: 'Tag ID' }, { key: 'count', label: 'Updates', num: true }, { key: 'at', label: 'Last Moved' },
        { key: 'from', label: 'From Gateway' }, { key: 'to', label: 'To Gateway' }, { key: 'pos', label: 'Last Position' },
      ],
      rows: [...s.tags].sort((a, b) => b.count - a.count).map((t) => ({
        cells: {
          tag: t.tagId, count: t.count, at: fmt(t.lastChangedAt), from: t.lastFromGatewayId ?? '-', to: t.lastToGatewayId ?? '-',
          pos: point(t.lastToLatitude, t.lastToLongitude)?.map((v) => v.toFixed(5)).join(', ') ?? '-',
        },
      })),
      empty: s.updates === null ? (s.siteId === 'unassigned' ? 'Assets without a site have no location updates.' : 'Loading location updates…') : `No location updates in the last ${KPI_DAYS} days.`,
      actions: [{ label: on ? 'Clear site filter' : `Filter dashboard to ${s.name}`, run: () => this.pickSite(s.siteId) }],
    };
  }

  /**
   * An age band: count and share from the dashboard response; its assets from GET api/asset-dashboard/aging (Asset service, today's ages),
   * narrowed to the Site, Category and Status filters (that list has no asset type).
   */
  openAge(i: number): void {
    const b = this.aging?.bars[i];
    if (!b) return;
    const shown: Drill = {
      title: `${b.band} Assets (${b.label})`, subtitle: `Asset lifecycle aging, from purchase date · ${this.scope}`,
      stats: [{ label: 'Assets', value: b.count, color: b.color }, { label: 'Of dated assets', value: `${b.pct}%` }],
      columns: [
        { key: 'tag', label: 'Asset Tag' }, { key: 'name', label: 'Asset Name' }, { key: 'category', label: 'Category' }, { key: 'site', label: 'Site' },
        { key: 'status', label: 'Status' }, { key: 'purchased', label: 'Purchased' }, { key: 'age', label: 'Age (yrs)', num: true },
      ],
      rows: [],
      empty: 'Loading assets…',
    };
    this.drill = shown;
    const fill = (aging: AssetAging | null) => {
      if (this.drill !== shown) return;
      if (!aging) {
        this.drill = { ...shown, empty: 'Could not load the assets.' };
        return;
      }
      const siteName = this.site ? this.siteName(this.site) : '';
      const eq = (v: string | null, f: string) => !f || this.same(v, f);
      const assets = (aging.bands.find((x) => this.same(x.band, b.band))?.assets ?? []).filter(
        (a) => eq(a.siteName, siteName) && eq(a.category, this.category) && eq(a.assetStatus, this.status),
      );
      this.drill = {
        ...shown,
        tableTitle: this.type ? 'Assets (asset type not applied to this list)' : undefined,
        rows: assets.map((a) => ({
          cells: {
            tag: a.assetTag ?? a.assetRegistrationId, name: a.assetName ?? '-', category: a.category ?? '-', site: a.siteName ?? '-',
            status: a.assetStatus ?? '-', purchased: this.fmtDate(a.purchaseDate), age: a.ageYears,
          },
          open: () => {
            this.showQuick(a.assetRegistrationId);
            return { title: `${a.assetTag ?? a.assetRegistrationId} · ${a.assetName ?? ''}`, subtitle: 'Shown in Asset Quick View' };
          },
        })),
        empty: 'No assets in this band.',
      };
    };
    if (this.agingAssets) {
      fill(this.agingAssets);
      return;
    }
    this.dashboardApi
      .getAging()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.agingAssets = res;
          fill(res);
        },
        error: () => fill(null),
      });
  }

  private capitalize(v: string): string {
    return v.charAt(0).toUpperCase() + v.slice(1);
  }

  // ===== Navigation, export =====

  go(path: string): void {
    this.router.navigate([path]);
  }

  /** Opens the asset's detail page in the Assets app. */
  openDetails(a: QuickViewAsset): void {
    this.router.navigate(['/assets/overview'], { queryParams: { id: a.registrationId, tag: a.tag } });
  }

  /** Export Report: GET api/dashboards/asset-overview/export (the dashboard and its assets as an Excel file) for the filters. */
  exportReport(): void {
    if (this.exporting) return;
    this.exporting = true;
    this.api
      .export(this.query)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.exporting = false;
          saveBlob(res, `asset-overview-${this.query.asOf ?? isoDate(this.today)}.xlsx`);
        },
        error: () => {
          this.exporting = false;
          alert('Could not export the report.');
        },
      });
  }

  // ===== Formatting =====

  /** "Nov 18, 2026" from an ISO date or date-time. */
  fmtDate(iso: string): string {
    return `${MONTHS[Number(iso.slice(5, 7)) - 1]} ${Number(iso.slice(8, 10))}, ${iso.slice(0, 4)}`;
  }

  stClass(s: string): string {
    return 'st--' + s.toLowerCase().replace(/ /g, '-');
  }

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuOpen = '';
    this.asOfOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.closeMenus();
  }
}
