import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from 'shared-ui';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  BadgeCheck,
  Briefcase,
  CircleCheck,
  CircleX,
  Copy,
  Download,
  FilePen,
  FileText,
  Flag,
  FolderOpen,
  LayoutGrid,
  List,
  ListChecks,
  Pause,
  Pencil,
  Plus,
  RotateCcw,
  Search,
  Trash2,
  X,
} from 'lucide-angular';
import { JobTemplate, JobType, Priority, Recurrence, TemplateStatus } from './job-template.model';
import { ApiJobTemplate, JobMasterExecutionSetup, JobMasterSummary, JobTemplatesApiService } from './job-templates-api.service';
import { JobOrdersApiService } from '../job-orders/job-orders-api.service';
import { ProcessMasterApiService } from '../process-master/process-master-api.service';

/** Creation triggers PATCH /execution-setup accepts (WIP JobCreationTriggers). */
const CREATION_TRIGGERS = ['Manual', 'Scheduled', 'ERP/MES', 'DeviceEvent'];

type FormTab = 'general' | 'tasks' | 'resources' | 'materials' | 'sla' | 'permits' | 'instructions' | 'approvals';

function toIsoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

@Component({
  selector: 'app-job-templates',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './job-templates.html',
  styleUrls: ['./job-master.css', '../shared/wip-purple-theme.css'],
  // Execution Setup dialog (same overlay / dialog look as the other WIP pages)
  styles: [
    '.overlay { position: fixed; inset: 0; z-index: 10001; display: grid; place-items: center; background: rgb(17 24 39 / 45%); padding: 16px; }',
    '.dialog { width: min(520px, 100%); max-height: 90vh; overflow: auto; padding: 16px 18px; }',
  ],
})
export class JobTemplates implements OnDestroy {
  private readonly api = inject(JobTemplatesApiService);
  private readonly ordersApi = inject(JobOrdersApiService);
  private readonly processesApi = inject(ProcessMasterApiService);
  private readonly auth = inject(AuthService);

  /** Execution Setup dialog (PATCH /api/job-masters/{id}/execution-setup) */
  setupForm: (JobMasterExecutionSetup & { id: string; code: string; saved: boolean }) | null = null;
  /** Values saved in this session, by template id (the template API does not return them). */
  private readonly setupSaved = new Map<string, JobMasterExecutionSetup>();
  readonly creationTriggers = CREATION_TRIGGERS;
  progressMethods: string[] = [];
  processOptions: { id: string; label: string }[] = [];
  private readonly destroyRef = inject(DestroyRef);

  readonly icons = {
    BadgeCheck, Briefcase, CircleCheck, CircleX, Copy, Download, FilePen, FileText, Flag, FolderOpen, LayoutGrid, List,
    ListChecks, Pause, Pencil, Plus, RotateCcw, Search, Trash2, X,
  };

  readonly formTabs: { key: FormTab; label: string }[] = [
    { key: 'general', label: 'General' },
    { key: 'tasks', label: 'Tasks & Checklist' },
    { key: 'resources', label: 'Resources' },
    { key: 'materials', label: 'Materials' },
    { key: 'sla', label: 'SLA & KPIs' },
    { key: 'permits', label: 'Permits & Compliance' },
    { key: 'instructions', label: 'Instructions' },
    { key: 'approvals', label: 'Approvals & Version' },
  ];

  // ===== Option lists =====
  // Defaults, merged with the values in use from GET /api/job-masters/filter-options
  categories = ['Production', 'Logistics', 'Quality', 'Maintenance', 'Service'];
  operationTypes = ['Setup', 'Operation', 'Changeover', 'Material Handling', 'Inspection'];
  assetTypes = ['Production Line', 'Production Machine', 'Processing Machine', 'Packaging Line', 'Forklift / Trolley', 'Any Asset'];
  readonly jobTypes: JobType[] = ['Standard', 'WIP', 'Service', 'Inspection'];
  readonly priorities: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
  recurrences: Recurrence[] = ['Non-Recurring', 'Daily', 'Weekly', 'Monthly'];
  readonly statuses: TemplateStatus[] = ['Active', 'Draft', 'Inactive'];

