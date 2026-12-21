import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SiteScopeService, siteIdOf, shellDateText, mockOnly } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

/** Field classification: FD field device, BE backend computed, FE user entered, LM linked module. */
type Src = 'FD' | 'BE' | 'FE' | 'LM';
type Band = 'Under-utilized' | 'Optimal' | 'Over-utilized';
type State = 'In Use' | 'Available' | 'Reserved' | 'In Transit';
type EvKind = 'Check-Out' | 'Check-In' | 'Reservation' | 'Movement' | 'Custody';
type SortKey = 'util-desc' | 'util-asc' | 'idle-desc' | 'id';

interface Seed {
  id: string; name: string; cat: string; site: string; dept: string;
  /** Current custodian, '—' when the asset sits in the shared pool. */
  cust: string;
  /** Base utilization (0..1) used to generate sample daily usage. */
  u: number;
  /** Days since the asset was last used. */
  idle: number;
  /** Available hours per day (shift pattern). */
  avail: number;
  /** Reserved-hours factor vs used hours; 0 = asset not reservable. */
  rf: number;
  state: State;
  /** Check-outs this month. */
  co: number;
  /** Pending transfer / reservation requests from another site. */
  pend: number; reqSite: string;
  /** Latest movement note ('' = none). */
  mv: string;
}
interface Asset extends Seed { daily: number[]; }
interface Row extends Asset { used: number; availH: number; pct: number; resv: number; band: Band; }
interface Ev { at: Date; kind: EvKind; ref: string; text: string; src: Src; }
interface Rec { icon: string; title: string; why: string; link: string; cta: string; tone: string; }
interface Bar { label: string; pct: number; n: number; }

