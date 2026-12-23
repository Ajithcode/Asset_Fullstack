import { Component, HostListener, OnDestroy, inject } from '@angular/core';
import { DateScopeService, SiteScopeService } from 'shared-ui';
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
import { Trace, TraceStatus, TraceType } from './trace.model';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type Tab = 'overview' | 'lineage' | 'history' | 'forward' | 'backward' | 'quality' | 'documents';

const TYPES: TraceType[] = ['Batch Trace', 'Serial Trace', 'Material Trace'];
const PROCESSES = ['Assembly', 'Machining', 'Casting', 'Fabrication'];
const STATUSES: TraceStatus[] = ['Complete', 'Partial', 'Exception'];

/** A new trace: generic flow stages; BOM, events, documents and links come from the traceability API. */
function build(p: Pick<Trace, 'id' | 'batch' | 'product' | 'job' | 'process' | 'qty' | 'status' | 'createdOn'> & Partial<Trace>): Trace {
  return {
    type: 'Batch Trace', unit: 'Units', productionDate: p.createdOn.slice(0, 10), serial: '–', createdBy: '',
    flow: [
      { label: 'Raw Material', sub: '(Intake)', done: false }, { label: 'Sub-Assembly', sub: '', done: false }, { label: 'Assembly', sub: `(${p.product})`, done: false },
      { label: 'Quality Inspection', sub: '', done: false }, { label: 'Final Output', sub: `(${p.batch})`, done: false },
    ],
    bom: [], events: [], docs: [], backward: [], forward: [], quality: [],
    coverage: { materials: false, process: false, quality: false, output: false, documents: false },
    ...p,
  };
}

/** Traces; empty until the traceability API is connected. */
const TRACES: Trace[] = [];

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

  readonly types = TYPES;
  readonly processes = PROCESSES;
  readonly statuses = STATUSES;
  readonly ranges = RANGES;
  readonly detailTabs: { key: Tab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'lineage', label: 'Lineage & BOM' }, { key: 'history', label: 'Production History' },
    { key: 'forward', label: 'Forward Traceability' }, { key: 'backward', label: 'Backward Traceability' }, { key: 'quality', label: 'Quality & Inspection' },
    { key: 'documents', label: 'Compliance & Documents' },
  ];
  readonly flowIcons = [Truck, Cog, ChartColumn, ShieldCheck, Package];

  /** Header figures, counted from the loaded traces. */
  get summary() {
    const batches = this.traces.length;
    const traceable = this.traces.filter((t) => t.status === 'Complete').length;
    const exceptions = this.traces.filter((t) => t.status === 'Exception').length;
    const lineage = this.traces.filter((t) => t.coverage.materials && t.coverage.process).length;
    const pct = (n: number) => (batches ? Math.round((n / batches) * 1000) / 10 : 0);
    return { batches, traceable, traceablePct: pct(traceable), exceptions, lineage: pct(lineage) };
  }

  traces: Trace[] = TRACES;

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

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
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
        this.dateScope.matches(t.createdOn) && this.siteScope.matches(wipJobSite(t.job)) &&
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

  get open(): Trace | null { return this.traces.find((t) => t.id === this.openId) ?? null; }

  view_(t: Trace, tab: Tab = 'overview'): void {
    this.openId = t.id;
    this.tab = tab;
    this.menuFor = '';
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

  statusClass(s: TraceStatus): string { return 'ts--' + s.toLowerCase(); }
  statusIcon(s: TraceStatus) { return s === 'Complete' ? CircleCheck : CircleAlert; }
  fmt(s: string): string {
    if (!s) return '–';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${MONTHS[m - 1]}-${y}${s.length > 10 ? ' ' + s.slice(11, 16) : ''}`;
  }
  qty(t: Trace): string { return `${t.qty.toLocaleString('en-US')} ${t.unit}`; }
  resultClass(r: string): string { return r === 'Pass' ? 'ts--complete' : r === 'Fail' ? 'ts--exception' : 'ts--partial'; }

  // ===== Actions =====

  setStatus(t: Trace, s: TraceStatus): void {
    t.status = s;
    this.menuFor = '';
    this.showToast(`${t.id} marked as ${s}.`);
  }

  clone(t: Trace): void {
    const copy: Trace = { ...structuredClone(t), id: this.nextId(), status: 'Partial', createdOn: this.nowStamp() };
    this.traces = [copy, ...this.traces];
    this.showToast(`${copy.id} created as a copy of ${t.id}.`);
    this.view_(copy);
  }

  print(): void { window.print(); }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  private nowStamp(): string {
    const d = new Date();
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  private nextId(): string {
    const n = Math.max(0, ...this.traces.map((t) => Number(t.id.split('-')[2]) || 0)) + 1;
    return `TRC-${new Date().getFullYear()}-${String(n).padStart(4, '0')}`;
  }

  private blank() {
    return { type: TYPES[0] as TraceType, batch: '', product: '', job: '', process: PROCESSES[0], qty: 0 };
  }

  openDialog(): void {
    this.form = this.blank();
    this.showErrors = false;
    this.dialogOpen = true;
  }

  saveTrace(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.batch.trim() || !f.product.trim() || !f.job.trim() || f.qty <= 0) return;
    const t = build({
      id: this.nextId(), type: f.type, batch: f.batch.trim().toUpperCase(), product: f.product.trim(), job: f.job.trim().toUpperCase(), process: f.process,
      qty: f.qty, status: 'Partial', createdOn: this.nowStamp(),
    });
    this.traces = [t, ...this.traces];
    this.dialogOpen = false;
    this.showToast(`${t.id} created.`);
    this.view_(t);
  }

  exportCsv(t?: Trace): void {
    const list = t ? [t] : this.filtered;
    const head = ['Trace ID', 'Type', 'Batch / Lot No.', 'Product', 'Job Order', 'Process', 'Quantity', 'Status', 'Created On'];
    const rows = list.map((x) => [x.id, x.type, x.batch, x.product, x.job, x.process, this.qty(x), x.status, x.createdOn]);
    const csv = [head, ...rows].map((r) => r.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = t ? `${t.id}.csv` : 'traces.csv';
    a.click();
    URL.revokeObjectURL(a.href);
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.dialogOpen = false; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
