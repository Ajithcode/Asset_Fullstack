import { SiteScopeService } from 'shared-ui';
import { Component, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  Calculator,
  ChartColumn,
  ChartLine,
  Coins,
  Cog,
  Download,
  ExternalLink,
  Eye,
  Factory,
  Info,
  Layers,
  Lock,
  LockOpen,
  Package,
  Recycle,
  RefreshCw,
  RotateCcw,
  Scale,
  Search,
  Send,
  TrendingDown,
  TrendingUp,
  TriangleAlert,
  Users,
  Wallet,
  X
} from 'lucide-angular';
import { WIP_JOBS, WORK_CENTERS, WipJobStatus, jobRef, templateRef } from '../shared/wip-reference.data';
import {
  COST_ELEMENTS,
  CostElement,
  CostStatus,
  ELEMENT_SOURCE,
  JOB_COSTS,
  JobCost,
  LabourLine,
  MachineLine,
  MaterialLine
} from './job-costing.data';
import { rdm } from '../shared/wip-dates';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type Band = 'Under' | 'On budget' | 'Over';
type DrawerTab = 'breakdown' | 'lines' | 'variance';

/** Cost figures for one line or element (INR) */
interface Calc {
  /** Estimate for the full job (standard x planned qty) */
  budget: number;
  /** Standard allowed for the work done (standard x equivalent units) */
  std: number;
  actual: number;
  /** Price / rate / spending variance */
  price: number;
  /** Usage / efficiency variance */
  usage: number;
  /** Remaining estimate to complete */
  remaining: number;
  stdQty: number;
}

interface ElemRow extends Calc {
  el: CostElement;
  eac: number;
  variance: number;
}

interface StageRow {
  stage: string;
  std: number;
  actual: number;
}

interface JobCalc {
  c: JobCost;
  code: string;
  name: string;
  templateCode: string;
  templateName: string;
  product: string;
  workCenter: string;
  jobStatus: WipJobStatus;
  plannedQty: number;
  uom: string;
  ext: string;
  eq: number;
  budget: number;
  std: number;
  actual: number;
  remaining: number;
  eac: number;
  variance: number;
  variancePct: number;
  band: Band;
  cpu: number | null;
  stdCpu: number;
  copq: number;
  elems: ElemRow[];
  stages: StageRow[];
  mats: { l: MaterialLine; r: Calc }[];
  labs: { l: LabourLine; r: Calc }[];
  macs: { l: MachineLine; r: Calc }[];
  ohBase: number;
  ohStdBase: number;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');
const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));
const sum = (list: number[]) => list.reduce((a, b) => a + b, 0);

function lineCalc(perUnit: number, stdPrice: number, qty: number, price: number, planned: number, eq: number, material: boolean, done: boolean): Calc {
  const stdQty = perUnit * eq;
  let remQty = 0;
  if (!done) {
    if (material) {
      remQty = Math.max(0, perUnit * planned - qty);
    } else {
      const eff = stdQty > 0 && qty > 0 ? clamp(qty / stdQty, 0.8, 1.5) : 1;
      remQty = perUnit * (planned - eq) * eff;
    }
  }
  return {
    budget: perUnit * planned * stdPrice,
    std: stdQty * stdPrice,
    actual: qty * price,
    price: (price - stdPrice) * qty,
    usage: (qty - stdQty) * stdPrice,
    remaining: remQty * (qty > 0 ? price : stdPrice),
    stdQty
  };
}

function total(list: Calc[]): Calc {
  return {
    budget: sum(list.map((x) => x.budget)),
    std: sum(list.map((x) => x.std)),
    actual: sum(list.map((x) => x.actual)),
    price: sum(list.map((x) => x.price)),
    usage: sum(list.map((x) => x.usage)),
    remaining: sum(list.map((x) => x.remaining)),
    stdQty: sum(list.map((x) => x.stdQty))
  };
}

