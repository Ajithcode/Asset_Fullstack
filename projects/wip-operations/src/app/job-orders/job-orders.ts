import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ChartColumn,
  Check,
  ChevronDown,
  CircleCheck,
  CircleX,
  ClipboardList,
  Copy,
  Download,
  Eye,
  Flag,
  LayoutGrid,
  List,
  MapPin,
  Package,
  Pause,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Search,
  Settings,
  Users,
  Wrench,
  X,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { JobOrder, OrderStatus, Priority } from './job-order.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type DetailTab = 'overview' | 'tasks' | 'resources' | 'materials' | 'progress' | 'issues' | 'permits' | 'attachments' | 'costs' | 'history';

const TPL: Record<string, [string, string, string]> = {
  'JOB-TMP-001': ['Assembly Line Setup', 'Setup', 'Production'],
  'JOB-TMP-002': ['Batch Processing', 'Operation', 'Production'],
  'JOB-TMP-003': ['Material Replenishment', 'Material Handling', 'Logistics'],
  'JOB-TMP-004': ['Quality Inspection', 'Inspection', 'Quality'],
  'JOB-TMP-005': ['Packaging & Dispatch', 'Operation', 'Production'],
  'JOB-TMP-006': ['Equipment Changeover (CoC)', 'Changeover', 'Production'],
};

function mk(o: Partial<JobOrder> & Pick<JobOrder, 'code' | 'name' | 'templateCode' | 'assetCode' | 'location' | 'priority' | 'plannedStart' | 'plannedEnd' | 'progress' | 'status'>): JobOrder {
  const [templateName, operationType, category] = TPL[o.templateCode] ?? ['', '', ''];
  return {
    templateName, operationType, category, assetName: '', actualStart: '', actualEnd: '', description: '', estHours: 8, elapsedHours: 0,
    slaHours: 8, tasksDone: 0, tasksTotal: 8, tasksInProgress: 0, tasksNotStarted: 0, issues: 0, team: '', assignedTo: '', supportingTeam: '',
    resources: '', materials: '', tools: '', workOrder: '', linkedIssue: '', estCost: 0, actualCost: 0, remarks: '', stage: 0,
    createdAt: '', assignedAt: '', ...o,
  };
}

/** Demo job orders, kept in memory until the WIP API is wired up. */
const ORDERS: JobOrder[] = mockOnly(() => [
  mk({
    code: 'JO-000784', name: 'Conveyor Line Changeover', templateCode: 'JOB-TMP-006', templateName: 'Equipment Changeover (CoC)', operationType: 'Changeover',
    category: 'Production', assetCode: 'CNC-00123', assetName: 'CNC Machine', location: 'Production Line A', priority: 'High',
    plannedStart: rd('2026-11-10T08:00'), plannedEnd: rd('2026-11-10T16:00'), actualStart: rd('2026-11-10T08:05'), progress: 75, status: 'In Progress',
    description: 'Changeover of production line including cleaning, setup, calibration and first-article validation.',
    estHours: 8, elapsedHours: 6.33, slaHours: 8, tasksDone: 6, tasksTotal: 8, tasksInProgress: 1, tasksNotStarted: 1, issues: 0,
    team: 'Production Team – A', assignedTo: 'Aarav Mehta (Team Lead)', supportingTeam: '3 Members',
    resources: '2 Technicians, 1 Operator', materials: '3 Items (1 Issued, 2 Pending)', tools: 'Changeover Kit, Calibration Tool',
    workOrder: 'WO-02456', linkedIssue: '', estCost: 1250, actualCost: 940, stage: 2,
    createdAt: rd('2026-11-10T07:45'), assignedAt: rd('2026-11-10T07:50'),
    remarks: 'Changeover in progress. Calibration completed. Awaiting first-article validation.',
  }),
  mk({ code: 'JO-000783', name: 'Batch Processing – Lot B27', templateCode: 'JOB-TMP-002', assetCode: 'MIX-00456', location: 'Processing Area', priority: 'Medium', plannedStart: rd('2026-11-10T10:00'), plannedEnd: rd('2026-11-10T18:00'), progress: 40, status: 'In Progress', stage: 2 }),
  mk({ code: 'JO-000782', name: 'Quality Inspection – Batch B27', templateCode: 'JOB-TMP-004', assetCode: 'INS-00211', location: 'QC Lab', priority: 'High', plannedStart: rd('2026-11-09T14:00'), plannedEnd: rd('2026-11-10T12:00'), progress: 0, status: 'Not Started' }),
  mk({ code: 'JO-000781', name: 'Material Replenishment', templateCode: 'JOB-TMP-003', assetCode: 'WH-00012', location: 'Main Warehouse', priority: 'Medium', plannedStart: rd('2026-11-09T09:00'), plannedEnd: rd('2026-11-09T17:00'), progress: 100, status: 'Completed', stage: 4 }),
  mk({ code: 'JO-000780', name: 'Packaging & Dispatch – Lot A15', templateCode: 'JOB-TMP-005', assetCode: 'PKG-00890', location: 'Packaging Line', priority: 'Low', plannedStart: rd('2026-11-08T08:00'), plannedEnd: rd('2026-11-08T16:00'), progress: 100, status: 'Completed', stage: 4 }),
], []);

