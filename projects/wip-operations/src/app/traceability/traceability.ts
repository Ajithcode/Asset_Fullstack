import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, catchError, forkJoin, of } from 'rxjs';
import { AuthService, DateScopeService, SiteScopeService } from 'shared-ui';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ArrowLeft,
  ArrowRight,
  Boxes,
  Calendar,
  Check,
  ChartColumn,
  CircleAlert,
  CircleCheck,
  CircleX,
  Clock,
  Cog,
  Copy,
  Download,
  Eye,
  FileText,
  LayoutGrid,
  Layers,
  List,
  Network,
  Package,
  Plus,
  Printer,
  RotateCcw,
  Search,
  ShieldCheck,
  Truck,
  User,
  X,
} from 'lucide-angular';
import { QualityCheck, Trace, TraceExceptionItem, TraceStatus, TraceType } from './trace.model';
import { wipJobSite } from '../shared/wip-site';
import { TraceCompleteness, TraceRow, TraceabilityApiService } from './traceability-api.service';

type Tab = 'overview' | 'lineage' | 'history' | 'forward' | 'backward' | 'quality' | 'documents';

/** Defaults until GET /api/trace-records/filter-options answers */
const TYPES: TraceType[] = ['Batch Trace', 'Lot Trace', 'Serial Trace', 'Material Trace'];
const PROCESSES = ['Assembly', 'Machining', 'Casting', 'Fabrication'];
const STATUSES: TraceStatus[] = ['Complete', 'Partial', 'Exception'];


const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');
const RANGES = [{ label: 'Last 7 Days', days: 7 }, { label: 'Last 30 Days', days: 30 }, { label: 'Last 90 Days', days: 90 }, { label: 'All Time', days: 0 }];

