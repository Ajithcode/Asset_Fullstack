import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SAMPLE_ASSETS, SAMPLE_SITES, SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';

/** Field classification: FD field device, BE backend generated, FE user entered, LM linked module. */
type Method = 'Barcode' | 'RFID' | 'BLE' | 'Manual';
type CStatus = 'Planned' | 'In Progress' | 'Completed' | 'Cancelled';
type Result = 'Found' | 'Missing' | 'Misplaced' | 'Unexpected' | 'Pending';
type Scope = 'Full Audit' | 'Cycle Count' | 'Spot Check';
type Counts = Record<'expected' | 'found' | 'missing' | 'misplaced' | 'unexpected' | 'pending', number>;
interface Zone extends Counts { name: string; }
interface Campaign {
  id: string; name: string; site: string; scope: Scope; methods: Method[]; status: CStatus;
  /** 'YYYY-MM-DD' */
  start: string; end: string; completedOn: string;
  owner: string; team: string; notes: string; zones: Zone[];
}
interface Scan {
  key: string; campaignId: string; zone: string; assetId: string; assetName: string;
  expected: string; scanned: string; method: Method; by: string;
  /** Scan time 'YYYY-MM-DDTHH:mm', '' when not scanned. */
  at: string; result: Result; exc: string;
}
interface ResultDef { result: Result; icon: string; meaning: string; action: string; }

const STATUSES: CStatus[] = ['Planned', 'In Progress', 'Completed', 'Cancelled'];
const METHODS: Method[] = ['Barcode', 'RFID', 'BLE', 'Manual'];
const RESULTS: Result[] = ['Found', 'Missing', 'Misplaced', 'Unexpected', 'Pending'];
const SCOPES: Scope[] = ['Full Audit', 'Cycle Count', 'Spot Check'];
/** Sample data "now". */
const AS_OF = new Date(shellDateText('2026-12-10T10:30', '2026-12-10'));
const ME = 'You (Asset Controller)';

const RESULT_DEFS: ResultDef[] = [
  { result: 'Found', icon: '✔', meaning: 'Asset scanned at its expected (registered) location', action: 'No action – location confirmed' },
  { result: 'Missing', icon: '❓', meaning: 'Expected in the zone but not scanned after the zone sweep', action: 'Mark Found after re-scan, or Raise Exception' },
  { result: 'Misplaced', icon: '📍', meaning: 'Expected here but scanned in a different location', action: 'Update Location, or return asset and Raise Exception' },
  { result: 'Unexpected', icon: '⚠', meaning: 'Scanned in this zone although registered elsewhere', action: 'Update Location to the scanned zone, or Raise Exception' },
  { result: 'Pending', icon: '⏳', meaning: 'Expected in the zone and not scanned yet', action: 'Continue the sweep (scan or Mark Found)' }
];

/** Zones per site with the expected asset count pulled from the asset register (LM). */
const ZONE_CATALOG: Record<string, { name: string; expected: number }[]> = Object.fromEntries(
  SAMPLE_SITES.map((site) => {
    const mine = SAMPLE_ASSETS.filter((a) => a.siteName === site.name && a.status !== 'Disposed');
    const zones = [...new Set(mine.map((a) => a.zone))];
    return [site.name, zones.map((zone) => ({ name: `${site.name} › ${zone}`, expected: mine.filter((a) => a.zone === zone).length }))];
  })
);

const z = (name: string, expected: number, found = 0, missing = 0, misplaced = 0, unexpected = 0): Zone =>
  ({ name, expected, found, missing, misplaced, unexpected, pending: expected - found - missing - misplaced });

