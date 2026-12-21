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
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type DetailTab = 'details' | 'lines' | 'inventory' | 'cost' | 'attachments' | 'approvals';

const MATERIALS: [string, string, string, number][] = [
  ['MAT-1001', 'Conveyor Belt – 600 mm', 'm', 60], ['MAT-1002', 'Roller – Standard (Ø50)', 'pcs', 45], ['MAT-1003', 'Bearing – 6205', 'pcs', 25],
  ['MAT-1004', 'Lubricant – Industrial Grade', 'L', 18], ['MAT-1005', 'Fastener Kit (Bolts & Nuts)', 'set', 50], ['MAT-1006', 'Gasket Sheet – 2 mm', 'm²', 32],
  ['MAT-1007', 'Packing Carton – Large', 'pcs', 4], ['MAT-1008', 'Label Roll – 100 mm', 'roll', 12],
];

/** Builds `count` lines whose consumed cost adds up to `total`. */
function gen(count: number, total: number, seed = 0): ConsumptionLine[] {
  const share = Math.floor((total / count) * 100) / 100;
  return Array.from({ length: count }, (_, i) => {
    const [code, description, uom, unit] = MATERIALS[(i + seed) % MATERIALS.length];
    const cost = i === count - 1 ? Math.round((total - share * (count - 1)) * 100) / 100 : share;
    const qty = Math.round((cost / unit) * 100) / 100;
    return { code, description, uom, plannedQty: qty, consumedQty: qty, unitCost: unit, batch: `BL-${7840 + i * 3 + seed}`, inventoryAfter: 40 + i * 20, remarks: '' };
  });
}

const rec = (r: Partial<ConsumptionRecord> & Pick<ConsumptionRecord, 'ref' | 'jobCode' | 'jobName' | 'process' | 'stage' | 'consumedAt' | 'consumedBy' | 'status' | 'lines'>): ConsumptionRecord => ({
  linkedAsset: '', location: 'Production Line A', issueType: 'Against Job', remarks: '', product: '', plannedQty: '1 Set', plannedCost: 0,
  workflow: ['', '', '', ''], ...r,
});

/** Static demo data until the material API is wired up. */
const RECORDS: ConsumptionRecord[] = mockOnly(() => [
  rec({
    ref: 'MC-000784', jobCode: 'JO-000784', jobName: 'Conveyor Changeover', process: 'Production', stage: 'Execute Work', consumedAt: rd('2026-11-10T10:35'), consumedBy: 'Aarav Mehta', status: 'Posted',
    linkedAsset: 'CNC-00123', remarks: 'Materials consumed for conveyor changeover as per job plan.', product: 'Conveyor Assembly', plannedCost: 1300, workflow: [rd('2026-11-10T09:40'), rd('2026-11-10T10:10'), rd('2026-11-10T10:25'), rd('2026-11-10T10:35')],
    lines: [
      { code: 'MAT-1001', description: 'Conveyor Belt – 600 mm', uom: 'm', plannedQty: 10, consumedQty: 10, unitCost: 60, batch: 'BL-7842', inventoryAfter: 120, remarks: 'Belt replacement' },
      { code: 'MAT-1002', description: 'Roller – Standard (Ø50)', uom: 'pcs', plannedQty: 8, consumedQty: 8, unitCost: 45, batch: 'BL-7845', inventoryAfter: 240, remarks: 'Refitted rollers' },
      { code: 'MAT-1003', description: 'Bearing – 6205', uom: 'pcs', plannedQty: 4, consumedQty: 4, unitCost: 25, batch: 'BL-7848', inventoryAfter: 56, remarks: 'As per checklist' },
      { code: 'MAT-1004', description: 'Lubricant – Industrial Grade', uom: 'L', plannedQty: 5, consumedQty: 5, unitCost: 18, batch: 'BL-7851', inventoryAfter: 75, remarks: 'Line lubrication' },
      { code: 'MAT-1005', description: 'Fastener Kit (Bolts & Nuts)', uom: 'set', plannedQty: 2, consumedQty: 2, unitCost: 50, batch: 'BL-7853', inventoryAfter: 38, remarks: 'For assembly' },
    ],
  }),
  rec({ ref: 'MC-000783', jobCode: 'JO-000783', jobName: 'Batch Processing B27', process: 'Production', stage: 'Assembly', consumedAt: rd('2026-11-10T09:20'), consumedBy: 'Kabir Shah', status: 'Posted', product: 'Batch B27', plannedCost: 3500, linkedAsset: 'ASM-00041', workflow: [rd('2026-11-10T08:30'), rd('2026-11-10T08:50'), rd('2026-11-10T09:05'), rd('2026-11-10T09:20')], lines: gen(8, 3482.5, 0) }),
  rec({ ref: 'MC-000782', jobCode: 'JO-000782', jobName: 'Quality Inspection', process: 'Quality', stage: 'QC Check', consumedAt: rd('2026-11-09T16:40'), consumedBy: 'Rohan Desai', status: 'Pending', location: 'QC Lab', product: 'Inspection Kit', plannedCost: 450, workflow: [rd('2026-11-09T16:40'), '', '', ''], lines: gen(3, 480, 2) }),
  rec({ ref: 'MC-000781', jobCode: 'JO-000781', jobName: 'Material Replenishment', process: 'Logistics', stage: 'Kitting', consumedAt: rd('2026-11-09T14:10'), consumedBy: 'Neha Kulkarni', status: 'Posted', location: 'Warehouse', product: 'Kit K-12', plannedCost: 990, workflow: [rd('2026-11-09T13:20'), rd('2026-11-09T13:40'), rd('2026-11-09T13:55'), rd('2026-11-09T14:10')], lines: gen(6, 965, 1) }),
  rec({ ref: 'MC-000780', jobCode: 'JO-000780', jobName: 'Packaging Lot A15', process: 'Packaging', stage: 'Pack & Label', consumedAt: rd('2026-11-08T11:05'), consumedBy: 'Sanjay Patil', status: 'Rejected', location: 'Packing Hall', product: 'Lot A15', plannedCost: 600, workflow: [rd('2026-11-08T10:30'), '', '', ''], lines: gen(4, 620, 4) }),
], []);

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
  readonly locations = ['Production Line A', 'Warehouse', 'QC Lab', 'Packing Hall'];
  readonly statuses: ConsumptionStatus[] = ['Posted', 'Pending', 'Rejected'];
  readonly issueTypes: IssueType[] = ['Against Job', 'Against Work Order', 'Against Task', 'Production Order'];
  readonly people = ['Aarav Mehta', 'Kabir Shah', 'Rohan Desai', 'Neha Kulkarni', 'Sanjay Patil'];

  records: ConsumptionRecord[] = RECORDS;

  search = '';
  fJob = '';
  fProcess = '';
  fLocation = '';
  fFrom = rd('2026-11-01');
  fTo = rd('2026-11-17');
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

  resetFilters(): void { this.search = this.fJob = this.fProcess = this.fLocation = this.fStatus = ''; this.fFrom = rd('2026-11-01'); this.fTo = rd('2026-11-17'); }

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
    return { job: '', process: 'Production', stage: '', location: 'Production Line A', by: '', issueType: 'Against Job' as IssueType, material: '', uom: 'pcs', qty: 1, unitCost: 0, remarks: '' };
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
