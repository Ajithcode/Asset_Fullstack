import { Component, computed, inject, signal } from '@angular/core';
import { isMockMode } from 'shared-ui';
import { TypeRecords } from '../../../shared/type-records';
import { FormsModule } from '@angular/forms';
import {
  ArrowDown, ArrowUp, Box, Calendar, CalendarCheck, ChartColumn, ChartLine, Circle, CircleCheck, Database, HeartPulse, History, Info,
  LucideAngularModule, Network, Plus, Radio, RefreshCw, Save, ShieldAlert, Snowflake, Target, Trash2, Workflow, X
} from 'lucide-angular';
import { CartesianChart, ChartSeries, Crumb, GaugeChart, MkInsights, MkPageHead, MkToast, RA_COLORS, Toast, dateLabel, dateTimeLabel, num, toneOf } from '../../../kit';
import { TypeBasicInfo, TypeForm, typeFormMissing, PRIORITY_OPTIONS } from '../preventive/type-form';
import {
  ALERT_RULES, AlertRule, CONDITION_PARAMS, CONFIDENCES, DATASETS, DATA_SOURCES, DataSource, EXPECTED_OUTCOMES, FAILURE_CONDITIONS, FailureCondition,
  HORIZONS, HistoryEntry, MODELS, MODEL_TYPES, MONITORED_PARAMS, MonitoredParam, PD_ASSETS, PredictiveAsset, PD_AUTOMATION, PD_CONFIG, PD_FORM, PD_HISTORY,
  PredictiveModel, RECOMMENDED_ACTIONS, RULE_ACTIONS, SEVERITIES, TEAMS, TREND, TREND_LABELS, WO_TEMPLATES
} from './predictive.data';

type Tab = 'general' | 'model' | 'sources' | 'alerts' | 'automation' | 'linked' | 'history';

// Cartesian chart geometry (no y title, single-line labels) used to place the anomaly overlay
const CHART_H = 230;
const PAD_T = 16;
const PAD_B = 29;
const PAD_L = 44;
const PAD_R = 12;
const CHART_MAX = 100;

/** Stands in while the asset list is empty (api mode), so the template never reads a property of undefined. */
const NO_ASSET: PredictiveAsset = { id: '', name: '–', location: '–', type: '–', criticality: '–', health: 0, risk: 0, issue: '–', eta: '–' };

@Component({
  selector: 'mnt-predictive',
  standalone: true,
  imports: [FormsModule, TypeRecords, LucideAngularModule, MkPageHead, MkToast, MkInsights, TypeBasicInfo, CartesianChart, GaugeChart],
  templateUrl: './predictive.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './predictive.css']
})
export class PredictivePage {
  private readonly toast = inject(Toast);

  /** Api mode: the live records of this type (Maintenance service) above the type settings. */
  protected readonly apiMode = !isMockMode();

