import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError } from '../mc-api';
import {
  AssetAvailabilityCalendar, CalendarAssetDetails, CalendarAssetRow, CalendarBlock, CalendarFilters, ReservationApi, ReservationUtilization, fmtDateTime
} from '../reservation.api';
import { CheckOutBoardSummary, CurrentLocationSummary, UtilizationApi } from './utilization.api';

type Band = 'Under-utilized' | 'Optimal' | 'Over-utilized';
type SortKey = 'busy-desc' | 'busy-asc' | 'id';
interface Row { id: string; code: string; name: string; cat: string; loc: string; state: string; resv: number; used: number; maint: number; bookings: number; }
interface Bar { label: string; pct: number; n: number; }

const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const monthKey = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
const monthsAgo = (n: number) => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth() - n, 1); };
const bandOf = (pct: number): Band => (pct < 30 ? 'Under-utilized' : pct > 90 ? 'Over-utilized' : 'Optimal');
const STATES = ['Available', 'Reserved', 'In Use', 'Overdue', 'Maintenance'];
/** Months shown by the Period selector (the utilization endpoint works per calendar month). */
const PERIODS = [0, 1, 2].map((n) => { const d = monthsAgo(n); return { key: monthKey(d), label: n === 0 ? 'This month' : `${MON[d.getMonth()]} ${d.getFullYear()}` }; });

