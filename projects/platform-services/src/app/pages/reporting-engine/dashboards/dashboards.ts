import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Bell, CalendarCheck, ChartColumn, ChartNoAxesColumn, CircleCheck, CircleX, ClipboardCheck, Download, Gauge, LayoutDashboard, Layers, LucideAngularModule,
  MapPin, Plus, RefreshCw, Search, Settings, Target, Trash2, TriangleAlert, UsersRound, X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import {
  CartesianChart, ChartSeries, ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, Toast, dateLabel, downloadCsv, nextId, num, sumBy
} from '../../../kit';
import { EngineTab, REPORTING_CRUMBS, SpsEngineTabs } from '../reporting-common';
import {
  ALERTS, ALERT_CATEGORIES, ATTENDANCE, AlertItem, CACHE_OPTIONS, DASHBOARDS, Dashboard, HEADLINE, KPI_DEFS, KpiDef, MODULES, Permission, REFRESH_INTERVALS,
  ROLES, ROLE_DEFAULTS, SITES_INFO, UTILIZATION, Visibility, WIDGETS, WORK_ORDER_STATUS, WidgetDef, WidgetKey
} from './dashboards.data';

interface DashboardForm { name: string; module: string; visibility: Visibility; widgets: WidgetKey[]; }
interface KpiForm { name: string; module: string; current: number | null; target: number | null; unit: string; higherIsBetter: boolean; }
interface RefreshForm { interval: string; cache: string; realtime: boolean; refreshOnOpen: boolean; }

const blankRefresh = (): RefreshForm => ({ interval: 'Every 5 minutes', cache: '1 minute', realtime: true, refreshOnOpen: true });
const blankKpi = (): KpiForm => ({ name: '', module: 'Assets', current: null, target: null, unit: '%', higherIsBetter: true });
const defaultAccess = (dashboards: Dashboard[]): Record<string, Record<string, Permission>> =>
  Object.fromEntries(dashboards.map((d) => [d.id, { ...ROLE_DEFAULTS }]));

@Component({
  selector: 'sps-reporting-dashboards',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart, DonutChart],
  templateUrl: './dashboards.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './dashboards.css']
})
export class DashboardsPage {
  private readonly toast = inject(Toast);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header (by alert raised time) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly icons = {
    Plus, ChartNoAxesColumn, ChartColumn, UsersRound, Bell, Target, MapPin, CircleCheck, CircleX, X, Search, Download, Trash2, LayoutDashboard, RefreshCw
  };
  protected readonly pageIcon = ChartColumn;
  protected readonly crumbs = [...REPORTING_CRUMBS, { label: 'Dashboards' }];
  protected readonly tabs: EngineTab[] = [
    { key: 'dashboards', label: 'Dashboards', icon: ChartColumn },
    { key: 'mine', label: 'My Dashboards', icon: LayoutDashboard },
    { key: 'builder', label: 'Dashboard Builder', icon: CalendarCheck },
    { key: 'widgets', label: 'Widget Library', icon: Layers },
    { key: 'kpis', label: 'KPI Library', icon: Gauge },
    { key: 'access', label: 'Access & Sharing', icon: UsersRound },
    { key: 'refresh', label: 'Refresh Settings', icon: Settings }
  ];
  protected readonly modules = MODULES;
  protected readonly widgetDefs = WIDGETS;
  protected readonly roles = ROLES;
  protected readonly permissions: Permission[] = ['None', 'View', 'Edit'];
  protected readonly visibilities: Visibility[] = ['Private', 'Team', 'Public'];
  protected readonly intervals = REFRESH_INTERVALS;
  protected readonly cacheOptions = CACHE_OPTIONS;
  protected readonly utilization: ChartSlice[] = UTILIZATION;
  protected readonly attendance: ChartSlice[] = ATTENDANCE;
  protected readonly num = num;

  readonly tab = signal('dashboards');
  readonly moduleFilter = signal('');

  // ===== Widget data =====
  readonly alerts = signal<AlertItem[]>(ALERTS.map((a) => ({ ...a })));
  readonly kpiDefs = signal<KpiDef[]>(KPI_DEFS.map((k) => ({ ...k })));
  /** Map pins / list of the header site (all four for All Sites) */
  get sites() {
    return SITES_INFO.filter((s) => this.siteScope.matches(s.name));
  }
  readonly selectedSite = signal<string | null>(null);
  /** Open alerts at the header site, raised in the header date range */
  readonly siteAlerts = computed(() => this.dateScope.filter(this.siteScope.filter(this.alerts(), (a) => a.site), (a) => a.raised));
  readonly drillCategory = signal<string | null>(null);

