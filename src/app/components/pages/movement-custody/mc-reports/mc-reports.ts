import { HttpClient, HttpResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { MC_API, mcError, mcParams, mcSaveFile } from '../mc-api';
import { CalendarFilters, ReservationApi } from '../reservation.api';

type Cat = 'Location & Tracking' | 'Movement & Security' | 'Assignment & Custody' | 'Usage & Availability';
type Fmt = 'PDF' | 'Excel' | 'CSV';
/** How the From / To dates are sent: a range (from, to), one day (date = To) or a month (date = From). */
type DateUse = 'range' | 'day' | 'month' | 'none';
interface ExportDef { path: string; fixed: Record<string, string>; date: DateUse; cat: boolean; loc: boolean; cust: boolean; }
interface Report { id: string; name: string; icon: string; category: Cat; purpose: string; sources: string[]; api: ExportDef | null; }
interface Preview { cols: string[]; rows: string[][]; total: number; }

const CATS: Cat[] = ['Location & Tracking', 'Movement & Security', 'Assignment & Custody', 'Usage & Availability'];
const ex = (path: string, fixed: Record<string, string>, date: DateUse, cat: boolean, loc: boolean, cust: boolean): ExportDef => ({ path, fixed, date, cat, loc, cust });

/** Report catalogue. Reports with an `api` are produced by an existing export endpoint (CSV); the rest have no API yet. */
const REPORTS: Report[] = [
  { id: 'RPT-MC-01', name: 'Current Asset Location', icon: '📍', category: 'Location & Tracking', purpose: 'Snapshot of where every asset is now, with location source and freshness.', sources: ['Assets', 'Location Service', 'Tracking & IoT'], api: ex('current-locations/export', {}, 'none', true, true, true) },
  { id: 'RPT-MC-02', name: 'Location History', icon: '🕘', category: 'Location & Tracking', purpose: 'Chronological location events per asset, including geofence entry/exit and data gaps.', sources: ['Location Service', 'Tracking & IoT'], api: null },
  { id: 'RPT-MC-03', name: 'Location Dwell Time', icon: '⏳', category: 'Location & Tracking', purpose: 'Time spent by assets in each zone / location to spot bottlenecks and idle storage.', sources: ['Location Service', 'Tracking & IoT'], api: null },
  { id: 'RPT-MC-04', name: 'Location Reconciliation', icon: '⚖', category: 'Location & Tracking', purpose: 'Expected (assigned / authorized) vs actual observed location, with mismatch reasons.', sources: ['Assets', 'Location Service', 'Movement & Custody'], api: null },
  { id: 'RPT-MC-05', name: 'Asset Movement', icon: '🚚', category: 'Movement & Security', purpose: 'Movement requests with their stage and status, for requests made in the period.', sources: ['Movement & Custody'], api: ex('asset-movements/board/export', {}, 'range', false, false, false) },
  { id: 'RPT-MC-06', name: 'Unauthorized Movement', icon: '🚫', category: 'Movement & Security', purpose: 'Assets moved, exited a site or entered restricted zones without an authorizing record.', sources: ['Alerts & Notifications', 'Tracking & IoT', 'Movement & Custody'], api: null },
  { id: 'RPT-MC-07', name: 'Gate Pass', icon: '🎫', category: 'Movement & Security', purpose: 'Gate passes issued, exit / entry confirmations, RFID verification results and overdue returnables.', sources: ['Movement & Custody', 'Tracking & IoT'], api: null },
  { id: 'RPT-MC-08', name: 'Assignment Register', icon: '🗂', category: 'Assignment & Custody', purpose: 'Organisational assignment of assets to departments, cost centres and locations.', sources: ['Assets', 'Movement & Custody'], api: ex('ownership-assignments/board/export', { tab: 'assigned' }, 'none', true, false, false) },
  { id: 'RPT-MC-09', name: 'Ownership Register', icon: '🏢', category: 'Assignment & Custody', purpose: 'Legal / financial owner of each asset and its ownership type.', sources: ['Assets', 'Movement & Custody'], api: ex('ownership-assignments/board/export', { tab: 'ownership' }, 'none', true, false, false) },
  { id: 'RPT-MC-10', name: 'Custody Register', icon: '🤝', category: 'Assignment & Custody', purpose: 'Who physically holds each asset, custody type, since when and expected return (custody open on the To date).', sources: ['Movement & Custody'], api: ex('custody-records/board/export', { tab: 'register' }, 'day', true, true, true) },
  { id: 'RPT-MC-11', name: 'Chain of Custody', icon: '🔗', category: 'Assignment & Custody', purpose: 'Complete handover ledger per asset: previous → new custodian, condition, evidence and acceptance.', sources: ['Movement & Custody', 'Assets'], api: null },
  { id: 'RPT-MC-12', name: 'Custodian Accountability', icon: '👤', category: 'Assignment & Custody', purpose: 'Assets under each custodian with value, overdue items and open exceptions.', sources: ['Movement & Custody', 'Assets'], api: null },
  { id: 'RPT-MC-13', name: 'Check-Out / Check-In', icon: '↔', category: 'Usage & Availability', purpose: 'All check-out and check-in transactions (open on the To date when one is given).', sources: ['Check-Out', 'Assets'], api: ex('check-outs/board/export', { tab: 'all' }, 'day', true, false, true) },
  { id: 'RPT-MC-14', name: 'Overdue Asset', icon: '⏰', category: 'Usage & Availability', purpose: 'Check-outs past their expected return.', sources: ['Check-Out'], api: ex('check-outs/board/export', { tab: 'overdue' }, 'none', true, false, true) },
  { id: 'RPT-MC-15', name: 'Reservation', icon: '📅', category: 'Usage & Availability', purpose: 'Reservations overlapping the period with requestor, period, status and approver.', sources: ['Reservation'], api: ex('reservations/board/export', { tab: 'all' }, 'range', true, false, false) },
  { id: 'RPT-MC-16', name: 'Asset Availability', icon: '✅', category: 'Usage & Availability', purpose: 'Reservable assets with their reservation, check-out and maintenance blocks in the month of From.', sources: ['Reservation', 'Check-Out', 'Maintenance'], api: ex('reservations/calendar/export', { view: 'month' }, 'month', true, true, true) },
  { id: 'RPT-MC-17', name: 'Asset Utilization', icon: '📊', category: 'Usage & Availability', purpose: 'Actual usage and idle time per asset from check-outs and motion / usage telemetry.', sources: ['Check-Out', 'Tracking & IoT', 'Assets'], api: null },
  { id: 'RPT-MC-18', name: 'Reserved Asset Returns', icon: '↩', category: 'Usage & Availability', purpose: 'Reserved assets currently out, due today or overdue, with expected returns in the period.', sources: ['Reservation', 'Check-Out'], api: ex('reservations/overdue/export', { tab: 'all' }, 'range', true, false, true) }
];

/** Minimal CSV parser (quoted cells, doubled quotes, CRLF) for the preview. */
function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [], cell = '', q = false;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (q) { if (c === '"') { if (text[i + 1] === '"') { cell += '"'; i++; } else q = false; } else cell += c; continue; }
    if (c === '"') q = true;
    else if (c === ',') { row.push(cell); cell = ''; }
    else if (c === '\n' || c === '\r') { if (c === '\r' && text[i + 1] === '\n') i++; row.push(cell); rows.push(row); row = []; cell = ''; }
    else cell += c;
  }
  if (cell || row.length) { row.push(cell); rows.push(row); }
  return rows.filter((r) => r.some((v) => v !== ''));
}