@Component({
  selector: 'app-asset-utilization',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './asset-utilization.html',
  styleUrls: ['../mc-shared.css', './asset-utilization.css']
})
export class AssetUtilization {
  /** Site chosen in the header; assets whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(ReservationApi);
  private readonly uapi = inject(UtilizationApi);

  constructor() {
    this.api.calendarFilters().subscribe({ next: (f) => { this.filters.set(f); this.loadCategories(); }, error: () => this.filters.set(null) });
    this.load();
  }

  readonly periods = PERIODS;
  readonly states = STATES;
  readonly bands: Band[] = ['Under-utilized', 'Optimal', 'Over-utilized'];
  readonly filters = signal<CalendarFilters | null>(null);
  readonly util = signal<ReservationUtilization | null>(null);
  readonly checkOuts = signal<CheckOutBoardSummary | null>(null);
  readonly locations = signal<CurrentLocationSummary | null>(null);
  readonly trend = signal<{ label: string; pct: number | null; on: boolean }[]>([]);
  readonly byCat = signal<Bar[]>([]);
  readonly assets = signal<CalendarAssetRow[]>([]);
  readonly totalAssets = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly asOf = signal(new Date());
  readonly asOfLabel = computed(() => fmtDateTime(this.asOf().toISOString()));
  readonly cats = computed(() => this.filters()?.categories ?? []);
  readonly locs = computed(() => this.filters()?.locations ?? []);

  catF = signal(''); locF = signal(''); stateF = signal(''); q = signal('');
  period = signal(PERIODS[0].key); sortBy = signal<SortKey>('busy-desc');
  selectedId = signal(''); toast = signal('');
  readonly details = signal<CalendarAssetDetails | null>(null);
  readonly avail = signal<AssetAvailabilityCalendar | null>(null);

  readonly periodLabel = computed(() => PERIODS.find((p) => p.key === this.period())?.label ?? this.period());
  private readonly all = computed<Row[]>(() => {
    const [y, m] = this.period().split('-').map(Number);
    const from = new Date(y, m - 1, 1).getTime(), to = new Date(y, m, 1).getTime();
    const hrs = (bs: CalendarBlock[]) => Math.round(bs.reduce((t, b) => t + Math.max(0, Math.min(to, new Date(b.end).getTime()) - Math.max(from, new Date(b.start).getTime())), 0) / 360_000) / 10;
    return this.assets().map((a) => ({
      id: a.assetId, code: a.assetCode, name: a.assetName ?? '–', cat: a.category ?? '–', loc: a.location ?? '–', state: a.status,
      resv: hrs(a.blocks.filter((b) => b.type === 'Reserved' || b.type === 'Pending')), used: hrs(a.blocks.filter((b) => b.type === 'In Use' || b.type === 'Overdue')),
      maint: hrs(a.blocks.filter((b) => b.type === 'Maintenance')), bookings: new Set(a.blocks.filter((b) => b.reservationId).map((b) => b.reservationId)).size
    }));
  });
  readonly siteRows = computed(() => this.all().filter((r) => !siteIdOf(r.loc) || this.siteScope.matches(r.loc)));
  readonly stateChips = computed(() => STATES.map((s) => ({ state: s, n: this.siteRows().filter((r) => r.state === s).length })));
  readonly filtered = computed(() => {
    const st = this.stateF(), s = this.sortBy();
    const out = this.siteRows().filter((r) => !st || r.state === st);
    const busy = (r: Row) => r.resv + r.used;
    const cmp: Record<SortKey, (x: Row, y: Row) => number> = { 'busy-desc': (x, y) => busy(y) - busy(x), 'busy-asc': (x, y) => busy(x) - busy(y), id: (x, y) => x.code.localeCompare(y.code) };
    return [...out].sort(cmp[s]);
  });

  readonly kpis = computed(() => {
    const u = this.util(), c = this.checkOuts(), l = this.locations();
    const v = (n: number | undefined | null) => (n === undefined || n === null ? '–' : String(n));
    return [
      { label: `Reservation Utilization (${this.periodLabel()})`, value: u ? `${u.utilizationPercent}%` : '–', tone: 'purple', src: 'BE' },
      { label: 'Reservable Assets', value: v(u?.totalAssets), tone: 'blue', src: 'BE' },
      { label: 'Reserved / In Use Now', value: u ? `${u.reserved} / ${u.inUse}` : '–', tone: 'lilac', src: 'LM' },
      { label: 'Under Maintenance', value: v(u?.underMaintenance), tone: 'amber', src: 'LM' },
      { label: 'Active Check-Outs (all assets)', value: v(c?.checkedOutActive), tone: 'green', src: 'LM' },
      { label: 'Overdue Check-Outs', value: v(c?.overdue), tone: 'red', src: 'LM' },
      { label: 'Under Custody / In Movement', value: l ? `${l.underCustody} / ${l.inMovement}` : '–', tone: 'blue', src: 'LM' }
    ];
  });

  readonly sel = computed(() => this.all().find((r) => r.id === this.selectedId()) ?? null);
  /** Day states of the selected asset in the chosen month. */
  readonly heat = computed(() => (this.avail()?.days ?? []).map((d) => ({
    key: d.date, label: `${d.date}: ${d.state}${d.busyHours ? ' · ' + d.busyHours + ' h busy' : ''}${d.workingDay ? '' : ' (non-working day)'}`,
    lvl: d.state === 'available' ? 0 : d.state === 'partial' || d.state === 'pending' ? 1 : d.state === 'reserved' ? 2 : d.state === 'in-use' ? 3 : 4
  })));

  // ---- helpers used in the template ----
  pctBand(pct: number): Band { return bandOf(pct); }
  bandClass(b: Band): string { return b === 'Under-utilized' ? 'under' : b === 'Over-utilized' ? 'over' : 'opt'; }
  stateClass(s: string): string { return s === 'In Use' || s === 'Overdue' ? 'use' : s === 'Reserved' ? 'res' : s === 'Maintenance' ? 'tr' : 'av'; }
  evClass(t: string): string { return t === 'Maintenance' ? 'movement' : t === 'In Use' || t === 'Overdue' ? 'checkout' : 'reservation'; }
  when(iso: string): string { return fmtDateTime(iso); }

