import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  Box, ChartColumn, CircleCheck, CirclePlay, ClipboardList, Clock, Download, EllipsisVertical, Eye, File, FileText, Hourglass, LayoutGrid,
  Laptop, Layers, List, LucideAngularModule, LucideIconData, Network, Package, Paperclip, Plus, Search, Settings, ShoppingCart, Target,
  TriangleAlert, Upload, User, Users, Wrench, X, Zap, ChevronDown, ChevronUp, Calendar
} from 'lucide-angular';
import {
  CartesianChart, ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkTimeline, MkToast, RA_COLORS, TimelineStep, Toast, downloadCsv, initials,
  nextId, num, pct
} from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { FileRef, weeklyOf } from '../workflow-api';
import { WF_ROUTES, WfTab, WfTabs, localIso, readCsv, spanLabel, stampLabel, wfCrumbs } from '../workflow-common';
import { LIST_LIMIT, WorkflowStore } from '../workflow-store';
import {
  ASSIGNEES, INSTANCE_KPI_BASE, InstanceStatus, MODULES, PRIORITIES, Priority, REF_NOW, RelatedKind, STATUSES, WEEKLY, WorkflowInstance,
  roleOf, seedInstances
} from './tasks-instances.data';

type TabKey = 'my' | 'instances' | 'list' | 'sla' | 'workflow' | 'asset' | 'reports';
type DetailTab = 'details' | 'progress' | 'files' | 'comments';

interface TaskForm {
  workflow: string;
  task: string;
  module: string;
  relatedCode: string;
  relatedName: string;
  assignee: string;
  priority: Priority;
  due: string;
  description: string;
}

const EMPTY_FORM: TaskForm = { workflow: '', task: '', module: 'Maintenance', relatedCode: '', relatedName: '', assignee: '', priority: 'Medium', due: '', description: '' };
const KIND_ICONS: Record<RelatedKind, LucideIconData> = {
  wrench: Wrench, package: Package, laptop: Laptop, cart: ShoppingCart, gear: Settings, file: FileText, zap: Zap, box: Box, clipboard: ClipboardList, users: Users
};
const STATUS_ICONS: Record<InstanceStatus, LucideIconData> = { 'In Progress': CirclePlay, Pending: Hourglass, Overdue: TriangleAlert, Completed: CircleCheck, Rejected: X, Cancelled: X };
const STATUS_TONE: Record<InstanceStatus, string> = { 'In Progress': 'green', Pending: 'purple', Overdue: 'red', Completed: 'green', Rejected: 'red', Cancelled: 'grey' };
const HOUR = 3_600_000;
const SEED = seedInstances();
const CLOSED: InstanceStatus[] = ['Completed', 'Rejected', 'Cancelled'];
const isOpen = (r: WorkflowInstance): boolean => !CLOSED.includes(r.status);