const CAMPAIGNS: Campaign[] = mockOnly(() => shellDates<Campaign[]>([
  { id: 'PV-2026-0034', name: 'Riverside Plant – Q4 Full Physical Audit', site: 'Riverside Plant', scope: 'Full Audit', methods: ['RFID', 'Barcode'], status: 'In Progress', start: '2026-12-08', end: '2026-12-12', completedOn: '', owner: 'Aarav Mehta', team: 'Audit Team A (4 auditors, 3 handhelds)', notes: 'Year-end statutory audit; RFID sweep followed by barcode for untagged assets.',
    zones: [z('Central Warehouse', 420, 398, 2, 6, 3), z('Central Warehouse', 310, 180, 0, 4, 2), z('Zone A', 150, 141, 3, 6, 1), z('Assembly Station', 95)] },
  { id: 'PV-2026-0035', name: 'Tech Park Office Floor 1 – IT Cycle Count', site: 'Tech Park Office', scope: 'Cycle Count', methods: ['Barcode'], status: 'In Progress', start: '2026-12-09', end: '2026-12-10', completedOn: '', owner: 'IT Asset Desk', team: 'Priya S., Rohan Desai', notes: 'Monthly IT cycle count – laptops, monitors, docking stations.',
    zones: [z('Floor 1 › Workspaces', 240, 212, 1, 5, 2), z('Floor 1 › Store', 85, 82, 1, 2, 1)] },
  { id: 'PV-2026-0036', name: 'Tech Park Office – Maintenance Equipment Spot Check', site: 'Tech Park Office', scope: 'Spot Check', methods: ['BLE'], status: 'In Progress', start: '2026-12-10', end: '2026-12-10', completedOn: '', owner: 'Maintenance', team: 'BLE gateways + Ananya Rao (walk-through)', notes: 'Triggered by unauthorized movement EXC-0216.',
    zones: [z('Floor 2', 64, 58, 1, 2, 0), z('Floor 2', 48, 30, 0, 1, 2), z('Store', 36)] },
  { id: 'PV-2026-0033', name: 'Tech Park Office – Annual Rack & Server Audit', site: 'Tech Park Office', scope: 'Full Audit', methods: ['RFID'], status: 'Completed', start: '2026-11-24', end: '2026-11-27', completedOn: '2026-11-27', owner: 'DC Operations', team: 'DC Ops shift B', notes: 'Fixed RFID readers per row plus handheld sweep.',
    zones: [z('Floor 1', 180, 178, 1, 1, 0), z('Floor 1', 176, 172, 2, 2, 1), z('Row-C', 160, 159, 0, 1, 0)] },
  { id: 'PV-2026-0032', name: 'Tech Park Office Floor 1 – AV & Meeting Room Verification', site: 'Tech Park Office', scope: 'Spot Check', methods: ['BLE', 'Manual'], status: 'Completed', start: '2026-11-14', end: '2026-11-16', completedOn: '2026-11-16', owner: 'Facilities Helpdesk', team: 'Aarav Mehta', notes: 'Missing projector raised as EXC-0222.',
    zones: [z('Floor 1 › Meeting Rooms', 62, 58, 2, 2, 1), z('Floor 1 › Open Office', 110, 108, 1, 1, 0)] },
  { id: 'PV-2026-0037', name: 'Central Warehouse – Annual Full Physical Audit', site: 'Central Warehouse', scope: 'Full Audit', methods: ['RFID', 'Barcode'], status: 'Planned', start: '2026-12-15', end: '2026-12-19', completedOn: '', owner: 'Store Keeper – Central Warehouse', team: 'Audit Team B (3 auditors)', notes: 'Supersedes cancelled tool-crib count PV-2026-0031.',
    zones: [z('Utility Store', 140), z('Store', 88), z('Receiving Bay', 52), z('Tool Crib', 130)] },
  { id: 'PV-2026-0038', name: 'Central Warehouse – MHE Fleet Verification', site: 'Central Warehouse', scope: 'Cycle Count', methods: ['BLE', 'Manual'], status: 'Planned', start: '2026-12-18', end: '2026-12-18', completedOn: '', owner: 'Kabir Shah', team: 'MHE Control', notes: 'Night shift – vehicles parked at yard.',
    zones: [z('Zone A', 74), z('Zone C', 36), z('Zone D', 22)] },
  { id: 'PV-2026-0031', name: 'Central Warehouse – Tool Crib Cycle Count', site: 'Central Warehouse', scope: 'Cycle Count', methods: ['Barcode'], status: 'Cancelled', start: '2026-11-20', end: '2026-11-21', completedOn: '', owner: 'Store Keeper – Central Warehouse', team: 'Meera Iyer', notes: 'Cancelled – superseded by annual audit PV-2026-0037.',
    zones: [z('Tool Crib', 130, 44)] }
], '2026-12-10'), []);

