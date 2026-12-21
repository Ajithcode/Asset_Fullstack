import { SiteScopeService } from 'shared-ui';
import { Component, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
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
  RotateCcw,
  Search,
  Send,
  ShoppingCart,
  TriangleAlert,
  Truck,
  Warehouse,
  X
} from 'lucide-angular';
import { DataSource, WIP_JOBS, WORK_CENTERS, WipJobRef, jobRef, templateRef, workCenterRef } from '../shared/wip-reference.data';
import { ALTERNATES, BOM_LINES, BomLine, COLUMN_SOURCE, JOB_PLANS, JobMaterialPlan, MAT_CATEGORIES, MR_NOW } from './material-requirements.data';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type LineStatus = 'Fully Available' | 'Partial' | 'Shortage' | 'Issued';

interface Row {
  l: BomLine;
  required: number;
  shortage: number;
  status: LineStatus;
  hasChildren: boolean;
  /** Part of the requirement covered by reservation + issue, 0..100 */
  coverPct: number;
}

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

const DISCRETE = ['pcs', 'set', 'roll'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');
const r2 = (n: number) => Math.round(n * 100) / 100;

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
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = {
    ArrowLeftRight, Boxes, CalendarClock, ChevronDown, ChevronRight, CircleCheck, ClipboardList, ExternalLink, Info, Layers, ListTree, Lock,
    Package, PackageCheck, PackageX, RotateCcw, Search, Send, ShoppingCart, TriangleAlert, Truck, Warehouse, X
  };

  readonly workCenters = WORK_CENTERS;
  readonly categories = MAT_CATEGORIES;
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
  readonly lines = signal<BomLine[]>(BOM_LINES.map((l) => ({ ...l })));
  readonly jobCode = signal('JO-000785');
  readonly wc = signal('');
  readonly fStatus = signal('');
  readonly fCategory = signal('');
  readonly search = signal('');
  readonly collapsed = signal<string[]>([]);

  readonly mirOpen = signal(false);
  mir: MirForm = this.emptyMir();
  mirErrors = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private prNo = 3071;
  private mirNo = 5208;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Derived =====

  readonly nowLabel = this.dt(MR_NOW);

  /** Every BOM line with its required qty, shortage and status. */
  readonly allRows = computed<Row[]>(() => {
    const list = this.lines();
    const reqById = new Map<string, number>();
    return list.map((l) => {
      const j = jobRef(l.jobCode);
      const parentQty = l.parent ? reqById.get(l.parent) || 0 : j ? j.plannedQty : 0;
      let required = l.qtyPerUnit * parentQty * (1 + l.scrapPct / 100);
      required = DISCRETE.includes(l.uom) ? Math.ceil(r2(required)) : Math.ceil(required * 100 - 1e-6) / 100;
      reqById.set(l.id, required);
      const covered = l.issued + l.reserved + l.onHand;
      const shortage = r2(Math.max(0, required - covered));
      const status: LineStatus = l.issued >= required ? 'Issued' : shortage <= 0 ? 'Fully Available' : covered > 0 ? 'Partial' : 'Shortage';
      return {
        l,
        required,
        shortage,
        status,
        hasChildren: list.some((c) => c.parent === l.id),
        coverPct: required ? Math.min(100, Math.round(((l.issued + l.reserved) / required) * 100)) : 100
      };
    });
  });

  /** Jobs that have a BOM, limited by the work center filter. */
  readonly jobs = computed<WipJobRef[]>(() =>
    WIP_JOBS.filter((j) => JOB_PLANS.some((p) => p.jobCode === j.code) && (!this.wc() || j.workCenter === this.wc()) && this.siteScope.matches(wipSiteOf(j.location)))
  );

  readonly job = computed<WipJobRef | null>(() => this.jobs().find((j) => j.code === this.jobCode()) || this.jobs()[0] || null);
  readonly plan = computed<JobMaterialPlan | null>(() => {
    const j = this.job();
    return j ? JOB_PLANS.find((p) => p.jobCode === j.code) || null : null;
  });

  /** Lines of every job in the work center scope (KPIs and shortage panel). */
  readonly scopeRows = computed(() => {
    const codes = this.jobs().map((j) => j.code);
    return this.allRows().filter((r) => codes.includes(r.l.jobCode));
  });

  readonly jobRows = computed(() => {
    const j = this.job();
    return j ? this.allRows().filter((r) => r.l.jobCode === j.code) : [];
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

  readonly kpi = computed(() => {
    const rows = this.scopeRows();
    const n = rows.length || 1;
    return {
      jobs: this.jobs().length,
      lines: rows.length,
      shortages: rows.filter((r) => r.shortage > 0).length,
      reservedPct: Math.round(rows.reduce((s, r) => s + (r.required ? Math.min(1, (r.l.reserved + r.l.issued) / r.required) : 1), 0) / n * 100),
      issuedPct: Math.round(rows.reduce((s, r) => s + (r.required ? Math.min(1, r.l.issued / r.required) : 1), 0) / n * 100),
      awaiting: rows.filter((r) => r.l.reserved > 0 && r.l.issued < r.required).length
    };
  });

  readonly stageNeeds = computed<StageNeed[]>(() => {
    const p = this.plan();
    if (!p) return [];
    const rows = this.jobRows();
    return p.stages.map((s) => {
      const at = rows.filter((r) => r.l.stage === s.stage);
      const ready = at.filter((r) => r.status === 'Issued' || r.status === 'Fully Available').length;
      return { ...s, rows: at, ready, short: at.length - ready, readyPct: at.length ? Math.round((ready / at.length) * 100) : 100 };
    });
  });

  readonly shortages = computed<ShortRow[]>(() =>
    this.scopeRows()
      .filter((r) => r.shortage > 0)
      .map((r) => {
        const p = JOB_PLANS.find((x) => x.jobCode === r.l.jobCode);
        const st = p ? p.stages.find((s) => s.stage === r.l.stage) : undefined;
        const needBy = st ? st.start : p ? p.scheduledStart : MR_NOW;
        const ready = r.l.poEta ? toMin(r.l.poEta) : Infinity;
        return { r, job: r.l.jobCode, needBy, impactMin: ready === Infinity ? -1 : Math.max(0, ready - Math.max(toMin(needBy), toMin(MR_NOW))) };
      })
      .sort((a, b) => (a.job === this.jobCode() ? 0 : 1) - (b.job === this.jobCode() ? 0 : 1) || (b.impactMin < 0 ? 1e9 : b.impactMin) - (a.impactMin < 0 ? 1e9 : a.impactMin))
  );

  readonly jobStats = computed(() => {
    const map = new Map<string, { lines: number; short: number; issuedPct: number }>();
    for (const j of this.jobs()) {
      const rows = this.allRows().filter((r) => r.l.jobCode === j.code);
      map.set(j.code, {
        lines: rows.length,
        short: rows.filter((r) => r.shortage > 0).length,
        issuedPct: rows.length ? Math.round((rows.filter((r) => r.status === 'Issued').length / rows.length) * 100) : 0
      });
    }
    return map;
  });

  // ===== Template helpers =====

  stat(code: string): { lines: number; short: number; issuedPct: number } {
    return this.jobStats().get(code) || { lines: 0, short: 0, issuedPct: 0 };
  }
  templateName(code: string): string {
    const t = templateRef(code);
    return t ? `${t.code} · ${t.name}` : code;
  }
  wcName(code: string): string {
    const w = workCenterRef(code);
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
    const a = ALTERNATES.find((x) => x.code === code);
    return a ? `${a.description} · ${this.num(a.onHand)} on hand · ${a.note}` : code;
  }
  canReserve(r: Row): boolean {
    return r.l.onHand > 0 && r.l.issued + r.l.reserved < r.required;
  }

  // ===== Actions =====

  pickJob(code: string): void {
    this.jobCode.set(code);
    this.collapsed.set([]);
  }
  pickWc(code: string): void {
    this.wc.set(code);
    const first = this.jobs()[0];
    if (first && !this.jobs().some((j) => j.code === this.jobCode())) this.jobCode.set(first.code);
  }
  toggle(id: string): void {
    this.collapsed.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
  }
  resetFilters(): void {
    this.wc.set('');
    this.fStatus.set('');
    this.fCategory.set('');
    this.search.set('');
  }

  reserve(r: Row): void {
    const qty = r2(Math.min(r.l.onHand, r.required - r.l.issued - r.l.reserved));
    if (qty <= 0) return;
    this.patch(r.l.id, { reserved: r2(r.l.reserved + qty), onHand: r2(r.l.onHand - qty) });
    this.showToast(`Reserved ${this.num(qty)} ${r.l.uom} of ${r.l.code} for ${r.l.jobCode} in ${r.l.warehouse} / ${r.l.bin}.`);
  }

  reserveAll(): void {
    const todo = this.jobRows().filter((r) => this.canReserve(r));
    if (!todo.length) {
      this.showToast('Nothing to reserve – all available stock is already reserved or issued.', true);
      return;
    }
    todo.forEach((r) => {
      const qty = r2(Math.min(r.l.onHand, r.required - r.l.issued - r.l.reserved));
      this.patch(r.l.id, { reserved: r2(r.l.reserved + qty), onHand: r2(r.l.onHand - qty) });
    });
    this.showToast(`Stock reserved for ${todo.length} material line(s) of ${this.jobCode()}.`);
  }

  substitute(r: Row): void {
    const a = ALTERNATES.find((x) => x.code === r.l.alternate);
    if (!a) return;
    this.patch(r.l.id, {
      code: a.code,
      description: a.description,
      onHand: a.onHand,
      warehouse: a.warehouse,
      bin: a.bin,
      alternate: r.l.code,
      substitutedFrom: r.l.code,
      po: '',
      poEta: '',
      supplier: ''
    });
    this.showToast(`${r.l.code} substituted with alternate ${a.code} on ${r.l.jobCode} (${a.note}).`);
  }

  raisePr(r: Row): void {
    const id = `PR-${this.prNo++}`;
    this.patch(r.l.id, { pr: id });
    this.showToast(`Purchase requisition ${id} raised in ERP for ${this.num(r.shortage)} ${r.l.uom} of ${r.l.code} (needed for ${r.l.stage}).`);
  }

  openMir(only?: Row): void {
    const j = this.job();
    if (!j) return;
    const form = this.emptyMir();
    form.jobCode = j.code;
    const firstStage = this.plan()?.stages[0];
    form.deliverTo = firstStage ? firstStage.station : '';
    form.neededBy = firstStage ? firstStage.start : '';
    form.lines = this.jobRows()
      .filter((r) => r.l.issued < r.required)
      .map((r) => {
        const open = r2(r.required - r.l.issued);
        return { id: r.l.id, code: r.l.code, description: r.l.description, uom: r.l.uom, open, qty: r2(Math.min(open, r.l.reserved || open)), pick: only ? only.l.id === r.l.id : r.l.reserved > 0 };
      });
    if (only) {
      form.stage = only.l.stage;
      const st = this.plan()?.stages.find((s) => s.stage === only.l.stage);
      if (st) {
        form.deliverTo = st.station;
        form.neededBy = st.start;
      }
    }
    this.mir = form;
    this.mirErrors = false;
    this.mirOpen.set(true);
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
    const id = `MIR-${this.mirNo++}`;
    picked.forEach((m) => this.patch(m.id, { mir: id }));
    this.mirOpen.set(false);
    this.showToast(`Material issue request ${id} sent to the warehouse – ${picked.length} line(s) for ${this.mir.jobCode}, deliver to ${this.mir.deliverTo} by ${this.dt(this.mir.neededBy)}.`);
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.mirOpen()) this.mirOpen.set(false);
    else this.toast = '';
  }

  private emptyMir(): MirForm {
    return { jobCode: '', stage: '', deliverTo: '', neededBy: '', priority: 'Normal', remarks: '', lines: [] };
  }

  private patch(id: string, p: Partial<BomLine>): void {
    this.lines.update((list) => list.map((l) => (l.id === id ? { ...l, ...p } : l)));
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
