import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ArrowLeftRight,
  Box,
  Boxes,
  CalendarDays,
  Check,
  ChevronDown,
  CircleAlert,
  CircleCheck,
  CircleX,
  ClipboardList,
  Copy,
  Download,
  Eye,
  GitBranch,
  LayoutGrid,
  Layers,
  List,
  Pencil,
  Plus,
  Printer,
  RotateCcw,
  Search,
  X,
  Cpu,
  Package,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { ConsumptionLine, ConsumptionRecord, ConsumptionStatus, IssueType } from './material.model';

type DetailTab = 'details' | 'lines' | 'inventory' | 'cost' | 'attachments' | 'approvals';

const rec = (r: Partial<ConsumptionRecord> & Pick<ConsumptionRecord, 'ref' | 'jobCode' | 'jobName' | 'process' | 'stage' | 'consumedAt' | 'consumedBy' | 'status' | 'lines'>): ConsumptionRecord => ({
  linkedAsset: '', location: '', issueType: 'Against Job', remarks: '', product: '', plannedQty: '1 Set', plannedCost: 0,
  workflow: ['', '', '', ''], ...r,
});

/** Consumption records; empty until the material API is connected. */
const RECORDS: ConsumptionRecord[] = [];

const pad = (n: number) => String(n).padStart(2, '0');
const stamp = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