const S = (key: string, campaignId: string, zone: string, assetId: string, assetName: string, expected: string, scanned: string, method: Method, by: string, at: string, result: Result, exc = ''): Scan =>
  ({ key, campaignId, zone, assetId, assetName, expected, scanned, method, by, at, result, exc });

const SCANS: Scan[] = mockOnly(() => shellDates<Scan[]>([
  S('s01', 'PV-2026-0034', 'Central Warehouse', 'AST-0001', 'Diesel Generator 250 kVA', 'Riverside Plant › Zone C › Zone C', 'Riverside Plant › Zone C › Zone C', 'RFID', 'Sanjay Patil', '2026-12-10T09:12', 'Found'),
  S('s02', 'PV-2026-0034', 'Central Warehouse', 'AST-0015', 'Electric Pallet Jack', 'Riverside Plant › Zone C › Bay 01', 'Riverside Plant › Zone C', 'RFID', 'Sanjay Patil', '2026-12-10T09:20', 'Misplaced'),
  S('s03', 'PV-2026-0034', 'Central Warehouse', 'AST-0008', 'Transformer 1 MVA', 'Riverside Plant › Zone C › Charging Bay', '—', 'RFID', '—', '', 'Missing'),
  S('s04', 'PV-2026-0034', 'Central Warehouse', 'AST-0020', 'Cage Trolley', 'Registered: Riverside Plant › Zone A', 'Riverside Plant › Zone C › Bay 05', 'RFID', 'Vikram Joshi', '2026-12-10T09:34', 'Unexpected'),
  S('s05', 'PV-2026-0034', 'Central Warehouse', 'AST-0009', 'Transformer 500 kVA', 'Riverside Plant › Zone C', 'Riverside Plant › Zone C', 'Barcode', 'Neha Kulkarni', '2026-12-10T10:02', 'Found'),
  S('s06', 'PV-2026-0034', 'Central Warehouse', 'AST-0003', 'Diesel Generator 250 kVA', 'Riverside Plant › Zone C', '—', 'Barcode', '—', '', 'Pending'),
  S('s07', 'PV-2026-0034', 'Central Warehouse', 'AST-0017', 'Platform Trolley', 'Riverside Plant › Zone C', 'Riverside Plant › Zone B', 'RFID', 'Neha Kulkarni', '2026-12-10T10:11', 'Misplaced'),
  S('s08', 'PV-2026-0034', 'Zone A', 'AST-0018', 'Platform Trolley', 'Riverside Plant › Zone A', '—', 'RFID', '—', '', 'Missing'),
  S('s09', 'PV-2026-0034', 'Zone A', 'AST-0027', 'Fire Alarm Panel', 'Riverside Plant › Zone A › Zone B', 'Riverside Plant › Zone A › Zone B', 'Barcode', 'Vikram Joshi', '2026-12-09T15:40', 'Found'),
  S('s10', 'PV-2026-0034', 'Zone A', 'AST-0028', 'CCTV Camera - Dome', 'Registered: Riverside Plant › Store', 'Riverside Plant › Zone A', 'Manual', 'Vikram Joshi', '2026-12-09T16:05', 'Unexpected'),
  S('s11', 'PV-2026-0034', 'Assembly Station', 'AST-0030', 'Solar Array 550 W', 'Riverside Plant › Zone B', '—', 'RFID', '—', '', 'Pending'),
  S('s12', 'PV-2026-0035', 'Floor 1 › Workspaces', 'AST-0049', 'Business Laptop', 'Tech Park Office › Floor 1', 'Tech Park Office › Floor 1', 'Barcode', 'Priya S.', '2026-12-10T08:45', 'Found'),
  S('s13', 'PV-2026-0035', 'Floor 1 › Workspaces', 'AST-0053', 'UPS 60 kVA', 'Tech Park Office › Floor 1-1608', 'Tech Park Office › Floor 1-1612', 'Barcode', 'Priya S.', '2026-12-10T08:58', 'Misplaced'),
  S('s14', 'PV-2026-0035', 'Floor 1 › Workspaces', 'AST-0051', 'Business Laptop', 'Tech Park Office › Floor 1-1617', '—', 'Barcode', '—', '', 'Pending'),
  S('s15', 'PV-2026-0035', 'Floor 1 › Workspaces', 'AST-0058', 'Air Handling Unit', 'Tech Park Office › Floor 1-1631', '—', 'Barcode', '—', '', 'Missing'),
  S('s16', 'PV-2026-0035', 'Floor 1 › Store', 'AST-0054', 'UPS 60 kVA', 'Tech Park Office › Floor 1› Shelf B', 'Tech Park Office › Floor 1› Shelf B', 'Barcode', 'Rohan Desai', '2026-12-09T16:10', 'Found'),
  S('s17', 'PV-2026-0035', 'Floor 1 › Store', 'AST-0053', 'UPS 60 kVA', 'Registered: Tech Park Office › Floor 2', 'Tech Park Office › Floor 1› Shelf D', 'Barcode', 'Rohan Desai', '2026-12-09T16:22', 'Unexpected'),
  S('s18', 'PV-2026-0036', 'Floor 2', 'AST-0012', 'Electric Forklift 2 Ton', 'Tech Park Office › Floor 2', 'Tech Park Office › Floor 2', 'BLE', 'Auto – GW-HS-03', '2026-12-10T07:55', 'Found'),
  S('s19', 'PV-2026-0036', 'Floor 2', 'AST-0025', 'Fire Pump', 'Tech Park Office › OT-02', 'Tech Park Office › Floor 2 › Bed 12', 'BLE', 'Auto – GW-HS-05', '2026-12-10T08:02', 'Misplaced'),
  S('s20', 'PV-2026-0036', 'Floor 2', 'AST-0054', 'UPS 60 kVA', 'Tech Park Office › Recovery', '—', 'BLE', '—', '', 'Missing'),
  S('s21', 'PV-2026-0036', 'Floor 2', 'AST-0047', 'Fire Alarm Panel', 'Registered: Tech Park Office › Emergency Dept', 'Tech Park Office › Floor 2 › Nurse Station', 'BLE', 'Ananya Rao', '2026-12-10T09:15', 'Unexpected'),
  S('s22', 'PV-2026-0036', 'Floor 2', 'AST-0040', 'Cage Trolley', 'Tech Park Office › Floor 2 › Corridor', '—', 'BLE', '—', '', 'Pending'),
  S('s23', 'PV-2026-0033', 'Floor 1', 'AST-0011', 'UPS 100 kVA', 'Tech Park Office › Floor 1 › Rack-12', 'Tech Park Office › Floor 1 › Rack-12', 'RFID', 'DC Operations', '2026-11-25T11:20', 'Found'),
  S('s24', 'PV-2026-0033', 'Floor 1', 'AST-0054', 'UPS 60 kVA', 'Tech Park Office › Floor 1 › Rack-14 › U22', '—', 'RFID', '—', '', 'Missing', 'EXC-0209'),
  S('s25', 'PV-2026-0032', 'Floor 1 › Meeting Rooms', 'AST-0019', 'Platform Trolley', 'Tech Park Office › Floor 2', '—', 'BLE', '—', '', 'Missing', 'EXC-0222'),
  S('s26', 'PV-2026-0032', 'Floor 1 › Meeting Rooms', 'AST-0008', 'Transformer 1 MVA', 'Tech Park Office › Floor 2', 'Tech Park Office › Floor 2', 'Manual', 'Aarav Mehta', '2026-11-15T10:40', 'Found')
], '2026-12-10'), []);