  setCat(v: string): void { this.catF.set(v); this.load(); }
  setLoc(v: string): void { this.locF.set(v); this.load(); }
  setPeriod(v: string): void { this.period.set(v); this.load(); this.loadCategories(); if (this.selectedId()) this.loadAvail(this.selectedId()); }
  setSearch(v: string): void { this.q.set(v); this.load(); }
  resetFilters(): void { this.catF.set(''); this.locF.set(''); this.stateF.set(''); this.q.set(''); this.period.set(PERIODS[0].key); this.sortBy.set('busy-desc'); this.load(); this.loadCategories(); }

  load(): void {
    const cat = this.catF();
    this.loading.set(true); this.error.set('');
    forkJoin({
      util: this.api.utilization({ category: cat, month: this.period() }),
      cal: this.api.calendar({ category: cat, location: this.locF(), search: this.q().trim(), view: 'month', date: this.period() + '-01' }),
      co: this.uapi.checkOutSummary().pipe(catchError(() => of(null))),
      loc: this.uapi.locationSummary({ category: cat }).pipe(catchError(() => of(null)))
    }).subscribe({
      next: ({ util, cal, co, loc }) => {
        this.util.set(util); this.assets.set(cal.assets); this.totalAssets.set(cal.totalCount); this.checkOuts.set(co); this.locations.set(loc);
        this.asOf.set(new Date()); this.loading.set(false);
      },
      error: (e) => { this.loading.set(false); this.assets.set([]); this.util.set(null); this.error.set(mcError(e, 'Could not load asset utilization.')); }
    });
    // Monthly trend (last 6 months) for the chosen category.
    const months = [5, 4, 3, 2, 1, 0].map((n) => monthsAgo(n));
    forkJoin(months.map((d) => this.api.utilization({ category: cat, month: monthKey(d) }).pipe(catchError(() => of(null))))).subscribe((list) =>
      this.trend.set(list.map((u, i) => ({ label: `${MON[months[i].getMonth()]} ${String(months[i].getFullYear()).slice(2)}`, pct: u ? Number(u.utilizationPercent) : null, on: monthKey(months[i]) === this.period() }))));
  }
  /** Utilization per category for the chosen month. */
  private loadCategories(): void {
    const cats = this.cats();
    if (!cats.length) { this.byCat.set([]); return; }
    forkJoin(cats.map((c) => this.api.utilization({ category: c, month: this.period() }).pipe(catchError(() => of(null))))).subscribe((list) =>
      this.byCat.set(list.map((u, i) => (u ? { label: cats[i], n: u.totalAssets, pct: Number(u.utilizationPercent) } : null)).filter((b): b is Bar => !!b).sort((a, b) => b.pct - a.pct)));
  }

  view(id: string): void {
    this.selectedId.set(id); this.details.set(null);
    this.api.calendarAsset(id).subscribe({ next: (d) => { if (this.selectedId() === id) this.details.set(d); }, error: (e) => this.flash(mcError(e, 'Could not load the asset details.')) });
    this.loadAvail(id);
  }
  private loadAvail(id: string): void {
    this.avail.set(null);
    this.api.assetAvailability(id, { month: this.period() }).subscribe({ next: (a) => { if (this.selectedId() === id) this.avail.set(a); }, error: () => this.avail.set(null) });
  }
  close(): void { this.selectedId.set(''); }

  exportCsv(): void {
    const rows = this.filtered();
    const head = ['Asset ID', 'Name', 'Category', 'Location', 'Status Now', 'Reserved Hrs', 'In Use Hrs', 'Maintenance Hrs', 'Reservations', 'Month'];
    const esc = (v: string | number): string => { let s = String(v); if (/^[=+\-@]/.test(s)) s = "'" + s; return `"${s.replace(/"/g, '""')}"`; };
    const lines = [head, ...rows.map((r) => [r.code, r.name, r.cat, r.loc, r.state, r.resv, r.used, r.maint, r.bookings, this.period()])].map((l) => l.map(esc).join(','));
    const url = URL.createObjectURL(new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url; a.download = `asset-utilization-${this.period()}.csv`; a.click();
    URL.revokeObjectURL(url);
    this.flash(`Exported ${rows.length} assets (${this.periodLabel()}).`);
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