@Component({
  selector: 'app-traceability',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './traceability.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './traceability.css', '../shared/wip-purple-theme.css'],
})
export class Traceability implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = {
    ArrowLeft, ArrowRight, Boxes, Calendar, Check, ChartColumn, CircleAlert, CircleCheck, CircleX, Clock, Cog, Copy, Download, Eye, FileText, LayoutGrid, Layers, List, Network,
    Package, Plus, Printer, RotateCcw, Search, ShieldCheck, Truck, User, X,
  };

  private readonly api = inject(TraceabilityApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  types = TYPES;
  processes = PROCESSES;
  statuses = STATUSES;
  readonly ranges = RANGES;
  readonly detailTabs: { key: Tab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'lineage', label: 'Lineage & BOM' }, { key: 'history', label: 'Production History' },
    { key: 'forward', label: 'Forward Traceability' }, { key: 'backward', label: 'Backward Traceability' }, { key: 'quality', label: 'Quality & Inspection' },
    { key: 'documents', label: 'Compliance & Documents' },
  ];
  readonly flowIcons = [Truck, Cog, ChartColumn, ShieldCheck, Package];

  /** Header figures from GET /api/trace-records/summary */
  summary = { batches: 0, traceable: 0, traceablePct: 0, exceptions: 0, lineage: 0 };

  /** Trace records from GET /api/trace-records */
  traces: TraceRow[] = [];
  /** Open trace with its forward / backward links (GET /{id}/lineage) */
  private detail: TraceRow | null = null;
  loading = true;
  error = '';
  busy = false;

  search = '';
  fType = '';
  fProduct = '';
  fBatch = '';
  fRange = 30;
  view: 'list' | 'grid' = 'list';
  selected = new Set<string>();
  menuFor = '';

  openId: string | null = null;
  tab: Tab = 'overview';

  dialogOpen = false;
  showErrors = false;
  form = this.blank();
  /** Trace being edited in the dialog (PUT /{id}); null = new trace */
  editUid: string | null = null;
  /** Next trace id from GET /next-id, shown in the New Trace dialog */
  nextId = '';

  /** GET /api/traceability/completeness (null until loaded) */
  completeness: TraceCompleteness | null = null;

  /** Detail forms: quality check, dispatch, exception resolution */
  qcForm = { name: '', result: 'Pass' as QualityCheck['result'], remarks: '' };
  dispatchForm = { ref: '', name: '', qty: null as number | null };
  resolveFor: number | null = null;
  resolution = '';

  /** Split / merge of WIP items (POST /api/traceability/split | merge) */
  wipDialog: 'split' | 'merge' | null = null;
  splitForm = { item: '', reason: '', children: [this.blankChild(), this.blankChild()] };
  mergeForm = { items: '', serialNo: '', batchNo: '', barcode: '', reason: '' };

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => {
        if (o.traceTypes?.length) this.types = o.traceTypes;
        if (o.processes?.length) this.processes = o.processes;
        if (o.statuses?.length) this.statuses = o.statuses;
      },
      error: () => undefined,
    });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the trace records and the header figures. */
  load(): void {
    this.loading = true;
    this.error = '';
    forkJoin({ traces: this.api.list(), summary: this.api.summary() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ traces, summary }) => {
          this.traces = traces;
          this.loadCompleteness();
          this.summary = {
            batches: summary.batches ?? 0, traceable: summary.traceable ?? 0, traceablePct: summary.traceablePercent ?? 0,
            exceptions: summary.exceptions ?? 0, lineage: summary.lineageCapture ?? 0,
          };
          this.loading = false;
          if (this.openId) this.loadDetail(this.openId);
        },
        error: (err) => {
          this.error = this.auth.errorMessage(err, 'Could not load trace records. Check that the WIP service is running.');
          this.loading = false;
        },
      });
  }

  /** GET /api/traceability/completeness (its own error does not block the list). */
  private loadCompleteness(): void {
    this.api.completeness().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (c) => (this.completeness = c),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the traceability completeness.'), true),
    });
  }

  private loadDetail(id: string): void {
    const row = this.traces.find((t) => t.id === id);
    if (!row) return;
    this.api.lineage(row.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (d) => {
        if (this.openId === id) this.detail = d;
      },
      error: (err) => this.showToast(this.auth.errorMessage(err, `Could not load the lineage of ${id}.`), true),
    });
  }

  /** Runs a write, then reloads the list (and the open trace). */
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

  private uidOf(t: Trace): string {
    return this.traces.find((x) => x.id === t.id)?.uid ?? '';
  }

  // ===== Filtering =====

  get products(): string[] { return [...new Set(this.traces.map((t) => t.product))].sort(); }
  get batches(): string[] { return [...new Set(this.traces.map((t) => t.batch))].sort(); }

  /** Date range chosen in the header: trace records created in it (both this and the page's own range apply). */
  private readonly dateScope = inject(DateScopeService);

  get filtered(): Trace[] {
    const q = this.search.trim().toLowerCase();
    const cutoff = this.fRange ? Date.now() - this.fRange * 86_400_000 : 0;
    return this.traces.filter(
      (t) =>
        (!t.createdOn || this.dateScope.matches(t.createdOn)) && (!wipJobSite(t.job) || this.siteScope.matches(wipJobSite(t.job))) &&
        (!this.fType || t.type === this.fType) && (!this.fProduct || t.product === this.fProduct) && (!this.fBatch || t.batch === this.fBatch) &&
        (!cutoff || new Date(t.createdOn).getTime() >= cutoff) && (!q || `${t.id} ${t.batch} ${t.serial} ${t.product} ${t.job}`.toLowerCase().includes(q)),
    );
  }

  resetFilters(): void {
    this.search = this.fType = this.fProduct = this.fBatch = '';
    this.fRange = 30;
  }

  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((t) => this.selected.has(t.id)); }
  toggleAll(on: boolean): void { this.filtered.forEach((t) => (on ? this.selected.add(t.id) : this.selected.delete(t.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  // ===== Detail =====

  get open(): Trace | null {
    const row = this.traces.find((t) => t.id === this.openId) ?? null;
    return row && this.detail?.id === row.id ? this.detail : row;
  }

  view_(t: Trace, tab: Tab = 'overview'): void {
    if (this.openId !== t.id) this.detail = null;
    this.openId = t.id;
    this.tab = tab;
    this.menuFor = '';
    this.loadDetail(t.id);
    setTimeout(() => document.getElementById('tr-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; }

  coverageChecks(t: Trace): { label: string; ok: boolean }[] {
    return [
      { label: 'Materials Traced', ok: t.coverage.materials }, { label: 'Process Traced', ok: t.coverage.process }, { label: 'Quality Traced', ok: t.coverage.quality },
      { label: 'Output Traced', ok: t.coverage.output }, { label: 'Documents Linked', ok: t.coverage.documents },
    ];
  }
  coveragePct(t: Trace): number {
    const c = this.coverageChecks(t);
    return Math.round((c.filter((x) => x.ok).length / c.length) * 100);
  }

  /** Coverage ring (r=52). */
  readonly ringLen = 2 * Math.PI * 52;
  ring(p: number): number { return this.ringLen * (1 - p / 100); }

  // ===== Display helpers =====

  statusClass(s: TraceStatus): string { return 'ts--' + (s ?? '').toLowerCase(); }
  statusIcon(s: TraceStatus) { return s === 'Complete' ? CircleCheck : CircleAlert; }
  fmt(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${MONTHS[m - 1]}-${y}${s.length > 10 ? ' ' + s.slice(11, 16) : ''}`;
  }
  qty(t: Trace): string { return `${t.qty.toLocaleString('en-US')} ${t.unit}`; }
  resultClass(r: string): string { return r === 'Pass' ? 'ts--complete' : r === 'Fail' ? 'ts--exception' : 'ts--partial'; }

  // ===== Actions =====

  /** PATCH /{id}/status (an Exception is logged with a reason). */
  setStatus(t: Trace, s: TraceStatus): void {
    this.menuFor = '';
    this.run(this.api.setStatus(this.uidOf(t), s, s === 'Exception' ? 'Marked as Exception from the Traceability screen.' : undefined), `${t.id} marked as ${s}.`);
  }

  /** POST /{id}/duplicate */
  clone(t: Trace): void {
    this.run(this.api.duplicate(this.uidOf(t)), `Copy of ${t.id} created.`);
  }

  print(): void { window.print(); }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  private blank() {
    return { type: (this.types?.[0] ?? TYPES[0]) as TraceType, batch: '', product: '', job: '', process: this.processes?.[0] ?? PROCESSES[0], qty: 0 };
  }

  openDialog(): void {
    this.form = this.blank();
    this.editUid = null;
    this.nextId = '';
    this.showErrors = false;
    this.dialogOpen = true;
    this.api.nextId().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (id) => (this.nextId = id),
      error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not get the next trace id.'), true),
    });
  }

  /** Opens the dialog on an existing trace (saved with PUT /{id}). */
  editTrace(t: Trace): void {
    this.menuFor = '';
    this.form = { type: t.type, batch: t.batch, product: t.product, job: t.job, process: t.process, qty: t.qty };
    this.editUid = this.uidOf(t);
    this.nextId = t.id;
    this.showErrors = false;
    this.dialogOpen = true;
  }

  /** DELETE /{id} */
  deleteTrace(t: Trace): void {
    this.menuFor = '';
    if (!confirm(`Delete trace ${t.id}?`)) return;
    this.run(this.api.remove(this.uidOf(t)), `${t.id} deleted.`, () => {
      if (this.openId === t.id) this.openId = null;
    });
  }

  saveTrace(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.batch.trim() || !f.product.trim() || !f.job.trim() || f.qty <= 0) return;
    const body = { traceType: f.type, batchNo: f.batch.trim().toUpperCase(), product: f.product.trim(), jobOrderNo: f.job.trim().toUpperCase(), process: f.process || undefined, quantity: f.qty };
    if (this.editUid) {
      this.run(this.api.update(this.editUid, body), `Trace ${this.nextId} updated.`, () => (this.dialogOpen = false));
      return;
    }
    this.run(this.api.create(body), `Trace for ${body.batchNo} created.`, () => (this.dialogOpen = false));
  }

  /** Without a trace: GET /export (the server's CSV of the register). With one: that trace's row. */
  exportCsv(t?: Trace): void {
    if (!t) {
      this.api.exportCsv().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (blob) => {
          const a = document.createElement('a');
          a.href = URL.createObjectURL(blob);
          a.download = 'traces.csv';
          a.click();
          URL.revokeObjectURL(a.href);
        },
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not export the trace records.'), true),
      });
      return;
    }
    const list = [t];
    const head = ['Trace ID', 'Type', 'Batch / Lot No.', 'Product', 'Job Order', 'Process', 'Quantity', 'Status', 'Created On'];
    const rows = list.map((x) => [x.id, x.type, x.batch, x.product, x.job, x.process, this.qty(x), x.status, x.createdOn]);
    const csv = [head, ...rows].map((r) => r.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = t ? `${t.id}.csv` : 'traces.csv';
    a.click();
    URL.revokeObjectURL(a.href);
  }

  // ===== Detail commands =====

  /** Tooltip of the gaps figure: the first records that break completeness. */
  gapsTitle(c: TraceCompleteness): string {
    return c.exceptions.slice(0, 10).map((x) => `${x.serialNo || x.wipItemId || x.jobOrderId}: ${x.reason}`).join('\n');
  }

  /** POST /{id}/quality-checks */
  addQualityCheck(t: Trace): void {
    const f = this.qcForm;
    if (!f.name.trim()) { this.showToast('Enter the inspection name.', true); return; }
    this.run(this.api.addQualityCheck(this.uidOf(t), { name: f.name.trim(), result: f.result, remarks: f.remarks.trim() || null }), `Quality check "${f.name.trim()}" recorded.`,
      () => (this.qcForm = { name: '', result: 'Pass', remarks: '' }));
  }

  /** Media upload + POST /{id}/documents */
  uploadDocument(t: Trace, input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.run(this.api.addDocument(this.uidOf(t), file), `${file.name} attached to ${t.id}.`);
  }

  /** DELETE /{id}/documents/{documentId} */
  deleteDocument(t: Trace, d: { id?: string; name: string }): void {
    if (!confirm(`Remove ${d.name} from ${t.id}?`)) return;
    this.run(this.api.deleteDocument(this.uidOf(t), d.id || d.name), `${d.name} removed.`);
  }

  openDocument(d: { url?: string | null }): void {
    if (d.url) window.open(d.url, '_blank', 'noopener');
  }

  /** POST /{id}/exceptions/{sequence}/resolve */
  resolveException(t: Trace, e: TraceExceptionItem): void {
    if (!this.resolution.trim()) { this.showToast('Say how it was resolved.', true); return; }
    this.run(this.api.resolveException(this.uidOf(t), e.sequence, this.resolution.trim()), `Exception #${e.sequence} resolved.`, () => {
      this.resolveFor = null;
      this.resolution = '';
    });
  }

  /** POST /{id}/dispatches */
  addDispatch(t: Trace): void {
    const f = this.dispatchForm;
    if (!f.ref.trim()) { this.showToast('Enter the dispatch reference.', true); return; }
    this.run(this.api.addDispatch(this.uidOf(t), { ref: f.ref.trim(), name: f.name.trim() || null, qty: f.qty }), `Dispatch ${f.ref.trim()} recorded.`,
      () => (this.dispatchForm = { ref: '', name: '', qty: null }));
  }

  // ===== Split / merge WIP items =====

  private blankChild() { return { serialNo: '', batchNo: '', quantity: 0, barcode: '' }; }

  openWipDialog(kind: 'split' | 'merge'): void {
    this.splitForm = { item: '', reason: '', children: [this.blankChild(), this.blankChild()] };
    this.mergeForm = { items: '', serialNo: '', batchNo: '', barcode: '', reason: '' };
    this.wipDialog = kind;
  }

  addSplitChild(): void { this.splitForm.children.push(this.blankChild()); }
  removeSplitChild(i: number): void { if (this.splitForm.children.length > 2) this.splitForm.children.splice(i, 1); }

  /** POST /api/traceability/split */
  saveSplit(): void {
    const f = this.splitForm;
    const body = {
      item: f.item.trim(),
      children: f.children.map((c) => ({ serialNo: c.serialNo.trim() || null, batchNo: c.batchNo.trim() || null, quantity: Number(c.quantity) || 0, barcode: c.barcode.trim() || null })),
      reason: f.reason.trim() || null,
    };
    this.run(this.api.split(body), `${body.item} split into ${body.children.length} items.`, () => (this.wipDialog = null));
  }

  /** POST /api/traceability/merge */
  saveMerge(): void {
    const f = this.mergeForm;
    const items = f.items.split(/[\s,]+/).map((x) => x.trim()).filter(Boolean);
    const body = { items, serialNo: f.serialNo.trim() || null, batchNo: f.batchNo.trim() || null, barcode: f.barcode.trim() || null, reason: f.reason.trim() || null };
    this.run(this.api.merge(body), `${items.length} items merged.`, () => (this.wipDialog = null));
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialogOpen = false; this.wipDialog = null; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
