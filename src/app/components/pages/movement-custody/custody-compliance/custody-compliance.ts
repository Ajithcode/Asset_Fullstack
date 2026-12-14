import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError } from '../mc-api';
import { CustodyApi, CustodyBoardRow, CustodyBoardSummary, CustodyBoardTabCounts, CustodySummary, fmtDateTime } from '../custody-management/custody.api';
import { McException, McExceptionApi, McExceptionSummary } from './compliance.api';

/** Field classification: FE user entered, BE backend generated, FD field device, LM linked module. */
type Src = 'FD' | 'BE' | 'FE' | 'LM';
type Sev = 'Critical' | 'High' | 'Medium' | 'Low';
/** How a rule is measured: from the custody board (acknowledged / overdue), or not yet by any API. */
type Measure = 'ack' | 'overdue' | null;
interface Rule { id: string; icon: string; name: string; desc: string; scope: string; sev: Sev; src: Src[]; measure: Measure; }

const HOUR = 3_600_000;
const TARGET = 98;
const ACTIVE = ['Open', 'Acknowledged'];
const SEVERITIES = ['Critical', 'High', 'Medium', 'Low'];

/** Custody rules. Only the rules the custody service measures have figures; the others are shown as not available yet. */
const RULES: Rule[] = [
  { id: 'CR-01', icon: '🤝', name: 'Handover acknowledged by custodian', desc: 'Receiver has accepted the handover (custody acknowledged).', scope: 'All open custody', sev: 'Medium', src: ['BE'], measure: 'ack' },
  { id: 'CR-02', icon: '👤', name: 'Custodian must be active employee', desc: 'Custodian is active and eligible (employee, team, department or approved vendor).', scope: 'All open custody', sev: 'High', src: ['BE', 'LM'], measure: null },
  { id: 'CR-03', icon: '↩', name: 'Returnable assets returned by due date', desc: 'Custody with an expected return date is returned by that date.', scope: 'Custody with a return date', sev: 'Medium', src: ['BE'], measure: 'overdue' },
  { id: 'CR-04', icon: '✍', name: 'Signature / photo captured at handover', desc: 'Sender and receiver signatures plus at least one condition photo captured at handover.', scope: 'All custody handovers', sev: 'Medium', src: ['FE'], measure: null },
  { id: 'CR-05', icon: '🔐', name: 'High-value assets require dual custody', desc: 'High-value assets must have an active primary and secondary custodian.', scope: 'High-value assets', sev: 'High', src: ['BE', 'LM'], measure: null },
  { id: 'CR-06', icon: '🔁', name: 'Periodic custody re-confirmation every 90 days', desc: 'Custodian re-confirms possession and condition of each asset at least every 90 days.', scope: 'Permanent custody', sev: 'Low', src: ['FE', 'BE'], measure: null },
  { id: 'CR-07', icon: '📍', name: 'Custodian location matches asset location', desc: "Asset's last known location (RFID / BLE / GPS) is within the custodian's assigned site / zone.", scope: 'Tracked assets', sev: 'High', src: ['FD', 'LM'], measure: null },
  { id: 'CR-08', icon: '⚖', name: 'No unresolved handover discrepancy', desc: 'No open condition, quantity or location discrepancy from a handover.', scope: 'All custody handovers', sev: 'High', src: ['FE', 'BE'], measure: null }
];

const pctOf = (total: number, bad: number): number => (total ? Math.round(((total - bad) / total) * 1000) / 10 : 100);
/** Point on the gauge semicircle (centre 100,100) for a 0–1 fraction at radius r. */
const arcPt = (f: number, r: number): { x: number; y: number } => {
  const a = Math.PI * (1 - f);
  return { x: Math.round((100 + r * Math.cos(a)) * 10) / 10, y: Math.round((100 - r * Math.sin(a)) * 10) / 10 };
};