const pad = (n: number): string => String(n).padStart(2, '0');
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const fmt = (d: Date): string => {
  const h = d.getHours() % 12 || 12;
  return `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}, ${pad(h)}:${pad(d.getMinutes())} ${d.getHours() < 12 ? 'AM' : 'PM'}`;
};
const fmtD = (ymd: string): string => { const [y, m, d] = ymd.split('-').map(Number); return `${pad(d)} ${MON[m - 1]} ${y}`; };
const isoMin = (d: Date): string => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
const TODAY = isoMin(AS_OF).slice(0, 10);

function sum(zones: Zone[]): Counts {
  const t: Counts = { expected: 0, found: 0, missing: 0, misplaced: 0, unexpected: 0, pending: 0 };
  for (const x of zones) { t.expected += x.expected; t.found += x.found; t.missing += x.missing; t.misplaced += x.misplaced; t.unexpected += x.unexpected; t.pending += x.pending; }
  return t;
}
const pct = (n: number, d: number): number => (d ? Math.round((n / d) * 1000) / 10 : 0);

@Component({
  selector: 'app-asset-verification',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './asset-verification.html',
  styleUrls: ['../mc-shared.css', './asset-verification.css']
})
export class AssetVerification {
  /** Site chosen in the header; records whose site is not a known scope stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly statuses = STATUSES;
  readonly methods = METHODS;
  readonly results = RESULTS;
  readonly scopes = SCOPES;
  readonly resultDefs = RESULT_DEFS;
  readonly sites = Object.keys(ZONE_CATALOG);
  readonly owners = ['Aarav Mehta', 'IT Asset Desk', 'Maintenance', 'DC Operations', 'Facilities Helpdesk', 'Store Keeper – Central Warehouse', 'Kabir Shah'];
  readonly asOfLabel = fmt(AS_OF);
  /** Next exception number (sample data continues after EXC-0231). */
  private excSeq = 232;

