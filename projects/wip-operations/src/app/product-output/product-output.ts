import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, catchError, forkJoin, of } from 'rxjs';
import { AuthService, DateScopeService, SiteScopeService } from 'shared-ui';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ChartColumn,
  Check,
  CircleCheck,
  CircleX,
  ClipboardList,
  Cog,
  Copy,
  Download,
  Eye,
  Hammer,
  LayoutGrid,
  List,
  Pencil,
  Plus,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  SlidersHorizontal,
  Target,
  User,
  Users,
  Wrench,
  X,
} from 'lucide-angular';
import { Production, ProductionStatus } from './production.model';
import { wipJobSite } from '../shared/wip-site';
import { OutputMetrics, OutputPosting, ProductOutputApiService, ProductionOutputsApiService, ProductionRow, RecordOutputInput } from './product-output-api.service';
import { localIso } from '../shared/wip-api.service';

type Tab = 'overview' | 'output' | 'material' | 'resource' | 'quality' | 'waste' | 'cost' | 'attachments' | 'history';
type Dialog = 'record' | 'reject' | 'adjust' | 'add' | 'post' | null;

/** Defaults until GET /api/production-records/filter-options answers */
const PROCESSES = ['Fabrication', 'Assembly', 'Machining', 'Casting'];
const STATUSES: ProductionStatus[] = ['Planned', 'In Progress', 'On Hold', 'At Risk', 'Completed', 'Cancelled'];
const PERIODS = ['Today', 'This Week', 'This Month', 'All Time'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');


@Component({
  selector: 'app-product-output',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './product-output.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './product-output.css', '../shared/wip-purple-theme.css'],
})
export class ProductOutput implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(ProductOutputApiService);
  private readonly outputsApi = inject(ProductionOutputsApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly icons = {
    ChartColumn, Check, CircleCheck, CircleX, ClipboardList, Cog, Copy, Download, Eye, Hammer, LayoutGrid, List, Pencil, Plus, RotateCcw, Search, Settings, ShieldCheck,
    SlidersHorizontal, Target, User, Users, Wrench, X,
  };

  processes = PROCESSES;
  lines: string[] = [];
  statuses: ProductionStatus[] = STATUSES;
  readonly periods = PERIODS;
  readonly detailTabs: { key: Tab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'output', label: 'Output Details' }, { key: 'material', label: 'Material Usage' }, { key: 'resource', label: 'Resource & Asset' },
    { key: 'quality', label: 'Quality & Inspection' }, { key: 'waste', label: 'Waste & Rejects' }, { key: 'cost', label: 'Cost & Efficiency' }, { key: 'attachments', label: 'Attachments' },
    { key: 'history', label: 'History' },
  ];

  /** Plant-wide figures for the header, from GET /api/production-records/summary */
  summary = { planned: 0, actual: 0, yield: 0, rejectRate: 0, oee: 0 };

  /** Production runs from GET /api/production-records */
  records: ProductionRow[] = [];
  /** Run shown in the detail panel, with its trend / materials / cost / history (GET /{id}/detail) */
  private detail: ProductionRow | null = null;
  loading = true;
  error = '';
  busy = false;

  search = '';
  fPeriod = 'This Week';
  fProcess = '';
  fProduct = '';
  fLine = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openId: string | null = null;
  tab: Tab = 'overview';

  dialog: Dialog = null;
  showErrors = false;
  qty = { good: 0, reject: 0, reason: '', planned: 0 };
  addForm = this.blankAdd();

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        if (o.processes?.length) this.processes = o.processes;
        this.lines = o.lines ?? [];
        if (o.statuses?.length) this.statuses = o.statuses as ProductionStatus[];
      },
      error: () => undefined,
    });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the runs and the header figures. */
  load(): void {
    this.loading = true;
    this.error = '';
    forkJoin({ list: this.api.list(), summary: this.api.summary() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ list, summary }) => {
          this.records = list;
          this.summary = { planned: summary.plannedOutput ?? 0, actual: summary.goodOutput ?? 0, yield: summary.yield ?? 0, rejectRate: summary.rejectRate ?? 0, oee: summary.oee ?? 0 };
          this.loading = false;
          if (this.openId) this.loadDetail(this.openId);
        },
        error: (err) => {
          this.error = this.auth.errorMessage(err, 'Could not load production records. Check that the WIP service is running.');
          this.loading = false;
        },
      });
  }

  private loadDetail(id: string): void {
    const row = this.records.find((r) => r.id === id);
    if (!row) return;
    this.api.detail(row.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (d) => {
        if (this.openId === id) this.detail = d;
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load ${id}.`), true),
    });
  }

  /** Runs a write, then reloads the list (and the open run). */
  private run(call: Observable<unknown>, message: string, after?: () => void): void {
    if (this.busy) return;
    this.busy = true;
    call
      .pipe(
        catchError((err) => {
          this.showToast(this.auth.errorMessage(err), true);
          return of(undefined);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((res) => {
        this.busy = false;
        if (res === undefined) return;
        after?.();
        this.showToast(message);
        this.load();
      });
  }

  // ===== Filtering =====

  get products(): string[] { return [...new Set(this.records.map((r) => r.product))].sort(); }

  /** Date range chosen in the header: production runs started in it. */
  private readonly dateScope = inject(DateScopeService);

  get filtered(): Production[] {
    const q = this.search.trim().toLowerCase();
    return this.records.filter(
      (r) =>
        (!r.start || this.dateScope.matches(r.start)) && (!wipJobSite(r.job) || this.siteScope.matches(wipJobSite(r.job))) &&
        (!this.fProcess || r.process === this.fProcess) && (!this.fProduct || r.product === this.fProduct) && (!this.fLine || r.line === this.fLine) && (!this.fStatus || r.status === this.fStatus) &&
        (!q || `${r.id} ${r.job} ${r.product}`.toLowerCase().includes(q)),
    );
  }

  resetFilters(): void {
    this.search = this.fProcess = this.fProduct = this.fLine = this.fStatus = '';
    this.fPeriod = 'This Week';
  }

  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((r) => this.selected.has(r.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((r) => (on ? this.selected.add(r.id) : this.selected.delete(r.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Figures =====

  yieldPct(r: Production): number { return r.planned ? Math.round((r.actual / r.planned) * 1000) / 10 : 0; }
  rejectPct(r: Production): number { return r.planned ? Math.round((r.rejects / r.planned) * 1000) / 10 : 0; }
  variance(r: Production): number { return r.actual - r.planned; }
  inspected(r: Production): number { return r.actual + r.rejects; }
  sharePct(n: number, of: number): number { return of ? Math.round((n / of) * 1000) / 10 : 0; }
  oeeTotal(r: Production): number { return Math.round((r.oee.availability * r.oee.performance * r.oee.quality) / 10000 * 10) / 10; }
  util(x: { planned: number; actual: number }): number { return x.planned ? Math.round((x.actual / x.planned) * 1000) / 10 : 0; }
  totalCost(r: Production): number { return r.cost.material + r.cost.labor + r.cost.overhead; }
  costPerUnit(r: Production): number { return r.actual ? Math.round(this.totalCost(r) / r.actual) : 0; }
  n(v: number): string { return v.toLocaleString('en-US'); }

  get open(): Production | null {
    const row = this.records.find((r) => r.id === this.openId) ?? null;
    return row && this.detail?.id === row.id ? this.detail : row;
  }

  // ===== Display helpers =====

  statusClass(s: ProductionStatus): string { return 'pst--' + (s ?? '').toLowerCase().replace(/\s+/g, '-'); }
  yieldClass(y: number): string { return y >= 90 ? 'yl--good' : y >= 80 ? 'yl--mid' : 'yl--low'; }
  utilClass(u: number): string { return u >= 90 ? 'yl--good' : 'yl--mid'; }
  processIcon(p: string) { return ({ Fabrication: Wrench, Assembly: Settings, Machining: ClipboardList, Casting: Hammer } as Record<string, typeof Wrench>)[p] ?? Cog; }
  fmtDate(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${MONTHS[m - 1]}-${y}`;
  }
  fmt(s: string): string { return s ? `${this.fmtDate(s)} ${s.slice(11, 16)}` : '–'; }
  short(s: string): string { return s ? `${pad(Number(s.slice(8, 10)))}-${MONTHS[Number(s.slice(5, 7)) - 1]} ${s.slice(11, 16)}` : '–'; }
  range(r: Production): string { return `${this.short(r.start)} – ${r.end ? this.short(r.end) : '– –'}`; }

  // ===== Charts =====

  /** Bar chart: y 0–3,000. */
  readonly chart = { x0: 44, x1: 300, y0: 8, y1: 118 };
  readonly yTicks = [0, 500, 1000, 1500, 2000, 2500, 3000];
  yOf(v: number): number { return this.chart.y1 - (v / 3000) * (this.chart.y1 - this.chart.y0); }
  groupX(i: number, count: number): number { return this.chart.x0 + ((i + 0.5) / count) * (this.chart.x1 - this.chart.x0); }

  /** Progress ring (r=52) */
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - Math.min(p, 100) / 100); }
  /** 270° gauges (r=30) */
  readonly gLen = 2 * Math.PI * 30;
  gaugeArc = this.gLen * 0.75;
  gaugeFill(p: number): number { return this.gaugeArc * (p / 100); }

  // ===== Actions =====

  view_(r: Production, tab: Tab = 'overview'): void {
    this.openId = r.id;
    this.detail = null;
    this.tab = tab;
    this.menuFor = '';
    this.loadDetail(r.id);
    this.loadJobOutputs(r);
    setTimeout(() => document.getElementById('po-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; }

  private uidOf(r: Production): string {
    return this.records.find((x) => x.id === r.id)?.uid ?? '';
  }

  jobIdOf(r: Production): string {
    return this.records.find((x) => x.id === r.id)?.jobId ?? '';
  }

  // ===== Job output postings and metrics (/api/production-outputs) =====
  readonly postingStatuses = ['Pending', 'Posted', 'Rejected'];
  outputs: OutputPosting[] | null = null;
  metrics: OutputMetrics | null = null;
  outputsError = '';
  postForm = this.blankPost();

  private blankPost() {
    return { good: 0, reject: 0, rework: 0, scrap: 0, firstPass: null as number | null, reasons: '', shift: '', machine: '', runTime: null as number | null, downtime: null as number | null, remarks: '', allowOverPlan: false, overPlanReason: '' };
  }

  /** Output postings and metrics of the run's job order. */
  private loadJobOutputs(r: Production): void {
    const jobId = this.jobIdOf(r);
    this.outputs = null;
    this.metrics = null;
    this.outputsError = '';
    if (!jobId) return;
    forkJoin({ list: this.outputsApi.list(jobId), metrics: this.outputsApi.metrics(jobId) })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ list, metrics }) => {
          if (this.openId !== r.id) return;
          this.outputs = list;
          this.metrics = metrics;
        },
        error: (err) => (this.outputsError = this.auth.errorMessage(err, `Could not load output postings for ${r.job}.`)),
      });
  }

  /** POST /api/production-outputs/jobs/{id} */
  savePostOutput(): void {
    const r = this.open;
    const f = this.postForm;
    this.showErrors = true;
    const nums = [f.good, f.reject, f.rework, f.scrap].map(Number);
    if (!r || nums.some((v) => !(v >= 0)) || nums.reduce((a, b) => a + b, 0) <= 0 || (f.allowOverPlan && !f.overPlanReason.trim())) return;
    const opt = (v: number | null) => (v === null || String(v) === '' ? null : Number(v));
    const cmd: RecordOutputInput = {
      stageNo: null, totalQuantity: null, goodQuantity: nums[0], rejectQuantity: nums[1], reworkQuantity: nums[2], scrapQuantity: nums[3], firstPassQuantity: opt(f.firstPass),
      rejectReasons: f.reasons.split(',').map((x) => x.trim()).filter(Boolean), machineId: f.machine.trim() || null, shift: f.shift.trim() || null, idealCycleTimeSeconds: null,
      plannedProductionMinutes: null, runTimeMinutes: opt(f.runTime), downtimeMinutes: opt(f.downtime), startTime: null, endTime: null, completedItemIds: null, scrappedItemIds: null,
      remarks: f.remarks.trim() || null, allowOverPlan: f.allowOverPlan || null, overPlanReason: f.allowOverPlan ? f.overPlanReason.trim() : null,
    };
    this.run(this.outputsApi.record(this.jobIdOf(r), cmd), `Output posted against ${r.job}.`, () => {
      this.dialog = null;
      this.loadJobOutputs(r);
    });
  }

  /** PATCH /api/production-outputs/{outputId}/posting */
  setOutputPosting(o: OutputPosting, status: string): void {
    const r = this.open;
    if (!r || this.busy || o.postingStatus === status) return;
    const message = window.prompt(`Note for marking ${o.productionNo} ${status} (optional):`);
    if (message === null) { this.loadJobOutputs(r); return; }
    this.run(this.outputsApi.setPosting(o.id, status, message.trim() || null), `${o.productionNo} marked ${status}.`, () => this.loadJobOutputs(r));
  }

  stamp(iso: string | null): string { return this.fmt(localIso(iso)); }
  pct(v: number | null): string { return v === null || v === undefined ? '–' : `${Math.round(v * 10) / 10}%`; }

  /** DELETE /{id}: Planned or Cancelled runs only. */
  remove(r: Production): void {
    this.menuFor = '';
    if (!window.confirm(`Delete ${r.id}?`)) return;
    this.run(this.api.remove(this.uidOf(r)), `${r.id} deleted.`, () => {
      this.selected.delete(r.id);
      if (this.openId === r.id) this.closeDetail();
    });
  }

  /** PATCH /{id}/status */
  setStatus(r: Production, s: ProductionStatus): void {
    this.menuFor = '';
    this.run(this.api.setStatus(this.uidOf(r), s), `${r.id} marked as ${s}.`);
  }

  openDialog(d: Dialog): void {
    const r = this.open;
    this.qty = { good: 0, reject: 0, reason: '', planned: r?.planned ?? 0 };
    this.addForm = this.blankAdd();
    this.postForm = this.blankPost();
    this.showErrors = false;
    this.dialog = d;
    if (d === 'add') {
      this.nextNo = '';
      this.api.nextNo().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (no) => (this.nextNo = no),
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the next production number.'), true),
      });
    }
  }

  /** Number the new run will get (GET /next-no). */
  nextNo = '';

  saveRecordOutput(): void {
    const r = this.open;
    this.showErrors = true;
    if (!r || this.qty.good < 0 || this.qty.reject < 0 || this.qty.good + this.qty.reject <= 0) return;
    this.run(this.api.recordOutput(this.uidOf(r), this.qty.good, this.qty.reject), `Output recorded for ${r.id}.`, () => (this.dialog = null));
  }

  saveReject(): void {
    const r = this.open;
    this.showErrors = true;
    if (!r || this.qty.reject <= 0 || !this.qty.reason.trim()) return;
    const qty = this.qty.reject;
    this.run(this.api.logRejects(this.uidOf(r), qty, this.qty.reason.trim()), `${qty} rejected units logged for ${r.id}.`, () => (this.dialog = null));
  }

  saveAdjust(): void {
    const r = this.open;
    this.showErrors = true;
    if (!r || this.qty.planned <= 0) return;
    this.run(this.api.update(this.uidOf(r), { plannedQty: this.qty.planned }), `Planned quantity for ${r.id} updated.`, () => (this.dialog = null));
  }

  closeProduction(r: Production): void {
    if (r.status === 'Completed') return;
    this.run(this.api.setStatus(this.uidOf(r), 'Completed'), `${r.id} closed.`);
  }

  clone(r: Production): void {
    this.menuFor = '';
    this.run(
      this.api.create({ jobOrderNo: r.job, product: r.product, process: r.process || undefined, line: r.line || undefined, plannedQty: r.planned, unit: r.unit, owner: r.owner || undefined }),
      `Copy of ${r.id} created.`,
    );
  }

  private blankAdd() {
    return { job: '', product: '', process: this.processes?.[0] ?? PROCESSES[0], line: this.lines?.[0] ?? '', planned: 0, owner: '' };
  }

  saveAdd(): void {
    const f = this.addForm;
    this.showErrors = true;
    if (!f.job.trim() || !f.product.trim() || f.planned <= 0) return;
    const body = { jobOrderNo: f.job.trim().toUpperCase(), product: f.product.trim(), process: f.process || undefined, line: f.line || undefined, plannedQty: f.planned, owner: f.owner.trim() || undefined };
    this.run(this.api.create(body), `Production run for ${body.jobOrderNo} added.`, () => (this.dialog = null));
  }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  /** Server CSV (GET /export) with the filters on screen. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    const filter = { search: this.search.trim(), process: this.fProcess, product: this.fProduct, line: this.fLine, status: this.fStatus };
    this.api.exportCsv(filter).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (blob) => {
        this.busy = false;
        const d = new Date();
        const a = document.createElement('a');
        a.href = URL.createObjectURL(blob);
        a.download = `production-output-${d.getFullYear()}${pad(d.getMonth() + 1)}${pad(d.getDate())}.csv`;
        a.click();
        URL.revokeObjectURL(a.href);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not export production records.'), true);
      },
    });
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialog = null; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
