import { Component, DestroyRef, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, catchError, forkJoin, of } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Calendar,
  CalendarClock,
  ChartColumn,
  Check,
  CircleAlert,
  CircleCheck,
  ClipboardList,
  Cog,
  Eye,
  FileText,
  Flag,
  LayoutGrid,
  List,
  MapPin,
  Package,
  Paperclip,
  Pencil,
  Plus,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Target,
  TriangleAlert,
  User,
  UserPlus,
  Users,
  X,
  Zap,
} from 'lucide-angular';
import { AuthService, DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { ActionStatus, Issue, IssuePriority, IssueStatus, SlaState } from './issue.model';
import { IssueDetailsBody, IssueOptions, IssueRecord, IssueRow, IssuesDelaysApiService } from './issues-delays-api.service';
import { localIso } from '../shared/wip-api.service';

type Tab = 'details' | 'impact' | 'investigation' | 'resolution' | 'sla' | 'attachments' | 'activity';
type Dialog = 'log' | 'update' | 'delay' | null;

const TYPES = ['Equipment Issue', 'Material Issue', 'Quality Issue', 'Resource Issue', 'Infrastructure Issue'];
const PRIORITIES: IssuePriority[] = ['Critical', 'High', 'Medium', 'Low'];
const STATUSES: IssueStatus[] = ['Open', 'Assigned', 'In Progress', 'Resolved', 'Closed'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');


@Component({
  selector: 'app-issues-delays',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './issues-delays.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './issues-delays.css', '../shared/wip-purple-theme.css'],
})
export class IssuesDelays implements OnDestroy {
  readonly icons = {
    Calendar, CalendarClock, ChartColumn, Check, CircleAlert, CircleCheck, ClipboardList, Cog, Eye, FileText, Flag, LayoutGrid, List, MapPin, Package, Paperclip, Pencil, Plus,
    RotateCcw, Search, Settings, ShieldCheck, Target, TriangleAlert, User, UserPlus, Users, X, Zap,
  };

  private readonly api = inject(IssuesDelaysApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  /** Option lists from GET /api/wip-issues/filter-options (defaults until it answers) */
  types = TYPES;
  priorities = PRIORITIES;
  statuses = STATUSES;
  locations: string[] = [];
  /** Open job orders an issue can be logged against */
  jobOptions: IssueOptions['jobs'] = [];
  readonly detailTabs: { key: Tab; label: string }[] = [
    { key: 'details', label: 'Details' }, { key: 'impact', label: 'Impact & Delay' }, { key: 'investigation', label: 'Investigation & Root Cause' },
    { key: 'resolution', label: 'Resolution & Action Plan' }, { key: 'sla', label: 'SLA & Escalation' }, { key: 'attachments', label: 'Attachments' },
    { key: 'activity', label: 'Activity & History' },
  ];

  /** Header figures from GET /api/wip-issues/board (kpis) and /summary */
  summary = { total: 0, resolved: 0, inProgress: 0, overdue: 0, delays: 0, sla: 0 };

  /** Issues from GET /api/wip-issues/board */
  issues: IssueRow[] = [];
  /** Open issue with its steps / actions / attachments / history (GET /{id}) */
  private detail: IssueRow | null = null;
  loading = true;
  error = '';
  busy = false;

  search = '';
  fType = '';
  fPriority = '';
  fJob = '';
  fLocation = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openId: string | null = null;
  tab: Tab = 'details';
  editing = false;
  draft: IssueRow | null = null;

  /** Issue record of the open issue (GET /api/issue-masters/{id}) with its editable severity / resolution remarks / closed date */
  record: IssueRecord | null = null;
  recForm = { severity: '', resolutionRemarks: '', closedDate: '' };
  /** Other issues on the same asset / job (GET /api/issue-masters/asset/{assetId} and /job/{jobId}) */
  relatedByAsset: IssueRecord[] = [];
  relatedByJob: IssueRecord[] = [];

  dialog: Dialog = null;
  showErrors = false;
  form = this.blank();
  note = '';
  delayHrs = 0;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        if (o.types?.length) this.types = o.types;
        if (o.priorities?.length) this.priorities = o.priorities;
        if (o.statuses?.length) this.statuses = o.statuses;
        this.locations = o.locations ?? [];
        this.jobOptions = o.jobs ?? [];
      },
      error: () => undefined,
    });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the board and the header figures. */
  load(): void {
    this.loading = true;
    this.error = '';
    forkJoin({ board: this.api.board(), summary: this.api.summary().pipe(catchError(() => of(null))) })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ board, summary }) => {
          this.issues = board.rows;
          const k = board.kpis;
          this.summary = {
            total: k.total, resolved: k.resolved, inProgress: k.inProgress,
            overdue: summary?.overdue ?? k.breached,
            delays: summary?.activeDelays ?? board.rows.filter((i) => i.delay > 0 && i.status !== 'Resolved' && i.status !== 'Closed').length,
            sla: summary?.slaCompliance ?? 0,
          };
          this.loading = false;
          if (this.openId) this.loadDetail(this.openId);
        },
        error: (err) => {
          this.error = this.auth.errorMessage(err, 'Could not load issues. Check that the WIP service is running.');
          this.loading = false;
        },
      });
  }

  private loadDetail(id: string): void {
    const row = this.issues.find((i) => i.id === id);
    if (!row) return;
    this.api.detail(row.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (d) => {
        if (this.openId === id && !this.editing) this.detail = d;
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load ${id}.`), true),
    });
    this.loadRecord(row);
  }

  /** The issue record and the other issues of its asset and job (/api/issue-masters). */
  private loadRecord(row: IssueRow): void {
    const id = row.id;
    const others = (list: IssueRecord[]) => {
      const client = this.auth.getUser()?.clientId;
      return list.filter((r) => !r.isDeleted && r.id !== row.uid && (!client || !r.clientId || r.clientId === client));
    };
    this.api.record(row.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        if (this.openId !== id) return;
        this.record = r;
        this.recForm = { severity: r.severity ?? '', resolutionRemarks: r.resolutionRemarks ?? '', closedDate: r.closedDate ? localIso(r.closedDate) : '' };
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the record of ${id}.`), true),
    });
    this.relatedByAsset = [];
    this.relatedByJob = [];
    if (row.asset) {
      this.api.recordsOfAsset(row.asset).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (list) => { if (this.openId === id) this.relatedByAsset = others(list); },
        error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the issues of ${row.asset}.`), true),
      });
    }
    if (row.jobOrderId) {
      this.api.recordsOfJob(row.jobOrderId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (list) => { if (this.openId === id) this.relatedByJob = others(list); },
        error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the issues of ${row.job || 'the job'}.`), true),
      });
    }
  }

  /** PUT /api/issue-masters/{id}: severity, resolution remarks and closed date. */
  saveRecord(): void {
    const r = this.record;
    if (!r) return;
    const f = this.recForm;
    this.run(this.api.updateRecord(r, { severity: f.severity.trim() || null, resolutionRemarks: f.resolutionRemarks.trim() || null, closedDate: f.closedDate || null }, this.auth.getUser()?.userName ?? null),
      `${r.issueId} record saved.`);
  }

  /** Opens a related issue when it is on the board. */
  openRelated(r: IssueRecord): void {
    const i = this.issues.find((x) => x.uid === r.id);
    if (i) this.view_(i);
  }

  /** DELETE /api/issue-masters/{id} */
  deleteIssue(i: Issue): void {
    this.menuFor = '';
    if (!confirm(`Delete issue ${i.id}?`)) return;
    this.run(this.api.removeRecord(this.uidOf(i)), `${i.id} deleted.`, () => {
      if (this.openId === i.id) this.closeDetail();
    });
  }

  /** Runs a write, then reloads the board (and the open issue). */
  private run(call: Observable<unknown>, message: string, after?: () => void): void {
    if (this.busy) return;
    this.busy = true;
    call
      .pipe(
        catchError((err) => {
          this.showToast(this.auth.errorMessage(err), true);
          return of(undefined);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((res) => {
        this.busy = false;
        if (res === undefined) return;
        after?.();
        this.showToast(message);
        this.load();
      });
  }

  private uidOf(i: Issue): string {
    return this.issues.find((x) => x.id === i.id)?.uid ?? '';
  }

  // ===== Filtering =====

  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private inSite(location: string): boolean { return !siteIdOf(location) || this.siteScope.matches(location); }
  /** Date range chosen in the header: issues reported in it. */
  private readonly dateScope = inject(DateScopeService);
  /** Close an open issue that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { const o = this.open; if (o && (!this.inSite(o.location) || (o.reportedOn && !this.dateScope.matches(o.reportedOn)))) this.closeDetail(); });
  });

  get jobs(): string[] { return [...new Set(this.issues.map((i) => i.job).filter(Boolean))].sort(); }

  get filtered(): Issue[] {
    const q = this.search.trim().toLowerCase();
    return this.issues.filter(
      (i) =>
        this.inSite(i.location) && (!i.reportedOn || this.dateScope.matches(i.reportedOn)) &&
        (!this.fType || i.type === this.fType) && (!this.fPriority || i.priority === this.fPriority) && (!this.fJob || i.job === this.fJob) &&
        (!this.fLocation || i.location === this.fLocation) && (!this.fStatus || i.status === this.fStatus) &&
        (!q || `${i.id} ${i.title} ${i.job} ${i.asset} ${i.assetName}`.toLowerCase().includes(q)),
    );
  }

  resetFilters(): void { this.search = this.fType = this.fPriority = this.fJob = this.fLocation = this.fStatus = ''; }

  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((i) => this.selected.has(i.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((i) => (on ? this.selected.add(i.id) : this.selected.delete(i.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Display helpers =====

  priorityClass(p: IssuePriority): string { return 'pr--' + (p ?? '').toLowerCase(); }
  statusClass(s: IssueStatus): string { return 'is--' + (s ?? '').toLowerCase().replace(/\s+/g, '-'); }
  actionClass(s: ActionStatus): string { return 'ac--' + (s ?? '').toLowerCase().replace(/\s+/g, '-'); }
  typeIcon(t: string) {
    return ({ 'Equipment Issue': Settings, 'Material Issue': Package, 'Quality Issue': ShieldCheck, 'Resource Issue': Users, 'Infrastructure Issue': Zap } as Record<string, typeof Settings>)[t] ?? CircleAlert;
  }
  fmtDate(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${MONTHS[m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)} ${s.slice(11, 16)}` : '–'; }
  short(s: string): string { return s ? `${pad(Number(s.slice(8, 10)))}-${MONTHS[Number(s.slice(5, 7)) - 1]}` : ''; }
  hhmm(s: string): string { return s ? s.slice(11, 16) : ''; }
  money(n: number): string { return n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
  stepState(i: Issue, idx: number): 'done' | 'now' | 'todo' {
    const reached = i.steps.filter((s) => s.reached ?? !!s.at).length;
    return idx < reached - 1 ? 'done' : idx === reached - 1 ? 'now' : 'todo';
  }

  // ===== SLA =====

  slaPct(i: Issue): number { return i.slaTargetHrs > 0 ? Math.min(100, Math.round((i.elapsedHrs / i.slaTargetHrs) * 100)) : 0; }
  slaState(i: Issue): SlaState { const p = this.slaPct(i); return i.status === 'Resolved' || i.status === 'Closed' ? 'On Track' : p >= 100 ? 'Breached' : p >= 85 ? 'At Risk' : 'On Track'; }
  slaClass(s: SlaState): string { return s === 'On Track' ? 'is--resolved' : s === 'At Risk' ? 'is--in-progress' : 'pr--critical'; }
  elapsedText(i: Issue): string { const h = Math.floor(i.elapsedHrs); return `${h} hrs ${Math.round((i.elapsedHrs - h) * 60)} min`; }
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - p / 100); }

  // ===== Detail =====

  get open(): IssueRow | null {
    const row = this.issues.find((i) => i.id === this.openId) ?? null;
    return row && this.detail?.id === row.id ? this.detail : row;
  }
  get f(): IssueRow { return (this.editing && this.draft) || (this.open as IssueRow); }

  view_(i: Issue, tab: Tab = 'details'): void {
    if (this.openId !== i.id) { this.detail = null; this.record = null; }
    this.openId = i.id;
    this.tab = tab;
    this.editing = false;
    this.draft = null;
    this.menuFor = '';
    this.loadDetail(i.id);
    setTimeout(() => document.getElementById('is-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; this.editing = false; }

  edit(i: Issue): void {
    this.view_(i);
    this.draft = structuredClone(this.open ?? (i as IssueRow));
    this.editing = true;
  }

  saveEdit(): void {
    const d = this.draft;
    const i = this.open;
    if (!d || !i) return;
    if (!d.title.trim()) return void this.showToast('Enter a title.', true);
    const body = this.details(d);
    if (d.delay !== i.delay) body.estimatedDelayHours = d.delay;
    if (d.slaTargetHrs !== i.slaTargetHrs && d.slaTargetHrs > 0) body.slaTargetHours = d.slaTargetHrs;
    this.run(this.api.update(i.uid, body), `${i.id} saved.`, () => {
      this.editing = false;
      this.draft = null;
    });
  }

  /** PUT /{id} body from the issue's editable fields. */
  private details(i: Issue): IssueDetailsBody {
    return {
      title: i.title.trim(), issueType: i.type || undefined, description: i.description?.trim() || undefined, priority: i.priority, locationId: i.location || undefined,
      productionImpact: i.productionImpact?.trim() || undefined, revisedCompletion: i.revisedCompletion || null, costImpact: i.costImpact ?? undefined,
      rootCause: i.rootCause?.trim() || undefined,
    };
  }

  cancelEdit(): void { this.editing = false; this.draft = null; }

  /**
   * Status menu: Resolved → POST /{id}/resolve; back to an open status from Resolved / Closed → POST /{id}/reopen;
   * otherwise PATCH /{id}/status.
   */
  setStatus(i: Issue, s: IssueStatus): void {
    this.menuFor = '';
    const uid = this.uidOf(i);
    const done = i.status === 'Resolved' || i.status === 'Closed';
    if (s === 'Resolved') return this.resolve(i);
    if (s === 'Assigned' && !done) return this.assign(i);
    if (done && s !== 'Closed') return this.run(this.api.reopen(uid, `Reopened as ${s} from Issues & Delays.`), `${i.id} reopened.`);
    this.run(this.api.setStatus(uid, s), `${i.id} marked as ${s}.`);
  }

  /** PATCH /{id}/assign */
  assign(i: Issue): void {
    if (i.status !== 'Open') return void this.showToast(`${i.id} is already ${i.status.toLowerCase()}.`);
    this.run(this.api.assign(this.uidOf(i), null), `${i.id} assigned.`);
  }

  /** POST /{id}/resolve: the root cause and the completed action plan are sent as the resolution. */
  resolve(i: Issue): void {
    if (i.actions.some((a) => a.status !== 'Completed')) return void this.showToast('Complete all actions before resolving the issue.', true);
    const done = i.actions.map((a) => a.item).join('; ');
    this.run(
      this.api.resolve(this.uidOf(i), { rootCause: i.rootCause?.trim() || undefined, correctiveAction: done || undefined, remarks: done ? undefined : 'Resolved from Issues & Delays.' }),
      `${i.id} resolved.`,
    );
  }

  /** PUT /{id}/actions/{itemNo}: Pending → In Progress → Completed → Pending. */
  cycleAction(i: Issue, k: number): void {
    const a = i.actions[k];
    if (!a || a.no == null) return;
    const status: ActionStatus = a.status === 'Pending' ? 'In Progress' : a.status === 'In Progress' ? 'Completed' : 'Pending';
    this.run(this.api.updateAction(this.uidOf(i), a.no, { ...a, status }), `Action "${a.item}" set to ${status}.`);
  }

  openDialog(d: Dialog): void {
    this.form = this.blank();
    this.note = '';
    this.delayHrs = this.open?.delay ?? 0;
    this.showErrors = false;
    this.dialog = d;
  }

  saveUpdate(): void {
    const i = this.open;
    this.showErrors = true;
    if (!i || !this.note.trim()) return;
    this.run(this.api.addUpdate(i.uid, this.note.trim()), `Update added to ${i.id}.`, () => (this.dialog = null));
  }

  saveDelay(): void {
    const i = this.open;
    this.showErrors = true;
    if (!i || this.delayHrs <= 0) return;
    const hrs = this.delayHrs;
    this.run(this.api.update(i.uid, { ...this.details(i), estimatedDelayHours: hrs }), `Delay of ${hrs} hrs raised on ${i.job || i.id}.`, () => (this.dialog = null));
  }

  attach(i: Issue, e: Event): void {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.run(this.api.attach(this.uidOf(i), file.name), `${file.name} attached to ${i.id}.`);
  }

  // ===== New issue =====

  private blank() {
    return { title: '', type: this.types?.[0] ?? TYPES[0], job: '', asset: '', location: this.locations?.[0] ?? '', priority: 'Medium' as IssuePriority, delay: 0, description: '' };
  }

  saveLog(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.title.trim() || !f.job.trim()) return;
    const body = {
      jobOrderId: f.job, title: f.title.trim(), issueType: f.type || undefined, description: f.description.trim() || undefined, priority: f.priority,
      assetId: f.asset.trim() || undefined, locationId: f.location || undefined, estimatedDelayHours: Number(f.delay) || 0,
    };
    this.run(this.api.create(body), `Issue "${body.title}" logged.`, () => (this.dialog = null));
  }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  /** GET /api/wip-issues/export with the current filters. */
  exportCsv(): void {
    this.api.exportCsv({ search: this.search.trim(), type: this.fType, priority: this.fPriority, jobOrder: this.fJob, location: this.fLocation, status: this.fStatus })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          const a = document.createElement('a');
          a.href = URL.createObjectURL(blob);
          a.download = 'issues.csv';
          a.click();
          URL.revokeObjectURL(a.href);
        },
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not export the issues.'), true),
      });
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialog = null; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
