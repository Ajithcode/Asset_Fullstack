import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ArrowRight, Bell, BriefcaseBusiness, ChartColumn, Check, CircleArrowUp, CircleCheck, Clock, Download, FileText, Hourglass, Layers, LucideAngularModule,
  LucideIconData, Network, Pencil, Plus, Search, Target, Timer, Trash2, TrendingUp, TriangleAlert, User, Users, Wrench, X, Box, ChartLine
} from 'lucide-angular';
import { CartesianChart, GaugeChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num, pct, toneOf } from '../../../kit';
import { ALL_HOURS, Choice, templateLevels } from '../workflow-api';
import { WorkflowStore } from '../workflow-store';
import { WF_ROUTES, WfTab, WfTabs, wfCrumbs } from '../workflow-common';
import {
  CHANNELS, COMPLIANCE_TREND, ESCALATION_TEMPLATES, EscalationLevel, LADDER, MODULES, PolicyIcon, SEED_VIOLATIONS, SLA_KPI_BASE, SLA_LIBRARY,
  START_EVENTS, STOP_EVENTS, SlaPolicy, Violation, seedPolicies
} from './sla-escalation.data';

type TabKey = 'rules' | 'escalation' | 'monitor' | 'breaches' | 'reports';
type DetailTab = 'general' | 'target' | 'escalation' | 'notifications';
type DrawerKind = 'create' | 'library' | 'templates';

interface RuleForm {
  name: string;
  module: string;
  workflow: string;
  targetHrs: number | null;
  template: string;
}

const POLICY_ICONS: Record<PolicyIcon, LucideIconData> = { wrench: Wrench, alert: TriangleAlert, box: Box, file: FileText, users: Users, target: Target, trash: Trash2 };
const LEVEL_ICONS: LucideIconData[] = [User, Users, BriefcaseBusiness, Network, User];
const EMPTY_RULE: RuleForm = { name: '', module: '', workflow: '', targetHrs: 24, template: ESCALATION_TEMPLATES[0].name };

/** Shown while there is no rule (api mode) */
const NO_POLICY: SlaPolicy = {
  id: '', name: 'No SLA rule yet', icon: 'file', status: 'Inactive', module: '', workflow: '', targetHrs: 0, startEvent: '', stopEvent: '', warnAtPct: 80, businessHours: '', exclude: '',
  autoEscalation: true, notifyOnBreach: true, channels: [], recipients: '', levels: []
};

function clone(p: SlaPolicy): SlaPolicy {
  return { ...p, channels: [...(p.channels ?? [])], levels: (p.levels ?? []).map((l) => ({ ...l })) };
}

