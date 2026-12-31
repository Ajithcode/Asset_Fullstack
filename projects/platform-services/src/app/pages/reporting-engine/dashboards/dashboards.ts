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
import { ReportWidget } from '../report-widget';
import { EngineTab, REPORTING_CRUMBS, SpsEngineTabs } from '../reporting-common';
import { ApiDesign, ApiKpiValue, ApiSettings, ApiWidgetData, ReportingStore, day, when } from '../reporting-store';
import {
  ALERTS, ALERT_CATEGORIES, ATTENDANCE, AlertItem, CACHE_OPTIONS, DASHBOARDS, Dashboard, HEADLINE, KPI_DEFS, KpiDef, MODULES, Permission, REFRESH_INTERVALS,
  ROLES, ROLE_DEFAULTS, SITES_INFO, UTILIZATION, Visibility, WIDGETS, WORK_ORDER_STATUS, WidgetDef, WidgetKey
} from './dashboards.data';

interface DashboardForm { name: string; module: string; visibility: Visibility; widgets: string[]; }
interface KpiForm {
  name: string; module: string; current: number | null; target: number | null; unit: string; higherIsBetter: boolean;
  /** With a server the current value comes from a report's total, as a share of another's when chosen */
  report: string; measure: string; ofReport: string; shared: boolean;
}
interface RefreshForm { interval: string; cache: string; realtime: boolean; refreshOnOpen: boolean; }

/* What the server answers */
type ApiWidget = { key: string; libraryCode?: string | null; title?: string | null } & Record<string, unknown>;
interface ApiDashboard { dashboard: { id: string; code: string; name: string; kind: string; module: string | null; widgets: ApiWidget[]; owner: string | null; visibility: string; updatedAt: string | null; revision: number }; canEdit: boolean }
interface ApiDashboardData { dashboard: ApiDashboard['dashboard']; widgets: ApiWidgetData[]; generatedAt: string }
interface ApiLibraryWidget { code: string; name: string; description: string | null; module: string | null; label: string }
interface ApiKpi { id: string; code: string; name: string; kind: string; module: string | null; comparison: string }
interface ApiAccess { visibility: string; canChange: boolean; roles: { role: string; permission: Permission }[] }

/** A KPI as the tables show it */
interface KpiLine { key: string; name: string; module: string; current: string; target: string; status: string; met: boolean | null; note?: string; id?: string; removable: boolean }

const OVERVIEW = 'STD-DSH-003';
const REFRESH_SECONDS: Record<string, number> = { Manual: 0, 'Every 1 minute': 60, 'Every 5 minutes': 300, 'Every 15 minutes': 900, 'Every hour': 3600 };
const CACHE_SECONDS: Record<string, number> = { 'No cache': 0, '1 minute': 60, '5 minutes': 300, '15 minutes': 900 };
/** The choice for a number of seconds, also for one set outside this page */
const choice = (all: Record<string, number>, seconds: number, every: string): string => Object.keys(all).find((k) => all[k] === seconds) ?? `${every}${seconds} seconds`;
const secondsOf = (all: Record<string, number>, label: string): number => all[label] ?? parseInt(label.replace(/\D+/, ''), 10);

const blankRefresh = (): RefreshForm => ({ interval: 'Every 5 minutes', cache: '1 minute', realtime: true, refreshOnOpen: true });
const blankKpi = (): KpiForm => ({ name: '', module: 'Assets', current: null, target: null, unit: '%', higherIsBetter: true, report: '', measure: '', ofReport: '', shared: true });
const defaultAccess = (dashboards: Dashboard[]): Record<string, Record<string, Permission>> =>
  Object.fromEntries(dashboards.map((d) => [d.id, { ...ROLE_DEFAULTS }]));

