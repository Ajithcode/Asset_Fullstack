import { AuthService, SiteScopeService } from 'shared-ui';
import { Component, DestroyRef, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable, catchError, forkJoin, of } from 'rxjs';
import {
  LucideAngularModule,
  Ban,
  Camera,
  ChartColumn,
  CircleCheck,
  CirclePause,
  CircleX,
  ClipboardCheck,
  FileWarning,
  Gauge,
  ImagePlus,
  Info,
  ListChecks,
  Pencil,
  Repeat,
  RotateCcw,
  Search,
  ShieldAlert,
  ShieldCheck,
  Trash2,
  TriangleAlert,
  Wrench,
  X
} from 'lucide-angular';
import { DataSource, QualityStatus, jobRef } from '../shared/wip-reference.data';
import { Check, Decision, DefectCode, Disposition, GateDef, GateResult, Ncr, NcrSeverity, RootCause } from './quality-gate.data';
import { FpyRow, GateForm, InspectionRow, ParetoRow, QualityGateApiService, QualitySummary, ReworkRow } from './quality-gate-api.service';
import { wipJobSite } from '../shared/wip-site';

type CheckEval = 'Pass' | 'Fail' | 'Pending';

interface Row {
  i: InspectionRow;
  gate: GateDef;
  done: number;
  total: number;
  fails: number;
  wait: number;
}

interface StageFpy {
  gate: GateDef;
  inspected: number;
  firstPass: number;
  failed: number;
  fpy: number;
}

interface ParetoBar {
  code: string;
  name: string;
  count: number;
  cum: number;
}

const pad = (n: number) => String(n).padStart(2, '0');
const FPY_TARGET = 95;

/** Auto-evaluate one checklist line: numeric lines against min / max, visual lines from the inspector's call. */
export function evalCheck(c: Check): CheckEval {
  if (c.kind === 'visual') return c.visual === '' ? 'Pending' : c.visual;
  const raw = c.measured.trim();
  if (raw === '') return 'Pending';
  const v = Number(raw.replace(',', '.'));
  if (!Number.isFinite(v)) return 'Pending';
  if (c.min !== null && v < c.min) return 'Fail';
  if (c.max !== null && v > c.max) return 'Fail';
  return 'Pass';
}

/**
 * Quality Gate & Rework. Data and actions go through the WIP quality API (/api/quality-gates):
 * gates, inspections (gate queue), checklist progress, decisions (NCR + rework order on Fail), rework steps,
 * re-inspection, first-pass yield and the defect Pareto.
 */