const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const monthStart = () => today().slice(0, 8) + '01';

@Component({
  selector: 'app-mc-reports',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './mc-reports.html',
  styleUrls: ['../mc-shared.css', './mc-reports.css']
})
export class McReports {
  private readonly http = inject(HttpClient);
  private readonly resApi = inject(ReservationApi);

  constructor() { this.resApi.calendarFilters().subscribe({ next: (f) => this.filters.set(f), error: () => this.filters.set(null) }); }

  readonly reports = signal<Report[]>(REPORTS);
  readonly filters = signal<CalendarFilters | null>(null);
  readonly sites = computed(() => this.filters()?.locations ?? []);
  readonly assetCats = computed(() => this.filters()?.categories ?? []);
  readonly custodians = computed(() => this.filters()?.custodians ?? []);
  readonly allFormats: Fmt[] = ['PDF', 'Excel', 'CSV'];

  q = signal(''); catF = signal<Cat | ''>(''); selectedId = signal('RPT-MC-01'); toast = signal('');
  from = signal(monthStart()); to = signal(today()); site = signal(''); assetCat = signal(''); custodian = signal('');
  /** Report id whose preview is shown (set by Run). */
  ranId = signal(''); ranAt = signal(''); running = signal(false);
  readonly result = signal<Preview | null>(null);
  /** Last generation time per report in this session. */
  readonly generated = signal<Record<string, string>>({});

