import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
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
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { Evidence, LogStatus, ProgressEntry, ProgressJob } from './progress-log.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type DetailTab = 'overview' | 'entries' | 'stages' | 'tasks' | 'resources' | 'issues' | 'attachments' | 'history';

const STAGES = ['Preparation', 'Dismantling', 'Installation', 'Testing', 'Commissioning'];
const TOTAL_TASKS = 18;

const pad = (n: number) => String(n).padStart(2, '0');
const isoDate = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const clamp = (n: number) => Math.max(0, Math.min(100, Math.round(n)));

/** Spread an overall % across the five stages, 20% each. */
function derivePct(progress: number): number[] {
  return STAGES.map((_, i) => clamp((progress - i * 20) * 5));
}
function deriveStage(pct: number[]): number {
  const i = pct.findIndex((p) => p < 100);
  return i === -1 ? STAGES.length - 1 : i;
}
function deriveTasks(progress: number): Pick<ProgressJob, 'tasksDone' | 'tasksInProgress' | 'tasksPending'> {
  const done = Math.floor((TOTAL_TASKS * progress) / 100);
  const inProgress = progress > 0 && progress < 100 ? Math.min(TOTAL_TASKS - done, Math.max(1, Math.round(TOTAL_TASKS * 0.2))) : 0;
  return { tasksDone: done, tasksInProgress: inProgress, tasksPending: TOTAL_TASKS - done - inProgress };
}

function job(p: Pick<ProgressJob, 'code' | 'title' | 'process' | 'plannedStart' | 'plannedEnd' | 'progress' | 'status' | 'lastUpdate'> & Partial<ProgressJob>): ProgressJob {
  const stagePct = derivePct(p.progress);
  return {
    asset: '', location: '', owner: '', stage: deriveStage(stagePct), stagePct, ...deriveTasks(p.progress),
    entries: [{ at: p.lastUpdate, stage: STAGES[deriveStage(stagePct)], task: '', progress: p.progress, remarks: 'Progress updated.', by: 'VK' }],
    evidence: [], ...p,
  };
}

