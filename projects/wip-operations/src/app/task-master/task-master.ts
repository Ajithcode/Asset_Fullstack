import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, forkJoin } from 'rxjs';
import { AuthService } from 'shared-ui';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowUp,
  Check,
  CircleAlert,
  CircleCheck,
  CircleX,
  ClipboardList,
  Copy,
  Download,
  Factory,
  FileText,
  Info,
  LayoutGrid,
  List,
  Pencil,
  Plus,
  Power,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Trash2,
  Wrench,
  X,
} from 'lucide-angular';
import { TaskRecord, TaskStatus } from './task.model';
import { AssetChecklistItem, ChecklistChoice, TaskMasterApiService, TaskSummary } from './task-master-api.service';

type DetailTab = 'general' | 'execution' | 'resources' | 'safety' | 'sla' | 'dependencies' | 'audit';

const blank = (): TaskRecord => ({
  code: '', name: '', category: 'Maintenance', taskType: 'Regular', assetType: 'Any Asset', criticality: 'Medium', status: 'Draft', description: '', tags: [],
  estHours: 0, frequency: 'As per Schedule', skill: 'Technician', teamSize: 1, requiresDowntime: false, captureOutput: false, requirePhoto: false, requireApproval: false,
  checklistTemplate: '', referenceDoc: '', workAid: '', slaHours: 0, escalation1: '+15 mins to Team Lead', escalation2: '+30 mins to Operations Manager',
  instructions: [], ppe: [], permitRequired: false, updatedOn: '', updatedBy: '',
});

/** Configured list plus any extra values the API returns (filter-options), without duplicates. */
const merge = (base: string[], extra: string[] | null | undefined): string[] => [...new Set([...base, ...(extra ?? [])])];

