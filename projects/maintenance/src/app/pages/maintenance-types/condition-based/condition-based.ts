import { sampleStamp } from 'shared-ui';
import { isMockMode } from 'shared-ui';
import { TypeRecords } from '../../../shared/type-records';
import { Component, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Activity, Box, ChevronDown, ChevronUp, CircleCheck, Download, Gauge, History, Info, LucideAngularModule, LucideIconData, Pencil, Plus, Radio, RefreshCw,
  Save, Search, Settings, Snowflake, Target, Thermometer, Trash2, TriangleAlert, Workflow, X, Zap
} from 'lucide-angular';
import { CartesianChart, ChartSeries, Crumb, MkInsights, MkPageHead, MkToast, RA_COLORS, Toast, dateLabel, dateTimeLabel, downloadCsv, num, toneOf } from '../../../kit';
import { TypeBasicInfo, TypeForm, typeFormMissing } from '../preventive/type-form';
import {
  CB_ASSET, CB_FORM, CB_HISTORY, ConditionParam, ConditionRule, HistoryEntry, LINKED_ASSETS, LIVE_VALUES, LinkedAsset, OUTCOMES, OUTLET_TREND, PARAMS,
  ParamKey, RULES, RULE_ACTIONS, SEVERITIES, TEAMS, TILES, TREND_LABELS, WO_PRIORITIES, WO_RULES, WoRule
} from './condition-based.data';

type Tab = 'general' | 'rules' | 'monitoring' | 'automation' | 'linked' | 'history';

interface RuleRow {
  rule: ConditionRule;
  index: number;
}

interface Breach {
  rule: ConditionRule;
  index: number;
  actual: number;
}

const PARAM_BY_KEY = Object.fromEntries(PARAMS.map((p) => [p.key, p])) as Record<ParamKey, ConditionParam>;

@Component({
  selector: 'mnt-condition-based',
  standalone: true,
  imports: [FormsModule, TypeRecords, NgTemplateOutlet, LucideAngularModule, MkPageHead, MkToast, MkInsights, TypeBasicInfo, CartesianChart],
  templateUrl: './condition-based.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './condition-based.css']
})
export class ConditionBasedPage {
  private readonly toast = inject(Toast);

  /** Api mode: the live records of this type (Maintenance service) above the type settings. */
  protected readonly apiMode = !isMockMode();