  readonly crumbs: Crumb[] = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Maintenance Types', link: '/maintenance/maintenance-types' },
    { label: 'Predictive' }
  ];
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'general', label: 'General' },
    { id: 'model', label: 'Condition & Model' },
    { id: 'sources', label: 'Data Sources' },
    { id: 'alerts', label: 'Alerts & Triggers' },
    { id: 'automation', label: 'Work Order Automation' },
    { id: 'linked', label: 'Linked Assets' },
    { id: 'history', label: 'History' }
  ];
  readonly assetsList = PD_ASSETS;
  readonly modelTypes = MODEL_TYPES;
  readonly datasets = DATASETS;
  readonly horizons = HORIZONS;
  readonly confidences = CONFIDENCES;
  readonly actions = RECOMMENDED_ACTIONS;
  readonly conditionParams = CONDITION_PARAMS;
  readonly ruleActions = RULE_ACTIONS;
  readonly severities = SEVERITIES;
  readonly woTemplates = WO_TEMPLATES;
  readonly teams = TEAMS;
  readonly priorities = PRIORITY_OPTIONS;
  readonly outcomes = EXPECTED_OUTCOMES;
  readonly labels = TREND_LABELS;
  readonly chartHeight = CHART_H;
  readonly chartMax = CHART_MAX;

  readonly tab = signal<Tab>('general');
  form: TypeForm = { ...PD_FORM };
  readonly submitted = signal(false);

  readonly assetId = signal(PD_ASSETS[0]?.id ?? '');
  readonly params = signal<MonitoredParam[]>(MONITORED_PARAMS.map((p) => ({ ...p })));
  readonly modelType = signal(PD_CONFIG.modelType);
  readonly dataset = signal(PD_CONFIG.dataset);
  readonly horizon = signal(PD_CONFIG.horizon);
  readonly confidence = signal(PD_CONFIG.confidence);
  readonly conditions = signal<FailureCondition[]>(FAILURE_CONDITIONS.map((c) => ({ ...c })));
  readonly addingCondition = signal(false);
  newCondition: FailureCondition = { parameter: CONDITION_PARAMS[0]!.name, op: '>', value: 0, unit: CONDITION_PARAMS[0]!.unit };
  readonly conditionError = signal('');

  readonly action = signal(PD_CONFIG.action);
  readonly targetDate = signal(PD_CONFIG.targetDate);
  readonly autoWo = signal(PD_CONFIG.autoWo);

  readonly models = signal<PredictiveModel[]>(MODELS.map((m) => ({ ...m })));
  readonly sources = signal<DataSource[]>(DATA_SOURCES.map((s) => ({ ...s })));
  readonly rules = signal<AlertRule[]>(ALERT_RULES.map((r) => ({ ...r })));
  automation = { ...PD_AUTOMATION };
  readonly history = signal<HistoryEntry[]>([...PD_HISTORY]);

  // Drawers
  readonly drawer = signal<'rule' | 'model' | null>(null);
  readonly drawerSubmitted = signal(false);
  ruleDraft: AlertRule = this.blankRule();
  modelDraft: PredictiveModel = this.blankModel();

  readonly asset = computed(() => PD_ASSETS.find((a) => a.id === this.assetId()) ?? PD_ASSETS[0] ?? NO_ASSET);
  readonly activeParams = computed(() => this.params().filter((p) => p.on).length);
  readonly healthStatus = computed(() => {
    const h = this.asset().health;
    return h >= 70 ? 'Normal' : h >= 40 ? 'Watch' : 'Critical';
  });
  /** Failure risk grows with a longer prediction horizon (seed figures are for 7 days) */
  readonly risk = computed(() => Math.min(95, Math.round(this.asset().risk * (1 + (this.horizon() - 7) / 14))));
  readonly connectedSources = computed(() => this.sources().filter((s) => s.connected).length);

  readonly series: ChartSeries[] = [
    { name: 'Vibration (mm/s)', values: TREND.vibration, color: RA_COLORS.red, type: 'line' },
    { name: 'Bearing Temp (°C)', values: TREND.bearingTemp, color: RA_COLORS.blue, type: 'line' },
    { name: 'Motor Current (A)', values: TREND.motorCurrent, color: RA_COLORS.violet, type: 'line' }
  ];

  /** The anomaly is the largest single-step jump in vibration */
  readonly anomalyIndex = (() => {
    const v = TREND.vibration;
    let best = 1;
    for (let i = 1; i < v.length; i++) if (v[i]! - v[i - 1]! > v[best]! - v[best - 1]!) best = i;
    return best;
  })();
  readonly anomalyLabel = TREND_LABELS[this.anomalyIndex]!;
  readonly overlay = (() => {
    const n = TREND_LABELS.length;
    const plotH = CHART_H - PAD_T - PAD_B;
    const x = (share: number) => `calc(${PAD_L}px + (100% - ${PAD_L + PAD_R}px) * ${share.toFixed(4)})`;
    const i = this.anomalyIndex;
    return {
      bandLeft: x((i - 1) / n),
      bandWidth: `calc((100% - ${PAD_L + PAD_R}px) * ${(2 / n).toFixed(4)})`,
      top: PAD_T,
      height: plotH,
      pointLeft: x((i + 0.5) / n),
      pointTop: PAD_T + plotH * (1 - TREND.vibration[i]! / CHART_MAX)
    };
  })();

  readonly num = num;
  readonly toneOf = toneOf;
  readonly icons = {
    Save, Plus, Network, X, ChartColumn, Box, Radio, CircleCheck, Circle, Workflow, HeartPulse, ShieldAlert, Info, CalendarCheck, Calendar,
    Target, ChartLine, ArrowUp, ArrowDown, Trash2, Database, RefreshCw, History, Snowflake
  };

  toggleParam(i: number): void {
    this.params.update((list) => list.map((p, k) => (k === i ? { ...p, on: !p.on } : p)));
  }

  // ===== Failure conditions =====
  conditionText(c: FailureCondition): string {
    return `${c.parameter} ${c.op} ${c.value}${c.unit === '%' || c.unit === '°C' ? '' : ' '}${c.unit}`;
  }

  removeCondition(i: number): void {
    this.conditions.update((list) => list.filter((_, k) => k !== i));
  }

  startCondition(): void {
    this.newCondition = { parameter: CONDITION_PARAMS[0]!.name, op: '>', value: 0, unit: CONDITION_PARAMS[0]!.unit };
    this.conditionError.set('');
    this.addingCondition.set(true);
  }

  onConditionParam(name: string): void {
    this.newCondition.parameter = name;
    this.newCondition.unit = CONDITION_PARAMS.find((p) => p.name === name)?.unit ?? '';
  }

  addCondition(): void {
    const c = this.newCondition;
    if (!(Number(c.value) > 0)) {
      this.conditionError.set('Enter a threshold above 0');
      return;
    }
    if (this.conditions().some((x) => x.parameter === c.parameter && x.op === c.op)) {
      this.conditionError.set(`A "${c.parameter} ${c.op}" condition already exists`);
      return;
    }
    this.conditions.update((list) => [...list, { ...c, value: Number(c.value) }]);
    this.addingCondition.set(false);
  }

  // ===== Data sources =====
  toggleSource(i: number): void {
    this.sources.update((list) => list.map((s, k) => (k === i ? { ...s, connected: !s.connected } : s)));
  }

  syncSource(i: number): void {
    this.sources.update((list) => list.map((s, k) => (k === i ? { ...s, lastSync: dateTimeLabel(), connected: true } : s)));
    this.toast.show(`${this.sources()[i]!.name} synced`);
  }

  // ===== Drawers =====
  private blankRule(): AlertRule {
    return { name: '', parameter: CONDITION_PARAMS[0]!.name, op: '>', value: 0, unit: CONDITION_PARAMS[0]!.unit, action: RULE_ACTIONS[0]!, severity: 'High' };
  }

  private blankModel(): PredictiveModel {
    return { name: '', type: MODEL_TYPES[0]!, dataset: DATASETS[0]!, accuracy: 0, trained: '', status: 'Draft' };
  }

  openDrawer(kind: 'rule' | 'model'): void {
    this.ruleDraft = this.blankRule();
    this.modelDraft = this.blankModel();
    this.drawerSubmitted.set(false);
    this.drawer.set(kind);
  }

  onRuleParam(name: string): void {
    this.ruleDraft.parameter = name;
    this.ruleDraft.unit = CONDITION_PARAMS.find((p) => p.name === name)?.unit ?? '';
  }

  saveRule(): void {
    this.drawerSubmitted.set(true);
    const r = this.ruleDraft;
    if (!r.name.trim() || !(Number(r.value) > 0)) return;
    this.rules.update((list) => [...list, { ...r, name: r.name.trim(), value: Number(r.value) }]);
    this.log('Alert rule created', `${r.name.trim()}: ${r.parameter} ${r.op} ${r.value} ${r.unit}`);
    this.drawer.set(null);
    this.tab.set('alerts');
    this.toast.show(`Rule "${r.name.trim()}" created`);
  }

  deleteRule(i: number): void {
    const r = this.rules()[i]!;
    this.rules.update((list) => list.filter((_, k) => k !== i));
    this.toast.show(`Rule "${r.name}" deleted`);
  }

  saveModel(): void {
    this.drawerSubmitted.set(true);
    const m = this.modelDraft;
    if (!m.name.trim()) return;
    this.models.update((list) => [...list, { ...m, name: m.name.trim(), accuracy: Number(m.accuracy) || 0, trained: dateLabel(), status: 'Draft' }]);
    this.log('Model created', `${m.name.trim()} (${m.type})`);
    this.drawer.set(null);
    this.tab.set('model');
    this.toast.show(`Model "${m.name.trim()}" created as draft`);
  }

  activateModel(i: number): void {
    this.models.update((list) => list.map((m, k) => (k === i ? { ...m, status: m.status === 'Active' ? 'Draft' : 'Active' } : m)));
  }

  // ===== Header actions =====
  private log(title: string, detail: string): void {
    this.history.update((h) => [{ date: dateLabel(), title, detail, by: 'Demo Admin' }, ...h]);
  }

  save(): void {
    this.submitted.set(true);
    const problems = [...typeFormMissing(this.form)];
    if (!this.activeParams()) problems.push('a monitored parameter');
    if (!this.conditions().length) problems.push('a failure condition');
    if (!this.targetDate()) problems.push('target date');
    if (problems.length) {
      this.tab.set('general');
      this.toast.show(`Please complete: ${problems.join(', ')}`);
      return;
    }
    this.log('Maintenance type updated', `${this.form.name} saved`);
    this.toast.show(`${this.form.code} – ${this.form.name} saved`);
  }

  cancel(): void {
    this.form = { ...PD_FORM };
    this.submitted.set(false);
    this.assetId.set(PD_ASSETS[0]?.id ?? '');
    this.params.set(MONITORED_PARAMS.map((p) => ({ ...p })));
    this.modelType.set(PD_CONFIG.modelType);
    this.dataset.set(PD_CONFIG.dataset);
    this.horizon.set(PD_CONFIG.horizon);
    this.confidence.set(PD_CONFIG.confidence);
    this.conditions.set(FAILURE_CONDITIONS.map((c) => ({ ...c })));
    this.addingCondition.set(false);
    this.action.set(PD_CONFIG.action);
    this.targetDate.set(PD_CONFIG.targetDate);
    this.autoWo.set(PD_CONFIG.autoWo);
    this.models.set(MODELS.map((m) => ({ ...m })));
    this.sources.set(DATA_SOURCES.map((s) => ({ ...s })));
    this.rules.set(ALERT_RULES.map((r) => ({ ...r })));
    this.automation = { ...PD_AUTOMATION };
    this.history.set([...PD_HISTORY]);
    this.toast.show('Changes discarded');
  }
}
