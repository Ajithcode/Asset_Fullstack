import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService } from 'shared-ui';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { forkJoin } from 'rxjs';
import { mcError, mcSaveFile } from '../mc-api';
import { initials } from '../reservation.data';
import {
  AssetAvailabilityCalendar, ReservationApi, ReservationAssetOption, ReservationBoardQuery, ReservationBoardRow, ReservationDetails, ReservationFilters,
  ReservationSummary, fmtDateTime, localDay
} from '../reservation.api';
import { RowMenu } from '../row-menu/row-menu';

type Tab = 'requests' | 'booked' | 'rejected' | 'all';
/** Page tab → board tab of the service. */
const TABS: Record<Tab, string> = { requests: 'requests', booked: 'approved', rejected: 'rejected', all: 'all' };
const EMPTY = { category: '', type: '', req: '', rtype: '', status: '', from: '', to: '' };

@Component({
  selector: 'app-reservation-approval',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-approval.html',
  styleUrls: ['./reservation-approval.css', '../reservation-calendar/res-ext.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class ReservationApproval {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header (the board has no site filter, so it only resets paging). */
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(ReservationApi);

  constructor(private router: Router) {
    effect(() => { this.siteScope.selected(); untracked(() => this.page.set(1)); });
    this.api.boardFilters().subscribe({ next: (f) => this.filters.set(f), error: () => this.filters.set(null) });
    this.load();
  }

  readonly filters = signal<ReservationFilters | null>(null);
  readonly summary = signal<ReservationSummary | null>(null);
  readonly rows = signal<ReservationBoardRow[]>([]);
  readonly total = signal(0);
  readonly totalPages = signal(1);
  readonly tabCounts = signal<Record<string, number>>({});
  readonly loading = signal(false);
  readonly error = signal('');
  readonly busy = signal(false);

  readonly kpis = computed(() => {
    const s = this.summary(), v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Total Requests', value: v(s?.totalRequests), tone: 'lilac' }, { label: 'Approved', value: v(s?.approved), tone: 'green' }, { label: 'Pending Approval', value: v(s?.pendingApproval), tone: 'blue' },
      { label: 'Booked', value: v(s?.booked), tone: 'amber' }, { label: 'Rejected', value: v(s?.rejected), tone: 'red' }, { label: 'On-time Booking', value: s ? s.onTimeBookingPercent + '%' : '–', tone: 'lilac' }
    ];
  });
  readonly categories = computed(() => this.filters()?.categories ?? []);
  readonly names = computed(() => this.filters()?.assetTypes ?? []);
  readonly requestors = computed(() => ['All', ...(this.filters()?.requestors ?? []), ...(this.filters()?.departments ?? [])]);
  readonly requestTypes = computed(() => this.filters()?.requestTypes ?? []);
  readonly statuses = computed(() => this.filters()?.statuses ?? []);
  readonly weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];

  d = signal({ ...EMPTY });
  applied = signal({ ...EMPTY });
  search = signal('');
  tab = signal<Tab>('requests');
  pageSize = signal(5);
  page = signal(1);
  selectedId = signal('');
  readonly details = signal<ReservationDetails | null>(null);
  readonly avail = signal<AssetAvailabilityCalendar | null>(null);
  readonly alternatives = signal<ReservationAssetOption[]>([]);
  month = signal({ y: new Date().getFullYear(), m: new Date().getMonth() });
  selectedDate = signal(localDay(new Date()));
  picked = signal<number[]>([]);
  toast = signal('');

  readonly counts = computed(() => { const c = this.tabCounts(); return { req: c['requests'] ?? 0, booked: c['approved'] ?? 0, rej: c['rejected'] ?? 0, all: c['all'] ?? 0 }; });
  readonly pages = computed(() => Math.max(1, this.totalPages()));
  readonly visible = computed(() => this.rows());
  readonly selected = computed(() => this.details()?.reservation ?? null);
  readonly assetInfo = computed(() => this.details()?.assets[0] ?? null);
  readonly workflow = computed(() => this.details()?.workflow ?? []);
  readonly action = (key: string) => this.details()?.actions.find((a) => a.key === key) ?? null;
  readonly monthLabel = computed(() => new Date(this.month().y, this.month().m, 1).toLocaleDateString('en-GB', { month: 'long', year: 'numeric' }));
  readonly cells = computed(() => {
    const { y, m } = this.month();
    const lead = (new Date(y, m, 1).getDay() + 6) % 7, days = new Date(y, m + 1, 0).getDate();
    const states = new Map((this.avail()?.days ?? []).map((d) => [d.date, d.state]));
    const key = (n: number) => `${y}-${String(m + 1).padStart(2, '0')}-${String(n).padStart(2, '0')}`;
    return [...Array(lead).fill(null), ...Array.from({ length: days }, (_, i) => {
      const s = states.get(key(i + 1)) ?? '';
      return { n: i + 1, key: key(i + 1), reserved: ['reserved', 'pending', 'in-use', 'partial'].includes(s), maint: s === 'maintenance' };
    })];
  });
  readonly slots = computed(() => this.avail()?.date === this.selectedDate() ? this.avail()!.slots : []);
  /** Maintenance on a day of the selected reservation's next period (availability re-validated at confirmation). */
  readonly maintOnDate = computed(() => {
    const r = this.selected(), p = r?.nextPeriod;
    if (!p) return null;
    const first = localDay(new Date(p.start)), last = localDay(new Date(p.end));
    return (this.avail()?.days ?? []).find((d) => d.state === 'maintenance' && d.date >= first && d.date <= last) ?? null;
  });
  /** Approval status is shown separately from the reservation (booking) status. */
  readonly approvalStatus = computed(() => {
    const r = this.selected();
    if (!r) return '–';
    if (r.status === 'Rejected') return 'Rejected';
    if (r.status === 'Draft') return 'Not Submitted';
    const pending = r.approvalSteps.find((s) => s.status === 'Pending');
    return pending ? `Pending (Level ${pending.level})` : r.approvedAt ? 'Approved' : r.status === 'Pending Approval' ? 'Pending' : 'Approved';
  });
  readonly dateLabel = computed(() => new Date(this.selectedDate()).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }));

  initials = initials;
  dt = fmtDateTime;
  statusClass(s: string): string { return s === 'Pending Approval' || s === 'Draft' ? 'pend' : s === 'Approved' ? 'ok' : s === 'Booked' ? 'book' : s === 'In Use' || s === 'Completed' ? 'co' : 'rej'; }
  stageClass(state: string): string { return state === 'done' ? 'approved' : state === 'current' ? 'pending' : state === 'rejected' ? 'rejected' : 'not'; }
  upd(k: keyof typeof EMPTY, v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); this.load(); }
  reset(): void { this.d.set({ ...EMPTY }); this.applied.set({ ...EMPTY }); this.search.set(''); this.page.set(1); this.load(); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); this.load(); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); this.load(); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  private query(): ReservationBoardQuery {
    const f = this.applied();
    return {
      category: f.category, assetType: f.type, requestor: f.req, requestType: f.rtype, status: f.status, search: this.search().trim(), tab: TABS[this.tab()],
      from: f.from ? new Date(f.from + 'T00:00').toISOString() : undefined, to: f.to ? new Date(f.to + 'T23:59:59').toISOString() : undefined
    };
  }
  load(): void {
    const q = this.query();
    this.loading.set(true); this.error.set('');
    forkJoin({ board: this.api.board(q, this.page(), this.pageSize()), sum: this.api.boardSummary(q) }).subscribe({
      next: ({ board, sum }) => {
        this.rows.set(board.rows); this.total.set(board.totalCount); this.totalPages.set(board.totalPages); this.tabCounts.set(board.tabCounts);
        this.page.set(board.page); this.summary.set(sum); this.loading.set(false);
        if (!board.rows.some((r) => r.id === this.selectedId())) { if (board.rows[0]) this.select(board.rows[0]); else { this.selectedId.set(''); this.details.set(null); this.avail.set(null); } }
      },
      error: (e) => { this.loading.set(false); this.rows.set([]); this.error.set(mcError(e, 'Could not load the reservations.')); }
    });
  }
  select(r: ReservationBoardRow): void {
    this.selectedId.set(r.id); this.picked.set([]); this.alternatives.set([]);
    if (r.from) { const d = new Date(r.from); this.selectedDate.set(localDay(d)); this.month.set({ y: d.getFullYear(), m: d.getMonth() }); }
    this.loadDetails(r.id);
  }
  private loadDetails(id: string): void {
    this.api.details(id).subscribe({
      next: (d) => { if (this.selectedId() !== id) return; this.details.set(d); this.loadAvailability(); },
      error: (e) => this.flash(mcError(e, 'Could not load the reservation details.'))
    });
  }
  private loadAvailability(): void {
    const a = this.assetInfo();
    if (!a) { this.avail.set(null); return; }
    const { y, m } = this.month();
    this.api.assetAvailability(a.assetId, { month: `${y}-${String(m + 1).padStart(2, '0')}`, date: this.selectedDate() }).subscribe({
      next: (r) => { this.avail.set(r); this.loadAlternatives(); },
      error: () => this.avail.set(null)
    });
  }
  /** Free assets of the same category for the reservation period, offered when a maintenance block hits it. */
  private loadAlternatives(): void {
    const r = this.selected(), a = this.assetInfo();
    if (!this.maintOnDate() || !r?.nextPeriod || !a) { this.alternatives.set([]); return; }
    this.api.assetOptions({ category: a.category ?? undefined, from: r.nextPeriod.start, to: r.nextPeriod.end, excludeReservationId: r.id, limit: 10 }).subscribe({
      next: (l) => this.alternatives.set(l.filter((x) => x.available && x.assetId !== a.assetId).slice(0, 3)),
      error: () => this.alternatives.set([])
    });
  }
  shift(n: number): void { const { y, m } = this.month(); const dt = new Date(y, m + n, 1); this.month.set({ y: dt.getFullYear(), m: dt.getMonth() }); this.selectedDate.set(localDay(dt)); this.loadAvailability(); }
  pickDate(key: string): void { this.selectedDate.set(key); this.picked.set([]); this.loadAvailability(); }
  slotBooked(i: number): boolean { return this.slots()[i]?.state !== 'Available'; }
  togglePick(i: number): void { this.picked.update((p) => (p.includes(i) ? p.filter((x) => x !== i) : [...p, i])); }
  useAlt(id: string): void {
    const r = this.selected();
    if (!r) return;
    this.router.navigate(['/movement-custody/reservation-management/reservation-request'], { queryParams: { id: r.id, replace: this.assetInfo()?.assetId, asset: id } });
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
  private done(m: string): void { this.busy.set(false); this.flash(m); this.load(); if (this.selectedId()) this.loadDetails(this.selectedId()); }
  private fail(e: unknown, m: string): void { this.busy.set(false); this.flash(mcError(e, m)); }
  decide(row: ReservationBoardRow, status: 'Approved' | 'Rejected'): void {
    const no = row.reservationNumber ?? 'Reservation';
    if (status === 'Approved') {
      const remarks = window.prompt(`Remarks for approving ${no} (optional):`);
      if (remarks === null) return;
      this.busy.set(true);
      this.api.approve(row.id, remarks.trim()).subscribe({ next: () => this.done(`${no} approved.`), error: (e) => this.fail(e, 'Approval failed.') });
    } else {
      const reason = window.prompt(`Reason for rejecting ${no}:`)?.trim();
      if (!reason) { if (reason === '') this.flash('A rejection reason is required.'); return; }
      this.busy.set(true);
      this.api.reject(row.id, reason).subscribe({ next: () => this.done(`${no} rejected.`), error: (e) => this.fail(e, 'Rejection failed.') });
    }
  }
  confirm(): void {
    const r = this.selected();
    if (!r) return;
    const a = this.action('confirm');
    if (!a || !a.enabled) { this.flash(a?.disabledReason ?? (r.status === 'Booked' ? `${r.reservationNumber} is already booked.` : `${r.reservationNumber} must be approved before booking.`)); return; }
    this.busy.set(true);
    this.api.confirm(r.id).subscribe({ next: () => this.done(`${r.reservationNumber} booking confirmed.`), error: (e) => this.fail(e, 'Booking could not be confirmed.') });
  }
  /** Confirmed (booked) reservation → check-out of every asset for the current period. */
  convertToCheckOut(id = this.selectedId()): void {
    const no = this.rows().find((x) => x.id === id)?.reservationNumber ?? this.selected()?.reservationNumber ?? 'Reservation';
    this.busy.set(true);
    this.api.checkOut(id, {}).subscribe({ next: () => this.done(`${no} converted to check-out; reservation now In Use.`), error: (e) => this.fail(e, 'Check-out failed.') });
  }
  modify(): void {
    const r = this.selected();
    this.router.navigate(['/movement-custody/reservation-management/reservation-request'], { queryParams: r ? { id: r.id } : {} });
  }
  exportCsv(): void {
    this.api.boardExport(this.query()).subscribe({
      next: (r) => { mcSaveFile(r.body!, r.headers.get('Content-Disposition'), `reservations-${TABS[this.tab()]}.csv`); this.flash('Reservations exported.'); },
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }
}