  readonly crumbs: Crumb[] = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Maintenance Types', link: '/maintenance/maintenance-types' },
    { label: 'Condition-Based' }
  ];
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'general', label: 'General' },
    { id: 'rules', label: 'Condition Rules' },
    { id: 'monitoring', label: 'Monitoring' },
    { id: 'automation', label: 'Work Order Automation' },
    { id: 'linked', label: 'Linked Assets' },
    { id: 'history', label: 'History' }
  ];
  readonly asset = CB_ASSET;
  readonly params = PARAMS;
  readonly severities = SEVERITIES;
  readonly ruleActions = RULE_ACTIONS;
  readonly teams = TEAMS;
  readonly woPriorities = WO_PRIORITIES;
  readonly outcomes = OUTCOMES;
  readonly trendLabels = TREND_LABELS;
  readonly tileIcons: Record<string, LucideIconData> = { outletTemp: Thermometer, diffPressure: Gauge, vibration: Activity, motorCurrent: Zap };

  readonly tab = signal<Tab>('general');
  form: TypeForm = { ...CB_FORM };
  readonly submitted = signal(false);

  readonly live = signal<Record<ParamKey, number>>({ ...LIVE_VALUES });
  readonly lastUpdated = signal(sampleStamp(0, '09:42'));
  readonly rules = signal<ConditionRule[]>(RULES.map((r) => ({ ...r })));
  readonly woRules = signal<WoRule[]>(WO_RULES.map((r) => ({ ...r })));
  readonly linked = signal<LinkedAsset[]>(LINKED_ASSETS.map((a) => ({ ...a })));
  readonly history = signal<HistoryEntry[]>([...CB_HISTORY]);

  // Rules tab filters
  readonly ruleSearch = signal('');
  readonly severityFilter = signal('');

  // Drawers and menus
  readonly drawer = signal<'rule' | 'wo' | null>(null);
  readonly drawerSubmitted = signal(false);
  readonly editingId = signal<number | null>(null);
  ruleDraft: ConditionRule = this.blankRule();
  woDraft: WoRule = this.blankWoRule();
  readonly exportOpen = signal(false);

  readonly tiles = computed(() => TILES.filter((t) => PARAM_BY_KEY[t.key]).map((t) => ({ ...t, param: PARAM_BY_KEY[t.key], value: this.live()[t.key], bad: this.breaches().some((b) => b.rule.param === t.key) })));

  /** Rules whose condition holds for the current live readings */
  readonly breaches = computed<Breach[]>(() =>
    this.rules().flatMap((rule, index) => {
      const actual = this.ruleReading(rule.param);
      const hit = rule.op === '>' ? actual > rule.value : actual < rule.value;
      return hit ? [{ rule, index, actual }] : [];
    })
  );

  readonly statusText = computed(() => {
    const b = this.breaches();
    if (!b.length) return 'All parameters are within defined thresholds.';
    return b.map((x) => `Rule ${x.index + 1} breached: ${this.paramName(x.rule.param)} ${this.fmtRule(x.rule.param, x.actual)} ${PARAM_BY_KEY[x.rule.param].ruleUnit} (${this.conditionText(x.rule)})`).join(' · ');
  });

  readonly ruleRows = computed<RuleRow[]>(() => this.rules().map((rule, index) => ({ rule, index })));

  readonly filteredRules = computed<RuleRow[]>(() => {
    const q = this.ruleSearch().trim().toLowerCase();
    const sev = this.severityFilter();
    return this.ruleRows().filter(({ rule }) => (!sev || rule.severity === sev) && (!q || `${this.paramName(rule.param)} ${rule.action} ${this.conditionText(rule)}`.toLowerCase().includes(q)));
  });

  /** Threshold line follows the Outlet Water Temperature "greater than" rule */
  readonly outletThreshold = computed(() => this.rules().find((r) => r.param === 'outletTemp' && r.op === '>')?.value ?? null);

  readonly trendSeries = computed<ChartSeries[]>(() => {
    const series: ChartSeries[] = [{ name: 'Outlet Water Temp (°C)', values: OUTLET_TREND, color: RA_COLORS.blue, type: 'line', area: true }];
    const t = this.outletThreshold();
    if (t !== null) series.push({ name: `Trigger Threshold (${t} °C)`, values: OUTLET_TREND.map(() => t), color: RA_COLORS.orange, type: 'line', dashed: true });
    return series;
  });
  readonly trendMax = computed(() => Math.max(16, Math.ceil(((this.outletThreshold() ?? 0) + 4) / 2) * 2));

  readonly num = num;
  readonly toneOf = toneOf;
  readonly icons = {
    Save, Plus, Settings, Download, ChevronUp, ChevronDown, Box, Radio, CircleCheck, Target, Pencil, Trash2, Activity, TriangleAlert, RefreshCw,
    Info, X, Search, Workflow, History, Snowflake
  };

  paramName(key: ParamKey): string {
    return PARAM_BY_KEY[key].ruleLabel;
  }

  /** Live reading in the unit the rules use (motor current as % of rated) */
  ruleReading(key: ParamKey): number {
    const p = PARAM_BY_KEY[key];
    const v = this.live()[key];
    return p.rated ? (v / p.rated) * 100 : v;
  }

  fmtRule(key: ParamKey, v: number): string {
    const p = PARAM_BY_KEY[key];
    return p.unit === 'bar' ? num(v, 1) : num(v, Number.isInteger(v) ? 0 : p.rated ? 0 : 1);
  }

  conditionText(r: ConditionRule): string {
    const p = PARAM_BY_KEY[r.param];
    return `${r.op} ${this.fmtRule(r.param, r.value)} ${p.ruleUnit}${r.duration ? ` for ${r.duration} min` : ''}`;
  }

  liveText(key: ParamKey): string {
    const p = PARAM_BY_KEY[key];
    return `${num(this.live()[key], p.decimals)} ${p.unit}`;
  }

  rulesFor(key: ParamKey): string {
    const list = this.rules().filter((r) => r.param === key);
    return list.length ? list.map((r) => this.conditionText(r)).join(', ') : '—';
  }

  /** Types the rows handed to the shared rules table template */
  asRows(rows: RuleRow[]): RuleRow[] {
    return rows;
  }

  isRuleBreached(rule: ConditionRule): boolean {
    return this.breaches().some((b) => b.rule.id === rule.id);
  }

  isBreached(key: ParamKey): boolean {
    return this.breaches().some((b) => b.rule.param === key);
  }

  /** Simulates a new sensor poll: each reading drifts a little within its range */
  refresh(): void {
    this.live.update((values) => {
      const next = { ...values };
      for (const p of PARAMS) {
        const [lo, hi] = p.range;
        const drift = (Math.random() - 0.5) * (hi - lo) * 0.35;
        const factor = Math.pow(10, p.decimals);
        next[p.key] = Math.round(Math.min(hi, Math.max(lo, values[p.key] + drift)) * factor) / factor;
      }
      return next;
    });
    this.lastUpdated.set(dateTimeLabel());
    const b = this.breaches().length;
    this.toast.show(b ? `${b} rule${b > 1 ? 's' : ''} breached` : 'Readings refreshed – all within thresholds');
  }

  // ===== Rules drawer =====
  private blankRule(): ConditionRule {
    return { id: 0, param: 'outletTemp', op: '>', value: 0, duration: 0, severity: 'Medium', action: RULE_ACTIONS[0]! };
  }

  private blankWoRule(): WoRule {
    return { name: '', severity: 'High', priority: 'High', team: TEAMS[0]!, escalate: false };
  }

  addRule(): void {
    this.ruleDraft = this.blankRule();
    this.editingId.set(null);
    this.drawerSubmitted.set(false);
    this.drawer.set('rule');
  }

  editRule(rule: ConditionRule): void {
    this.ruleDraft = { ...rule };
    this.editingId.set(rule.id);
    this.drawerSubmitted.set(false);
    this.drawer.set('rule');
  }

  ruleUnit(key: ParamKey): string {
    return PARAM_BY_KEY[key].ruleUnit;
  }

  saveRule(): void {
    this.drawerSubmitted.set(true);
    const d = this.ruleDraft;
    if (!(Number(d.value) > 0) || Number(d.duration) < 0) return;
    const rule: ConditionRule = { ...d, value: Number(d.value), duration: Number(d.duration) || 0 };
    const id = this.editingId();
    if (id === null) {
      rule.id = Math.max(0, ...this.rules().map((r) => r.id)) + 1;
      this.rules.update((list) => [...list, rule]);
      this.log('Rule added', `${this.paramName(rule.param)} ${this.conditionText(rule)}`);
      this.toast.show('Condition rule added');
    } else {
      this.rules.update((list) => list.map((r) => (r.id === id ? rule : r)));
      this.log('Rule updated', `${this.paramName(rule.param)} ${this.conditionText(rule)}`);
      this.toast.show('Condition rule updated');
    }
    this.drawer.set(null);
  }

  deleteRule(rule: ConditionRule): void {
    this.rules.update((list) => list.filter((r) => r.id !== rule.id));
    this.log('Rule deleted', `${this.paramName(rule.param)} ${this.conditionText(rule)}`);
    this.toast.show(`Rule "${this.paramName(rule.param)}" deleted`);
  }

  // ===== Work order rules =====
  openWoRule(): void {
    this.woDraft = this.blankWoRule();
    this.drawerSubmitted.set(false);
    this.drawer.set('wo');
  }

  saveWoRule(): void {
    this.drawerSubmitted.set(true);
    if (!this.woDraft.name.trim()) return;
    const rule = { ...this.woDraft, name: this.woDraft.name.trim() };
    this.woRules.update((list) => [...list, rule]);
    this.log('Work order rule created', `${rule.name}: ${rule.severity} → ${rule.priority} priority WO for ${rule.team}`);
    this.drawer.set(null);
    this.tab.set('automation');
    this.toast.show(`Work order rule "${rule.name}" created`);
  }

  toggleEscalate(i: number): void {
    this.woRules.update((list) => list.map((r, k) => (k === i ? { ...r, escalate: !r.escalate } : r)));
  }

  deleteWoRule(i: number): void {
    this.woRules.update((list) => list.filter((_, k) => k !== i));
  }

  toggleLinked(i: number): void {
    this.linked.update((list) => list.map((a, k) => (k === i ? { ...a, status: a.status === 'Monitoring' ? 'Paused' : 'Monitoring' } : a)));
  }

  // ===== Export =====
  exportRules(): void {
    this.exportOpen.set(false);
    downloadCsv(
      'condition-rules',
      ['#', 'Parameter', 'Condition (Trigger)', 'Severity', 'Action'],
      this.rules().map((r, i) => [i + 1, this.paramName(r.param), this.conditionText(r), r.severity, r.action])
    );
  }

  exportReadings(): void {
    this.exportOpen.set(false);
    downloadCsv(
      'condition-readings',
      ['Parameter', 'Value', 'Unit', 'Rules', 'Status'],
      PARAMS.map((p) => [p.label, this.live()[p.key], p.unit, this.rulesFor(p.key), this.isBreached(p.key) ? 'Breached' : 'Normal'])
    );
  }

  // ===== Header =====
  private log(title: string, detail: string): void {
    this.history.update((h) => [{ date: dateLabel(), title, detail, by: 'Demo Admin' }, ...h]);
  }

  save(): void {
    this.submitted.set(true);
    const problems = [...typeFormMissing(this.form)];
    if (!this.rules().length) problems.push('at least one condition rule');
    if (problems.length) {
      this.tab.set('general');
      this.toast.show(`Please complete: ${problems.join(', ')}`);
      return;
    }
    this.log('Maintenance type updated', `${this.form.name} saved with ${this.rules().length} rules`);
    this.toast.show(`${this.form.code} – ${this.form.name} saved`);
  }
}
