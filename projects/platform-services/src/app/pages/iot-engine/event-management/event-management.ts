import { Component, OnDestroy, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Activity, Archive, BatteryLow, Bell, ChartColumn, ChartSpline, ChevronLeft, ChevronRight, CircleAlert, CircleCheck, ClipboardCheck, Clock, Cpu, Database,
  Download, EllipsisVertical, Flag, Info, Layers, LucideAngularModule, LucideIconData, Mail, MapPin, Plus, Settings, Shuffle, SlidersHorizontal,
  Thermometer, Trash2, TriangleAlert, UserCheck, Users, WifiOff, Workflow, X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, isLiveData } from 'shared-ui';
import {
  CartesianChart, ChartSeries, ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num
} from '../../../kit';
import { EngineTab, IOT_CRUMBS, IOT_ROUTES, SpsEngineTabs } from '../iot-common';
import {
  ApiCondition, ApiEvent, ApiEventOverview, ApiEventSettings, ApiPage, ApiRule, ApiTrendDay, IotStore, change, daysLabel, figure, names, rangeParams, when, withCurrent
} from '../iot-store';
import {
  CHANNELS, Channel, ESCALATION, EVENTS, EVENT_TYPES, EscalationLevel, EventIcon, EventRule, EventStatus, EventType, HEADLINE, IotEvent, LIVE_POOL, RULES,
  SEVERITIES, SITES, Severity, TREND, TREND_LABELS
} from './event-management.data';

type ConfigKey = 'types' | 'rules' | 'notifications' | 'escalation';
type FlowStage = 'trigger' | 'create' | 'notify' | 'ack' | 'decision' | 'close' | 'escalate';

interface RuleForm { name: string; type: string; threshold: string; correlation: string; correlateBy: string; correlateMinutes: number | null; }
type TrendSeverity = Exclude<Severity, 'Info'>;
interface SettingsForm { liveSeconds: number | null; dedupeMin: number | null; autoAck: boolean; autoClose: boolean; }

const PAGE_SIZE = 5;
const LIVE_CAP = 200;
const EXPORT_SIZE = 5000;
const TREND_SEVERITIES: TrendSeverity[] = ['Low', 'Medium', 'High', 'Critical'];
const ONLINE_DAYS = [7, 30, 90];
const ARCHIVE_DAYS = [365, 1095, 2555];
const EVENT_ICONS: Record<EventIcon, LucideIconData> = { temp: Thermometer, geofence: MapPin, offline: WifiOff, battery: BatteryLow, movement: Shuffle, vibration: Activity };
const SEVERITY_COLORS: Record<Severity, string> = { Critical: RA_COLORS.red, High: RA_COLORS.orange, Medium: '#facc15', Low: RA_COLORS.sky, Info: RA_COLORS.sky };

const iconOf = (type: string): EventIcon =>
  /temp|heat/i.test(type) ? 'temp' : /geofence|zone/i.test(type) ? 'geofence' : /offline|heartbeat/i.test(type) ? 'offline' : /battery/i.test(type) ? 'battery' : /mov/i.test(type) ? 'movement' : 'vibration';

function toEvent(row: ApiEvent): IotEvent {
  return {
    id: row.number, time: when(row.raisedAt), type: row.eventType ?? row.title, icon: iconOf(row.eventType ?? row.title), device: row.deviceName ?? row.deviceNumber ?? row.deviceKey ?? '—',
    asset: row.assetCode ?? '—', location: [row.siteName, row.location].filter(Boolean).join(' – ') || '—', site: row.siteName ?? '—', severity: row.severity as Severity,
    status: row.status === 'Open' ? 'Active' : row.status as EventStatus, row
  };
}
const STATUS_STAGE: Record<EventStatus, FlowStage> = { Active: 'notify', Acknowledged: 'ack', 'In Progress': 'ack', Escalated: 'escalate', Resolved: 'close' };
const blankRule = (): RuleForm => ({ name: '', type: EVENT_TYPES[0].name, threshold: '', correlation: 'Same asset, 10 min', correlateBy: '', correlateMinutes: 10 });
const blankSettings = (): SettingsForm => ({ liveSeconds: 4, dedupeMin: 5, autoAck: false, autoClose: true });