const pad = (n: number) => String(n).padStart(2, '0');
const isoDate = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;

@Component({
  selector: 'app-job-orders',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './job-orders.html',
  styleUrls: ['../job-templates/job-master.css', './job-order-page.css', '../shared/wip-purple-theme.css'],
})
export class JobOrders implements OnDestroy {
  readonly icons = {
    ChartColumn, Check, ChevronDown, CircleCheck, CircleX, ClipboardList, Copy, Download, Eye, Flag, LayoutGrid, List, MapPin, Package, Pause,
    Pencil, Play, Plus, RefreshCw, RotateCcw, Search, Settings, Users, Wrench, X,
  };

  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'tasks', label: 'Tasks & Checklist' }, { key: 'resources', label: 'Resources' },
    { key: 'materials', label: 'Materials' }, { key: 'progress', label: 'Progress Log' }, { key: 'issues', label: 'Issues & Delays' },
    { key: 'permits', label: 'Permits & Compliance' }, { key: 'attachments', label: 'Attachments' }, { key: 'costs', label: 'Costs' },
    { key: 'history', label: 'History' },
  ];
  readonly timeline = ['Created', 'Assigned', 'In Progress', 'QC / Validation', 'Completed'];
  readonly statuses: OrderStatus[] = ['Not Started', 'In Progress', 'On Hold', 'Completed', 'Overdue'];
  readonly priorities: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
  readonly operationTypes = ['Setup', 'Operation', 'Changeover', 'Material Handling', 'Inspection'];
  readonly categories = ['Production', 'Logistics', 'Quality', 'Maintenance', 'Service'];

  orders: JobOrder[] = ORDERS;

  search = '';
  fStatus = '';
  fOperation = '';
  fCategory = '';
  fFrom = rd('2026-10-01');
  fTo = isoDate(new Date());
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openCode: string | null = null;
  tab: DetailTab = 'overview';

  // New order dialog
  createOpen = false;
  draft = this.blankDraft();
  showErrors = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Counts =====
  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteOrders(): JobOrder[] {
    return this.orders.filter((o) => (!siteIdOf(o.location) || this.siteScope.matches(o.location)) && this.dateScope.matches(o.createdAt || o.plannedStart));
  }
  /** Date range chosen in the header: orders created in it (planned start when no created time). */
  private readonly dateScope = inject(DateScopeService);
  /** Close an open order that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { if (this.openCode && !this.siteOrders.some((o) => o.code === this.openCode)) this.closeDetail(); });
  });

  get total(): number { return this.siteOrders.length; }
  countOf(s: OrderStatus): number { return this.siteOrders.filter((o) => o.status === s).length; }

  // ===== Filtering =====
  get filtered(): JobOrder[] {
    const q = this.search.trim().toLowerCase();
    return this.siteOrders.filter((o) => {
      const day = o.plannedStart.slice(0, 10);
      return (
        (!q || [o.code, o.name, o.assetCode, o.templateCode, o.location].some((x) => x.toLowerCase().includes(q))) &&
        (!this.fStatus || o.status === this.fStatus) &&
        (!this.fOperation || this.opOf(o) === this.fOperation) &&
        (!this.fCategory || this.catOf(o) === this.fCategory) &&
        (!this.fFrom || day >= this.fFrom) &&
        (!this.fTo || day <= this.fTo)
      );
    });
  }

  /** Orders without their own operation type / category inherit from the template's name list. */
  opOf(o: JobOrder): string { return o.operationType; }
  catOf(o: JobOrder): string { return o.category; }

  resetFilters(): void {
    this.search = this.fStatus = this.fOperation = this.fCategory = '';
    this.fFrom = rd('2026-10-01');
    this.fTo = isoDate(new Date());
  }

  get allSelected(): boolean {
    const rows = this.filtered;
    return rows.length > 0 && rows.every((o) => this.selected.has(o.code));
  }
  toggleAll(on: boolean): void { this.filtered.forEach((o) => (on ? this.selected.add(o.code) : this.selected.delete(o.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  get open(): JobOrder | undefined {
    return this.orders.find((o) => o.code === this.openCode);
  }

  view_(o: JobOrder): void {
    this.openCode = o.code;
    this.tab = 'overview';
    setTimeout(() => document.getElementById('jo-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; }

  private patch(code: string, p: Partial<JobOrder>): void {
    this.orders = this.orders.map((o) => (o.code === code ? { ...o, ...p } : o));
  }

  setStatus(o: JobOrder, status: OrderStatus): void {
    const p: Partial<JobOrder> = { status };
    if (status === 'Completed') Object.assign(p, { progress: 100, stage: 4, actualEnd: o.actualEnd || this.nowLocal() });
    if (status === 'In Progress' && !o.actualStart) Object.assign(p, { actualStart: this.nowLocal(), stage: Math.max(o.stage, 2) });
    this.patch(o.code, p);
    this.menuFor = '';
    this.showToast(`${o.code} is now ${status}.`);
  }

  updateProgress(o: JobOrder): void {
    const v = prompt('Overall progress (0-100%)', String(o.progress));
    if (v === null) return;
    const n = Math.max(0, Math.min(100, Math.round(Number(v))));
    if (Number.isNaN(n)) return;
    this.patch(o.code, { progress: n, status: n === 100 ? 'Completed' : o.status === 'Not Started' && n > 0 ? 'In Progress' : o.status, stage: n === 100 ? 4 : n > 0 ? Math.max(o.stage, 2) : o.stage });
    this.showToast(`Progress updated to ${n}%.`);
  }

  duplicate(o: JobOrder): void {
    const code = this.nextCode();
    this.orders = [{ ...o, code, name: `${o.name} (Copy)`, progress: 0, status: 'Not Started', stage: 0, actualStart: '', actualEnd: '', tasksDone: 0 }, ...this.orders];
    this.showToast(`${code} created from ${o.code}.`);
  }

  private nextCode(): string {
    const max = Math.max(0, ...this.orders.map((o) => Number(o.code.split('-').pop()) || 0));
    return `JO-${String(max + 1).padStart(6, '0')}`;
  }

  // ===== Display helpers =====
  /** 2026-11-10T08:00 -> 10-Nov-2026 08:00 */
  fmt(s: string): string {
    if (!s) return '–';
    const [d, t = ''] = s.split('T');
    const [y, m, day] = d.split('-').map(Number);
    const mon = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1];
    return `${pad(day)}-${mon}-${y}${t ? ' ' + t : ''}`;
  }
  hrs(h: number): string {
    const m = Math.round(h * 60);
    return `${pad(Math.floor(m / 60))}:${pad(m % 60)} hrs`;
  }
  remaining(o: JobOrder): number { return Math.max(0, o.estHours - o.elapsedHours); }
  money(n: number): string { return `INR ${n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`; }
  /** stroke offset for the progress ring (r=52) */
  ring(p: number): number { return 2 * Math.PI * 52 * (1 - p / 100); }
  readonly ringLen = 2 * Math.PI * 52;
  stepState(o: JobOrder, i: number): 'done' | 'now' | 'todo' { return i < o.stage || o.stage === 4 ? 'done' : i === o.stage ? 'now' : 'todo'; }
  stepTime(o: JobOrder, i: number): string {
    const t = [o.createdAt, o.assignedAt, o.actualStart, '', o.actualEnd][i];
    return t ? this.fmt(t).slice(0, 6) + ' ' + t.slice(-5) : '';
  }
  statusClass(s: OrderStatus): string { return 'st--' + s.toLowerCase().replace(/\s+/g, '-'); }

  // ===== Create =====
  private blankDraft() {
    return { name: '', templateCode: '', assetCode: '', location: '', priority: 'Medium' as Priority, plannedStart: '', plannedEnd: '', assignedTo: '' };
  }

  templateOptions = ['JOB-TMP-001', 'JOB-TMP-002', 'JOB-TMP-003', 'JOB-TMP-004', 'JOB-TMP-005', 'JOB-TMP-006'];

  openCreate(): void {
    this.draft = this.blankDraft();
    this.showErrors = false;
    this.createOpen = true;
  }

  get draftInvalid(): boolean {
    const d = this.draft;
    return !d.name.trim() || !d.templateCode || !d.assetCode.trim() || !d.location.trim() || !d.plannedStart || !d.plannedEnd || d.plannedEnd < d.plannedStart;
  }

  createOrder(): void {
    this.showErrors = true;
    if (this.draftInvalid) return;
    const d = this.draft;
    const code = this.nextCode();
    this.orders = [mk({ ...d, code, progress: 0, status: 'Not Started', createdAt: this.nowLocal() }), ...this.orders];
    this.createOpen = false;
    this.openCode = code;
    this.showToast(`${code} created.`);
  }

  exportCsv(): void {
    const rows = this.selected.size ? this.siteOrders.filter((o) => this.selected.has(o.code)) : this.filtered;
    const head = ['Job Order No.', 'Job Name', 'Template', 'Asset', 'Location', 'Priority', 'Planned Start', 'Due Date', 'Progress %', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const csv = [head, ...rows.map((o) => [o.code, o.name, o.templateCode, o.assetCode, o.location, o.priority, o.plannedStart, o.plannedEnd, o.progress, o.status])]
      .map((r) => r.map(q).join(',')).join('\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'job-orders.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  toggleMenu(key: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === key ? '' : key; }

  @HostListener('document:click') closeMenus(): void { this.menuFor = ''; }
  @HostListener('document:keydown.escape') onEscape(): void { this.menuFor = ''; this.createOpen = false; }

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