@Component({
  selector: 'sps-workflow-tasks-instances',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, MkTimeline, WfTabs, CartesianChart, DonutChart],
  templateUrl: './tasks-instances.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../workflow-common.css', './tasks-instances.css']
})
export class TasksInstancesPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(WorkflowStore);
  protected readonly api = this.store.api;
  protected readonly approvalsRoute = WF_ROUTES.approvals;
  protected readonly isOpen = isOpen;
  /** Date range chosen in the header (instances, by created date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = wfCrumbs('Tasks / Instances');
  protected readonly icons = {
    ClipboardList, Search, List, LayoutGrid, Plus, Eye, EllipsisVertical, Paperclip, Download, Upload, X, ChevronDown, ChevronUp, Calendar, File, CircleCheck
  };
  protected readonly tabs: WfTab[] = [
    { label: 'My Tasks', icon: User, key: 'my' },
    { label: 'Workflow Instances', icon: Layers, key: 'instances' },
    { label: 'Task List', icon: List, key: 'list' },
    { label: 'SLA Monitor', icon: Clock, key: 'sla' },
    { label: 'By Workflow', icon: Network, key: 'workflow' },
    { label: 'By Asset', icon: Box, key: 'asset' },
    { label: 'Reports', icon: ChartColumn, key: 'reports' }
  ];
  protected readonly modules = computed(() => (this.api ? this.store.modules() : MODULES));
  protected readonly statuses: InstanceStatus[] = this.api ? [...STATUSES, 'Rejected', 'Cancelled'] : STATUSES;
  protected readonly priorities: Priority[] = this.api ? ['Critical', ...PRIORITIES] : PRIORITIES;
  /** Names in the list, to filter by */
  protected readonly assignees = computed(() => (this.api ? [...new Set(this.rows().map((r) => r.assignee))].filter((a) => a !== '—').sort() : ASSIGNEES));
  /** People a task can be given to */
  protected readonly people = computed(() => (this.api ? this.store.people().map((p) => ({ key: p.key, name: p.name })) : ASSIGNEES.map((a) => ({ key: a, name: a }))));
  protected readonly initials = initials;
  protected readonly stamp = stampLabel;
  protected readonly kindIcon = (k: RelatedKind) => KIND_ICONS[k];
  protected readonly statusIcon = (s: InstanceStatus) => STATUS_ICONS[s];
  protected readonly statusTone = (s: InstanceStatus) => STATUS_TONE[s];
  protected readonly num = num;

  // ----- State -----
  private readonly mockRows = signal<WorkflowInstance[]>(SEED);
  protected readonly rows = computed(() => (this.api ? this.store.instances() : this.mockRows()));
  /** What time left and overdue are measured from */
  protected readonly now = computed(() => (this.api ? this.store.readAt() : new Date(REF_NOW).getTime()));
  /** Instances created in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.rows(), (r) => r.created));
  protected readonly tab = signal<TabKey>('instances');
  protected readonly module = signal('All');
  protected readonly workflow = signal('All');
  protected readonly status = signal('All');
  protected readonly priority = signal('All');
  protected readonly assignee = signal('All');
  protected readonly query = signal('');
  protected readonly view = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(10);

  protected readonly selectedId = signal<string>(this.api ? '' : 'WI-001756');
  protected readonly checked = signal<ReadonlySet<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly detailTab = signal<DetailTab>('details');
  protected readonly timelineOpen = signal(true);
  protected readonly reassigning = signal(false);
  protected reassignTo = '';
  protected comment = '';
  protected commentError = false;

  protected readonly drawerOpen = signal(false);
  protected form: TaskForm = { ...EMPTY_FORM };
  protected formTried = false;

  protected readonly me = signal('Aarav Mehta S.');
  protected readonly listQuery = signal('');

  constructor() {
    // New header date range: back to page 1, and untick instances out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        const inScope = new Set(this.scoped().map((r) => r.id));
        this.checked.update((set) => new Set([...set].filter((id) => inScope.has(id))));
      });
    });
    // Other pages link here with ?id=WI-xxxxxx
    const id = inject(ActivatedRoute).snapshot.queryParamMap.get('id');
    if (!this.api && id && SEED.some((r) => r.id === id)) this.selectedId.set(id);
    this.store.open('tasks', () => {
      const linked = id ? this.rows().find((r) => r.no === id) : undefined;
      if (linked) this.selectedId.set(linked.id);
      else if (id) this.toast.show(`${id} was not found`);
    });
  }

  // ----- Derived -----
  protected readonly workflows = computed(() => [...new Set(this.rows().map((r) => r.workflow))].sort());
  /** Suggestions for a new task */
  protected readonly workflowNames = computed(() => (this.api ? [...new Set((this.store.options()?.workflows ?? []).map((w) => w.name))].sort() : this.workflows()));
  protected readonly stampNow = computed(() => stampLabel(localIso(this.now())));

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.scoped().filter(
      (r) =>
        (this.module() === 'All' || r.module === this.module()) &&
        (this.workflow() === 'All' || r.workflow === this.workflow()) &&
        (this.status() === 'All' || r.status === this.status()) &&
        (this.priority() === 'All' || r.priority === this.priority()) &&
        (this.assignee() === 'All' || r.assignee === this.assignee()) &&
        (!q || `${r.no} ${r.workflow} ${r.task} ${r.relatedCode} ${r.relatedName} ${r.assignee}`.toLowerCase().includes(q))
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  protected readonly rangeLabel = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    const p = Math.min(this.page(), this.pageCount());
    const range = `Showing ${(p - 1) * this.pageSize() + 1} – ${Math.min(n, p * this.pageSize())} of ${n}`;
    if (this.api) return range;
    return `${range} (latest of ${num(this.totalCount())} instances)`;
  });

  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? (this.api ? this.pageRows()[0] : null) ?? null);
  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly checkedOpen = computed(() => this.rows().filter((r) => this.checked().has(r.id) && this.can(r).complete));

  /** What the user may do with an instance now */
  protected can(r: WorkflowInstance): NonNullable<WorkflowInstance['can']> {
    const open = isOpen(r);
    return r.can ?? { advance: open, complete: open, reassign: open, cancel: true, decide: false };
  }

  /** Hours from now (in mock mode the design's) to the SLA due time (negative = overdue) */
  protected hoursLeft(r: WorkflowInstance): number {
    return (new Date(r.due).getTime() - this.now()) / HOUR;
  }

  protected isLate(r: WorkflowInstance): boolean {
    return isOpen(r) && this.hoursLeft(r) < 0;
  }

  protected slaText(r: WorkflowInstance): string {
    if (!isOpen(r)) return r.status.toLowerCase();
    if (!r.due) return 'no due time';
    const h = this.hoursLeft(r);
    return h < 0 ? `overdue by ${spanLabel(h)}` : `${spanLabel(h)} remaining`;
  }

  protected dueDate(iso: string): string {
    return iso ? stampLabel(iso).slice(0, 11) : '—';
  }

  protected dueTime(iso: string): string {
    return stampLabel(iso).slice(12);
  }

  private countOf(list: WorkflowInstance[], status: InstanceStatus): number {
    return list.filter((r) => r.status === status).length;
  }

  private dueTodayOf(list: WorkflowInstance[]): number {
    const day = localIso(this.now()).slice(0, 10);
    return list.filter((r) => isOpen(r) && r.due.startsWith(day)).length;
  }

  // KPIs: design figure adjusted by the change in the rows on screen
  // A header date range counts only the instances created in it (the design figures are for all dates)
  protected readonly totalCount = computed(() => (!this.api && this.dateScope.isAll() ? INSTANCE_KPI_BASE.total + this.rows().length - SEED.length : this.scoped().length));
  protected readonly kpis = computed<Kpi[]>(() => {
    const all = !this.api && this.dateScope.isAll();
    const rows = this.scoped();
    const delta = (s: InstanceStatus) => this.countOf(rows, s) - (all ? this.countOf(SEED, s) : 0);
    const base = all ? INSTANCE_KPI_BASE : { inProgress: 0, completed: 0, overdue: 0, dueToday: 0 };
    const completed = base.completed + delta('Completed');
    return [
      { label: 'Total Instances', value: num(this.totalCount()), icon: Layers, tone: 'purple' },
      { label: 'In Progress', value: num(base.inProgress + delta('In Progress')), icon: CirclePlay, tone: 'green' },
      { label: 'Completed', value: num(completed), icon: CircleCheck, tone: 'green' },
      { label: 'Overdue', value: num(base.overdue + delta('Overdue')), icon: TriangleAlert, tone: 'red' },
      { label: 'Due Today', value: num(base.dueToday + this.dueTodayOf(rows) - (all ? this.dueTodayOf(SEED) : 0)), icon: Clock, tone: 'blue' },
      { label: 'SLA Compliance', value: this.api ? this.compliance() : pct(INSTANCE_KPI_BASE.slaCompliance), icon: Target, tone: 'green' }
    ];
  });

  /** Finished in time, of what was finished with a due time or is overdue */
  private compliance(): string {
    const finished = this.scoped().filter((r) => r.status === 'Completed' && r.due && r.completed);
    const late = finished.filter((r) => r.completed! > r.due).length + this.scoped().filter((r) => this.isLate(r)).length;
    const total = finished.filter((r) => r.completed! <= r.due).length + late;
    return total ? pct(Math.round(((total - late) / total) * 1000) / 10) : '—';
  }

  protected readonly progressSteps = computed<TimelineStep[]>(() => {
    const r = this.selected();
    if (!r) return [];
    if (r.steps) return r.steps.map((s) => ({ label: s.label, time: s.at, state: s.state }));
    return r.stages.map((label, i) => ({
      label,
      time: i < r.stageIndex || r.status === 'Completed' ? (i === 0 ? stampLabel(r.created) : 'Done') : i === r.stageIndex ? 'In progress' : '',
      state: r.status === 'Completed' || i < r.stageIndex ? 'done' : i === r.stageIndex ? 'current' : 'todo'
    }));
  });

  protected readonly activity = computed(() => {
    const r = this.selected();
    if (!r) return [];
    if (r.steps) return r.steps;
    const created = new Date(r.created).getTime();
    const at = (min: number) => stampLabel(new Date(created + min * 60_000 - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 16));
    return r.stages.map((s, i) => {
      const done = r.status === 'Completed' || i < r.stageIndex;
      const current = !done && i === r.stageIndex;
      const label =
        i === 0 ? `Task Created by ${r.requester}` : done ? `${s} Completed` : current ? `${s} – In Progress (${r.assignee})` : i === r.stages.length - 1 ? s : `${s} – Pending`;
      return { label, at: done || current ? at(i === 0 ? 0 : i === 1 ? 1 : 6) : '', state: done ? 'done' : current ? 'current' : 'todo' };
    });
  });

  protected readonly myTasks = computed(() =>
    this.rows()
      .filter((r) => (this.api ? !!r.mine : r.assignee === this.me()) && isOpen(r))
      .sort((a, b) => (a.due || '9').localeCompare(b.due || '9'))
  );

  protected readonly listRows = computed(() => {
    const q = this.listQuery().trim().toLowerCase();
    return this.scoped().filter((r) => !q || `${r.no} ${r.task} ${r.workflow} ${r.assignee} ${r.status}`.toLowerCase().includes(q));
  });

  protected readonly slaRows = computed(() =>
    this.rows()
      .filter((r) => isOpen(r) && r.due)
      .map((r) => {
        const left = this.hoursLeft(r);
        const span = this.api ? Math.max(1, (new Date(r.due).getTime() - new Date(r.created).getTime()) / HOUR) : 48;
        return { r, left, state: left < 0 ? 'Overdue' : left <= 8 ? 'At Risk' : 'On Track', used: Math.max(0, Math.min(100, 100 - (left / span) * 100)) };
      })
      .sort((a, b) => a.left - b.left)
  );
  protected readonly slaSlices = computed<ChartSlice[]>(() => {
    const s = this.slaRows();
    return [
      { name: 'On Track', value: s.filter((x) => x.state === 'On Track').length, color: RA_COLORS.green },
      { name: 'At Risk', value: s.filter((x) => x.state === 'At Risk').length, color: RA_COLORS.orange },
      { name: 'Overdue', value: s.filter((x) => x.state === 'Overdue').length, color: RA_COLORS.red }
    ];
  });

  protected readonly byWorkflow = computed(() =>
    this.workflows().map((w) => {
      const list = this.scoped().filter((r) => r.workflow === w);
      return {
        name: w, total: list.length, inProgress: this.countOf(list, 'In Progress'), pending: this.countOf(list, 'Pending'),
        overdue: this.countOf(list, 'Overdue'), completed: this.countOf(list, 'Completed')
      };
    })
  );
  protected readonly byWorkflowSeries = computed(() => {
    const g = this.byWorkflow();
    return [
      { name: 'In Progress', values: g.map((x) => x.inProgress), color: RA_COLORS.blue },
      { name: 'Pending', values: g.map((x) => x.pending), color: RA_COLORS.violet },
      { name: 'Overdue', values: g.map((x) => x.overdue), color: RA_COLORS.red },
      { name: 'Completed', values: g.map((x) => x.completed), color: RA_COLORS.green }
    ];
  });
  protected readonly byWorkflowLabels = computed(() => this.byWorkflow().map((x) => x.name));

  protected readonly byAsset = computed(() => {
    const map = new Map<string, WorkflowInstance[]>();
    for (const r of this.scoped().filter((x) => !this.api || x.relatedCode !== '—')) map.set(r.relatedCode, [...(map.get(r.relatedCode) ?? []), r]);
    return [...map.values()].map((list) => ({
      code: list[0].relatedCode, name: list[0].relatedName, kind: list[0].relatedKind, total: list.length,
      open: list.filter(isOpen).length, workflows: [...new Set(list.map((r) => r.workflow))].join(', '),
      last: list.map((r) => r.created).sort().reverse()[0]
    }));
  });

  protected readonly weekly = computed(() => (this.api ? weeklyOf(this.rows(), this.now()) : WEEKLY));
  protected readonly weeklySeries = computed(() => [
    { name: 'Created', values: this.weekly().created, color: RA_COLORS.purple },
    { name: 'Completed', values: this.weekly().completed, color: RA_COLORS.green, type: 'line' as const }
  ]);
  /** The lists are cut at this many of each kind */
  protected readonly cut = computed(() => this.api && (['run', 'task'] as const).some((s) => this.rows().filter((r) => r.source === s).length >= LIST_LIMIT));
  protected readonly statusSlices = computed<ChartSlice[]>(() => {
    if (this.api) {
      const colors: [InstanceStatus, string][] = [['In Progress', RA_COLORS.blue], ['Completed', RA_COLORS.green], ['Overdue', RA_COLORS.red], ['Pending', RA_COLORS.violet],
        ['Rejected', RA_COLORS.orange], ['Cancelled', '#9ca3af']];
      return colors.map(([name, color]) => ({ name, value: this.countOf(this.scoped(), name), color }));
    }
    const k = this.kpis();
    const val = (i: number) => Number(k[i].value.replace(/,/g, ''));
    const pending = Math.max(0, val(0) - val(1) - val(2) - val(3));
    return [
      { name: 'In Progress', value: val(1), color: RA_COLORS.blue },
      { name: 'Completed', value: val(2), color: RA_COLORS.green },
      { name: 'Overdue', value: val(3), color: RA_COLORS.red },
      { name: 'Pending', value: pending, color: RA_COLORS.violet }
    ];
  });

  // ----- Filters / selection -----
  protected setTab(key: string): void {
    this.tab.set(key as TabKey);
  }

  protected setFilter(which: 'module' | 'workflow' | 'status' | 'priority' | 'assignee' | 'query', value: string): void {
    this[which].set(value);
    this.page.set(1);
  }

  protected goTo(p: number): void {
    this.page.set(Math.max(1, Math.min(this.pageCount(), p)));
  }

  protected select(r: WorkflowInstance, tab: DetailTab = this.detailTab()): void {
    if (this.api && r.id !== this.selected()?.id) this.clearComment();  // it was meant for the other one
    this.selectedId.set(r.id);
    this.detailTab.set(tab);
    this.menuId.set(null);
    this.reassigning.set(false);
  }

  protected open(r: WorkflowInstance): void {
    this.select(r, 'details');
    this.tab.set('instances');
  }

  protected toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id);
    else next.add(id);
    this.checked.set(next);
  }

  protected toggleAll(): void {
    this.checked.set(this.allChecked() ? new Set() : new Set(this.pageRows().map((r) => r.id)));
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  // ----- Instance actions -----
  private patch(id: string, change: Partial<WorkflowInstance>): void {
    this.mockRows.update((rows) => rows.map((r) => (r.id === id ? { ...r, ...change } : r)));
  }

  /** Moves the instance to its next stage; the last stage completes it */
  protected advance(r: WorkflowInstance): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.advance(r, (t) => this.toast.show(t.storedStatus === 'Completed' ? `${r.no} marked as completed` : `${r.no} moved to ${t.stages[t.stageIndex]}`));
      return;
    }
    const next = r.stageIndex + 1;
    if (next >= r.stages.length - 1) {
      this.complete(r);
      return;
    }
    this.patch(r.id, { stageIndex: next, status: r.status === 'Overdue' ? 'Overdue' : 'In Progress' });
    this.menuId.set(null);
    this.toast.show(`${r.id} moved to ${r.stages[next]}`);
  }

  protected complete(r: WorkflowInstance, outcome?: string): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.complete([r], outcome, (refused) => this.toast.show(refused[0] ?? `${r.no} ${outcome ? `– ${outcome}` : 'marked as completed'}`));
      return;
    }
    this.patch(r.id, { status: 'Completed', stageIndex: r.stages.length - 1 });
    this.menuId.set(null);
    this.toast.show(`${r.id} marked as completed`);
  }

  protected completeChecked(): void {
    const ids = this.checkedOpen().map((r) => r.id);
    if (this.api) {
      this.store.complete(this.checkedOpen(), undefined, (refused) => {
        this.checked.update((set) => new Set([...set].filter((id) => !ids.includes(id))));
        this.toast.show(batchText(ids.length, refused, 'instance(s) completed'));
      });
      return;
    }
    this.mockRows.update((rows) => rows.map((r) => (ids.includes(r.id) ? { ...r, status: 'Completed', stageIndex: r.stages.length - 1 } : r)));
    this.clearChecked();
    this.toast.show(`${ids.length} instance(s) completed`);
  }

  protected remove(r: WorkflowInstance): void {
    if (this.api) {
      this.menuId.set(null);
      this.store.cancel(r, () => this.toast.show(`${r.no} cancelled`));
      return;
    }
    this.mockRows.update((rows) => rows.filter((x) => x.id !== r.id));
    if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
    this.menuId.set(null);
    this.toast.show(`${r.id} cancelled and removed`);
  }

  protected startReassign(r: WorkflowInstance): void {
    this.select(r, 'details');
    this.reassignTo = this.people().find((p) => p.key === r.assignee || p.name === r.assignee)?.key ?? '';
    this.reassigning.set(true);
  }

  protected saveReassign(): void {
    const r = this.selected();
    if (!r || !this.reassignTo) return;
    if (this.api) {
      const to = this.people().find((p) => p.key === this.reassignTo)?.name ?? this.reassignTo;
      this.store.reassign(r, this.reassignTo, () => {
        if (this.selected()?.id === r.id) this.reassigning.set(false);
        this.toast.show(`${r.no} reassigned to ${to}`);
      });
      return;
    }
    this.patch(r.id, { assignee: this.reassignTo, assigneeRole: roleOf(this.reassignTo) });
    this.reassigning.set(false);
    this.toast.show(`${r.id} reassigned to ${this.reassignTo}`);
  }

  protected addComment(): void {
    const r = this.selected();
    if (!r) return;
    if (!this.comment.trim()) {
      this.commentError = true;
      return;
    }
    if (this.api) {
      const text = this.comment;
      this.store.comment(r, text.trim(), () => {
        if (this.comment === text) this.clearComment();
        this.toast.show('Comment added');
      });
      return;
    }
    const entry = { by: 'Demo Admin', at: stampLabel(new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 16)), text: this.comment.trim() };
    this.patch(r.id, { comments: [...r.comments, entry] });
    this.comment = '';
    this.commentError = false;
    this.toast.show('Comment added');
  }

  protected clearComment(): void {
    this.comment = '';
    this.commentError = false;
  }

  protected onAttach(input: HTMLInputElement): void {
    const r = this.selected();
    const files = Array.from(input.files ?? []);
    const names = files.map((f) => ({ id: f.name, name: f.name }));
    input.value = '';
    if (!r || !names.length) return;
    if (this.api) {
      this.store.attach(r, files, (refused) => this.toast.show(batchText(files.length, refused, 'file(s) attached')));
      return;
    }
    this.patch(r.id, { attachments: [...r.attachments, ...names] });
    this.toast.show(`${names.length} file(s) attached`);
  }

  protected removeAttachment(file: FileRef): void {
    const r = this.selected();
    if (!r) return;
    if (this.api) this.store.removeFile(r, file, () => this.toast.show(`${file.name} removed`));
    else this.patch(r.id, { attachments: r.attachments.filter((a) => a !== file) });
  }

  protected download(file: FileRef): void {
    const r = this.selected();
    if (this.api && r) this.store.download(r, file);
    else this.toast.show(`Downloading ${file.name}`);
  }

  // ----- Create task -----
  protected openDrawer(): void {
    this.form = { ...EMPTY_FORM };
    if (!this.modules().includes(this.form.module)) this.form.module = this.modules()[0] ?? '';
    this.formTried = false;
    this.drawerOpen.set(true);
  }

  private taskBody(f: TaskForm): object {
    const known = this.store.options()?.workflows.find((w) => w.name.toLowerCase() === f.workflow.trim().toLowerCase());
    return {
      workflowId: known?.id ?? null, workflow: f.workflow.trim(), task: f.task.trim(), module: f.module, priority: f.priority, relatedCode: f.relatedCode.trim() || null,
      relatedName: f.relatedName.trim() || null, assignee: f.assignee, slaDue: new Date(f.due).toISOString(), description: f.description.trim() || null
    };
  }

  protected createTask(): void {
    this.formTried = true;
    const f = this.form;
    if (!f.workflow.trim() || !f.task.trim() || !f.assignee || !f.due) return;
    if (this.api) {
      this.store.createTask(this.taskBody(f), (t) => {
        this.selectedId.set(t.id);
        this.page.set(1);
        this.drawerOpen.set(false);
        this.toast.show(`Task ${t.number} created and assigned to ${t.assigneeName ?? t.assignee}`);
      });
      return;
    }
    const id = nextId(this.rows().map((r) => r.id), 'WI-', 6);
    const created = new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
    const inst: WorkflowInstance = {
      id, no: id, workflow: f.workflow.trim(), task: f.task.trim(), module: f.module, relatedCode: f.relatedCode.trim() || '—', relatedName: f.relatedName.trim(),
      relatedKind: 'clipboard', assignee: f.assignee, assigneeRole: roleOf(f.assignee), requester: 'Demo Admin', status: 'Pending', priority: f.priority,
      due: f.due, created, workOrder: '—', stages: ['Task Created', 'System Validation', f.task.trim(), 'Final Review', 'Closed'], stageIndex: 1,
      description: f.description.trim() || `${f.task.trim()} for ${f.workflow.trim()}.`, attachments: [], comments: []
    };
    this.mockRows.update((rows) => [inst, ...rows]);
    this.selectedId.set(id);
    this.page.set(1);
    this.drawerOpen.set(false);
    this.toast.show(`Task ${id} created and assigned to ${f.assignee}`);
  }

  // ----- Export / import (Task List) -----
  protected exportCsv(): void {
    downloadCsv(
      'workflow-instances',
      ['Instance ID', 'Workflow', 'Task', 'Module', 'Related To', 'Assignee', 'Status', 'Priority', 'SLA Due'],
      this.listRows().map((r) => [r.no, r.workflow, r.task, r.module, `${r.relatedCode} ${r.relatedName}`.trim(), r.assignee, r.status, r.priority, r.due ? stampLabel(r.due) : '—'])
    );
  }

  /** Imports rows with columns: Workflow, Task, Assignee, Priority, SLA Due (yyyy-mm-ddThh:mm) */
  protected async importCsv(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const [header, ...data] = await readCsv(file);
    const col = (name: string) => (header ?? []).findIndex((h) => h.toLowerCase() === name.toLowerCase());
    const [w, t, a, p, d] = ['Workflow', 'Task', 'Assignee', 'Priority', 'SLA Due'].map(col);
    if (w < 0 || t < 0) {
      this.toast.show('CSV needs at least "Workflow" and "Task" columns');
      return;
    }
    if (this.api) {
      const all: string[] = this.priorities;
      const read = data.filter((c) => c[w] && c[t]).map((c) => {
        const who = (c[a] ?? '').toLowerCase();
        const form: TaskForm = {
          ...EMPTY_FORM, workflow: c[w], task: c[t], priority: all.includes(c[p]) ? (c[p] as Priority) : 'Medium', due: c[d] ?? '',
          assignee: this.people().find((x) => x.name.toLowerCase() === who || x.key.toLowerCase() === who)?.key ?? ''
        };
        return { name: `${c[w]} / ${c[t]}`, form, ok: !!form.assignee && !Number.isNaN(new Date(form.due).getTime()) };
      });
      const bad = read.filter((r) => !r.ok).map((r) => `${r.name}: needs a known assignee and an SLA due time (yyyy-mm-ddThh:mm)`);
      this.store.createTasks(read.filter((r) => r.ok).map((r) => ({ name: r.name, body: this.taskBody(r.form) })), (refused) =>
        this.toast.show(batchText(read.length, [...bad, ...refused], 'instance(s) imported')));
      return;
    }
    const ids = this.rows().map((r) => r.id);
    const created = new Date(Date.now() - new Date().getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
    const added: WorkflowInstance[] = data
      .filter((c) => c[w] && c[t])
      .map((c) => {
        const id = nextId(ids, 'WI-', 6);
        ids.push(id);
        const priority = (PRIORITIES as string[]).includes(c[p]) ? (c[p] as Priority) : 'Medium';
        const assignee = c[a] || ASSIGNEES[0];
        return {
          id, no: id, workflow: c[w], task: c[t], module: 'Maintenance', relatedCode: '—', relatedName: '', relatedKind: 'clipboard' as const, assignee,
          assigneeRole: roleOf(assignee), requester: 'Demo Admin', status: 'Pending' as const, priority, due: c[d] || created, created, workOrder: '—',
          stages: ['Task Created', 'System Validation', c[t], 'Final Review', 'Closed'], stageIndex: 1, description: `${c[t]} (imported).`, attachments: [], comments: []
        };
      });
    this.mockRows.update((rows) => [...added, ...rows]);
    this.toast.show(`${added.length} instance(s) imported`);
  }
}
