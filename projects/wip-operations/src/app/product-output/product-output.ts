import { Component, HostListener, OnDestroy, inject } from '@angular/core';
import { DateScopeService, SiteScopeService } from 'shared-ui';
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
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type Tab = 'overview' | 'output' | 'material' | 'resource' | 'quality' | 'waste' | 'cost' | 'attachments' | 'history';
type Dialog = 'record' | 'reject' | 'adjust' | 'add' | null;

const PROCESSES = ['Fabrication', 'Assembly', 'Machining', 'Casting'];
const LINES = ['Line A', 'Line B', 'Line C', 'CNC Line'];
const STATUSES: ProductionStatus[] = ['Completed', 'In Progress', 'At Risk', 'Planned'];
const PERIODS = ['Today', 'This Week', 'This Month', 'All Time'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

function make(p: Pick<Production, 'id' | 'job' | 'product' | 'process' | 'line' | 'planned' | 'actual' | 'rejects' | 'status' | 'start' | 'end'> & Partial<Production>): Production {
  const day = p.start.slice(0, 10);
  return {
    expectedEnd: p.end || `${day}T18:00`, owner: 'Vikram Joshi', unit: 'Units',
    trend: [
      { day: '07-Nov', planned: 2000, actual: 2020 }, { day: '08-Nov', planned: 2000, actual: 1880 }, { day: '09-Nov', planned: 2200, actual: 2100 },
      { day: '10-Nov', planned: 2700, actual: 2350 }, { day: '11-Nov', planned: 2200, actual: 1950 },
    ],
    resources: [{ resource: 'Operators', planned: 40, actual: 38 }, { resource: 'Machines', planned: 40, actual: 36 }, { resource: 'Tools / Fixtures', planned: 8, actual: 8 }],
    materials: [
      { material: 'Steel Sheet 2mm', planned: p.planned, used: p.actual + p.rejects, uom: 'pcs' }, { material: 'Fastener Set', planned: p.planned, used: p.actual + p.rejects, uom: 'set' },
      { material: 'Seal (Rubber)', planned: p.planned, used: p.actual, uom: 'pcs' },
    ],
    rejectLog: p.rejects ? [{ at: `${day}T11:30`, reason: 'Dimensional deviation', qty: Math.ceil(p.rejects * 0.6), by: 'QA' }, { at: `${day}T15:10`, reason: 'Surface defect', qty: Math.floor(p.rejects * 0.4), by: 'QA' }] : [],
    oee: { availability: 91.2, performance: 87.8, quality: 94.1 },
    cost: { material: 148000, labor: 62000, overhead: 31000 },
    attachments: [`Production Sheet – ${p.id}.pdf`, `QC Report – ${p.id}.pdf`],
    history: [{ at: p.start, by: 'Vikram Joshi', text: 'Production started.' }, { at: `${day}T07:45`, by: 'Vikram Joshi', text: 'Production order released.' }],
    ...p,
  };
}

/** Demo production records, kept in memory until the production API is wired up. */
const RECORDS: Production[] = mockOnly(() => [
  make({ id: 'PRO-2026-0148', job: 'JO-000784', product: 'Conveyor Assembly', process: 'Fabrication', line: 'Line A', planned: 3000, actual: 2970, rejects: 30, status: 'Completed', start: rd('2026-11-10T08:00'), end: rd('2026-11-10T16:30'), oee: { availability: 94.5, performance: 92.1, quality: 99 } }),
  make({ id: 'PRO-2026-0147', job: 'JO-000783', product: 'Air Filter Unit', process: 'Assembly', line: 'Line B', planned: 2500, actual: 2340, rejects: 160, status: 'In Progress', start: rd('2026-11-11T08:00'), end: '', expectedEnd: rd('2026-11-11T18:00') }),
  make({ id: 'PRO-2026-0146', job: 'JO-000782', product: 'Pump Housing', process: 'Machining', line: 'CNC Line', planned: 2000, actual: 1982, rejects: 18, status: 'Completed', start: rd('2026-11-09T08:00'), end: rd('2026-11-09T15:45'), owner: 'Meera Iyer' }),
  make({ id: 'PRO-2026-0145', job: 'JO-000781', product: 'Valve Body', process: 'Casting', line: 'Line C', planned: 3000, actual: 2610, rejects: 390, status: 'At Risk', start: rd('2026-11-09T08:00'), end: rd('2026-11-10T18:00'), owner: 'Ravi Menon', oee: { availability: 82, performance: 80.4, quality: 87 } }),
  make({ id: 'PRO-2026-0144', job: 'JO-000780', product: 'Bracket (Type-B)', process: 'Fabrication', line: 'Line A', planned: 2000, actual: 1958, rejects: 42, status: 'Completed', start: rd('2026-11-08T08:00'), end: rd('2026-11-08T16:20'), owner: 'Maya Das' }),
], []);

@Component({
  selector: 'app-product-output',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './product-output.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './product-output.css', '../shared/wip-purple-theme.css'],
})
export class ProductOutput implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = {
    ChartColumn, Check, CircleCheck, CircleX, ClipboardList, Cog, Copy, Download, Eye, Hammer, LayoutGrid, List, Pencil, Plus, RotateCcw, Search, Settings, ShieldCheck,
    SlidersHorizontal, Target, User, Users, Wrench, X,
  };

  readonly processes = PROCESSES;
  readonly lines = LINES;
  readonly statuses = STATUSES;
  readonly periods = PERIODS;
  readonly detailTabs: { key: Tab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'output', label: 'Output Details' }, { key: 'material', label: 'Material Usage' }, { key: 'resource', label: 'Resource & Asset' },
    { key: 'quality', label: 'Quality & Inspection' }, { key: 'waste', label: 'Waste & Rejects' }, { key: 'cost', label: 'Cost & Efficiency' }, { key: 'attachments', label: 'Attachments' },
    { key: 'history', label: 'History' },
  ];

  /** Plant-wide figures for the header (the list holds only recent records). */
  readonly summary = { planned: 12500, actual: 11860, yield: 94.9, rejectRate: 1.8, oee: 83.6 };

  records: Production[] = RECORDS;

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

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Filtering =====

  get products(): string[] { return [...new Set(this.records.map((r) => r.product))].sort(); }

  /** Date range chosen in the header: production runs started in it. */
  private readonly dateScope = inject(DateScopeService);

  get filtered(): Production[] {
    const q = this.search.trim().toLowerCase();
    return this.records.filter(
      (r) =>
        this.dateScope.matches(r.start) && this.siteScope.matches(wipJobSite(r.job)) &&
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

  get open(): Production | null { return this.records.find((r) => r.id === this.openId) ?? null; }

  // ===== Display helpers =====

  statusClass(s: ProductionStatus): string { return 'pst--' + s.toLowerCase().replace(/\s+/g, '-'); }
  yieldClass(y: number): string { return y >= 90 ? 'yl--good' : y >= 80 ? 'yl--mid' : 'yl--low'; }
  utilClass(u: number): string { return u >= 90 ? 'yl--good' : 'yl--mid'; }
  processIcon(p: string) { return ({ Fabrication: Wrench, Assembly: Settings, Machining: ClipboardList, Casting: Hammer } as Record<string, typeof Wrench>)[p] ?? Cog; }
  fmtDate(s: string): string {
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
    this.tab = tab;
    this.menuFor = '';
    setTimeout(() => document.getElementById('po-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openId = null; }

  private log(r: Production, text: string): void {
    const d = new Date();
    r.history = [{ at: `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`, by: r.owner, text }, ...r.history];
  }

  setStatus(r: Production, s: ProductionStatus): void {
    r.status = s;
    this.menuFor = '';
    this.log(r, `Status changed to ${s}.`);
    this.showToast(`${r.id} marked as ${s}.`);
  }

  openDialog(d: Dialog): void {
    const r = this.open;
    this.qty = { good: 0, reject: 0, reason: '', planned: r?.planned ?? 0 };
    this.addForm = this.blankAdd();
    this.showErrors = false;
    this.dialog = d;
  }

  saveRecordOutput(): void {
    const r = this.open;
    this.showErrors = true;
    if (!r || this.qty.good < 0 || this.qty.reject < 0 || this.qty.good + this.qty.reject <= 0) return;
    r.actual += this.qty.good;
    r.rejects += this.qty.reject;
    this.log(r, `Recorded ${this.qty.good} good and ${this.qty.reject} rejected units.`);
    this.dialog = null;
    this.showToast(`Output recorded for ${r.id}.`);
  }

  saveReject(): void {
    const r = this.open;
    this.showErrors = true;
    if (!r || this.qty.reject <= 0 || !this.qty.reason.trim()) return;
    const move = Math.min(this.qty.reject, r.actual);
    r.actual -= move;
    r.rejects += this.qty.reject;
    r.rejectLog = [{ at: this.nowStamp(), reason: this.qty.reason.trim(), qty: this.qty.reject, by: r.owner }, ...r.rejectLog];
    this.log(r, `Logged ${this.qty.reject} rejected units: ${this.qty.reason.trim()}.`);
    this.dialog = null;
    this.showToast(`${this.qty.reject} rejected units logged for ${r.id}.`);
  }

  saveAdjust(): void {
    const r = this.open;
    this.showErrors = true;
    if (!r || this.qty.planned <= 0) return;
    this.log(r, `Planned quantity changed from ${r.planned} to ${this.qty.planned}.`);
    r.planned = this.qty.planned;
    this.dialog = null;
    this.showToast(`Planned quantity for ${r.id} updated.`);
  }

  closeProduction(r: Production): void {
    if (r.status === 'Completed') return;
    r.status = 'Completed';
    r.end = this.nowStamp();
    this.log(r, 'Production closed.');
    this.showToast(`${r.id} closed.`);
  }

  clone(r: Production): void {
    const copy: Production = { ...structuredClone(r), id: this.nextId(), status: 'Planned', actual: 0, rejects: 0, start: this.nowStamp(), end: '', rejectLog: [], history: [] };
    this.records = [copy, ...this.records];
    this.menuFor = '';
    this.showToast(`${copy.id} created as a copy of ${r.id}.`);
    this.view_(copy);
  }

  private blankAdd() {
    return { job: '', product: '', process: PROCESSES[0], line: LINES[0], planned: 0, owner: 'Vikram Joshi' };
  }

  saveAdd(): void {
    const f = this.addForm;
    this.showErrors = true;
    if (!f.job.trim() || !f.product.trim() || f.planned <= 0) return;
    const r = make({ id: this.nextId(), job: f.job.trim().toUpperCase(), product: f.product.trim(), process: f.process, line: f.line, planned: f.planned, actual: 0, rejects: 0, status: 'Planned', start: this.nowStamp(), end: '', owner: f.owner });
    this.records = [r, ...this.records];
    this.dialog = null;
    this.showToast(`${r.id} added.`);
    this.view_(r);
  }

  private nextId(): string {
    const n = Math.max(0, ...this.records.map((r) => Number(r.id.split('-')[2]) || 0)) + 1;
    return `PRO-2026-${String(n).padStart(4, '0')}`;
  }

  private nowStamp(): string {
    const d = new Date();
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  exportCsv(): void {
    const head = ['Production No', 'Job Order', 'Product', 'Process', 'Line', 'Planned', 'Actual', 'Yield %', 'Rejects', 'Status', 'Start', 'End'];
    const rows = this.filtered.map((r) => [r.id, r.job, r.product, r.process, r.line, r.planned, r.actual, this.yieldPct(r), r.rejects, r.status, r.start, r.end]);
    const csv = [head, ...rows].map((x) => x.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = 'production-output.csv';
    a.click();
    URL.revokeObjectURL(a.href);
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
