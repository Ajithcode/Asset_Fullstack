import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  Calendar,
  CalendarDays,
  ChartColumn,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  CircleAlert,
  CircleCheck,
  CircleDot,
  ClipboardList,
  Clock,
  Funnel,
  Info,
  Layers,
  List,
  MessageSquare,
  Paperclip,
  Plus,
  Search,
  Settings,
  Target,
  Upload,
  User,
  Wrench,
  X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { InspectionApi } from '../shared/inspection-api';
import { InspectionFinding } from '../shared/inspection.models';
import { downloadCsv, fmtDate, fmtDateTime, initials, isoDay } from '../shared/insp-utils';
import { defectPriority } from '../findings-defects/findings-defects';

type ListTab = 'findings' | 'actions' | 'tracker';
type PanelTab = 'details' | 'action' | 'progress' | 'history';
type ActionStatus = 'Open' | 'In Progress' | 'Completed';

const STAGES = [
  { label: 'Initiated', status: 'Open', step: 'Open' },
  { label: 'In Progress', status: 'In Progress', step: 'Action' },
  { label: 'Completed', status: 'Pending Verification', step: 'Verify' },
  { label: 'Verified', status: 'Closed', step: 'Closed' }
] as const;

/** Stage index 0-3 of a finding's corrective action. */
export function actionStage(f: InspectionFinding): number {
  return f.status === 'Closed' ? 3 : f.status === 'Pending Verification' ? 2 : f.status === 'In Progress' ? 1 : 0;
}

export function actionStatus(f: InspectionFinding): ActionStatus {
  const s = actionStage(f);
  return s >= 2 ? 'Completed' : s === 1 ? 'In Progress' : 'Open';
}

/** Inspection Findings – Corrective Action: define, assign, track and close corrective actions. */
@Component({
  selector: 'app-insp-findings-corrective-action',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './findings-corrective-action.html',
  styleUrls: ['../shared/insp-page.css', './findings-corrective-action.css']
})
export class FindingCorrectiveActionPage {
  private readonly api = inject(InspectionApi);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Date range chosen in the header: findings raised in it. */
  private readonly dateScope = inject(DateScopeService);
  readonly icons = {
    Calendar, CalendarDays, ChartColumn, Check, ChevronDown, ChevronLeft, ChevronRight, CircleAlert, CircleCheck, CircleDot, ClipboardList, Clock, Funnel,
    Info, Layers, List, MessageSquare, Paperclip, Plus, Search, Settings, Target, Upload, User, Wrench, X
  };
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly initials = initials;
  readonly defectPriority = defectPriority;
  readonly actionStatus = actionStatus;
  readonly actionStage = actionStage;
  readonly stages = STAGES;
  readonly today = isoDay(new Date());
  readonly actionTypes = ['Repair / Replace', 'Inspect / Test', 'Clean / Maintain', 'Calibrate / Adjust', 'Other'];
  readonly priorities = ['High', 'Medium', 'Low'];
  readonly pageSizes = [5, 8, 10, 25];
  readonly tabs: { id: ListTab; label: string; icon: typeof List }[] = [
    { id: 'findings', label: 'Findings', icon: List },
    { id: 'actions', label: 'Corrective Actions', icon: Wrench },
    { id: 'tracker', label: 'Action Tracker', icon: ChartColumn }
  ];
  readonly panelTabs: { id: PanelTab; label: string; icon: typeof Info }[] = [
    { id: 'details', label: 'Details', icon: Info },
    { id: 'action', label: 'Corrective Action', icon: Wrench },
    { id: 'progress', label: 'Progress & Closure', icon: List },
    { id: 'history', label: 'History', icon: Clock }
  ];

  readonly findings = this.api.findings;
  /** Findings at the site chosen in the header */
  readonly scoped = this.api.scopedFindings;
  readonly tab = signal<ListTab>('actions');
  readonly panelTab = signal<PanelTab>('action');
  readonly search = signal('');
  readonly status = signal('');
  readonly priority = signal('');
  readonly page = signal(1);
  readonly pageSize = signal(8);
  readonly checked = signal<Set<string>>(new Set());
  readonly selectedId = signal<string | null>(null);
  readonly menuOpen = signal(false);
  readonly modalOpen = signal(false);
  readonly remarkOpen = signal(false);
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;
  remark = '';

  // Add Corrective Action modal
  newFinding = '';
  newDesc = '';
  newAssignee = '';
  newDate = '';
  newType = this.actionTypes[0]!;

