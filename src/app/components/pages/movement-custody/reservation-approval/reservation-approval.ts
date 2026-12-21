import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellDayText, shellMonthPeriod } from 'shared-ui';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { RES_ASSETS, RES_DEPARTMENTS, RES_PEOPLE, RES_SCHEDULE, initials, resAsset } from '../reservation.data';
import { RES_WAITLIST, ResWaitEntry, anyResAsset, recommendAlternatives, waitPosition } from '../reservation.data';
import { RowMenu } from '../row-menu/row-menu';

/** '14:30' → '02:30 PM'. */
const to12 = (t: string): string => { const [h, m] = t.split(':').map(Number); return `${String(h % 12 || 12).padStart(2, '0')}:${String(m).padStart(2, '0')} ${h < 12 ? 'AM' : 'PM'}`; };

type ResStatus = 'Pending Approval' | 'Approved' | 'Booked' | 'Rejected' | 'Checked-Out';
type Tab = 'requests' | 'booked' | 'rejected' | 'all';

interface Reservation {
  rv: string; assetId: string; name: string; category: string; requestor: string; dept: string; purpose: string;
  dateKey: string; from: string; to: string; duration: string; status: ResStatus;
  location: string; requestType: string; costCenter: string; project: string; approver: string;
}
const mk = (rv: string, assetId: string, requestor: string, dept: string, purpose: string, dateKey: string, from: string, to: string, duration: string, status: ResStatus, location: string, costCenter: string, project: string, approver: string): Reservation => {
  const a = resAsset(assetId);
  return { rv, assetId, name: a.name, category: a.category, requestor, dept, purpose, dateKey, from, to, duration, status, location, requestType: 'Asset Reservation', costCenter, project, approver };
};

