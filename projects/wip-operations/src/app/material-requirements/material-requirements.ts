import { AuthService } from 'shared-ui';
import { Component, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import {
  LucideAngularModule,
  ArrowLeftRight,
  Boxes,
  CalendarClock,
  ChevronDown,
  ChevronRight,
  CircleCheck,
  ClipboardList,
  ExternalLink,
  Info,
  Layers,
  ListTree,
  Lock,
  Package,
  PackageCheck,
  PackageX,
  Pencil,
  RotateCcw,
  Search,
  Send,
  ShoppingCart,
  TriangleAlert,
  Truck,
  Warehouse,
  X
} from 'lucide-angular';
import { DataSource } from '../shared/wip-reference.data';
import { COLUMN_SOURCE, JobMaterialPlan, MAT_CATEGORIES, MR_NOW } from './material-requirements.data';
import { BomLineEdit, BomRowData, MaterialRequirementsApiService, MrIssueRequest, MrJob, MrKpis, MrOptions, MrShortage, MrStage, MrSummary } from './material-requirements-api.service';

type LineStatus = 'Fully Available' | 'Partial' | 'Shortage' | 'Issued';

/** A BOM line with the required qty, shortage and status the API worked out. */
type Row = BomRowData;

interface StageNeed {
  stage: string;
  station: string;
  start: string;
  rows: Row[];
  ready: number;
  short: number;
  readyPct: number;
}

interface ShortRow {
  r: Row;
  job: string;
  needBy: string;
  impactMin: number;
}

interface MirLine {
  id: string;
  code: string;
  description: string;
  uom: string;
  open: number;
  qty: number;
  pick: boolean;
}

interface MirForm {
  jobCode: string;
  stage: string;
  deliverTo: string;
  neededBy: string;
  priority: 'Normal' | 'Urgent';
  remarks: string;
  lines: MirLine[];
}

/** Job card / header fields the template shows. */
interface JobView {
  id: string;
  code: string;
  name: string;
  templateCode: string;
  templateVersion: string;
  workCenter: string;
  product: string;
  batch: string;
  plannedQty: number;
  uom: string;
  status: string;
  externalRef: string;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');
const NO_KPIS: MrKpis = { jobs: 0, lines: 0, shortages: 0, reservedPct: 0, issuedPct: 0, awaiting: 0 };

function toMin(s: string): number {
  const [d, t] = s.split('T');
  const [y, m, dd] = d.split('-').map(Number);
  const [h, mi] = (t || '00:00').split(':').map(Number);
  return Date.UTC(y, m - 1, dd, h, mi) / 60_000;
}

@Component({
  selector: 'app-material-requirements',
  standalone: true,
  imports: [NgClass, FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './material-requirements.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './material-requirements.css', '../shared/wip-purple-theme.css']
})
export class MaterialRequirements implements OnDestroy {
  private readonly api = inject(MaterialRequirementsApiService);
  private readonly auth = inject(AuthService);
  readonly icons = {
    ArrowLeftRight, Boxes, CalendarClock, ChevronDown, ChevronRight, CircleCheck, ClipboardList, ExternalLink, Info, Layers, ListTree, Lock,
    Package, PackageCheck, PackageX, Pencil, RotateCcw, Search, Send, ShoppingCart, TriangleAlert, Truck, Warehouse, X
  };

  workCenters: MrOptions['workCenters'] = [];
  categories: string[] = MAT_CATEGORIES;
  readonly statuses: LineStatus[] = ['Fully Available', 'Partial', 'Shortage', 'Issued'];
  readonly colSrc = COLUMN_SOURCE;
  readonly legend: { tag: DataSource; label: string }[] = [
    { tag: 'FE', label: 'User entered' },
    { tag: 'BE', label: 'Backend / calculated' },
    { tag: 'FD', label: 'Field device' },
    { tag: 'CM', label: 'Asset360 module' },
    { tag: 'EXT', label: 'ERP / WMS' }
  ];
  readonly consumptionLink = '/wip-operations/material-consumption';

  // ===== State =====
  private readonly jobList = signal<MrJob[]>([]);
  private readonly scopeKpis = signal<MrKpis>(NO_KPIS);
  /** BOM of the open job (rows, plan and stage needs from the API). */
  private readonly bom = signal<{ jobCode: string; rows: Row[]; plan: JobMaterialPlan; stages: MrStage[] } | null>(null);
  private readonly shortList = signal<MrShortage[]>([]);
  /** GET /summary for the scope: open issue requests and purchase requisitions. */
  readonly summary = signal<MrSummary | null>(null);
  private readonly requests = signal<{ jobId: string; list: MrIssueRequest[] } | null>(null);
  readonly requestsError = signal('');
  /** Issue requests of the open job. */
  readonly jobRequests = computed(() => {
    const r = this.requests();
    return r && r.jobId === this.job()?.id ? r.list : [];
  });
  readonly jobCode = signal('');
  readonly wc = signal('');
  readonly fStatus = signal('');
  readonly fCategory = signal('');
  readonly search = signal('');
  readonly collapsed = signal<string[]>([]);

  readonly loading = signal(false);
  readonly bomLoading = signal(false);
  readonly error = signal('');
  /** A write is in flight; action buttons are disabled. */
  readonly busy = signal(false);

  readonly mirOpen = signal(false);
  mir: MirForm = this.emptyMir();
  mirErrors = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.options().subscribe({
      next: (o) => {
        this.workCenters = o.workCenters;
        if (o.categories.length) this.categories = [...new Set([...MAT_CATEGORIES, ...o.categories])];
      },
      error: () => undefined
    });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Jobs + KPIs and shortages for the work center scope, then the open job's BOM. */
  load(): void {
    this.loading.set(true);
    this.error.set('');
    forkJoin({ jobs: this.api.jobs(this.wc()), shortages: this.api.shortages(this.wc()), summary: this.api.summary(this.wc()) }).subscribe({
      next: ({ jobs, shortages, summary }) => {
        this.jobList.set(jobs.jobs);
        this.scopeKpis.set(summary.kpis);
        this.summary.set(summary);
        this.shortList.set(shortages);
        this.loading.set(false);
        const j = this.job();
        if (j) this.loadBom(j.id);
        else this.bom.set(null);
      },
      error: (err) => {
        this.loading.set(false);
        this.error.set(this.auth.errorMessage(err, 'Could not load material requirements.'));
      }
    });
  }

  /** The job's material issue requests (GET /issue-requests?jobId=). */
  private loadRequests(jobId: string): void {
    this.requestsError.set('');
    this.api.issueRequests(jobId).subscribe({
      next: (list) => this.requests.set({ jobId, list }),
      error: (err) => {
        this.requests.set(null);
        this.requestsError.set(this.auth.errorMessage(err, 'Could not load the issue requests.'));
      }
    });
  }

  private loadBom(jobId: string): void {
    this.loadRequests(jobId);
    this.bomLoading.set(true);
    this.api.jobBom(jobId).subscribe({
      next: (b) => {
        this.bomLoading.set(false);
        this.bom.set({
          jobCode: b.jobCode,
          rows: b.rows,
          stages: b.stages,
          plan: { jobCode: b.jobCode, scheduledStart: b.scheduledStart, bomRev: b.bomRev, stages: b.stages.map((s) => ({ stage: s.stage, station: s.station, start: s.start })) }
        });
      },
      error: (err) => {
        this.bomLoading.set(false);
        this.bom.set(null);
        this.showToast(this.auth.errorMessage(err, 'Could not load the bill of materials.'), true);
      }
    });
  }

  // ===== Derived =====

  readonly nowLabel = this.dt(MR_NOW);

  /** Jobs with a BOM in the work center scope. */
  readonly jobs = computed<JobView[]>(() =>
    this.jobList().map((j) => ({
      id: j.id,
      code: j.code,
      name: j.name,
      templateCode: j.templateCode,
      templateVersion: '',
      workCenter: this.wcCode(j.workCenterId),
      product: j.product,
      batch: '–',
      plannedQty: j.plannedQty,
      uom: j.uom,
      status: j.status,
      externalRef: ''
    }))
  );

  readonly job = computed<JobView | null>(() => this.jobs().find((j) => j.code === this.jobCode()) || this.jobs()[0] || null);
  readonly plan = computed<JobMaterialPlan | null>(() => {
    const b = this.bom();
    return b && b.jobCode === this.job()?.code ? b.plan : null;
  });

  readonly jobRows = computed<Row[]>(() => {
    const b = this.bom();
    return b && b.jobCode === this.job()?.code ? b.rows : [];
  });

  readonly filtering = computed(() => !!(this.fStatus() || this.fCategory() || this.search().trim()));

  /** BOM rows shown in the tree: filters flatten the tree, otherwise collapsed parents hide their children. */
  readonly rows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const rows = this.jobRows();
    if (this.filtering()) {
      return rows.filter(
        (r) =>
          (!this.fStatus() || r.status === this.fStatus()) &&
          (!this.fCategory() || r.l.category === this.fCategory()) &&
          (!q || `${r.l.code} ${r.l.description} ${r.l.alternate} ${r.l.bin} ${r.l.stage}`.toLowerCase().includes(q))
      );
    }
    const closed = this.collapsed();
    return rows.filter((r) => !r.l.parent || !closed.includes(r.l.parent));
  });

  /** KPI cards for the work center scope (from the API). */
  readonly kpi = computed(() => this.scopeKpis());

  readonly stageNeeds = computed<StageNeed[]>(() => {
    const b = this.bom();
    if (!b || b.jobCode !== this.job()?.code) return [];
    return b.stages.map((s) => {
      const at = b.rows.filter((r) => s.lineIds.includes(r.l.id));
      const ready = at.filter((r) => r.status === 'Issued' || r.status === 'Fully Available').length;
      return { stage: s.stage, station: s.station, start: s.start, rows: at, ready, short: at.length - ready, readyPct: at.length ? Math.round((ready / at.length) * 100) : 100 };
    });
  });

  readonly shortages = computed<ShortRow[]>(() =>
    this.shortList()
      .map((s) => ({ r: s.row, job: s.jobCode, needBy: s.needBy, impactMin: s.impactMin }))
      .sort((a, b) => (a.job === this.job()?.code ? 0 : 1) - (b.job === this.job()?.code ? 0 : 1) || (b.impactMin < 0 ? 1e9 : b.impactMin) - (a.impactMin < 0 ? 1e9 : a.impactMin))
  );

  readonly jobStats = computed(() => {
    const map = new Map<string, { lines: number; short: number; issuedPct: number }>();
    for (const j of this.jobList()) map.set(j.code, { lines: j.lines, short: j.shortages, issuedPct: j.issuedPct });
    return map;
  });

  // ===== Template helpers =====

  stat(code: string): { lines: number; short: number; issuedPct: number } {
    return this.jobStats().get(code) || { lines: 0, short: 0, issuedPct: 0 };
  }
  templateName(code: string): string {
    const t = this.jobList().find((j) => j.templateCode === code);
    return t && t.templateName ? `${code} · ${t.templateName}` : code || '–';
  }
  private wcCode(idOrCode: string): string {
    const w = this.workCenters.find((x) => x.id === idOrCode || x.code === idOrCode);
    return w ? w.code : idOrCode;
  }
  wcName(code: string): string {
    const w = this.workCenters.find((x) => x.code === code || x.id === code);
    return w ? w.name : code;
  }
  dt(s: string): string {
    if (!s) return '–';
    const d = new Date(toMin(s) * 60_000);
    return `${pad(d.getUTCDate())}-${MONTHS[d.getUTCMonth()]} ${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}`;
  }
  num(n: number): string {
    return n.toLocaleString('en-US', { maximumFractionDigits: 3 });
  }
  dur(min: number): string {
    if (min < 60) return `${min} min`;
    const d = Math.floor(min / 1440);
    const h = Math.floor((min % 1440) / 60);
    return d ? `${d} d${h ? ' ' + h + ' h' : ''}` : `${h} h`;
  }
  statusClass(s: LineStatus): string {
    return 'ms--' + s.toLowerCase().replace(/\s+/g, '-');
  }
  col(key: string): DataSource {
    return this.colSrc[key] || 'BE';
  }
  srcClass(t: DataSource): string {
    return 'src--' + t.toLowerCase();
  }
  isCollapsed(id: string): boolean {
    return this.collapsed().includes(id);
  }
  altInfo(code: string): string {
    const a = this.jobRows().find((r) => r.alternate?.code === code)?.alternate;
    return a ? `${a.description} · ${this.num(a.onHand)} on hand${a.note ? ' · ' + a.note : ''}` : code;
  }
  canReserve(r: Row): boolean {
    return r.l.onHand > 0 && r.l.issued + r.l.reserved < r.required;
  }

  // ===== Actions =====

  pickJob(code: string): void {
    this.jobCode.set(code);
    this.collapsed.set([]);
    const j = this.job();
    if (j && this.bom()?.jobCode !== j.code) this.loadBom(j.id);
  }
  pickWc(code: string): void {
    this.wc.set(code);
    this.load();
  }
  toggle(id: string): void {
    this.collapsed.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
  }
  resetFilters(): void {
    const reload = !!this.wc();
    this.wc.set('');
    this.fStatus.set('');
    this.fCategory.set('');
    this.search.set('');
    if (reload) this.load();
  }

  reserve(r: Row): void {
    this.run(this.api.reserveLine(r.l.id), `Could not reserve ${r.l.code}.`);
  }

  reserveAll(): void {
    const j = this.job();
    if (!j) return;
    if (!this.jobRows().some((r) => this.canReserve(r))) {
      this.showToast('Nothing to reserve – all available stock is already reserved or issued.', true);
      return;
    }
    this.run(this.api.reserveAll(j.id), `Could not reserve stock for ${j.code}.`);
  }

  substitute(r: Row): void {
    if (!r.l.alternate) return;
    this.run(this.api.substitute(r.l.id), `Could not substitute ${r.l.code}.`);
  }

  raisePr(r: Row): void {
    this.run(this.api.raisePr(r.l.id), `Could not raise a purchase requisition for ${r.l.code}.`);
  }

  /** Pre-fills the request from GET /jobs/{jobId}/issue-request-draft. */
  openMir(only?: Row): void {
    const j = this.job();
    if (!j || this.busy()) return;
    this.busy.set(true);
    this.api.issueRequestDraft(j.id, only?.l.id, only?.l.stage).subscribe({
      next: (d) => {
        this.busy.set(false);
        this.mir = { ...this.emptyMir(), jobCode: j.code, stage: d.stage, deliverTo: d.deliverTo, neededBy: d.neededBy, priority: d.priority, lines: d.lines };
        this.mirErrors = false;
        this.mirOpen.set(true);
      },
      error: (err) => {
        this.busy.set(false);
        this.showToast(this.auth.errorMessage(err, 'Could not prepare the issue request.'), true);
      }
    });
  }

  /** POST /jobs/{jobId}/sync-bom */
  syncBom(): void {
    const j = this.job();
    if (!j) return;
    this.run(this.api.syncBom(j.id), `Could not sync the BOM of ${j.code}.`);
  }

  issueMir(m: MrIssueRequest): void {
    if (!window.confirm(`Issue ${m.requestNo} from the warehouse?`)) return;
    this.run(this.api.issueRequest(m), `Could not issue ${m.requestNo}.`);
  }

  cancelMir(m: MrIssueRequest): void {
    if (!window.confirm(`Cancel ${m.requestNo}?`)) return;
    this.run(this.api.cancelRequest(m), `Could not cancel ${m.requestNo}.`);
  }

  // ===== Edit BOM line (PUT /lines/{id}) =====
  editRow: Row | null = null;
  edit: BomLineEdit = this.emptyEdit();
  editErrors = false;

  private emptyEdit(): BomLineEdit {
    return { code: '', description: '', uom: '', category: '', qtyPerUnit: 0, scrapPct: 0, warehouse: '', bin: '', stage: '', alternate: '' };
  }

  stageKnown(stage: string): boolean {
    return this.stageNeeds().some((s) => s.stage === stage);
  }

  openEdit(r: Row): void {
    const l = r.l;
    this.edit = { code: l.code, description: l.description, uom: l.uom, category: l.category, qtyPerUnit: l.qtyPerUnit, scrapPct: l.scrapPct, warehouse: l.warehouse, bin: l.bin, stage: l.stage, alternate: l.alternate };
    this.editErrors = false;
    this.editRow = r;
  }

  saveEdit(): void {
    const r = this.editRow;
    const e = this.edit;
    if (!r) return;
    if (!e.code.trim() || !(Number(e.qtyPerUnit) > 0) || Number(e.scrapPct) < 0 || Number(e.scrapPct) > 100) {
      this.editErrors = true;
      return;
    }
    this.run(this.api.updateLine(r, e), `Could not save ${r.l.code}.`, () => (this.editRow = null));
  }

  mirStageChange(stage: string): void {
    this.mir.stage = stage;
    const st = this.plan()?.stages.find((s) => s.stage === stage);
    if (st) {
      this.mir.deliverTo = st.station;
      this.mir.neededBy = st.start;
    }
  }

  lineInvalid(m: MirLine): boolean {
    return m.pick && (!(m.qty > 0) || m.qty > m.open);
  }

  pickedCount(): number {
    return this.mir.lines.filter((m) => m.pick).length;
  }

  submitMir(): void {
    const picked = this.mir.lines.filter((m) => m.pick);
    if (!picked.length || picked.some((m) => this.lineInvalid(m)) || !this.mir.deliverTo || !this.mir.neededBy) {
      this.mirErrors = true;
      return;
    }
    const j = this.jobs().find((x) => x.code === this.mir.jobCode);
    if (!j || this.busy()) return;
    const call = this.api.createIssueRequest({
      jobOrderId: j.id,
      stage: this.mir.stage,
      deliverTo: this.mir.deliverTo,
      neededBy: this.mir.neededBy,
      priority: this.mir.priority,
      remarks: this.mir.remarks,
      lines: picked.map((m) => ({ bomLineId: m.id, quantity: Number(m.qty) }))
    });
    this.run(call, 'Could not send the material issue request.', () => this.mirOpen.set(false));
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.mirOpen()) this.mirOpen.set(false);
    else if (this.editRow) this.editRow = null;
    else this.toast = '';
  }

  private emptyMir(): MirForm {
    return { jobCode: '', stage: '', deliverTo: '', neededBy: '', priority: 'Normal', remarks: '', lines: [] };
  }

  /** Runs a write with the busy flag, shows the API's message and reloads the scope and BOM. */
  private run(call: Observable<string>, fallback: string, done?: () => void): void {
    if (this.busy()) return;
    this.busy.set(true);
    call.subscribe({
      next: (message) => {
        this.busy.set(false);
        done?.();
        this.showToast(message);
        this.load();
      },
      error: (err) => {
        this.busy.set(false);
        this.showToast(this.auth.errorMessage(err, fallback), true);
      }
    });
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