@Component({
  selector: 'app-material-consumption',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './material-consumption.html',
  styleUrls: ['../job-templates/job-master.css', './material-consumption.css', '../shared/wip-purple-theme.css'],
})
export class MaterialConsumption implements OnDestroy {
  readonly icons = {
    ArrowLeftRight, Box, Boxes, CalendarDays, Check, ChevronDown, CircleAlert, CircleCheck, CircleX, ClipboardList, Copy, Cpu, Download, Eye, GitBranch, Layers, LayoutGrid, List,
    Package, Pencil, Plus, Printer, RotateCcw, Search, X,
  };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Consumption Details' }, { key: 'lines', label: 'Material Lines' }, { key: 'inventory', label: 'Inventory & Availability' },
    { key: 'cost', label: 'Cost Summary' }, { key: 'attachments', label: 'Attachments' }, { key: 'approvals', label: 'Approvals & History' },
  ];
  readonly steps = ['Requested', 'Approved', 'Issued', 'Posted'];
  readonly processes = ['Production', 'Quality', 'Logistics', 'Packaging'];
  readonly statuses: ConsumptionStatus[] = ['Posted', 'Pending', 'Rejected'];
  readonly issueTypes: IssueType[] = ['Against Job', 'Against Work Order', 'Against Task', 'Production Order'];

  records: ConsumptionRecord[] = RECORDS;

  search = '';
  fJob = '';
  fProcess = '';
  fLocation = '';
  fFrom = '';
  fTo = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortAsc = false;
  selected = new Set<string>();
  menuFor = '';

  openRef: string | null = null;
  tab: DetailTab = 'details';
  draft: ConsumptionRecord | null = null;
  /** Eye icon opens the details read-only; the pencil (or Edit) unlocks them. */
  readOnly = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Derived values =====
  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteRecords(): ConsumptionRecord[] {
    return this.records.filter((r) => (!siteIdOf(r.location) || this.siteScope.matches(r.location)) && this.dateScope.matches(r.consumedAt));
  }
  /** Date range chosen in the header: consumption posted in it. */
  private readonly dateScope = inject(DateScopeService);
  /** Close an open record that the new site or date range no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    this.dateScope.value();
    untracked(() => { if (this.openRef && !this.siteRecords.some((r) => r.ref === this.openRef)) this.closeDetail(); });
  });

  get total(): number { return this.siteRecords.length; }
  countOf(s: ConsumptionStatus): number { return this.siteRecords.filter((r) => r.status === s).length; }
  get open(): ConsumptionRecord | undefined { return this.records.find((r) => r.ref === this.openRef); }
  get jobs(): string[] { return [...new Set(this.records.map((r) => r.jobCode))]; }
  /** Locations and people taken from the loaded records. */
  get locations(): string[] { return [...new Set(this.records.map((r) => r.location).filter(Boolean))]; }
  get people(): string[] { return [...new Set(this.records.map((r) => r.consumedBy).filter(Boolean))]; }

  totalCost(r: ConsumptionRecord): number { return r.lines.reduce((n, l) => n + l.consumedQty * l.unitCost, 0); }
  totalQty(r: ConsumptionRecord): number { return r.lines.reduce((n, l) => n + l.consumedQty, 0); }
  avgCost(r: ConsumptionRecord): number { const q = this.totalQty(r); return q ? this.totalCost(r) / q : 0; }
  variance(r: ConsumptionRecord): number { return this.totalCost(r) - r.plannedCost; }
  variancePct(r: ConsumptionRecord): number { return r.plannedCost ? (this.variance(r) / r.plannedCost) * 100 : 0; }
  lineCost(l: ConsumptionLine): number { return l.consumedQty * l.unitCost; }

  // ===== Filtering =====
  get filtered(): ConsumptionRecord[] {
    const q = this.search.trim().toLowerCase();
    const rows = this.siteRecords.filter((r) => {
      const day = r.consumedAt.slice(0, 10);
      return (!q || `${r.ref} ${r.jobCode} ${r.jobName} ${r.linkedAsset} ${r.lines.map((l) => l.description).join(' ')}`.toLowerCase().includes(q)) && (!this.fJob || r.jobCode === this.fJob) &&
        (!this.fProcess || r.process === this.fProcess) && (!this.fLocation || r.location === this.fLocation) && (!this.fStatus || r.status === this.fStatus) &&
        (!this.fFrom || day >= this.fFrom) && (!this.fTo || day <= this.fTo);
    });
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.ref.localeCompare(b.ref));
  }

  resetFilters(): void { this.search = this.fJob = this.fProcess = this.fLocation = this.fStatus = ''; this.fFrom = this.fTo = ''; }

  statusClass(s: ConsumptionStatus): string { return 'ms--' + s.toLowerCase(); }

  fmtDate(iso: string): string {
    if (!iso) return '';
    const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${MON[m - 1]}-${y}`;
  }
  fmtStamp(iso: string): string { return iso ? `${this.fmtDate(iso)} ${iso.slice(11, 16)}` : ''; }
  /** "10-Nov 09:40" for the workflow strip. */
  fmtShort(iso: string): string { return iso ? `${this.fmtDate(iso).slice(0, 6)} ${iso.slice(11, 16)}` : '–'; }
  money(n: number): string { return n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((r) => this.selected.has(r.ref)); }
  toggleAll(on: boolean): void { this.filtered.forEach((r) => (on ? this.selected.add(r.ref) : this.selected.delete(r.ref))); }
  toggleRow(ref: string, on: boolean): void { if (on) this.selected.add(ref); else this.selected.delete(ref); }

  // ===== Workflow =====
  stepState(r: ConsumptionRecord, i: number): 'done' | 'now' | 'todo' | 'rejected' {
    if (r.workflow[i]) return 'done';
    if (r.status === 'Rejected' && (i === 0 || r.workflow[i - 1])) return 'rejected';
    return i === 0 || r.workflow[i - 1] ? 'now' : 'todo';
  }

  // ===== Detail =====
  private copyOf(r: ConsumptionRecord): ConsumptionRecord { return { ...r, lines: r.lines.map((l) => ({ ...l })), workflow: [...r.workflow] }; }

  view_(r: ConsumptionRecord, readOnly = false): void {
    this.readOnly = readOnly;
    this.openRef = r.ref;
    this.tab = 'details';
    this.draft = this.copyOf(r);
    setTimeout(() => document.getElementById('mc-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openRef = null; this.draft = null; this.menuFor = ''; }

  get remarksLength(): number { return this.draft?.remarks.length ?? 0; }

  toggleEdit(): void {
    if (this.readOnly) { this.readOnly = false; return; }
    const o = this.open;
    const d = this.draft;
    if (!o || !d) return;
    Object.assign(o, { issueType: d.issueType, remarks: d.remarks });
    this.readOnly = true;
    this.showToast(`${o.ref} saved.`);
  }

  copy(r: ConsumptionRecord): void {
    const copy: ConsumptionRecord = { ...this.copyOf(r), ref: this.nextRef(), status: 'Pending', consumedAt: stamp(new Date()), workflow: [stamp(new Date()), '', '', ''] };
    this.records = [copy, ...this.records];
    this.view_(copy);
    this.showToast(`Copied as ${copy.ref}.`);
  }

  setStatus(r: ConsumptionRecord, s: ConsumptionStatus): void {
    const now = stamp(new Date());
    if (s === 'Posted') r.workflow = [r.workflow[0] || now, r.workflow[1] || now, r.workflow[2] || now, now];
    if (s !== 'Posted' && r.status === 'Posted') r.workflow = [r.workflow[0], '', '', ''];
    r.status = s;
    this.menuFor = '';
    this.showToast(`${r.ref} marked ${s}.`);
  }

  remove(r: ConsumptionRecord): void {
    this.records = this.records.filter((x) => x.ref !== r.ref);
    this.selected.delete(r.ref);
    if (this.openRef === r.ref) this.closeDetail();
    this.menuFor = '';
    this.showToast(`${r.ref} deleted.`);
  }

  print(): void { window.print(); }

  private nextRef(): string {
    return `MC-${String(Math.max(0, ...this.records.map((r) => Number(r.ref.slice(3)) || 0)) + 1).padStart(6, '0')}`;
  }

  // ===== Record consumption =====
  createOpen = false;
  showErrors = false;
  form = this.blankForm();

  private blankForm() {
    return { job: '', process: 'Production', stage: '', location: '', by: '', issueType: 'Against Job' as IssueType, material: '', uom: 'pcs', qty: 1, unitCost: 0, remarks: '' };
  }

  openCreate(): void { this.form = this.blankForm(); this.showErrors = false; this.createOpen = true; }

  createRecord(): void {
    const f = this.form;
    this.showErrors = true;
    if (!f.job || !f.by || !f.material.trim() || !(Number(f.qty) > 0) || !(Number(f.unitCost) >= 0)) return;
    const src = this.records.find((r) => r.jobCode === f.job);
    const now = stamp(new Date());
    const created: ConsumptionRecord = rec({
      ref: this.nextRef(), jobCode: f.job, jobName: src?.jobName ?? f.job, process: f.process, stage: f.stage.trim() || '–', location: f.location, consumedAt: now, consumedBy: f.by,
      issueType: f.issueType, remarks: f.remarks.trim(), status: 'Pending', workflow: [now, '', '', ''], linkedAsset: src?.linkedAsset ?? '', product: src?.product ?? '',
      lines: [{ code: 'MAT-NEW', description: f.material.trim(), uom: f.uom, plannedQty: Number(f.qty), consumedQty: Number(f.qty), unitCost: Number(f.unitCost), batch: '–', inventoryAfter: 0, remarks: '' }],
    });
    this.records = [created, ...this.records];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.ref} recorded and sent for approval.`);
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Ref', 'Job Order', 'Process / Stage', 'Material Count', 'Total Cost (INR)', 'Consumed By', 'Consumed On', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((r) => [r.ref, `${r.jobCode} – ${r.jobName}`, `${r.process} / ${r.stage}`, r.lines.length, this.totalCost(r).toFixed(2), r.consumedBy, this.fmtStamp(r.consumedAt), r.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'material-consumption.csv';
    a.click();
    URL.revokeObjectURL(url);
  }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
