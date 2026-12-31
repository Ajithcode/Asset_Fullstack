import { NgTemplateOutlet } from '@angular/common';
import { Component, OnDestroy, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Activity, ArrowRight, Bell, ChartColumn, ChartSpline, CircleCheck, Clock, CodeXml, Cpu, Database, FileText, Layers, LucideAngularModule, LucideIconData,
  Mail, Plus, RadioTower, Settings, Settings2, Share2, Shuffle, TriangleAlert, Trash2, Wrench, X
} from 'lucide-angular';
import { isLiveData } from 'shared-ui';
import { CartesianChart, ChartSeries, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, num } from '../../../kit';
import { EngineTab, IOT_CRUMBS, IOT_ROUTES, SpsEngineTabs } from '../iot-common';
import { ApiCondition, ApiOverview, ApiProcessing, ApiRule, ApiWindow, IotStore, change, daysLabel, figure, names, secondsLabel, sizeLabel, when, withCurrent } from '../iot-store';
import {
  HEADLINE, LIVE_LABELS, LIVE_VALUES, OUTPUTS, Output, OutputIcon, PROCESSED_VALUES, ProcessingRule, RETENTIONS, RULES, RULE_ACTIONS, RuleAction, STAGES,
  STORAGE, Stage, StageKey, StorageTier, TRANSFORMATIONS, Transformation, WINDOWS
} from './data-processing.data';

/** GET rejections: one set-aside device message */
interface ApiRejection { id: string; connectionId: string; connectionCode: string; deviceKey: string | null; messageId: string | null; reason: string; detail: string | null; payload: string | null; receivedAt: string }

interface RuleForm { name: string; condition: string; action: RuleAction; notify: string; assignTo: string; }
interface SettingsForm { batchSize: number | null; maxLatency: number | null; dedupeWindow: string; dropInvalid: boolean; backpressure: boolean; }

const STAGE_ICONS: Record<StageKey, LucideIconData> = { ingest: RadioTower, normalize: Settings2, enrich: Layers, process: Cpu, distribute: Share2 };
const ACTION_ICONS: Record<RuleAction, LucideIconData> = { 'Create Alert': Bell, 'Notify Team': Mail, 'Raise Incident': TriangleAlert, 'Create Work Order': Wrench };
const OUTPUT_ICONS: Record<OutputIcon, LucideIconData> = { storage: Database, modules: ChartColumn, api: CodeXml, external: Layers };
const blankRule = (): RuleForm => ({ name: '', condition: '', action: 'Create Alert', notify: '', assignTo: '' });
const REFRESH_MS = 15_000;
/** What the platform does at each stage (api mode) */
const API_STAGES: Record<StageKey, Pick<Stage, 'detail' | 'description'>> = {
  ingest: { detail: '(HTTPS, from every connector)', description: "Takes in the messages of every integration, checks its key and sets aside what can't be matched to a device." },
  normalize: { detail: '(Parse, Validate, Transform)', description: 'Reads the payload through the data mapping, checks it and converts units and formats.' },
  enrich: { detail: '(Asset, Location)', description: "Adds the device's asset and site." },
  process: { detail: '(Rules, Correlate)', description: 'Checks readings against the rules, raises events and joins related ones.' },
  distribute: { detail: '(Store, Alert, API)', description: "Stores readings, updates the device's latest values and passes events on." }
};
const blankSettings = (): SettingsForm => ({ batchSize: 500, maxLatency: 1000, dedupeWindow: '30 sec', dropInvalid: false, backpressure: true });

@Component({
  selector: 'sps-iot-data-processing',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart],
  templateUrl: './data-processing.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './data-processing.css']
})
export class DataProcessingPage implements OnDestroy {
  protected readonly store = inject(IotStore);
  protected readonly api = this.store.api;
  private readonly toast = inject(Toast);

  protected readonly icons = { ArrowRight, CircleCheck, Plus, Trash2, X, Shuffle, Activity, Database, Share2, Settings, FileText, ChartSpline, Cpu, TriangleAlert };

