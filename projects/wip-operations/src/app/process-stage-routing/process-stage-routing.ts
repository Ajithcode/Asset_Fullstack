import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  LucideAngularModule,
  ArrowLeft,
  Box,
  Check,
  CircleCheck,
  CircleX,
  ClipboardList,
  Copy,
  Database,
  Download,
  Flag,
  Info,
  LayoutGrid,
  List,
  Pencil,
  Play,
  Plus,
  Power,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Timer,
  Trash2,
  Users,
  Waypoints,
  X,
  Route,
} from 'lucide-angular';
import { AuthService } from 'shared-ui';
import { RoutingMode, StageRecord, StageType } from '../process-master/process.model';
import { ProcessStageRoutingApiService, StageProcess, StageRow, StageSummary } from './process-stage-routing-api.service';

type DetailTab = 'details' | 'routing' | 'approvals' | 'tasks' | 'criteria' | 'notifications' | 'sla' | 'history';

@Component({
  selector: 'app-process-stage-routing',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './process-stage-routing.html',
  styleUrls: ['../job-templates/job-master.css', './process-stage-routing.css', '../shared/wip-purple-theme.css'],
})
export class ProcessStageRouting implements OnDestroy {
  readonly icons = { ArrowLeft, Box, Check, CircleCheck, CircleX, ClipboardList, Copy, Database, Download, Flag, Info, LayoutGrid, List, Pencil, Play, Plus, Power, RotateCcw, Search, Settings, ShieldCheck, Timer, Trash2, Users, Waypoints, X, Route };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Stage Details' }, { key: 'routing', label: 'Routing Rules' }, { key: 'approvals', label: 'Approvals' }, { key: 'tasks', label: 'Tasks & Checklist' },
    { key: 'criteria', label: 'Entry / Exit Criteria' }, { key: 'notifications', label: 'Notifications' }, { key: 'sla', label: 'SLA & Escalation' }, { key: 'history', label: 'History' },
  ];
  /** Stage types and owner roles; replaced by GET /api/process-stages/filter-options when it loads. */
  stageTypes: StageType[] = ['Activity', 'Operation', 'Inspection', 'Recording', 'Closure'];
  roles = ['Planner', 'Production Team', 'QC Team', 'Supervisor', 'Operations Team'];
  /** Processes for the picker (from the stage filter-options) */
  processes: StageProcess[] = [];

  /** Stages of the selected process (GET /api/process-stages?processId=…) */
  stages: StageRow[] = [];
  private summary: StageSummary | null = null;
  loading = true;
  error = '';
  busy = false;

  processCode = '';
  fType = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortAsc = true;
  selected = new Set<string>();

  openNo: string | null = null;
  tab: DetailTab = 'details';
  draft: StageRecord | null = null;
  tagText = '';

  createOpen = false;
  showErrors = false;
  addDraft = this.blank();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private readonly api = inject(ProcessStageRoutingApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  constructor(route: ActivatedRoute, private router: Router) {
    const wanted = route.snapshot.queryParamMap.get('process');
    this.api.filterOptions().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.processes = o.processes;
        if (o.stageTypes.length) this.stageTypes = o.stageTypes as StageType[];
        if (o.ownerRoles.length) this.roles = o.ownerRoles;
        this.processCode = (wanted && o.processes.some((p) => p.code === wanted) ? wanted : o.processes[0]?.code) ?? '';
        this.loadStages();
      },
      error: (err) => {
        this.loading = false;
        this.error = this.auth.errorMessage(err, 'Could not load processes. Check that the WIP service is running.');
      },
    });
    this.loadSummary();
  }

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  private blank(): StageRecord {
    return {
      processCode: this.processCode, no: '', name: '', type: 'Activity', sequence: 1, duration: '01:00', entry: '', exit: '', nextStage: '', routingMode: 'Automatic', routingNote: '', status: 'Active',
      ownerRole: 'Operations Team', description: '', tags: [], entryCriteria: [], exitCriteria: [], slaTarget: '01:00', escalation1: '', escalation2: '',
    };
  }

  private get processId(): string { return this.processes.find((p) => p.code === this.processCode)?.id ?? ''; }

  /** Loads the selected process's stages; keeps the open stage open when it still exists. */
  private loadStages(keepOpen?: string): void {
    const id = this.processId;
    if (!id) {
      this.stages = [];
      this.loading = false;
      this.closeDetail();
      return;
    }
    this.loading = true;
    this.error = '';
    this.api.stages(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (rows) => {
        this.stages = rows;
        this.loading = false;
        const again = keepOpen ? rows.find((s) => s.no === keepOpen) : undefined;
        if (again) this.view_(again, false); else this.openFirst();
      },
      error: (err) => {
        this.stages = [];
        this.loading = false;
        this.error = this.auth.errorMessage(err, 'Could not load the stages.');
        this.closeDetail();
      },
    });
  }

  private loadSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (s) => (this.summary = s), error: () => (this.summary = null) });
  }

  /** Reload after a change: the stages (routing labels can change on siblings) and the KPI cards. */
  private reload(keepOpen?: string): void {
    this.loadStages(keepOpen);
    this.loadSummary();
  }

  private openFirst(): void {
    const s = this.processStages[0];
    if (s) this.view_(s, false, false); else this.closeDetail();
  }

  // ===== Counts & lookups =====
  get processStages(): StageRow[] { return this.stages.filter((s) => s.processCode === this.processCode).sort((a, b) => a.sequence - b.sequence); }
  get processCount(): number { return this.summary?.processes ?? this.processes.length; }
  get totalStages(): number { return this.summary?.stages ?? this.stages.length; }
  get routingRules(): number { return this.summary?.routingRules ?? this.stages.filter((s) => s.nextStage).length; }
  get activeCount(): number { return this.summary?.active ?? this.stages.filter((s) => s.status === 'Active').length; }
  get inactiveCount(): number { return this.summary?.inactive ?? this.stages.filter((s) => s.status === 'Inactive').length; }
  get open(): StageRow | undefined { return this.processStages.find((s) => s.no === this.openNo); }
  get nextOptions(): StageRow[] { return this.processStages.filter((s) => s.no !== this.openNo); }
  statusClass(s: string): string { return s === 'Active' ? 'st--active' : 'st--inactive'; }
  stageIcon(t: StageType) { return ({ Activity: this.icons.Settings, Operation: this.icons.Play, Inspection: this.icons.Search, Recording: this.icons.Box, Closure: this.icons.CircleCheck } as Record<string, typeof Box>)[t] ?? this.icons.Settings; }
  processName(code: string): string { return this.processes.find((p) => p.code === code)?.name ?? code; }
  nextLabel(s: StageRecord): string {
    if (!s.nextStage) return '–';
    const note = s.routingMode === 'Automatic' ? 'Auto' : s.routingMode === 'Conditional' ? (s.routingNote || 'Conditional') : 'Approval';
    return `${s.nextStage} (${note})`;
  }
  stageNameOf(no: string): string { return this.stages.find((s) => s.processCode === this.processCode && s.no === no)?.name ?? no; }

  // ===== Filtering =====
  get filtered(): StageRow[] {
    const rows = this.processStages.filter((s) => (!this.fType || s.type === this.fType) && (!this.fStatus || s.status === this.fStatus));
    return this.sortAsc ? rows : [...rows].reverse();
  }

  resetFilters(): void { this.fType = this.fStatus = ''; }

  onProcessChange(): void { this.selected.clear(); this.closeDetail(); this.loadStages(); }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((s) => this.selected.has(s.no)); }
  toggleAll(on: boolean): void { this.filtered.forEach((s) => (on ? this.selected.add(s.no) : this.selected.delete(s.no))); }
  toggleRow(no: string, on: boolean): void { if (on) this.selected.add(no); else this.selected.delete(no); }

  // ===== Detail =====
  view_(s: StageRecord, scroll = true, _unused = true): void {
    this.openNo = s.no;
    this.tab = 'details';
    this.draft = { ...s, tags: [...s.tags], entryCriteria: [...s.entryCriteria], exitCriteria: [...s.exitCriteria] };
    if (scroll) setTimeout(() => document.getElementById('sr-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openNo = null; this.draft = null; }
  backToProcess(): void { this.router.navigate(['/wip-operations/process-master/details']); }
  get descLength(): number { return this.draft?.description.length ?? 0; }

  addTag(): void {
    const t = this.tagText.trim();
    if (t && this.draft && !this.draft.tags.includes(t)) this.draft.tags = [...this.draft.tags, t];
    this.tagText = '';
  }
  removeTag(t: string): void { if (this.draft) this.draft.tags = this.draft.tags.filter((x) => x !== t); }

  setMode(m: RoutingMode): void { if (this.draft) this.draft.routingMode = m; }

  /** PUT /api/process-stages/{id} */
  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d || this.busy) return;
    if (!d.name.trim()) return this.showToast('Enter a stage name.', true);
    this.busy = true;
    this.api.update(o, d, this.processStages).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.showToast(`${saved.no} saved.`);
        this.reload(saved.no);
      },
      error: (err) => this.fail(err, `Could not save ${o.no}.`),
    });
  }

  /** PATCH /api/process-stages/{id}/status */
  toggleActive(): void {
    const o = this.open;
    if (!o || this.busy) return;
    const status = o.status === 'Active' ? 'Inactive' : 'Active';
    this.busy = true;
    this.api.setStatus(o.id, status).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.showToast(`${saved.no} is now ${saved.status}.`);
        this.reload(saved.no);
      },
      error: (err) => this.fail(err, `Could not change the status of ${o.no}.`),
    });
  }

  /** POST /api/process-stages/{id}/duplicate */
  clone(s: StageRow): void {
    if (this.busy) return;
    this.busy = true;
    this.api.duplicate(s.id, `${s.name} (Copy)`).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (copy) => {
        this.busy = false;
        this.showToast(`Cloned as ${copy.no}.`);
        this.reload(copy.no);
      },
      error: (err) => this.fail(err, `Could not clone ${s.no}.`),
    });
  }

  /** DELETE /api/process-stages/{id} (refused while other stages route to it) */
  remove(s: StageRow): void {
    if (this.busy) return;
    this.busy = true;
    this.api.remove(s.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.selected.delete(s.no);
        if (this.openNo === s.no) this.closeDetail();
        this.showToast(`${s.no} deleted.`);
        this.reload(this.openNo ?? undefined);
      },
      error: (err) => this.fail(err, `Could not delete ${s.no}.`),
    });
  }

  // ===== Add stage =====
  openAdd(): void {
    if (!this.processId) return this.showToast('Create a process in Process Master first.', true);
    this.addDraft = { ...this.blank(), sequence: this.processStages.length + 1 };
    this.showErrors = false;
    this.createOpen = true;
  }

  /** POST /api/process-stages (the API assigns the Stage No.) */
  createStage(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || this.busy) return;
    this.busy = true;
    this.api.create(this.processId, d).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        this.busy = false;
        this.createOpen = false;
        this.showToast(`${created.name} added as ${created.no}.`);
        this.reload(created.no);
      },
      error: (err) => this.fail(err, 'Could not add the stage.'),
    });
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Stage No.', 'Stage Name', 'Stage Type', 'Sequence', 'Planned Duration', 'Entry Criteria', 'Exit Criteria', 'Next Stage', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((s) => [s.no, s.name, s.type, s.sequence, s.duration, s.entry, s.exit, this.nextLabel(s), s.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `${this.processCode || 'process'}-stages.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; }

  private fail(err: unknown, fallback: string): void {
    this.busy = false;
    this.showToast(this.auth.errorMessage(err, fallback), true);
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