  constructor() {
    this.api.findings.load();
    // a new header site resets paging and the bulk selection
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.checked.set(new Set());
      });
    });
    effect(() => {
      const rows = this.filtered();
      const id = this.selectedId();
      if (this.tab() !== 'tracker' && rows.length && (!id || !this.scoped().some((f) => f.id === id))) this.selectedId.set(rows[0]!.id);
    });
  }

  assignee(f: InspectionFinding): string {
    return f.assignedTo || f.owner || '';
  }

  shortName(n: string): string {
    const p = n.trim().split(/\s+/);
    return p.length > 1 ? `${p[0]} ${p[p.length - 1]![0]}.` : n;
  }

  statusClass(s: string): string {
    return s === 'Completed' ? 'st st--green' : s === 'In Progress' ? 'st st--blue' : 'st st--red';
  }

  priorityClass(p: string): string {
    return p === 'High' ? 'pr pr--high' : p === 'Medium' ? 'pr pr--med' : 'pr pr--low';
  }

  isOverdue(f: InspectionFinding): boolean {
    return f.status !== 'Closed' && !!f.dueDate && f.dueDate.slice(0, 10) < this.today;
  }

  readonly withAction = computed(() => this.scoped().filter((f) => !!f.correctiveAction));

  readonly kpis = computed(() => {
    const acts = this.withAction();
    const st = (s: ActionStatus) => acts.filter((f) => actionStatus(f) === s).length;
    const done = acts.filter((f) => f.status === 'Closed' && f.createdAt && f.updatedAt);
    const days = done.map((f) => (Date.parse(f.updatedAt!) - Date.parse(f.createdAt!)) / 86400000).filter((d) => d >= 0);
    const onTime = done.filter((f) => f.dueDate && f.updatedAt!.slice(0, 10) <= f.dueDate.slice(0, 10)).length;
    return {
      total: this.scoped().length,
      open: st('Open'),
      progress: st('In Progress'),
      completed: st('Completed'),
      avg: days.length ? (days.reduce((a, b) => a + b, 0) / days.length).toFixed(1) : '0.0',
      onTime: done.length ? ((onTime / done.length) * 100).toFixed(1) : '0.0'
    };
  });

  readonly base = computed(() => (this.tab() === 'findings' ? this.scoped() : this.withAction()));

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.status();
    const pr = this.priority();
    return this.base().filter((f) => {
      if (st && actionStatus(f) !== st) return false;
      if (pr && defectPriority(f) !== pr) return false;
      if (!q) return true;
      return [f.findingCode, f.title, f.assetCode, f.assetName, f.correctiveAction, this.assignee(f)].some((x) => (x ?? '').toLowerCase().includes(q));
    });
  });

  readonly tracker = computed(() => {
    const map = new Map<string, { who: string; total: number; open: number; progress: number; done: number; overdue: number }>();
    for (const f of this.withAction()) {
      const who = this.assignee(f) || 'Unassigned';
      const g = map.get(who) ?? { who, total: 0, open: 0, progress: 0, done: 0, overdue: 0 };
      g.total++;
      const s = actionStatus(f);
      if (s === 'Open') g.open++;
      else if (s === 'In Progress') g.progress++;
      else g.done++;
      if (this.isOverdue(f)) g.overdue++;
      map.set(who, g);
    }
    return [...map.values()].sort((a, b) => b.total - a.total);
  });

  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly rows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  readonly pageList = computed(() => {
    const n = this.pageCount();
    const cur = Math.min(this.page(), n);
    if (n <= 6) return Array.from({ length: n }, (_, i) => i + 1);
    return [...new Set([1, 2, 3, cur, n])].filter((p) => p >= 1 && p <= n).sort((a, b) => a - b);
  });
  readonly label = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'No records';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * this.pageSize() + 1} – ${Math.min(p * this.pageSize(), total)} of ${total} records`;
  });

  readonly selected = computed(() => this.scoped().find((f) => f.id === this.selectedId()) ?? null);
  readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((f) => this.checked().has(f.id)));
  readonly history = computed(() => [...(this.selected()?.activity ?? [])].sort((a, b) => b.at.localeCompare(a.at)));
  readonly people = computed(() => {
    const s = new Set<string>();
    this.findings.items().forEach((f) => { if (f.owner) s.add(f.owner); if (f.assignedTo) s.add(f.assignedTo); });
    return [...s].sort();
  });
  readonly withoutAction = computed(() => this.findings.items().filter((f) => !f.correctiveAction && f.status !== 'Closed'));

  /** Date shown under a step: creation for the first, last update for the current stage. */
  stepDate(f: InspectionFinding, i: number): string {
    const cur = actionStage(f);
    if (i === 0) return f.createdAt ? fmtDate(f.createdAt).replace(/ \d{4}$/, '') : '';
    return i === cur && f.updatedAt ? fmtDate(f.updatedAt).replace(/ \d{4}$/, '') : '';
  }

  actionTypeOf(f: InspectionFinding): string {
    if (f.actionType) return f.actionType;
    const t = (f.correctiveAction ?? '').toLowerCase();
    return /replace|repair|fix/.test(t) ? this.actionTypes[0]! : /inspect|test|verify/.test(t) ? this.actionTypes[1]! : /clean|lubric|service/.test(t) ? this.actionTypes[2]! : /calibrat|adjust|tighten/.test(t) ? this.actionTypes[3]! : this.actionTypes[4]!;
  }

  setTab(t: ListTab): void {
    this.tab.set(t);
    this.page.set(1);
    this.checked.set(new Set());
  }

  setFilter(kind: 'search' | 'status' | 'priority', v: string): void {
    this[kind].set(v);
    this.page.set(1);
  }

  clearFilters(): void {
    this.search.set(''); this.status.set(''); this.priority.set(''); this.page.set(1);
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  setPageSize(n: string | number): void {
    this.pageSize.set(Number(n));
    this.page.set(1);
  }

  toggleAll(on: boolean): void {
    this.checked.update((s) => {
      const n = new Set(s);
      this.rows().forEach((f) => (on ? n.add(f.id) : n.delete(f.id)));
      return n;
    });
  }

  toggleOne(id: string, on: boolean): void {
    this.checked.update((s) => {
      const n = new Set(s);
      if (on) n.add(id); else n.delete(id);
      return n;
    });
  }

  select(f: InspectionFinding): void {
    this.selectedId.set(f.id);
    this.menuOpen.set(false);
    this.remarkOpen.set(false);
  }

  private log(f: InspectionFinding, text: string): InspectionFinding['activity'] {
    return [...(f.activity ?? []), { at: new Date().toISOString(), by: 'You', text }];
  }

  /** Edits to the selected action's fields. */
  update(f: InspectionFinding, patch: Partial<InspectionFinding>, note: string): void {
    this.findings.save({ id: f.id, ...patch, activity: this.log(f, note) }).subscribe();
  }

  setPriority(f: InspectionFinding, p: string): void {
    this.update(f, { severity: p }, `Priority changed to ${p}`);
  }

  setStage(f: InspectionFinding, i: number): void {
    const s = STAGES[i]!;
    this.update(f, { status: s.status, workflowStep: s.step }, `Action status changed to ${s.label}`);
    this.menuOpen.set(false);
    this.flash(`${f.findingCode} → ${s.label}.`);
  }

  advance(f: InspectionFinding): void {
    const cur = actionStage(f);
    if (cur >= 3) return this.flash('Action already verified.');
    this.setStage(f, cur + 1);
  }

  bulkUpdate(): void {
    const ids = [...this.checked()];
    if (!ids.length) return this.flash('Select actions with the checkboxes first.');
    ids.forEach((id) => {
      const f = this.findings.items().find((x) => x.id === id);
      if (f && actionStage(f) < 3) this.setStage(f, actionStage(f) + 1);
    });
    this.checked.set(new Set());
    this.flash(`${ids.length} action(s) advanced.`);
  }

  addRemark(f: InspectionFinding): void {
    const t = this.remark.trim();
    if (!t) return;
    this.update(f, {}, `Remark: ${t}`);
    this.remark = '';
    this.remarkOpen.set(false);
    this.flash('Remark added.');
  }

  addEvidence(f: InspectionFinding, ev: Event): void {
    const files = Array.from((ev.target as HTMLInputElement).files ?? []);
    for (const file of files) {
      const r = new FileReader();
      r.onload = () => this.update(f, { evidence: [...(this.findings.items().find((x) => x.id === f.id)?.evidence ?? []), String(r.result)] }, `Evidence added: ${file.name}`);
      r.readAsDataURL(file);
    }
    (ev.target as HTMLInputElement).value = '';
    if (files.length) this.flash(`${files.length} file(s) attached.`);
  }

  openModal(): void {
    this.newFinding = this.withoutAction()[0]?.id ?? '';
    this.newDesc = '';
    this.newAssignee = '';
    this.newDate = '';
    this.newType = this.actionTypes[0]!;
    this.modalOpen.set(true);
  }

  saveNew(): void {
    const f = this.findings.items().find((x) => x.id === this.newFinding);
    if (!f) return this.flash('Pick a finding.');
    if (!this.newDesc.trim()) return this.flash('Action description is required.');
    this.update(f, {
      correctiveAction: this.newDesc.trim(),
      actionType: this.newType,
      assignedTo: this.newAssignee || f.assignedTo,
      dueDate: this.newDate || f.dueDate
    }, 'Corrective action defined');
    this.modalOpen.set(false);
    this.selectedId.set(f.id);
    this.setTab('actions');
    this.flash(`Corrective action added to ${f.findingCode}.`);
  }

  export(): void {
    const rows = this.filtered().map((f) => ({
      'Finding ID': f.findingCode,
      Finding: f.title,
      'Corrective Action': f.correctiveAction,
      'Assigned To': this.assignee(f),
      Priority: defectPriority(f),
      'Target Date': f.dueDate ?? '',
      Status: actionStatus(f)
    }));
    if (!rows.length) return this.flash('Nothing to export.');
    downloadCsv(`corrective-actions-${this.today}.csv`, rows);
  }

  flash(m: string): void {
    this.toast.set(m);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3000);
  }
}