@Component({
  selector: 'app-custody-compliance',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './custody-compliance.html',
  styleUrls: ['../mc-shared.css', './custody-compliance.css']
})
export class CustodyCompliance {
  private readonly custody = inject(CustodyApi);
  private readonly exceptions = inject(McExceptionApi);

  readonly target = TARGET;
  readonly severities = SEVERITIES;
  readonly rules = RULES;
  readonly tgtTick = { a: arcPt(TARGET / 100, 66), b: arcPt(TARGET / 100, 94) };
  readonly fmtDT = fmtDateTime;

  // ---- data from the service ----
  readonly board = signal<CustodyBoardSummary | null>(null);
  readonly records = signal<CustodySummary | null>(null);
  readonly tabCounts = signal<CustodyBoardTabCounts | null>(null);
  /** Open custody (Custody Register), for compliance by department and custodian. */
  readonly open = signal<CustodyBoardRow[]>([]);
  readonly openTotal = signal(0);
  readonly excSummary = signal<McExceptionSummary | null>(null);
  readonly rows = signal<McException[]>([]);
  readonly types = signal<string[]>([]);
  readonly statuses = signal<string[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');

  typeF = signal(''); sevF = signal(''); statusF = signal('active'); q = signal('');
  selectedId = signal(''); toast = signal('');
  lastChecked = signal('–'); running = signal(false);

  readonly score = computed(() => this.board()?.custodyCompliancePercent ?? null);
  readonly scoreTone = computed(() => { const s = this.score() ?? 0; return s >= TARGET ? 'good' : s >= 95 ? 'warn' : 'bad'; });
  readonly ruleRows = computed(() => RULES.map((r) => {
    const c = this.tabCounts(), checked = c ? c.register : null;
    const v = !c || !r.measure ? null : r.measure === 'ack' ? c.pendingHandover : c.overdue;
    return { ...r, checked, v, pct: checked !== null && v !== null ? pctOf(checked, v) : null };
  }));
  readonly measured = computed(() => this.ruleRows().filter((r) => r.pct !== null));
  readonly rulesMeeting = computed(() => this.measured().filter((r) => (r.pct ?? 0) >= TARGET).length);

  readonly kpis = computed(() => {
    const b = this.board(), r = this.records(), v = (n: number | undefined) => (n === undefined ? '–' : String(n));
    return [
      { label: 'Custody Compliance', value: b ? `${b.custodyCompliancePercent}%` : '–', tone: (b?.custodyCompliancePercent ?? 0) >= TARGET ? 'green' : 'amber', src: 'BE' },
      { label: 'Unacknowledged Handovers', value: v(r?.awaitingAcknowledgement), tone: 'purple', src: 'BE' },
      { label: 'Invalid / Inactive Custodians', value: '–', tone: 'red', src: 'LM' },
      { label: 'Overdue Returns', value: v(b?.overdueReturns), tone: 'amber', src: 'BE' },
      { label: 'Custody Exceptions', value: v(b?.custodyExceptions), tone: 'blue', src: 'BE' },
      { label: 'Open Movement / Custody Exceptions', value: this.excSummary() ? String(this.excSummary()!.open + this.excSummary()!.acknowledged) : '–', tone: 'lilac', src: 'BE' }
    ];
  });

  /** Open custody grouped by department: non-compliant = not acknowledged or overdue. */
  readonly byDept = computed(() => this.group((r) => r.custodian.departmentName ?? 'No department').sort((a, b) => a.pct - b.pct));
  readonly byCustodian = computed(() => this.group((r) => r.custodian.custodianName).sort((a, b) => a.pct - b.pct || b.v - a.v));
  private group(key: (r: CustodyBoardRow) => string): { name: string; assets: number; v: number; pct: number; dept: string; type: string }[] {
    const m = new Map<string, CustodyBoardRow[]>();
    for (const r of this.open()) { const k = key(r); m.set(k, [...(m.get(k) ?? []), r]); }
    return [...m.entries()].map(([name, list]) => {
      const v = list.filter((r) => r.status !== 'In Custody').length;
      return { name, assets: list.length, v, pct: pctOf(list.length, v), dept: list[0].custodian.departmentName ?? '–', type: list[0].custodian.custodianType };
    });
  }

  /** Rows after the client-side filters (severity, active, search); type and status go to the service. */
  readonly filtered = computed(() => {
    const sev = this.sevF(), st = this.statusF(), q = this.q().trim().toLowerCase();
    const isActive = (r: McException): number => (ACTIVE.includes(r.status) ? 0 : 1);
    return this.rows().filter((r) =>
      (!sev || r.severity === sev) && (st !== 'active' || ACTIVE.includes(r.status)) &&
      (!q || [r.exceptionNumber, r.assetCode ?? '', r.assetName ?? '', r.title, r.exceptionType, r.location ?? ''].some((v) => v.toLowerCase().includes(q))))
      .sort((a, b) => isActive(a) - isActive(b) || SEVERITIES.indexOf(a.severity) - SEVERITIES.indexOf(b.severity) || b.detectedAt.localeCompare(a.detectedAt));
  });
  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);

