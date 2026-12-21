import { Component, HostListener, OnDestroy } from '@angular/core';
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
import { PROCESSES, STAGES } from './process-data';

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
  readonly categories = ['Infrastructure', 'Maintenance', 'Production', 'Quality', 'Lifecycle'];
  readonly operationTypes = ['Setup', 'Maintenance', 'Operation', 'Inspection', 'Disposal'];
  readonly assetTypes = ['Any Asset', 'Equipment', 'System', 'Device', 'Line'];
  readonly priorities = ['Low', 'Medium', 'High', 'Critical'];
  readonly recurrences = ['Non-Recurring', 'Daily', 'Weekly', 'Monthly', 'Yearly'];
  readonly applicabilityKeys = ['Manufacturing', 'Assembly', 'Testing', 'Packaging', 'Other'];
  readonly versions = ['v1.0', 'v1.2', 'v1.5', 'v2.1', 'v3.0'];

  processes: ProcessRecord[] = PROCESSES;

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

  constructor(private router: Router) {}

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  // ===== Lookups & counts =====
  get total(): number { return this.processes.length; }
  countStatus(s: ProcessStatus): number { return this.processes.filter((p) => p.status === s).length; }
  get open(): ProcessRecord | undefined { return this.processes.find((p) => p.code === this.openCode); }
  stagesOf(code: string) { return STAGES.filter((s) => s.processCode === code).sort((a, b) => a.sequence - b.sequence); }
  stageCount(code: string): number { return this.stagesOf(code).length; }
  statusClass(s: ProcessStatus): string { return 'st--' + s.toLowerCase(); }
  hrs(n: number): string { return `${n} h`; }
  hhmm(n: number): string { const h = Math.floor(n); return `${String(h).padStart(2, '0')}:${String(Math.round((n - h) * 60)).padStart(2, '0')}`; }
  categoryIcon(c: string) { return ({ Infrastructure: this.icons.Settings, Maintenance: this.icons.Wrench, Production: this.icons.Box, Quality: this.icons.ShieldCheck, Lifecycle: this.icons.Recycle } as Record<string, typeof Box>)[c] ?? this.icons.Box; }
  opIcon(o: string) { return ({ Setup: this.icons.Play, Maintenance: this.icons.ClipboardList, Operation: this.icons.Factory, Inspection: this.icons.Search, Disposal: this.icons.Trash } as Record<string, typeof Box>)[o] ?? this.icons.Box; }
  stageIcon(t: StageType) { return ({ Activity: this.icons.Settings, Operation: this.icons.Play, Inspection: this.icons.Search, Recording: this.icons.Box, Closure: this.icons.CircleCheck } as Record<StageType, typeof Box>)[t]; }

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
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }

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
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter a process name.', true);
    Object.assign(o, d, { name: d.name.trim() });
    this.readOnly = true;
    this.showToast(`${o.name} saved.`);
  }

  toggleActive(): void {
    const o = this.open;
    if (!o) return;
    o.status = o.status === 'Active' ? 'Inactive' : 'Active';
    if (this.draft) this.draft.status = o.status;
    this.showToast(`${o.name} is now ${o.status}.`);
  }

  clone(p: ProcessRecord): void {
    const copy: ProcessRecord = { ...p, code: this.nextCode(), name: `${p.name} (Copy)`, status: 'Draft', version: 'v1.0', applicability: { ...p.applicability }, tags: [...p.tags] };
    this.processes = [...this.processes, copy];
    this.view_(copy);
    this.showToast(`Cloned as ${copy.code}.`);
  }

  remove(p: ProcessRecord): void {
    this.processes = this.processes.filter((x) => x.code !== p.code);
    this.selected.delete(p.code);
    if (this.openCode === p.code) this.closeDetail();
    this.showToast(`${p.name} deleted.`);
  }

  private nextCode(): string {
    const n = Math.max(0, ...this.processes.map((p) => Number(p.code.replace('PRC-', '')) || 0)) + 1;
    return `PRC-${String(n).padStart(3, '0')}`;
  }

  openRouting(code: string): void { this.router.navigate(['/wip-operations/process-master/routing'], { queryParams: { process: code } }); }

  // ===== New process =====
  openAdd(): void { this.addDraft = blank(); this.showErrors = false; this.createOpen = true; }

  createProcess(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim()) return;
    const created: ProcessRecord = { ...d, name: d.name.trim(), code: this.nextCode() };
    this.processes = [...this.processes, created];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.name} added as ${created.code}.`);
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Code', 'Name', 'Category', 'Operation Type', 'Est. Duration (h)', 'No. of Stages', 'SLA Target (h)', 'Version', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((p) => [p.code, p.name, p.category, p.operationType, p.estHours, this.stageCount(p.code), p.slaHours, p.version, p.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'processes.csv';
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
