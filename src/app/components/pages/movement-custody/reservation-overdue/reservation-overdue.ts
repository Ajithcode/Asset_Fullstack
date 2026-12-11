import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { RES_ASSETS, RES_DEPARTMENTS, RES_PEOPLE, initials } from '../reservation.data';
import { RowMenu } from '../row-menu/row-menu';
import { mockOnly, shellDates, SiteScopeService, siteIdOf, shellAssetFacts, shellDayText, shellMonthPeriod } from 'shared-ui';

type ExType = 'Overdue' | 'No-show' | 'Conflict' | 'Maintenance Block' | 'Extension Request';
type ExState = 'Overdue' | 'Due Today' | 'No-show' | 'Conflict' | 'Maintenance Block' | 'Extension Requested';
interface OverdueRow {
  rv: string; assetId: string; name: string; category: string; custodian: string; dept: string;
  expected: string; period: string; overdueH: number; state: ExState; type: ExType; detail: string; remarks: string[]; location: string;
}
type Tab = 'all' | 'overdue' | 'today' | 'noshow' | 'conflict' | 'maint' | 'extension';

/** Asset name / category come from the shared asset list (common Asset Master). */
const row = (rv: string, assetId: string, custodian: string, dept: string, expected: string, period: string, overdueH: number, state: ExState, type: ExType, detail = ''): OverdueRow => {
  const a = shellAssetFacts(assetId);
  return { rv, assetId, name: a.name, category: a.category, custodian, dept, expected, period, overdueH, state, type, detail, remarks: [], location: a.location };
};