@Component({
  selector: 'app-reservation-approval',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-approval.html',
  styleUrls: ['./reservation-approval.css', '../reservation-calendar/res-ext.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class ReservationApproval {
  readonly period = shellMonthPeriod();
  /** '2026-12-12' → '12 Dec 2026'. */
  dmy(k: string): string { return shellDayText(k); }
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  constructor(private router: Router) {
    effect(() => { this.siteScope.selected(); untracked(() => this.page.set(1)); });
  }

  readonly rows = signal<Reservation[]>(mockOnly(() => shellDates<Reservation[]>([
    mk('RV-2026-0146', 'AST-0017', 'Isha Verma', 'IT Department', 'Training Session', '2026-11-20', '09:00 AM', '05:00 PM', '8 Hours', 'Pending Approval', 'Tech Park Office › Floor 1', 'CC-IT-002', 'TRN-2026-019', 'Vikram Joshi (Asset Manager)'),
    mk('RV-2026-0145', 'AST-0049', 'Rohan Desai', 'Operations', 'Tech Park Office', '2026-11-19', '09:00 AM', '05:30 PM', '8.5 Hours', 'Approved', 'Tech Park Office › Floor 1', 'CC-OP-001', 'PRJ-2026-014', 'Vikram Joshi (Asset Manager)'),
    mk('RV-2026-0144', 'AST-0028', 'Neha Kulkarni', 'Marketing', 'Event Coverage', '2026-11-18', '08:30 AM', '06:00 PM', '9.5 Hours', 'Booked', 'Tech Park Office › Marketing', 'CC-MK-003', 'EVT-2026-007', 'Vikram Joshi (Asset Manager)'),
    mk('RV-2026-0143', 'AST-0037', 'Vikram Joshi', 'Maintenance', 'Plant Maintenance', '2026-11-17', '09:00 AM', '04:00 PM', '7 Hours', 'Approved', 'Riverside Plant › Store', 'CC-MN-004', 'MNT-2026-031', 'Vikram Joshi (Asset Manager)'),
    mk('RV-2026-0142', 'AST-0020', 'Ananya Rao', 'IT Department', 'Townhall Meeting', '2026-11-16', '10:00 AM', '04:00 PM', '6 Hours', 'Rejected', 'Tech Park Office › Floor 2', 'CC-IT-002', 'TWN-2026-002', 'Vikram Joshi (Asset Manager)')
  ], '2026-11-19'), []));
  readonly kpis = computed(() => {
    const l = this.siteRows();
    const n = (st: ResStatus) => l.filter((r) => r.status === st).length;
    const ok = l.filter((r) => r.status === 'Approved' || r.status === 'Booked' || r.status === 'Checked-Out').length;
    return [
      { label: 'Total Requests', value: String(l.length), tone: 'lilac' }, { label: 'Approved', value: String(n('Approved')), tone: 'green' }, { label: 'Pending Approval', value: String(n('Pending Approval')), tone: 'blue' },
      { label: 'Booked', value: String(n('Booked')), tone: 'amber' }, { label: 'Rejected', value: String(n('Rejected')), tone: 'red' }, { label: 'Approval Rate', value: l.length ? ((ok / l.length) * 100).toFixed(1) + '%' : '—', tone: 'lilac' }
    ];
  });
  readonly categories = [...new Set(RES_ASSETS.map((a) => a.category))];
  readonly names = RES_ASSETS.map((a) => a.name);
  readonly requestors = ['All', ...RES_PEOPLE.map((p) => p.name), ...RES_DEPARTMENTS];
  readonly statuses: ResStatus[] = ['Pending Approval', 'Approved', 'Booked', 'Rejected', 'Checked-Out'];
  readonly slots = ['09:00 AM – 05:00 PM', '05:00 PM – 06:00 PM', '06:00 PM – 07:00 PM'];
  readonly weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];

  d = signal({ category: '', type: '', req: '', rtype: '', status: '' });
  applied = signal({ category: '', type: '', req: '', rtype: '', status: '' });
  search = signal('');
  tab = signal<Tab>('requests');
  pageSize = signal(5);
  page = signal(1);
  selectedRv = signal('RV-2026-0146');
  month = signal({ y: 2026, m: 10 });
  selectedDate = signal(shellDateText('2026-11-20', '2026-11-19'));
  picked = signal<number[]>([]);
  toast = signal('');

  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));

  readonly counts = computed(() => ({
    req: this.siteRows().filter((r) => r.status === 'Pending Approval').length,
    booked: this.siteRows().filter((r) => r.status === 'Approved' || r.status === 'Booked').length,
    rej: this.siteRows().filter((r) => r.status === 'Rejected').length, all: this.siteRows().length }));
  readonly filtered = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteRows().filter((r) =>
      (t === 'all' || (t === 'requests' && r.status === 'Pending Approval') || (t === 'booked' && (r.status === 'Approved' || r.status === 'Booked')) || (t === 'rejected' && r.status === 'Rejected')) &&
      (!f.category || r.category === f.category) && (!f.type || r.name === f.type) && (!f.req || f.req === 'All' || r.requestor === f.req || r.dept === f.req) &&
      (!f.rtype || f.rtype === 'All' || r.requestType === f.rtype) && (!f.status || r.status === f.status) &&
      (!q || [r.rv, r.assetId, r.name, r.requestor].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly selected = computed(() => this.siteRows().find((r) => r.rv === this.selectedRv()) ?? this.siteRows()[0] ?? this.rows()[0]);
  readonly assetInfo = computed(() => anyResAsset(this.selected().assetId));
  readonly workflow = computed(() => {
    const s = this.selected().status;
    const l1 = 'Approved', l2 = s === 'Pending Approval' ? 'Pending' : s === 'Rejected' ? 'Rejected' : 'Approved';
    return [
      { title: 'Level 1 – Department Head', who: 'Neha Kulkarni (IT Head)', when: shellDateText('19 Nov 2026, 11:30 AM', '2026-11-19'), state: l1 },
      { title: 'Level 2 – Asset Manager', who: 'Vikram Joshi (Asset Manager)', when: '', state: l2 },
      { title: 'Level 3 – Operations (Optional)', who: 'Sanjay Patil (Operations)', when: '', state: 'Not Required' }
    ];
  });
  readonly monthLabel = computed(() => new Date(this.month().y, this.month().m, 1).toLocaleDateString('en-GB', { month: 'long', year: 'numeric' }));
  readonly cells = computed(() => {
    const { y, m } = this.month();
    const lead = (new Date(y, m, 1).getDay() + 6) % 7, days = new Date(y, m + 1, 0).getDate();
    const reserved = new Set(this.rows().filter((r) => r.status !== 'Rejected').map((r) => r.dateKey));
    const key = (n: number) => `${y}-${String(m + 1).padStart(2, '0')}-${String(n).padStart(2, '0')}`;
    const maint = new Set(RES_SCHEDULE.filter((e) => e.kind === 'maint' && e.assetId === this.selected().assetId).map((e) => e.date));
    return [...Array(lead).fill(null), ...Array.from({ length: days }, (_, i) => ({ n: i + 1, key: key(i + 1), reserved: reserved.has(key(i + 1)), maint: maint.has(key(i + 1)) }))];
  });
  /** Maintenance blocks for the selected asset on its reservation date (availability re-validated at confirmation). */
  readonly maintOnDate = computed(() => RES_SCHEDULE.find((e) => e.kind === 'maint' && e.assetId === this.selected().assetId && e.date === this.selected().dateKey));
  /** Approval status is shown separately from the reservation (booking) status. */
  readonly approvalStatus = computed(() => { const s = this.selected().status; return s === 'Pending Approval' ? 'Pending (Level 2)' : s === 'Rejected' ? 'Rejected' : 'Approved'; });
  readonly reservationStatus = computed(() => { const s = this.selected().status; return s === 'Booked' ? 'Confirmed' : s === 'Checked-Out' ? 'In Use (Converted to Check-Out)' : s === 'Approved' ? 'Awaiting Confirmation' : s === 'Rejected' ? 'Cancelled' : 'Requested'; });
  readonly dateLabel = computed(() => new Date(this.selectedDate()).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }));

  initials = initials;
  statusClass(s: ResStatus): string { return s === 'Pending Approval' ? 'pend' : s === 'Approved' ? 'ok' : s === 'Booked' ? 'book' : s === 'Checked-Out' ? 'co' : 'rej'; }
  upd(k: 'category' | 'type' | 'req' | 'rtype' | 'status', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); }
  reset(): void { const e = { category: '', type: '', req: '', rtype: '', status: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  select(r: Reservation): void { this.selectedRv.set(r.rv); this.selectedDate.set(r.dateKey); this.picked.set([]); }
  shift(n: number): void { const { y, m } = this.month(); const dt = new Date(y, m + n, 1); this.month.set({ y: dt.getFullYear(), m: dt.getMonth() }); }
  pickDate(key: string): void { this.selectedDate.set(key); this.picked.set([]); }
  slotBooked(i: number): boolean { return i === 0 && this.selected().dateKey === this.selectedDate() && this.selected().status !== 'Rejected'; }
  togglePick(i: number): void { this.picked.update((p) => (p.includes(i) ? p.filter((x) => x !== i) : [...p, i])); }

  /** Waitlist management: queued requests per taken slot; a slot is freed when its blocking reservation is rejected / cancelled. */
  readonly waitlist = RES_WAITLIST;
  wlFilter = signal<'active' | 'all'>('active');
  readonly waitRows = computed(() => {
    const all = this.waitlist();
    return all.filter((w) => this.wlFilter() === 'all' || w.status === 'Waiting').map((w) => {
      const a = anyResAsset(w.assetId);
      return { ...w, name: a.name, pos: w.status === 'Waiting' ? waitPosition(w, all) : 0, freed: w.status === 'Waiting' && this.slotFreed(w) };
    });
  });
  readonly waitCount = computed(() => this.waitlist().filter((w) => w.status === 'Waiting').length);
  slotFreed(w: ResWaitEntry): boolean {
    const b = this.rows().find((r) => r.rv === w.blockingRv);
    return !!b && b.status === 'Rejected';
  }
  /** Promote the first waiting request of a freed slot into a new reservation request (Pending Approval). */
  promote(w: ResWaitEntry): void {
    if (!this.slotFreed(w)) { this.flash(`${w.id}: slot is still held by ${w.blockingRv} – cannot promote yet.`); return; }
    const all = this.waitlist();
    if (waitPosition(w, all) !== 1) { this.flash(`${w.id}: only position #1 can be promoted first.`); return; }
    const rv = `RV-2026-${String(148 + all.filter((x) => x.status === 'Promoted').length).padStart(4, '0')}`;
    const hrs = (+w.end.slice(0, 2) * 60 + +w.end.slice(3) - (+w.start.slice(0, 2) * 60 + +w.start.slice(3))) / 60;
    this.rows.update((l) => [mk(rv, w.assetId, w.requestor, w.dept, w.purpose, w.date, to12(w.start), to12(w.end), `${hrs} Hours`, 'Pending Approval', anyResAsset(w.assetId).location, '—', '—', 'Vikram Joshi (Asset Manager)'), ...l]);
    this.waitlist.update((l) => l.map((x) => (x.id === w.id ? { ...x, status: 'Promoted' as const, promotedRv: rv } : x)));
    this.flash(`${w.id} promoted to ${rv} (Pending Approval) – ${w.requestor} notified; remaining waitlist positions moved up.`);
  }
  withdraw(w: ResWaitEntry): void {
    this.waitlist.update((l) => l.map((x) => (x.id === w.id ? { ...x, status: 'Withdrawn' as const } : x)));
    this.flash(`${w.id} removed from the waitlist.`);
  }
  /** Alternative assets for the selected reservation when its date has a maintenance block (conflict). */
  readonly altForSelected = computed(() => {
    if (!this.maintOnDate()) return [];
    const s = this.selected();
    return recommendAlternatives(s.assetId, [], (id) => !RES_SCHEDULE.some((e) => e.assetId === id && e.date === s.dateKey)).slice(0, 3);
  });
  useAlt(id: string): void {
    const s = this.selected(), a = anyResAsset(id);
    this.rows.update((l) => l.map((r) => (r.rv === s.rv ? { ...r, assetId: a.id, name: a.name, category: a.category } : r)));
    this.flash(`${s.rv} reassigned to alternative asset ${a.id} – availability re-validated.`);
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
  decide(rv: string, status: 'Approved' | 'Rejected'): void {
    this.rows.update((l) => l.map((r) => (r.rv === rv && r.status === 'Pending Approval' ? { ...r, status } : r)));
    this.flash(`${rv} ${status.toLowerCase()}.`);
    const waiting = this.waitlist().filter((w) => w.status === 'Waiting' && w.blockingRv === rv).length;
    if (status === 'Rejected' && waiting) this.flash(`${rv} rejected – slot freed; ${waiting} waitlisted request(s) can now be promoted.`);
    this.page.set(Math.min(this.page(), this.pages()));
  }
  confirm(): void {
    const s = this.selected();
    if (s.status !== 'Approved') { this.flash(s.status === 'Booked' ? `${s.rv} is already booked.` : `${s.rv} must be approved before booking.`); return; }
    const m = this.maintOnDate();
    if (m) { this.flash(`Availability check failed: ${s.assetId} has a maintenance block on this date (${m.note ?? 'Maintenance'}).`); return; }
    this.rows.update((l) => l.map((r) => (r.rv === s.rv ? { ...r, status: 'Booked' as const } : r)));
    this.flash(`${s.rv} booking confirmed.`);
  }
  /** Confirmed (booked) reservation → check-out: custody moves to the requestor, asset becomes unavailable, reservation becomes In Use. */
  convertToCheckOut(rv = this.selected().rv): void {
    const r = this.rows().find((x) => x.rv === rv);
    if (!r) return;
    if (r.status !== 'Booked') { this.flash(`Only confirmed (booked) reservations can be converted to check-out.`); return; }
    this.rows.update((l) => l.map((x) => (x.rv === rv ? { ...x, status: 'Checked-Out' as const } : x)));
    this.flash(`${rv} converted to check-out – ${r.assetId} issued to ${r.requestor}; reservation now In Use.`);
  }
  modify(): void { this.router.navigateByUrl('/movement-custody/reservation-management/reservation-request'); }
}