  readonly camps = signal<Campaign[]>(CAMPAIGNS.map((c) => ({ ...c, zones: c.zones.map((x) => ({ ...x })) })));
  readonly scans = signal<Scan[]>(SCANS.map((s) => ({ ...s })));

  siteF = signal(''); statusF = signal(''); methodF = signal(''); q = signal('');
  selectedId = signal(''); resultF = signal<Result | ''>(''); toast = signal('');
  /** Manual scan entry inside the drawer. */
  mAsset = signal(''); mZone = signal('');

  // ---- schedule / start dialog ----
  dlg = signal<'' | 'schedule' | 'start'>('');
  fName = signal(''); fSite = signal('Riverside Plant'); fZones = signal<string[]>([]); fScope = signal<Scope>('Cycle Count');
  fMethods = signal<Method[]>(['Barcode']); fStart = signal(TODAY); fEnd = signal(TODAY); fOwner = signal('Aarav Mehta'); fNotes = signal('');
  fTried = signal(false);
  readonly fSiteZones = computed(() => ZONE_CATALOG[this.fSite()] ?? []);
  readonly fExpected = computed(() => this.fSiteZones().filter((x) => this.fZones().includes(x.name)).reduce((s, x) => s + x.expected, 0));
  readonly fErrors = computed(() => {
    const e: string[] = [];
    if (!this.fName().trim()) e.push('Campaign name is required.');
    if (!this.fZones().length) e.push('Select at least one zone.');
    if (!this.fMethods().length) e.push('Select at least one scan method.');
    if (!this.fStart() || !this.fEnd() || this.fEnd() < this.fStart()) e.push('End date must be on or after the start date.');
    return e;
  });