function calcJob(c: JobCost): JobCalc {
  const j = jobRef(c.jobCode);
  const t = j ? templateRef(j.templateCode) : undefined;
  const planned = j ? j.plannedQty : 1;
  const eq = (planned * c.pctComplete) / 100;
  const done = c.pctComplete >= 100;

  const mats = c.materials.map((l) => ({ l, r: lineCalc(l.perUnit, l.stdPrice, l.actQty, l.actPrice, planned, eq, true, done) }));
  const labs = c.labour.map((l) => ({ l, r: lineCalc(l.perUnit, l.stdRate, l.hours, l.rate, planned, eq, false, done) }));
  const macs = c.machines.map((l) => ({ l, r: lineCalc(l.perUnit, l.stdRate, l.hours, l.rate, planned, eq, false, done) }));

  // Overhead absorbed on labour or machine hours
  const oh = c.overhead;
  const basis = oh.basis === 'Labour hours' ? labs : macs;
  const stdBasePerUnit = sum(basis.map((b) => b.l.perUnit));
  const base = sum(basis.map((b) => b.l.hours));
  const remBase = sum(basis.map((b) => (b.r.remaining > 0 ? b.r.remaining / (b.l.hours > 0 ? b.l.rate : b.l.stdRate) : 0)));
  const ohCalc: Calc = {
    budget: stdBasePerUnit * planned * oh.stdRate,
    std: stdBasePerUnit * eq * oh.stdRate,
    actual: base * oh.rate,
    price: (oh.rate - oh.stdRate) * base,
    usage: (base - stdBasePerUnit * eq) * oh.stdRate,
    remaining: remBase * oh.rate,
    stdQty: stdBasePerUnit * eq
  };

  const lossCost = sum(c.losses.map((x) => x.cost));
  const allowStd = (c.qualityAllowance * c.pctComplete) / 100;
  const qCalc: Calc = {
    budget: c.qualityAllowance,
    std: allowStd,
    actual: lossCost,
    price: 0,
    usage: lossCost - allowStd,
    remaining: done ? 0 : c.qualityAllowance - allowStd,
    stdQty: 0
  };

  const parts: Record<CostElement, Calc> = {
    Material: total(mats.map((m) => m.r)),
    Labour: total(labs.map((m) => m.r)),
    Machine: total(macs.map((m) => m.r)),
    Overhead: ohCalc,
    'Rework & Scrap': qCalc
  };
  const elems: ElemRow[] = COST_ELEMENTS.map((el) => {
    const p = parts[el];
    return { ...p, el, eac: p.actual + p.remaining, variance: p.actual - p.std };
  });
  const all = total(elems);
  const eac = all.actual + all.remaining;
  const variance = eac - all.budget;
  const variancePct = all.budget ? (variance / all.budget) * 100 : 0;

  // Cost by process stage; overhead follows the basis hours of each stage
  const stages = new Map<string, StageRow>();
  const add = (stage: string, std: number, actual: number) => {
    const s = stages.get(stage) || { stage, std: 0, actual: 0 };
    s.std += std;
    s.actual += actual;
    stages.set(stage, s);
  };
  [...mats, ...labs, ...macs].forEach((m) => add(m.l.stage, m.r.std, m.r.actual));
  const baseStd = sum(basis.map((b) => b.r.stdQty));
  basis.forEach((b) => add(b.l.stage, baseStd ? (ohCalc.std * b.r.stdQty) / baseStd : 0, base ? (ohCalc.actual * b.l.hours) / base : 0));
  c.losses.forEach((x) => add(x.stage, 0, x.cost));
  if (allowStd > 0) add('Quality allowance (all stages)', allowStd, 0);

  return {
    c,
    code: c.jobCode,
    name: j ? j.name : c.jobCode,
    templateCode: j ? j.templateCode : '',
    templateName: t ? t.name : '',
    product: j ? j.product : '—',
    workCenter: j ? j.workCenter : '',
    jobStatus: j ? j.status : 'Draft',
    plannedQty: planned,
    uom: j ? j.uom : '',
    ext: j ? j.externalRef : '',
    eq,
    budget: all.budget,
    std: all.std,
    actual: all.actual,
    remaining: all.remaining,
    eac,
    variance,
    variancePct,
    band: variancePct > 5 ? 'Over' : variancePct < -5 ? 'Under' : 'On budget',
    cpu: eq > 0 ? all.actual / eq : null,
    stdCpu: all.budget / planned,
    copq: lossCost,
    elems,
    stages: [...stages.values()],
    mats,
    labs,
    macs,
    ohBase: base,
    ohStdBase: stdBasePerUnit * eq
  };
}

