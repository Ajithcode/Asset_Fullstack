import { Component, HostListener, OnDestroy } from '@angular/core';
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

type FormTab = 'general' | 'tasks' | 'resources' | 'materials' | 'sla' | 'permits' | 'instructions' | 'approvals';

const CURRENT_USER = 'Demo Admin';

function seed(
  code: string, name: string, category: string, operationType: string, linkedAssetType: string,
  estHours: number, slaHours: number, version: string, status: TemplateStatus,
): JobTemplate {
  return {
    code, name, category, operationType, linkedAssetType, jobType: 'Standard', description: '', tags: [],
    estHours, slaHours, priority: 'Medium', recurrence: 'Non-Recurring', effectiveFrom: '', effectiveTo: '',
    version, status, useAsWorkOrder: true, allowAdHoc: false, captureActuals: false,
    tasksCount: 0, resourcesCount: 0, materialsCount: 0, approvalLevels: 0, lastUpdated: '', lastUpdatedBy: CURRENT_USER,
  };
}

/** Demo templates, kept in memory until the WIP API is wired up. */
const TEMPLATES: JobTemplate[] = [
  seed('JOB-TMP-001', 'Assembly Line Setup', 'Production', 'Setup', 'Production Line', 4, 8, 'v1.3', 'Active'),
  seed('JOB-TMP-002', 'Batch Processing', 'Production', 'Operation', 'Processing Machine', 6, 12, 'v2.0', 'Active'),
  seed('JOB-TMP-003', 'Material Replenishment', 'Logistics', 'Material Handling', 'Forklift / Trolley', 1, 2, 'v1.1', 'Active'),
  seed('JOB-TMP-004', 'Quality Inspection', 'Quality', 'Inspection', 'Any Asset', 2, 4, 'v1.2', 'Active'),
  seed('JOB-TMP-005', 'Packaging & Dispatch', 'Production', 'Operation', 'Packaging Line', 3, 6, 'v1.0', 'Draft'),
];

function toIsoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

@Component({
  selector: 'app-job-templates',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './job-templates.html',
  styleUrls: ['./job-master.css', '../shared/wip-purple-theme.css'],
})
export class JobTemplates implements OnDestroy {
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
  readonly categories = ['Production', 'Logistics', 'Quality', 'Maintenance', 'Service'];
  readonly operationTypes = ['Setup', 'Operation', 'Changeover', 'Material Handling', 'Inspection'];
  readonly assetTypes = ['Production Line', 'Production Machine', 'Processing Machine', 'Packaging Line', 'Forklift / Trolley', 'Any Asset'];
  readonly jobTypes: JobType[] = ['Standard', 'WIP', 'Service', 'Inspection'];
  readonly priorities: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
  readonly recurrences: Recurrence[] = ['Non-Recurring', 'Daily', 'Weekly', 'Monthly'];
  readonly statuses: TemplateStatus[] = ['Active', 'Draft', 'Inactive'];

  templates: JobTemplate[] = TEMPLATES;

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

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== KPI cards =====
  get total(): number { return this.templates.length; }
  countOf(s: TemplateStatus): number { return this.templates.filter((t) => t.status === s).length; }

  // ===== Filtering =====
  get filtered(): JobTemplate[] {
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
      code: this.nextCode(), name: '', category: '', operationType: '', linkedAssetType: '', jobType: 'Standard',
      description: '', tags: [], estHours: 0, slaHours: 0, priority: 'Medium', recurrence: 'Non-Recurring',
      effectiveFrom: toIsoDate(new Date()), effectiveTo: '', version: 'v1.0', status: 'Draft',
      useAsWorkOrder: true, allowAdHoc: false, captureActuals: false,
      tasksCount: 0, resourcesCount: 0, materialsCount: 0, approvalLevels: 0, lastUpdated: '', lastUpdatedBy: CURRENT_USER,
    };
  }

  private nextCode(): string {
    const max = Math.max(0, ...(this.templates ?? TEMPLATES).map((t) => Number(t.code.split('-').pop()) || 0));
    return `JOB-TMP-${String(max + 1).padStart(3, '0')}`;
  }

  openCreate(): void {
    this.editing = null;
    this.f = this.blank();
    this.openForm();
  }

  openEdit(t: JobTemplate): void {
    this.editing = t.code;
    this.f = structuredClone(t);
    this.openForm();
  }

  duplicate(t: JobTemplate): void {
    this.editing = null;
    this.f = { ...structuredClone(t), code: this.nextCode(), name: `${t.name} (Copy)`, version: 'v1.0', status: 'Draft' };
    this.openForm();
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
    const saved: JobTemplate = {
      ...structuredClone(this.f),
      status: status ?? this.f.status,
      lastUpdated: toIsoDate(new Date()),
      lastUpdatedBy: CURRENT_USER,
    };
    if (this.editing) this.templates = this.templates.map((t) => (t.code === this.editing ? saved : t));
    else this.templates = [...this.templates, saved];
    this.showToast(`${saved.name} ${this.editing ? 'updated' : 'created'} as ${saved.status}.`);
    this.formOpen = false;
  }

  // ===== Row actions =====
  remove(t: JobTemplate): void {
    if (!confirm(`Delete template ${t.code} - ${t.name}?`)) return;
    this.templates = this.templates.filter((x) => x.code !== t.code);
    this.selected.delete(t.code);
    if (this.editing === t.code) this.formOpen = false;
    this.menuFor = '';
    this.showToast(`${t.code} deleted.`);
  }

  setStatus(t: JobTemplate, status: TemplateStatus): void {
    this.templates = this.templates.map((x) => (x.code === t.code ? { ...x, status } : x));
    this.menuFor = '';
    this.showToast(`${t.code} is now ${status}.`);
  }

  toggleMenu(code: string, e: Event): void {
    e.stopPropagation();
    this.menuFor = this.menuFor === code ? '' : code;
  }

  exportCsv(): void {
    const rows = this.selected.size ? this.templates.filter((t) => this.selected.has(t.code)) : this.filtered;
    const head = ['Code', 'Name', 'Category', 'Operation Type', 'Linked Asset Type', 'Est. Duration (h)', 'SLA (h)', 'Version', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const csv = [head, ...rows.map((t) => [t.code, t.name, t.category, t.operationType, t.linkedAssetType, t.estHours, t.slaHours, t.version, t.status])]
      .map((r) => r.map(q).join(','))
      .join('\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'job-templates.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuFor = '';
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.menuFor = '';
    this.formOpen = false;
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
