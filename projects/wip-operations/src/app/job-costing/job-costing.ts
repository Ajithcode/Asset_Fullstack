import { AuthService, SiteScopeService } from 'shared-ui';
import { Component, DestroyRef, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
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
  Pencil,
  Plus,
  Recycle,
  RefreshCw,
  RotateCcw,
  Scale,
  Search,
  Send,
  TrendingDown,
  TrendingUp,
  Trash2,
  TriangleAlert,
  Users,
  Wallet,
  X
} from 'lucide-angular';
import { Observable } from 'rxjs';
import { Band, COST_ELEMENTS, CostElement, CostStatus, ELEMENT_SOURCE, JobCalc } from './job-costing.data';
import {
  ApiJobCalc,
  JobCostKpis,
  JobCostSummary,
  JobCostingApiService,
  SaveCostLineRequest,
  SaveCostLossRequest,
  SaveJobCostRequest,
  costStamp
} from './job-costing-api.service';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type DrawerTab = 'breakdown' | 'lines' | 'variance';

/** Sheet header form (PUT /api/job-costing/{jobId}). */
interface SheetForm {
  period: string;
  percentComplete: number | null;
  completedQuantity: number | null;
  qualityAllowance: number | null;
  committed: number | null;
  overheadBasis: string;
  overheadStandardRate: number | null;
  overheadActualRate: number | null;
  overheadPool: string;
  currency: string;
}

type CostDialog =
  | { kind: 'sheet'; jobOrderId: string; code: string; f: SheetForm; start: SheetForm }
  | { kind: 'line'; jobOrderId: string; code: string; lineId: string; source: string | null; f: SaveCostLineRequest }
  | { kind: 'loss'; jobOrderId: string; code: string; lossId: string | null; f: SaveCostLossRequest };

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');
const sum = (list: number[]) => list.reduce((a, b) => a + b, 0);

