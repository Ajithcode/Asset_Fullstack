import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { forkJoin } from 'rxjs';
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { mcError, mcSaveFile } from '../mc-api';
import { initials, policyRows } from '../reservation.data';
import {
  CalendarAssetDetails, CalendarAssetRow, CalendarBlock, CalendarFilters, CalendarQuery, CalendarSummary, Reservation, ReservationApi,
  ReservationOptions, ReservationUtilization, fmtDateTime, localDay
} from '../reservation.api';
import { RowMenu } from '../row-menu/row-menu';

type View = 'day' | 'week' | 'month';
/** CSS kind of a calendar block: reserved, multi (pending request), inuse (checked out / overdue) or maint. */
type ResKind = 'reserved' | 'inuse' | 'maint' | 'multi';

interface CalEvent { id: string; assetId: string; date: string; kind: ResKind; type: string; time: string; rv?: string; reservationId?: string; note?: string; }
interface CalAsset { id: string; code: string; name: string; location: string; icon: string; category: string; type: string; status: string; }
interface UpcomingRow { id: string; rv: string; assetId: string; name: string; by: string; purpose: string; from: string; to: string; status: string; date: string; }

const parse = (k: string) => { const [y, m, d] = k.split('-').map(Number); return new Date(y, m - 1, d); };
const add = (k: string, n: number) => { const d = parse(k); d.setDate(d.getDate() + n); return localDay(d); };
const monday = (k: string) => { const d = parse(k); return add(k, -((d.getDay() + 6) % 7)); };
const OPEN = ['Pending Approval', 'Approved', 'Booked', 'In Use', 'Overdue'];