@Component({
  selector: 'sps-reporting-dashboards',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart, DonutChart, ReportWidget],
  templateUrl: './dashboards.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './dashboards.css']
})
export class DashboardsPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(ReportingStore);
  protected readonly api = this.store.api;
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
  protected readonly modules = signal<string[]>(this.api ? [] : MODULES);
  protected readonly widgetDefs = signal<WidgetDef[]>(this.api ? [] : WIDGETS);
  protected readonly roles = signal<string[]>(this.api ? [] : ROLES);
  protected readonly permissions: Permission[] = ['None', 'View', 'Edit'];
  protected readonly visibilities: Visibility[] = ['Private', 'Team', 'Public'];
  protected readonly intervals = signal(REFRESH_INTERVALS);
  protected readonly cacheOptions = signal(CACHE_OPTIONS);
  protected readonly utilization: ChartSlice[] = UTILIZATION;
  protected readonly attendance: ChartSlice[] = ATTENDANCE;
  protected readonly num = num;

  readonly tab = signal('dashboards');
  readonly moduleFilter = signal('');

  // ===== Widget data =====
  readonly alerts = signal<AlertItem[]>(this.api ? [] : ALERTS.map((a) => ({ ...a })));
  readonly kpiDefs = signal<KpiDef[]>(this.api ? [] : KPI_DEFS.map((k) => ({ ...k })));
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
    if (!this.api) return;

    this.store.read<{ modules: string[] }>('options', 'dashboards/options', (o) => this.modules.set(o.modules.filter((m) => m !== 'All Modules')));
    this.store.read<ApiLibraryWidget[]>('widgets', 'widgets', (rows) => this.widgetDefs.set(rows.map((w) => ({
      key: w.code, title: w.name, type: /\(([^()]*)\)$/.exec(w.label)?.[1] ?? '', module: w.module ?? 'All', description: w.description ?? ''
    }))));
    this.readDashboards(true);
    this.readKpis();
    this.store.read<ApiSettings>('settings', 'settings', (s) => this.fillRefresh(s));
    effect(() => {
      const module = this.moduleFilter();
      untracked(() => this.readCards(module));
    });
    // Auto refresh, while the dashboard is being looked at
    effect((onCleanup) => {
      const seconds = this.refreshSeconds();
      if (!seconds || this.tab() !== 'dashboards' || !this.current()) return;
      const timer = setInterval(() => { if (!document.hidden) { this.readData(false); untracked(() => this.readCards(this.moduleFilter())); } }, seconds * 1000);
      onCleanup(() => clearInterval(timer));
    });
    // The Access & Sharing grid of the chosen dashboard
    effect(() => {
      const id = this.accessDashboard();
      if (this.tab() === 'access' && id) untracked(() => this.readAccess(id));
    });
  }

  // ===== With a server: the open dashboard, its figures, and what the tabs list =====
  /** Id of the dashboard on the Dashboards tab */
  readonly current = signal('');
  readonly data = signal<ApiDashboardData | null>(null);
  private readonly cards = signal<ApiKpiValue[]>([]);
  private readonly kpiList = signal<ApiKpi[]>([]);
  private readonly kpiValues = signal<Record<string, ApiKpiValue>>({});
  private full: Record<string, ApiDashboard> = {};
  private readonly refreshSeconds = signal(0);
  private refreshOnOpen = true;
  readonly canEditRefresh = signal(!this.api);
  readonly canShare = signal(!this.api);

  /** The open dashboard's widgets, of the chosen module (those of no module always show) */
  readonly shownWidgets = computed(() => {
    const [d, m] = [this.data(), this.moduleFilter()];
    if (!d) return [];
    const moduleOf = (key: string) => this.widgetDefs().find((w) => w.key === d.dashboard.widgets.find((x) => x.key === key)?.libraryCode)?.module ?? 'All';
    return d.widgets.filter((w) => !m || ['All', m].includes(moduleOf(w.key)));
  });

  private readDashboards(first = false): void {
    this.store.read<ApiDashboard[]>('dashboards', 'dashboards', (rows) => {
      this.full = Object.fromEntries(rows.map((r) => [r.dashboard.id, r]));
      this.dashboards.set(rows.map(({ dashboard: d, canEdit }) => ({
        id: d.id, code: d.code, name: d.name, module: d.module ?? 'All Modules', widgets: d.widgets.map((w) => w.key), owner: d.kind === 'Standard' ? 'System' : d.owner ?? '—',
        visibility: d.visibility === 'Shared' ? 'Public' : (d.visibility as Visibility), updated: day(d.updatedAt), canEdit
      })));
      if (!rows.some((r) => r.dashboard.id === this.accessDashboard())) this.accessDashboard.set((rows.find((r) => r.canEdit) ?? rows[0])?.dashboard.id ?? '');
      if (first || !rows.some((r) => r.dashboard.id === this.current())) {
        const open = rows.find((r) => r.dashboard.code === OVERVIEW) ?? rows[0];
        if (open) this.show(open.dashboard.id);
        else { this.current.set(''); this.data.set(null); }
      }
    });
  }

  /** Opens a dashboard on the Dashboards tab */
  show(id: string): void {
    this.current.set(id);
    this.data.set(null);
    this.readData(this.refreshOnOpen);
  }

  private readData(fresh: boolean): void {
    const id = untracked(this.current);
    if (!id) return;
    this.store.read<ApiDashboardData>('data', `dashboards/${id}/data`, (d) => { this.data.set(d); this.lastRefreshed.set(when(d.generatedAt)); }, { fresh });
  }

  private readCards(module: string): void {
    this.store.read<{ cards: ApiKpiValue[] }>('cards', 'dashboards/summary', (s) => this.cards.set(s.cards), module ? { module } : {});
  }

  private readKpis(): void {
    this.store.read<ApiKpi[]>('kpis', 'kpis', (rows) => this.kpiList.set(rows));
    this.store.read<{ kpis: ApiKpiValue[] }>('kpiValues', 'kpis/values', (v) => this.kpiValues.set(Object.fromEntries(v.kpis.map((k) => [k.code, k]))));
  }

  private readAccess(id: string): void {
    this.canShare.set(false);
    this.store.read<ApiAccess>('access', `dashboards/${id}/access`, (a) => this.fillAccess(id, a));
  }

  private fillAccess(id: string, a: ApiAccess): void {
    this.access = { [id]: Object.fromEntries(a.roles.map((r) => [r.role, r.permission])) };
    this.savedAccess = structuredClone(this.access);
    this.roles.set(a.roles.map((r) => r.role));
    this.canShare.set(a.canChange);
  }

  private fillRefresh({ settings: s, canEdit }: ApiSettings): void {
    const [interval, cache] = [choice(REFRESH_SECONDS, s.refreshSeconds, 'Every '), choice(CACHE_SECONDS, s.cacheSeconds, '')];
    if (!this.intervals().includes(interval)) this.intervals.update((all) => [...all, interval]);
    if (!this.cacheOptions().includes(cache)) this.cacheOptions.update((all) => [...all, cache]);
    this.refresh = { interval, cache, realtime: false, refreshOnOpen: s.refreshOnOpen };
    this.savedRefresh = { ...this.refresh };
    this.refreshOnOpen = s.refreshOnOpen;
    this.refreshSeconds.set(s.refreshSeconds);
    this.canEditRefresh.set(canEdit);
  }

  none(key: string, text: string): string {
    return this.store.emptyText(key, text);
  }

  readonly kpiRows = computed<KpiLine[]>(() => {
    const m = this.moduleFilter();
    if (this.api) {
      return this.kpiList().filter((k) => !m || k.module === m).map((k) => {
        const v = this.kpiValues()[k.code];
        return {
          key: k.code, name: k.name, module: k.module ?? 'All', current: !v || v.error ? '—' : v.display, target: v?.targetDisplay ?? '—', status: v?.error ? 'No Data' : v?.status ?? '—',
          met: v?.status === 'On Track' ? true : v?.status === 'Off Track' ? false : null, note: v?.error ?? undefined, id: k.id, removable: k.kind !== 'Standard'
        };
      });
    }
    return this.kpiDefs().filter((k) => !m || k.module === m).map((k) => {
      const met = k.higherIsBetter ? k.current >= k.target : k.current <= k.target;
      return { key: k.name, name: k.name, module: k.module, current: `${k.current}${k.unit}`, target: `${k.higherIsBetter ? '≥' : '≤'} ${k.target}${k.unit}`, status: met ? 'On Target' : 'Off Target', met, removable: true };
    });
  });
  readonly widgetKpis = computed(() => this.kpiRows().slice(0, 5));

  readonly kpis = computed<Kpi[]>(() => (this.api ? this.apiCards() : this.mockCards()));
  private readonly apiCards = computed<Kpi[]>(() => {
    const icons = [Layers, UsersRound, ClipboardCheck, CalendarCheck, TriangleAlert];
    return this.cards().map((c, i) => {
      const lower = this.kpiList().find((k) => k.code === c.code)?.comparison === 'lte' || /open|overdue|alert/i.test(c.name);
      const trend = c.trendPercent;
      return {
        label: c.name, value: c.error ? '—' : c.display, icon: icons[i % icons.length]!, tone: 'white' as const,
        ...(trend ? { delta: `${trend > 0 ? '+' : ''}${trend}%`, deltaGood: trend > 0 !== lower, deltaNote: `in ${c.trendDays} days` } : {})
      };
    });
  });
  private readonly mockCards = computed<Kpi[]>(() => [
    { label: 'Total Assets', value: num(HEADLINE.totalAssets), icon: Layers, tone: 'white', delta: HEADLINE.totalAssetsDelta, deltaGood: true },
    { label: 'Registered People', value: num(HEADLINE.people), icon: UsersRound, tone: 'white', delta: HEADLINE.peopleDelta, deltaGood: true },
    { label: 'Open Work Orders', value: num(this.openWorkOrders), icon: ClipboardCheck, tone: 'white', delta: HEADLINE.workOrdersDelta, deltaGood: false },
    { label: 'Scheduled Inspections', value: num(HEADLINE.inspections), icon: CalendarCheck, tone: 'white', delta: HEADLINE.inspectionsDelta, deltaGood: true },
    { label: 'Active Alerts', value: num(this.siteAlerts().length), icon: TriangleAlert, tone: 'white', delta: HEADLINE.alertsDelta, deltaGood: false }
  ]);

  /** Widgets shown for the selected module ("All" widgets always show) */
  readonly visibleWidgets = computed(() => {
    const m = this.moduleFilter();
    return new Set<string>(WIDGETS.filter((w) => !m || w.module === 'All' || w.module === m).map((w) => w.key));
  });

  // ===== Dashboards (My Dashboards / builder / create drawer) =====
  readonly dashboards = signal<Dashboard[]>(this.api ? [] : DASHBOARDS.map((d) => ({ ...d, widgets: [...d.widgets] })));
  readonly dashSearch = signal('');
  readonly dashRows = computed(() => {
    const q = this.dashSearch().trim().toLowerCase();
    const m = this.api ? this.moduleFilter() : '';
    return this.dashboards().filter((d) => (!m || d.module === m) && (!q || `${d.name} ${d.module} ${d.owner}`.toLowerCase().includes(q)));
  });

  readonly drawerOpen = signal(false);
  readonly submitted = signal(false);
  form: DashboardForm = this.blankForm();

  // Builder canvas
  readonly canvas = signal<string[]>(this.api ? [] : ['utilization', 'workOrders']);
  /** The dashboard being changed in the builder (api); null for a new one */
  readonly editing = signal<Dashboard | null>(null);
  /** Widgets of the dashboard being changed, by their key on the canvas: sent back as they are */
  private own: Record<string, ApiWidget> = {};
  readonly previews = signal<Record<string, ApiWidgetData>>({});
  readonly confirmDelete = signal<string | null>(null);
  builderName = '';
  readonly builderSubmitted = signal(false);

  // KPI library
  readonly kpiOpen = signal(false);
  readonly kpiSubmitted = signal(false);
  kpiForm: KpiForm = blankKpi();
  /** Reports with a total, to make a KPI of (api) */
  readonly kpiReports = signal<{ code: string; name: string; measures: { key: string; label: string }[] }[]>([]);

  // Access & sharing
  readonly accessDashboard = signal(this.api ? '' : 'DSH-001');
  access: Record<string, Record<string, Permission>> = this.api ? {} : defaultAccess(DASHBOARDS);
  private savedAccess = structuredClone(this.access);

  // Refresh settings
  refresh: RefreshForm = blankRefresh();
  private savedRefresh: RefreshForm = blankRefresh();
  readonly lastRefreshed = signal(this.api ? '—' : '27 Nov 2026, 16:30');

  widget(key: string): WidgetDef {
    return this.widgetDefs().find((w) => w.key === key) ?? { key, title: this.own[key]?.title ?? 'Widget', type: '', module: 'All', description: '' };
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
    if (this.api) { this.readData(true); this.readCards(this.moduleFilter()); this.readKpis(); return; }
    this.lastRefreshed.set(`${dateLabel()}, ${new Date().toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`);
    this.toast.show('Dashboard data refreshed');
  }

  // ----- create dashboard drawer -----
  private blankForm(): DashboardForm {
    return { name: '', module: this.moduleFilter() || 'All Modules', visibility: 'Team', widgets: this.api ? [] : ['utilization', 'workOrders', 'kpis'] };
  }

  openCreate(): void {
    this.form = this.blankForm();
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  toggleFormWidget(key: string): void {
    this.form.widgets = this.form.widgets.includes(key) ? this.form.widgets.filter((k) => k !== key) : [...this.form.widgets, key];
  }

  saveDashboard(): void {
    this.submitted.set(true);
    if (!this.form.name.trim() || !this.form.module || !this.form.widgets.length) return;
    if (this.api) {
      const f = this.form;
      this.create({ name: f.name.trim(), module: f.module, visibility: f.visibility, libraryWidgets: f.widgets }, () => this.drawerOpen.set(false));
      return;
    }
    this.addDashboard(this.form.name.trim(), this.form.module, this.form.widgets, this.form.visibility);
    this.drawerOpen.set(false);
  }

  cancelCreate(): void {
    this.form = this.blankForm();
    this.submitted.set(false);
    this.drawerOpen.set(false);
  }

  /** Saves a new dashboard on the server and opens it */
  private create(body: unknown, done: () => void): void {
    this.store.save(this.store.post<ApiDashboard>('dashboards', body), ({ dashboard: d }) => {
      done();
      this.toast.show(`Dashboard created: ${d.name}`);
      this.readDashboards();
      this.show(d.id);
      this.tab.set('dashboards');
    });
  }

  private addDashboard(name: string, module: string, widgets: string[], visibility: Visibility): void {
    const id = nextId(this.dashboards().map((d) => d.id), 'DSH-', 3);
    this.dashboards.update((list) => [{ id, name, module, widgets: [...widgets], owner: 'Demo Admin', visibility, updated: dateLabel() }, ...list]);
    this.access = { ...this.access, [id]: { ...ROLE_DEFAULTS } };
    this.savedAccess = structuredClone(this.access);
    this.toast.show(`Dashboard created: ${name}`);
  }

  // ----- my dashboards -----
  openDashboard(d: Dashboard): void {
    if (this.api) { this.moduleFilter.set(''); this.show(d.id); this.tab.set('dashboards'); return; }
    this.moduleFilter.set(MODULES.includes(d.module) ? d.module : '');
    this.tab.set('dashboards');
    this.toast.show(`Opened ${d.name}`);
  }

  /** A private copy of the dashboard, with its widgets (api mode) */
  copyDashboard(d: Dashboard): void {
    this.store.save(this.store.post(`dashboards/${encodeURIComponent(d.id)}/copy`, { name: `${d.name} (Copy)`.slice(0, 120) }), () => this.toast.show(`Copy created: ${d.name} (Copy)`), () => this.readDashboards());
  }

  removeDashboard(d: Dashboard): void {
    if (this.api) {
      if (this.confirmDelete() !== d.id) { this.confirmDelete.set(d.id); return; }
      this.confirmDelete.set(null);
      this.store.save(this.store.remove(`dashboards/${d.id}`), () => {
        this.toast.show(`${d.name} deleted`);
        if (this.editing()?.id === d.id) this.clearBuilder();
      }, () => this.readDashboards());
      return;
    }
    this.dashboards.update((list) => list.filter((x) => x.id !== d.id));
    this.toast.show(`${d.name} deleted`);
  }

  exportDashboards(): void {
    downloadCsv('dashboards', ['ID', 'Name', 'Module', 'Widgets', 'Owner', 'Visibility', 'Updated'],
      this.dashRows().map((d) => [d.code ?? d.id, d.name, d.module, d.widgets.length, d.owner, d.visibility, d.updated]));
  }

  // ----- builder -----
  /** Loads a dashboard into the builder: its name, and which widgets in which order */
  editDashboard(d: Dashboard): void {
    const saved = this.full[d.id];
    if (!saved) return;
    this.clearBuilder();
    this.editing.set(d);
    this.builderName = d.name;
    for (const w of saved.dashboard.widgets) {
      const key = w.libraryCode && !this.own[w.libraryCode] ? w.libraryCode : `own:${w.key}`;
      this.own[key] = w;
      this.canvas.update((list) => [...list, key]);
    }
    this.store.read<ApiDashboardData>('canvas', `dashboards/${d.id}/data`, (data) =>
      this.previews.update((all) => ({ ...all, ...Object.fromEntries(Object.entries(this.own).flatMap(([key, w]) => data.widgets.filter((x) => x.key === w.key).map((x) => [key, x]))) })));
    this.tab.set('builder');
  }

  clearBuilder(): void {
    this.canvas.set([]);
    if (!this.api) return;
    this.own = {};
    this.previews.set({});
    this.editing.set(null);
    this.builderName = '';
    this.builderSubmitted.set(false);
  }

  addToCanvas(key: string): void {
    if (this.canvas().includes(key)) {
      this.toast.show('Widget is already on the canvas');
      return;
    }
    this.canvas.update((list) => [...list, key]);
    if (this.api && !this.previews()[key]) {
      this.store.read<ApiWidgetData>(`preview:${key}`, `widgets/${key}/data`, (w) => this.previews.update((all) => ({ ...all, [key]: w })));
    }
    this.toast.show(`${this.widget(key).title} added to the builder`);
  }

  removeFromCanvas(key: string): void {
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
    if (this.api) {
      const widgets = this.canvas().map((key) => this.own[key] ?? { libraryCode: key });
      const [name, d] = [this.builderName.trim(), this.editing()];
      if (!d) { this.create({ name, module: 'All Modules', visibility: 'Private', widgets, arrange: true }, () => this.clearBuilder()); return; }
      // Sizes and places stay unless widgets were added, removed or moved
      const same = widgets.map((w) => (w as ApiWidget).key).join() === d.widgets.join();
      this.store.save(this.store.put<ApiDashboard>(`dashboards/${d.id}`, { name, widgets, arrange: !same, revision: this.full[d.id]?.dashboard.revision }), () => {
        this.clearBuilder();
        this.toast.show(`Dashboard saved: ${name}`);
        this.readDashboards();
        this.show(d.id);
        this.tab.set('dashboards');
      });
      return;
    }
    this.addDashboard(this.builderName.trim(), 'All Modules', this.canvas(), 'Private');
    this.builderName = '';
    this.builderSubmitted.set(false);
  }

  // ----- KPI library -----
  openKpi(): void {
    this.kpiOpen.set(true);
    if (!this.api || this.kpiReports().length) return;
    this.store.read<{ report: ApiDesign; canRun: boolean }[]>('kpiReports', 'reports', (rows) => this.kpiReports.set(rows.filter((r) => r.canRun && r.report.measures.length)
      .map(({ report: r }) => ({ code: r.code, name: r.name, measures: r.measures.map((m) => ({ key: m.key ?? 'count', label: m.label ?? m.function })) }))));
  }

  measuresOf(code: string): { key: string; label: string }[] {
    return this.kpiReports().find((r) => r.code === code)?.measures ?? [];
  }

  saveKpi(): void {
    this.kpiSubmitted.set(true);
    const f = this.kpiForm;
    if (this.api) {
      if (!f.name.trim() || !f.report || f.target === null) return;
      this.store.save(this.store.post('kpis', {
        name: f.name.trim(), module: f.module || null, reportCode: f.report, measure: f.measure || null, ofReportCode: f.ofReport || null, target: f.target,
        format: f.ofReport ? 'Percent' : 'Number', unit: f.ofReport ? '%' : f.unit.trim(), decimals: f.ofReport || f.unit ? 1 : 0, comparison: f.higherIsBetter ? 'gte' : 'lte', visibility: f.shared ? 'Shared' : 'Private'
      }), () => { this.toast.show(`KPI added: ${f.name.trim()}`); this.cancelKpi(); this.readKpis(); });
      return;
    }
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

  removeKpi(name: string, id?: string): void {
    if (this.api) {
      if (this.confirmDelete() !== id) { this.confirmDelete.set(id ?? null); return; }
      this.confirmDelete.set(null);
      this.store.save(this.store.remove(`kpis/${id}`), () => this.toast.show(`KPI removed: ${name}`), () => this.readKpis());
      return;
    }
    this.kpiDefs.update((list) => list.filter((k) => k.name !== name));
    this.toast.show(`KPI removed: ${name}`);
  }

  // ----- access & sharing -----
  saveAccess(): void {
    if (this.api) {
      const id = this.accessDashboard();
      const name = this.dashboards().find((x) => x.id === id)?.name ?? id;
      this.store.save(this.store.put<ApiAccess>(`dashboards/${id}/access`, { roles: Object.entries(this.access[id] ?? {}).map(([role, permission]) => ({ role, permission })) }), (a) => {
        this.fillAccess(id, a);
        this.toast.show(`Sharing saved for ${name}`);
        this.readDashboards();
      });
      return;
    }
    this.savedAccess = structuredClone(this.access);
    const d = this.dashboards().find((x) => x.id === this.accessDashboard());
    this.toast.show(`Sharing saved for ${d?.name ?? this.accessDashboard()}`);
  }

  cancelAccess(): void {
    this.access = structuredClone(this.savedAccess);
  }

  // ----- refresh settings -----
  saveRefresh(): void {
    if (this.api) {
      const r = this.refresh;
      this.store.save(this.store.put<ApiSettings>('settings', {
        refreshSeconds: secondsOf(REFRESH_SECONDS, r.interval), cacheSeconds: secondsOf(CACHE_SECONDS, r.cache), refreshOnOpen: r.refreshOnOpen
      }), (s) => { this.fillRefresh(s); this.toast.show(`Refresh settings saved (${this.refresh.interval.toLowerCase()})`); });
      return;
    }
    this.savedRefresh = { ...this.refresh };
    this.toast.show(`Refresh settings saved (${this.refresh.interval.toLowerCase()})`);
  }

  cancelRefresh(): void {
    this.refresh = { ...this.savedRefresh };
  }
}
