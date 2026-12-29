import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, forkJoin } from 'rxjs';
import { AuthService } from 'shared-ui';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  LucideAngularModule,
  Box,
  Check,
  CircleCheck,
  CircleX,
  ClipboardList,
  Copy,
  Download,
  Factory,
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
  Trash2,
  Users,
  Wrench,
  X,
  Trash,
  Recycle,
  FileText,
  Waypoints,
} from 'lucide-angular';
import { ProcessRecord, ProcessStatus, StageType } from './process.model';
import { APPLICABILITY_KEYS, ProcessMasterApiService, ProcessSummary, RoutingCheck } from './process-master-api.service';

type DetailTab = 'details' | 'stages' | 'tasks' | 'slas' | 'resources' | 'materials' | 'approvals' | 'versions';

const blank = (): ProcessRecord => ({
  code: '', name: '', category: 'Production', operationType: 'Operation', assetType: 'Any Asset', description: '', estHours: 0, slaHours: 0, version: 'v1.0', status: 'Draft', priority: 'Medium',
  recurrence: 'Non-Recurring', stageBased: true, enforceTasks: true, autoCreateJob: false, requireMaterial: false, captureOutput: true, requireQc: false,
  applicability: { Manufacturing: true, Assembly: false, Testing: false, Packaging: false, Other: false }, tags: [], totalTasks: 0, approvalLevels: 1,
});