@Component({
  selector: 'app-reservation-calendar',
  standalone: true,
  imports: [FormsModule, RouterLink, RouterLinkActive],
  templateUrl: './reservation-calendar.html',
  styleUrls: ['./reservation-calendar.css', './res-ext.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class ReservationCalendar {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  private readonly api = inject(ReservationApi);
  constructor(private router: Router) {
    this.loadOptions();
    this.load();
  }

  /** Site chosen in the header; assets whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly today = localDay(new Date());
  readonly legendBookings = [{ c: 'reserved', t: 'Reserved (Booking)' }, { c: 'multi', t: 'Pending Request' }];
  readonly legendBlocking = [{ c: 'inuse', t: 'In Use / Overdue (Active Check-Out)' }, { c: 'maint', t: 'Maintenance Block / Unavailable' }];

  readonly filters = signal<CalendarFilters | null>(null);
  readonly options = signal<ReservationOptions | null>(null);
  readonly summary = signal<CalendarSummary | null>(null);
  readonly util = signal<ReservationUtilization | null>(null);
  readonly rows = signal<CalendarAssetRow[]>([]);
  readonly totalAssets = signal(0);
  readonly days = signal<string[]>([]);
  readonly reservations = signal<Reservation[]>([]);
  readonly details = signal<CalendarAssetDetails | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly busy = signal(false);

  readonly kpis = computed(() => {
    const s = this.summary();
    const v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Reservable Assets', value: v(s?.reservableAssets), tone: 'lilac' }, { label: 'Reserved', value: v(s?.reserved), tone: 'green' }, { label: 'Available', value: v(s?.available), tone: 'blue' },
      { label: 'In Use (Checked-Out)', value: v(s?.inUse), tone: 'amber' }, { label: 'Overdue', value: v(s?.overdue), tone: 'red' }, { label: 'Maintenance Blocked', value: v(s?.underMaintenance), tone: 'blue' },
      { label: 'Reservation Utilization', value: s ? s.utilizationPercent + '%' : '–', tone: 'lilac' }
    ];
  });
  readonly categories = computed(() => this.filters()?.categories ?? []);
  readonly locations = computed(() => this.filters()?.locations ?? []);
  readonly owners = computed(() => this.filters()?.custodians ?? []);
  readonly names = computed(() => this.filters()?.assetTypes ?? []);
  readonly policy = computed(() => policyRows(this.options()?.policy ?? null));

  mode = signal<'calendar' | 'list'>('calendar');
  view = signal<View>('week');
  anchor = signal(monday(localDay(new Date())));
  f = signal({ category: '', type: '', location: '', owner: '' });
  selectedAsset = signal('');
  showPolicy = signal(true);
  showPolicyCfg = signal(true);
  toast = signal('');

  readonly assets = computed<CalAsset[]>(() => this.rows().map((a) => ({
    id: a.assetId, code: a.assetCode, name: a.assetName ?? '–', location: a.location ?? '–', icon: '📦', category: a.category ?? '–', type: a.assetType ?? '–', status: a.status
  })));
  /** Blocks of every asset, split per local day they cover. */
  readonly events = computed<CalEvent[]>(() => {
    const out: CalEvent[] = [];
    for (const a of this.rows()) {
      a.blocks.forEach((b, i) => {
        for (const day of this.blockDays(b)) {
          out.push({ id: `${a.assetId}-${i}-${day}`, assetId: a.assetId, date: day, kind: this.kindOf(b.type), type: b.type, time: b.label,
            rv: b.reservationNumber ?? undefined, reservationId: b.reservationId ?? undefined, note: [b.reference, b.holder].filter(Boolean).join(' · ') || undefined });
        }
      });
    }
    return out;
  });

  readonly siteAssets = computed(() => this.assets().filter((a) => !siteIdOf(a.location) || this.siteScope.matches(a.location)));
  /** Filters are applied by the service; the header site scope is applied here. */
  readonly filteredAssets = computed(() => this.siteAssets());
  readonly rangeLabel = computed(() => {
    const a = parse(this.anchor()), v = this.view();
    const f = (d: Date) => d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
    if (v === 'day') return f(a);
    if (v === 'week') return `${f(a)} – ${f(parse(add(this.anchor(), 6)))}`;
    return a.toLocaleDateString('en-GB', { month: 'long', year: 'numeric' });
  });
  readonly monthCells = computed(() => {
    const a = parse(this.anchor()), y = a.getFullYear(), m = a.getMonth();
    const lead = (new Date(y, m, 1).getDay() + 6) % 7, n = new Date(y, m + 1, 0).getDate();
    const ids = new Set(this.filteredAssets().map((x) => x.id));
    return [...Array(lead).fill(null), ...Array.from({ length: n }, (_, i) => { const k = localDay(new Date(y, m, i + 1)); const ev = this.events().filter((e) => e.date === k && ids.has(e.assetId)); return { n: i + 1, key: k, ev }; })];
  });
  readonly listRows = computed(() => {
    const ids = new Set(this.filteredAssets().map((x) => x.id));
    return this.events().filter((e) => ids.has(e.assetId)).sort((a, b) => a.date.localeCompare(b.date) || a.time.localeCompare(b.time));
  });
  readonly sel = computed<CalAsset | null>(() => this.siteAssets().find((a) => a.id === this.selectedAsset()) ?? this.siteAssets()[0] ?? null);
  /** Separate status dimensions for the selected asset, from its state now and its upcoming blocks. */
  readonly selDims = computed(() => {
    const d = this.details(), up = d?.upcoming ?? [];
    const now = Date.now(), today = (b: CalendarBlock) => new Date(b.start).getTime() <= now + 86_400_000 && new Date(b.end).getTime() >= now;
    const booked = (b: CalendarBlock) => b.type === 'Reserved' || b.type === 'Pending';
    return {
      reservation: up.some((b) => booked(b) && today(b)) ? 'Reserved Today' : up.some(booked) ? 'Upcoming Booking' : 'None',
      usage: d?.status === 'In Use' || d?.status === 'Overdue' ? `${d.status} (Checked-Out)` : 'Idle',
      maintenance: d?.status === 'Maintenance' ? 'Maintenance Block Now' : up.some((b) => b.type === 'Maintenance') ? 'Block Scheduled' : 'None'
    };
  });
  readonly maintBlocks = computed(() => {
    const ids = new Set(this.filteredAssets().map((x) => x.id));
    const seen = new Set<string>();
    return this.events().filter((e) => e.kind === 'maint' && ids.has(e.assetId)).filter((e) => { const k = e.id.replace(/-\d{4}-\d{2}-\d{2}$/, ''); if (seen.has(k)) return false; seen.add(k); return true; })
      .sort((a, b) => a.date.localeCompare(b.date));
  });
  /** Open reservations whose current or next period starts within the next 7 days. */
  readonly upcoming = computed<UpcomingRow[]>(() => {
    const now = Date.now(), limit = now + 7 * 86_400_000;
    return this.reservations()
      .filter((r) => OPEN.includes(r.status) && r.nextPeriod && new Date(r.nextPeriod.start).getTime() <= limit && new Date(r.nextPeriod.end).getTime() >= now)
      .filter((r) => { const loc = r.location?.name; return !loc || !siteIdOf(loc) || this.siteScope.matches(loc); })
      .sort((a, b) => (a.nextPeriod!.start).localeCompare(b.nextPeriod!.start))
      .map((r) => ({
        id: r.id, rv: r.reservationNumber ?? '–', assetId: r.items[0]?.assetCode ?? r.items[0]?.assetId ?? '–',
        name: (r.items[0]?.assetName ?? '–') + (r.items.length > 1 ? ` +${r.items.length - 1}` : ''),
        by: r.reserveFor?.custodianName ?? r.requestor?.custodianName ?? r.requestedBy ?? '–', purpose: r.purpose ?? '–',
        from: fmtDateTime(r.nextPeriod!.start), to: fmtDateTime(r.nextPeriod!.end), status: r.status, date: localDay(new Date(r.nextPeriod!.start))
      }));
  });

  initials = initials;
  asset(id: string): CalAsset { return this.assets().find((a) => a.id === id) ?? { id, code: id, name: '–', location: '–', icon: '📦', category: '–', type: '–', status: '–' }; }
  eventsFor(assetId: string, date: string): CalEvent[] { return this.events().filter((e) => e.assetId === assetId && e.date === date); }
  label(e: CalEvent): string { return e.kind === 'maint' ? 'Maintenance Block' : e.type === 'In Use' ? 'Checked-Out' : e.type; }
  time(e: CalEvent): string { return e.time || '(All Day)'; }
  tip(e: CalEvent): string { return [this.asset(e.assetId).code, this.label(e), this.time(e), e.rv ?? '', e.note ?? ''].filter(Boolean).join(' · '); }
  dayHead(k: string): { wd: string; dm: string; today: boolean } { const d = parse(k); return { wd: d.toLocaleDateString('en-GB', { weekday: 'short' }), dm: d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' }), today: k === this.today }; }
  fmtDate(k: string): string { return parse(k).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }); }
  blockTime(b: CalendarBlock): string { return `${fmtDateTime(b.start)} – ${fmtDateTime(b.end)}`; }
  setF(k: 'category' | 'type' | 'location' | 'owner', v: string): void { this.f.update((x) => ({ ...x, [k]: v })); this.load(); }
  shift(n: number): void {
    const v = this.view();
    if (v === 'month') { const d = parse(this.anchor()); d.setMonth(d.getMonth() + n, 1); this.anchor.set(localDay(d)); }
    else this.anchor.set(add(this.anchor(), n * (v === 'week' ? 7 : 1)));
    this.load();
  }
  setView(v: View): void { this.view.set(v); if (v === 'week') this.anchor.set(monday(this.anchor())); this.load(); }
  goDay(k: string): void { this.anchor.set(k); this.view.set('day'); this.load(); }

  private query(): CalendarQuery {
    const f = this.f();
    return { category: f.category, assetType: f.type, location: f.location, custodian: f.owner, view: this.view(), date: this.anchor() };
  }
  private loadOptions(): void {
    this.api.calendarFilters().subscribe({ next: (r) => this.filters.set(r), error: () => this.filters.set(null) });
    this.api.options().subscribe({ next: (r) => this.options.set(r), error: () => this.options.set(null) });
    this.loadReservations();
  }
  private loadReservations(): void {
    this.api.list().subscribe({ next: (r) => this.reservations.set(r), error: (e) => this.flash(mcError(e, 'Could not load the reservations.')) });
  }
  load(): void {
    const q = this.query();
    this.loading.set(true); this.error.set('');
    forkJoin({ cal: this.api.calendar(q), sum: this.api.calendarSummary(q), util: this.api.utilization({ month: this.anchor().slice(0, 7) }) }).subscribe({
      next: ({ cal, sum, util }) => {
        this.rows.set(cal.assets); this.days.set(this.view() === 'month' ? [] : cal.days); this.totalAssets.set(cal.totalCount);
        this.summary.set(sum); this.util.set(util); this.loading.set(false);
        if (!cal.assets.some((a) => a.assetId === this.selectedAsset())) this.select(cal.assets[0]?.assetId ?? '');
      },
      error: (e) => { this.loading.set(false); this.rows.set([]); this.summary.set(null); this.error.set(mcError(e, 'Could not load the availability calendar.')); }
    });
  }
  select(id: string): void {
    if (id === this.selectedAsset() && this.details()) return;
    this.selectedAsset.set(id); this.details.set(null);
    if (!id) return;
    this.api.calendarAsset(id).subscribe({ next: (d) => { if (this.selectedAsset() === id) this.details.set(d); }, error: (e) => this.flash(mcError(e, 'Could not load the asset details.')) });
  }

  /** Local days (YYYY-MM-DD) a block covers, clipped to the shown period. */
  private blockDays(b: CalendarBlock): string[] {
    const out: string[] = [];
    const end = new Date(b.end);
    let d = new Date(b.start); d.setHours(0, 0, 0, 0);
    for (let i = 0; d < end && i < 62; i++) { out.push(localDay(d)); d = new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1); }
    return out;
  }
  private kindOf(type: string): ResKind { return type === 'Maintenance' ? 'maint' : type === 'In Use' || type === 'Overdue' ? 'inuse' : type === 'Pending' ? 'multi' : 'reserved'; }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
  private refresh(): void { this.load(); this.loadReservations(); const id = this.selectedAsset(); this.details.set(null); this.selectedAsset.set(''); this.select(id); }
  /** Reservations of the selected asset (by _id or code). */
  private forSelected(statuses: string[]): Reservation[] {
    const a = this.sel();
    if (!a) return [];
    return this.reservations().filter((r) => statuses.includes(r.status) && r.items.some((i) => i.assetId === a.id || i.assetCode === a.code));
  }
  reserve(): void { this.router.navigate(['/movement-custody/reservation-management/reservation-request'], { queryParams: this.sel() ? { asset: this.sel()!.id } : {} }); }
  checkOut(): void {
    const a = this.sel(), r = this.forSelected(['Booked', 'In Use'])[0];
    if (!a || !r) { this.flash(`No booked reservation to check out for ${a?.code ?? 'this asset'}.`); return; }
    this.busy.set(true);
    this.api.checkOut(r.id, { assetIds: [a.id] }).subscribe({
      next: () => { this.busy.set(false); this.flash(`${a.code} checked out (${r.reservationNumber ?? r.id}).`); this.refresh(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Check-out failed.')); }
    });
  }
  checkIn(): void {
    const a = this.sel();
    const r = a ? this.reservations().find((x) => x.usages.some((u) => (u.assetId === a.id) && u.checkOutId && !u.checkedInAt)) : undefined;
    if (!a || !r) { this.flash(`${a?.code ?? 'This asset'} is not checked out through a reservation.`); return; }
    this.busy.set(true);
    this.api.checkIn(r.id, { assetIds: [a.id] }).subscribe({
      next: () => { this.busy.set(false); this.flash(`${a.code} checked in (${r.reservationNumber ?? r.id}).`); this.refresh(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Check-in failed.')); }
    });
  }
  utilization(): void {
    const u = this.util();
    this.flash(u ? `Reservation utilization ${u.utilizationPercent}% (${fmtDateTime(u.from).slice(0, 11)} – ${fmtDateTime(new Date(new Date(u.to).getTime() - 1).toISOString()).slice(0, 11)}).` : 'Utilization is not loaded.');
  }
  cancelFor(id: string): void {
    const r = this.reservations().find((x) => x.id === id);
    if (!r) return;
    const reason = window.prompt(`Reason for cancelling ${r.reservationNumber ?? 'the reservation'}:`)?.trim();
    if (!reason) { if (reason === '') this.flash('A cancellation reason is required.'); return; }
    this.busy.set(true);
    this.api.cancel(id, reason).subscribe({
      next: () => { this.busy.set(false); this.flash(`${r.reservationNumber ?? 'Reservation'} cancelled.`); this.refresh(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'Cancellation failed.')); }
    });
  }
  cancelSelected(): void {
    const r = this.forSelected(['Pending Approval', 'Approved', 'Booked'])[0];
    if (!r) { this.flash(`No open reservation for ${this.sel()?.code ?? 'this asset'}.`); return; }
    this.cancelFor(r.id);
  }
  viewRes(assetId: string, date: string): void {
    const a = this.assets().find((x) => x.id === assetId || x.code === assetId);
    if (a) this.select(a.id);
    if (date && date !== this.anchor()) { this.anchor.set(this.view() === 'week' ? monday(date) : date); this.load(); }
  }
  exportCsv(): void {
    this.api.calendarExport(this.query()).subscribe({
      next: (r) => { mcSaveFile(r.body!, r.headers.get('Content-Disposition'), `reservation-calendar-${this.view()}.csv`); this.flash('Calendar exported.'); },
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }
}