  readonly siteCamps = computed(() => this.camps().filter((c) => !siteIdOf(c.site) || this.siteScope.matches(c.site)));
  readonly byStatus = computed(() => STATUSES.map((s) => ({ status: s, n: this.siteCamps().filter((c) => c.status === s).length })));
  readonly filtered = computed(() => {
    const site = this.siteF(), st = this.statusF(), m = this.methodF(), q = this.q().trim().toLowerCase();
    const rank = (s: CStatus): number => [1, 0, 2, 3][STATUSES.indexOf(s)];
    return this.siteCamps().filter((c) =>
      (!site || c.site === site) && (!st || c.status === st) && (!m || c.methods.some((x) => x === m)) &&
      (!q || [c.id, c.name, c.site, c.owner, ...c.zones.map((x) => x.name)].some((v) => v.toLowerCase().includes(q))))
      .sort((a, b) => rank(a.status) - rank(b.status) || b.start.localeCompare(a.start));
  });

  readonly kpis = computed(() => {
    const all = this.siteCamps();
    const active = all.filter((c) => c.status === 'In Progress');
    const counted = all.filter((c) => c.status === 'In Progress' || c.status === 'Completed');
    const a = sum(active.flatMap((c) => c.zones)), t = sum(counted.flatMap((c) => c.zones));
    const lastFull = all.filter((c) => c.status === 'Completed' && c.scope === 'Full Audit').sort((x, y) => y.completedOn.localeCompare(x.completedOn))[0];
    return [
      { label: `Active Campaigns · ${all.filter((c) => c.status === 'Planned').length} planned`, value: String(active.length), tone: 'purple' },
      { label: `Assets Verified · ${(a.expected - a.pending).toLocaleString()} of ${a.expected.toLocaleString()}`, value: `${pct(a.expected - a.pending, a.expected)}%`, tone: 'green' },
      { label: 'Missing', value: String(t.missing), tone: 'red' },
      { label: 'Misplaced', value: String(t.misplaced), tone: 'amber' },
      { label: 'Unexpected', value: String(t.unexpected), tone: 'blue' },
      { label: lastFull ? `Last Full Audit · ${lastFull.site}` : 'Last Full Audit', value: lastFull ? fmtD(lastFull.completedOn) : '—', tone: 'lilac' }
    ];
  });

  readonly sel = computed(() => this.camps().find((c) => c.id === this.selectedId()) ?? null);
  readonly selTotals = computed(() => sum(this.sel()?.zones ?? []));
  readonly selScans = computed(() => this.scans().filter((s) => s.campaignId === this.selectedId()));
  readonly resultChips = computed(() => RESULTS.map((r) => ({ result: r, n: this.selScans().filter((s) => s.result === r).length })));
  readonly shownScans = computed(() => { const r = this.resultF(); return this.selScans().filter((s) => !r || s.result === r); });

  // ---- display helpers ----
  totals(c: Campaign): Counts { return sum(c.zones); }
  progress(c: Campaign): number { const t = sum(c.zones); return pct(t.expected - t.pending, t.expected); }
  zonePct(x: Zone): number { return pct(x.expected - x.pending, x.expected); }
  /** Segment width of a zone's stacked bar (share of expected + unexpected). */
  seg(x: Zone, k: keyof Counts): number { return pct(x[k], x.expected + x.unexpected); }
  schedule(c: Campaign): string { return c.start === c.end ? fmtD(c.start) : `${fmtD(c.start)} – ${fmtD(c.end)}`; }
  dateLabel(ymd: string): string { return ymd ? fmtD(ymd) : '—'; }
  when(s: Scan): string { return s.at ? fmt(new Date(s.at)) : '—'; }
  statusClass(s: CStatus): string { return ['pl', 'ip', 'cp', 'cx'][STATUSES.indexOf(s)]; }
  resClass(r: Result): string { return r.toLowerCase(); }
  resIcon(r: Result): string { return RESULT_DEFS.find((d) => d.result === r)?.icon ?? ''; }
  countOf(r: Result): number { const t = sum(this.siteCamps().filter((c) => c.status === 'In Progress' || c.status === 'Completed').flatMap((c) => c.zones)); return t[this.key(r)]; }