@Component({
  selector: 'app-process-master',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './process-master.html',
  styleUrls: ['../job-templates/job-master.css', './process-master.css', '../shared/wip-purple-theme.css'],
})
export class ProcessMaster implements OnDestroy {
  readonly icons = { Box, Check, CircleCheck, CircleX, ClipboardList, Copy, Download, Factory, Flag, Info, LayoutGrid, List, Pencil, Play, Plus, Power, RotateCcw, Search, Settings, ShieldCheck, Trash2, Users, Wrench, X, Trash, Recycle, FileText, Waypoints };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Process Details' }, { key: 'stages', label: 'Stages & Routing' }, { key: 'tasks', label: 'Tasks & Checklists' }, { key: 'slas', label: 'SLAs & Rules' },
    { key: 'resources', label: 'Resources' }, { key: 'materials', label: 'Materials' }, { key: 'approvals', label: 'Approvals' }, { key: 'versions', label: 'Versions & History' },
  ];
  // Dropdown lists: these defaults, merged with GET /api/process-masters/filter-options
  categories = ['Infrastructure', 'Maintenance', 'Production', 'Quality', 'Lifecycle'];
  operationTypes = ['Setup', 'Maintenance', 'Operation', 'Inspection', 'Disposal'];
  assetTypes = ['Any Asset', 'Equipment', 'System', 'Device', 'Line'];
  priorities = ['Low', 'Medium', 'High', 'Critical'];
  recurrences = ['Non-Recurring', 'Daily', 'Weekly', 'Monthly', 'Yearly'];
  readonly applicabilityKeys = APPLICABILITY_KEYS;
  readonly versions = ['v1.0'];

  private readonly api = inject(ProcessMasterApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  /** Processes from GET /api/process-masters */
  processes: ProcessRecord[] = [];
  /** KPI counts from GET /api/process-masters/summary */
  private summary: ProcessSummary | null = null;
  loading = true;
  loadError = '';
  busy = false;

  search = '';
  fCategory = '';
  fOp = '';
  fAsset = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortAsc = true;
  selected = new Set<string>();

  openCode: string | null = null;
  tab: DetailTab = 'details';
  draft: ProcessRecord | null = null;
  readOnly = false;
  tagText = '';

  createOpen = false;
  showErrors = false;
  addDraft = blank();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor(private router: Router) {
    this.api.filterOptions().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        const merge = (base: string[], extra?: string[]) => [...new Set([...base, ...(extra ?? [])])];
        this.categories = merge(this.categories, o.categories);
        this.operationTypes = merge(this.operationTypes, o.operationTypes);
        this.assetTypes = merge(this.assetTypes, o.linkedAssetTypes);
        this.priorities = merge(this.priorities, o.priorities);
        this.recurrences = merge(this.recurrences, o.recurrences);
      },
      error: () => undefined,
    });
    this.reload();
  }

  /** Loads the processes and the KPI counts. */
  reload(): void {
    this.loading = true;
    this.loadError = '';
    forkJoin({ list: this.api.list(), summary: this.api.summary() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ list, summary }) => {
          this.processes = list;
          this.summary = summary;
          this.loading = false;
        },
        error: (err) => {
          this.processes = [];
          this.summary = null;
          this.loadError = this.auth.errorMessage(err, 'Could not load processes. Check that the WIP service is running.');
          this.loading = false;
        },
      });
  }

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  // ===== Lookups & counts =====
  get total(): number { return this.summary?.total ?? this.processes.length; }
  countStatus(s: ProcessStatus): number {
    const sum = this.summary;
    if (sum) return s === 'Active' ? sum.active : s === 'Draft' ? sum.draft : sum.inactive;
    return this.processes.filter((p) => p.status === s).length;
  }
  get open(): ProcessRecord | undefined { return this.processes.find((p) => p.code === this.openCode); }
  /** Active stages of the open process in run order, from GET /api/process-masters/{id}/routing-check */
  stagesOf(code: string): RoutingCheck['stages'] { return this.routing?.processCode === code ? this.routing.stages : []; }
  stageCount(code: string): number { return this.processes.find((p) => p.code === code)?.stageCount ?? this.stagesOf(code).length; }
  stageLabel(no: number | null): string {
    if (no === null || no === undefined) return '–';
    const s = this.routing?.stages.find((x) => x.stageNo === no);
    return s ? `${no} – ${s.stageName}` : String(no);
  }
  get routingErrors(): string[] { return Object.values(this.routing?.errors ?? {}).flat(); }
  statusClass(s: ProcessStatus): string { return 'st--' + s.toLowerCase(); }
  hrs(n: number): string { return `${n} h`; }
  hhmm(n: number): string { const h = Math.floor(n); return `${String(h).padStart(2, '0')}:${String(Math.round((n - h) * 60)).padStart(2, '0')}`; }
  categoryIcon(c: string) { return ({ Infrastructure: this.icons.Settings, Maintenance: this.icons.Wrench, Production: this.icons.Box, Quality: this.icons.ShieldCheck, Lifecycle: this.icons.Recycle } as Record<string, typeof Box>)[c] ?? this.icons.Box; }
  opIcon(o: string) { return ({ Setup: this.icons.Play, Maintenance: this.icons.ClipboardList, Operation: this.icons.Factory, Inspection: this.icons.Search, Disposal: this.icons.Trash } as Record<string, typeof Box>)[o] ?? this.icons.Box; }
  stageIcon(t: StageType | string) { return ({ Activity: this.icons.Settings, Operation: this.icons.Play, Inspection: this.icons.Search, Recording: this.icons.Box, Closure: this.icons.CircleCheck } as Record<string, typeof Box>)[t] ?? this.icons.Settings; }

  // ===== Filtering =====
  get filtered(): ProcessRecord[] {
    const q = this.search.trim().toLowerCase();
    const rows = this.processes.filter((p) =>
      (!q || `${p.code} ${p.name} ${p.category}`.toLowerCase().includes(q)) && (!this.fCategory || p.category === this.fCategory) && (!this.fOp || p.operationType === this.fOp) &&
      (!this.fAsset || p.assetType === this.fAsset) && (!this.fStatus || p.status === this.fStatus));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.code.localeCompare(b.code));
  }

  resetFilters(): void { this.search = this.fCategory = this.fOp = this.fAsset = this.fStatus = ''; }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((p) => this.selected.has(p.code)); }
  toggleAll(on: boolean): void { this.filtered.forEach((p) => (on ? this.selected.add(p.code) : this.selected.delete(p.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  view_(p: ProcessRecord, readOnly = false): void {
    this.readOnly = readOnly;
    this.openCode = p.code;
    this.tab = 'details';
    this.draft = { ...p, applicability: { ...p.applicability }, tags: [...p.tags] };
    setTimeout(() => document.getElementById('pm-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
    // Total Tasks and Approval Levels come only with the single-record call.
    if (p.id) {
      this.api.get(p.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (full) => this.replace(full),
        error: () => undefined,
      });
    }
    this.checkRouting(p);
  }

  closeDetail(): void { this.openCode = null; this.draft = null; this.routing = null; this.routingError = ''; }

  // ===== Routing check (GET /api/process-masters/{id}/routing-check) =====
  routing: RoutingCheck | null = null;
  routingError = '';
  routingLoading = false;

  checkRouting(p: ProcessRecord): void {
    this.routing = null;
    this.routingError = '';
    if (!p.id) return;
    this.routingLoading = true;
    this.api.routingCheck(p.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.routingLoading = false;
        if (this.openCode === p.code) this.routing = r;
      },
      error: (err) => {
        this.routingLoading = false;
        this.routingError = this.auth.errorMessage(err, `Could not check the routing of ${p.code}.`);
      },
    });
  }

  get descLength(): number { return this.draft?.description.length ?? 0; }

  addTag(): void {
    const t = this.tagText.trim();
    if (t && this.draft && !this.draft.tags.includes(t)) this.draft.tags = [...this.draft.tags, t];
    this.tagText = '';
  }
  removeTag(t: string): void { if (this.draft && !this.readOnly) this.draft.tags = this.draft.tags.filter((x) => x !== t); }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o?.id || !d || this.busy) return;
    if (!d.name.trim()) return this.showToast('Enter a process name.', true);
    this.run(this.api.update(o.id, d), (saved) => {
      this.replace(saved);
      this.readOnly = true;
      this.showToast(`${saved.name} saved.`);
    }, `Could not save ${o.name}.`);
  }

  toggleActive(): void {
    const o = this.open;
    if (!o?.id || this.busy) return;
    const next: ProcessStatus = o.status === 'Active' ? 'Inactive' : 'Active';
    this.run(this.api.setStatus(o.id, next), (saved) => {
      this.replace(saved);
      if (this.draft) this.draft.status = saved.status;
      this.refreshSummary();
      this.showToast(`${saved.name} is now ${saved.status}.`);
    }, `Could not change the status of ${o.name}.`);
  }

  clone(p: ProcessRecord): void {
    if (!p.id || this.busy) return;
    this.run(this.api.duplicate(p.id), (copy) => {
      this.processes = [...this.processes, copy];
      this.refreshSummary();
      this.view_(copy);
      this.showToast(`Cloned as ${copy.code}.`);
    }, `Could not clone ${p.name}.`);
  }

  remove(p: ProcessRecord): void {
    if (!p.id || this.busy) return;
    if (!confirm(`Delete ${p.code} – ${p.name}?`)) return;
    this.run(this.api.delete(p.id), () => {
      this.processes = this.processes.filter((x) => x.code !== p.code);
      this.selected.delete(p.code);
      if (this.openCode === p.code) this.closeDetail();
      this.refreshSummary();
      this.showToast(`${p.name} deleted.`);
    }, `Could not delete ${p.name}.`);
  }

  /** Puts a saved record in place of the one with the same id. */
  private replace(saved: ProcessRecord): void {
    this.processes = this.processes.map((x) => (x.id === saved.id ? saved : x));
    if (this.openCode === saved.code && this.draft && this.readOnly) this.draft = { ...saved, applicability: { ...saved.applicability }, tags: [...saved.tags] };
  }

  private refreshSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (s) => (this.summary = s), error: () => undefined });
  }

  /** Runs one API call with the busy flag and an error toast. */
  private run<T>(call: Observable<T>, done: (value: T) => void, failure: string): void {
    this.busy = true;
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (value) => {
        this.busy = false;
        done(value);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, failure), true);
      },
    });
  }

  openRouting(code: string): void { this.router.navigate(['/wip-operations/process-master/routing'], { queryParams: { process: code } }); }

  // ===== New process =====
  openAdd(): void { this.addDraft = blank(); this.showErrors = false; this.createOpen = true; }

  createProcess(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || this.busy) return;
    this.run(this.api.create(d), (created) => {
      this.processes = [...this.processes, created];
      this.createOpen = false;
      this.refreshSummary();
      this.view_(created);
      this.showToast(`${created.name} added as ${created.code}.`);
    }, 'Could not add the process.');
  }

  // ===== Export =====
  /** Server CSV (GET /api/process-masters/export) with the search, category, operation type, asset type and status filters. */
  exportCsv(): void {
    if (this.busy) return;
    const filter = { search: this.search.trim(), category: this.fCategory, operationType: this.fOp, assetType: this.fAsset, status: this.fStatus };
    this.run(this.api.exportCsv(filter), (blob) => {
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      const d = new Date();
      a.href = url;
      a.download = `processes-${d.getFullYear()}${String(d.getMonth() + 1).padStart(2, '0')}${String(d.getDate()).padStart(2, '0')}.csv`;
      a.click();
      URL.revokeObjectURL(url);
    }, 'Could not export the processes.');
  }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
