import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError, mcSaveFile } from '../mc-api';
import { fmtDateTime } from '../custody-management/custody.api';
import {
  ComplianceDashboard, ComplianceOptions, ComplianceRule, ComplianceTrend, ComplianceViolation, CustodianCompliance, CustodyComplianceApi,
  DepartmentCompliance, ViolationFilter
} from './compliance.api';

/** Fields of the Edit Rule dialog (numbers as text so they can be left empty). */
interface RuleForm {
  code: string; name: string; description: string; severity: string; enabled: boolean;
  hoursLimit: string; daysLimit: string; valueThreshold: string; exceptionTypes: string;
}

const SEVERITIES = ['Critical', 'High', 'Medium', 'Low'];
const DEFAULT_TARGET = 98;
/** Point on the gauge semicircle (centre 100,100) for a 0–1 fraction at radius r. */
const arcPt = (f: number, r: number): { x: number; y: number } => {
  const a = Math.PI * (1 - Math.max(0, Math.min(1, f)));
  return { x: Math.round((100 + r * Math.cos(a)) * 10) / 10, y: Math.round((100 - r * Math.sin(a)) * 10) / 10 };
};
const numOrNull = (v: string): number | null => (v.trim() === '' || isNaN(Number(v)) ? null : Number(v));

@Component({
  selector: 'app-custody-compliance',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './custody-compliance.html',
  styleUrls: ['../mc-shared.css', './custody-compliance.css']
})
export class CustodyCompliance {
  private readonly api = inject(CustodyComplianceApi);

  readonly fmtDT = fmtDateTime;