  /** Templates from GET /api/job-masters */
  templates: ApiJobTemplate[] = [];
  /** Status counts from GET /api/job-masters/summary */
  private counts: JobMasterSummary | null = null;
  loading = true;
  error = '';
  busy = false;

  // ===== List state =====
  search = '';
  fCategory = '';
  fAssetType = '';
  fOperation = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  // ===== Create / edit panel =====
  formOpen = false;
  editing: string | null = null;
  tab: FormTab = 'general';
  f: JobTemplate = this.blank();
  tagInput = '';
  showErrors = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        const merge = <T extends string>(base: T[], extra: string[] | null | undefined) => [...new Set([...base, ...((extra ?? []) as T[])])];
        this.categories = merge(this.categories, o.categories);
        this.operationTypes = merge(this.operationTypes, o.operationTypes);
        this.assetTypes = merge(this.assetTypes, o.linkedAssetTypes);
        this.recurrences = merge(this.recurrences, o.recurrences);
      },
      error: () => undefined,
    });
    this.load();
  }

  /** Loads the templates and the status counts. */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (rows) => {
        this.templates = rows;
        this.loading = false;
      },
      error: (err) => {
        this.templates = [];
        this.error = this.auth.errorMessage(err, 'Could not load job templates. Check that the WIP service is running.');
        this.loading = false;
      },
    });
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (c) => (this.counts = c), error: () => (this.counts = null) });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== KPI cards =====
  get total(): number { return this.counts?.total ?? this.templates.length; }
  countOf(s: TemplateStatus): number {
    const c = this.counts;
    if (c) return s === 'Active' ? c.active : s === 'Draft' ? c.draft : c.inactive;
    return this.templates.filter((t) => t.status === s).length;
  }

  // ===== Filtering =====
  get filtered(): ApiJobTemplate[] {
    const q = this.search.trim().toLowerCase();
    return this.templates.filter(
      (t) =>
        (!q || [t.name, t.code, t.category].some((x) => x.toLowerCase().includes(q))) &&
        (!this.fCategory || t.category === this.fCategory) &&
        (!this.fAssetType || t.linkedAssetType === this.fAssetType) &&
        (!this.fOperation || t.operationType === this.fOperation) &&
        (!this.fStatus || t.status === this.fStatus),
    );
  }

  resetFilters(): void {
    this.search = this.fCategory = this.fAssetType = this.fOperation = this.fStatus = '';
  }

  get allSelected(): boolean {
    const rows = this.filtered;
    return rows.length > 0 && rows.every((t) => this.selected.has(t.code));
  }

  toggleAll(on: boolean): void {
    this.filtered.forEach((t) => (on ? this.selected.add(t.code) : this.selected.delete(t.code)));
  }

  toggleRow(code: string, on: boolean): void {
    if (on) this.selected.add(code);
    else this.selected.delete(code);
  }

  /** Icon names for the category / operation / asset columns. */
  categoryIcon(c: string): keyof JobTemplates['icons'] {
    return c === 'Quality' ? 'BadgeCheck' : c === 'Logistics' ? 'FolderOpen' : 'Briefcase';
  }

  // ===== Form =====
  private blank(): JobTemplate {
    return {
      code: '', name: '', category: '', operationType: '', linkedAssetType: '', jobType: 'Standard',
      description: '', tags: [], estHours: 0, slaHours: 0, priority: 'Medium', recurrence: 'Non-Recurring',
      effectiveFrom: toIsoDate(new Date()), effectiveTo: '', version: 'v1.0', status: 'Draft',
      useAsWorkOrder: true, allowAdHoc: false, captureActuals: false,
      tasksCount: 0, resourcesCount: 0, materialsCount: 0, approvalLevels: 0, lastUpdated: '', lastUpdatedBy: '',
    };
  }

  openCreate(): void {
    this.editing = null;
    this.editingId = null;
    this.f = this.blank();
    this.openForm();
  }

  /** Opens the form with the full template from GET /api/job-masters/{id}. */
  openEdit(t: ApiJobTemplate): void {
    this.editing = t.code;
    this.editingId = t.id;
    this.f = structuredClone(t);
    this.openForm();
    this.api.get(t.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (full) => {
        if (this.editingId === t.id) this.f = full;
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load ${t.code}.`), true),
    });
  }

  /** Record id of the template being edited */
  private editingId: string | null = null;

  /** POST /api/job-masters/{id}/duplicate: a Draft copy with a new code, then opened for editing. */
  duplicate(t: ApiJobTemplate): void {
    if (this.busy) return;
    this.busy = true;
    this.menuFor = '';
    this.api.duplicate(t.id, `${t.name} (Copy)`).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (copy) => {
        this.busy = false;
        this.showToast(`${copy.code} created as a copy of ${t.code}.`);
        this.load();
        this.openEdit(copy);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not duplicate ${t.code}.`), true);
      },
    });
  }

  private openForm(): void {
    this.tab = 'general';
    this.tagInput = '';
    this.showErrors = false;
    this.formOpen = true;
    this.menuFor = '';
    setTimeout(() => document.getElementById('jm-form')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeForm(): void {
    this.formOpen = false;
  }

  get isEditing(): boolean {
    return this.editing !== null;
  }

  get invalid(): { name: boolean; category: boolean; operationType: boolean; linkedAssetType: boolean; est: boolean; sla: boolean } {
    const f = this.f;
    return {
      name: !f.name.trim(), category: !f.category, operationType: !f.operationType, linkedAssetType: !f.linkedAssetType,
      est: !(f.estHours > 0), sla: !(f.slaHours > 0),
    };
  }

  addTag(): void {
    const v = this.tagInput.trim().replace(/,$/, '');
    if (v && !this.f.tags.includes(v)) this.f.tags = [...this.f.tags, v];
    this.tagInput = '';
  }

  removeTag(tag: string): void {
    this.f.tags = this.f.tags.filter((x) => x !== tag);
  }

  onTagKey(e: KeyboardEvent): void {
    if (e.key === 'Enter' || e.key === ',') {
      e.preventDefault();
      this.addTag();
    } else if (e.key === 'Backspace' && !this.tagInput && this.f.tags.length) {
      this.f.tags = this.f.tags.slice(0, -1);
    }
  }

  get active(): boolean {
    return this.f.status === 'Active';
  }

  setActive(on: boolean): void {
    this.f.status = on ? 'Active' : 'Draft';
  }

  /** hh:mm shown in the duration inputs; stored as decimal hours. */
  fmtHours(h: number): string {
    const mins = Math.round((Number(h) || 0) * 60);
    return `${String(Math.floor(mins / 60)).padStart(2, '0')}:${String(mins % 60).padStart(2, '0')}`;
  }

  parseHours(v: string): number {
    const [h, m] = v.split(':').map(Number);
    return (h || 0) + (m || 0) / 60;
  }

  setEst(v: string): void { this.f.estHours = this.parseHours(v); }
  setSla(v: string): void { this.f.slaHours = this.parseHours(v); }

  get summary(): { label: string; value: string; icon: keyof JobTemplates['icons'] }[] {
    const f = this.f;
    return [
      { label: 'Tasks / Checklist', value: `${f.tasksCount} Items`, icon: 'ListChecks' },
      { label: 'Resources', value: `${f.resourcesCount} (Roles / Teams)`, icon: 'Briefcase' },
      { label: 'Materials (BOM)', value: `${f.materialsCount} Items`, icon: 'FolderOpen' },
      { label: 'SLA Target', value: `${this.fmtHours(f.slaHours)} h`, icon: 'Flag' },
      { label: 'Approvals', value: f.approvalLevels ? `Enabled (${f.approvalLevels} Level)` : 'Not required', icon: 'BadgeCheck' },
      { label: 'Last Updated', value: f.lastUpdated ? `${f.lastUpdated} by ${f.lastUpdatedBy}` : '-', icon: 'FileText' },
    ];
  }

  /** status: forced status for the saved template (Save as Draft / Save & Activate), or keep the toggle's. */
  save(status?: TemplateStatus): void {
    this.showErrors = true;
    const e = this.invalid;
    if (status !== 'Draft' && Object.values(e).some(Boolean)) {
      this.tab = 'general';
      this.showToast('Fill in the mandatory fields marked *.', true);
      return;
    }
    if (status === 'Draft' && e.name) {
      this.tab = 'general';
      this.showToast('Template name is required.', true);
      return;
    }
    if (this.busy) return;
    this.busy = true;
    const id = this.editingId;
    const call = id ? this.api.update(id, this.f, status) : this.api.create(this.f, status);
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.showToast(`${saved.code} – ${saved.name} ${id ? 'updated' : 'created'} as ${saved.status}.`);
        this.formOpen = false;
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not save the template.'), true);
      },
    });
  }

  // ===== Row actions =====
  remove(t: ApiJobTemplate): void {
    if (this.busy || !confirm(`Delete template ${t.code} - ${t.name}?`)) return;
    this.busy = true;
    this.menuFor = '';
    this.api.remove(t.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.selected.delete(t.code);
        if (this.editing === t.code) this.formOpen = false;
        this.showToast(`${t.code} deleted.`);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not delete ${t.code}.`), true);
      },
    });
  }

  setStatus(t: ApiJobTemplate, status: TemplateStatus): void {
    if (this.busy) return;
    this.busy = true;
    this.menuFor = '';
    this.api.setStatus(t.id, status).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.showToast(`${t.code} is now ${status}.`);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not change the status of ${t.code}.`), true);
      },
    });
  }

  toggleMenu(code: string, e: Event): void {
    e.stopPropagation();
    this.menuFor = this.menuFor === code ? '' : code;
  }

  /** GET /api/job-masters/export for the selected rows, or the rows the filters show (passed as ids). */
  exportCsv(): void {
    const rows = this.selected.size ? this.templates.filter((t) => this.selected.has(t.code)) : this.filtered;
    if (!rows.length) {
      this.showToast('No templates to export.', true);
      return;
    }
    if (this.busy) return;
    this.busy = true;
    this.api.exportCsv(rows.map((t) => t.id)).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (blob) => {
        this.busy = false;
        const name = `job-templates-${toIsoDate(new Date()).replace(/-/g, '')}.csv`;
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = name;
        a.click();
        URL.revokeObjectURL(url);
        this.showToast(`Exported ${rows.length} template(s) to ${name}.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not export the templates.'), true);
      },
    });
  }

  // ===== Execution Setup (PATCH /api/job-masters/{id}/execution-setup) =====

  openSetup(t: ApiJobTemplate): void {
    this.menuFor = '';
    const saved = this.setupSaved.get(t.id);
    const blank: JobMasterExecutionSetup = { processMasterId: '', siteId: '', departmentId: '', progressMethod: '', creationTrigger: '', externalTemplateRef: '' };
    this.setupForm = { id: t.id, code: t.code, saved: !!saved, ...(saved ?? blank) };
    if (!this.processOptions.length) {
      this.processesApi.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (rows) => (this.processOptions = rows.filter((p) => !!p.id && p.status !== 'Inactive').map((p) => ({ id: p.id!, label: `${p.code} – ${p.name}` }))),
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the process masters.'), true),
      });
    }
    if (!this.progressMethods.length) {
      this.ordersApi.lifecycleOptions().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (o) => (this.progressMethods = o.progressMethods ?? []),
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the progress methods.'), true),
      });
    }
  }

  saveSetup(): void {
    const f = this.setupForm;
    if (!f || this.busy) return;
    const { id, code, saved, ...body } = f;
    this.busy = true;
    this.api.executionSetup(id, body).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.busy = false;
        this.setupSaved.set(id, {
          processMasterId: r.processMasterId ?? '',
          siteId: r.siteId ?? '',
          departmentId: r.departmentId ?? '',
          progressMethod: r.progressMethod ?? '',
          creationTrigger: r.creationTrigger ?? '',
          externalTemplateRef: r.externalTemplateRef ?? '',
        });
        this.setupForm = null;
        this.showToast(`${code} execution setup saved${r.processCode ? ' – process ' + r.processCode : ''} · ${r.progressMethod} · ${r.creationTrigger}.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not save the execution setup of ${code}.`), true);
      },
    });
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuFor = '';
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.menuFor = '';
    if (this.setupForm) this.setupForm = null;
    else this.formOpen = false;
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
