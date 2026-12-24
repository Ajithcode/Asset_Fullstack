import { Component, DestroyRef, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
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
import { AuthService, DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { JobOrder, OrderStatus, Priority } from './job-order.model';
import { ApiJobOrder, JobOrderSummary, JobOrdersApiService } from './job-orders-api.service';
import { JobTemplatesApiService } from '../job-templates/job-templates-api.service';

type DetailTab = 'overview' | 'tasks' | 'resources' | 'materials' | 'progress' | 'issues' | 'permits' | 'attachments' | 'costs' | 'history';

const pad = (n: number) => String(n).padStart(2, '0');

@Component({
  selector: 'app-job-orders',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './job-orders.html',
  styleUrls: ['../job-templates/job-master.css', './job-order-page.css', '../shared/wip-purple-theme.css'],
})
export class JobOrders implements OnDestroy {
  private readonly api = inject(JobOrdersApiService);
  private readonly templatesApi = inject(JobTemplatesApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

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
  readonly statuses: OrderStatus[] = ['Not Started', 'In Progress', 'On Hold', 'Completed', 'Cancelled', 'Overdue'];
  readonly priorities: Priority[] = ['Low', 'Medium', 'High', 'Critical'];
  // Defaults, merged with the values in use from GET /api/job-orders/filter-options
  operationTypes = ['Setup', 'Operation', 'Changeover', 'Material Handling', 'Inspection'];
  categories = ['Production', 'Logistics', 'Quality', 'Maintenance', 'Service'];

  /** Orders from GET /api/job-orders */
  orders: ApiJobOrder[] = [];
  /** Status cards from GET /api/job-orders/summary */
  private counts: JobOrderSummary | null = null;
  /** Active templates (GET /api/job-masters?status=Active) for the New Job Order dialog */
  templateOptions: { id: string; label: string }[] = [];
  loading = true;
  error = '';
  busy = false;

  search = '';
  fStatus = '';
  fOperation = '';
  fCategory = '';
  fFrom = '';
  fTo = '';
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

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        this.operationTypes = [...new Set([...this.operationTypes, ...(o.operationTypes ?? [])])];
        this.categories = [...new Set([...this.categories, ...(o.categories ?? [])])];
      },
      error: () => undefined,
    });
    this.load();
  }

  /** Loads the orders and the status cards. */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (rows) => {
        this.orders = rows;
        this.loading = false;
      },
      error: (err) => {
        this.orders = [];
        this.error = this.auth.errorMessage(err, 'Could not load job orders. Check that the WIP service is running.');
        this.loading = false;
      },
    });
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (c) => (this.counts = c), error: () => (this.counts = null) });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Counts =====
  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteOrders(): ApiJobOrder[] {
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

  get total(): number { return this.counts?.total ?? this.siteOrders.length; }
  countOf(s: OrderStatus): number {
    const c = this.counts;
    if (c) {
      const byStatus: Record<OrderStatus, number> = {
        'Not Started': c.notStarted, 'In Progress': c.inProgress, 'On Hold': c.onHold, Completed: c.completed, Cancelled: c.cancelled, Overdue: c.overdue,
      };
      return byStatus[s] ?? 0;
    }
    return this.siteOrders.filter((o) => o.status === s).length;
  }

  // ===== Filtering =====
  get filtered(): ApiJobOrder[] {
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
    this.fFrom = '';
    this.fTo = '';
  }

  get allSelected(): boolean {
    const rows = this.filtered;
    return rows.length > 0 && rows.every((o) => this.selected.has(o.code));
  }
  toggleAll(on: boolean): void { this.filtered.forEach((o) => (on ? this.selected.add(o.code) : this.selected.delete(o.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  get open(): ApiJobOrder | undefined {
    return this.orders.find((o) => o.code === this.openCode);
  }

  /** Opens the detail and fills it from GET /api/job-orders/{id} (tasks, actuals, remarks). */
  view_(o: ApiJobOrder): void {
    this.openCode = o.code;
    this.tab = 'overview';
    this.api.get(o.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (full) => (this.orders = this.orders.map((x) => (x.id === full.id ? full : x))),
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load ${o.code}.`), true),
    });
    setTimeout(() => document.getElementById('jo-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; }

  /** PATCH /api/job-orders/{id}/status. Overdue is not a status: the API flags it when the due date passes. */
  setStatus(o: ApiJobOrder, status: OrderStatus): void {
    this.menuFor = '';
    if (status === 'Overdue') {
      this.showToast('Overdue is set automatically once an open job passes its due date.', true);
      return;
    }
    this.run(this.api.setStatus(o.id, status), `${o.code} is now ${status}.`, `Could not change the status of ${o.code}.`, o);
  }

  /** PATCH /api/job-orders/{id}/progress */
  updateProgress(o: ApiJobOrder): void {
    const v = prompt('Overall progress (0-100%)', String(o.progress));
    if (v === null) return;
    const n = Math.max(0, Math.min(100, Math.round(Number(v))));
    if (Number.isNaN(n)) return;
    this.run(this.api.setProgress(o.id, n), `Progress of ${o.code} updated to ${n}%.`, `Could not update the progress of ${o.code}.`, o);
  }

  /** POST /api/job-orders/{id}/duplicate: a Not Started copy with a new JO number. */
  duplicate(o: ApiJobOrder): void {
    if (this.busy) return;
    this.busy = true;
    this.api.duplicate(o.id, `${o.name} (Copy)`).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (copy) => {
        this.busy = false;
        this.showToast(`${copy.code} created from ${o.code}.`);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not duplicate ${o.code}.`), true);
      },
    });
  }

  /** Runs a write, then reloads the list (and the open detail). */
  private run(call: ReturnType<JobOrdersApiService['setStatus']>, ok: string, fail: string, o: ApiJobOrder): void {
    if (this.busy) return;
    this.busy = true;
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.showToast(ok);
        this.load();
        if (this.openCode === o.code) this.view_(o);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, fail), true);
      },
    });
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
  statusClass(s: OrderStatus | string): string { return 'st--' + s.toLowerCase().replace(/\s+/g, '-'); }

  // ===== Create =====
  private blankDraft() {
    return { name: '', templateId: '', assetCode: '', location: '', priority: 'Medium' as Priority, plannedStart: '', plannedEnd: '', assignedTo: '' };
  }

  /** Opens the dialog and loads the Active templates a job order can be raised from. */
  openCreate(): void {
    this.draft = this.blankDraft();
    this.showErrors = false;
    this.createOpen = true;
    this.templatesApi.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (rows) => (this.templateOptions = rows.filter((t) => t.status === 'Active').map((t) => ({ id: t.id, label: `${t.code} – ${t.name}` }))),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the job templates.'), true),
    });
  }

  get draftInvalid(): boolean {
    const d = this.draft;
    return !d.name.trim() || !d.templateId || !d.assetCode.trim() || !d.location.trim() || !d.plannedStart || !d.plannedEnd || d.plannedEnd < d.plannedStart;
  }

  /** POST /api/job-orders: the API assigns the JO number and copies the template's tasks, resources and materials. */
  createOrder(): void {
    this.showErrors = true;
    if (this.draftInvalid || this.busy) return;
    this.busy = true;
    this.api.create(this.draft).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        this.busy = false;
        this.createOpen = false;
        this.showToast(`${created.code} created.`);
        this.load();
        this.openCode = created.code;
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not create the job order.'), true);
      },
    });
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

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