@Component({
  selector: 'app-reservation-overdue',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-overdue.html',
  styleUrls: ['./reservation-overdue.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class ReservationOverdue {
  readonly period = shellMonthPeriod();
  /** '2026-12-12' → '12 Dec 2026'. */
  dmy(k: string): string { return shellDayText(k); }
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  readonly rows = signal<OverdueRow[]>(mockOnly(() => shellDates<OverdueRow[]>([
    row('RV-2026-0136', 'AST-0049', 'Isha Verma', 'IT Department', '14 Nov 2026, 06:00 PM', '10 Nov 2026, 09:00 AM – 14 Nov 2026, 06:00 PM', 114, 'Overdue', 'Overdue'),
    row('RV-2026-0134', 'AST-0017', 'Rohan Desai', 'Operations', '15 Nov 2026, 05:30 PM', '11 Nov 2026, 09:00 AM – 15 Nov 2026, 05:30 PM', 92, 'Overdue', 'Overdue'),
    row('RV-2026-0131', 'AST-0028', 'Neha Kulkarni', 'Marketing', '15 Nov 2026, 04:00 PM', '12 Nov 2026, 08:00 AM – 15 Nov 2026, 04:00 PM', 94, 'Overdue', 'Overdue'),
    row('RV-2026-0128', 'AST-0037', 'Vikram Joshi', 'Maintenance', '13 Nov 2026, 06:00 PM', '09 Nov 2026, 09:00 AM – 13 Nov 2026, 06:00 PM', 138, 'Overdue', 'Overdue'),
    row('RV-2026-0126', 'AST-0020', 'Ananya Rao', 'IT Department', '12 Nov 2026, 05:00 PM', '08 Nov 2026, 10:00 AM – 12 Nov 2026, 05:00 PM', 163, 'Overdue', 'Overdue'),
    row('RV-2026-0147', 'AST-0049', 'Kabir Shah', 'Operations', '26 Nov 2026, 05:00 PM', '24 Nov 2026, 09:00 AM – 26 Nov 2026, 05:00 PM', 0, 'Due Today', 'Overdue'),
    row('RV-2026-0148', 'AST-0028', 'Meera Iyer', 'Marketing', '26 Nov 2026, 06:00 PM', '25 Nov 2026, 09:00 AM – 26 Nov 2026, 06:00 PM', 0, 'Due Today', 'Overdue'),
    row('RV-2026-0150', 'AST-0017', 'Aarav Mehta', 'Marketing', '18 Nov 2026, 09:00 AM', '18 Nov 2026, 09:00 AM – 18 Nov 2026, 05:00 PM', 0, 'No-show', 'No-show', 'Not picked up – 2 hr grace period expired; auto-cancel scheduled'),
    row('RV-2026-0151', 'AST-0049', 'Isha Verma', 'IT Department', '19 Nov 2026, 06:00 PM', '19 Nov 2026, 09:00 AM – 19 Nov 2026, 06:00 PM', 0, 'Conflict', 'Conflict', 'Overlaps RV-2026-0145 (checked-out 08:30 AM – 05:30 PM)'),
    row('RV-2026-0152', 'AST-0028', 'Rohan Desai', 'Operations', '20 Nov 2026, 05:00 PM', '20 Nov 2026, 09:00 AM – 20 Nov 2026, 05:00 PM', 0, 'Maintenance Block', 'Maintenance Block', 'Sensor calibration WO-0004 on 20 Nov – reschedule required'),
    row('RV-2026-0144', 'AST-0037', 'Neha Kulkarni', 'Maintenance', '21 Nov 2026, 05:00 PM', '17 Nov 2026, 09:00 AM – 21 Nov 2026, 05:00 PM', 0, 'Extension Requested', 'Extension Request', 'Requested +2 days to 23 Nov 2026 – plant shutdown extended')
  ], '2026-11-19'), []));

  readonly categories = [...new Set(RES_ASSETS.map((a) => a.category))];
  readonly names = RES_ASSETS.map((a) => a.name);
  readonly departments = RES_DEPARTMENTS;
  readonly custodians = RES_PEOPLE.map((p) => p.name);
  readonly durations = ['< 1 Day', '1 - 3 Days', '3 - 5 Days', '> 5 Days'];

  d = signal({ category: '', type: '', dept: '', cust: '', dur: '' });
  applied = signal({ category: '', type: '', dept: '', cust: '', dur: '' });
  search = signal('');
  tab = signal<Tab>('overdue');
  pageSize = signal(5);
  page = signal(1);
  selectedRv = signal('RV-2026-0136');
  toast = signal('');
  remarkOpen = signal(false);
  remarkText = signal('');

  /** Site chosen in the header; rows whose asset sits at no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  constructor() {
    effect(() => { this.siteScope.selected(); untracked(() => this.page.set(1)); });
  }

  readonly counts = computed(() => {
    const l = this.siteRows();
    const n = (s: ExState) => l.filter((r) => r.state === s).length;
    return { overdue: n('Overdue'), today: n('Due Today'), noshow: n('No-show'), conflict: n('Conflict'), maint: n('Maintenance Block'), extension: n('Extension Requested'), all: l.length };
  });
  readonly kpis = computed(() => {
    const c = this.counts(), od = this.siteRows().filter((r) => r.state === 'Overdue');
    const hrs = od.reduce((n, r) => n + r.overdueH, 0);
    return [
      { label: 'Open Exceptions', value: String(c.all), tone: 'blue' },
      { label: 'Overdue Assets', value: String(c.overdue), tone: 'lilac' }, { label: 'Total Overdue Time', value: hrs.toFixed(1) + ' hrs', tone: 'red' },
      { label: 'Average Delay', value: (od.length ? hrs / od.length / 24 : 0).toFixed(1) + ' days', tone: 'amber' }, { label: 'Pending Return', value: String(c.overdue + c.today), tone: 'blue' },
      { label: 'Extension Requested', value: String(c.extension), tone: 'green' },
      { label: 'No-show / Conflict / Maint. / Ext.', value: `${c.noshow} / ${c.conflict} / ${c.maint} / ${c.extension}`, tone: 'amber' }
    ];
  });
  private readonly tabState: Record<Exclude<Tab, 'all'>, ExState> = { overdue: 'Overdue', today: 'Due Today', noshow: 'No-show', conflict: 'Conflict', maint: 'Maintenance Block', extension: 'Extension Requested' };
  readonly filtered = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteRows().filter((r) =>
      (t === 'all' || r.state === this.tabState[t]) &&
      (!f.category || r.category === f.category) && (!f.type || r.name === f.type) && (!f.dept || r.dept === f.dept) && (!f.cust || r.custodian === f.cust) &&
      (!f.dur || (r.state === 'Overdue' && this.bucket(r.overdueH) === f.dur)) &&
      (!q || [r.rv, r.assetId, r.name, r.custodian].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly selected = computed(() => this.siteRows().find((r) => r.rv === this.selectedRv()) ?? this.siteRows()[0]);

  readonly summary = computed(() => {
    const od = this.siteRows().filter((r) => r.state === 'Overdue');
    const defs = [{ label: '> 5 Days', color: '#dc2626', key: '> 5 Days' }, { label: '3 - 5 Days', color: '#f97316', key: '3 - 5 Days' }, { label: '1 - 3 Days', color: '#facc15', key: '1 - 3 Days' }, { label: '< 1 Day', color: '#22c55e', key: '< 1 Day' }];
    const total = od.length;
    let acc = 0;
    const items = defs.map((x) => { const c = od.filter((r) => this.bucket(r.overdueH) === x.key).length; const pct = total ? (c / total) * 100 : 0; const from = acc; acc += pct; return { ...x, c, pct: Math.round(pct), from, to: acc }; });
    const gradient = total ? `conic-gradient(${items.filter((i) => i.c).map((i) => `${i.color} ${i.from}% ${i.to}%`).join(', ')})` : '#e8e6ee';
    return { total, items, gradient };
  });

  bucket(h: number): string { return h > 120 ? '> 5 Days' : h >= 72 ? '3 - 5 Days' : h >= 24 ? '1 - 3 Days' : '< 1 Day'; }
  over(h: number): string { return h ? `${Math.floor(h / 24)} Days ${h % 24} Hours` : 'Today'; }
  isReturn(r: OverdueRow): boolean { return r.state === 'Overdue' || r.state === 'Due Today'; }
  stateClass(s: ExState): string { return s === 'Overdue' || s === 'No-show' ? 'bad' : s === 'Conflict' ? 'cf' : s === 'Maintenance Block' ? 'mb' : s === 'Extension Requested' ? 'ex' : 'warn'; }
  initials = initials;
  icon(id: string): string { return RES_ASSETS.find((a) => a.id === id)?.icon ?? '📦'; }
  upd(k: 'category' | 'type' | 'dept' | 'cust' | 'dur', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); }
  reset(): void { const e = { category: '', type: '', dept: '', cust: '', dur: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
  remind(rv = this.selected().rv): void { const r = this.siteRows().find((x) => x.rv === rv); if (r) this.flash(`Return reminder sent to ${r.custodian} for ${r.rv}.`); }
  extend(): void {
    const s = this.selected();
    if (!this.isReturn(s)) { this.flash(`${s.rv} is a ${s.type.toLowerCase()} exception – use its own action.`); return; }
    this.rows.update((l) => l.map((r) => r.rv === s.rv ? { ...r, overdueH: Math.max(0, r.overdueH - 24), state: r.overdueH - 24 <= 0 ? 'Due Today' as const : r.state } : r));
    this.flash(`${s.rv} extended by 1 day.`);
  }
  forceCheckIn(rv = this.selected().rv): void {
    this.rows.update((l) => l.filter((r) => r.rv !== rv));
    this.selectedRv.set(this.siteRows()[0]?.rv ?? '');
    this.flash(`${rv} checked in.`);
  }
  /** Resolve a non-return exception locally (sample only). */
  resolve(rv: string, action: 'cancel-noshow' | 'reassign' | 'reschedule' | 'approve-ext' | 'reject-ext'): void {
    const msg: Record<typeof action, string> = {
      'cancel-noshow': `${rv} cancelled as no-show; asset released to availability.`,
      'reassign': `${rv} reassigned to an alternative asset in the same category.`,
      'reschedule': `${rv} moved to the next free slot after the maintenance block.`,
      'approve-ext': `Extension approved for ${rv}; return date updated.`,
      'reject-ext': `Extension rejected for ${rv}; original return date stands.`
    };
    this.rows.update((l) => l.filter((r) => r.rv !== rv));
    if (this.selectedRv() === rv) this.selectedRv.set(this.siteRows()[0]?.rv ?? '');
    this.flash(msg[action]);
  }
  contact(): void { this.flash(`Contacting ${this.selected().custodian}...`); }
  addRemark(): void {
    const t = this.remarkText().trim();
    if (!t) return;
    const rv = this.selected().rv;
    this.rows.update((l) => l.map((r) => r.rv === rv ? { ...r, remarks: [...r.remarks, t] } : r));
    this.remarkText.set(''); this.remarkOpen.set(false); this.flash('Remark added.');
  }
  exportReport(): void { this.flash('Reservation exceptions report exported.'); }
}
