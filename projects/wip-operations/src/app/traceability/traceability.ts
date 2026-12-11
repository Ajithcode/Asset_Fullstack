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
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type Tab = 'overview' | 'lineage' | 'history' | 'forward' | 'backward' | 'quality' | 'documents';

const TYPES: TraceType[] = ['Batch Trace', 'Serial Trace', 'Material Trace'];
const PROCESSES = ['Assembly', 'Machining', 'Casting', 'Fabrication'];
const STATUSES: TraceStatus[] = ['Complete', 'Partial', 'Exception'];

function build(p: Pick<Trace, 'id' | 'batch' | 'product' | 'job' | 'process' | 'qty' | 'status' | 'createdOn'> & Partial<Trace>): Trace {
  const day = p.createdOn.slice(0, 10);
  const done = p.status === 'Complete';
  return {
    type: 'Batch Trace', unit: 'Units', productionDate: day, serial: '–', createdBy: 'Vikram Joshi',
    flow: [
      { label: 'Raw Material', sub: '(Intake)', done: true }, { label: 'Sub-Assembly', sub: '(Filter & Housing)', done: true },
      { label: 'Assembly', sub: `(${p.product})`, done: p.status !== 'Exception' }, { label: 'Quality Inspection', sub: '', done: done },
      { label: 'Final Output', sub: `(${p.batch})`, done: done },
    ],
    bom: [
      { material: 'Filter Media', lot: 'FM-1126', qty: p.qty, uom: 'pcs' }, { material: 'Housing (Plastic)', lot: 'HP-5578', qty: p.qty, uom: 'pcs' },
      { material: 'Seal (Rubber)', lot: 'SR-8891', qty: p.qty, uom: 'pcs' }, { material: 'Fastener Set', lot: 'FS-3320', qty: p.qty, uom: 'set' },
    ],
    events: [
      { stage: 'Material Issue', at: `${day}T08:00`, by: 'AK' }, { stage: 'Sub-Assembly', at: `${day}T10:15`, by: 'VK' },
      { stage: 'Final Assembly', at: `${day}T12:40`, by: 'VK' }, { stage: 'Quality Inspection', at: `${day}T13:30`, by: 'QA' }, { stage: 'Batch Release', at: `${day}T14:20`, by: 'QA' },
    ],
    docs: [{ name: `BOM – ${p.product}.pdf` }, { name: `Inspection Report – ${p.batch}.pdf` }, { name: `Process Sheet – ${p.process}.pdf` }, { name: `Release Note – ${p.batch}.pdf` }],
    backward: [
      { ref: 'FM-1126', name: 'Filter Media', detail: 'Supplier lot received 08-Nov-2026' }, { ref: 'HP-5578', name: 'Housing (Plastic)', detail: 'Molded in-house, Line 2' },
      { ref: 'SR-8891', name: 'Seal (Rubber)', detail: 'Supplier lot received 05-Nov-2026' },
    ],
    forward: [
      { ref: 'SHP-2201', name: 'Shipment to Distribution Hub', detail: 'Dispatched with 1,200 units' }, { ref: 'ASM-0417', name: 'Downstream Assembly', detail: 'Used in 3 assemblies' },
    ],
    quality: [
      { name: 'Dimensional Check', result: done ? 'Pass' : 'Pending', at: `${day}T13:30`, by: 'QA' }, { name: 'Leak Test', result: p.status === 'Exception' ? 'Fail' : done ? 'Pass' : 'Pending', at: `${day}T13:50`, by: 'QA' },
      { name: 'Visual Inspection', result: done ? 'Pass' : 'Pending', at: `${day}T14:05`, by: 'QA' },
    ],
    coverage: { materials: true, process: p.status !== 'Exception', quality: done, output: done, documents: p.status !== 'Exception' },
    ...p,
  };
}

/** Demo traces, kept in memory until the traceability API is wired up. */
const TRACES: Trace[] = mockOnly(() => [
  build({ id: 'TRC-2026-0058', batch: 'BATCH-0148', product: 'Air Filter Unit', job: 'JO-000783', process: 'Assembly', qty: 2340, status: 'Complete', createdOn: rd('2026-11-11T14:20'), serial: 'AFU-280001 – AFU-282340' }),
  build({ id: 'TRC-2026-0057', batch: 'BATCH-0147', product: 'Conveyor Roller', job: 'JO-000782', process: 'Machining', qty: 1982, status: 'Complete', createdOn: rd('2026-11-10T17:10'), type: 'Serial Trace', serial: 'CRL-150001 – CRL-151982', createdBy: 'Meera Iyer' }),
  build({ id: 'TRC-2026-0056', batch: 'BATCH-0146', product: 'Pump Housing', job: 'JO-000781', process: 'Casting', qty: 2610, status: 'Partial', createdOn: rd('2026-11-09T16:05'), serial: 'PMH-410001 – PMH-412610', createdBy: 'Ravi Menon' }),
  build({ id: 'TRC-2026-0055', batch: 'BATCH-0145', product: 'Valve Body', job: 'JO-000780', process: 'Fabrication', qty: 1958, status: 'Complete', createdOn: rd('2026-11-08T12:30'), type: 'Material Trace', serial: 'VLB-330001 – VLB-331958', createdBy: 'Maya Das' }),
  build({ id: 'TRC-2026-0054', batch: 'BATCH-0144', product: 'Bracket (Type-B)', job: 'JO-000779', process: 'Fabrication', qty: 2000, status: 'Exception', createdOn: rd('2026-11-07T11:15'), serial: 'BRK-220001 – BRK-222000', createdBy: 'Vikram Joshi' }),
], []);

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

  /** Plant-wide figures for the header (the list holds only recent traces). */
  readonly summary = { batches: 2540, traceable: 2410, traceablePct: 94.9, exceptions: 86, lineage: 100 };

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
    return `TRC-2026-${String(n).padStart(4, '0')}`;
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