@Component({
  selector: 'app-task-master',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './task-master.html',
  styleUrls: ['../job-templates/job-master.css', './task-master.css', '../shared/wip-purple-theme.css'],
})
export class TaskMaster implements OnDestroy {
  readonly icons = { ArrowDown, ArrowUp, Check, CircleAlert, CircleCheck, CircleX, ClipboardList, Copy, Download, Factory, FileText, Info, LayoutGrid, List, Pencil, Plus, Power, RotateCcw, Search, Settings, ShieldCheck, Trash2, Wrench, X };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'general', label: 'General' }, { key: 'execution', label: 'Execution & Instructions' }, { key: 'resources', label: 'Resources' },
    { key: 'safety', label: 'Safety & Compliance' }, { key: 'sla', label: 'SLA & Performance' }, { key: 'dependencies', label: 'Dependencies' }, { key: 'audit', label: 'Audit & History' },
  ];
  categories = ['Maintenance', 'Inspection', 'Repair', 'QA / QC', 'Production'];
  taskTypes = ['Regular', 'Preventive', 'Compliance', 'Breakdown', 'Verification'];
  assetTypes = ['Any Asset', 'Production Machine', 'Conveyor / Motor', 'Measuring Equipment', 'Packaging Machine'];
  readonly criticalities = ['Low', 'Medium', 'High'];
  frequencies = ['As per Schedule', 'Daily', 'Weekly', 'Monthly', 'Yearly', 'On Demand'];
  skills = ['Technician', 'Instrument Technician', 'Maintenance Tech', 'QC Inspector', 'Operator'];
  /** Checklist Template choices from GET /api/checklist-masters ('' = none) */
  checklists: ChecklistChoice[] = [];
  /** Checklist templates / items of one asset (GET /api/checklist-masters/asset/{id}, /api/checklist-items/asset/{id}); null = all templates */
  chkAsset = '';
  assetChecklists: ChecklistChoice[] | null = null;
  assetItems: AssetChecklistItem[] = [];
  ppeOptions = ['Gloves', 'Safety glasses', 'Safety shoes', 'Helmet', 'Ear protection'];

  private readonly api = inject(TaskMasterApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  /** Task library from GET /api/task-masters */
  tasks: TaskRecord[] = [];
  /** Counts from GET /api/task-masters/summary (null until loaded) */
  private summary: TaskSummary | null = null;
  loading = true;
  error = '';
  busy = false;

  search = '';
  fCategory = '';
  fType = '';
  fAsset = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortAsc = true;
  selected = new Set<string>();

  openCode: string | null = null;
  tab: DetailTab = 'general';
  draft: TaskRecord | null = null;
  tagText = '';
  newStep = '';

  createOpen = false;
  showErrors = false;
  addDraft = blank();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.categories = merge(this.categories, o.categories);
        this.taskTypes = merge(this.taskTypes, o.taskTypes);
        this.assetTypes = merge(this.assetTypes, o.linkedAssetTypes);
        this.skills = merge(this.skills, o.skillRoles);
        this.frequencies = merge(this.frequencies, o.frequencies);
        this.ppeOptions = merge(this.ppeOptions, o.ppeOptions);
      },
      error: () => undefined,
    });
    this.api.checklists().pipe(takeUntilDestroyed()).subscribe({ next: (c) => (this.checklists = c), error: () => undefined });
    this.load();
  }

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  /** Loads the task library and its status counts. */
  load(): void {
    this.loading = true;
    this.error = '';
    forkJoin({ tasks: this.api.list(), summary: this.api.summary() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ tasks, summary }) => {
          this.tasks = tasks;
          this.summary = summary;
          this.loading = false;
        },
        error: (err) => {
          this.tasks = [];
          this.summary = null;
          this.error = this.auth.errorMessage(err, 'Could not load tasks. Check that the WIP service is running.');
          this.loading = false;
        },
      });
  }

  /** Reloads only the counts after a change. */
  private reloadSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (s) => (this.summary = s), error: () => (this.summary = null) });
  }

  /** Checklist Template choices: the asset's templates when an asset is chosen (keeping the current choice), otherwise all. */
  checklistChoices(current: string): ChecklistChoice[] {
    if (!this.assetChecklists) return this.checklists;
    const keep = current && !this.assetChecklists.some((c) => c.id === current) ? this.checklists.filter((c) => c.id === current) : [];
    return [...keep, ...this.assetChecklists];
  }

  /** Loads the checklist templates and items of the asset typed in the Checklist panel. */
  findAssetChecklists(): void {
    const asset = this.chkAsset.trim();
    if (!asset) return this.clearAssetChecklists();
    forkJoin({ lists: this.api.checklistsOfAsset(asset), items: this.api.checklistItemsOfAsset(asset) })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ lists, items }) => {
          this.assetChecklists = lists;
          this.assetItems = items;
          if (!lists.length && !items.length) this.showToast(`No checklists are set up for ${asset}.`);
        },
        error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the checklists of ${asset}.`), true),
      });
  }

  clearAssetChecklists(): void {
    this.chkAsset = '';
    this.assetChecklists = null;
    this.assetItems = [];
  }

  checklistLabel(id: string): string {
    return this.checklists.find((c) => c.id === id)?.label ?? id;
  }

  // ===== Lookups & counts =====
  get total(): number { return this.summary?.total ?? this.tasks.length; }
  countStatus(s: TaskStatus): number {
    const sum = this.summary;
    if (sum) return s === 'Active' ? sum.active : s === 'Draft' ? sum.draft : sum.inactive;
    return this.tasks.filter((t) => t.status === s).length;
  }
  get open(): TaskRecord | undefined { return this.tasks.find((t) => t.code === this.openCode); }
  statusClass(s: TaskStatus): string { return 'st--' + s.toLowerCase(); }
  critClass(c: string): string { return 'crit--' + c.toLowerCase(); }
  hhmm(n: number): string { const h = Math.floor(n); return `${String(h).padStart(2, '0')}:${String(Math.round((n - h) * 60)).padStart(2, '0')}`; }
  categoryIcon(c: string) { return ({ Maintenance: this.icons.Wrench, Inspection: this.icons.ShieldCheck, Repair: this.icons.Settings, 'QA / QC': this.icons.ClipboardList, Production: this.icons.Factory } as Record<string, typeof Wrench>)[c] ?? this.icons.Settings; }
  typeIcon(t: string) { return ({ Regular: this.icons.ClipboardList, Preventive: this.icons.RotateCcw, Compliance: this.icons.CircleAlert, Breakdown: this.icons.Wrench, Verification: this.icons.CircleCheck } as Record<string, typeof Wrench>)[t] ?? this.icons.ClipboardList; }

  // ===== Filtering =====
  get filtered(): TaskRecord[] {
    const q = this.search.trim().toLowerCase();
    const rows = this.tasks.filter((t) =>
      (!q || `${t.code} ${t.name} ${t.category}`.toLowerCase().includes(q)) && (!this.fCategory || t.category === this.fCategory) && (!this.fType || t.taskType === this.fType) &&
      (!this.fAsset || t.assetType === this.fAsset) && (!this.fStatus || t.status === this.fStatus));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.code.localeCompare(b.code));
  }

  resetFilters(): void { this.search = this.fCategory = this.fType = this.fAsset = this.fStatus = ''; }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((t) => this.selected.has(t.code)); }
  toggleAll(on: boolean): void { this.filtered.forEach((t) => (on ? this.selected.add(t.code) : this.selected.delete(t.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  openTask(t: TaskRecord, resetTab = true): void {
    this.openCode = t.code;
    if (resetTab) this.tab = 'general';
    this.draft = { ...t, tags: [...t.tags], instructions: [...t.instructions], ppe: [...t.ppe] };
    setTimeout(() => document.getElementById('tm-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }

  get descLength(): number { return this.draft?.description.length ?? 0; }

  addTag(): void {
    const t = this.tagText.trim();
    if (t && this.draft && !this.draft.tags.includes(t)) this.draft.tags = [...this.draft.tags, t];
    this.tagText = '';
  }
  removeTag(t: string): void { if (this.draft) this.draft.tags = this.draft.tags.filter((x) => x !== t); }

  addStep(): void {
    const s = this.newStep.trim();
    if (s && this.draft) this.draft.instructions = [...this.draft.instructions, s];
    this.newStep = '';
  }
  removeStep(i: number): void { if (this.draft) this.draft.instructions = this.draft.instructions.filter((_, n) => n !== i); }
  moveStep(i: number, delta: number): void {
    const d = this.draft;
    const to = i + delta;
    if (!d || to < 0 || to >= d.instructions.length) return;
    const list = [...d.instructions];
    [list[i], list[to]] = [list[to], list[i]];
    d.instructions = list;
  }
  trackIndex(i: number): number { return i; }

  togglePpe(p: string, on: boolean): void {
    if (!this.draft) return;
    this.draft.ppe = on ? [...this.draft.ppe, p] : this.draft.ppe.filter((x) => x !== p);
  }

  /** PUT /api/task-masters/{id} */
  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d || this.busy) return;
    if (!d.name.trim()) return this.showToast('Enter a task name.', true);
    this.run(this.api.update({ ...d, id: o.id, name: d.name.trim() }), (saved) => {
      this.replace(o.code, saved);
      this.openTask(saved, false);
      this.showToast(`${saved.name} saved.`);
    }, `Could not save ${o.name}.`);
  }

  /** PATCH /api/task-masters/{id}/status */
  toggleActive(): void {
    const o = this.open;
    if (!o || this.busy) return;
    const next: TaskStatus = o.status === 'Active' ? 'Inactive' : 'Active';
    this.run(this.api.setStatus(o, next), (saved) => {
      this.replace(o.code, saved);
      if (this.draft) this.draft.status = saved.status;
      this.reloadSummary();
      this.showToast(`${saved.name} is now ${saved.status}.`);
    }, `Could not change the status of ${o.name}.`);
  }

  /** POST /api/task-masters/{id}/duplicate: a Draft copy with the next TSK code */
  clone(t: TaskRecord): void {
    if (this.busy) return;
    this.run(this.api.duplicate(t), (copy) => {
      this.tasks = [...this.tasks, copy];
      this.reloadSummary();
      this.openTask(copy);
      this.showToast(`Cloned as ${copy.code}.`);
    }, `Could not clone ${t.name}.`);
  }

  /** DELETE /api/task-masters/{id} */
  remove(t: TaskRecord): void {
    if (this.busy) return;
    this.run(this.api.remove(t), () => {
      this.tasks = this.tasks.filter((x) => x.code !== t.code);
      this.selected.delete(t.code);
      if (this.openCode === t.code) this.closeDetail();
      this.reloadSummary();
      this.showToast(`${t.name} deleted.`);
    }, `Could not delete ${t.name}.`);
  }

  private replace(code: string, saved: TaskRecord): void {
    this.tasks = this.tasks.map((x) => (x.code === code ? saved : x));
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

  // ===== New task =====
  openAdd(): void { this.addDraft = blank(); this.showErrors = false; this.createOpen = true; }

  /** POST /api/task-masters (the API assigns the next TSK code) */
  createTask(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || this.busy) return;
    this.run(this.api.create({ ...d, name: d.name.trim() }), (created) => {
      this.tasks = [...this.tasks, created];
      this.createOpen = false;
      this.reloadSummary();
      this.openTask(created);
      this.showToast(`${created.name} added as ${created.code}.`);
    }, 'Could not add the task.');
  }

  // ===== Export =====
  /** GET /api/task-masters/export with the current filters. */
  exportCsv(): void {
    this.api.exportCsv({ search: this.search.trim(), category: this.fCategory, taskType: this.fType, assetType: this.fAsset, status: this.fStatus })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = 'tasks.csv';
          a.click();
          URL.revokeObjectURL(url);
        },
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not export the tasks.'), true),
      });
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