  constructor() {
    this.exceptions.options().subscribe({ next: (x) => { this.types.set(x.types); this.statuses.set(x.statuses); }, error: () => undefined });
    this.runCheck();
  }

  /** Reloads every figure from the service (the service evaluates compliance when read). */
  runCheck(): void {
    if (this.running()) return;
    this.running.set(true);
    forkJoin([this.custody.boardSummary(), this.custody.summary(), this.custody.board({ tab: 'register' }, 1, 100), this.exceptions.summary()]).subscribe({
      next: ([b, r, page, ex]) => {
        this.board.set(b); this.records.set(r); this.tabCounts.set(page.tabCounts); this.open.set(page.rows); this.openTotal.set(page.totalCount); this.excSummary.set(ex);
        this.lastChecked.set(fmtDateTime(new Date().toISOString())); this.running.set(false);
      },
      error: (e) => { this.running.set(false); this.flash(mcError(e, 'Could not load the compliance figures.')); }
    });
    this.loadExceptions();
  }
  loadExceptions(): void {
    this.loading.set(true); this.error.set('');
    const st = this.statusF();
    this.exceptions.list({ type: this.typeF(), status: st === 'active' ? '' : st }).subscribe({
      next: (x) => { this.rows.set(x); this.loading.set(false); },
      error: (e) => { this.rows.set([]); this.loading.set(false); this.error.set(mcError(e, 'Could not load the exceptions.')); }
    });
  }
  setType(v: string): void { this.typeF.set(v); this.loadExceptions(); }
  setStatus(v: string): void { this.statusF.set(v); this.loadExceptions(); }

  // ---- helpers ----
  isActive(r: McException): boolean { return ACTIVE.includes(r.status); }
  ageH(r: McException): number { return Math.max(0, ((r.resolvedAt ? Date.parse(r.resolvedAt) : Date.now()) - Date.parse(r.detectedAt)) / HOUR); }
  fmtAge(h: number): string { const t = Math.round(h); return t < 24 ? `${t}h` : `${Math.floor(t / 24)}d ${t % 24}h`; }
  sevClass(s: string): string { return s.toLowerCase(); }
  stClass(s: string): string { return s === 'Open' ? 'op' : s === 'Acknowledged' ? 'ak' : 'rs'; }
  pctClass(p: number): string { return p >= TARGET ? 'good' : p >= 95 ? 'warn' : 'bad'; }
  /** Bar width on an 80–100 % axis so small differences stay visible. */
  barW(p: number): number { return Math.max(2, Math.min(100, ((p - 80) / 20) * 100)); }
  initials(n: string): string { return n.replace(/^Dr\.\s*/, '').split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase(); }

  resetFilters(): void { this.typeF.set(''); this.sevF.set(''); this.statusF.set('active'); this.q.set(''); this.loadExceptions(); }
  view(id: string): void { this.selectedId.set(id); }
  close(): void { this.selectedId.set(''); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
