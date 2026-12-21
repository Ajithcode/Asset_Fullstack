import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { RES_ASSETS, RES_POLICY, RES_SCHEDULE, RES_UTILIZATION, ResScheduleEntry, initials } from '../reservation.data';
import { PolicyLevel, RES_POLICY_CATEGORIES, RES_POLICY_CONFIG, RES_POLICY_SITE, RES_USAGE_HOURS, ResPolicyRule, resolvePolicy } from '../reservation.data';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellIso } from 'shared-ui';
import { RowMenu } from '../row-menu/row-menu';

type View = 'day' | 'week' | 'month';

type CalEvent = ResScheduleEntry;
interface Reservation { rv: string; assetId: string; by: string; purpose: string; date: string; from: string; to: string; status: 'Confirmed' | 'Pending'; }
interface CalAsset { id: string; name: string; location: string; icon: string; category: string; owner: string; custodian: string; }

const key = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const parse = (k: string) => { const [y, m, d] = k.split('-').map(Number); return new Date(y, m - 1, d); };
const add = (k: string, n: number) => { const d = parse(k); d.setDate(d.getDate() + n); return key(d); };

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
  constructor(private router: Router) {}

  /** Site chosen in the header; assets whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  /** Asset info comes from the shared asset list (common Asset Master), not duplicated per screen. */
  readonly assets: CalAsset[] = RES_ASSETS.map((a) => ({ id: a.id, name: a.name, location: a.location, icon: a.icon, category: a.category, owner: a.owner, custodian: a.custodian }));
  readonly kpis = computed(() => {
    const l = this.siteAssets(), ids = new Set(l.map((x) => x.id));
    const today = shellIso(0);
    const ev = this.events().filter((e) => ids.has(e.assetId));
    const set = (f: (e: CalEvent) => boolean) => new Set(ev.filter(f).map((e) => e.assetId)).size;
    const reserved = set((e) => (e.kind === 'reserved' || e.kind === 'multi') && e.date >= today);
    const inUse = set((e) => e.kind === 'inuse' && e.date === today), maint = set((e) => e.kind === 'maint' && e.date === today);
    return [
      { label: 'Reservable Assets', value: String(l.length), tone: 'lilac' }, { label: 'Reserved', value: String(reserved), tone: 'green' },
      { label: 'Available', value: String(Math.max(0, l.length - inUse - maint - reserved)), tone: 'blue' },
      { label: 'In Use (Checked-Out)', value: String(inUse), tone: 'amber' }, { label: 'Overdue', value: String(set((e) => e.kind === 'inuse' && e.date < today)), tone: 'red' },
      { label: 'Maintenance Blocked', value: String(maint), tone: 'blue' },
      { label: 'Reservation Utilization', value: RES_UTILIZATION.reservation + '%', tone: 'lilac' }, { label: 'Actual Utilization', value: RES_UTILIZATION.actual + '%', tone: 'green' }
    ];
  });
  readonly categories = [...new Set(this.assets.map((a) => a.category))];
  readonly locations = [...new Set(this.assets.map((a) => a.location))];
  readonly owners = [...new Set(this.assets.map((a) => a.owner))];
  readonly names = RES_ASSETS.map((a) => a.name);
  readonly legendBookings = [{ c: 'reserved', t: 'Reserved (Booking)' }, { c: 'multi', t: 'Multiple Reservations' }];
  readonly legendBlocking = [{ c: 'inuse', t: 'In Use (Active Check-Out)' }, { c: 'maint', t: 'Maintenance Block / Unavailable' }];
  readonly policy = RES_POLICY;
  readonly util = RES_UTILIZATION;

  /** Reservation Policy configuration (read-only, Administration master) with company → site → category → asset inheritance. */
  readonly policyCfg = RES_POLICY_CONFIG;
  readonly policyCats = RES_POLICY_CATEGORIES;
  readonly policySite = RES_POLICY_SITE;
  readonly policyLevels: PolicyLevel[] = ['Company', 'Site', 'Category', 'Asset'];
  showPolicyCfg = signal(true);
  catVal(p: ResPolicyRule, c: string): string { return (p.category && p.category[c]) || ''; }
  assetVal(p: ResPolicyRule, id: string): string { return (p.asset && p.asset[id]) || ''; }
  effective(p: ResPolicyRule): { value: string; level: PolicyLevel } { return resolvePolicy(p, this.sel().category, this.sel().id); }

  /** Reserved vs actually used hours: reservation utilization and actual utilization are separate measures. */
  readonly usage = RES_USAGE_HOURS.map((u) => ({
    ...u, name: RES_ASSETS.find((a) => a.id === u.assetId)?.name ?? u.assetId,
    resPct: Math.round((u.reservedH / u.availableH) * 1000) / 10, actPct: Math.round((u.usedH / u.availableH) * 1000) / 10,
    conv: Math.round((u.usedH / u.reservedH) * 100), gapH: u.reservedH - u.usedH
  }));
  readonly usageTotals = (() => {
    const s = (k: 'availableH' | 'reservedH' | 'usedH' | 'noShowH' | 'earlyReturnH' | 'overrunH') => RES_USAGE_HOURS.reduce((t, u) => t + u[k], 0);
    const available = s('availableH'), reserved = s('reservedH'), used = s('usedH');
    return { available, reserved, used, noShow: s('noShowH'), early: s('earlyReturnH'), overrun: s('overrunH'), gap: reserved - used,
      resPct: Math.round((reserved / available) * 1000) / 10, actPct: Math.round((used / available) * 1000) / 10, conv: Math.round((used / reserved) * 100) };
  })();

  /** Bookings, active check-outs and maintenance blocks from the shared schedule. */
  readonly events = signal<CalEvent[]>(RES_SCHEDULE.map((e) => ({ ...e })));
  readonly reservations = signal<Reservation[]>(mockOnly(() => shellDates<Reservation[]>([
    { rv: 'RV-2026-0145', assetId: 'AST-0049', by: 'Neha Kulkarni', purpose: 'Project Presentation', date: '2026-11-19', from: '09:00 AM', to: '05:30 PM', status: 'Confirmed' },
    { rv: 'RV-2026-0146', assetId: 'AST-0017', by: 'Vikram Joshi', purpose: 'Training Session', date: '2026-11-20', from: '09:00 AM', to: '05:00 PM', status: 'Confirmed' },
    { rv: 'RV-2026-0147', assetId: 'AST-0020', by: 'Sanjay Patil', purpose: 'Client Meeting', date: '2026-11-21', from: '10:00 AM', to: '04:00 PM', status: 'Pending' }
  ], '2026-11-19'), []));

  mode = signal<'calendar' | 'list'>('calendar');
  view = signal<View>('week');
  anchor = signal(shellDateText('2026-11-16', '2026-11-19'));
  f = signal({ category: '', type: '', location: '', owner: '' });
  selectedAsset = signal('AST-0049');
  showPolicy = signal(true);
  toast = signal('');

  readonly siteAssets = computed(() => this.assets.filter((a) => !siteIdOf(a.location) || this.siteScope.matches(a.location)));

  readonly filteredAssets = computed(() => {
    const x = this.f();
    return this.siteAssets().filter((a) => (!x.category || a.category === x.category) && (!x.type || a.name === x.type) && (!x.location || a.location === x.location) && (!x.owner || a.owner === x.owner));
  });
  readonly days = computed(() => {
    const a = this.anchor();
    const v = this.view();
    if (v === 'day') return [a];
    if (v === 'week') return Array.from({ length: 7 }, (_, i) => add(a, i));
    return [];
  });
  readonly rangeLabel = computed(() => {
    const a = parse(this.anchor()), v = this.view();
    const f = (d: Date) => d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }).replace(/(\w{3}) (\d{4})/, '$1 $2');
    if (v === 'day') return f(a);
    if (v === 'week') return `${f(a)} – ${f(parse(add(this.anchor(), 6)))}`;
    return a.toLocaleDateString('en-GB', { month: 'long', year: 'numeric' });
  });
  readonly monthCells = computed(() => {
    const a = parse(this.anchor()), y = a.getFullYear(), m = a.getMonth();
    const lead = (new Date(y, m, 1).getDay() + 6) % 7, n = new Date(y, m + 1, 0).getDate();
    const ids = new Set(this.filteredAssets().map((x) => x.id));
    return [...Array(lead).fill(null), ...Array.from({ length: n }, (_, i) => { const k = key(new Date(y, m, i + 1)); const ev = this.events().filter((e) => e.date === k && ids.has(e.assetId)); return { n: i + 1, key: k, ev }; })];
  });
  readonly listRows = computed(() => {
    const ids = new Set(this.filteredAssets().map((x) => x.id));
    return this.events().filter((e) => ids.has(e.assetId)).sort((a, b) => a.date.localeCompare(b.date) || a.start.localeCompare(b.start));
  });
  readonly sel = computed(() => this.siteAssets().find((a) => a.id === this.selectedAsset()) ?? this.siteAssets()[0] ?? this.assets[0]);
  /** Availability considers active check-outs AND maintenance blocks (today = 19 Nov 2026). */
  readonly selAvailable = computed(() => !this.events().some((e) => e.assetId === this.selectedAsset() && e.date === shellIso(0) && (e.kind === 'inuse' || e.kind === 'maint')));
  /** Separate status dimensions for the selected asset (not merged into one status). */
  readonly selDims = computed(() => {
    const id = this.selectedAsset();
    const today = this.events().filter((e) => e.assetId === id && e.date === shellIso(0));
    const next = this.events().filter((e) => e.assetId === id && e.date >= shellIso(0));
    const booked = (e: CalEvent) => e.kind === 'reserved' || e.kind === 'multi';
    return {
      reservation: today.some(booked) ? 'Reserved Today' : next.some(booked) ? 'Upcoming Booking' : 'None',
      usage: today.some((e) => e.kind === 'inuse') ? 'In Use (Checked-Out)' : 'Idle',
      maintenance: today.some((e) => e.kind === 'maint') ? 'Maintenance Block Today' : next.some((e) => e.kind === 'maint') ? 'Block Scheduled' : 'None'
    };
  });
  readonly maintBlocks = computed(() => {
    const ids = new Set(this.filteredAssets().map((x) => x.id));
    return this.events().filter((e) => e.kind === 'maint' && ids.has(e.assetId)).sort((a, b) => a.date.localeCompare(b.date));
  });
  readonly upcoming = computed(() => this.reservations().filter((r) => this.siteAssets().some((a) => a.id === r.assetId)).map((r) => ({ ...r, name: this.assets.find((a) => a.id === r.assetId)!.name })));

  initials = initials;
  asset(id: string): CalAsset { return this.assets.find((a) => a.id === id)!; }
  eventsFor(assetId: string, date: string): CalEvent[] { return this.events().filter((e) => e.assetId === assetId && e.date === date); }
  label(e: CalEvent): string { return e.kind === 'maint' ? 'Maintenance Block' : e.kind === 'inuse' ? 'Checked-Out' : 'Reserved'; }
  time(e: CalEvent): string { return e.kind === 'maint' && !e.start ? '(All Day)' : `${e.start} – ${e.end}`; }
  tip(e: CalEvent): string { return [e.assetId, this.label(e), this.time(e), e.rv ?? '', e.note ?? ''].filter(Boolean).join(' · '); }
  dayHead(k: string): { wd: string; dm: string; today: boolean } { const d = parse(k); return { wd: d.toLocaleDateString('en-GB', { weekday: 'short' }), dm: d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' }), today: k === shellIso(0) }; }
  fmtDate(k: string): string { return parse(k).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }); }
  setF(k: 'category' | 'type' | 'location' | 'owner', v: string): void { this.f.update((x) => ({ ...x, [k]: v })); }
  shift(n: number): void {
    const v = this.view();
    if (v === 'month') { const d = parse(this.anchor()); d.setMonth(d.getMonth() + n, 1); this.anchor.set(key(d)); }
    else this.anchor.set(add(this.anchor(), n * (v === 'week' ? 7 : 1)));
  }
  setView(v: View): void { this.view.set(v); if (v === 'week') { const d = parse(this.anchor()); this.anchor.set(add(this.anchor(), -((d.getDay() + 6) % 7))); } }
  goDay(k: string): void { this.anchor.set(k); this.view.set('day'); }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
  reserve(): void { this.router.navigateByUrl('/movement-custody/reservation-management/reservation-request'); }
  checkOut(): void { this.flash(`${this.selectedAsset()} checked out.`); }
  checkIn(): void { this.flash(`${this.selectedAsset()} checked in.`); }
  utilization(): void { this.flash(`${this.selectedAsset()} – Reservation utilization ${this.util.reservation}%, actual utilization ${this.util.actual}% (${this.util.period}).`); }
  cancelFor(rv: string): void {
    const r = this.reservations().find((x) => x.rv === rv);
    if (!r) return;
    this.reservations.update((l) => l.filter((x) => x.rv !== rv));
    this.events.update((l) => l.filter((e) => e.rv !== rv));
    this.flash(`${rv} cancelled.`);
  }
  cancelSelected(): void {
    const r = this.reservations().find((x) => x.assetId === this.selectedAsset());
    if (!r) { this.flash(`No upcoming reservation for ${this.selectedAsset()}.`); return; }
    this.cancelFor(r.rv);
  }
  viewRes(assetId: string, date: string): void { this.selectedAsset.set(assetId); this.anchor.set(date); }
}