  view(id: string): void { this.selectedId.set(id); this.resultF.set(''); this.mAsset.set(''); this.mZone.set(''); }
  close(): void { this.selectedId.set(''); }
  resetFilters(): void { this.siteF.set(''); this.statusF.set(''); this.methodF.set(''); this.q.set(''); }
  pickStatus(s: CStatus): void { this.statusF.set(this.statusF() === s ? '' : s); }

  // ---- campaign lifecycle ----
  startCampaign(c: Campaign): void {
    this.patchCamp(c.id, { status: 'In Progress', start: c.start > TODAY ? TODAY : c.start });
    this.flash(`${c.id} started – handhelds and readers notified.`);
  }
  completeCampaign(c: Campaign): void {
    const p = sum(c.zones).pending;
    this.patchCamp(c.id, { status: 'Completed', completedOn: TODAY, end: TODAY, zones: c.zones.map((x) => ({ ...x, missing: x.missing + x.pending, pending: 0 })) });
    this.scans.update((l) => l.map((s) => (s.campaignId === c.id && s.result === 'Pending' ? { ...s, result: 'Missing' } : s)));
    this.flash(`${c.id} completed${p ? ` – ${p} unscanned asset(s) marked Missing` : ''}.`);
  }
  cancelCampaign(c: Campaign): void { this.patchCamp(c.id, { status: 'Cancelled' }); this.flash(`${c.id} cancelled.`); }

  // ---- scan row actions ----
  markFound(s: Scan): void {
    const loc = s.expected;
    this.patchScan(s, { result: 'Found', scanned: loc, method: 'Manual', by: ME, at: isoMin(new Date()) });
    this.adjust(s, s.result, 'Found');
    this.flash(`${s.assetId} marked Found at ${loc}.`);
  }
  updateLocation(s: Scan): void {
    const wasUnexpected = s.result === 'Unexpected';
    this.patchScan(s, { result: 'Found', expected: s.scanned });
    this.adjust(s, s.result, 'Found', wasUnexpected);
    this.flash(`${s.assetId}: registered location updated to ${s.scanned} (Current Location module).`);
  }
  raiseException(s: Scan): void {
    const id = `EXC-2026-${String(this.excSeq++).padStart(4, '0')}`;
    this.patchScan(s, { exc: id });
    this.flash(`${id} raised for ${s.assetId} (${s.result === 'Missing' ? 'Missing Asset' : 'Location Mismatch'}).`);
  }

  /** Records a manual scan: matches the asset against the campaign's expected list. */
  recordScan(c: Campaign): void {
    const id = this.mAsset().trim().toUpperCase(), zone = this.mZone();
    if (!/^AST-\d{6}$/.test(id)) { this.flash('Enter an asset ID like AST-0001.'); return; }
    if (!zone) { this.flash('Choose the zone being scanned.'); return; }
    const loc = `${c.site} › ${zone}`, at = isoMin(new Date());
    const hit = this.selScans().find((s) => s.assetId === id);
    if (hit && (hit.result === 'Pending' || hit.result === 'Missing')) {
      const res: Result = hit.zone === zone ? 'Found' : 'Misplaced';
      this.patchScan(hit, { result: res, scanned: res === 'Found' ? hit.expected : loc, method: 'Manual', by: ME, at });
      this.adjust(hit, hit.result, res);
      this.flash(`${id}: ${res}.`);
    } else if (hit) {
      this.flash(`${id} already verified in this campaign (${hit.result}).`);
    } else {
      const row = S(`m${Date.now()}`, c.id, zone, id, 'Unregistered in this campaign', 'Registered: other location (asset register)', loc, 'Manual', ME, at, 'Unexpected');
      this.scans.update((l) => [row, ...l]);
      this.patchZone(c.id, zone, (x) => ({ ...x, unexpected: x.unexpected + 1 }));
      this.flash(`${id} is not expected in ${zone} – recorded as Unexpected.`);
    }
    this.mAsset.set('');
  }

