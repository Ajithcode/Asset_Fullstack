import { Component, HostListener, OnDestroy } from '@angular/core';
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
import { RoutingMode, StageRecord, StageType } from '../process-master/process.model';
import { PROCESSES, STAGES } from '../process-master/process-data';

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
  readonly stageTypes: StageType[] = ['Activity', 'Operation', 'Inspection', 'Recording', 'Closure'];
  readonly roles = ['Planner', 'Production Team', 'QC Team', 'Supervisor', 'Operations Team'];
  readonly processes = PROCESSES;

  stages: StageRecord[] = STAGES;

  processCode = PROCESSES.find((p) => p.code === 'PRC-003')?.code ?? PROCESSES[0].code;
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

  constructor(route: ActivatedRoute, private router: Router) {
    const q = route.snapshot.queryParamMap.get('process');
    if (q && PROCESSES.some((p) => p.code === q)) this.processCode = q;
    this.openFirst();
  }

  ngOnDestroy(): void { clearTimeout(this.toastTimer); }

  private blank(): StageRecord {
    return {
      processCode: this.processCode, no: '', name: '', type: 'Activity', sequence: 1, duration: '01:00', entry: '', exit: '', nextStage: '', routingMode: 'Automatic', routingNote: '', status: 'Active',
      ownerRole: 'Operations Team', description: '', tags: [], entryCriteria: [], exitCriteria: [], slaTarget: '01:00 hrs', escalation1: '', escalation2: '',
    };
  }

  private openFirst(): void {
    const s = this.processStages.find((x) => x.no === 'STG-03') ?? this.processStages[0];
    if (s) this.view_(s, false, false); else this.closeDetail();
  }

  // ===== Counts & lookups =====
  get processStages(): StageRecord[] { return this.stages.filter((s) => s.processCode === this.processCode).sort((a, b) => a.sequence - b.sequence); }
  get totalStages(): number { return this.stages.length; }
  get routingRules(): number { return this.stages.filter((s) => s.nextStage).length; }
  get activeCount(): number { return this.stages.filter((s) => s.status === 'Active').length; }
  get inactiveCount(): number { return this.stages.filter((s) => s.status === 'Inactive').length; }
  get open(): StageRecord | undefined { return this.processStages.find((s) => s.no === this.openNo); }
  get nextOptions(): StageRecord[] { return this.processStages.filter((s) => s.no !== this.openNo); }
  statusClass(s: string): string { return s === 'Active' ? 'st--active' : 'st--inactive'; }
  stageIcon(t: StageType) { return ({ Activity: this.icons.Settings, Operation: this.icons.Play, Inspection: this.icons.Search, Recording: this.icons.Box, Closure: this.icons.CircleCheck } as Record<StageType, typeof Box>)[t]; }
  processName(code: string): string { return PROCESSES.find((p) => p.code === code)?.name ?? code; }
  nextLabel(s: StageRecord): string {
    if (!s.nextStage) return '–';
    const note = s.routingMode === 'Automatic' ? 'Auto' : s.routingMode === 'Conditional' ? (s.routingNote || 'Conditional') : 'Approval';
    return `${s.nextStage} (${note})`;
  }
  stageNameOf(no: string): string { return this.stages.find((s) => s.processCode === this.processCode && s.no === no)?.name ?? no; }

  // ===== Filtering =====
  get filtered(): StageRecord[] {
    const rows = this.processStages.filter((s) => (!this.fType || s.type === this.fType) && (!this.fStatus || s.status === this.fStatus));
    return this.sortAsc ? rows : [...rows].reverse();
  }

  resetFilters(): void { this.fType = this.fStatus = ''; }

  onProcessChange(): void { this.selected.clear(); this.openFirst(); }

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

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter a stage name.', true);
    Object.assign(o, d, { name: d.name.trim() });
    this.showToast(`${o.no} saved.`);
  }

  toggleActive(): void {
    const o = this.open;
    if (!o) return;
    o.status = o.status === 'Active' ? 'Inactive' : 'Active';
    if (this.draft) this.draft.status = o.status;
    this.showToast(`${o.no} is now ${o.status}.`);
  }

  clone(s: StageRecord): void {
    const no = this.nextNo();
    const copy: StageRecord = { ...s, no, name: `${s.name} (Copy)`, sequence: this.processStages.length + 1, nextStage: '', tags: [...s.tags], entryCriteria: [...s.entryCriteria], exitCriteria: [...s.exitCriteria] };
    this.stages = [...this.stages, copy];
    this.view_(copy);
    this.showToast(`Cloned as ${no}.`);
  }

  remove(s: StageRecord): void {
    this.stages = this.stages.filter((x) => !(x.processCode === s.processCode && x.no === s.no));
    this.stages.filter((x) => x.processCode === s.processCode && x.nextStage === s.no).forEach((x) => (x.nextStage = ''));
    this.selected.delete(s.no);
    if (this.openNo === s.no) this.closeDetail();
    this.showToast(`${s.no} deleted.`);
  }

  private nextNo(): string {
    const n = Math.max(0, ...this.processStages.map((s) => Number(s.no.replace('STG-', '')) || 0)) + 1;
    return `STG-${String(n).padStart(2, '0')}`;
  }

  // ===== Add stage =====
  openAdd(): void {
    this.addDraft = { ...this.blank(), sequence: this.processStages.length + 1 };
    this.showErrors = false;
    this.createOpen = true;
  }

  createStage(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim()) return;
    const created: StageRecord = { ...d, name: d.name.trim(), no: this.nextNo(), processCode: this.processCode, entryCriteria: d.entry ? [d.entry] : [], exitCriteria: d.exit ? [d.exit] : [] };
    this.stages = [...this.stages, created];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.name} added as ${created.no}.`);
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Stage No.', 'Stage Name', 'Stage Type', 'Sequence', 'Planned Duration', 'Entry Criteria', 'Exit Criteria', 'Next Stage', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((s) => [s.no, s.name, s.type, s.sequence, s.duration, s.entry, s.exit, this.nextLabel(s), s.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `${this.processCode}-stages.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
