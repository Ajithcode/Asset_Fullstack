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
  CHANNELS, Channel, ESCALATION, EVENTS, EVENT_TYPES, EscalationLevel, EventIcon, EventRule, EventStatus, EventType, HEADLINE, IotEvent, LIVE_POOL, RULES,
  SEVERITIES, SITES, Severity, TREND, TREND_LABELS
} from './event-management.data';

type ConfigKey = 'types' | 'rules' | 'notifications' | 'escalation';
type FlowStage = 'trigger' | 'create' | 'notify' | 'ack' | 'decision' | 'close' | 'escalate';

interface RuleForm { name: string; type: string; threshold: string; correlation: string; }
interface SettingsForm { liveSeconds: number | null; dedupeMin: number | null; autoAck: boolean; autoClose: boolean; }

const PAGE_SIZE = 5;
const LIVE_CAP = 200;
const EVENT_ICONS: Record<EventIcon, LucideIconData> = { temp: Thermometer, geofence: MapPin, offline: WifiOff, battery: BatteryLow, movement: Shuffle, vibration: Activity };
const SEVERITY_COLORS: Record<Severity, string> = { Critical: RA_COLORS.red, High: RA_COLORS.orange, Medium: '#facc15', Low: RA_COLORS.sky };
const STATUS_STAGE: Record<EventStatus, FlowStage> = { Active: 'notify', Acknowledged: 'ack', 'In Progress': 'ack', Escalated: 'escalate', Resolved: 'close' };
const blankRule = (): RuleForm => ({ name: '', type: EVENT_TYPES[0].name, threshold: '', correlation: 'Same asset, 10 min' });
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
  protected readonly sites = SITES;
  protected readonly severities = SEVERITIES;
  protected readonly num = num;

  readonly tab = signal('events');

  // ===== Live events =====
  readonly events = signal<IotEvent[]>(EVENTS.map((e) => ({ ...e })));
  readonly siteFilter = signal('');
  readonly typeFilter = signal('');
  readonly page = signal(1);
  readonly selectedId = signal('EVT-109872');
  readonly menuFor = signal<string | null>(null);
  readonly live = signal(true);
  private liveTimer: ReturnType<typeof setInterval> | null = null;
  private liveSeq = 109873;
  private simMinutes = 14 * 60 + 32; // simulated clock continues from the design's last event (20 Nov 2026 14:32)
  readonly trendExtra = signal<Record<Severity, number>>({ Critical: 0, High: 0, Medium: 0, Low: 0 });

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header (by event time) */
  private readonly dateScope = inject(DateScopeService);
  /** Events at the header site, in the header date range */
  readonly siteEvents = computed(() => this.dateScope.filter(this.siteScope.filter(this.events(), (e) => e.site), (e) => e.time));

  readonly filtered = computed(() =>
    this.siteEvents().filter((e) => (!this.siteFilter() || e.site === this.siteFilter()) && (!this.typeFilter() || e.type === this.typeFilter())));
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  readonly pageRows = computed(() => this.filtered().slice((this.page() - 1) * PAGE_SIZE, this.page() * PAGE_SIZE));
  readonly pageNumbers = computed(() => {
    const start = Math.max(1, Math.min(this.page() - 2, this.pageCount() - 4));
    return Array.from({ length: Math.min(5, this.pageCount()) }, (_, i) => start + i);
  });
  readonly showingFrom = computed(() => (this.filtered().length ? (this.page() - 1) * PAGE_SIZE + 1 : 0));
  readonly showingTo = computed(() => Math.min(this.page() * PAGE_SIZE, this.filtered().length));
  readonly selected = computed<IotEvent | null>(() => this.siteEvents().find((e) => e.id === this.selectedId()) ?? null);
  readonly flowStage = computed<FlowStage>(() => STATUS_STAGE[this.selected()?.status ?? 'Active']);

  readonly kpis = computed<Kpi[]>(() => {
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
  readonly trendLabels = computed(() => TREND_LABELS.slice(-this.trendDays()));
  readonly trendSeries = computed<ChartSeries[]>(() =>
    [...SEVERITIES].reverse().map((s) => {
      const values = TREND[s].slice(-this.trendDays());
      values[values.length - 1] += this.trendExtra()[s];
      return { name: s, values, color: SEVERITY_COLORS[s], type: 'bar' as const };
    }));

  // ===== Configuration (drawer) =====
  readonly config = signal<ConfigKey | null>(null);
  readonly types = signal<EventType[]>(EVENT_TYPES.map((t) => ({ ...t })));
  newType = { name: '', severity: 'Medium' as Severity };
  readonly typeSubmitted = signal(false);
  readonly rules = signal<EventRule[]>(RULES.map((r) => ({ ...r })));
  channels: Channel[] = CHANNELS.map((c) => ({ ...c }));
  private savedChannels: Channel[] = CHANNELS.map((c) => ({ ...c }));
  recipients = 'ops-control@asset360.example.com';
  private savedRecipients = this.recipients;
  escalation: EscalationLevel[] = ESCALATION.map((e) => ({ ...e }));
  private savedEscalation: EscalationLevel[] = ESCALATION.map((e) => ({ ...e }));
  readonly escalationSubmitted = signal(false);

  // Rules tab form
  readonly ruleOpen = signal(false);
  readonly ruleSubmitted = signal(false);
  ruleForm: RuleForm = blankRule();

  // Stream analytics
  readonly byType = computed<ChartSlice[]>(() => {
    const colors = [RA_COLORS.red, RA_COLORS.orange, RA_COLORS.purple, '#facc15', RA_COLORS.sky, RA_COLORS.teal];
    return this.types().map((t, i) => ({ name: t.name, value: this.siteEvents().filter((e) => e.type === t.name).length, color: colors[i % colors.length] }));
  });
  readonly bySite = computed(() => SITES.filter((s) => this.siteScope.matches(s)).map((s) => {
    const list = this.events().filter((e) => e.site === s && this.dateScope.matches(e.time));
    return { site: s, total: list.length, open: list.filter((e) => e.status !== 'Resolved').length, critical: list.filter((e) => e.severity === 'Critical').length };
  }));

  // Storage + settings
  retention = { hot: '30 days', archive: '3 years' };
  private savedRetention = { ...this.retention };
  readonly archived = signal(0);
  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  constructor() {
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
    this.liveTimer = setInterval(() => this.pushSimulatedEvent(), seconds * 1000);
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
    this.trendExtra.update((t) => ({ ...t, [ev.severity]: t[ev.severity] + 1 }));
  }

  // ----- table -----
  setSite(v: string): void {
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
    this.events.update((list) => list.map((x) => (x.id === e.id ? { ...x, status } : x)));
    this.selectedId.set(e.id);
    this.toast.show(`${e.id} ${status === 'In Progress' ? 'moved to In Progress' : status.toLowerCase()}`);
  }

  exportEvents(): void {
    downloadCsv('iot-events', ['Event ID', 'Time', 'Event', 'Device', 'Asset', 'Location', 'Severity', 'Status'],
      this.filtered().map((e) => [e.id, e.time, e.type, e.device, e.asset, e.location, e.severity, e.status]));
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
    this.types.update((list) => [...list, { name, icon: 'vibration', severity: this.newType.severity }]);
    this.newType = { name: '', severity: 'Medium' };
    this.typeSubmitted.set(false);
    this.toast.show(`Event type added: ${name}`);
  }

  removeType(t: EventType): void {
    this.types.update((list) => list.filter((x) => x !== t));
  }

  toggleRule(r: EventRule): void {
    this.rules.update((list) => list.map((x) => (x === r ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`Rule ${r.name} ${r.enabled ? 'disabled' : 'enabled'}`);
  }

  saveConfig(): void {
    const key = this.config();
    if (key === 'escalation') {
      this.escalationSubmitted.set(true);
      if (this.escalation.some((l) => !l.afterMin || l.afterMin < 1 || !l.notify.trim())) return;
      this.savedEscalation = this.escalation.map((l) => ({ ...l }));
    }
    if (key === 'notifications') {
      this.savedChannels = this.channels.map((c) => ({ ...c }));
      this.savedRecipients = this.recipients;
    }
    this.toast.show(`${this.configItems.find((c) => c.key === key)?.title ?? 'Configuration'} saved`);
    this.config.set(null);
  }

  cancelConfig(): void {
    this.channels = this.savedChannels.map((c) => ({ ...c }));
    this.recipients = this.savedRecipients;
    this.escalation = this.savedEscalation.map((l) => ({ ...l }));
    this.newType = { name: '', severity: 'Medium' };
    this.config.set(null);
  }

  // ----- rules tab -----
  saveRule(): void {
    this.ruleSubmitted.set(true);
    const f = this.ruleForm;
    if (!f.name.trim() || !f.threshold.trim()) return;
    this.rules.update((list) => [...list, { name: f.name.trim(), type: f.type, threshold: f.threshold.trim(), correlation: f.correlation, enabled: true }]);
    this.toast.show(`Event rule added: ${f.name.trim()}`);
    this.cancelRule();
  }

  cancelRule(): void {
    this.ruleForm = blankRule();
    this.ruleSubmitted.set(false);
    this.ruleOpen.set(false);
  }

  removeRule(r: EventRule): void {
    this.rules.update((list) => list.filter((x) => x !== r));
    this.toast.show(`Event rule deleted: ${r.name}`);
  }

  // ----- storage -----
  archiveResolved(): void {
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
    this.savedRetention = { ...this.retention };
    this.toast.show('Event retention saved');
  }

  cancelRetention(): void {
    this.retention = { ...this.savedRetention };
  }

  // ----- settings -----
  saveSettings(): void {
    this.settingsSubmitted.set(true);
    const s = this.settings;
    if (!s.liveSeconds || s.liveSeconds < 2 || !s.dedupeMin || s.dedupeMin < 1) return;
    this.savedSettings = { ...s };
    if (this.live()) this.startLive(); // restart with the new interval
    this.toast.show('Event settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