  // ---- data from the service ----
  readonly dash = signal<ComplianceDashboard | null>(null);
  readonly opts = signal<ComplianceOptions | null>(null);
  readonly rules = signal<ComplianceRule[]>([]);
  readonly depts = signal<DepartmentCompliance[]>([]);
  readonly custodians = signal<CustodianCompliance[]>([]);
  readonly trend = signal<ComplianceTrend | null>(null);
  readonly rows = signal<ComplianceViolation[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly running = signal(false);
  readonly busy = signal(false);

  // ---- filters (all applied by the service) ----
  ruleF = signal(''); sevF = signal(''); statusF = signal(''); siteF = signal(''); deptF = signal(''); q = signal('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  selectedId = signal(''); detail = signal<ComplianceViolation | null>(null); toast = signal('');
  ruleForm = signal<RuleForm | null>(null); ruleError = signal(''); exportType = signal('violations');

  readonly severities = computed(() => this.opts()?.severities?.length ? [...this.opts()!.severities].reverse() : SEVERITIES);
  readonly target = computed(() => this.dash()?.target ?? this.opts()?.target ?? DEFAULT_TARGET);
  readonly score = computed(() => this.dash()?.score ?? null);
  readonly scoreTone = computed(() => this.pctClass(this.score() ?? 0));
  readonly tgtTick = computed(() => ({ a: arcPt(this.target() / 100, 66), b: arcPt(this.target() / 100, 94) }));
  readonly lastChecked = computed(() => fmtDateTime(this.dash()?.lastCheckedAt));

  readonly kpis = computed(() => {
    const d = this.dash(), v = (n: number | undefined) => (n === undefined ? '–' : String(n));
    return [
      { label: 'Custody Compliance', value: d ? `${d.custodyCompliance}%` : '–', tone: (d?.custodyCompliance ?? 0) >= this.target() ? 'green' : 'amber', src: 'BE' },
      { label: 'Unacknowledged Handovers', value: v(d?.unacknowledgedHandovers), tone: 'purple', src: 'BE' },
      { label: 'Invalid / Inactive Custodians', value: v(d?.invalidCustodians), tone: 'red', src: 'LM' },
      { label: 'Overdue Returns', value: v(d?.overdueReturns), tone: 'amber', src: 'BE' },
      { label: 'Open Handover Discrepancies', value: v(d?.openDiscrepancies), tone: 'blue', src: 'FE' },
      { label: 'Missing Handover Evidence', value: v(d?.missingEvidence), tone: 'lilac', src: 'FE' },
      { label: 'Missing Dual Custody', value: v(d?.missingDualCustody), tone: 'red', src: 'BE' },
      { label: 'Re-confirmations Due', value: v(d?.confirmationsDue), tone: 'amber', src: 'FE' },
      { label: 'Location Mismatches', value: v(d?.locationMismatches), tone: 'blue', src: 'FD' }
    ];
  });

  /** Trend line on a 0–100 axis scaled to the lowest score (months without a check have no point). */
  readonly trendChart = computed(() => {
    const t = this.trend();
    if (!t || !t.points.length) return null;
    const scores = t.points.map((p) => p.score).filter((s): s is number => s !== null);
    const lo = Math.max(0, Math.floor(Math.min(80, ...scores.map((s) => s - 5), t.target - 5) / 10) * 10);
    const W = 360, H = 170, L = 34, R = 12, T = 14, B = 26, n = t.points.length;
    const x = (i: number) => L + (n === 1 ? (W - L - R) / 2 : (i * (W - L - R)) / (n - 1));
    const y = (s: number) => T + ((100 - s) / (100 - lo)) * (H - T - B);
    const pts = t.points.map((p, i) => ({ x: x(i), y: p.score === null ? null : y(p.score), label: p.label, score: p.score, cur: p.monthToDate }));
    const drawn = pts.filter((p) => p.y !== null) as { x: number; y: number; label: string; score: number; cur: boolean }[];
    const line = drawn.map((p, i) => `${i ? 'L' : 'M'}${p.x},${p.y}`).join(' ');
    return {
      W, H, L, R, pts, drawn, line, tgtY: y(t.target), target: t.target, baseY: H - B,
      grid: [lo, (lo + 100) / 2, 100].map((v) => ({ v, y: y(v) }))
    };
  });

  constructor() {
    this.api.options().subscribe({ next: (o) => this.opts.set(o), error: () => undefined });
    this.loadAll();
  }

  // ---- loading ----
  loadAll(): void {
    this.api.dashboard().subscribe({ next: (d) => this.dash.set(d), error: (e) => this.flash(mcError(e, 'Could not load the compliance score.')) });
    this.api.rules().subscribe({ next: (r) => this.rules.set(r), error: (e) => this.flash(mcError(e, 'Could not load the compliance rules.')) });
    this.api.trend(6).subscribe({ next: (t) => this.trend.set(t), error: () => this.trend.set(null) });
    this.loadBreakdowns();
    this.loadViolations();
  }
  loadBreakdowns(): void {
    const siteId = this.siteF();
    forkJoin([this.api.byDepartment(siteId), this.api.byCustodian({ siteId, department: this.deptF(), top: 10 })]).subscribe({
      next: ([d, c]) => { this.depts.set(d); this.custodians.set(c); },
      error: (e) => { this.depts.set([]); this.custodians.set([]); this.flash(mcError(e, 'Could not load compliance by department / custodian.')); }
    });
  }
  private filter(): ViolationFilter {
    return { search: this.q().trim(), status: this.statusF(), rule: this.ruleF(), severity: this.sevF(), siteId: this.siteF(), department: this.deptF() };
  }
  loadViolations(): void {
    this.loading.set(true); this.error.set('');
    this.api.violations(this.filter()).subscribe({
      next: (x) => { this.rows.set(x); this.loading.set(false); },
      error: (e) => { this.rows.set([]); this.loading.set(false); this.error.set(mcError(e, 'Could not load the violations.')); }
    });
  }

  /** POST /run evaluates every enabled rule, then every figure is reloaded. */
  runCheck(): void {
    if (this.running()) return;
    this.running.set(true);
    this.api.run().subscribe({
      next: (r) => { this.running.set(false); this.flash(`Compliance check done: score ${r.score}% · ${r.opened} new, ${r.resolved} resolved, ${r.openTotal} open violation(s).`); this.loadAll(); },
      error: (e) => { this.running.set(false); this.flash(mcError(e, 'The compliance check could not be run.')); }
    });
  }

  // ---- filters ----
  setF(key: 'rule' | 'sev' | 'status' | 'site' | 'dept', v: string): void {
    ({ rule: this.ruleF, sev: this.sevF, status: this.statusF, site: this.siteF, dept: this.deptF })[key].set(v);
    if (key === 'site' || key === 'dept') this.loadBreakdowns();
    this.loadViolations();
  }
  onSearch(v: string): void {
    this.q.set(v);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.loadViolations(), 300);
  }
  resetFilters(): void {
    this.ruleF.set(''); this.sevF.set(''); this.statusF.set(''); this.siteF.set(''); this.deptF.set(''); this.q.set('');
    this.loadBreakdowns(); this.loadViolations();
  }
  /** Rule row → its violations. */
  showRule(code: string): void { this.setF('rule', code); }

  // ---- rules ----
  toggleRule(r: ComplianceRule, enabled: boolean): void {
    this.api.updateRule(r.code, { enabled }).subscribe({
      next: (x) => { this.rules.update((l) => l.map((y) => (y.code === x.code ? x : y))); this.flash(`${x.code} ${x.enabled ? 'enabled' : 'disabled'}.`); this.reloadScore(); },
      error: (e) => { this.rules.update((l) => [...l]); this.flash(mcError(e, 'The rule could not be changed.')); }
    });
  }
  editRule(r: ComplianceRule): void {
    const s = (n: number | null) => (n === null || n === undefined ? '' : String(n));
    this.ruleError.set('');
    this.ruleForm.set({
      code: r.code, name: r.name, description: r.description, severity: r.severity, enabled: r.enabled,
      hoursLimit: s(r.hoursLimit), daysLimit: s(r.daysLimit), valueThreshold: s(r.valueThreshold), exceptionTypes: r.exceptionTypes.join(', ')
    });
  }
  setRF<K extends keyof RuleForm>(k: K, v: RuleForm[K]): void { this.ruleForm.update((f) => (f ? { ...f, [k]: v } : f)); }
  setNum(k: 'hoursLimit' | 'daysLimit' | 'valueThreshold', v: unknown): void { this.setRF(k, v === null || v === undefined ? '' : String(v)); }
  saveRule(): void {
    const f = this.ruleForm();
    if (!f) return;
    if (!f.name.trim()) { this.ruleError.set('Enter the rule name.'); return; }
    this.busy.set(true); this.ruleError.set('');
    this.api.updateRule(f.code, {
      name: f.name.trim(), description: f.description.trim(), severity: f.severity, enabled: f.enabled,
      hoursLimit: numOrNull(f.hoursLimit), daysLimit: numOrNull(f.daysLimit), valueThreshold: numOrNull(f.valueThreshold),
      exceptionTypes: f.exceptionTypes.split(',').map((t) => t.trim()).filter(Boolean)
    }).subscribe({
      next: (x) => { this.busy.set(false); this.ruleForm.set(null); this.rules.update((l) => l.map((y) => (y.code === x.code ? x : y))); this.flash(`${x.code} saved.`); this.reloadScore(); },
      error: (e) => { this.busy.set(false); this.ruleError.set(mcError(e, 'The rule could not be saved.')); }
    });
  }
  private reloadScore(): void { this.api.dashboard().subscribe({ next: (d) => this.dash.set(d), error: () => undefined }); }

  // ---- violations ----
  view(v: ComplianceViolation): void {
    this.selectedId.set(v.id); this.detail.set(v);
    this.api.violation(v.id).subscribe({ next: (x) => { if (this.selectedId() === x.id) this.detail.set(x); }, error: () => undefined });
  }
  close(): void { this.selectedId.set(''); this.detail.set(null); }
  acknowledge(v: ComplianceViolation): void {
    const remarks = window.prompt(`Remarks for acknowledging ${v.violationNumber} (optional):`);
    if (remarks === null) return;
    this.decide(this.api.acknowledge(v.id, remarks.trim() || null), 'acknowledged', 'Could not acknowledge the violation.');
  }
  resolve(v: ComplianceViolation): void {
    const resolution = window.prompt(`How was ${v.violationNumber} resolved?`)?.trim();
    if (!resolution) return;
    this.decide(this.api.resolve(v.id, resolution), 'resolved', 'Could not resolve the violation.');
  }
  private decide(call: ReturnType<CustodyComplianceApi['resolve']>, verb: string, fail: string): void {
    this.busy.set(true);
    call.subscribe({
      next: (x) => {
        this.busy.set(false);
        this.rows.update((l) => l.map((y) => (y.id === x.id ? x : y)));
        if (this.selectedId() === x.id) this.detail.set(x);
        this.flash(`${x.violationNumber} ${verb}.`);
        this.reloadScore();
      },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, fail)); }
    });
  }

  exportCsv(): void {
    const type = this.exportType();
    this.api.export(type, this.filter()).subscribe({
      next: (res) => mcSaveFile(res.body!, res.headers.get('Content-Disposition'), `custody-compliance-${type}.csv`),
      error: (e) => this.flash(mcError(e, 'The export could not be downloaded.'))
    });
  }

  // ---- helpers ----
  isActive(v: ComplianceViolation): boolean { return v.status !== 'Resolved'; }
  sevClass(s: string): string { return s.toLowerCase(); }
  stClass(s: string): string { return s === 'Open' ? 'op' : s === 'Acknowledged' ? 'ak' : 'rs'; }
  pctClass(p: number): string { const t = this.target(); return p >= t ? 'good' : p >= t - 3 ? 'warn' : 'bad'; }
  /** Bar width on an 80–100 % axis so small differences stay visible. */
  barW(p: number): number { return Math.max(2, Math.min(100, ((p - 80) / 20) * 100)); }
  initials(n: string): string { return n.replace(/^Dr\.\s*/, '').split(/\s+/).map((w) => w[0] ?? '').join('').slice(0, 2).toUpperCase(); }
  limits(r: ComplianceRule): string {
    return [r.hoursLimit !== null ? `${r.hoursLimit} h` : '', r.daysLimit !== null ? `${r.daysLimit} days` : '', r.valueThreshold !== null ? `≥ ${r.valueThreshold}` : '']
      .filter(Boolean).join(' · ') || '–';
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