  // ---- dialog ----
  openDialog(mode: 'schedule' | 'start'): void {
    this.dlg.set(mode); this.fTried.set(false); this.fName.set(''); this.fSite.set('Riverside Plant'); this.fZones.set([]);
    this.fScope.set('Cycle Count'); this.fMethods.set(['Barcode']); this.fStart.set(TODAY); this.fEnd.set(TODAY); this.fOwner.set('Aarav Mehta'); this.fNotes.set('');
  }
  setSite(s: string): void { this.fSite.set(s); this.fZones.set([]); }
  toggleZone(n: string): void { this.fZones.update((l) => (l.includes(n) ? l.filter((x) => x !== n) : [...l, n])); }
  toggleMethod(m: Method): void { this.fMethods.update((l) => (l.includes(m) ? l.filter((x) => x !== m) : [...l, m])); }
  allZones(): void { this.fZones.set(this.fSiteZones().map((x) => x.name)); }
  saveCampaign(): void {
    this.fTried.set(true);
    if (this.fErrors().length) return;
    const start = this.dlg() === 'start';
    const next = Math.max(...this.camps().map((c) => Number(c.id.slice(-4)))) + 1;
    const c: Campaign = {
      id: `PV-2026-${String(next).padStart(4, '0')}`, name: this.fName().trim(), site: this.fSite(), scope: this.fScope(), methods: [...this.fMethods()],
      status: start ? 'In Progress' : 'Planned', start: start ? TODAY : this.fStart(), end: this.fEnd() < TODAY && start ? TODAY : this.fEnd(), completedOn: '',
      owner: this.fOwner(), team: '—', notes: this.fNotes().trim() || '—',
      zones: this.fSiteZones().filter((x) => this.fZones().includes(x.name)).map((x) => z(x.name, x.expected))
    };
    this.camps.update((l) => [c, ...l]);
    this.dlg.set('');
    this.flash(`${c.id} ${start ? 'started' : `scheduled for ${this.schedule(c)}`} – ${sum(c.zones).expected} assets expected.`);
    if (start) this.view(c.id);
  }

  // ---- state helpers ----
  private key(r: Result): keyof Counts { return r.toLowerCase() as keyof Counts; }
  /** Moves one asset between result buckets of the scan's zone; adding to the expected list for accepted unexpected assets. */
  private adjust(s: Scan, from: Result, to: Result, addExpected = false): void {
    const f = this.key(from), t = this.key(to);
    this.patchZone(s.campaignId, s.zone, (x) => {
      const n: Zone = { ...x };
      n[f] = Math.max(0, x[f] - 1);
      n[t] += 1;
      if (addExpected) n.expected += 1;
      return n;
    });
  }
  private patchZone(id: string, zone: string, fn: (x: Zone) => Zone): void {
    this.camps.update((l) => l.map((c) => (c.id === id ? { ...c, zones: c.zones.map((x) => (x.name === zone ? fn(x) : x)) } : c)));
  }
  private patchCamp(id: string, p: Partial<Campaign>): void { this.camps.update((l) => l.map((c) => (c.id === id ? { ...c, ...p } : c))); }
  private patchScan(s: Scan, p: Partial<Scan>): void { this.scans.update((l) => l.map((x) => (x.key === s.key ? { ...x, ...p } : x))); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 2800); }
}
