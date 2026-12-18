import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ArrowRight, Bell, BriefcaseBusiness, ChartColumn, Check, CircleArrowUp, CircleCheck, Clock, Download, FileText, Hourglass, Layers, LucideAngularModule,
  LucideIconData, Network, Pencil, Plus, Search, Target, Timer, Trash2, TrendingUp, TriangleAlert, User, Users, Wrench, X, Box, ChartLine
} from 'lucide-angular';
import { CartesianChart, GaugeChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num, pct, toneOf } from '../../../kit';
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

function clone(p: SlaPolicy): SlaPolicy {
  return { ...p, channels: [...p.channels], levels: p.levels.map((l) => ({ ...l })) };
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
  protected readonly modules = MODULES;
  protected readonly channels = CHANNELS;
  protected readonly startEvents = START_EVENTS;
  protected readonly stopEvents = STOP_EVENTS;
  protected readonly library = SLA_LIBRARY;
  protected readonly templates = ESCALATION_TEMPLATES;
  protected readonly ladder = LADDER;
  protected readonly toneOf = toneOf;
  protected readonly policyIcon = (k: PolicyIcon) => POLICY_ICONS[k];
  protected readonly levelIcon = (i: number) => LEVEL_ICONS[i % LEVEL_ICONS.length];

  // ----- State -----
  protected readonly policies = signal<SlaPolicy[]>(seedPolicies());
  protected readonly violations = signal<Violation[]>(SEED_VIOLATIONS);
  protected readonly tab = signal<TabKey>('escalation');
  protected readonly policyQuery = signal('');
  protected readonly selectedId = signal('SLA-001');
  protected readonly detailTab = signal<DetailTab>('general');
  protected readonly editing = signal(false);
  protected draft: SlaPolicy = clone(seedPolicies()[0]);
  protected draftTried = false;

  protected readonly drawer = signal<DrawerKind | null>(null);
  protected rule: RuleForm = { ...EMPTY_RULE };
  protected ruleTried = false;

  protected readonly breachFilters: ('All' | Violation['status'])[] = ['All', 'Escalated', 'At Risk', 'Resolved'];
  protected readonly breachFilter = signal<'All' | Violation['status']>('All');

  // ----- Derived -----
  protected readonly filteredPolicies = computed(() => {
    const q = this.policyQuery().trim().toLowerCase();
    return this.policies().filter((p) => !q || `${p.name} ${p.module} ${p.workflow}`.toLowerCase().includes(q));
  });
  protected readonly selected = computed(() => this.policies().find((p) => p.id === this.selectedId()) ?? this.policies()[0]);
  /** What the right panel shows: the draft while editing */
  protected view(): SlaPolicy {
    return this.editing() ? this.draft : this.selected();
  }

  protected readonly openViolations = computed(() => this.violations().filter((v) => v.status !== 'Resolved'));
  protected readonly breachRows = computed(() => this.violations().filter((v) => this.breachFilter() === 'All' || v.status === this.breachFilter()));

  private countOf(list: Violation[], s: Violation['status']): number {
    return list.filter((v) => v.status === s).length;
  }

  protected readonly kpis = computed<Kpi[]>(() => {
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

  protected readonly trend = COMPLIANCE_TREND;
  protected readonly trendSeries = [
    { name: 'Breaches', values: COMPLIANCE_TREND.breaches, color: RA_COLORS.red },
    { name: 'Compliance %', values: COMPLIANCE_TREND.compliance, color: RA_COLORS.green, type: 'line' as const, axis: 'right' as const }
  ];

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
    this.draft = clone(this.selected());
    this.draftTried = false;
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    this.draft = clone(this.selected());
    this.draftTried = false;
    this.editing.set(false);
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
    this.policies.update((list) => list.map((p) => (p.id === saved.id ? saved : p)));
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
    this.policies.update((list) => list.map((x) => (x.id === p.id ? { ...x, [flag]: value } : x)));
    this.toast.show(`${flag === 'autoEscalation' ? 'Auto escalation' : 'Notify on breach'} ${value ? 'enabled' : 'disabled'} for ${p.name}`);
  }

  protected toggleStatus(p: SlaPolicy): void {
    const status = p.status === 'Active' ? 'Inactive' : 'Active';
    this.policies.update((list) => list.map((x) => (x.id === p.id ? { ...x, status } : x)));
    this.toast.show(`${p.name} is now ${status}`);
  }

  protected deletePolicy(p: SlaPolicy): void {
    if (this.policies().length <= 1) {
      this.toast.show('At least one SLA policy is required');
      return;
    }
    this.policies.update((list) => list.filter((x) => x.id !== p.id));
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
    if (v.level >= LADDER.length) {
      this.toast.show(`${v.instance} is already at the top level`);
      return;
    }
    this.violations.update((list) => list.map((x) => (x === v ? { ...x, level: x.level + 1, status: 'Escalated' } : x)));
    this.toast.show(`${v.instance} escalated to L${v.level + 1} – ${LADDER[v.level]}`);
  }

  protected resolve(v: Violation): void {
    this.violations.update((list) => list.map((x) => (x === v ? { ...x, status: 'Resolved' } : x)));
    this.toast.show(`${v.instance} marked as resolved`);
  }

  // ----- Drawers -----
  protected openCreate(prefill?: { name: string; module: string; targetHrs: number }): void {
    this.rule = { ...EMPTY_RULE, ...(prefill ? { name: prefill.name, module: prefill.module, targetHrs: prefill.targetHrs } : {}) };
    this.ruleTried = false;
    this.drawer.set('create');
  }

  protected createRule(): void {
    this.ruleTried = true;
    const r = this.rule;
    if (!r.name.trim() || !r.module || !r.workflow.trim() || !r.targetHrs || r.targetHrs <= 0) return;
    const ids = this.policies().map((p) => Number(p.id.slice(4)));
    const id = `SLA-${String(Math.max(0, ...ids) + 1).padStart(3, '0')}`;
    const levels = (ESCALATION_TEMPLATES.find((t) => t.name === r.template) ?? ESCALATION_TEMPLATES[0]).levels.map((l) => ({ ...l }));
    const base = seedPolicies()[0];
    const created: SlaPolicy = { ...base, id, name: r.name.trim(), icon: 'file', module: r.module, workflow: r.workflow.trim(), targetHrs: r.targetHrs, levels, channels: [...base.channels] };
    this.policies.update((list) => [...list, created]);
    this.selectedId.set(id);
    this.editing.set(false);
    this.drawer.set(null);
    this.tab.set('escalation');
    this.toast.show(`SLA rule "${created.name}" created`);
  }

  protected applyTemplate(t: { name: string; levels: EscalationLevel[] }): void {
    const p = this.selected();
    const levels = t.levels.map((l) => ({ ...l }));
    this.policies.update((list) => list.map((x) => (x.id === p.id ? { ...x, levels } : x)));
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
      this.breachRows().map((v) => [v.instance, v.workflow, v.due, v.delayHrs, `L${v.level} – ${LADDER[v.level - 1]}`, v.status])
    );
  }
}