/** Demo progress logs, kept in memory until the WIP API is wired up. */
const JOBS: ProgressJob[] = mockOnly(() => [
  job({
    code: 'JO-000784', title: 'Conveyor Changeover', process: 'Production', asset: 'MTR-001 – Conveyor Motor', location: 'Production Line A', owner: 'Vikram Joshi',
    plannedStart: rd('2026-11-10'), plannedEnd: rd('2026-11-18'), progress: 72, status: 'On Track', lastUpdate: rd('2026-11-17T14:25'),
    stage: 2, stagePct: [100, 100, 60, 0, 0], tasksDone: 12, tasksInProgress: 4, tasksPending: 2,
    entries: [
      { at: rd('2026-11-17T14:25'), stage: 'Installation', task: 'Conveyor Fitment', progress: 72, remarks: 'Conveyor aligned, final fixing in progress.', by: 'VK' },
      { at: rd('2026-11-17T11:05'), stage: 'Installation', task: 'Alignment', progress: 60, remarks: 'Alignment completed.', by: 'VK' },
      { at: rd('2026-11-16T16:20'), stage: 'Dismantling', task: '', progress: 100, remarks: 'Old conveyor removed.', by: 'AK' },
      { at: rd('2026-11-16T10:10'), stage: 'Preparation', task: 'Site Setup', progress: 100, remarks: 'Area cleared and tools mobilized.', by: 'AK' },
      { at: rd('2026-11-12T09:00'), stage: 'Preparation', task: 'Site Setup', progress: 25, remarks: 'Materials received.', by: 'AK' },
    ],
    evidence: [{ kind: 'video', label: 'Fitment walkthrough' }, { kind: 'photo', label: 'Line overview' }, { kind: 'photo', label: 'Conveyor belt' }],
  }),
  job({ code: 'JO-000783', title: 'HVAC Filter Replacement', process: 'Maintenance', asset: 'HVAC-00231', location: 'Plant Room', owner: 'Meera Iyer', plannedStart: rd('2026-11-12'), plannedEnd: rd('2026-11-17'), progress: 100, status: 'Completed', lastUpdate: rd('2026-11-17T11:10') }),
  job({ code: 'JO-000782', title: 'QC Inspection – Line A', process: 'Inspection', asset: 'INS-00211', location: 'QC Lab', owner: 'Ravi Menon', plannedStart: rd('2026-11-13'), plannedEnd: rd('2026-11-18'), progress: 58, status: 'In Progress', lastUpdate: rd('2026-11-17T15:40') }),
  job({ code: 'JO-000781', title: 'Tank Cleaning', process: 'Operations', asset: 'TNK-00045', location: 'Tank Farm', owner: 'Vikram Joshi', plannedStart: rd('2026-11-11'), plannedEnd: rd('2026-11-16'), progress: 40, status: 'At Risk', lastUpdate: rd('2026-11-17T10:05') }),
  job({ code: 'JO-000780', title: 'Electrical Isolation (LOTO)', process: 'Safety / Compliance', asset: 'SWG-00012', location: 'Substation 2', owner: 'Maya Das', plannedStart: rd('2026-11-10'), plannedEnd: rd('2026-11-15'), progress: 25, status: 'Delayed', lastUpdate: rd('2026-11-16T17:20') }),
], []);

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

  readonly stages = STAGES;
  readonly statuses: LogStatus[] = ['On Track', 'In Progress', 'At Risk', 'Delayed', 'Completed'];
  readonly processes = ['Production', 'Maintenance', 'Inspection', 'Operations', 'Safety / Compliance'];
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'entries', label: 'Progress Entries' }, { key: 'stages', label: 'Stage & Milestone' },
    { key: 'tasks', label: 'Task Status' }, { key: 'resources', label: 'Resources & Material' }, { key: 'issues', label: 'Issues & Delays' },
    { key: 'attachments', label: 'Attachments' }, { key: 'history', label: 'History' },
  ];

  jobs: ProgressJob[] = JOBS;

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

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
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
    return j.entries.length ? j.entries.some((e) => this.dateScope.matches(e.at)) : this.dateScope.matches(j.lastUpdate);
  }
  /** Close an open job that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { if (this.openCode && !this.siteJobs.some((j) => j.code === this.openCode)) this.closeDetail(); });
  });

  get total(): number { return this.siteJobs.length; }
  countOf(s: LogStatus): number { return this.siteJobs.filter((j) => j.status === s).length; }
  get overall(): number {
    const jobs = this.siteJobs;
    return jobs.length ? Math.round(jobs.reduce((a, j) => a + j.progress, 0) / jobs.length) : 0;
  }

  // ===== Filtering =====
  get filtered(): ProgressJob[] {
    const q = this.search.trim().toLowerCase();
    return this.siteJobs.filter(
      (j) =>
        (!q || [j.code, j.title, j.asset, j.location].some((x) => x.toLowerCase().includes(q))) &&
        (!this.fJob || j.code === this.fJob) &&
        (!this.fProcess || j.process === this.fProcess) &&
        (!this.fStage || STAGES[j.stage] === this.fStage) &&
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
    this.openCode = j.code;
    this.tab = 'overview';
    setTimeout(() => document.getElementById('pl-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; }

  private patch(code: string, p: Partial<ProgressJob>): void {
    this.jobs = this.jobs.map((j) => (j.code === code ? { ...j, ...p } : j));
  }

  setStatus(j: ProgressJob, status: LogStatus): void {
    this.patch(j.code, status === 'Completed' ? this.completedPatch() : { status });
    this.menuFor = '';
    this.showToast(`${j.code} marked ${status}.`);
  }

  private completedPatch(): Partial<ProgressJob> {
    return { status: 'Completed', progress: 100, stagePct: STAGES.map(() => 100), stage: STAGES.length - 1, tasksDone: TOTAL_TASKS, tasksInProgress: 0, tasksPending: 0 };
  }

  markStageComplete(j: ProgressJob): void {
    if (j.status === 'Completed') return;
    const stagePct = j.stagePct.map((p, i) => (i <= j.stage ? 100 : p));
    const next = Math.min(j.stage + 1, STAGES.length - 1);
    const progress = Math.max(j.progress, (stagePct.reduce((a, b) => a + b, 0) / (STAGES.length * 100)) * 100 | 0);
    const entry: ProgressEntry = { at: this.nowLocal(), stage: STAGES[j.stage], task: '', progress, remarks: `${STAGES[j.stage]} stage completed.`, by: 'RK' };
    const done = j.stage === STAGES.length - 1;
    this.patch(j.code, done ? { ...this.completedPatch(), entries: [entry, ...j.entries], lastUpdate: entry.at } : { stagePct, stage: next, progress, ...deriveTasks(progress), entries: [entry, ...j.entries], lastUpdate: entry.at });
    this.showToast(`${STAGES[j.stage]} marked complete.`);
  }

  uploadEvidence(j: ProgressJob): void {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'image/*,video/*';
    input.onchange = () => {
      const f = input.files?.[0];
      if (!f) return;
      const item: Evidence = { kind: f.type.startsWith('video') ? 'video' : 'photo', label: f.name };
      this.patch(j.code, { evidence: [...j.evidence, item] });
      this.showToast(`Evidence "${f.name}" added to ${j.code}.`);
    };
    input.click();
  }

  // ===== Add / update progress =====
  private blankDraft() {
    return { code: '', stage: STAGES[0], task: '', progress: 0, status: 'In Progress' as LogStatus, remarks: '' };
  }

  openDialog(j?: ProgressJob): void {
    this.draft = j
      ? { code: j.code, stage: STAGES[j.stage], task: '', progress: j.progress, status: j.status, remarks: '' }
      : this.blankDraft();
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
    if (j) Object.assign(this.draft, { stage: STAGES[j.stage], progress: j.progress, status: j.status });
  }

  saveProgress(): void {
    this.showErrors = true;
    const j = this.draftJob;
    if (this.draftInvalid || !j) return;
    const d = this.draft;
    const progress = clamp(Number(d.progress));
    const status: LogStatus = progress === 100 ? 'Completed' : d.status === 'Completed' ? 'In Progress' : d.status;
    const entry: ProgressEntry = { at: this.nowLocal(), stage: d.stage, task: d.task.trim(), progress, remarks: d.remarks.trim(), by: 'RK' };
    const stagePct = progress === 100 ? STAGES.map(() => 100) : derivePct(progress);
    this.patch(j.code, { progress, status, stagePct, stage: deriveStage(stagePct), ...deriveTasks(progress), entries: [entry, ...j.entries], lastUpdate: entry.at });
    this.dialogOpen = false;
    this.openCode = j.code;
    this.showToast(`Progress logged for ${j.code} (${progress}%).`);
  }

  // ===== Display helpers =====
  fmtDate(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)}${s.length > 10 ? ' ' + s.slice(11, 16) : ''}` : '–'; }
  statusClass(s: LogStatus): string { return 'ls--' + s.toLowerCase().replace(/\s+/g, '-'); }
  pctClass(p: number): string { return p >= 100 ? 'pc--done' : p >= 60 ? 'pc--mid' : 'pc--low'; }
  stageLabel(j: ProgressJob, i: number): string { return `${STAGES[i]} (${j.stagePct[i]}%)`; }
  stageState(j: ProgressJob, i: number): 'done' | 'now' | 'todo' { return j.stagePct[i] >= 100 ? 'done' : i === j.stage ? 'now' : 'todo'; }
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

  exportCsv(): void {
    const rows = this.selected.size ? this.siteJobs.filter((j) => this.selected.has(j.code)) : this.filtered;
    const head = ['Job Order No.', 'Job Title', 'Process', 'Stage', 'Planned Start', 'Planned End', 'Progress %', 'Status', 'Last Update'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const csv = [head, ...rows.map((j) => [j.code, j.title, j.process, STAGES[j.stage], j.plannedStart, j.plannedEnd, j.progress, j.status, j.lastUpdate])]
      .map((r) => r.map(q).join(',')).join('\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'progress-log.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  toggleMenu(key: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === key ? '' : key; }

  @HostListener('document:click') closeMenus(): void { this.menuFor = ''; }
  @HostListener('document:keydown.escape') onEscape(): void { this.menuFor = ''; this.dialogOpen = false; }

  private nowLocal(): string {
    const d = new Date();
    return `${isoDate(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