@Component({
  selector: 'app-quality-gate',
  standalone: true,
  imports: [NgClass, FormsModule, LucideAngularModule],
  templateUrl: './quality-gate.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './quality-gate.css', '../shared/wip-purple-theme.css']
})
export class QualityGate implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(QualityGateApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly icons = {
    Ban, Camera, ChartColumn, CircleCheck, CirclePause, CircleX, ClipboardCheck, FileWarning, Gauge, ImagePlus, Info, ListChecks, Pencil,
    Repeat, RotateCcw, Search, ShieldAlert, ShieldCheck, Trash2, TriangleAlert, Wrench, X
  };

  readonly results: GateResult[] = ['Pending', 'Pass', 'Fail', 'Hold', 'Conditional Pass'];
  readonly decisions: Decision[] = ['Pass', 'Fail', 'Hold', 'Conditional Pass'];
  readonly severities: NcrSeverity[] = ['Minor', 'Major', 'Critical'];
  readonly rootCauses: RootCause[] = ['Man', 'Machine', 'Method', 'Material', 'Measurement', 'Environment'];
  readonly dispositions: Disposition[] = ['Rework', 'Scrap', 'Use-as-is', 'Return to supplier'];
  readonly fpyTarget = FPY_TARGET;
  readonly legend: { code: DataSource; label: string }[] = [
    { code: 'FE', label: 'Entered by user' },
    { code: 'BE', label: 'Generated / calculated by WIP' },
    { code: 'FD', label: 'Field device (test rig, gauge, RFID)' },
    { code: 'CM', label: 'Other Asset360 module (Job Master, Process Routing, Materials)' },
    { code: 'EXT', label: 'ERP / MES / WMS / QMS' }
  ];

  // ===== Data from the API =====
  private readonly gateList = signal<GateDef[]>([]);
  private readonly defectList = signal<DefectCode[]>([]);
  private readonly jobList = signal<{ code: string; name: string }[]>([]);
  private readonly wcList = signal<{ code: string; name: string }[]>([]);
  private readonly summary = signal<QualitySummary | null>(null);
  private readonly fpyRows = signal<FpyRow[]>([]);
  private readonly paretoRows = signal<ParetoRow[]>([]);
  readonly inspections = signal<InspectionRow[]>([]);
  readonly ncrs = signal<Ncr[]>([]);
  readonly reworks = signal<ReworkRow[]>([]);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly detailLoading = signal(false);

  get gates(): GateDef[] {
    return this.gateList();
  }
  get defectCodes(): DefectCode[] {
    return this.defectList();
  }
  get jobs(): { code: string; name: string }[] {
    return this.jobList();
  }
  get workCenters(): { code: string; name: string }[] {
    return this.wcList();
  }

  readonly fJob = signal('');
  readonly fWc = signal('');
  readonly fGate = signal('');
  readonly fResult = signal('');
  readonly search = signal('');
  readonly rwOpenOnly = signal(true);

  // Inspection drawer
  readonly selId = signal('');
  readonly draft = signal<Check[]>([]);
  readonly evidence = signal<string[]>([]);
  readonly inspector = signal('');
  readonly decision = signal<Decision | ''>('');
  readonly remarks = signal('');
  private readonly reworkRoute = signal<string[]>([]);
  // NCR form (on Fail)
  readonly nDefect = signal('');
  readonly nSeverity = signal<NcrSeverity>('Major');
  readonly nRoot = signal<RootCause>('Machine');
  readonly nDisp = signal<Disposition>('Rework');
  readonly nQty = signal(1);
  readonly nWc = signal('');

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private imgNo = 1;

  constructor() {
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads gates, options, KPIs, FPY, Pareto, inspections, NCRs and rework orders. */
  load(): void {
    this.loading.set(true);
    this.error.set('');
    forkJoin({
      options: this.api.options(),
      gates: this.api.gates(),
      summary: this.api.summary(),
      fpy: this.api.fpy(),
      pareto: this.api.pareto(),
      inspections: this.api.inspections(),
      ncrs: this.api.ncrs(),
      reworks: this.api.reworks(),
      defects: this.api.defectCodes()
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => {
          this.defectList.set(r.options.defectCodes);
          this.jobList.set(r.options.jobs);
          this.wcList.set(r.options.workCenters);
          this.gateList.set(r.gates);
          this.summary.set(r.summary);
          this.fpyRows.set(r.fpy);
          this.paretoRows.set(r.pareto);
          this.inspections.set(r.inspections);
          this.ncrs.set(r.ncrs);
          this.reworks.set(r.reworks);
          this.defectMaster.set(r.defects);
          this.loading.set(false);
        },
        error: (err) => {
          this.error.set(this.auth.errorMessage(err, 'Could not load quality gate data. Check that the WIP service is running.'));
          this.loading.set(false);
        }
      });
  }

  // ===== Derived =====

  readonly allRows = computed<Row[]>(() =>
    this.inspections()
      .filter((i) => {
        const site = wipJobSite(i.jobCode);
        return !site || this.siteScope.matches(site);
      })
      .map((i) => ({ i, gate: this.gateOf(i.gate), done: i.done, total: i.total, fails: i.fails, wait: i.waitMin }))
  );

  readonly rows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const order: Record<string, number> = { Pending: 0, Hold: 1, Fail: 2, 'Conditional Pass': 3, Pass: 4 };
    return this.allRows()
      .filter(
        (r) =>
          (!this.fJob() || r.i.jobCode === this.fJob()) &&
          (!this.fWc() || r.gate.workCenter === this.fWc()) &&
          (!this.fGate() || r.i.gate === this.fGate()) &&
          (!this.fResult() || r.i.result === this.fResult()) &&
          (!q || `${r.i.id} ${r.i.itemId} ${r.i.jobCode} ${r.gate.code} ${r.gate.name} ${r.i.inspector} ${r.i.product}`.toLowerCase().includes(q))
      )
      .sort((a, b) => (order[a.i.result] ?? 9) - (order[b.i.result] ?? 9) || b.wait - a.wait);
  });

  readonly stageFpy = computed<StageFpy[]>(() =>
    this.fpyRows().map((f) => ({
      gate: this.gateOf(f.gateCode),
      inspected: f.inspected,
      firstPass: f.firstPass,
      failed: f.failed,
      fpy: f.fpy
    }))
  );

  readonly pareto = computed<ParetoBar[]>(() => this.paretoRows().map((b) => ({ code: b.code, name: b.name, count: b.count, cum: b.cumulativePercent })));
  readonly paretoMax = computed(() => Math.max(1, ...this.pareto().map((b) => b.count)));
  readonly paretoLine = computed(() => {
    const p = this.pareto();
    return p.map((b, i) => `${(((i + 0.5) / p.length) * 100).toFixed(2)},${100 - b.cum}`).join(' ');
  });

  readonly kpi = computed(() => {
    const s = this.summary();
    return {
      pending: s?.pendingInspections ?? 0,
      fpy: s?.firstPassYield ?? 0,
      failRate: s?.failRate ?? 0,
      hold: s?.onHold ?? 0,
      ncrs: s?.openNcrs ?? 0,
      rework: s?.openRework ?? 0,
      scrap: s?.scrapQuantity ?? 0
    };
  });

  readonly rwRows = computed(() => this.reworks().filter((r) => !this.rwOpenOnly() || r.status !== 'Closed'));

  // ===== Gates, NCRs and defect codes =====
  /** Defect code master from GET /defect-codes (with ids for edit / delete). */
  readonly defectMaster = signal<DefectCode[]>([]);
  readonly ncrOpenOnly = signal(true);
  readonly ncrRows = computed(() => this.ncrs().filter((n) => !this.ncrOpenOnly() || n.status !== 'Closed'));
  /** Defect code form: uid '' adds a new code. */
  defectForm = { uid: '', code: '', name: '', category: '' };
  defectErrors = false;

  // Add / Edit Gate (POST /gates, PUT /gates/{id})
  /** null = closed; uid '' = new gate. */
  gateEdit: { uid: string; form: GateForm } | null = null;
  gateErrors = '';

  openGate(g?: GateDef): void {
    this.gateErrors = '';
    this.gateEdit = {
      uid: g?.uid ?? '',
      form: {
        code: g?.code ?? '', name: g?.name ?? '', stage: g?.stage ?? '', station: g?.station ?? '', workCenter: g?.workCenter ?? '',
        reworkRoute: (g?.reworkRoute ?? []).join(', '),
        checks: (g?.checklist ?? []).map((c) => ({ ...c })),
      },
    };
  }

  wcKnown(code: string): boolean {
    return this.workCenters.some((w) => w.code === code);
  }

  addGateCheck(): void {
    this.gateEdit?.form.checks.push({ parameter: '', spec: '', kind: 'Numeric', min: null, max: null, unit: '', source: '', defectCode: '' });
  }

  removeGateCheck(i: number): void {
    this.gateEdit?.form.checks.splice(i, 1);
  }

  /** Same rules as the API: code and name required; each check needs a parameter, a numeric one a limit, and min ≤ max. */
  saveGate(): void {
    const e = this.gateEdit;
    if (!e) return;
    const f = e.form;
    const num = (v: number | null) => (v === null || String(v) === '' ? null : Number(v));
    let error = !f.code.trim() || !f.name.trim() ? 'Gate code and name are required.' : '';
    for (const [n, c] of f.checks.entries()) {
      if (error) break;
      const lo = num(c.min);
      const hi = num(c.max);
      if (!c.parameter.trim()) error = `Check ${n + 1}: parameter is required.`;
      else if (c.kind === 'Numeric' && lo === null && hi === null) error = `${c.parameter}: give a min and / or max limit.`;
      else if (c.kind === 'Numeric' && lo !== null && hi !== null && lo > hi) error = `${c.parameter}: min is above max.`;
    }
    this.gateErrors = error;
    if (error) return;
    this.run(this.api.saveGate(e.uid, f), () => {
      this.showToast(`${f.code.trim().toUpperCase()} ${e.uid ? 'saved' : 'added'}.`);
      this.gateEdit = null;
      this.load();
    });
  }

  /** DELETE /gates/{id} */
  deleteGate(g: GateDef): void {
    if (!g.uid || !window.confirm(`Delete quality gate ${g.code} – ${g.name}?`)) return;
    this.run(this.api.deleteGate(g.uid), () => {
      this.showToast(`${g.code} deleted.`);
      if (this.fGate() === g.code) this.fGate.set('');
      this.load();
    });
  }

  /** POST /ncrs/{id}/close */
  closeNcr(n: Ncr): void {
    if (!n.uid) return;
    const remarks = window.prompt(`Closing remarks for ${n.id} (optional):`);
    if (remarks === null) return;
    this.run(this.api.closeNcr(n.uid, remarks), () => {
      this.showToast(`${n.id} closed.`);
      this.load();
    });
  }

  editDefect(d: DefectCode): void {
    this.defectForm = { uid: d.uid ?? '', code: d.code, name: d.name, category: d.category ?? '' };
    this.defectErrors = false;
  }

  resetDefect(): void {
    this.defectForm = { uid: '', code: '', name: '', category: '' };
    this.defectErrors = false;
  }

  /** POST /defect-codes or PUT /defect-codes/{id} */
  saveDefect(): void {
    const f = this.defectForm;
    if (!f.code.trim() || !f.name.trim()) {
      this.defectErrors = true;
      return;
    }
    const call = f.uid ? this.api.updateDefect(f.uid, f) : this.api.createDefect(f);
    this.run(call, () => {
      this.showToast(`${f.code.trim().toUpperCase()} ${f.uid ? 'saved' : 'added'}.`);
      this.resetDefect();
      this.load();
    });
  }

  /** DELETE /defect-codes/{id} */
  deleteDefect(d: DefectCode): void {
    if (!d.uid || !window.confirm(`Delete defect code ${d.code} – ${d.name}?`)) return;
    this.run(this.api.deleteDefect(d.uid), () => {
      this.showToast(`${d.code} deleted.`);
      if (this.defectForm.uid === d.uid) this.resetDefect();
      this.load();
    });
  }

  // Drawer
  readonly selected = computed(() => this.allRows().find((r) => r.i.id === this.selId()) || null);
  readonly editable = computed(() => {
    const s = this.selected();
    return !!s && (s.i.result === 'Pending' || s.i.result === 'Hold');
  });
  readonly draftEval = computed(() => this.draft().map(evalCheck));
  readonly draftDone = computed(() => this.draftEval().filter((e) => e !== 'Pending').length);
  readonly draftFails = computed(() => this.draftEval().filter((e) => e === 'Fail').length);
  readonly decisionError = computed(() => {
    const d = this.decision();
    const total = this.draft().length;
    if (!d) return 'Choose a decision.';
    if (!this.inspector().trim()) return 'Inspector is required.';
    if (d === 'Pass' && this.draftDone() < total) return 'Pass needs every checklist line evaluated.';
    if (d === 'Pass' && this.draftFails() > 0) return 'Pass is not allowed with failed lines – use Fail or Conditional Pass.';
    if ((d === 'Hold' || d === 'Conditional Pass') && !this.remarks().trim()) return `${d} needs remarks (reason / deviation).`;
    if (d === 'Fail' && !this.nDefect()) return 'Select a defect code for the NCR.';
    if (d === 'Fail' && !(this.nQty() > 0)) return 'NCR quantity must be greater than 0.';
    return '';
  });

  // ===== Template helpers =====

  gateOf(code: string): GateDef {
    const g = this.gateList().find((x) => x.code === code) ?? { code, name: code, stage: '', station: '', workCenter: '', reworkRoute: [] };
    return code === this.selected()?.i.gate && this.reworkRoute().length ? { ...g, reworkRoute: this.reworkRoute() } : g;
  }
  evalOf(c: Check): CheckEval {
    return evalCheck(c);
  }
  dur(min: number): string {
    if (min < 60) return `${min} min`;
    const h = Math.floor(min / 60);
    const m = min % 60;
    return m ? `${h} h ${m} min` : `${h} h`;
  }
  hhmm(s: string): string {
    return s ? s.slice(11, 16) : '–';
  }
  jobName(code: string): string {
    return this.jobList().find((j) => j.code === code)?.name ?? jobRef(code)?.name ?? code;
  }
  isExtJob(code: string): boolean {
    const j = jobRef(code);
    return !!j && !!j.externalRef;
  }
  wcName(code: string): string {
    return this.wcList().find((w) => w.code === code)?.name ?? code;
  }
  defectName(code: string): string {
    return this.defectList().find((x) => x.code === code)?.name ?? code;
  }
  slug(s: string): string {
    return (s ?? '').toLowerCase().replace(/[^a-z0-9]+/g, '-');
  }
  qualityClass(q: QualityStatus): string {
    return 'q--' + this.slug(q);
  }
  pct(n: number, max: number): number {
    return max ? Math.round((n / max) * 100) : 0;
  }
  fpyTone(f: number): string {
    return f >= FPY_TARGET ? 'good' : f >= 90 ? 'warn' : 'bad';
  }
  decisionIcon(d: Decision) {
    return d === 'Pass' ? this.icons.CircleCheck : d === 'Fail' ? this.icons.CircleX : d === 'Hold' ? this.icons.CirclePause : this.icons.ShieldAlert;
  }

  // ===== Filters =====

  resetFilters(): void {
    this.fJob.set('');
    this.fWc.set('');
    this.fGate.set('');
    this.fResult.set('');
    this.search.set('');
  }
  filterResult(r: GateResult): void {
    this.fResult.set(this.fResult() === r ? '' : r);
  }

  // ===== Drawer =====

  /** Opens the inspection and loads its checklist, evidence and remarks (GET /inspections/{id}). */
  open(r: Row): void {
    this.selId.set(r.i.id);
    this.draft.set([]);
    this.evidence.set([]);
    this.reworkRoute.set([]);
    this.inspector.set(r.i.inspector);
    this.decision.set('');
    this.remarks.set('');
    this.nDefect.set('');
    this.nSeverity.set('Major');
    this.nRoot.set('Machine');
    this.nDisp.set('Rework');
    this.nQty.set(r.i.qty || 1);
    this.nWc.set(r.gate.workCenter);
    this.detailLoading.set(true);
    this.api
      .inspection(r.i.uid)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (d) => {
          if (this.selId() !== r.i.id) return;
          this.draft.set(d.checks);
          this.evidence.set(d.evidence);
          this.reworkRoute.set(d.reworkRoute);
          this.remarks.set(r.i.result === 'Hold' ? '' : d.remarks);
          const firstFail = d.checks.find((c) => evalCheck(c) === 'Fail');
          this.nDefect.set(firstFail ? firstFail.defect : '');
          this.detailLoading.set(false);
        },
        error: (err) => {
          this.detailLoading.set(false);
          this.showToast(this.auth.errorMessage(err, `Could not load ${r.i.id}.`), true);
        }
      });
  }
  close(): void {
    this.selId.set('');
  }

  setMeasured(idx: number, v: string): void {
    this.draft.update((list) => list.map((c, i) => (i === idx ? { ...c, measured: v } : c)));
    this.suggestDefect();
  }
  setVisual(idx: number, v: 'Pass' | 'Fail'): void {
    this.draft.update((list) => list.map((c, i) => (i === idx ? { ...c, visual: c.visual === v ? '' : v } : c)));
    this.suggestDefect();
  }
  private suggestDefect(): void {
    if (this.nDefect()) return;
    const f = this.draft().find((c) => evalCheck(c) === 'Fail');
    if (f) this.nDefect.set(f.defect);
  }

  /** Adds a photo reference to the evidence list (saved with the progress / decision). */
  addPhoto(): void {
    const s = this.selected();
    if (!s) return;
    this.evidence.update((e) => [...e, `IMG_${(s.i.itemId || s.i.id).slice(-4)}_${pad(this.imgNo++)}.jpg`]);
  }
  removePhoto(name: string): void {
    this.evidence.update((e) => e.filter((x) => x !== name));
  }

  pickDecision(d: Decision): void {
    this.decision.set(this.decision() === d ? '' : d);
  }

  /** PUT /inspections/{id}/progress */
  saveProgress(): void {
    const s = this.selected();
    if (!s || this.busy()) return;
    const checks = this.draft();
    this.run(this.api.saveProgress(s.i.uid, checks, this.evidence(), this.inspector().trim()), () => {
      this.showToast(`${s.i.id} saved – ${this.draftDone()}/${checks.length} checklist lines evaluated.`);
      this.load();
    });
  }

  /** POST /inspections/{id}/decision – a Fail raises the NCR (and the rework order for Rework) in the backend. */
  confirm(): void {
    const s = this.selected();
    const d = this.decision();
    if (!s || !d || this.busy()) return;
    const err = this.decisionError();
    if (err) {
      this.showToast(err, true);
      return;
    }
    const ncr =
      d === 'Fail'
        ? { defectCode: this.nDefect(), severity: this.nSeverity(), rootCause: this.nRoot(), disposition: this.nDisp(), quantity: this.nQty(), workCenterCode: this.nWc() || s.gate.workCenter }
        : null;
    this.run(
      this.api.decide(s.i.uid, { decision: d, inspector: this.inspector().trim(), remarks: this.remarks().trim(), checks: this.draft(), evidence: this.evidence(), ncr }),
      (res) => {
        this.showToast(res?.message || `${s.i.itemId || s.i.id} at ${s.gate.code}: ${d}.`, d === 'Fail');
        this.close();
        this.load();
      }
    );
  }

  // ===== Rework =====

  /** POST /rework-orders/{id}/advance */
  advance(r: ReworkRow): void {
    if (this.busy()) return;
    this.run(this.api.advance(r.uid), (res) => {
      this.showToast(res?.message || `${r.id}: step done.`);
      this.load();
    });
  }

  /** POST /rework-orders/{id}/reinspect – a pass closes the order and its NCR; the third failure escalates. */
  reinspect(r: ReworkRow, pass: boolean): void {
    if (this.busy()) return;
    this.run(this.api.reinspect(r.uid, pass, this.inspector().trim()), (res) => {
      this.showToast(res?.message || `${r.itemId}: re-inspection ${pass ? 'passed' : 'failed'}.`, !pass);
      this.load();
    });
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.gateEdit) this.gateEdit = null;
    else if (this.selId()) this.close();
    else this.toast = '';
  }

  private run<T>(call: Observable<T>, done: (res: T) => void): void {
    this.busy.set(true);
    call
      .pipe(
        catchError((err) => {
          this.showToast(this.auth.errorMessage(err), true);
          return of(undefined);
        }),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((res) => {
        this.busy.set(false);
        if (res !== undefined) done(res as T);
      });
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
