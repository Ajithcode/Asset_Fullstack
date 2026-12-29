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
import { CorrectiveActionRequest, FindingScreenApi, InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { FindingEvidence, InspectionFinding } from '../shared/inspection.models';
import { downloadCsv, fmtDate, fmtDateTime, initials, isoDay } from '../shared/insp-utils';
import { BulkUpdateDialog } from '../findings/bulk-update-dialog';
import { findingHistory } from '../findings/finding-history';

type ListTab = 'findings' | 'actions' | 'tracker';
type PanelTab = 'details' | 'action' | 'progress' | 'history';
type ActionStatus = 'Open' | 'In Progress' | 'Completed';

/** Action stages; `status` is what POST /corrective-action/status takes (Verified comes from verification). */
const STAGES = [
  { label: 'Initiated', status: 'Open' },
  { label: 'In Progress', status: 'In Progress' },
  { label: 'Completed', status: 'Completed' },
  { label: 'Verified', status: '' }
] as const;
const STAGE_OF: Record<string, number> = { Initiated: 0, 'In Progress': 1, Completed: 2, Verified: 3 };
const ACTION_TYPES = ['Repair / Replace', 'Adjust / Calibrate', 'Clean / Lubricate', 'Inspect / Test', 'Training', 'Procedure Update', 'Other'];

/** Stage index 0-3 of a finding's corrective action (server `actionStatus`, else derived from the status). */
export function actionStage(f: InspectionFinding): number {
  if (f.actionStatus && f.actionStatus in STAGE_OF) return STAGE_OF[f.actionStatus]!;
  return f.status === 'Closed' ? 3 : f.status === 'Pending Verification' ? 2 : f.status === 'In Progress' ? 1 : 0;
}

export function actionStatus(f: InspectionFinding): ActionStatus {
  const l = f.actionStatusLabel;
  if (l === 'Open' || l === 'In Progress' || l === 'Completed') return l;
  const s = actionStage(f);
  return s >= 2 ? 'Completed' : s === 1 ? 'In Progress' : 'Open';
}

/** Action priority (server), else the finding's priority. */
export function actionPriority(f: InspectionFinding): string {
  return f.actionPriority || f.priority || '';
}

/** Target date of the action, else the finding's due date. */
export function actionTarget(f: InspectionFinding): string | null {
  return f.actionTargetDate || f.dueDate || null;
}

/** Inspection Findings – Corrective Action: define, assign, track and close corrective actions. */
@Component({
  selector: 'app-insp-findings-corrective-action',
  imports: [FormsModule, RouterLink, LucideAngularModule, BulkUpdateDialog],
  templateUrl: './findings-corrective-action.html',
  styleUrls: ['../shared/insp-page.css', './findings-corrective-action.css']
})
export class FindingCorrectiveActionPage {
  private readonly api = inject(InspectionApi);
  private readonly screen = inject(FindingScreenApi);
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
  readonly actionPriority = actionPriority;
  readonly actionTarget = actionTarget;
  readonly actionStatus = actionStatus;
  readonly actionStage = actionStage;
  readonly stages = STAGES;
  readonly today = isoDay(new Date());
  /** Picker values from GET /form-options. */
  readonly actionTypes = computed(() => this.screen.options()?.actionTypes ?? ACTION_TYPES);
  readonly priorities = computed(() => this.screen.options()?.priorities ?? ['Critical', 'High', 'Medium', 'Low']);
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
  readonly bulkOpen = signal(false);
  readonly saving = signal(false);
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;
  remark = '';

  // Add Corrective Action modal
  newFinding = '';
  newDesc = '';
  newAssignee = '';
  newDate = '';
  newType = ACTION_TYPES[0]!;

  constructor() {
    this.api.findings.load();
    this.screen.loadOptions();
    this.screen.loadSummary();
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
    return p === 'High' || p === 'Critical' ? 'pr pr--high' : p === 'Medium' ? 'pr pr--med' : 'pr pr--low';
  }

  isOverdue(f: InspectionFinding): boolean {
    const t = actionTarget(f);
    if (actionStage(f) < 2 && t) return t.slice(0, 10) < this.today;
    return typeof f.isOverdue === 'boolean' ? f.isOverdue && actionStage(f) < 2 : false;
  }

  readonly withAction = computed(() => this.scoped().filter((f) => f.hasCorrectiveAction ?? !!f.correctiveAction));

  readonly kpis = computed(() => {
    // Server tiles (GET /summary) while the header is unscoped; otherwise count the scoped list.
    const server = this.screen.summary()?.correctiveActions;
    if (server) {
      return {
        total: server.totalFindings, open: server.open, progress: server.inProgress, completed: server.completed,
        avg: (server.averageClosureDays ?? 0).toFixed(1), onTime: server.onTimeClosurePercent.toFixed(1)
      };
    }
    const acts = this.withAction();
    const st = (s: ActionStatus) => acts.filter((f) => actionStatus(f) === s).length;
    const done = acts.filter((f) => f.actionCompletedAt && (f.actionCreatedAt || f.createdAt));
    const days = done.map((f) => (Date.parse(f.actionCompletedAt!) - Date.parse((f.actionCreatedAt || f.createdAt)!)) / 86400000).filter((d) => d >= 0);
    const onTime = done.filter((f) => actionTarget(f) && f.actionCompletedAt!.slice(0, 10) <= actionTarget(f)!.slice(0, 10)).length;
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
      if (pr && actionPriority(f) !== pr) return false;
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
  /** GET /{id}/history for the History tab. */
  readonly history = findingHistory(() => this.selected(), (m) => this.flash(m)).entries;
  readonly selectedEvidence = computed<FindingEvidence[]>(() => this.selected()?.evidenceItems ?? []);
  readonly people = computed(() => {
    const s = new Set<string>(this.screen.options()?.assignees ?? []);
    this.findings.items().forEach((f) => { if (f.owner) s.add(f.owner); if (f.assignedTo) s.add(f.assignedTo); });
    return [...s].sort();
  });
  /** Open findings with no action yet (GET /form-options), for the Add Corrective Action modal. */
  readonly withoutAction = computed(() => {
    const server = this.screen.options()?.findingsWithoutAction;
    if (server) return server.map((o) => ({ id: o.id, findingCode: o.findingCode, title: o.title }));
    return this.findings.items().filter((f) => !(f.hasCorrectiveAction ?? !!f.correctiveAction) && f.status !== 'Closed');
  });

  /** Date shown under a step, from the action's own timestamps. */
  stepDate(f: InspectionFinding, i: number): string {
    const at = [f.actionCreatedAt, f.actionStartedAt, f.actionCompletedAt, f.closedAt][i];
    return at ? fmtDate(at).replace(/ \d{4}$/, '') : '';
  }

  actionTypeOf(f: InspectionFinding): string {
    return f.actionType || '';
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

  private done(msg: string, after?: () => void): { next: () => void; error: (e: unknown) => void } {
    this.saving.set(true);
    return {
      next: () => {
        this.saving.set(false);
        after?.();
        this.flash(msg);
      },
      error: (e) => {
        this.saving.set(false);
        this.flash(apiErrorMessage(e));
      }
    };
  }

  /** PUT /{id}/corrective-action: edits to the selected action's fields. */
  update(f: InspectionFinding, body: CorrectiveActionRequest, note: string): void {
    if (!(f.hasCorrectiveAction ?? !!f.correctiveAction)) return this.flash('Add a corrective action to this finding first.');
    this.screen.updateAction(f.id, body).subscribe(this.done(`${f.findingCode}: ${note}.`));
  }

  setPriority(f: InspectionFinding, p: string): void {
    this.update(f, { priority: p }, `priority changed to ${p}`);
  }

  /** POST /{id}/corrective-action/status; Verified is set by verification. */
  setStage(f: InspectionFinding, i: number): void {
    this.menuOpen.set(false);
    const s = STAGES[i]!;
    if (!(f.hasCorrectiveAction ?? !!f.correctiveAction)) return this.flash('Add a corrective action to this finding first.');
    if (i === actionStage(f)) return;
    if (!s.status) return this.flash('Actions are verified on the Findings – Verification page.');
    this.screen.setActionStatus(f.id, s.status).subscribe(this.done(`${f.findingCode} → ${s.label}.`));
  }

  advance(f: InspectionFinding): void {
    const cur = actionStage(f);
    if (cur >= 3) return this.flash('Action already verified.');
    this.setStage(f, cur + 1);
  }

  /** DELETE /{id}/corrective-action (not once Completed or Verified). */
  removeAction(f: InspectionFinding): void {
    this.menuOpen.set(false);
    this.screen.deleteAction(f.id).subscribe(this.done(`Corrective action removed from ${f.findingCode}.`));
  }

  checkedList(): string[] {
    return [...this.checked()];
  }

  /** POST /bulk-update for the checked findings. */
  bulkUpdate(): void {
    if (!this.checked().size) return this.flash('Select actions with the checkboxes first.');
    this.bulkOpen.set(true);
  }

  onBulkDone(message: string): void {
    this.bulkOpen.set(false);
    this.checked.set(new Set());
    this.flash(message);
  }

  /** POST /{id}/remarks */
  addRemark(f: InspectionFinding): void {
    const t = this.remark.trim();
    if (!t) return;
    this.screen.addRemark(f.id, t).subscribe(
      this.done('Remark added.', () => {
        this.remark = '';
        this.remarkOpen.set(false);
      })
    );
  }

  /** Multipart POST /{id}/evidence */
  addEvidence(f: InspectionFinding, ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    if (!files.length) return;
    this.screen
      .uploadEvidence(f.id, files.slice(0, 10), { stage: 'Finding', captureDevice: 'Web', capturedBy: this.screen.currentUser() })
      .subscribe(this.done(`${Math.min(files.length, 10)} file(s) attached.`));
  }

  isImage(e: FindingEvidence): boolean {
    return e.mediaType !== 'Video' && /^(https?:|data:image|\/)/i.test(e.url);
  }

  openModal(): void {
    this.screen.loadOptions(true);
    this.newFinding = this.withoutAction()[0]?.id ?? '';
    this.newDesc = '';
    this.newAssignee = '';
    this.newDate = '';
    this.newType = this.actionTypes()[0] ?? '';
    this.modalOpen.set(true);
  }

  /** POST /{id}/corrective-action */
  saveNew(): void {
    const id = this.newFinding || this.withoutAction()[0]?.id;
    const f = this.withoutAction().find((x) => x.id === id);
    if (!f) return this.flash('Pick a finding.');
    if (!this.newDesc.trim()) return this.flash('Action description is required.');
    this.screen
      .addAction(f.id, {
        description: this.newDesc.trim(),
        actionType: this.newType || undefined,
        assignedTo: this.newAssignee || undefined,
        targetDate: this.newDate || undefined
      })
      .subscribe(
        this.done(`Corrective action added to ${f.findingCode}.`, () => {
          this.modalOpen.set(false);
          this.selectedId.set(f.id);
          this.setTab('actions');
        })
      );
  }

  export(): void {
    const rows = this.filtered().map((f) => ({
      'Finding ID': f.findingCode,
      Finding: f.title,
      'Corrective Action': f.correctiveAction,
      'Assigned To': this.assignee(f),
      Priority: actionPriority(f),
      'Target Date': actionTarget(f) ?? '',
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