@Component({
  selector: 'app-job-costing',
  standalone: true,
  imports: [NgClass, FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './job-costing.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './job-costing.css', '../shared/wip-purple-theme.css']
})
export class JobCosting implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(JobCostingApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly icons = {
    Calculator, ChartColumn, ChartLine, Coins, Cog, Download, ExternalLink, Eye, Factory, Info, Layers, Lock, LockOpen, Package, Pencil, Plus,
    Recycle, RefreshCw, RotateCcw, Scale, Search, Send, TrendingDown, TrendingUp, Trash2, TriangleAlert, Users, Wallet, X
  };
  readonly overheadBases = ['Labour hours', 'Machine hours'];
  readonly lossKinds = ['Rework', 'Scrap'];

  readonly elements = COST_ELEMENTS;
  readonly elementSource = ELEMENT_SOURCE;
  readonly bands: Band[] = ['Under', 'On budget', 'Over'];
  jobs: { code: string }[] = [];
  statuses: string[] = [];
  workCenters: { id: string; code: string; name: string }[] = [];
  periods: string[] = [];
  private allWorkCenters: { id: string; code: string; name: string }[] = [];

  // ===== State =====
  readonly costs = signal<ApiJobCalc[]>([]);
  readonly lastCalc = signal('—');
  private serverKpis: JobCostKpis | null = null;
  loading = false;
  error = '';
  busy = false;
  readonly fJob = signal('');
  readonly fStatus = signal('');
  readonly fWc = signal('');
  readonly fPeriod = signal('');
  readonly fBand = signal('');
  readonly search = signal('');
  readonly selected = signal<string | null>(null);
  readonly tab = signal<DrawerTab>('breakdown');
  /** GET /summary for the work center filter: element totals, band counts and sheet statuses. */
  readonly summary = signal<JobCostSummary | null>(null);
  dialog: CostDialog | null = null;
  showErrors = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  constructor() {
    this.api
      .options()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (o) => {
          this.allWorkCenters = o.workCenters ?? [];
          this.applyLists(this.costs());
          this.costs.set(this.costs().map((c) => this.withWc(c)));
        },
        error: () => undefined
      });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  load(after?: () => void): void {
    this.loading = true;
    this.error = '';
    this.api
      .list()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ kpis, rows }) => {
          this.serverKpis = kpis;
          this.lastCalc.set(costStamp(kpis?.lastCalculatedAt));
          const list = rows.map((r) => this.withWc(r));
          this.applyLists(list);
          this.costs.set(list);
          this.loading = false;
          this.loadSummary();
          const code = this.selected();
          if (code) {
            const row = list.find((r) => r.code === code);
            if (row) this.fetchDetail(row.jobOrderId);
            else this.selected.set(null);
          }
          after?.();
        },
        error: (err) => {
          this.loading = false;
          this.error = this.auth.errorMessage(err, 'Could not load job costs.');
        }
      });
  }

  /** Work center id the API filters by (the screen filters by code). */
  private wcId(code: string): string {
    return code ? this.allWorkCenters.find((w) => w.code === code)?.id ?? code : '';
  }

  /** GET /summary – element totals, band counts and sheet statuses for the work center filter. */
  loadSummary(): void {
    this.api
      .summary(this.wcId(this.fWc()))
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (s) => this.summary.set(s),
        error: (err) => {
          this.summary.set(null);
          this.showToast(this.auth.errorMessage(err, 'Could not load the job cost summary.'), true);
        }
      });
  }

  setWc(code: string): void {
    this.fWc.set(code);
    this.loadSummary();
  }

  /** Work center code of a row (the API gives the job's work center id or code). */
  private withWc<T extends JobCalc>(r: T): T {
    const w = this.allWorkCenters.find((x) => x.id === r.workCenter || x.code === r.workCenter);
    return w ? { ...r, workCenter: w.code } : r;
  }

  private applyLists(list: ApiJobCalc[]): void {
    this.jobs = list.map((r) => ({ code: r.code }));
    this.statuses = [...new Set(list.map((r) => r.jobStatus).filter((s) => !!s))];
    this.workCenters = this.allWorkCenters.filter((w) => list.some((r) => r.workCenter === w.code));
    this.periods = [...new Set(list.map((r) => r.c.period).filter((p) => !!p))];
  }

  private fetchDetail(jobOrderId: string): void {
    this.api
      .get(jobOrderId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (d) => this.replace(d),
        error: (err) => this.showToast(this.auth.errorMessage(err, 'Could not load the cost detail.'), true)
      });
  }

  private replace(d: ApiJobCalc): void {
    const row = this.withWc(d);
    this.costs.update((list) => list.map((c) => (c.jobOrderId === row.jobOrderId ? row : c)));
  }

  private row(code: string): ApiJobCalc | undefined {
    return this.costs().find((c) => c.code === code);
  }

  // ===== Derived =====

  readonly calcs = computed(() => this.costs().filter((c) => this.siteScope.matches(wipJobSite(c.code))));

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
      rework: this.serverKpis?.rework ?? 0,
      scrap: this.serverKpis?.scrap ?? 0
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
    this.loadSummary();
  }

  view(code: string): void {
    this.selected.set(code);
    this.tab.set('breakdown');
    const row = this.row(code);
    if (row) this.fetchDetail(row.jobOrderId);
  }
  close(): void {
    this.selected.set(null);
  }

  /** CSV built by GET /api/job-costing/export with the band, work center and search filters. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    this.api
      .exportCsv({ band: this.fBand(), workCenter: this.wcId(this.fWc()), search: this.search().trim() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          this.busy = false;
          const d = new Date();
          const name = `job-costing-${d.getFullYear()}${pad(d.getMonth() + 1)}${pad(d.getDate())}.csv`;
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = name;
          a.click();
          URL.revokeObjectURL(url);
          this.showToast(`Exported job costs to ${name}.`);
        },
        error: (err) => {
          this.busy = false;
          this.showToast(this.auth.errorMessage(err, 'Could not export job costs.'), true);
        }
      });
  }

  // ===== Cost sheet edits (Open sheets only – the API answers 409 otherwise) =====

  editSheet(o: ApiJobCalc): void {
    const f: SheetForm = {
      period: o.c.period,
      percentComplete: o.c.pctComplete,
      completedQuantity: o.c.completedQty,
      qualityAllowance: o.c.qualityAllowance,
      committed: o.c.committed,
      overheadBasis: o.c.overhead.basis,
      overheadStandardRate: o.c.overhead.stdRate,
      overheadActualRate: o.c.overhead.rate,
      overheadPool: o.c.overhead.pool,
      currency: o.edit?.currency ?? ''
    };
    this.showErrors = false;
    this.dialog = { kind: 'sheet', jobOrderId: o.jobOrderId, code: o.code, f, start: { ...f } };
  }

  /** Line of the Cost Lines tab by element and position (same order as the API detail). */
  lineAt(o: ApiJobCalc, element: CostElement, index: number) {
    return o.edit?.lines.filter((l) => l.element === element)[index];
  }

  editLine(o: ApiJobCalc, element: CostElement, index: number): void {
    const l = this.lineAt(o, element, index);
    if (!l) return;
    const { lineId, source, ...f } = l;
    this.showErrors = false;
    this.dialog = { kind: 'line', jobOrderId: o.jobOrderId, code: o.code, lineId, source, f: { ...f } };
  }

  editLoss(o: ApiJobCalc, index: number | null): void {
    const x = index === null ? undefined : o.edit?.losses[index];
    if (index !== null && !x) return;
    this.showErrors = false;
    this.dialog = {
      kind: 'loss',
      jobOrderId: o.jobOrderId,
      code: o.code,
      lossId: x?.lossId ?? null,
      f: x
        ? { kind: x.kind, reference: x.reference, stage: x.stage, quantity: x.quantity, cost: x.cost, reason: x.reason }
        : { kind: 'Rework', reference: null, stage: null, quantity: null, cost: null, reason: null }
    };
  }

  deleteLoss(o: ApiJobCalc, index: number): void {
    const x = o.edit?.losses[index];
    if (!x || this.busy || !confirm(`Delete ${x.kind.toLowerCase()} ${x.reference || ''} from ${o.code}?`)) return;
    this.save(this.api.deleteLoss(o.jobOrderId, x.lossId), `${x.kind} removed from ${o.code}.`, `Could not delete the ${x.kind.toLowerCase()} entry.`);
  }

  closeDialog(): void {
    this.dialog = null;
  }

  saveDialog(): void {
    const d = this.dialog;
    if (!d || this.busy) return;
    this.showErrors = true;
    if (d.kind === 'sheet') {
      const f = d.f;
      if (f.percentComplete !== null && (f.percentComplete < 0 || f.percentComplete > 100)) return;
      // Only changed fields are sent – the API keeps every null field as it is.
      const s = d.start;
      const pick = <T>(now: T, was: T): T | null => (now === was || now === '' ? null : now);
      const body: SaveJobCostRequest = {
        period: pick(f.period.trim(), s.period),
        percentComplete: pick(f.percentComplete, s.percentComplete),
        completedQuantity: pick(f.completedQuantity, s.completedQuantity),
        qualityAllowance: pick(f.qualityAllowance, s.qualityAllowance),
        committed: pick(f.committed, s.committed),
        overheadBasis: pick(f.overheadBasis, s.overheadBasis),
        overheadStandardRate: pick(f.overheadStandardRate, s.overheadStandardRate),
        overheadActualRate: pick(f.overheadActualRate, s.overheadActualRate),
        overheadPool: pick(f.overheadPool.trim(), s.overheadPool),
        currency: pick(f.currency.trim(), s.currency)
      };
      this.save(this.api.update(d.jobOrderId, body), `Cost sheet of ${d.code} saved.`, `Could not save the cost sheet of ${d.code}.`);
    } else if (d.kind === 'line') {
      if (!d.f.reference?.trim()) return;
      this.save(this.api.updateLine(d.jobOrderId, d.lineId, { ...d.f, reference: d.f.reference.trim() }), `${d.f.element} line ${d.f.reference.trim()} saved.`, 'Could not save the cost line.');
    } else {
      if (d.f.cost === null || d.f.cost < 0) return;
      const call = d.lossId ? this.api.updateLoss(d.jobOrderId, d.lossId, d.f) : this.api.addLoss(d.jobOrderId, d.f);
      this.save(call, `${d.f.kind} ${d.lossId ? 'updated' : 'booked'} on ${d.code}.`, `Could not save the ${d.f.kind.toLowerCase()} entry.`);
    }
  }

  /** Runs a sheet / line / loss change, then re-reads the list and the open detail (line and loss answers carry no trend). */
  private save(call: Observable<unknown>, done: string, fail: string): void {
    this.busy = true;
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.dialog = null;
        this.showToast(done);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, fail), true);
      }
    });
  }

  recalcAll(): void {
    if (this.busy) return;
    this.busy = true;
    this.api
      .recalculateAll()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.busy = false;
          this.showToast(res?.message || 'Job costs recalculated.');
          this.load();
        },
        error: (err) => {
          this.busy = false;
          this.showToast(this.auth.errorMessage(err, 'Could not recalculate job costs.'), true);
        }
      });
  }

  recalcOne(code: string): void {
    const row = this.row(code);
    if (!row || this.busy) return;
    this.busy = true;
    this.api
      .recalculate(row.jobOrderId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (d) => {
          this.busy = false;
          this.replace(d);
          this.lastCalc.set(d.c.lastCalc);
          this.showToast(`${code} recalculated at ${d.c.lastCalc}.`);
        },
        error: (err) => {
          this.busy = false;
          this.showToast(this.auth.errorMessage(err, `Could not recalculate ${code}.`), true);
        }
      });
  }

  toggleLock(r: JobCalc): void {
    if (r.c.status === 'Posted') return;
    const row = this.row(r.code);
    if (!row) return;
    const lock = r.c.status === 'Open';
    this.act(lock ? this.api.lock(row.jobOrderId) : this.api.unlock(row.jobOrderId), lock ? `Could not lock ${r.code}.` : `Could not reopen ${r.code}.`);
  }

  postErp(r: JobCalc): void {
    if (r.c.status !== 'Locked') {
      this.showToast(`Lock / close the job cost of ${r.code} before posting to ERP.`, true);
      return;
    }
    const row = this.row(r.code);
    if (row) this.act(this.api.postErp(row.jobOrderId), `Could not post ${r.code} to ERP.`);
  }

  /** Runs a lock / unlock / post call, shows the API message and reloads. */
  private act(call: ReturnType<JobCostingApiService['lock']>, fail: string): void {
    if (this.busy) return;
    this.busy = true;
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.busy = false;
        if (res?.message) this.showToast(res.message);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, fail), true);
      }
    });
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.dialog) this.closeDialog();
    else if (this.selected()) this.close();
    else this.toast = '';
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
