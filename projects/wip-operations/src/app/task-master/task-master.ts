import { Component, HostListener, OnDestroy } from '@angular/core';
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
import { TASKS } from './task-data';

type DetailTab = 'general' | 'execution' | 'resources' | 'safety' | 'sla' | 'dependencies' | 'audit';

const blank = (): TaskRecord => ({
  code: '', name: '', category: 'Maintenance', taskType: 'Regular', assetType: 'Any Asset', criticality: 'Medium', status: 'Draft', description: '', tags: [],
  estHours: 0, frequency: 'As per Schedule', skill: 'Technician', teamSize: 1, requiresDowntime: false, captureOutput: false, requirePhoto: false, requireApproval: false,
  checklistTemplate: '', referenceDoc: '', workAid: '', slaHours: 0, escalation1: '+15 mins to Team Lead', escalation2: '+30 mins to Operations Manager',
  instructions: [], ppe: [], permitRequired: false, updatedOn: '', updatedBy: '',
});

const today = () => new Date().toISOString().slice(0, 10);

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
  readonly categories = ['Maintenance', 'Inspection', 'Repair', 'QA / QC', 'Production'];
  readonly taskTypes = ['Regular', 'Preventive', 'Compliance', 'Breakdown', 'Verification'];
  readonly assetTypes = ['Any Asset', 'Production Machine', 'Conveyor / Motor', 'Measuring Equipment', 'Packaging Machine'];
  readonly criticalities = ['Low', 'Medium', 'High'];
  readonly frequencies = ['As per Schedule', 'Daily', 'Weekly', 'Monthly', 'Yearly', 'On Demand'];
  readonly skills = ['Technician', 'Instrument Technician', 'Maintenance Tech', 'QC Inspector', 'Operator'];
  readonly checklists = ['', 'Calibration Checklist (CHK-017)', 'Routine Inspection (CHK-004)', 'Safety Walkdown (CHK-009)'];
  readonly ppeOptions = ['Gloves', 'Safety glasses', 'Safety shoes', 'Helmet', 'Ear protection'];

  tasks: TaskRecord[] = TASKS;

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

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  // ===== Lookups & counts =====
  get total(): number { return this.tasks.length; }
  countStatus(s: TaskStatus): number { return this.tasks.filter((t) => t.status === s).length; }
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
  openTask(t: TaskRecord): void {
    this.openCode = t.code;
    this.tab = 'general';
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

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter a task name.', true);
    Object.assign(o, d, { name: d.name.trim(), updatedOn: today() });
    this.draft = { ...o, tags: [...o.tags], instructions: [...o.instructions], ppe: [...o.ppe] };
    this.showToast(`${o.name} saved.`);
  }

  toggleActive(): void {
    const o = this.open;
    if (!o) return;
    o.status = o.status === 'Active' ? 'Inactive' : 'Active';
    if (this.draft) this.draft.status = o.status;
    this.showToast(`${o.name} is now ${o.status}.`);
  }

  clone(t: TaskRecord): void {
    const copy: TaskRecord = { ...t, code: this.nextCode(), name: `${t.name} (Copy)`, status: 'Draft', tags: [...t.tags], instructions: [...t.instructions], ppe: [...t.ppe], updatedOn: today() };
    this.tasks = [...this.tasks, copy];
    this.openTask(copy);
    this.showToast(`Cloned as ${copy.code}.`);
  }

  remove(t: TaskRecord): void {
    this.tasks = this.tasks.filter((x) => x.code !== t.code);
    this.selected.delete(t.code);
    if (this.openCode === t.code) this.closeDetail();
    this.showToast(`${t.name} deleted.`);
  }

  private nextCode(): string {
    const n = Math.max(0, ...this.tasks.map((t) => Number(t.code.replace('TSK-', '')) || 0)) + 1;
    return `TSK-${String(n).padStart(3, '0')}`;
  }

  // ===== New task =====
  openAdd(): void { this.addDraft = blank(); this.showErrors = false; this.createOpen = true; }

  createTask(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim()) return;
    const created: TaskRecord = { ...d, name: d.name.trim(), code: this.nextCode(), updatedOn: today() };
    this.tasks = [...this.tasks, created];
    this.createOpen = false;
    this.openTask(created);
    this.showToast(`${created.name} added as ${created.code}.`);
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Code', 'Name', 'Category', 'Task Type', 'Linked Asset Type', 'Estimated Time (h)', 'Skill / Role', 'Criticality', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((t) => [t.code, t.name, t.category, t.taskType, t.assetType, t.estHours, t.skill, t.criticality, t.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'tasks.csv';
    a.click();
    URL.revokeObjectURL(url);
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