  readonly groups = computed(() => {
    const q = this.q().trim().toLowerCase(), c = this.catF();
    const list = this.reports().filter((r) => (!c || r.category === c) && (!q || [r.name, r.purpose, r.category, ...r.sources].some((v) => v.toLowerCase().includes(q))));
    return CATS.map((cat) => ({ cat, items: list.filter((r) => r.category === cat) })).filter((g) => g.items.length);
  });
  readonly cats = CATS;
  readonly catCount = (c: Cat): number => this.reports().filter((r) => r.category === c).length;
  readonly kpis = computed(() => {
    const r = this.reports();
    return [
      { label: 'Reports in Catalogue', value: String(r.length), tone: 'purple' },
      { label: 'Available (CSV export)', value: String(r.filter((x) => x.api).length), tone: 'green' },
      { label: 'Not Available Yet', value: String(r.filter((x) => !x.api).length), tone: 'amber' },
      { label: 'Generated This Session', value: String(Object.keys(this.generated()).length), tone: 'blue' },
      { label: 'Categories', value: String(CATS.length), tone: 'lilac' }
    ];
  });

  readonly sel = computed(() => this.reports().find((r) => r.id === this.selectedId()) ?? this.reports()[0]);
  readonly formats = (r: Report): Fmt[] => (r.api ? ['CSV'] : []);
  readonly preview = computed<Preview | null>(() => (this.ranId() === this.sel().id ? this.result() : null));
  readonly applicable = computed(() => {
    const a = this.sel().api;
    return { site: !!a?.loc, cat: !!a?.cat, cust: !!a?.cust, date: a?.date ?? 'none' };
  });

  pick(id: string): void { this.selectedId.set(id); }
  private params(a: ExportDef) {
    const iso = (d: string, end = false) => (d ? new Date(d + (end ? 'T23:59:59' : 'T00:00')).toISOString() : undefined);
    const p: Record<string, string | number | undefined> = { ...a.fixed };
    if (a.date === 'range') { p['from'] = iso(this.from()); p['to'] = iso(this.to(), true); }
    if (a.date === 'day') p['date'] = iso(this.to());
    if (a.date === 'month') p['date'] = this.from() || undefined;
    if (a.cat) p['category'] = this.assetCat();
    if (a.loc) p['location'] = this.site();
    if (a.cust) p['custodian'] = this.custodian();
    if (a.path.startsWith('check-outs') || a.path.startsWith('reservations/')) p['utcOffsetMinutes'] = -new Date().getTimezoneOffset();
    return mcParams(p);
  }
  private fetch(r: Report): Observable<HttpResponse<Blob>> {
    return this.http.get(`${MC_API}${r.api!.path}`, { params: this.params(r.api!), responseType: 'blob', observe: 'response' });
  }
  private stamp(): string {
    const d = new Date(), h = d.getHours() % 12 || 12, p = (n: number): string => String(n).padStart(2, '0');
    return `${p(d.getDate())} ${d.toLocaleString('en-US', { month: 'short' })} ${d.getFullYear()}, ${p(h)}:${p(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
  }
  private mark(r: Report): string { const now = this.stamp(); this.generated.update((g) => ({ ...g, [r.id]: now })); return now; }
  lastGenerated(r: Report): string { return this.generated()[r.id] ?? '–'; }

  run(): void {
    const r = this.sel();
    if (!r.api) { this.flash(`${r.name} is not available yet.`); return; }
    this.running.set(true);
    this.fetch(r).subscribe({
      next: async (res) => {
        const text = (await res.body!.text()).replace(/^﻿/, '');
        const all = parseCsv(text), cols = all[0] ?? [], rows = all.slice(1);
        this.result.set({ cols, rows: rows.slice(0, 50), total: rows.length });
        this.ranId.set(r.id); this.ranAt.set(this.mark(r)); this.running.set(false);
      },
      error: (e) => { this.running.set(false); this.flash(mcError(e, `${r.name} could not be generated.`)); }
    });
  }
  exportAs(f: Fmt): void {
    const r = this.sel();
    if (!r.api) { this.flash(`${r.name} is not available yet.`); return; }
    if (f !== 'CSV') { this.flash(`${f} export is not available yet – use CSV.`); return; }
    this.fetch(r).subscribe({
      next: (res) => { mcSaveFile(res.body!, res.headers.get('Content-Disposition'), `${r.name.toLowerCase().replace(/[^a-z0-9]+/g, '-')}.csv`); this.mark(r); this.flash(`${r.name} exported as CSV.`); },
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }
  openSchedule(): void { this.flash('Report scheduling is not available yet.'); }
  clearFilters(): void { this.site.set(''); this.assetCat.set(''); this.custodian.set(''); this.from.set(monthStart()); this.to.set(today()); }
  modClass(m: string): string {
    return m.startsWith('Movement') ? 'm1' : m.startsWith('Tracking') || m.startsWith('Location') ? 'm2' : m.startsWith('Check') || m.startsWith('Reservation') || m.startsWith('Availability') ? 'm3' : m.startsWith('People') ? 'm4' : m.startsWith('Alerts') ? 'm5' : 'm0';
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2800); }
}
