import { Component, DestroyRef, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, catchError, forkJoin, of, switchMap } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Activity,
  Calendar,
  ChartColumn,
  Check,
  CircleAlert,
  CircleCheck,
  CircleX,
  ClipboardList,
  Download,
  Eye,
  Image,
  List,
  MapPin,
  Package,
  Pencil,
  Play,
  Plus,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Upload,
  User,
  Wrench,
  X,
} from 'lucide-angular';
import { AuthService, DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { LogStatus, ProgressEntry, ProgressJob, StageState } from './progress-log.model';
import { AssetProgressEntry, ProgressFeedEvent, ProgressLogApiService, ProgressSummary } from './progress-log-api.service';
import { localIso } from '../shared/wip-api.service';

type DetailTab = 'overview' | 'entries' | 'stages' | 'tasks' | 'resources' | 'issues' | 'attachments' | 'history';

const pad = (n: number) => String(n).padStart(2, '0');
const clamp = (n: number) => Math.max(0, Math.min(100, Math.round(n)));

@Component({
  selector: 'app-progress-log',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './progress-log.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './progress-log-page.css', '../shared/wip-purple-theme.css'],
})
export class ProgressLog implements OnDestroy {
  readonly icons = {
    Activity, Calendar, ChartColumn, Check, CircleAlert, CircleCheck, CircleX, ClipboardList, Download, Eye, Image, List, MapPin, Package, Pencil, Play,
    Plus, RotateCcw, Search, Settings, ShieldCheck, Upload, User, Wrench, X,
  };

  private readonly api = inject(ProgressLogApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  /** Option lists from GET /api/progress-logs/filter-options (defaults until it answers) */
  stages: string[] = ['Preparation', 'Dismantling', 'Installation', 'Testing', 'Commissioning'];
  statuses: LogStatus[] = ['Not Started', 'In Progress', 'On Track', 'At Risk', 'Delayed', 'On Hold', 'Completed'];
  /** What an update / the status menu may report */
  updateStatuses: LogStatus[] = ['In Progress', 'On Track', 'At Risk', 'Delayed', 'On Hold', 'Completed'];
  processes = ['Production', 'Maintenance', 'Inspection', 'Operations', 'Safety / Compliance'];
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'entries', label: 'Progress Entries' }, { key: 'stages', label: 'Stage & Milestone' },
    { key: 'tasks', label: 'Task Status' }, { key: 'resources', label: 'Resources & Material' }, { key: 'issues', label: 'Issues & Delays' },
    { key: 'attachments', label: 'Attachments' }, { key: 'history', label: 'History' },
  ];

  /** Job rows from GET /api/progress-logs */
  jobs: ProgressJob[] = [];
  /** Header counts from GET /api/progress-logs/summary */
  summary: ProgressSummary | null = null;
  loading = true;
  error = '';
  busy = false;

  search = '';
  fJob = '';
  fProcess = '';
  fStage = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openCode: string | null = null;
  tab: DetailTab = 'overview';

  // Add / update progress dialog
  dialogOpen = false;
  showErrors = false;
  draft = this.blankDraft();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the option lists, then the job rows and the header counts. */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api
      .options()
      .pipe(
        catchError(() => of(null)),
        switchMap((o) => {
          if (o) {
            if (o.stages?.length) this.stages = o.stages;
            if (o.statuses?.length) this.statuses = o.statuses;
            if (o.updateStatuses?.length) this.updateStatuses = o.updateStatuses;
            if (o.processes?.length) this.processes = o.processes;
          }
          return forkJoin({ jobs: this.api.list(this.stages), summary: this.api.summary().pipe(catchError(() => of(null))) });
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ jobs, summary }) => {
          this.jobs = jobs;
          this.summary = summary;
          this.loading = false;
          if (this.openCode) this.loadDetail(this.openCode);
        },
        error: (err) => {
          this.error = this.auth.errorMessage(err, 'Could not load progress logs. Check that the WIP service is running.');
          this.loading = false;
        },
      });
  }

  private loadDetail(code: string): void {
    const job = this.jobs.find((j) => j.code === code);
    if (!job) return;
    this.api.detail(job).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (d) => (this.jobs = this.jobs.map((j) => (j.code === code ? d : j))),
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load ${code}.`), true),
    });
  }

  /** Runs a write, then reloads the rows (and the open job). */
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

  // ===== Counts =====
  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteJobs(): ProgressJob[] {
    return this.jobs.filter((j) => (!siteIdOf(j.location) || this.siteScope.matches(j.location)) && this.loggedInRange(j));
  }
  /** Date range chosen in the header: jobs with progress logged in it. */
  private readonly dateScope = inject(DateScopeService);
  private loggedInRange(j: ProgressJob): boolean {
    return j.entries.length ? j.entries.some((e) => this.dateScope.matches(e.at)) : !j.lastUpdate || this.dateScope.matches(j.lastUpdate);
  }
  /** Close an open job that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { if (this.openCode && !this.siteJobs.some((j) => j.code === this.openCode)) this.closeDetail(); });
  });

  /** Header counts: GET /summary; the loaded rows only if it did not answer. */
  get total(): number { return this.summary ? this.summary.totalJobs : this.siteJobs.length; }
  countOf(s: LogStatus): number {
    const k: Record<string, keyof ProgressSummary> = { 'On Track': 'onTrack', 'In Progress': 'inProgress', 'At Risk': 'atRisk', Delayed: 'delayed', 'On Hold': 'onHold', Completed: 'completed', 'Not Started': 'notStarted' };
    return this.summary ? this.summary[k[s]] : this.siteJobs.filter((j) => j.status === s).length;
  }
  get overall(): number {
    if (this.summary) return Math.round(this.summary.overallProgress);
    const jobs = this.siteJobs;
    return jobs.length ? Math.round(jobs.reduce((a, j) => a + j.progress, 0) / jobs.length) : 0;
  }

  // ===== Filtering =====
  get filtered(): ProgressJob[] {
    const q = this.search.trim().toLowerCase();
    return this.siteJobs.filter(
      (j) =>
        (!q || [j.code, j.title, j.asset, j.location].some((x) => (x ?? '').toLowerCase().includes(q))) &&
        (!this.fJob || j.code === this.fJob) &&
        (!this.fProcess || j.process === this.fProcess) &&
        (!this.fStage || j.stageName === this.fStage) &&
        (!this.fStatus || j.status === this.fStatus),
    );
  }

  resetFilters(): void {
    this.search = this.fJob = this.fProcess = this.fStage = this.fStatus = '';
  }

  get allSelected(): boolean {
    const rows = this.filtered;
    return rows.length > 0 && rows.every((j) => this.selected.has(j.code));
  }
  toggleAll(on: boolean): void { this.filtered.forEach((j) => (on ? this.selected.add(j.code) : this.selected.delete(j.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  get open(): ProgressJob | undefined {
    return this.jobs.find((j) => j.code === this.openCode);
  }

  view_(j: ProgressJob): void {
    if (this.openCode !== j.code) { this.feed = null; this.assetEntries = null; this.extraError = ''; }
    this.openCode = j.code;
    this.tab = 'overview';
    this.loadDetail(j.code);
    setTimeout(() => document.getElementById('pl-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; this.feed = null; this.assetEntries = null; this.extraError = ''; }

  // ===== Execution feed, asset updates, entry edit / delete =====
  /** GET /api/wip-progress for the open job (History tab). */
  feed: ProgressFeedEvent[] | null = null;
  /** GET /api/progress-logs/asset/{assetId} for the open job's asset. */
  assetEntries: AssetProgressEntry[] | null = null;
  extraError = '';
  /** Server id of the update the dialog edits ('' = add a new update). */
  editingId = '';

  selectTab(j: ProgressJob, key: DetailTab): void {
    this.tab = key;
    if (key === 'history' && !this.feed) {
      this.extraError = '';
      this.api.feed(j.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (f) => { if (this.openCode === j.code) this.feed = f; },
        error: (err) => (this.extraError = this.auth.errorMessage(err, `Could not load the execution history of ${j.code}.`)),
      });
    }
  }

  showAssetUpdates(j: ProgressJob): void {
    if (!j.assetId) return;
    this.extraError = '';
    this.api.byAsset(j.assetId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => { if (this.openCode === j.code) this.assetEntries = list; },
      error: (err) => (this.extraError = this.auth.errorMessage(err, 'Could not load updates for this asset.')),
    });
  }

  /** System / Device rows were written by the execution engine and are read-only. */
  isEngineEntry(e: ProgressEntry): boolean { return e.source === 'System' || e.source === 'Device'; }

  editEntry(j: ProgressJob, e: ProgressEntry): void {
    if (!e.id || this.isEngineEntry(e)) return;
    this.draft = { code: j.code, stage: e.stage, task: e.task, progress: e.progress, status: this.reportable((e.status as LogStatus) ?? j.status), remarks: e.remarks };
    this.editingId = e.id;
    this.showErrors = false;
    this.dialogOpen = true;
  }

  deleteEntry(j: ProgressJob, e: ProgressEntry): void {
    if (!e.id || this.isEngineEntry(e) || !window.confirm(`Delete the ${e.progress}% update of ${this.fmt(e.at)}?`)) return;
    this.run(this.api.removeEntry(e.id), `Update deleted from ${j.code}.`);
  }

  feedStamp(iso: string | null): string { return this.fmt(localIso(iso)); }

  /** PATCH /jobs/{jobId}/status */
  setStatus(j: ProgressJob, status: LogStatus): void {
    this.menuFor = '';
    this.run(this.api.setStatus(j.uid, status), `${j.code} marked ${status}.`);
  }

  /** POST /jobs/{jobId}/stages/complete */
  markStageComplete(j: ProgressJob): void {
    if (j.status === 'Completed') return;
    this.run(this.api.completeStage(j.uid, j.stageName), `${j.stageName || 'Stage'} marked complete.`);
  }

  uploadEvidence(j: ProgressJob): void {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'image/*,video/*';
    input.onchange = () => {
      const f = input.files?.[0];
      if (!f) return;
      const kind = f.type.startsWith('video') ? 'video' : f.type.startsWith('image') ? 'photo' : 'document';
      this.run(this.api.addEvidence(j.uid, { fileName: f.name, size: f.size, kind }), `Evidence "${f.name}" added to ${j.code}.`);
    };
    input.click();
  }

  // ===== Add / update progress =====
  private blankDraft() {
    return { code: '', stage: this.stages?.[0] ?? '', task: '', progress: 0, status: 'In Progress' as LogStatus, remarks: '' };
  }

  openDialog(j?: ProgressJob): void {
    this.draft = j
      ? { code: j.code, stage: j.stageName, task: '', progress: j.progress, status: this.reportable(j.status), remarks: '' }
      : this.blankDraft();
    this.editingId = '';
    this.showErrors = false;
    this.menuFor = '';
    this.dialogOpen = true;
  }

  get draftJob(): ProgressJob | undefined { return this.jobs.find((j) => j.code === this.draft.code); }

  get draftInvalid(): boolean {
    const d = this.draft;
    const j = this.draftJob;
    return !j || !d.remarks.trim() || Number.isNaN(Number(d.progress)) || Number(d.progress) < 0 || Number(d.progress) > 100 || (!!j && Number(d.progress) < 0);
  }

  onDraftJob(): void {
    const j = this.draftJob;
    if (j) Object.assign(this.draft, { stage: j.stageName, progress: j.progress, status: this.reportable(j.status) });
  }

  private reportable(s: LogStatus): LogStatus {
    return this.updateStatuses.includes(s) ? s : 'In Progress';
  }

  saveProgress(): void {
    this.showErrors = true;
    const j = this.draftJob;
    if (this.draftInvalid || !j) return;
    const d = this.draft;
    const progress = clamp(Number(d.progress));
    const status: LogStatus = progress === 100 ? 'Completed' : d.status === 'Completed' ? 'In Progress' : d.status;
    if (this.editingId) {
      const edit = { stage: d.stage || '', task: d.task.trim(), progressPercentage: progress, status, remarks: d.remarks.trim() };
      this.run(this.api.updateEntry(this.editingId, edit), `Update for ${j.code} saved (${progress}%).`, () => {
        this.dialogOpen = false;
        this.editingId = '';
        this.feed = null;
      });
      return;
    }
    const body = { jobOrderId: j.uid, stage: d.stage || undefined, task: d.task.trim() || undefined, progressPercentage: progress, status, remarks: d.remarks.trim() };
    this.run(this.api.addUpdate(body), `Progress logged for ${j.code} (${progress}%).`, () => {
      this.dialogOpen = false;
      this.openCode = j.code;
    });
  }

  // ===== Display helpers =====
  fmtDate(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)}${s.length > 10 ? ' ' + s.slice(11, 16) : ''}` : '–'; }
  statusClass(s: LogStatus): string { return 'ls--' + (s ?? '').toLowerCase().replace(/\s+/g, '-'); }
  pctClass(p: number): string { return p >= 100 ? 'pc--done' : p >= 60 ? 'pc--mid' : 'pc--low'; }
  stageLabel(j: ProgressJob, i: number): string { return `${j.stageNames[i]} (${j.stagePct[i]}%)`; }
  stageState(j: ProgressJob, i: number): StageState { return j.stageStates[i] ?? (j.stagePct[i] >= 100 ? 'done' : i === j.stage ? 'now' : 'todo'); }
  processIcon(p: string) {
    return p === 'Production' ? this.icons.Package : p === 'Maintenance' ? this.icons.Wrench : p === 'Inspection' ? this.icons.ClipboardList : p === 'Operations' ? this.icons.Settings : this.icons.ShieldCheck;
  }
  /** Progress ring stroke offset (r=52). */
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - p / 100); }

  // ===== Trend chart =====
  readonly chart = { x0: 38, x1: 286, y0: 14, y1: 124 };
  readonly yTicks = [100, 80, 60, 40, 20, 0];
  yOf(p: number): number { return this.chart.y1 - (p / 100) * (this.chart.y1 - this.chart.y0); }

  trend(j: ProgressJob): { x: number; y: number; p: number; at: string }[] {
    const pts = [...j.entries].sort((a, b) => a.at.localeCompare(b.at)).map((e) => ({ p: e.progress, at: e.at }));
    if (pts.length === 1) pts.unshift({ p: 0, at: j.plannedStart });
    const { x0, x1 } = this.chart;
    return pts.map((t, i) => ({ ...t, x: x0 + ((x1 - x0) * i) / Math.max(1, pts.length - 1), y: this.yOf(t.p) }));
  }
  trendLine(j: ProgressJob): string { return this.trend(j).map((t) => `${t.x},${t.y}`).join(' '); }
  trendArea(j: ProgressJob): string {
    const t = this.trend(j);
    return `${t[0].x},${this.chart.y1} ${this.trendLine(j)} ${t[t.length - 1].x},${this.chart.y1}`;
  }
  shortDay(s: string): string { return this.fmtDate(s).slice(0, 6); }

  /** Server CSV (GET /export) with the filters on screen. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    const filter = { search: this.search.trim(), jobOrderId: this.fJob, process: this.fProcess, stage: this.fStage, status: this.fStatus };
    this.api.exportCsv(filter).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (blob) => {
        this.busy = false;
        const d = new Date();
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `progress-log-${d.getFullYear()}${pad(d.getMonth() + 1)}${pad(d.getDate())}.csv`;
        a.click();
        URL.revokeObjectURL(url);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not export progress logs.'), true);
      },
    });
  }

  toggleMenu(key: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === key ? '' : key; }

  @HostListener('document:click') closeMenus(): void { this.menuFor = ''; }
  @HostListener('document:keydown.escape') onEscape(): void { this.menuFor = ''; this.dialogOpen = false; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
