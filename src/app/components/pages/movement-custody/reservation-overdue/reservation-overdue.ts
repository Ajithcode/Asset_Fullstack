import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { forkJoin } from 'rxjs';
import { mcError, mcSaveFile } from '../mc-api';
import { initials } from '../reservation.data';
import { OverdueFilters, OverdueQuery, OverdueRow, ReservationApi, fmtDateTime } from '../reservation.api';
import { RowMenu } from '../row-menu/row-menu';

/** API tabs (overdue, due-today, all) plus exception kinds the service does not report yet. */
type Tab = 'all' | 'overdue' | 'today' | 'noshow' | 'conflict' | 'maint' | 'extension';
const API_TAB: Partial<Record<Tab, string>> = { overdue: 'overdue', today: 'due-today', all: 'all' };
const EMPTY = { category: '', type: '', dept: '', cust: '', dur: '', from: '', to: '' };
/** Duration buckets of the service (OverdueTabs.Durations) with their upper bound in hours. */
const BUCKETS = [{ key: '> 7 Days', color: '#dc2626', min: 168 }, { key: '3-7 Days', color: '#f97316', min: 72 }, { key: '1-3 Days', color: '#facc15', min: 24 }, { key: '< 1 Day', color: '#22c55e', min: 0 }];

@Component({
  selector: 'app-reservation-overdue',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-overdue.html',
  styleUrls: ['./reservation-overdue.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class ReservationOverdue {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  private readonly api = inject(ReservationApi);

  constructor() {
    this.api.overdueFilters().subscribe({ next: (f) => this.filters.set(f), error: () => this.filters.set(null) });
    this.load();
  }

  readonly filters = signal<OverdueFilters | null>(null);
  readonly rows = signal<OverdueRow[]>([]);
  /** Every overdue row for the filters (for the KPIs and the duration summary). */
  readonly overdueAll = signal<OverdueRow[]>([]);
  readonly total = signal(0);
  readonly totalPages = signal(1);
  readonly tabCounts = signal<Record<string, number>>({});
  readonly loading = signal(false);
  readonly error = signal('');
  readonly busy = signal(false);

  readonly categories = computed(() => this.filters()?.categories ?? []);
  readonly names = computed(() => this.filters()?.assetTypes ?? []);
  readonly departments = computed(() => this.filters()?.departments ?? []);
  readonly custodians = computed(() => this.filters()?.custodians ?? []);
  readonly durations = computed(() => this.filters()?.overdueDurations ?? []);

  d = signal({ ...EMPTY });
  applied = signal({ ...EMPTY });
  search = signal('');
  tab = signal<Tab>('overdue');
  pageSize = signal(5);
  page = signal(1);
  selectedKey = signal('');
  toast = signal('');

  readonly supported = computed(() => !!API_TAB[this.tab()]);
  readonly counts = computed(() => { const c = this.tabCounts(); return { overdue: c['overdue'] ?? 0, today: c['due-today'] ?? 0, all: c['all'] ?? 0 }; });
  readonly kpis = computed(() => {
    const c = this.counts(), od = this.overdueAll();
    const hours = od.reduce((t, r) => t + r.overdueHours, 0);
    return [
      { label: 'Overdue Assets', value: String(c.overdue), tone: 'lilac' },
      { label: 'Return Due Today', value: String(c.today), tone: 'blue' },
      { label: 'Reserved Assets Out', value: String(c.all), tone: 'green' },
      { label: 'Total Overdue Time', value: od.length ? `${Math.round(hours * 10) / 10} hrs` : '–', tone: 'red' },
      { label: 'Average Delay', value: od.length ? `${Math.round((hours / od.length / 24) * 10) / 10} days` : '–', tone: 'amber' }
    ];
  });
  readonly pages = computed(() => Math.max(1, this.totalPages()));
  readonly visible = computed(() => (this.supported() ? this.rows() : []));
  readonly key = (r: OverdueRow) => `${r.checkOutId}|${r.assetId}`;
  readonly selected = computed(() => this.rows().find((r) => this.key(r) === this.selectedKey()) ?? this.rows()[0] ?? null);

  readonly summary = computed(() => {
    const od = this.overdueAll(), total = od.length;
    let acc = 0;
    const items = BUCKETS.map((x) => { const c = od.filter((r) => this.bucket(r.overdueHours) === x.key).length; const pct = total ? (c / total) * 100 : 0; const from = acc; acc += pct; return { label: x.key, color: x.color, c, pct: Math.round(pct), from, to: acc }; });
    const gradient = total ? `conic-gradient(${items.filter((i) => i.c).map((i) => `${i.color} ${i.from}% ${i.to}%`).join(', ')})` : '#e8e6ee';
    return { total, items, gradient };
  });

  bucket(h: number): string { return (BUCKETS.find((b) => h >= b.min) ?? BUCKETS[BUCKETS.length - 1]).key; }
  over(r: OverdueRow): string { return r.overdueBy ?? (r.status === 'Due Today' ? 'Today' : '–'); }
  stateClass(s: string): string { return s === 'Overdue' ? 'bad' : s === 'Due Today' ? 'warn' : 'ex'; }
  dt = fmtDateTime;
  initials = initials;
  can(r: OverdueRow | null, key: string): boolean { return !!r?.actions.some((a) => a.key === key && a.enabled); }
  upd(k: keyof typeof EMPTY, v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); this.load(); }
  reset(): void { this.d.set({ ...EMPTY }); this.applied.set({ ...EMPTY }); this.search.set(''); this.page.set(1); this.load(); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); if (this.supported()) this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); this.load(); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); this.load(); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  private query(tab?: string): OverdueQuery {
    const f = this.applied();
    return {
      category: f.category, assetType: f.type, department: f.dept, custodian: f.cust, overdueDuration: f.dur, search: this.search().trim(),
      tab: tab ?? API_TAB[this.tab()] ?? 'all',
      from: f.from ? new Date(f.from + 'T00:00').toISOString() : undefined, to: f.to ? new Date(f.to + 'T23:59:59').toISOString() : undefined
    };
  }
  load(): void {
    this.loading.set(true); this.error.set('');
    forkJoin({ page: this.api.overdue(this.query(), this.page(), this.pageSize()), od: this.api.overdue(this.query('overdue'), 1, 100) }).subscribe({
      next: ({ page, od }) => {
        this.rows.set(page.rows); this.total.set(page.totalCount); this.totalPages.set(page.totalPages); this.page.set(page.page);
        this.tabCounts.set(page.tabCounts); this.overdueAll.set(od.rows); this.loading.set(false);
        if (!page.rows.some((r) => this.key(r) === this.selectedKey())) this.selectedKey.set(page.rows[0] ? this.key(page.rows[0]) : '');
      },
      error: (e) => { this.loading.set(false); this.rows.set([]); this.overdueAll.set([]); this.error.set(mcError(e, 'Could not load the reserved assets.')); }
    });
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
  private notAvailable(what: string): void { this.flash(`${what} is not available yet.`); }
  remind(): void { this.notAvailable('Sending a return reminder'); }
  contact(): void { this.notAvailable('Contacting the custodian from here'); }
  addRemark(): void { this.notAvailable('Adding remarks'); }
  /** Extend the check-out by one day from its expected return (POST /api/check-outs/{id}/extend). */
  extend(r = this.selected()): void {
    if (!r) return;
    if (!this.can(r, 'extend')) { this.flash('This check-out cannot be extended.'); return; }
    const reason = window.prompt(`Reason for extending ${r.checkOutNumber ?? 'the check-out'} of ${r.assetCode ?? r.assetId} by 1 day:`)?.trim();
    if (!reason) { if (reason === '') this.flash('A reason is required.'); return; }
    const base = Math.max(new Date(r.expectedReturnAt).getTime(), Date.now());
    this.busy.set(true);
    this.api.extendCheckOut(r.checkOutId, new Date(base + 86_400_000).toISOString(), reason).subscribe({
      next: () => { this.busy.set(false); this.flash(`${r.checkOutNumber ?? 'Check-out'} extended by 1 day.`); this.load(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Extension failed.')); }
    });
  }
  forceCheckIn(r = this.selected()): void {
    if (!r) return;
    if (!window.confirm(`Check in ${r.assetCode ?? r.assetId} for ${r.reservationNumber ?? 'the reservation'} now?`)) return;
    this.busy.set(true);
    this.api.checkIn(r.reservationId, { assetIds: [r.assetId] }).subscribe({
      next: () => { this.busy.set(false); this.flash(`${r.assetCode ?? r.assetId} checked in.`); this.load(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Check-in failed.')); }
    });
  }
  exportReport(): void {
    this.api.overdueExport(this.query()).subscribe({
      next: (r) => { mcSaveFile(r.body!, r.headers.get('Content-Disposition'), `reserved-assets-${this.query().tab}.csv`); this.flash('Reservation exceptions report exported.'); },
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }
}