/** Counts of events per status, used to move the headline KPIs as statuses change */
function statusCounts(list: IotEvent[]): Record<EventStatus, number> {
  const c: Record<EventStatus, number> = { Active: 0, Acknowledged: 0, 'In Progress': 0, Escalated: 0, Resolved: 0 };
  list.forEach((e) => c[e.status]++);
  return c;
}
const SEED_COUNTS = statusCounts(EVENTS);

@Component({
  selector: 'sps-iot-event-management',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart, DonutChart],
  templateUrl: './event-management.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './event-management.css']
})
export class EventManagementPage implements OnDestroy {
  protected readonly store = inject(IotStore);
  protected readonly api = this.store.api;
  private readonly toast = inject(Toast);

  protected readonly icons = {
    MapPin, ChartColumn, Info, Workflow, Settings, EllipsisVertical, ChevronLeft, ChevronRight, Bell, Mail, UserCheck, Users,
    CircleCheck, CircleAlert, SlidersHorizontal, Clock, X, Plus, Trash2, Download, Archive, Shuffle, ChartSpline, Database
  };
  protected readonly pageIcon = Layers;
  protected readonly crumbs = [...IOT_CRUMBS, { label: 'Event Management' }];
  protected readonly tabs: EngineTab[] = [
    { key: 'integration', label: 'Device Integration', icon: Activity, route: IOT_ROUTES.deviceIntegration },
    { key: 'processing', label: 'Data Processing', icon: Cpu, route: IOT_ROUTES.dataProcessing },
    { key: 'events', label: 'Event Management', icon: Bell },
    { key: 'rules', label: 'Rules & Automation', icon: Shuffle },
    { key: 'stream', label: 'Stream Analytics', icon: ChartSpline },
    { key: 'storage', label: 'Data Storage', icon: Database },
    { key: 'settings', label: 'Settings', icon: Settings }
  ];
  protected readonly configItems: { key: ConfigKey; title: string; text: string; icon: LucideIconData }[] = [
    { key: 'types', title: 'Event Types', text: 'Define and manage event categories', icon: CircleAlert },
    { key: 'rules', title: 'Event Rules', text: 'Set thresholds, conditions and correlation', icon: SlidersHorizontal },
    { key: 'notifications', title: 'Notifications', text: 'Email, SMS, push and in-app alerts', icon: Bell },
    { key: 'escalation', title: 'Escalation & SLA', text: 'Define escalation levels and response SLAs', icon: Clock }
  ];
  protected readonly eventIcons = EVENT_ICONS;
  private readonly overview = signal<ApiEventOverview | null>(null);
  /** Sites to filter by: value and name */
  protected readonly sites = computed(() => {
    if (!this.api) return SITES.map((s) => ({ value: s, name: s }));
    const found = (this.overview()?.bySite ?? []).filter((s) => s.key).map((s) => ({ value: s.key!, name: s.name }));
    const chosen = this.siteFilter();
    return chosen && !found.some((s) => s.value === chosen) ? [...found, { value: chosen, name: this.siteName() || chosen }] : found;
  });
  private readonly siteName = signal('');
  protected readonly severities = SEVERITIES;
  protected readonly num = num;

  readonly tab = signal('events');

  // ===== Live events =====
  readonly events = signal<IotEvent[]>(this.api ? [] : EVENTS.map((e) => ({ ...e })));
  /** api: events matching the filters, of which `events` is the page shown */
  private readonly total = signal(0);
  readonly siteFilter = signal('');
  readonly typeFilter = signal('');
  readonly page = signal(1);
  readonly selectedId = signal(this.api ? '' : 'EVT-109872');
  /** api: the event whose resolution is asked for, its text, and the number of a work order made */
  readonly resolving = signal<string | null>(null);
  readonly resolveSubmitted = signal(false);
  resolution = '';
  reference = '';
  readonly menuFor = signal<string | null>(null);
  readonly live = signal(true);
  private liveTimer: ReturnType<typeof setInterval> | null = null;
  private liveSeq = 109873;
  private simMinutes = 14 * 60 + 32; // simulated clock continues from the design's last event (20 Nov 2026 14:32)
  readonly trendExtra = signal<Record<TrendSeverity, number>>({ Critical: 0, High: 0, Medium: 0, Low: 0 });

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header (by event time) */
  private readonly dateScope = inject(DateScopeService);
  /** Events at the header site, in the header date range */
  readonly siteEvents = computed(() => (this.api ? this.events() : this.dateScope.filter(this.siteScope.filter(this.events(), (e) => e.site), (e) => e.time)));