@Component({
  selector: 'sps-workflow-sla-escalation',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, WfTabs, CartesianChart, GaugeChart],
  templateUrl: './sla-escalation.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../workflow-common.css', './sla-escalation.css']
})
export class SlaEscalationPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(WorkflowStore);
  protected readonly api = this.store.api;

  protected readonly crumbs = wfCrumbs('SLA & Escalation');
  protected readonly icons = { Clock, Layers, Network, Plus, Search, FileText, Pencil, CircleCheck, ArrowRight, X, Trash2, CircleArrowUp, Check, Download, Bell };
  protected readonly tabs: WfTab[] = [
    { label: 'SLA Rules', icon: FileText, key: 'rules' },
    { label: 'Escalation', icon: Network, key: 'escalation' },
    { label: 'SLA Monitor', icon: ChartColumn, key: 'monitor' },
    { label: 'Breaches & Alerts', icon: Bell, key: 'breaches' },
    { label: 'Reports', icon: ChartLine, key: 'reports' }
  ];
  protected readonly instancesRoute = WF_ROUTES.instances;
  protected readonly modules = computed(() => (this.api ? this.store.modules() : MODULES));
  protected readonly channels = this.api ? CHANNELS.filter((c) => c !== 'Microsoft Teams') : CHANNELS;
  protected readonly startEvents = this.api ? ['Task assigned'] : START_EVENTS;
  protected readonly stopEvents = this.api ? ['Task completed'] : STOP_EVENTS;
  protected readonly workflows = computed<Choice[]>(() => (this.store.options()?.workflows ?? []).map((w) => ({ key: w.code, name: w.name })));
  protected readonly calendars = computed<Choice[]>(() => [{ key: '', name: ALL_HOURS }, ...this.store.calendars().map((c) => ({ key: c.code, name: c.name }))]);
  protected readonly library = SLA_LIBRARY;
  protected readonly templates = computed(() =>
    this.api ? [...this.store.templates().map((t) => ({ name: t.name, levels: templateLevels(t) })), ...ESCALATION_TEMPLATES] : ESCALATION_TEMPLATES);

  protected readonly toneOf = toneOf;
  protected readonly policyIcon = (k: PolicyIcon) => POLICY_ICONS[k];
  protected readonly levelIcon = (i: number) => LEVEL_ICONS[i % LEVEL_ICONS.length];

  // ----- State -----
  private readonly mockPolicies = signal<SlaPolicy[]>(seedPolicies());
  protected readonly policies = computed(() => (this.api ? this.store.policies() : this.mockPolicies()));
  private readonly mockViolations = signal<Violation[]>(SEED_VIOLATIONS);
  protected readonly violations = computed(() => (this.api ? this.store.violations() : this.mockViolations()));
  protected readonly tab = signal<TabKey>('escalation');
  protected readonly policyQuery = signal('');
  protected readonly selectedId = signal(this.api ? '' : 'SLA-001');
  protected readonly detailTab = signal<DetailTab>('general');
  protected readonly editing = signal(false);
  /** Api mode never reads the sample policies (the a360demo build empties them) */
  protected draft: SlaPolicy = clone(this.api ? NO_POLICY : seedPolicies()[0] ?? NO_POLICY);
  protected draftTried = false;

  protected readonly drawer = signal<DrawerKind | null>(null);
  protected rule: RuleForm = { ...EMPTY_RULE };
  protected ruleTried = false;

  protected readonly breachFilters: ('All' | Violation['status'])[] = this.api ? ['All', 'Breached', 'Escalated', 'At Risk', 'Resolved'] : ['All', 'Escalated', 'At Risk', 'Resolved'];
  protected readonly breachFilter = signal<'All' | Violation['status']>('All');

  constructor() {
    this.store.open('sla');
  }

  // ----- Derived -----
  protected readonly filteredPolicies = computed(() => {
    const q = this.policyQuery().trim().toLowerCase();
    return this.policies().filter((p) => !q || `${p.name} ${p.module} ${p.workflow}`.toLowerCase().includes(q));
  });
  protected readonly selected = computed(() => this.policies().find((p) => p.id === this.selectedId()) ?? this.policies()[0] ?? NO_POLICY);
  /** What the right panel shows: the draft while editing */
  protected view(): SlaPolicy {
    return this.editing() ? this.draft : this.selected();
  }

  protected readonly openViolations = computed(() => this.violations().filter((v) => v.status !== 'Resolved'));
  protected readonly breachRows = computed(() => this.violations().filter((v) => this.breachFilter() === 'All' || v.status === this.breachFilter()));

  private countOf(list: Violation[], s: Violation['status']): number {
    return list.filter((v) => v.status === s).length;
  }

  protected levelName(v: Violation): string {
    return v.levelName ?? LADDER[v.level - 1];
  }

  /** "+6 hrs" late, or how long is left */
  protected delay(v: Violation): string {
    const hrs = Math.abs(v.delayHrs);
    return v.delayHrs < 0 ? `in ${hrs} hrs` : `+${hrs} ${hrs === 1 ? 'hr' : 'hrs'}`;
  }

  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const o = this.store.overview();
      const gain = o?.improvement;
      return [
        { label: 'SLA Compliance', value: this.compliance().text, icon: Target, tone: 'green' },
        { label: 'Completed within SLA', value: o ? num(o.completedWithin) : '—', icon: CircleCheck, tone: 'green' },
        { label: 'SLA Breach', value: o ? num(o.breached) : '—', icon: TriangleAlert, tone: 'red' },
        { label: 'At Risk', value: o ? num(o.atRisk) : '—', icon: Hourglass, tone: 'amber' },
        { label: 'Avg. Resolution Time', value: o?.averageResolutionHours == null ? '—' : `${o.averageResolutionHours} hrs`, icon: Timer, tone: 'blue' },
        { label: '% Improvement (vs. last month)', value: gain == null ? '—' : `${gain > 0 ? '+' : ''}${gain}%`, icon: TrendingUp, tone: gain != null && gain < 0 ? 'red' : 'green' }
      ];
    }
    const v = this.violations();
    const breach = SLA_KPI_BASE.breach + this.countOf(v, 'Escalated') - this.countOf(SEED_VIOLATIONS, 'Escalated');
    const atRisk = SLA_KPI_BASE.atRisk + this.countOf(v, 'At Risk') - this.countOf(SEED_VIOLATIONS, 'At Risk');
    const resolved = this.countOf(v, 'Resolved');
    return [
      { label: 'SLA Compliance', value: pct(SLA_KPI_BASE.compliance), icon: Target, tone: 'green' },
      { label: 'Completed within SLA', value: num(SLA_KPI_BASE.completedWithin + resolved), icon: CircleCheck, tone: 'green' },
      { label: 'SLA Breach', value: num(breach), icon: TriangleAlert, tone: 'red' },
      { label: 'At Risk (Due < 4 hrs)', value: num(atRisk), icon: Hourglass, tone: 'amber' },
      { label: 'Avg. Resolution Time', value: `${SLA_KPI_BASE.avgResolutionHrs} hrs`, icon: Timer, tone: 'blue' },
      { label: '% Improvement (vs. last month)', value: `+${SLA_KPI_BASE.improvement}%`, icon: TrendingUp, tone: 'green' }
    ];
  });

  protected rangeOf(levels: EscalationLevel[], i: number): string {
    const start = i === 0 ? 0 : levels[i - 1].upTo ?? 0;
    const end = levels[i].upTo;
    if (i === 0) return `0 – ${end ?? '∞'} hrs`;
    return end === null ? `> ${start} hrs` : `> ${start} – ${end} hrs`;
  }

  protected levelsSummary(p: SlaPolicy): string {
    const short = (r: string) => r.replace('Operations', 'Ops').replace('Department', 'Dept.');
    return `${p.levels.length} Levels (${p.levels[0]?.role ?? '—'} → ${short(p.levels[p.levels.length - 1]?.role ?? '—')})`;
  }

  protected readonly compliance = computed(() => {
    const value = this.api ? this.store.overview()?.compliance ?? null : SLA_KPI_BASE.compliance;
    return { value: value ?? 0, text: value === null ? '—' : pct(value) };
  });

  /** Months without any measured task are left out: they have no compliance */
  protected readonly trend = computed(() => {
    if (!this.api) return COMPLIANCE_TREND;
    const months = (this.store.overview()?.trend ?? []).filter((m) => m.compliance !== null);
    return { labels: months.map((m) => m.month), compliance: months.map((m) => m.compliance ?? 0), breaches: months.map((m) => m.breaches) };
  });
  protected readonly trendSeries = computed(() => [
    { name: 'Breaches', values: this.trend().breaches, color: RA_COLORS.red },
    { name: 'Compliance %', values: this.trend().compliance, color: RA_COLORS.green, type: 'line' as const, axis: 'right' as const }
  ]);

  // ----- Selection / tabs -----
  protected setTab(key: string): void {
    this.tab.set(key as TabKey);
  }

  protected selectPolicy(p: SlaPolicy): void {
    if (this.editing()) this.cancelEdit();
    this.selectedId.set(p.id);
  }

  protected openLevel(): void {
    this.detailTab.set('escalation');
  }

  // ----- Edit policy -----
  protected startEdit(): void {
    if (!this.selected().id) return;
    this.selectedId.set(this.selected().id);
    this.draft = clone(this.selected());
    this.draftTried = false;
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    this.draft = clone(this.selected());
    this.draftTried = false;
    this.editing.set(false);
  }

  protected setWorkflow(code: string): void {
    this.draft.workflowCode = code;
    this.draft.workflow = this.workflows().find((w) => w.key === code)?.name ?? code;
  }

  protected setCalendar(code: string): void {
    this.draft.calendarCode = code;
    this.draft.businessHours = this.calendars().find((c) => c.key === code)?.name ?? code;
    this.draft.exclude = code ? 'Non-working hours and holidays of the calendar' : 'Nothing';
  }

  /** One change to a saved rule, outside the edit form */
  private change(p: SlaPolicy, part: Partial<SlaPolicy>, said: string): void {
    this.store.savePolicy({ ...clone(p), ...part }, () => {
      if (this.editing() && this.draft.id === p.id) Object.assign(this.draft, part);  // the open form keeps it
      this.toast.show(said);
    });
  }

  protected draftValid(): boolean {
    const d = this.draft;
    return !!d.name.trim() && !!d.module && !!d.workflow.trim() && d.targetHrs > 0 && d.levels.length > 0 && d.levels.every((l) => l.role.trim());
  }

  protected saveEdit(): void {
    this.draftTried = true;
    if (!this.draftValid()) {
      this.toast.show('Fix the highlighted fields before saving');
      return;
    }
    const saved = clone(this.draft);
    saved.levels = saved.levels.map((l, i, all) => ({ ...l, upTo: i === all.length - 1 ? null : l.upTo ?? 0 }));
    if (this.api) {
      const sent = JSON.stringify(this.draft);
      this.store.savePolicy(saved, () => {
        if (this.draft.id === saved.id && JSON.stringify(this.draft) === sent) this.editing.set(false);
        this.toast.show(`${saved.name} saved`);
      });
      return;
    }
    this.mockPolicies.update((list) => list.map((p) => (p.id === saved.id ? saved : p)));
    this.editing.set(false);
    this.toast.show(`${saved.name} saved`);
  }

  protected addLevel(): void {
    const levels = this.draft.levels;
    const last = levels[levels.length - 1];
    const prevEnd = levels.length > 1 ? levels[levels.length - 2].upTo ?? 0 : 0;
    if (last) last.upTo = prevEnd + 8;
    levels.push({ role: '', upTo: null });
  }

  protected removeLevel(i: number): void {
    this.draft.levels.splice(i, 1);
    const last = this.draft.levels[this.draft.levels.length - 1];
    if (last) last.upTo = null;
  }

  protected toggleChannel(c: string): void {
    const list = this.draft.channels;
    this.draft.channels = list.includes(c) ? list.filter((x) => x !== c) : [...list, c];
  }

  /** Toggles in the details panel apply straight away (outside edit mode) */
  protected setFlag(flag: 'autoEscalation' | 'notifyOnBreach', value: boolean): void {
    if (this.editing()) {
      this.draft[flag] = value;
      return;
    }
    const p = this.selected();
    const said = `${flag === 'autoEscalation' ? 'Auto escalation' : 'Notify on breach'} ${value ? 'enabled' : 'disabled'} for ${p.name}`;
    if (this.api) {
      this.change(p, { [flag]: value }, said);
      return;
    }
    this.mockPolicies.update((list) => list.map((x) => (x.id === p.id ? { ...x, [flag]: value } : x)));
    this.toast.show(said);
  }

  protected toggleStatus(p: SlaPolicy): void {
    const status = p.status === 'Active' ? 'Inactive' : 'Active';
    if (this.api) {
      this.change(p, { status }, `${p.name} is now ${status}`);
      return;
    }
    this.mockPolicies.update((list) => list.map((x) => (x.id === p.id ? { ...x, status } : x)));
    this.toast.show(`${p.name} is now ${status}`);
  }

  protected deletePolicy(p: SlaPolicy): void {
    if (this.api) {
      this.store.deletePolicy(p.id, () => {
        if (this.draft.id === p.id) this.editing.set(false);
        this.toast.show(`${p.name} deleted`);
      });
      return;
    }
    if (this.policies().length <= 1) {
      this.toast.show('At least one SLA policy is required');
      return;
    }
    this.mockPolicies.update((list) => list.filter((x) => x.id !== p.id));
    if (this.selectedId() === p.id) this.selectedId.set(this.policies()[0]?.id ?? '');
    this.toast.show(`${p.name} deleted`);
  }

  protected editFromRules(p: SlaPolicy): void {
    this.selectedId.set(p.id);
    this.tab.set('escalation');
    this.detailTab.set('general');
    this.startEdit();
  }

  // ----- Violations -----
  protected escalate(v: Violation): void {
    if (this.api) {
      if (!v.canEscalate) this.toast.show(`${v.instance} can't be escalated further`);
      else this.store.escalate(v, (r) => this.toast.show(`${v.instance} escalated to L${r.level} – ${r.levelName}`));
      return;
    }
    if (v.level >= LADDER.length) {
      this.toast.show(`${v.instance} is already at the top level`);
      return;
    }
    this.mockViolations.update((list) => list.map((x) => (x === v ? { ...x, level: x.level + 1, status: 'Escalated' } : x)));
    this.toast.show(`${v.instance} escalated to L${v.level + 1} – ${LADDER[v.level]}`);
  }

  protected resolve(v: Violation): void {
    if (this.api) {
      this.store.resolve(v, () => this.toast.show(`${v.instance} marked as resolved`));
      return;
    }
    this.mockViolations.update((list) => list.map((x) => (x === v ? { ...x, status: 'Resolved' } : x)));
    this.toast.show(`${v.instance} marked as resolved`);
  }

  // ----- Drawers -----
  protected openCreate(prefill?: { name: string; module: string; targetHrs: number }): void {
    this.rule = { ...EMPTY_RULE, template: this.templates()[0].name, ...(prefill ? { name: prefill.name, module: prefill.module, targetHrs: prefill.targetHrs } : {}) };
    this.ruleTried = false;
    this.drawer.set('create');
  }

  protected createRule(): void {
    this.ruleTried = true;
    const r = this.rule;
    if (!r.name.trim() || !r.module || !r.workflow.trim() || !r.targetHrs || r.targetHrs <= 0) return;
    const levels = (this.templates().find((t) => t.name === r.template) ?? this.templates()[0]).levels.map((l) => ({ ...l }));
    if (this.api) {
      const created: SlaPolicy = {
        ...NO_POLICY, name: r.name.trim(), status: 'Active', module: r.module, workflowCode: r.workflow, targetHrs: r.targetHrs, levels, channels: ['In-App'], recipients: 'Assignee',
        calendarCode: this.store.calendars().find((c) => c.isDefault)?.code ?? ''
      };
      this.store.savePolicy(created, (id) => {
        this.selectedId.set(id);
        this.editing.set(false);
        this.drawer.set(null);
        this.tab.set('escalation');
        this.toast.show(`SLA rule "${created.name}" created`);
      });
      return;
    }
    const ids = this.policies().map((p) => Number(p.id.slice(4)));
    const id = `SLA-${String(Math.max(0, ...ids) + 1).padStart(3, '0')}`;
    const base = seedPolicies()[0];
    const created: SlaPolicy = { ...base, id, name: r.name.trim(), icon: 'file', module: r.module, workflow: r.workflow.trim(), targetHrs: r.targetHrs, levels, channels: [...base.channels] };
    this.mockPolicies.update((list) => [...list, created]);
    this.selectedId.set(id);
    this.editing.set(false);
    this.drawer.set(null);
    this.tab.set('escalation');
    this.toast.show(`SLA rule "${created.name}" created`);
  }

  protected applyTemplate(t: { name: string; levels: EscalationLevel[] }): void {
    const p = this.selected();
    const levels = t.levels.map((l) => ({ ...l }));
    if (this.api) {
      if (!p.id) {
        this.toast.show('Create an SLA rule first');
        return;
      }
      this.store.savePolicy({ ...clone(p), levels }, () => {
        if (this.editing() && this.draft.id === p.id) this.draft.levels = levels.map((l) => ({ ...l }));
        this.drawer.set(null);
        this.toast.show(`"${t.name}" applied to ${p.name}`);
      });
      return;
    }
    this.mockPolicies.update((list) => list.map((x) => (x.id === p.id ? { ...x, levels } : x)));
    if (this.editing()) this.draft.levels = levels.map((l) => ({ ...l }));
    this.drawer.set(null);
    this.toast.show(`"${t.name}" applied to ${p.name}`);
  }

  protected exportPolicies(): void {
    downloadCsv(
      'sla-policies',
      ['Policy', 'Module', 'Workflow', 'Target (hrs)', 'Escalation Levels', 'Business Hours', 'Exclude', 'Status'],
      this.policies().map((p) => [p.name, p.module, p.workflow, p.targetHrs, this.levelsSummary(p), p.businessHours, p.exclude, p.status])
    );
  }

  protected exportViolations(): void {
    downloadCsv(
      'sla-violations',
      ['Task / Instance', 'Workflow', 'Due Time', 'Delay (hrs)', 'Escalation Level', 'Status'],
      this.breachRows().map((v) => [v.instance, v.workflow, v.due, v.delayHrs, `L${v.level} – ${this.levelName(v)}`, v.status])
    );
  }
}