  readonly openWorkOrders = sumBy(WORK_ORDER_STATUS.filter((s) => s.name !== 'Completed'), (s) => s.value);
  readonly woLabels = WORK_ORDER_STATUS.map((s) => s.name);
  // One stacked series per status so each column keeps its own colour
  readonly woSeries: ChartSeries[] = WORK_ORDER_STATUS.map((s, i) => ({
    name: s.name, values: WORK_ORDER_STATUS.map((_, k) => (k === i ? s.value : 0)), color: s.color, type: 'bar'
  }));

  readonly alertBars = computed(() => {
    const list = this.siteAlerts();
    return ALERT_CATEGORIES.map((c) => ({ ...c, count: list.filter((a) => a.category === c.name).length }));
  });
  readonly alertMax = computed(() => Math.max(10, ...this.alertBars().map((b) => b.count)));
  readonly alertTicks = computed(() => Array.from({ length: 6 }, (_, i) => Math.round((this.alertMax() / 5) * i)));
  readonly drillAlerts = computed(() => this.siteAlerts().filter((a) => a.category === this.drillCategory()));

  constructor() {
    // A pin of another site is no longer selected when the header site changes
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        const pin = this.selectedSite();
        if (pin && !this.siteScope.matches(pin)) this.selectedSite.set(null);
      });
    });
  }

  readonly kpiRows = computed(() =>
    this.kpiDefs()
      .filter((k) => !this.moduleFilter() || k.module === this.moduleFilter())
      .map((k) => ({ ...k, met: k.higherIsBetter ? k.current >= k.target : k.current <= k.target })));
  readonly widgetKpis = computed(() => this.kpiRows().slice(0, 5));

  readonly kpis = computed<Kpi[]>(() => [
    { label: 'Total Assets', value: num(HEADLINE.totalAssets), icon: Layers, tone: 'white', delta: HEADLINE.totalAssetsDelta, deltaGood: true },
    { label: 'Registered People', value: num(HEADLINE.people), icon: UsersRound, tone: 'white', delta: HEADLINE.peopleDelta, deltaGood: true },
    { label: 'Open Work Orders', value: num(this.openWorkOrders), icon: ClipboardCheck, tone: 'white', delta: HEADLINE.workOrdersDelta, deltaGood: false },
    { label: 'Scheduled Inspections', value: num(HEADLINE.inspections), icon: CalendarCheck, tone: 'white', delta: HEADLINE.inspectionsDelta, deltaGood: true },
    { label: 'Active Alerts', value: num(this.siteAlerts().length), icon: TriangleAlert, tone: 'white', delta: HEADLINE.alertsDelta, deltaGood: false }
  ]);

  /** Widgets shown for the selected module ("All" widgets always show) */
  readonly visibleWidgets = computed(() => {
    const m = this.moduleFilter();
    return new Set(WIDGETS.filter((w) => !m || w.module === 'All' || w.module === m).map((w) => w.key));
  });

  // ===== Dashboards (My Dashboards / builder / create drawer) =====
  readonly dashboards = signal<Dashboard[]>(DASHBOARDS.map((d) => ({ ...d, widgets: [...d.widgets] })));
  readonly dashSearch = signal('');
  readonly dashRows = computed(() => {
    const q = this.dashSearch().trim().toLowerCase();
    return this.dashboards().filter((d) => !q || `${d.name} ${d.module} ${d.owner}`.toLowerCase().includes(q));
  });

  readonly drawerOpen = signal(false);
  readonly submitted = signal(false);
  form: DashboardForm = this.blankForm();

  // Builder canvas
  readonly canvas = signal<WidgetKey[]>(['utilization', 'workOrders']);
  builderName = '';
  readonly builderSubmitted = signal(false);

  // KPI library
  readonly kpiOpen = signal(false);
  readonly kpiSubmitted = signal(false);
  kpiForm: KpiForm = blankKpi();

  // Access & sharing
  readonly accessDashboard = signal('DSH-001');
  access: Record<string, Record<string, Permission>> = defaultAccess(DASHBOARDS);
  private savedAccess = structuredClone(this.access);

  // Refresh settings
  refresh: RefreshForm = blankRefresh();
  private savedRefresh: RefreshForm = blankRefresh();
  readonly lastRefreshed = signal('27 Nov 2026, 16:30');

  widget(key: WidgetKey): WidgetDef {
    return WIDGETS.find((w) => w.key === key)!;
  }

  // ----- dashboard widgets -----
  toggleDrill(category: string): void {
    this.drillCategory.set(this.drillCategory() === category ? null : category);
  }

  acknowledge(a: AlertItem): void {
    this.alerts.update((list) => list.filter((x) => x.id !== a.id));
    this.toast.show(`${a.id} acknowledged`);
  }

  selectSite(name: string): void {
    this.selectedSite.set(this.selectedSite() === name ? null : name);
  }

  refreshNow(): void {
    this.lastRefreshed.set(`${dateLabel()}, ${new Date().toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`);
    this.toast.show('Dashboard data refreshed');
  }

  // ----- create dashboard drawer -----
  private blankForm(): DashboardForm {
    return { name: '', module: this.moduleFilter() || 'All Modules', visibility: 'Team', widgets: ['utilization', 'workOrders', 'kpis'] };
  }

  openCreate(): void {
    this.form = this.blankForm();
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  toggleFormWidget(key: WidgetKey): void {
    this.form.widgets = this.form.widgets.includes(key) ? this.form.widgets.filter((k) => k !== key) : [...this.form.widgets, key];
  }

  saveDashboard(): void {
    this.submitted.set(true);
    if (!this.form.name.trim() || !this.form.module || !this.form.widgets.length) return;
    this.addDashboard(this.form.name.trim(), this.form.module, this.form.widgets, this.form.visibility);
    this.drawerOpen.set(false);
  }

  cancelCreate(): void {
    this.form = this.blankForm();
    this.submitted.set(false);
    this.drawerOpen.set(false);
  }

  private addDashboard(name: string, module: string, widgets: WidgetKey[], visibility: Visibility): void {
    const id = nextId(this.dashboards().map((d) => d.id), 'DSH-', 3);
    this.dashboards.update((list) => [{ id, name, module, widgets: [...widgets], owner: 'Demo Admin', visibility, updated: dateLabel() }, ...list]);
    this.access = { ...this.access, [id]: { ...ROLE_DEFAULTS } };
    this.savedAccess = structuredClone(this.access);
    this.toast.show(`Dashboard created: ${name}`);
  }

  // ----- my dashboards -----
  openDashboard(d: Dashboard): void {
    this.moduleFilter.set(MODULES.includes(d.module) ? d.module : '');
    this.tab.set('dashboards');
    this.toast.show(`Opened ${d.name}`);
  }

  removeDashboard(d: Dashboard): void {
    this.dashboards.update((list) => list.filter((x) => x.id !== d.id));
    this.toast.show(`${d.name} deleted`);
  }

  exportDashboards(): void {
    downloadCsv('dashboards', ['ID', 'Name', 'Module', 'Widgets', 'Owner', 'Visibility', 'Updated'],
      this.dashRows().map((d) => [d.id, d.name, d.module, d.widgets.length, d.owner, d.visibility, d.updated]));
  }

  // ----- builder -----
  addToCanvas(key: WidgetKey): void {
    if (this.canvas().includes(key)) {
      this.toast.show('Widget is already on the canvas');
      return;
    }
    this.canvas.update((list) => [...list, key]);
    this.toast.show(`${this.widget(key).title} added to the builder`);
  }

  removeFromCanvas(key: WidgetKey): void {
    this.canvas.update((list) => list.filter((k) => k !== key));
  }

  moveWidget(i: number, dir: -1 | 1): void {
    const list = [...this.canvas()];
    const j = i + dir;
    if (j < 0 || j >= list.length) return;
    [list[i], list[j]] = [list[j], list[i]];
    this.canvas.set(list);
  }

  saveBuilder(): void {
    this.builderSubmitted.set(true);
    if (!this.builderName.trim() || !this.canvas().length) return;
    this.addDashboard(this.builderName.trim(), 'All Modules', this.canvas(), 'Private');
    this.builderName = '';
    this.builderSubmitted.set(false);
  }

  // ----- KPI library -----
  saveKpi(): void {
    this.kpiSubmitted.set(true);
    const f = this.kpiForm;
    if (!f.name.trim() || f.current === null || f.target === null) return;
    this.kpiDefs.update((list) => [...list, { name: f.name.trim(), module: f.module, current: f.current ?? 0, target: f.target ?? 0, unit: f.unit, higherIsBetter: f.higherIsBetter }]);
    this.toast.show(`KPI added: ${f.name.trim()}`);
    this.cancelKpi();
  }

  cancelKpi(): void {
    this.kpiForm = blankKpi();
    this.kpiSubmitted.set(false);
    this.kpiOpen.set(false);
  }

  removeKpi(name: string): void {
    this.kpiDefs.update((list) => list.filter((k) => k.name !== name));
    this.toast.show(`KPI removed: ${name}`);
  }

  // ----- access & sharing -----
  saveAccess(): void {
    this.savedAccess = structuredClone(this.access);
    const d = this.dashboards().find((x) => x.id === this.accessDashboard());
    this.toast.show(`Sharing saved for ${d?.name ?? this.accessDashboard()}`);
  }

  cancelAccess(): void {
    this.access = structuredClone(this.savedAccess);
  }

  // ----- refresh settings -----
  saveRefresh(): void {
    this.savedRefresh = { ...this.refresh };
    this.toast.show(`Refresh settings saved (${this.refresh.interval.toLowerCase()})`);
  }

  cancelRefresh(): void {
    this.refresh = { ...this.savedRefresh };
  }
}