function stamp(d: Date): string {
  return `${pad(d.getDate())}-${MONTHS[d.getMonth()]}-${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

@Component({
  selector: 'app-job-costing',
  standalone: true,
  imports: [NgClass, FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './job-costing.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './job-costing.css', '../shared/wip-purple-theme.css']
})
export class JobCosting implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = {
    Calculator, ChartColumn, ChartLine, Coins, Cog, Download, ExternalLink, Eye, Factory, Info, Layers, Lock, LockOpen, Package,
    Recycle, RefreshCw, RotateCcw, Scale, Search, Send, TrendingDown, TrendingUp, TriangleAlert, Users, Wallet, X
  };

  readonly elements = COST_ELEMENTS;
  readonly elementSource = ELEMENT_SOURCE;
  readonly bands: Band[] = ['Under', 'On budget', 'Over'];
  readonly jobs = WIP_JOBS.filter((j) => JOB_COSTS.some((c) => c.jobCode === j.code));
  readonly statuses = [...new Set(this.jobs.map((j) => j.status))];
  readonly workCenters = WORK_CENTERS.filter((w) => this.jobs.some((j) => j.workCenter === w.code));
  readonly periods = [...new Set(JOB_COSTS.map((c) => c.period))];

  // ===== State =====
  readonly costs = signal<JobCost[]>(JOB_COSTS.map((c) => ({ ...c })));
  readonly lastCalc = signal(rdm('18-Nov-2026 08:30'));
  readonly fJob = signal('');
  readonly fStatus = signal('');
  readonly fWc = signal('');
  readonly fPeriod = signal('');
  readonly fBand = signal('');
  readonly search = signal('');
  readonly selected = signal<string | null>(null);
  readonly tab = signal<DrawerTab>('breakdown');

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private jvNo = 10418;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Derived =====

  readonly calcs = computed(() => this.costs().filter((c) => this.siteScope.matches(wipJobSite(c.jobCode))).map(calcJob));

  readonly rows = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.calcs().filter(
      (r) =>
        (!this.fJob() || r.code === this.fJob()) &&
        (!this.fStatus() || r.jobStatus === this.fStatus()) &&
        (!this.fWc() || r.workCenter === this.fWc()) &&
        (!this.fPeriod() || r.c.period === this.fPeriod()) &&
        (!this.fBand() || r.band === this.fBand()) &&
        (!q || `${r.code} ${r.name} ${r.product} ${r.templateCode} ${r.templateName} ${r.ext}`.toLowerCase().includes(q))
    );
  });

  readonly kpi = computed(() => {
    const rows = this.rows();
    const est = sum(rows.map((r) => r.budget));
    const eac = sum(rows.map((r) => r.eac));
    const withUnits = rows.filter((r) => r.cpu !== null);
    return {
      actual: sum(rows.map((r) => r.actual)),
      est,
      variance: eac - est,
      variancePct: est ? ((eac - est) / est) * 100 : 0,
      avgCpu: withUnits.length ? sum(withUnits.map((r) => r.cpu || 0)) / withUnits.length : 0,
      avgStdCpu: withUnits.length ? sum(withUnits.map((r) => r.stdCpu)) / withUnits.length : 0,
      over: rows.filter((r) => r.band === 'Over').length,
      copq: sum(rows.map((r) => r.copq)),
      rework: sum(rows.map((r) => sum(r.c.losses.filter((x) => x.kind === 'Rework').map((x) => x.cost)))),
      scrap: sum(rows.map((r) => sum(r.c.losses.filter((x) => x.kind === 'Scrap').map((x) => x.cost))))
    };
  });

  readonly open = computed(() => {
    const code = this.selected();
    return code ? this.calcs().find((r) => r.code === code) || null : null;
  });

  /** Stacked bars: cost by element for estimate, EAC, standard for work done and actual */
  readonly stacks = computed(() => {
    const o = this.open();
    if (!o) return [];
    const bars: { label: string; key: 'budget' | 'eac' | 'std' | 'actual' }[] = [
      { label: 'Estimate (full job)', key: 'budget' },
      { label: 'Estimate at completion', key: 'eac' },
      { label: 'Standard for work done', key: 'std' },
      { label: 'Actual to date', key: 'actual' }
    ];
    const max = Math.max(1, o.budget, o.eac, o.std, o.actual);
    return bars.map((b) => {
      const segs = o.elems.map((e) => ({ el: e.el, v: e[b.key], w: (Math.max(0, e[b.key]) / max) * 100 }));
      return { label: b.label, total: sum(segs.map((s) => s.v)), segs };
    });
  });

  /** Largest absolute variance among elements, for the diverging bars */
  readonly maxVar = computed(() => {
    const o = this.open();
    if (!o) return 1;
    return Math.max(1, ...o.elems.flatMap((e) => [Math.abs(e.price), Math.abs(e.usage)]));
  });

  /** Cumulative cost trend over the job's days (SVG coordinates) */
  readonly trend = computed(() => {
    const o = this.open();
    if (!o) return null;
    const W = 560;
    const H = 190;
    const L = 52;
    const R = 12;
    const T = 12;
    const B = 26;
    const daily = o.c.daily;
    const days = Math.max(o.c.plannedDays, daily.length, 1);
    const maxY = Math.max(1, o.budget, o.eac, o.actual) * 1.08;
    const x = (d: number) => L + (d / days) * (W - L - R);
    const y = (v: number) => T + (1 - v / maxY) * (H - T - B);
    const wsum = sum(daily) || 1;
    let cum = 0;
    const pts = [{ d: 0, v: 0 }, ...daily.map((w, i) => ({ d: i + 1, v: (cum += (w / wsum) * o.actual) }))];
    const last = pts[pts.length - 1];
    const [yy, mm, dd] = o.c.start.split('-').map(Number);
    const ticks = Array.from({ length: days }, (_, i) => {
      const dt = new Date(Date.UTC(yy, mm - 1, dd + i));
      return { x: x(i + 0.5), label: `${pad(dt.getUTCDate())}-${MONTHS[dt.getUTCMonth()]}` };
    });
    return {
      W,
      H,
      L,
      R,
      base: y(0),
      plan: `${x(0)},${y(0)} ${x(o.c.plannedDays)},${y(o.budget)}`,
      actual: daily.length ? pts.map((p) => `${x(p.d)},${y(p.v)}`).join(' ') : '',
      forecast: o.c.pctComplete < 100 && daily.length ? `${x(last.d)},${y(last.v)} ${x(days)},${y(o.eac)}` : '',
      dots: daily.length ? pts.slice(1).map((p, i) => ({ x: x(p.d), y: y(p.v), title: `${ticks[i] ? ticks[i].label : ''}: ${this.inr(p.v)}` })) : [],
      grid: [0, 0.5, 1].map((f) => ({ y: y(maxY * f), label: this.short(maxY * f) })),
      ticks
    };
  });

  // ===== Template helpers =====

  inr(n: number): string {
    return 'INR ' + Math.round(n).toLocaleString('en-US');
  }
  aed2(n: number): string {
    return n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }
  signed(n: number): string {
    const r = Math.round(n);
    return (r > 0 ? '+' : r < 0 ? '−' : '') + 'INR ' + Math.abs(r).toLocaleString('en-US');
  }
  pctS(n: number): string {
    return (n > 0.05 ? '+' : n < -0.05 ? '−' : '') + Math.abs(n).toFixed(1) + '%';
  }
  qty(n: number): string {
    return n.toLocaleString('en-US', { maximumFractionDigits: 2 });
  }
  short(n: number): string {
    return n >= 1000 ? (n / 1000).toFixed(n >= 10000 ? 0 : 1) + 'k' : String(Math.round(n));
  }
  varClass(n: number): string {
    return Math.round(n) > 0 ? 'c-bad' : Math.round(n) < 0 ? 'c-good' : '';
  }
  bandClass(b: Band): string {
    return b === 'Over' ? 'vb--over' : b === 'Under' ? 'vb--under' : 'vb--on';
  }
  elClass(el: CostElement): string {
    return 'el--' + el.split(' ')[0].toLowerCase();
  }
  stClass(s: string): string {
    return 'st--' + s.toLowerCase().replace(/\s+/g, '-');
  }
  costClass(s: CostStatus): string {
    return 'cs--' + s.toLowerCase();
  }
  priceLabel(el: CostElement): string {
    return el === 'Material' ? 'Price' : el === 'Overhead' ? 'Spending' : el === 'Rework & Scrap' ? '—' : 'Rate';
  }
  usageLabel(el: CostElement): string {
    return el === 'Material' ? 'Usage' : el === 'Rework & Scrap' ? 'Quality loss' : 'Efficiency';
  }
  /** Left / width (%) of a diverging bar centred at 50% */
  divLeft(v: number): number {
    return v < 0 ? 50 - this.divWidth(v) : 50;
  }
  divWidth(v: number): number {
    return (Math.abs(v) / this.maxVar()) * 50;
  }

  // ===== Actions =====

  resetFilters(): void {
    this.fJob.set('');
    this.fStatus.set('');
    this.fWc.set('');
    this.fPeriod.set('');
    this.fBand.set('');
    this.search.set('');
  }

  view(code: string): void {
    this.selected.set(code);
    this.tab.set('breakdown');
  }
  close(): void {
    this.selected.set(null);
  }

  exportCsv(): void {
    const head = ['Job', 'Name', 'Template', 'Period', 'Planned Qty', 'Completed Qty', 'UoM', 'Estimated (INR)', 'Actual to date (INR)', 'Committed (INR)', 'Remaining (INR)', 'EAC (INR)', 'Variance (INR)', 'Variance %', 'Cost per unit (INR)', '% Complete', 'Cost status'];
    const lines = this.rows().map((r) =>
      [r.code, r.name, r.templateCode, r.c.period, r.plannedQty, r.c.completedQty, r.uom, r.budget.toFixed(2), r.actual.toFixed(2), r.c.committed.toFixed(2), r.remaining.toFixed(2), r.eac.toFixed(2), r.variance.toFixed(2), r.variancePct.toFixed(1), r.cpu === null ? '' : r.cpu.toFixed(2), r.c.pctComplete, r.c.status]
        .map((v) => `"${String(v).replace(/"/g, '""')}"`)
        .join(',')
    );
    const blob = new Blob([[head.join(','), ...lines].join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'job-costing.csv';
    a.click();
    URL.revokeObjectURL(url);
    this.showToast(`Exported ${lines.length} job cost record(s) to job-costing.csv.`);
  }

  recalcAll(): void {
    const s = stamp(new Date());
    const n = this.costs().filter((c) => c.status === 'Open').length;
    this.costs.update((list) => list.map((c) => (c.status === 'Open' ? { ...c, lastCalc: s } : c)));
    this.lastCalc.set(s);
    this.showToast(`Recalculated ${n} open job(s) from Material Consumption, labour bookings and machine run hours. Locked / posted jobs were skipped.`);
  }

  recalcOne(code: string): void {
    const s = stamp(new Date());
    this.patch(code, { lastCalc: s });
    this.lastCalc.set(s);
    this.showToast(`${code} recalculated at ${s}.`);
  }

  toggleLock(r: JobCalc): void {
    if (r.c.status === 'Posted') return;
    const lock = r.c.status === 'Open';
    this.patch(r.code, { status: lock ? 'Locked' : 'Open' });
    this.showToast(lock ? `${r.code} job cost locked and closed – actuals are frozen at ${this.inr(r.actual)}.` : `${r.code} job cost reopened.`);
  }

  postErp(r: JobCalc): void {
    if (r.c.status !== 'Locked') {
      this.showToast(`Lock / close the job cost of ${r.code} before posting to ERP.`, true);
      return;
    }
    const doc = `ERP-JV-26-${this.jvNo++}`;
    this.patch(r.code, { status: 'Posted', erpDoc: doc });
    this.showToast(`${r.code} posted to ERP as ${doc} – ${this.inr(r.actual)} WIP cost (variance ${this.signed(r.variance)}).`);
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.selected()) this.close();
    else this.toast = '';
  }

  private patch(code: string, p: Partial<JobCost>): void {
    this.costs.update((list) => list.map((c) => (c.jobCode === code ? { ...c, ...p } : c)));
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