/** Number of days of sample usage history (13 full weeks). */
const DAYS = 91;
/** Reporting moment (sample data "now"). */
const AS_OF = new Date(shellDateText('2026-12-10T17:00', '2026-12-10'));
const DAY = 86_400_000;
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number): string => String(n).padStart(2, '0');
const dayDate = (ago: number, h = 0, m = 0): Date => {
  const d = new Date(AS_OF.getTime() - ago * DAY);
  d.setHours(h, m, 0, 0);
  return d;
};
const fmtD = (d: Date): string => `${pad(d.getDate())} ${MON[d.getMonth()]}`;
const fmtDT = (d: Date): string => {
  const h = d.getHours() % 12 || 12;
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}, ${pad(h)}:${pad(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
};
/** Deterministic pseudo-random 0..1 so the sample data is stable between reloads. */
const rnd = (a: number, b: number): number => { const x = Math.sin(a * 127.1 + b * 311.7) * 43758.5453; return x - Math.floor(x); };

const SEED: Seed[] = mockOnly(() => [
  { id: 'AST-0001', name: 'Diesel Generator 250 kVA', cat: 'Vehicles & MHE', site: 'Riverside Plant', dept: 'Logistics', cust: 'Neha Kulkarni', u: 0.99, idle: 0, avail: 16, rf: 1.05, state: 'In Use', co: 6, pend: 2, reqSite: 'Central Warehouse', mv: 'Moved Central Warehouse → Dock 2 (GPS geofence)' },
  { id: 'AST-0049', name: 'Business Laptop', cat: 'IT Equipment', site: 'Tech Park Office', dept: 'IT', cust: 'Rohan Desai', u: 0.62, idle: 0, avail: 9, rf: 0, state: 'In Use', co: 1, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0035', name: 'Electric Pallet Jack', cat: 'Test & Measurement', site: 'Central Warehouse', dept: 'Maintenance', cust: '—', u: 0.12, idle: 41, avail: 9, rf: 1.6, state: 'Available', co: 0, pend: 3, reqSite: 'Riverside Plant', mv: 'Returned to Central Warehouse › Store (RFID portal)' },
  { id: 'AST-0042', name: 'Tugger Trolley', cat: 'AV Equipment', site: 'Tech Park Office', dept: 'Facilities', cust: '—', u: 0.18, idle: 12, avail: 10, rf: 1.5, state: 'Reserved', co: 3, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0001', name: 'Diesel Generator 250 kVA', cat: 'Tools & Equipment', site: 'Central Warehouse', dept: 'Operations', cust: 'Meera Iyer', u: 0.78, idle: 0, avail: 24, rf: 0, state: 'In Use', co: 2, pend: 1, reqSite: 'Central Warehouse', mv: 'Dispatched DIS-000454 Riverside Plant → Central Warehouse' },
  { id: 'AST-0017', name: 'Platform Trolley', cat: 'Tools & Equipment', site: 'Riverside Plant', dept: 'Maintenance', cust: '—', u: 0.08, idle: 67, avail: 9, rf: 0, state: 'Available', co: 0, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0022', name: 'Tugger Trolley', cat: 'Vehicles & MHE', site: 'Central Warehouse', dept: 'Operations', cust: 'Kabir Shah', u: 1, idle: 0, avail: 20, rf: 1.1, state: 'In Use', co: 9, pend: 0, reqSite: '', mv: 'Moved Zone A → Apron Stand 14 (GPS)' },
  { id: 'AST-0025', name: 'Fire Pump', cat: 'Equipment Devices', site: 'Tech Park Office', dept: 'Maintenance', cust: 'Ananya Rao', u: 0.9, idle: 0, avail: 24, rf: 1, state: 'In Use', co: 14, pend: 0, reqSite: '', mv: 'Moved Floor 2 → Floor 2 (BLE)' },
  { id: 'AST-0018', name: 'Platform Trolley', cat: 'Equipment Devices', site: 'Tech Park Office', dept: 'Maintenance', cust: '—', u: 0.25, idle: 3, avail: 12, rf: 1.4, state: 'Available', co: 5, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0024', name: 'Platform Trolley', cat: 'Test & Measurement', site: 'Riverside Plant', dept: 'Maintenance', cust: 'Sanjay Patil', u: 0.55, idle: 1, avail: 9, rf: 1.2, state: 'Available', co: 8, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0012', name: 'Electric Forklift 2 Ton', cat: 'Vehicles & MHE', site: 'Central Warehouse', dept: 'Facilities', cust: '—', u: 0.1, idle: 34, avail: 10, rf: 0, state: 'Available', co: 0, pend: 3, reqSite: 'Riverside Plant', mv: 'Moved Central Warehouse Loading Bay → Bay 4' },
  { id: 'AST-0038', name: 'Platform Trolley', cat: 'IT Equipment', site: 'Tech Park Office', dept: 'IT', cust: '—', u: 0.1, idle: 75, avail: 9, rf: 0, state: 'Available', co: 0, pend: 0, reqSite: '', mv: 'Returned to Tech Park Office › Floor 1 (RFID)' },
  { id: 'AST-0045', name: 'CCTV Camera - Bullet', cat: 'AV Equipment', site: 'Riverside Plant', dept: 'Operations', cust: 'Vikram Joshi', u: 0.42, idle: 2, avail: 8, rf: 1.3, state: 'Reserved', co: 4, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0003', name: 'Diesel Generator 250 kVA', cat: 'Tools & Equipment', site: 'Riverside Plant', dept: 'Maintenance', cust: 'Aarav Mehta', u: 0.97, idle: 0, avail: 10, rf: 1.05, state: 'In Use', co: 7, pend: 1, reqSite: 'Central Warehouse', mv: '' },
  { id: 'AST-0015', name: 'Electric Pallet Jack', cat: 'Vehicles & MHE', site: 'Central Warehouse', dept: 'Logistics', cust: 'Shift Lead – Cargo', u: 0.66, idle: 0, avail: 16, rf: 0, state: 'In Use', co: 11, pend: 0, reqSite: '', mv: 'Moved Cargo Shed 2 → Cargo Shed 1' },
  { id: 'AST-0056', name: 'Split AC 2 Ton', cat: 'AV Equipment', site: 'Tech Park Office', dept: 'Facilities', cust: '—', u: 0.35, idle: 4, avail: 10, rf: 1.8, state: 'Available', co: 6, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0053', name: 'UPS 60 kVA', cat: 'Equipment Devices', site: 'Tech Park Office', dept: 'Maintenance', cust: '—', u: 0.15, idle: 38, avail: 24, rf: 0, state: 'Available', co: 0, pend: 2, reqSite: 'Tech Park Office Clinic', mv: '' },
  { id: 'AST-0020', name: 'Cage Trolley', cat: 'Test & Measurement', site: 'Central Warehouse', dept: 'Operations', cust: 'Rohan Desai', u: 0.71, idle: 0, avail: 12, rf: 1.1, state: 'In Use', co: 5, pend: 0, reqSite: '', mv: '' },
  { id: 'AST-0050', name: 'Business Laptop', cat: 'IT Equipment', site: 'Central Warehouse', dept: 'Operations', cust: '—', u: 0.22, idle: 9, avail: 9, rf: 1.2, state: 'In Transit', co: 2, pend: 0, reqSite: '', mv: 'In transit Central Warehouse → Tech Park Office (DIS-000461)' },
  { id: 'AST-0034', name: 'Electric Pallet Jack', cat: 'Tools & Equipment', site: 'Tech Park Office', dept: 'Facilities', cust: '—', u: 0.48, idle: 5, avail: 9, rf: 1.25, state: 'Available', co: 3, pend: 1, reqSite: 'Riverside Plant', mv: '' }
], []);

/** Generates DAYS of daily used hours (oldest first); the last `idle` days are zero. */
function daily(s: Seed, idx: number): number[] {
  const dow0 = AS_OF.getDay();
  return Array.from({ length: DAYS }, (_, d) => {
    const ago = DAYS - 1 - d;
    if (ago < s.idle) return 0;
    const dow = (((dow0 - ago) % 7) + 7) % 7;
    const weekend = dow === 5 || dow === 6;
    let u = Math.min(1, Math.max(0, s.u + (rnd(idx + 1, d) - 0.5) * 0.3)) * (weekend ? 0.85 : 1);
    if (rnd(idx + 50, d) > s.u + 0.35) u = 0;
    let h = Math.round(s.avail * u * 10) / 10;
    if (ago === s.idle) h = Math.max(h, Math.round(s.avail * Math.max(s.u, 0.25) * 10) / 10);
    return h;
  });
}

const sum = (a: number[]): number => a.reduce((t, v) => t + v, 0);
const bandOf = (pct: number): Band => (pct < 30 ? 'Under-utilized' : pct > 90 ? 'Over-utilized' : 'Optimal');
const PERIODS = [{ d: 7, label: '7 days' }, { d: 30, label: '30 days' }, { d: 90, label: '90 days' }];

@Component({
  selector: 'app-asset-utilization',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './asset-utilization.html',
  styleUrls: ['../mc-shared.css', './asset-utilization.css']
})
export class AssetUtilization {
  /** Site chosen in the header; records whose site is not a known scope stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly periods = PERIODS;
  readonly bands: Band[] = ['Under-utilized', 'Optimal', 'Over-utilized'];
  readonly asOfLabel = fmtDT(AS_OF);
  readonly assets: Asset[] = SEED.map((s, i) => ({ ...s, daily: daily(s, i) }));
  readonly sites = [...new Set(SEED.map((s) => s.site))];
  readonly cats = [...new Set(SEED.map((s) => s.cat))];
  readonly depts = [...new Set(SEED.map((s) => s.dept))];

  siteF = signal(''); catF = signal(''); deptF = signal(''); bandF = signal(''); q = signal('');
  period = signal(30); sortBy = signal<SortKey>('util-desc');
  selectedId = signal(''); toast = signal('');

  /** All assets with period-dependent figures. */
  private readonly all = computed<Row[]>(() => {
    const p = this.period();
    return this.assets.map((a) => {
      const used = Math.round(sum(a.daily.slice(-p)) * 10) / 10;
      const availH = a.avail * p;
      const pct = Math.round((used / availH) * 100);
      return { ...a, used, availH, pct, resv: a.rf ? Math.round(used * a.rf) : 0, band: bandOf(pct) };
    });
  });
  readonly siteRows = computed(() => this.all().filter((r) => !siteIdOf(r.site) || this.siteScope.matches(r.site)));
  /** Rows after site / category / department / search filters (band chip counts come from here). */
  private readonly base = computed(() => {
    const site = this.siteF(), cat = this.catF(), dept = this.deptF(), q = this.q().trim().toLowerCase();
    return this.siteRows().filter((r) =>
      (!site || r.site === site) && (!cat || r.cat === cat) && (!dept || r.dept === dept) &&
      (!q || [r.id, r.name, r.cust, r.cat, r.site].some((v) => v.toLowerCase().includes(q))));
  });
  readonly bandChips = computed(() => this.bands.map((b) => ({ band: b, n: this.base().filter((r) => r.band === b).length })));
  readonly filtered = computed(() => {
    const b = this.bandF(), s = this.sortBy();
    const out = this.base().filter((r) => !b || r.band === b);
    const cmp: Record<SortKey, (x: Row, y: Row) => number> = {
      'util-desc': (x, y) => y.pct - x.pct,
      'util-asc': (x, y) => x.pct - y.pct,
      'idle-desc': (x, y) => y.idle - x.idle || x.pct - y.pct,
      id: (x, y) => x.id.localeCompare(y.id)
    };
    return [...out].sort(cmp[s]);
  });

  readonly kpis = computed(() => {
    const rows = this.filtered();
    const used = sum(rows.map((r) => r.used)), avail = sum(rows.map((r) => r.availH));
    const rv = rows.filter((r) => r.resv > 0);
    const rvUsed = sum(rv.map((r) => r.used)), rvRes = sum(rv.map((r) => r.resv));
    return [
      { label: `Avg Utilization (${this.period()}d)`, value: `${avail ? Math.round((used / avail) * 100) : 0}%`, tone: 'purple', src: 'BE' },
      { label: 'In Use Now', value: String(rows.filter((r) => r.state === 'In Use').length), tone: 'blue', src: 'LM' },
      { label: 'Idle > 30 Days', value: String(rows.filter((r) => r.idle > 30).length), tone: 'amber', src: 'BE' },
      { label: 'Over-utilized (> 90%)', value: String(rows.filter((r) => r.band === 'Over-utilized').length), tone: 'red', src: 'BE' },
      { label: 'Reserved Hours Actually Used', value: `${rvRes ? Math.round((rvUsed / rvRes) * 100) : 0}%`, tone: 'lilac', src: 'LM' },
      { label: 'Check-outs This Month', value: String(sum(rows.map((r) => r.co))), tone: 'green', src: 'LM' }
    ];
  });

  /** Weekly utilization trend (13 weeks) for the filtered assets; weeks inside the period are highlighted. */
  readonly trend = computed(() => {
    const rows = this.filtered(), weeks = Math.ceil(this.period() / 7), n = DAYS / 7;
    return Array.from({ length: n }, (_, w) => {
      const used = sum(rows.map((r) => sum(r.daily.slice(w * 7, w * 7 + 7))));
      const avail = sum(rows.map((r) => r.avail * 7));
      return { label: fmtD(dayDate(DAYS - 1 - w * 7)), pct: avail ? Math.round((used / avail) * 100) : 0, on: w >= n - weeks };
    });
  });
  readonly byCat = computed(() => this.group((r) => r.cat));
  readonly bySite = computed(() => this.group((r) => r.site));

  readonly sel = computed(() => this.all().find((r) => r.id === this.selectedId()) ?? null);
  /** Last 30 days heat strip of the selected asset. */
  readonly heat = computed(() => {
    const s = this.sel();
    if (!s) return [];
    return s.daily.slice(-30).map((h, i) => {
      const pct = Math.round((h / s.avail) * 100);
      return { key: i, label: `${fmtD(dayDate(29 - i))}: ${h} h (${pct}%)`, lvl: h === 0 ? 0 : pct < 30 ? 1 : pct < 60 ? 2 : pct <= 90 ? 3 : 4 };
    });
  });
  readonly events = computed(() => { const s = this.sel(); return s ? this.buildEvents(s) : []; });
  readonly recs = computed(() => { const s = this.sel(); return s ? this.buildRecs(s) : []; });

  // ---- helpers used in the template ----
  pctBand(pct: number): Band { return bandOf(pct); }
  bandClass(b: Band): string { return b === 'Under-utilized' ? 'under' : b === 'Over-utilized' ? 'over' : 'opt'; }
  stateClass(s: State): string { return s === 'In Use' ? 'use' : s === 'Reserved' ? 'res' : s === 'In Transit' ? 'tr' : 'av'; }
  lastUsed(r: Row): string { return r.idle === 0 ? (r.state === 'In Use' ? 'In use now' : 'Today') : fmtD(dayDate(r.idle)) + ' ' + dayDate(r.idle).getFullYear(); }
  resvPct(r: Row): number { return r.resv ? Math.min(100, Math.round((r.used / r.resv) * 100)) : 0; }
  evClass(k: EvKind): string { return k.toLowerCase().replace(/[^a-z]/g, ''); }
  when(d: Date): string { return fmtDT(d); }

  view(id: string): void { this.selectedId.set(id); }
  close(): void { this.selectedId.set(''); }
  resetFilters(): void { this.siteF.set(''); this.catF.set(''); this.deptF.set(''); this.bandF.set(''); this.q.set(''); this.period.set(30); this.sortBy.set('util-desc'); }

  exportCsv(): void {
    const rows = this.filtered();
    const head = ['Asset ID', 'Name', 'Category', 'Site', 'Department', 'Custodian', 'Used Hrs', 'Available Hrs', 'Utilization %', 'Reserved Hrs', 'Last Used', 'Idle Days', 'Band'];
    const esc = (v: string | number): string => `"${String(v).replace(/"/g, '""')}"`;
    const lines = [head, ...rows.map((r) => [r.id, r.name, r.cat, r.site, r.dept, r.cust, r.used, r.availH, r.pct, r.resv, this.lastUsed(r), r.idle, r.band])]
      .map((l) => l.map(esc).join(','));
    if (typeof document !== 'undefined') {
      const url = URL.createObjectURL(new Blob([lines.join('\r\n')], { type: 'text/csv' }));
      const a = document.createElement('a');
      a.href = url; a.download = `asset-utilization-${this.period()}d.csv`; a.click();
      URL.revokeObjectURL(url);
    }
    this.flash(`Exported ${rows.length} assets (${this.period()}-day period).`);
  }

  private group(key: (r: Row) => string): Bar[] {
    const m = new Map<string, { used: number; avail: number; n: number }>();
    for (const r of this.filtered()) {
      const g = m.get(key(r)) ?? { used: 0, avail: 0, n: 0 };
      g.used += r.used; g.avail += r.availH; g.n++;
      m.set(key(r), g);
    }
    return [...m.entries()].map(([label, g]) => ({ label, n: g.n, pct: g.avail ? Math.round((g.used / g.avail) * 100) : 0 }))
      .sort((a, b) => b.pct - a.pct);
  }

  private buildEvents(s: Row): Ev[] {
    const idx = SEED.findIndex((x) => x.id === s.id);
    const out: Ev[] = [];
    const who = s.cust === '—' ? `${s.dept} pool user` : s.cust;
    // Usage runs (max 7 days each) → check-out / check-in pairs, newest first.
    let i = DAYS - 1, k = 0;
    while (i >= 0 && k < 3) {
      if (s.daily[i] > 0) {
        const end = i;
        while (i > 0 && s.daily[i - 1] > 0 && end - i < 6) i--;
        const hrs = Math.round(sum(s.daily.slice(i, end + 1)) * 10) / 10;
        const ref = `CO-2026-0${470 - idx * 9 - k}`;
        if (!(end === DAYS - 1 && s.state === 'In Use')) {
          out.push({ at: dayDate(DAYS - 1 - end, 17, 30), kind: 'Check-In', ref, text: `Returned to ${s.site} store · ${hrs} h used`, src: 'FE' });
        }
        out.push({ at: dayDate(DAYS - 1 - i, 8, 5), kind: 'Check-Out', ref, text: `Checked out to ${who}`, src: 'FE' });
        k++;
      }
      i--;
    }
    if (s.rf > 0) {
      const used30 = Math.round(sum(s.daily.slice(-30)));
      out.push({ at: dayDate(Math.min(s.idle + 2, 60), 10, 15), kind: 'Reservation', ref: `RV-2026-0${160 + idx}`, text: `Reserved ${Math.round(used30 * s.rf)} h for ${s.dept} – ${used30} h actually used`, src: 'LM' });
    }
    if (s.mv) out.push({ at: dayDate((s.idle + 5) % 60, 14, 40), kind: 'Movement', ref: `MR-2026-0${120 + idx}`, text: s.mv, src: 'FD' });
    if (s.cust !== '—') out.push({ at: dayDate(45, 9, 0), kind: 'Custody', ref: `CT-2026-01${510 + idx}`, text: `Custody accepted by ${s.cust}`, src: 'FE' });
    return out.sort((a, b) => b.at.getTime() - a.at.getTime());
  }

  private buildRecs(s: Row): Rec[] {
    const out: Rec[] = [];
    const TT = '/movement-custody/temporary-transfer', RM = '/movement-custody/reservation-management';
    if (s.pend > 0 && s.reqSite) {
      out.push({ icon: '⇄', title: `Transfer to ${s.reqSite} — ${s.pend} pending request${s.pend > 1 ? 's' : ''}`, why: `${s.pct}% utilized at ${s.site}; demand is waiting at ${s.reqSite}.`, link: TT, cta: 'Create Temporary Transfer', tone: 'blue' });
    }
    if (s.idle > 30 || s.pct < 15) {
      out.push({ icon: '♻', title: 'Candidate for pooling / disposal', why: `Idle ${s.idle} days · ${s.pct}% utilization over ${this.period()} days. Review with asset owner.`, link: '', cta: '', tone: 'amber' });
    } else if (s.band === 'Under-utilized') {
      out.push({ icon: '◎', title: 'Move to shared reservation pool', why: `Only ${s.pct}% utilized – make it bookable for other departments.`, link: RM, cta: 'Open Reservations', tone: 'amber' });
    }
    if (s.band === 'Over-utilized') {
      out.push({ icon: '▲', title: 'Add a backup unit / protect maintenance window', why: `Running at ${s.pct}% – PM windows and breakdown risk are at stake.`, link: RM, cta: 'Reserve Backup', tone: 'red' });
    }
    if (s.resv > 0 && s.used / s.resv < 0.75) {
      out.push({ icon: '✂', title: 'Release unused reservations', why: `Only ${this.resvPct(s)}% of reserved hours were used – no-shows block other users.`, link: RM, cta: 'Review Reservations', tone: 'purple' });
    }
    if (!out.length) out.push({ icon: '✔', title: 'No action needed', why: `Utilization ${s.pct}% is within the 30–90% target band.`, link: '', cta: '', tone: 'green' });
    return out;
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2600); }
}
