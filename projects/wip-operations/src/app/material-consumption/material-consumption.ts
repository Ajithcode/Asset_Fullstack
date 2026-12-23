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
import { forkJoin, Observable } from 'rxjs';
import { ALL_SITES, AuthService, DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { ConsumptionLine, ConsumptionRecord, ConsumptionStatus, IssueType } from './material.model';
import { ConsumptionOptions, ConsumptionSummary, MaterialConsumptionApiService } from './material-consumption-api.service';

type DetailTab = 'details' | 'lines' | 'inventory' | 'cost' | 'attachments' | 'approvals';

const pad = (n: number) => String(n).padStart(2, '0');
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
  processes = ['Production', 'Quality', 'Logistics', 'Packaging'];
  readonly statuses: ConsumptionStatus[] = ['Posted', 'Pending', 'Rejected'];
  readonly issueTypes: IssueType[] = ['Against Job', 'Against Work Order', 'Against Task', 'Production Order'];

  private readonly api = inject(MaterialConsumptionApiService);
  private readonly auth = inject(AuthService);

  records: ConsumptionRecord[] = [];
  options: ConsumptionOptions | null = null;
  summary: ConsumptionSummary | null = null;
  loading = false;
  error = '';
  /** A write is in flight; action buttons are disabled. */
  busy = false;

  constructor() { this.load(); }

  load(openRef: string | null = this.openRef): void {
    this.loading = true;
    this.error = '';
    forkJoin({ list: this.api.list(), summary: this.api.summary(), options: this.api.options() }).subscribe({
      next: ({ list, summary, options }) => {
        this.records = list;
        this.summary = summary;
        this.options = options;
        if (options.processes.length) this.processes = [...new Set([...this.processes, ...options.processes])];
        this.loading = false;
        const o = openRef ? list.find((r) => r.ref === openRef) : undefined;
        if (o) this.view_(o, this.readOnly, false);
        else if (openRef) this.closeDetail();
      },
      error: (err) => {
        this.loading = false;
        this.error = this.auth.errorMessage(err, 'Could not load material consumption.');
      },
    });
  }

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

  /** All sites and no date range: the API's summary covers every record, not just the loaded page. */
  private get unscoped(): boolean { return this.siteScope.selected() === ALL_SITES && this.siteRecords.length === this.records.length; }
  get total(): number { return this.unscoped && this.summary ? this.summary.consumptions : this.siteRecords.length; }
  countOf(s: ConsumptionStatus): number {
    if (this.unscoped && this.summary) return s === 'Posted' ? this.summary.posted : s === 'Pending' ? this.summary.pending : this.summary.rejected;
    return this.siteRecords.filter((r) => r.status === s).length;
  }
  get open(): ConsumptionRecord | undefined { return this.records.find((r) => r.ref === this.openRef); }
  /** Job orders, locations and people from the API's filter options plus the loaded records. */
  get jobs(): string[] { return [...new Set([...(this.options?.jobOrders ?? []).map((j) => j.jobOrderNo), ...this.records.map((r) => r.jobCode)].filter(Boolean))]; }
  get locations(): string[] { return [...new Set([...(this.options?.locations ?? []), ...this.records.map((r) => r.location)].filter(Boolean))]; }
  get people(): string[] { return [...new Set([...(this.options?.consumers ?? []), ...this.records.map((r) => r.consumedBy)].filter(Boolean))]; }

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

  view_(r: ConsumptionRecord, readOnly = false, scroll = true): void {
    const same = this.openRef === r.ref;
    this.readOnly = readOnly;
    this.openRef = r.ref;
    if (!same) this.tab = 'details';
    this.draft = this.copyOf(r);
    if (scroll) setTimeout(() => document.getElementById('mc-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openRef = null; this.draft = null; this.menuFor = ''; }

  get remarksLength(): number { return this.draft?.remarks.length ?? 0; }

  toggleEdit(): void {
    if (this.readOnly) { this.readOnly = false; return; }
    const o = this.open;
    const d = this.draft;
    if (!o || !d || this.busy) return;
    this.run(this.api.updateHeader({ ...o, issueType: d.issueType, remarks: d.remarks }), 'Could not save the record.', (saved) => {
      this.readOnly = true;
      this.showToast(`${saved.ref} saved.`);
      this.load(saved.ref);
    });
  }

  copy(r: ConsumptionRecord): void {
    if (this.busy) return;
    this.run(this.api.duplicate(r), 'Could not copy the record.', (copy) => {
      this.records = [copy, ...this.records];
      this.view_(copy);
      this.showToast(`Copied as ${copy.ref}.`);
      this.load(copy.ref);
    });
  }

  /** Posted → /post; Rejected → /reject; Pending (from Rejected) → /reopen. A posted record is corrected with Reverse. */
  setStatus(r: ConsumptionRecord, s: ConsumptionStatus): void {
    this.menuFor = '';
    if (this.busy) return;
    let call: Observable<ConsumptionRecord>;
    if (s === 'Posted') call = this.api.post(r);
    else {
      const reason = window.prompt(s === 'Rejected' ? `Reason for rejecting ${r.ref}:` : `Reason for reopening ${r.ref}:`)?.trim();
      if (!reason) return;
      call = s === 'Rejected' ? this.api.reject(r, reason) : this.api.reopen(r, reason);
    }
    this.run(call, `Could not mark ${r.ref} ${s}.`, (saved) => {
      this.showToast(`${saved.ref} marked ${saved.status}.`);
      this.load();
    });
  }

  /** Reverse a posted record in full (returns the materials to stock). */
  reverse(r: ConsumptionRecord): void {
    if (this.busy) return;
    if (r.status !== 'Posted') return this.showToast('Only posted records can be reversed.', true);
    const reason = window.prompt(`Reason for reversing ${r.ref}:`)?.trim();
    if (!reason) return;
    this.run(this.api.reverse(r, reason), `Could not reverse ${r.ref}.`, () => {
      this.showToast(`${r.ref} reversed.`);
      this.load();
    });
  }

  remove(r: ConsumptionRecord): void {
    this.menuFor = '';
    if (this.busy || !window.confirm(`Delete ${r.ref}?`)) return;
    this.run(this.api.remove(r), `Could not delete ${r.ref}.`, () => {
      this.selected.delete(r.ref);
      if (this.openRef === r.ref) this.closeDetail();
      this.showToast(`${r.ref} deleted.`);
      this.load(null);
    });
  }

  print(): void { window.print(); }

  /** Runs a write with the busy flag and the API's error message. */
  private run<T>(call: Observable<T>, fallback: string, done: (v: T) => void): void {
    this.busy = true;
    call.subscribe({
      next: (v) => { this.busy = false; done(v); },
      error: (err) => { this.busy = false; this.showToast(this.auth.errorMessage(err, fallback), true); },
    });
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
    if (!f.job || !f.by || !f.material.trim() || !(Number(f.qty) > 0) || !(Number(f.unitCost) >= 0) || this.busy) return;
    const job = this.options?.jobOrders.find((j) => j.jobOrderNo === f.job);
    if (!job) return this.showToast(`Job order ${f.job} was not found.`, true);
    this.run(this.api.create({ ...f, jobOrderId: job.id }), 'Could not record the consumption.', (created) => {
      this.records = [created, ...this.records];
      this.createOpen = false;
      this.view_(created);
      this.showToast(`${created.ref} recorded and sent for approval.`);
      this.load(created.ref);
    });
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
