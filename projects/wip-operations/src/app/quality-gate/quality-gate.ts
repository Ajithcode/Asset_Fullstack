import { SiteScopeService } from 'shared-ui';
import { Component, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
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
import { DataSource, QualityStatus, WIP_JOBS, WORK_CENTERS, jobRef, workCenterRef } from '../shared/wip-reference.data';
import {
  Check,
  DEFECT_CODES,
  Decision,
  Disposition,
  GATES,
  GATE_HISTORY,
  GateDef,
  GateInspection,
  GateResult,
  INSPECTIONS,
  NCRS,
  Ncr,
  NcrSeverity,
  QG_NOW,
  REWORK_ORDERS,
  ReworkOrder,
  RootCause
} from './quality-gate.data';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type CheckEval = 'Pass' | 'Fail' | 'Pending';

interface Row {
  i: GateInspection;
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

function toMin(s: string): number {
  const [d, t] = s.split('T');
  const [y, m, dd] = d.split('-').map(Number);
  const [h, mi] = t.split(':').map(Number);
  return Date.UTC(y, m - 1, dd, h, mi) / 60_000;
}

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

@Component({
  selector: 'app-quality-gate',
  standalone: true,
  imports: [NgClass, FormsModule, LucideAngularModule],
  templateUrl: './quality-gate.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './quality-gate.css', '../shared/wip-purple-theme.css']
})
export class QualityGate implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = {
    Ban, Camera, ChartColumn, CircleCheck, CirclePause, CircleX, ClipboardCheck, FileWarning, Gauge, ImagePlus, Info, ListChecks,
    Repeat, RotateCcw, Search, ShieldAlert, ShieldCheck, Trash2, TriangleAlert, Wrench, X
  };

  readonly gates = GATES;
  readonly defectCodes = DEFECT_CODES;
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

  // ===== State =====
  readonly inspections = signal<GateInspection[]>(INSPECTIONS.map((i) => ({ ...i, evidence: [...i.evidence], checks: i.checks.map((c) => ({ ...c })) })));
  readonly ncrs = signal<Ncr[]>(NCRS.map((n) => ({ ...n })));
  readonly reworks = signal<ReworkOrder[]>(REWORK_ORDERS.map((r) => ({ ...r, steps: [...r.steps] })));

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
  private ncrNo = 88;
  private rwNo = 42;
  private imgNo = 1;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Derived =====

  readonly now = toMin(QG_NOW);
  readonly jobs = WIP_JOBS.filter((j) => INSPECTIONS.some((i) => i.jobCode === j.code));
  readonly workCenters = WORK_CENTERS.filter((w) => GATES.some((g) => g.workCenter === w.code));

  readonly allRows = computed<Row[]>(() =>
    this.inspections().filter((i) => this.siteScope.matches(wipJobSite(i.jobCode))).map((i) => {
      const gate = this.gateOf(i.gate);
      const ev = i.checks.map(evalCheck);
      const open = i.result === 'Pending' || i.result === 'Hold';
      return {
        i,
        gate,
        done: ev.filter((e) => e !== 'Pending').length,
        total: ev.length,
        fails: ev.filter((e) => e === 'Fail').length,
        wait: open ? Math.max(0, this.now - toMin(i.arrived)) : toMin(i.decidedAt || i.arrived) - toMin(i.arrived)
      };
    })
  );

  readonly rows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const order: Record<GateResult, number> = { Pending: 0, Hold: 1, Fail: 2, 'Conditional Pass': 3, Pass: 4 };
    return this.allRows()
      .filter(
        (r) =>
          (!this.fJob() || r.i.jobCode === this.fJob()) &&
          (!this.fWc() || r.gate.workCenter === this.fWc()) &&
          (!this.fGate() || r.i.gate === this.fGate()) &&
          (!this.fResult() || r.i.result === this.fResult()) &&
          (!q || `${r.i.id} ${r.i.itemId} ${r.i.jobCode} ${r.gate.code} ${r.gate.name} ${r.i.inspector} ${r.i.product}`.toLowerCase().includes(q))
      )
      .sort((a, b) => order[a.i.result] - order[b.i.result] || b.wait - a.wait);
  });

  readonly stageFpy = computed<StageFpy[]>(() =>
    GATES.map((g) => {
      const h = GATE_HISTORY[g.code] || { inspected: 0, firstPass: 0, failed: 0 };
      const decided = this.inspections().filter((i) => i.gate === g.code && i.result !== 'Pending' && i.result !== 'Hold');
      const inspected = h.inspected + decided.length;
      const firstPass = h.firstPass + decided.filter((i) => i.result === 'Pass').length;
      const failed = h.failed + decided.filter((i) => i.result === 'Fail').length;
      return { gate: g, inspected, firstPass, failed, fpy: inspected ? Math.round((firstPass / inspected) * 1000) / 10 : 0 };
    })
  );

  readonly pareto = computed<ParetoBar[]>(() => {
    const ncrs = this.ncrs();
    const bars = DEFECT_CODES.map((d) => ({ code: d.code, name: d.name, count: d.history + ncrs.filter((n) => n.defect === d.code).length, cum: 0 })).sort(
      (a, b) => b.count - a.count
    );
    const total = bars.reduce((s, b) => s + b.count, 0) || 1;
    let run = 0;
    return bars.map((b) => {
      run += b.count;
      return { ...b, cum: Math.round((run / total) * 100) };
    });
  });
  readonly paretoMax = computed(() => Math.max(1, ...this.pareto().map((b) => b.count)));
  readonly paretoLine = computed(() => {
    const p = this.pareto();
    return p.map((b, i) => `${(((i + 0.5) / p.length) * 100).toFixed(2)},${100 - b.cum}`).join(' ');
  });

  readonly kpi = computed(() => {
    const ins = this.inspections();
    const fpy = this.stageFpy();
    const inspected = fpy.reduce((s, f) => s + f.inspected, 0);
    const firstPass = fpy.reduce((s, f) => s + f.firstPass, 0);
    const failed = fpy.reduce((s, f) => s + f.failed, 0);
    return {
      pending: ins.filter((i) => i.result === 'Pending').length,
      fpy: inspected ? Math.round((firstPass / inspected) * 1000) / 10 : 0,
      failRate: inspected ? Math.round((failed / inspected) * 1000) / 10 : 0,
      hold: ins.filter((i) => i.result === 'Hold' || i.quality === 'Quarantine').length,
      ncrs: this.ncrs().filter((n) => n.status === 'Open').length,
      rework: this.reworks().filter((r) => r.status !== 'Closed').length,
      scrap: this.ncrs()
        .filter((n) => n.disposition === 'Scrap' && n.uom === 'pcs')
        .reduce((s, n) => s + n.qty, 0)
    };
  });

  readonly rwRows = computed(() => this.reworks().filter((r) => !this.rwOpenOnly() || r.status !== 'Closed'));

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
    return GATES.find((g) => g.code === code) ?? { code, name: code, stage: '', station: '', workCenter: '', reworkRoute: [] };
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
    const j = jobRef(code);
    return j ? j.name : code;
  }
  isExtJob(code: string): boolean {
    const j = jobRef(code);
    return !!j && !!j.externalRef;
  }
  wcName(code: string): string {
    const w = workCenterRef(code);
    return w ? w.name : code;
  }
  defectName(code: string): string {
    const d = DEFECT_CODES.find((x) => x.code === code);
    return d ? d.name : code;
  }
  slug(s: string): string {
    return s.toLowerCase().replace(/[^a-z0-9]+/g, '-');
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

  open(r: Row): void {
    this.selId.set(r.i.id);
    this.draft.set(r.i.checks.map((c) => ({ ...c })));
    this.evidence.set([...r.i.evidence]);
    this.inspector.set(r.i.inspector);
    this.decision.set('');
    this.remarks.set(r.i.result === 'Hold' ? '' : r.i.remarks);
    const firstFail = r.i.checks.find((c) => evalCheck(c) === 'Fail');
    this.nDefect.set(firstFail ? firstFail.defect : '');
    this.nSeverity.set('Major');
    this.nRoot.set('Machine');
    this.nDisp.set('Rework');
    this.nQty.set(r.i.qty);
    this.nWc.set(r.gate.workCenter);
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

  addPhoto(): void {
    const s = this.selected();
    if (!s) return;
    this.evidence.update((e) => [...e, `IMG_${s.i.itemId.slice(-4)}_${pad(this.imgNo++)}.jpg`]);
  }
  removePhoto(name: string): void {
    this.evidence.update((e) => e.filter((x) => x !== name));
  }

  pickDecision(d: Decision): void {
    this.decision.set(this.decision() === d ? '' : d);
  }

  saveProgress(): void {
    const s = this.selected();
    if (!s) return;
    const checks = this.draft();
    const evidence = this.evidence();
    const inspector = this.inspector().trim() || s.i.inspector;
    this.inspections.update((list) => list.map((i) => (i.id === s.i.id ? { ...i, checks, evidence, inspector } : i)));
    this.showToast(`${s.i.id} saved – ${this.draftDone()}/${checks.length} checklist lines evaluated.`);
  }

  confirm(): void {
    const s = this.selected();
    const d = this.decision();
    if (!s || !d) return;
    const err = this.decisionError();
    if (err) {
      this.showToast(err, true);
      return;
    }
    const stamp = QG_NOW;
    let ncrId = '';
    let quality: QualityStatus = d === 'Hold' ? 'Quarantine' : 'Passed';
    let extra = '';
    if (d === 'Fail') {
      ncrId = `NCR-2026-${String(this.ncrNo++).padStart(4, '0')}`;
      const disp = this.nDisp();
      const ncr: Ncr = {
        id: ncrId,
        inspection: s.i.id,
        itemId: s.i.itemId,
        gate: s.i.gate,
        defect: this.nDefect(),
        severity: this.nSeverity(),
        rootCause: this.nRoot(),
        disposition: disp,
        qty: this.nQty(),
        uom: s.i.uom,
        status: disp === 'Rework' ? 'Open' : 'Closed',
        raised: stamp
      };
      this.ncrs.update((l) => [ncr, ...l]);
      quality = disp === 'Rework' ? 'Rework' : disp === 'Use-as-is' ? 'Passed' : 'Failed';
      if (disp === 'Rework') {
        const rw = `RW-2026-${String(this.rwNo++).padStart(3, '0')}`;
        const prev = this.reworks().filter((r) => r.itemId === s.i.itemId).length;
        const order: ReworkOrder = {
          id: rw,
          itemId: s.i.itemId,
          jobCode: s.i.jobCode,
          ncr: ncrId,
          gate: s.i.gate,
          reason: `${this.defectName(this.nDefect())}${this.remarks().trim() ? ' – ' + this.remarks().trim() : ''}`,
          steps: [...s.gate.reworkRoute],
          step: 0,
          workCenter: this.nWc() || s.gate.workCenter,
          status: 'Open',
          reinspect: 'Pending',
          count: prev + 1
        };
        this.reworks.update((l) => [order, ...l]);
        extra = ` · rework order ${rw} sent to ${this.nWc() || s.gate.workCenter}`;
      } else {
        extra = ` · disposition ${disp}`;
      }
    }
    const checks = this.draft();
    const evidence = this.evidence();
    const inspector = this.inspector().trim();
    const remarks = this.remarks().trim();
    this.inspections.update((list) =>
      list.map((i) => (i.id === s.i.id ? { ...i, checks, evidence, inspector, remarks, result: d, quality, decidedAt: stamp, ncr: ncrId } : i))
    );
    this.showToast(`${s.i.itemId} at ${s.gate.code}: ${d}${ncrId ? ' · ' + ncrId + ' raised' : ''}${extra}.`, d === 'Fail');
    this.close();
  }

  // ===== Rework =====

  advance(r: ReworkOrder): void {
    const last = r.steps.length - 1;
    const step = Math.min(last, r.step + 1);
    const status = step === last ? 'Awaiting Re-inspection' : 'In Progress';
    this.reworks.update((l) => l.map((x): ReworkOrder => (x.id === r.id ? { ...x, step, status } : x)));
    this.showToast(`${r.id}: ${r.steps[r.step]} done – next ${r.steps[step]}.`);
  }

  reinspect(r: ReworkOrder, pass: boolean): void {
    if (pass) {
      this.reworks.update((l) => l.map((x): ReworkOrder => (x.id === r.id ? { ...x, step: x.steps.length, status: 'Closed', reinspect: 'Pass' } : x)));
      this.ncrs.update((l) => l.map((n): Ncr => (n.id === r.ncr ? { ...n, status: 'Closed' } : n)));
      this.inspections.update((l) => l.map((i): GateInspection => (i.itemId === r.itemId && i.gate === r.gate ? { ...i, quality: 'Passed' } : i)));
      this.showToast(`${r.itemId} passed re-inspection at ${r.gate} – ${r.id} closed, ${r.ncr} closed.`);
      return;
    }
    const count = r.count + 1;
    const escalate = count >= 3;
    const status: ReworkOrder['status'] = escalate ? 'Escalated' : 'In Progress';
    this.reworks.update((l) => l.map((x): ReworkOrder => (x.id === r.id ? { ...x, step: 0, count, reinspect: 'Fail', status } : x)));
    this.showToast(
      escalate ? `${r.itemId} failed re-inspection ${count - 1}× – ${r.id} escalated to Quality Engineering (consider scrap).` : `${r.itemId} failed re-inspection – back to step 1, rework count ${count}.`,
      true
    );
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.selId()) this.close();
    else this.toast = '';
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
