import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Activity, ArrowRight, Bell, ChartColumn, ChartSpline, CircleCheck, Clock, CodeXml, Cpu, Database, FileText, Layers, LucideAngularModule, LucideIconData,
  Mail, Plus, RadioTower, Settings, Settings2, Share2, Shuffle, TriangleAlert, Trash2, Wrench, X
} from 'lucide-angular';
import { CartesianChart, ChartSeries, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, num } from '../../../kit';
import { EngineTab, IOT_CRUMBS, IOT_ROUTES, SpsEngineTabs } from '../iot-common';
import {
  HEADLINE, LIVE_LABELS, LIVE_VALUES, OUTPUTS, Output, OutputIcon, PROCESSED_VALUES, ProcessingRule, RETENTIONS, RULES, RULE_ACTIONS, RuleAction, STAGES,
  STORAGE, Stage, StageKey, StorageTier, TRANSFORMATIONS, Transformation, WINDOWS
} from './data-processing.data';

interface RuleForm { name: string; condition: string; action: RuleAction; }
interface SettingsForm { batchSize: number | null; maxLatency: number | null; dedupeWindow: string; dropInvalid: boolean; backpressure: boolean; }

const STAGE_ICONS: Record<StageKey, LucideIconData> = { ingest: RadioTower, normalize: Settings2, enrich: Layers, process: Cpu, distribute: Share2 };
const ACTION_ICONS: Record<RuleAction, LucideIconData> = { 'Create Alert': Bell, 'Notify Team': Mail, 'Raise Incident': TriangleAlert, 'Create Work Order': Wrench };
const OUTPUT_ICONS: Record<OutputIcon, LucideIconData> = { storage: Database, modules: ChartColumn, api: CodeXml, external: Layers };
const blankRule = (): RuleForm => ({ name: '', condition: '', action: 'Create Alert' });
const blankSettings = (): SettingsForm => ({ batchSize: 500, maxLatency: 1000, dedupeWindow: '30 sec', dropInvalid: false, backpressure: true });

@Component({
  selector: 'sps-iot-data-processing',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkKpis, MkToast, SpsEngineTabs, CartesianChart],
  templateUrl: './data-processing.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './data-processing.css']
})
export class DataProcessingPage {
  private readonly toast = inject(Toast);

  protected readonly icons = { ArrowRight, CircleCheck, Plus, Trash2, X, Shuffle, Activity, Database, Share2, Settings, FileText, ChartSpline, Cpu };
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
  protected readonly stages = STAGES;
  protected readonly stageIcons = STAGE_ICONS;
  protected readonly actionIcons = ACTION_ICONS;
  protected readonly outputIcons = OUTPUT_ICONS;
  protected readonly actions = RULE_ACTIONS;
  protected readonly retentions = RETENTIONS;
  protected readonly windows = WINDOWS;
  protected readonly num = num;
  protected readonly liveLabels = LIVE_LABELS;
  protected readonly compactK = (v: number) => (v >= 1000 ? `${Math.round(v / 1000)}K` : String(v));

  readonly tab = signal('processing');
  readonly stage = signal<Stage>(STAGES[0]);

  readonly rules = signal<ProcessingRule[]>(RULES.map((r) => ({ ...r })));
  readonly transformations = signal<Transformation[]>(TRANSFORMATIONS.map((t) => ({ ...t })));
  readonly outputs = signal<Output[]>(OUTPUTS.map((o) => ({ ...o })));
  readonly activeRules = computed(() => this.rules().filter((r) => r.enabled).length);

  readonly healthy = computed(() => this.outputs().every((o) => o.active) && this.transformations().every((t) => t.enabled));

  readonly kpis = computed<Kpi[]>(() => [
    { label: 'Ingestion Rate', value: num(HEADLINE.ingestion), suffix: 'msgs/sec', icon: Database, tone: 'white', delta: HEADLINE.ingestionDelta, deltaGood: true },
    { label: 'Processing Rate', value: num(HEADLINE.processing), suffix: 'msgs/sec', icon: Layers, tone: 'white', delta: HEADLINE.processingDelta, deltaGood: true },
    { label: 'Avg. Processing Latency', value: HEADLINE.latency, icon: Clock, tone: 'white', delta: HEADLINE.latencyDelta, deltaGood: true },
    { label: 'Data Processed (24h)', value: HEADLINE.processed, suffix: HEADLINE.processedUnit, icon: FileText, tone: 'white' },
    { label: 'Processing Health', value: this.healthy() ? 'Healthy' : 'Degraded', icon: this.healthy() ? CircleCheck : TriangleAlert, tone: this.healthy() ? 'green' : 'amber' }
  ]);

  readonly liveSeries: ChartSeries[] = [{ name: 'Processed', values: LIVE_VALUES, color: RA_COLORS.violet, type: 'line', area: true }];
  readonly streamSeries: ChartSeries[] = [
    { name: 'Ingested', values: LIVE_VALUES, color: RA_COLORS.purple, type: 'line' },
    { name: 'Processed', values: PROCESSED_VALUES, color: RA_COLORS.green, type: 'line', dashed: true }
  ];
  readonly liveNow = LIVE_VALUES[LIVE_VALUES.length - 1];

  // Rule form
  readonly ruleOpen = signal(false);
  readonly ruleSubmitted = signal(false);
  ruleForm: RuleForm = blankRule();

  // Storage + settings
  storage: StorageTier[] = STORAGE.map((s) => ({ ...s }));
  private savedStorage: StorageTier[] = STORAGE.map((s) => ({ ...s }));
  settings: SettingsForm = blankSettings();
  private savedSettings: SettingsForm = blankSettings();
  readonly settingsSubmitted = signal(false);

  // ----- rules -----
  toggleRule(r: ProcessingRule): void {
    this.rules.update((list) => list.map((x) => (x === r ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`${r.name} ${r.enabled ? 'disabled' : 'enabled'}`);
  }

  removeRule(r: ProcessingRule): void {
    this.rules.update((list) => list.filter((x) => x !== r));
    this.toast.show(`Rule deleted: ${r.name}`);
  }

  saveRule(): void {
    this.ruleSubmitted.set(true);
    const f = this.ruleForm;
    if (!f.name.trim() || !f.condition.trim()) return;
    this.rules.update((list) => [...list, { name: f.name.trim(), condition: f.condition.trim(), action: f.action, enabled: true, hits24h: 0 }]);
    this.toast.show(`Rule added: ${f.name.trim()}`);
    this.cancelRule();
  }

  cancelRule(): void {
    this.ruleForm = blankRule();
    this.ruleSubmitted.set(false);
    this.ruleOpen.set(false);
  }

  // ----- transformations / outputs -----
  toggleTransformation(t: Transformation): void {
    this.transformations.update((list) => list.map((x) => (x === t ? { ...x, enabled: !x.enabled } : x)));
    this.toast.show(`${t.name} ${t.enabled ? 'bypassed' : 'enabled'}`);
  }

  toggleOutput(o: Output): void {
    this.outputs.update((list) => list.map((x) => (x === o ? { ...x, active: !x.active } : x)));
    this.toast.show(`${o.name} ${o.active ? 'paused' : 'activated'}`);
  }

  // ----- storage -----
  saveStorage(): void {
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
    this.savedSettings = { ...s };
    this.toast.show('Processing settings saved');
  }

  cancelSettings(): void {
    this.settings = { ...this.savedSettings };
    this.settingsSubmitted.set(false);
  }
}