  readonly filtered = computed(() =>
    this.api ? this.events() : this.siteEvents().filter((e) => (!this.siteFilter() || e.site === this.siteFilter()) && (!this.typeFilter() || e.type === this.typeFilter())));
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.matching() / PAGE_SIZE)));
  readonly matching = computed(() => (this.api ? this.total() : this.filtered().length));
  readonly pageRows = computed(() => this.api ? this.events() : this.filtered().slice((this.page() - 1) * PAGE_SIZE, this.page() * PAGE_SIZE));
  readonly pageNumbers = computed(() => {
    const start = Math.max(1, Math.min(this.page() - 2, this.pageCount() - 4));
    return Array.from({ length: Math.min(5, this.pageCount()) }, (_, i) => start + i);
  });
  readonly showingFrom = computed(() => (this.matching() ? (this.page() - 1) * PAGE_SIZE + 1 : 0));
  readonly showingTo = computed(() => Math.min(this.page() * PAGE_SIZE, this.matching()));
  readonly selected = computed<IotEvent | null>(() => this.siteEvents().find((e) => e.id === this.selectedId()) ?? null);
  readonly flowStage = computed<FlowStage>(() => STATUS_STAGE[this.selected()?.status ?? 'Active']);

  readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const o = this.overview();
      const card = (label: string, value: number | undefined, icon: LucideIconData): Kpi => ({ label, value: value === undefined ? '—' : num(value), icon, tone: 'white' });
      const delta = change(o?.responseChangePercent);
      return [
        card('Total Events', o?.total, Bell), card('Active Events', o ? o.open + o.escalated : undefined, TriangleAlert), card('Acknowledged', o?.acknowledged, CircleCheck),
        card('In Progress', o?.inProgress, ClipboardCheck), card('Resolved (24h)', o?.resolved24h, Flag),
        { label: 'Avg. Response Time', value: o?.responseMinutes == null ? '—' : `${figure(o.responseMinutes)} min`, icon: Clock, tone: 'white', ...(delta ? { delta, deltaGood: o!.responseChangePercent! <= 0 } : {}) }
      ];
    }
    // One site or date range: counts of its events (the headline figures are for all sites and dates)
    if (!this.siteScope.isAll() || !this.dateScope.isAll()) {
      const list = this.siteEvents();
      const s = statusCounts(list);
      return [
        { label: 'Total Events', value: num(list.length), icon: Bell, tone: 'white' },
        { label: 'Active Events', value: num(s.Active + s.Escalated), icon: TriangleAlert, tone: 'white' },
        { label: 'Acknowledged', value: num(s.Acknowledged), icon: CircleCheck, tone: 'white' },
        { label: 'In Progress', value: num(s['In Progress']), icon: ClipboardCheck, tone: 'white' },
        { label: 'Resolved (24h)', value: num(s.Resolved), icon: Flag, tone: 'white' },
        { label: 'Avg. Response Time', value: HEADLINE.response, icon: Clock, tone: 'white', delta: HEADLINE.responseDelta, deltaGood: true }
      ];
    }
    const c = statusCounts(this.events());
    const added = this.events().length - EVENTS.length;
    return [
      { label: 'Total Events', value: num(HEADLINE.total + added), icon: Bell, tone: 'white' },
      { label: 'Active Events', value: num(HEADLINE.active + c.Active + c.Escalated - SEED_COUNTS.Active - SEED_COUNTS.Escalated), icon: TriangleAlert, tone: 'white' },
      { label: 'Acknowledged', value: num(HEADLINE.acknowledged + c.Acknowledged - SEED_COUNTS.Acknowledged), icon: CircleCheck, tone: 'white' },
      { label: 'In Progress', value: num(HEADLINE.inProgress + c['In Progress'] - SEED_COUNTS['In Progress']), icon: ClipboardCheck, tone: 'white' },
      { label: 'Resolved (24h)', value: num(HEADLINE.resolved + c.Resolved - SEED_COUNTS.Resolved), icon: Flag, tone: 'white' },
      { label: 'Avg. Response Time', value: HEADLINE.response, icon: Clock, tone: 'white', delta: HEADLINE.responseDelta, deltaGood: true }
    ];
  });

  // ===== Trend =====
  readonly trendDays = signal(7);
  private readonly trend = signal<ApiTrendDay[]>([]);
  readonly trendLabels = computed(() => (this.api
    ? this.trend().map((d) => new Date(`${d.day}T00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })) : TREND_LABELS.slice(-this.trendDays())));
  readonly trendSeries = computed<ChartSeries[]>(() =>
    TREND_SEVERITIES.map((s) => {
      if (this.api) return { name: s, values: this.trend().map((d) => d[s.toLowerCase() as 'low']), color: SEVERITY_COLORS[s], type: 'bar' as const };
      const values = TREND[s].slice(-this.trendDays());
      values[values.length - 1] += this.trendExtra()[s];
      return { name: s, values, color: SEVERITY_COLORS[s], type: 'bar' as const };
    }));

  // ===== Configuration (drawer) =====
  readonly config = signal<ConfigKey | null>(null);
  readonly types = signal<EventType[]>(this.api ? [] : EVENT_TYPES.map((t) => ({ ...t })));
  newType = { name: '', severity: 'Medium' as Severity };
  readonly typeSubmitted = signal(false);
  readonly rules = signal<EventRule[]>(this.api ? [] : RULES.map((r) => ({ ...r })));
  /** api: asked before it is removed */
  readonly confirming = signal<{ kind: 'rule' | 'type'; path: string; name: string } | null>(null);
  readonly conditionNote = signal<ApiCondition | null>(null);
  protected readonly correlations = ['Same device', 'Same asset', 'Same site'];
  channels: Channel[] = this.api ? [] : CHANNELS.map((c) => ({ ...c }));
  private savedChannels: Channel[] = this.channels.map((c) => ({ ...c }));
  recipients = this.api ? '' : 'ops-control@asset360.example.com';
  private savedRecipients = this.recipients;
  escalation: EscalationLevel[] = this.api ? [] : ESCALATION.map((e) => ({ ...e }));
  private savedEscalation: EscalationLevel[] = this.escalation.map((e) => ({ ...e }));
  readonly escalationSubmitted = signal(false);

  // Rules tab form
  readonly ruleOpen = signal(false);
  readonly ruleSubmitted = signal(false);
  ruleForm: RuleForm = blankRule();

  // Stream analytics
  readonly byType = computed<ChartSlice[]>(() => {
    const colors = [RA_COLORS.red, RA_COLORS.orange, RA_COLORS.purple, '#facc15', RA_COLORS.sky, RA_COLORS.teal];
    if (this.api) return (this.overview()?.byType ?? []).map((t, i) => ({ name: t.name, value: t.total, color: colors[i % colors.length] }));
    return this.types().map((t, i) => ({ name: t.name, value: this.siteEvents().filter((e) => e.type === t.name).length, color: colors[i % colors.length] }));
  });
  readonly bySite = computed<{ key?: string | null; site: string; total: number; open: number; critical: number }[]>(() => this.api ? (this.overview()?.bySite ?? []).map((s) => ({ ...s, site: s.name })) : SITES.filter((s) => this.siteScope.matches(s)).map((s) => {
    const list = this.events().filter((e) => e.site === s && this.dateScope.matches(e.time));
    return { site: s, total: list.length, open: list.filter((e) => e.status !== 'Resolved').length, critical: list.filter((e) => e.severity === 'Critical').length };
  }));

  // Storage + settings
  retention = { hot: '30 days', archive: '3 years' };
  private savedRetention = { ...this.retention };
  readonly onlineChoices = signal(ONLINE_DAYS.map(daysLabel));
  readonly archiveChoices = signal(ARCHIVE_DAYS.map(daysLabel));
  private readonly days = new Map<string, number>();
  readonly archived = signal(0);
  protected readonly stored = computed(() => (this.api ? { live: this.overview()?.live ?? 0, archived: this.overview()?.archived ?? 0 } : { live: this.events().length, archived: this.archived() }));
  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  constructor() {
    if (this.api) {
      this.store.readPeople();
      this.readRules();
      this.store.read<ApiEventSettings>('settings', 'event-settings', (s) => { this.setSettings(s); if (this.live()) this.startLive(); });
      effect(() => {
        const [params, page] = [this.filterParams(), this.page()];
        untracked(() => this.readPage(params, page));
      });
      effect(() => {
        const range = rangeParams(this.dateScope);
        untracked(() => this.readOverview(range));
      });
      effect(() => {
        const days = this.trendDays();
        untracked(() => this.readTrend(days));
      });
    }
    this.startLive();
    // A new header site or date range starts the table on page 1
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
  }

  ngOnDestroy(): void {
    this.stopLive();
  }

  // ----- api: reading -----
  none(key: string, text: string): string {
    return this.api ? this.store.emptyText(key, text) : text;
  }

  private filterParams(): Record<string, string> {
    const [site, type] = [this.siteFilter(), this.typeFilter()];
    return { ...(site ? { site } : {}), ...(type ? { type } : {}), ...rangeParams(this.dateScope) };
  }

  private readPage(params = this.filterParams(), page = this.page(), quiet = false): void {
    this.store.read<ApiPage<ApiEvent>>('events', 'events/page', (r) => {
      this.total.set(r.total);
      if (page > 1 && !r.items.length) { this.page.set(Math.max(1, r.pages)); return; }
      this.events.set(r.items.map(toEvent));
      if (!r.items.some((e) => e.number === this.selectedId())) this.select(r.items[0]?.number ?? '');
    }, { ...params, page, pageSize: PAGE_SIZE }, quiet);
  }

  private readOverview(range = rangeParams(this.dateScope), quiet = false): void {
    this.store.read<ApiEventOverview>('overview', 'events/overview', (o) => this.overview.set(o), range, quiet);
  }

  private readTrend(days = this.trendDays(), quiet = false): void {
    const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
    this.store.read<ApiTrendDay[]>('trend', 'events/trend', (t) => this.trend.set(t), { days, timeZone }, quiet);
  }

  private refresh(quiet = false): void {
    this.readPage(undefined, undefined, quiet);
    this.readOverview(undefined, quiet);
    this.readTrend(undefined, quiet);
  }

  private readRules(): void {
    this.store.read<ApiRule[]>('rules', 'rules/screen', (rows) => this.rules.set(rows.map((r) => ({
      id: r.id, name: r.name, type: r.eventType ?? '—', threshold: r.condition, correlation: r.correlation ?? '—', enabled: r.enabled, canChange: r.canChange
    }))));
  }

  private setTypes(types: ApiEventSettings['types']): void {
    this.types.set(types.map((t) => ({ name: t.name, severity: t.severity as Severity, icon: iconOf(t.name) })));
    if (!types.some((t) => t.name === this.ruleForm.type)) this.ruleForm.type = types[0]?.name ?? '';
  }

  private setSettings(s: ApiEventSettings): void {
    const label = (d: number) => { this.days.set(daysLabel(d), d); return daysLabel(d); };
    this.setTypes(s.types);
    this.savedChannels = s.channels.map((c) => ({ ...c }));
    this.savedRecipients = s.recipients.map((r) => r.name).join(', ');
    this.savedEscalation = s.escalation.map((l) => ({ level: `Level ${l.level}`, afterMin: l.afterMinutes, notify: l.notify.map((n) => n.name).join(', ') }));
    this.onlineChoices.set(withCurrent(ONLINE_DAYS, s.onlineDays).map(label));
    this.archiveChoices.set(withCurrent(ARCHIVE_DAYS, s.archiveDays).map(label));
    this.savedRetention = { hot: daysLabel(s.onlineDays), archive: daysLabel(s.archiveDays) };
    this.savedSettings = { liveSeconds: s.liveSeconds, dedupeMin: s.dedupeMinutes, autoAck: s.autoAcknowledgeLow, autoClose: s.autoClose };
    this.resetConfig();
    this.cancelRetention();
    this.cancelSettings();
  }

  private saveSettingsOf(body: Record<string, unknown>, ok: () => void): void {
    this.store.save(this.store.put<ApiEventSettings>('event-settings', body), (s) => { this.setSettings(s); ok(); });
  }

  select(id: string): void {
    this.selectedId.set(id);
    this.resolving.set(null);
    this.resolution = '';
    this.reference = '';
  }

  /** api: Acknowledge, Start Work, Escalate and Resolve (with what was done) */
  private act(e: IotEvent, action: string, did: string, body: Record<string, unknown> = {}): void {
    this.store.save(this.store.post(`events/${e.row!.id}/${action}`, body), () => { this.select(e.id); this.toast.show(`${e.id} ${did}`); }, () => this.refresh());
  }

  saveResolution(e: IotEvent): void {
    this.resolveSubmitted.set(true);
    if (this.resolution.trim()) this.act(e, 'resolve', 'resolved', { remarks: this.resolution.trim() });
  }

  saveReference(e: IotEvent): void {
    if (!this.reference.trim()) { this.toast.show('Give the number of the work order'); return; }
    this.act(e, 'follow-up', `follow-up recorded: ${this.reference.trim()}`, { reference: this.reference.trim() });
  }

  checkCondition(): void {
    const condition = this.ruleForm.threshold.trim();
    this.conditionNote.set(null);
    if (!this.api || !condition) return;
    this.store.post<ApiCondition>('rules/condition', { condition }).subscribe({ next: (c) => { if (condition === this.ruleForm.threshold.trim()) this.conditionNote.set(c); }, error: () => undefined });
  }

  confirmRemove(): void {
    const c = this.confirming();
    this.confirming.set(null);
    if (!c) return;
    this.store.save(this.store.remove<ApiEventSettings['types']>(c.path), (left) => {
      if (c.kind === 'type') this.setTypes(left);
      this.toast.show(`${c.kind === 'type' ? 'Event type' : 'Event rule'} deleted: ${c.name}`);
    }, () => this.readRules());
  }

  addLevel(): void {
    const last = this.escalation[this.escalation.length - 1]?.afterMin ?? 0;
    this.escalation = [...this.escalation, { level: `Level ${this.escalation.length + 1}`, afterMin: last + 10, notify: '' }];
  }

  removeLevel(at: number): void {
    this.escalation = this.escalation.filter((_, i) => i !== at).map((l, i) => ({ ...l, level: `Level ${i + 1}` }));
  }

  // ----- live feed -----
  toggleLive(): void {
    if (this.live()) this.stopLive();
    else this.startLive();
    this.toast.show(this.live() ? 'Live feed resumed' : 'Live feed paused');
  }

  private startLive(): void {
    this.stopLive();
    this.live.set(true);
    const seconds = Math.max(2, this.savedSettings.liveSeconds ?? 4);
    this.liveTimer = setInterval(() => { if (!this.api) this.pushSimulatedEvent(); else if (isLiveData()) this.refresh(true); }, seconds * 1000);
  }

  private stopLive(): void {
    if (this.liveTimer) clearInterval(this.liveTimer);
    this.liveTimer = null;
    this.live.set(false);
  }

  private pushSimulatedEvent(): void {
    // no new events while the header Live switch is paused
    if (!isLiveData()) return;
    const tpl = LIVE_POOL[Math.floor(Math.random() * LIVE_POOL.length)];
    this.simMinutes += 1;
    const hh = String(Math.floor(this.simMinutes / 60) % 24).padStart(2, '0');
    const mm = String(this.simMinutes % 60).padStart(2, '0');
    const ev: IotEvent = { ...tpl, id: `EVT-${this.liveSeq++}`, time: `20 Nov 2026 ${hh}:${mm}`, status: this.savedSettings.autoAck ? 'Acknowledged' : 'Active' };
    this.events.update((list) => [ev, ...list].slice(0, LIVE_CAP));
    const severity = ev.severity as TrendSeverity;
    this.trendExtra.update((t) => ({ ...t, [severity]: t[severity] + 1 }));
  }

  // ----- table -----
  setSite(v: string, name = ''): void {
    this.siteName.set(name || (this.sites().find((s) => s.value === v)?.name ?? ''));
    this.siteFilter.set(v);
    this.page.set(1);
  }

  setType(v: string): void {
    this.typeFilter.set(v);
    this.page.set(1);
  }

  goPage(p: number): void {
    this.page.set(Math.min(this.pageCount(), Math.max(1, p)));
  }

  setStatus(e: IotEvent, status: EventStatus): void {
    this.menuFor.set(null);
    if (this.api) {
      if (status === 'Resolved') { this.select(e.id); this.resolveSubmitted.set(false); this.resolving.set(e.id); return; }
      const [action, did] = status === 'Acknowledged' ? ['acknowledge', 'acknowledged'] : status === 'In Progress' ? ['start', 'moved to In Progress'] : ['escalate', 'escalated'];
      this.act(e, action, did);
      return;
    }
    this.events.update((list) => list.map((x) => (x.id === e.id ? { ...x, status } : x)));
    this.selectedId.set(e.id);
    this.toast.show(`${e.id} ${status === 'In Progress' ? 'moved to In Progress' : status.toLowerCase()}`);
  }

  exportEvents(): void {
    if (!this.api) { this.saveEvents(this.filtered()); return; }
    this.store.read<ApiPage<ApiEvent>>('export', 'events/page', (r) => {
      this.saveEvents(r.items.map(toEvent));
      if (r.total > r.items.length) this.toast.show(`The latest ${num(r.items.length)} of ${num(r.total)} events were exported`);
    }, { ...this.filterParams(), page: 1, pageSize: EXPORT_SIZE });
  }

  private saveEvents(rows: IotEvent[]): void {
    downloadCsv('iot-events', ['Event ID', 'Time', 'Event', 'Device', 'Asset', 'Location', 'Severity', 'Status'],
      rows.map((e) => [e.id, e.time, e.type, e.device, e.asset, e.location, e.severity, e.status]));
  }

  // ----- configuration drawer -----
  openConfig(key: ConfigKey): void {
    this.config.set(key);
    this.typeSubmitted.set(false);
    this.escalationSubmitted.set(false);
  }

  addType(): void {
    this.typeSubmitted.set(true);
    const name = this.newType.name.trim();
    if (!name) return;
    if (this.types().some((t) => t.name.toLowerCase() === name.toLowerCase())) {
      this.toast.show('That event type already exists');
      return;
    }
    if (this.api) {
      this.store.save(this.store.post<ApiEventSettings['types']>('event-settings/types', { name, severity: this.newType.severity }), (types) => {
        this.setTypes(types);
        this.newType = { name: '', severity: 'Medium' };
        this.typeSubmitted.set(false);
        this.toast.show(`Event type added: ${name}`);
      });
      return;
    }
    this.types.update((list) => [...list, { name, icon: 'vibration', severity: this.newType.severity }]);
    this.newType = { name: '', severity: 'Medium' };
    this.typeSubmitted.set(false);
    this.toast.show(`Event type added: ${name}`);
  }

  removeType(t: EventType): void {
    if (this.api) { this.confirming.set({ kind: 'type', path: `event-settings/types/${encodeURIComponent(t.name)}`, name: t.name }); return; }
    this.types.update((list) => list.filter((x) => x !== t));
  }

  toggleRule(r: EventRule): void {
    if (this.api) {
      this.rules.update((list) => list.map((x) => (x.id === r.id ? { ...x, enabled: !r.enabled } : x)));
      this.store.save(this.store.post(`rules/${r.id}/status`, { status: r.enabled ? 'Inactive' : 'Active' }), () => this.toast.show(`Rule ${r.name} ${r.enabled ? 'disabled' : 'enabled'}`), () => this.readRules());
      return;
    }
    this.rules.update((list) => list.map((x) => (x === r ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`Rule ${r.name} ${r.enabled ? 'disabled' : 'enabled'}`);
  }

  saveConfig(): void {
    const key = this.config();
    if (key === 'escalation') {
      this.escalationSubmitted.set(true);
      if (this.escalation.some((l) => !l.afterMin || l.afterMin < 1 || !l.notify.trim())) return;
    }
    if (this.api) { this.saveApiConfig(key); return; }
    if (key === 'escalation') {
      this.savedEscalation = this.escalation.map((l) => ({ ...l }));
    }
    if (key === 'notifications') {
      this.savedChannels = this.channels.map((c) => ({ ...c }));
      this.savedRecipients = this.recipients;
    }
    this.toast.show(`${this.configItems.find((c) => c.key === key)?.title ?? 'Configuration'} saved`);
    this.config.set(null);
  }

  private saveApiConfig(key: ConfigKey | null): void {
    const done = () => { this.toast.show(`${this.configItems.find((c) => c.key === key)?.title ?? 'Configuration'} saved`); this.config.set(null); };
    if (key === 'notifications') {
      const on = (name: string) => this.channels.find((c) => c.key === name)?.enabled ?? false;
      this.saveSettingsOf({ inApp: on('inApp'), email: on('email'), sms: on('sms'), recipients: names(this.recipients) }, done);
    } else if (key === 'escalation') {
      this.saveSettingsOf({ escalation: this.escalation.map((l) => ({ afterMinutes: l.afterMin, notify: names(l.notify) })) }, done);
    } else {
      this.config.set(null);   // types and rules are saved as they are changed
    }
  }

  cancelConfig(): void {
    this.resetConfig();
    this.confirming.set(null);
    this.config.set(null);
  }

  private resetConfig(): void {
    this.channels = this.savedChannels.map((c) => ({ ...c }));
    this.recipients = this.savedRecipients;
    this.escalation = this.savedEscalation.map((l) => ({ ...l }));
    this.newType = { name: '', severity: 'Medium' };
  }

  // ----- rules tab -----
  saveRule(): void {
    this.ruleSubmitted.set(true);
    const f = this.ruleForm;
    if (!f.name.trim() || !f.threshold.trim()) return;
    if (this.api) {
      if (f.correlateBy && !(f.correlateMinutes && f.correlateMinutes > 0)) return;
      const body = {
        name: f.name.trim(), eventType: f.type || null, condition: f.threshold.trim(), ...(f.correlateBy ? { correlateBy: f.correlateBy, correlateMinutes: f.correlateMinutes } : {})
      };
      this.store.save(this.store.post('rules', body), () => { this.toast.show(`Event rule added: ${body.name}`); this.cancelRule(); this.readRules(); });
      return;
    }
    this.rules.update((list) => [...list, { name: f.name.trim(), type: f.type, threshold: f.threshold.trim(), correlation: f.correlation, enabled: true }]);
    this.toast.show(`Event rule added: ${f.name.trim()}`);
    this.cancelRule();
  }

  cancelRule(): void {
    this.ruleForm = { ...blankRule(), type: this.types()[0]?.name ?? '' };
    this.ruleSubmitted.set(false);
    this.ruleOpen.set(false);
    this.conditionNote.set(null);
  }

  removeRule(r: EventRule): void {
    if (this.api) { this.confirming.set({ kind: 'rule', path: `rules/${r.id}`, name: r.name }); return; }
    this.rules.update((list) => list.filter((x) => x !== r));
    this.toast.show(`Event rule deleted: ${r.name}`);
  }

  // ----- storage -----
  archiveResolved(): void {
    if (this.api) {
      this.store.save(this.store.post<{ archived: number }>('events/archive-resolved'),
        (r) => this.toast.show(r.archived ? `${r.archived} resolved events archived` : 'No resolved events to archive'), () => this.refresh());
      return;
    }
    const resolved = this.events().filter((e) => e.status === 'Resolved');
    if (!resolved.length) {
      this.toast.show('No resolved events to archive');
      return;
    }
    this.events.update((list) => list.filter((e) => e.status !== 'Resolved'));
    this.archived.update((n) => n + resolved.length);
    this.goPage(this.page());
    this.toast.show(`${resolved.length} resolved events archived`);
  }

  saveRetention(): void {
    if (this.api) {
      this.saveSettingsOf({ onlineDays: this.days.get(this.retention.hot), archiveDays: this.days.get(this.retention.archive) }, () => this.toast.show('Event retention saved'));
      return;
    }
    this.savedRetention = { ...this.retention };
    this.toast.show('Event retention saved');
  }

  cancelRetention(): void {
    this.retention = { ...this.savedRetention };
  }

  // ----- settings -----
  /** api: 0 switches it off */
  get dedupeInvalid(): boolean {
    const n = this.settings.dedupeMin;
    return this.api && n === 0 ? false : !n || n < 1;
  }

  saveSettings(): void {
    this.settingsSubmitted.set(true);
    const s = this.settings;
    if (!s.liveSeconds || s.liveSeconds < 2 || this.dedupeInvalid) return;
    if (this.api) {
      this.saveSettingsOf({ liveSeconds: s.liveSeconds, dedupeMinutes: s.dedupeMin, autoAcknowledgeLow: s.autoAck, autoClose: s.autoClose }, () => { if (this.live()) this.startLive(); this.toast.show('Event settings saved'); });
      return;
    }
    this.savedSettings = { ...s };
    if (this.live()) this.startLive(); // restart with the new interval
    this.toast.show('Event settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