  /** Api mode: messages set aside in the last hours, by reason (processing/summary) and the latest ones (rejections) */
  readonly rejections = signal<ApiRejection[]>([]);
  readonly rejectionReasons = signal<{ reason: string; count: number }[]>([]);
  readonly rejectionReason = signal('');
  readonly rejectionLine = computed(() => this.rejectionReasons().map((r) => `${this.reasonLabel(r.reason)} ${r.count}`).join(', '));
  protected readonly reasonLabel = (reason: string): string => reason.replace(/([a-z])([A-Z])/g, '$1 $2');
  protected readonly whenLabel = (iso: string): string => when(iso);
  protected readonly pageIcon = Cpu;
  protected readonly crumbs = [...IOT_CRUMBS, { label: 'Data Processing' }];
  protected readonly tabs: EngineTab[] = [
    { key: 'integration', label: 'Device Integration', icon: Activity, route: IOT_ROUTES.deviceIntegration },
    { key: 'processing', label: 'Data Processing', icon: Cpu },
    { key: 'rules', label: 'Rules & Automation', icon: Shuffle },
    { key: 'stream', label: 'Stream Analytics', icon: ChartSpline },
    { key: 'storage', label: 'Data Storage', icon: Database },
    { key: 'distribution', label: 'Data Distribution', icon: Share2 },
    { key: 'settings', label: 'Settings', icon: Settings }
  ];
  private readonly overview = signal<ApiOverview | null>(null);
  protected readonly stages = computed<Stage[]>(() => (this.api
    ? STAGES.map((s) => {
      const now = this.overview()?.stages.find((x) => x.key === s.key);
      return { ...s, ...API_STAGES[s.key], throughput: now ? `${figure(now.perSecond)} msgs/sec` : '—', latency: now?.latencyMs == null ? '—' : `${figure(now.latencyMs)} ms` };
    })
    : STAGES));
  protected readonly stageIcons = STAGE_ICONS;
  protected readonly actionIcons = ACTION_ICONS;
  protected readonly outputIcons = OUTPUT_ICONS;
  protected readonly actions = RULE_ACTIONS;
  protected readonly retentions = RETENTIONS;
  protected readonly windows = signal(this.api ? [] : WINDOWS);
  protected readonly num = num;
  protected readonly liveLabels = computed(() => (this.api ? this.points().map((p) => new Date(p.at).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })) : LIVE_LABELS));
  protected readonly compactK = (v: number) => (this.api && v < 1000 ? figure(v) : v >= 1000 ? `${Math.round(v / 1000)}K` : String(v));

  readonly tab = signal('processing');
  readonly stageKey = signal<StageKey>('ingest');
  readonly stage = computed(() => this.stages().find((s) => s.key === this.stageKey())!);
  private readonly points = computed(() => this.overview()?.series ?? []);

  readonly rules = signal<ProcessingRule[]>(this.api ? [] : RULES.map((r) => ({ ...r })));
  readonly transformations = signal<Transformation[]>(this.api ? [] : TRANSFORMATIONS.map((t) => ({ ...t })));
  readonly outputs = signal<Output[]>(this.api ? [] : OUTPUTS.map((o) => ({ ...o })));
  readonly activeRules = computed(() => this.rules().filter((r) => r.enabled).length);

  readonly healthy = computed(() => (this.api ? this.overview()?.health === 'Healthy' : this.outputs().every((o) => o.active) && this.transformations().every((t) => t.enabled)));
  /** api: why processing is degraded */
  readonly reasons = computed(() => this.overview()?.reasons ?? []);

  readonly kpis = computed<Kpi[]>(() => this.api ? this.apiKpis() : [
    { label: 'Ingestion Rate', value: num(HEADLINE.ingestion), suffix: 'msgs/sec', icon: Database, tone: 'white', delta: HEADLINE.ingestionDelta, deltaGood: true },
    { label: 'Processing Rate', value: num(HEADLINE.processing), suffix: 'msgs/sec', icon: Layers, tone: 'white', delta: HEADLINE.processingDelta, deltaGood: true },
    { label: 'Avg. Processing Latency', value: HEADLINE.latency, icon: Clock, tone: 'white', delta: HEADLINE.latencyDelta, deltaGood: true },
    { label: 'Data Processed (24h)', value: HEADLINE.processed, suffix: HEADLINE.processedUnit, icon: FileText, tone: 'white' },
    { label: 'Processing Health', value: this.healthy() ? 'Healthy' : 'Degraded', icon: this.healthy() ? CircleCheck : TriangleAlert, tone: this.healthy() ? 'green' : 'amber' }
  ]);

  private apiKpis(): Kpi[] {
    const o = this.overview();
    const delta = (percent: number | null | undefined, fallIsGood = false): Pick<Kpi, 'delta' | 'deltaGood'> =>
      change(percent) ? { delta: change(percent), deltaGood: fallIsGood ? percent! <= 0 : percent! >= 0 } : {};
    const [tone, icon] = !o || o.health === 'No traffic' ? ['white', Clock] as const : o.health === 'Healthy' ? ['green', CircleCheck] as const : ['amber', TriangleAlert] as const;
    return [
      { label: 'Ingestion Rate', value: o ? figure(o.ingestPerSecond) : '—', suffix: 'msgs/sec', icon: Database, tone: 'white', ...delta(o?.receivedChangePercent) },
      { label: 'Processing Rate', value: o ? figure(o.processedPerSecond) : '—', suffix: 'msgs/sec', icon: Layers, tone: 'white', ...delta(o?.processedChangePercent) },
      { label: 'Avg. Processing Latency', value: o?.latencyMs == null ? '—' : `${figure(o.latencyMs)} ms`, icon: Clock, tone: 'white', ...delta(o?.latencyChangePercent, true) },
      { label: 'Data Processed (24h)', value: o ? num(o.processed24h) : '—', suffix: 'messages', icon: FileText, tone: 'white' },
      { label: 'Processing Health', value: o?.health ?? '—', icon, tone }
    ];
  }

  private readonly processed = computed(() => (this.api ? this.points().map((p) => p.processed) : LIVE_VALUES));
  readonly liveSeries = computed<ChartSeries[]>(() => [{ name: 'Processed', values: this.processed(), color: RA_COLORS.violet, type: 'line', area: true }]);
  readonly streamSeries = computed<ChartSeries[]>(() => [
    { name: 'Ingested', values: this.api ? this.points().map((p) => p.received) : LIVE_VALUES, color: RA_COLORS.purple, type: 'line' },
    { name: 'Processed', values: this.api ? this.processed() : PROCESSED_VALUES, color: RA_COLORS.green, type: 'line', dashed: true }
  ]);
  readonly liveNow = computed(() => (this.api ? figure(this.overview()?.processedPerSecond ?? 0) : num(LIVE_VALUES[LIVE_VALUES.length - 1])));

  // Rule form
  readonly ruleOpen = signal(false);
  readonly ruleSubmitted = signal(false);
  ruleForm: RuleForm = blankRule();
  /** api: what the server makes of the condition typed */
  readonly conditionNote = signal<ApiCondition | null>(null);
  readonly confirmDelete = signal<ProcessingRule | null>(null);

  // Storage + settings
  storage: StorageTier[] = this.api ? [] : STORAGE.map((s) => ({ ...s }));
  private savedStorage: StorageTier[] = this.storage.map((s) => ({ ...s }));
  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);
  readonly dedupeChoices = signal(['10 sec', '30 sec', '1 min', '5 min']);
  /** "30 days" → 30, "1 min" → 60, for the choices offered */
  private readonly amounts = new Map<string, number>();
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    if (!this.api) return;
    this.readOverview();
    this.readRules();
    this.store.readPeople();
    this.store.read<ApiProcessing>('processing', 'processing/settings', (s) => this.setProcessing(s));
    this.readRejections();
    this.timer = setInterval(() => { if (isLiveData()) this.readOverview(true); }, REFRESH_MS);
  }

  ngOnDestroy(): void {
    if (this.timer) clearInterval(this.timer);
  }

  // ----- api: reading -----
  none(key: string, text: string): string {
    return this.api ? this.store.emptyText(key, text) : text;
  }

  private readOverview(quiet = false): void {
    this.store.read<ApiOverview>('overview', 'processing/overview', (o) => this.overview.set(o), {}, quiet);
    this.store.read<ApiWindow[]>('windows', 'processing/windows', (rows) => this.windows.set(rows.map((w) => ({
      metric: w.unit ? `${w.name} (${w.unit})` : w.name, window: w.window, value: `avg ${figure(w.average)} · max ${figure(w.highest)}`, devices: w.devices
    }))), {}, quiet);
  }

  readRejections(quiet = false): void {
    this.store.read<{ rejectionsByReason: Record<string, number> }>('rejection-summary', 'processing/summary', (s) =>
      this.rejectionReasons.set(Object.entries(s.rejectionsByReason ?? {}).map(([reason, count]) => ({ reason, count })).sort((a, b) => b.count - a.count)), { hours: 24 }, quiet);
    const reason = this.rejectionReason();
    this.store.read<ApiRejection[]>('rejections', 'rejections', (rows) => this.rejections.set(rows), { limit: 50, ...(reason ? { reason } : {}) }, quiet);
  }

  pickRejectionReason(reason: string): void {
    this.rejectionReason.set(reason);
    this.readRejections();
  }

  private readRules(): void {
    this.store.read<ApiRule[]>('rules', 'rules/screen', (rows) => this.rules.set(rows.map((r) => ({
      id: r.id, name: r.name, condition: r.condition, action: r.action as RuleAction, enabled: r.enabled, hits24h: r.hits24h, canChange: r.canChange,
      to: r.assignTo ?? r.notify.join(', ')
    }))));
  }

  private setProcessing(s: ApiProcessing): void {
    const label = (text: string, amount: number) => { this.amounts.set(text, amount); return text; };
    this.transformations.set(s.transformations.map((t) => ({ ...t })));
    this.outputs.set(s.outputs.map((o) => ({ ...o, icon: o.icon as OutputIcon, subscribers: 0 })));
    this.savedStorage = s.tiers.map((t) => ({
      key: t.key, tier: t.tier, store: t.store, retention: label(daysLabel(t.days), t.days), size: sizeLabel(t.bytes), records: num(t.records),
      choices: withCurrent(t.options, t.days).map((d) => label(daysLabel(d), d))
    }));
    this.cancelStorage();
    this.dedupeChoices.set(withCurrent(s.limits.dedupeOptions, s.settings.dedupeSeconds).map((n) => label(secondsLabel(n), n)));
    this.savedSettings = {
      batchSize: s.settings.batchSize, maxLatency: s.settings.maxLatencyMs, dedupeWindow: secondsLabel(s.settings.dedupeSeconds), dropInvalid: s.settings.dropInvalid, backpressure: s.settings.backpressure
    };
    this.cancelSettings();
  }

  private saveProcessing(body: Record<string, unknown>, text: string): void {
    this.store.save(this.store.put<ApiProcessing>('processing/settings', body), (s) => { this.setProcessing(s); this.toast.show(text); this.readOverview(); });
  }

  checkCondition(): void {
    const condition = this.ruleForm.condition.trim();
    this.conditionNote.set(null);
    if (!this.api || !condition) return;
    this.store.post<ApiCondition>('rules/condition', { condition }).subscribe({ next: (c) => { if (condition === this.ruleForm.condition.trim()) this.conditionNote.set(c); }, error: () => undefined });
  }

  deleteRule(): void {
    const r = this.confirmDelete();
    this.confirmDelete.set(null);
    if (r) this.store.save(this.store.remove(`rules/${r.id}`), () => this.toast.show(`Rule deleted: ${r.name}`), () => this.readRules());
  }

  // ----- rules -----
  toggleRule(r: ProcessingRule): void {
    if (this.api) {
      this.rules.update((list) => list.map((x) => (x.id === r.id ? { ...x, enabled: !r.enabled } : x)));
      this.store.save(this.store.post(`rules/${r.id}/status`, { status: r.enabled ? 'Inactive' : 'Active' }), () => this.toast.show(`${r.name} ${r.enabled ? 'disabled' : 'enabled'}`), () => this.readRules());
      return;
    }
    this.rules.update((list) => list.map((x) => (x === r ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`${r.name} ${r.enabled ? 'disabled' : 'enabled'}`);
  }

  removeRule(r: ProcessingRule): void {
    if (this.api) { this.confirmDelete.set(r); return; }
    this.rules.update((list) => list.filter((x) => x !== r));
    this.toast.show(`Rule deleted: ${r.name}`);
  }

  saveRule(): void {
    this.ruleSubmitted.set(true);
    const f = this.ruleForm;
    if (!f.name.trim() || !f.condition.trim()) return;
    if (this.api) {
      if (f.action === 'Raise Incident' && !f.assignTo) return;
      const body = {
        name: f.name.trim(), condition: f.condition.trim(), action: f.action, notify: names(f.notify), ...(f.action === 'Raise Incident' ? { assignTo: f.assignTo } : {})
      };
      this.store.save(this.store.post('rules', body), () => { this.toast.show(`Rule added: ${body.name}`); this.cancelRule(); this.readRules(); });
      return;
    }
    this.rules.update((list) => [...list, { name: f.name.trim(), condition: f.condition.trim(), action: f.action, enabled: true, hits24h: 0 }]);
    this.toast.show(`Rule added: ${f.name.trim()}`);
    this.cancelRule();
  }

  cancelRule(): void {
    this.ruleForm = blankRule();
    this.ruleSubmitted.set(false);
    this.ruleOpen.set(false);
    this.conditionNote.set(null);
  }

  // ----- transformations / outputs -----
  toggleTransformation(t: Transformation): void {
    if (this.api) { this.saveProcessing({ [t.key!]: !t.enabled }, `${t.name} ${t.enabled ? 'bypassed' : 'enabled'}`); return; }
    this.transformations.update((list) => list.map((x) => (x === t ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`${t.name} ${t.enabled ? 'bypassed' : 'enabled'}`);
  }

  toggleOutput(o: Output): void {
    if (this.api) { this.saveProcessing({ [o.key!]: !o.active }, `${o.name} ${o.active ? 'paused' : 'activated'}`); return; }
    this.outputs.update((list) => list.map((x) => (x === o ? { ...x, active: !x.active } : x)));
    this.toast.show(`${o.name} ${o.active ? 'paused' : 'activated'}`);
  }

  // ----- storage -----
  saveStorage(): void {
    if (this.api) {
      this.saveProcessing(Object.fromEntries(this.storage.map((s) => [s.key!, this.amounts.get(s.retention)])), 'Retention policy saved');
      return;
    }
    this.savedStorage = this.storage.map((s) => ({ ...s }));
    this.toast.show('Retention policy saved');
  }

  cancelStorage(): void {
    this.storage = this.savedStorage.map((s) => ({ ...s }));
  }

  // ----- settings -----
  saveSettings(): void {
    this.settingsSubmitted.set(true);
    const s = this.settings;
    if (!s.batchSize || s.batchSize < 1 || !s.maxLatency || s.maxLatency < 1) return;
    if (this.api) {
      this.saveProcessing({ batchSize: s.batchSize, maxLatencyMs: s.maxLatency, dedupeSeconds: this.amounts.get(s.dedupeWindow), dropInvalid: s.dropInvalid, backpressure: s.backpressure }, 'Processing settings saved');
      return;
    }
    this.savedSettings = { ...s };
    this.toast.show('Processing settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
