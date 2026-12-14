import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SiteScopeService, siteIdOf } from 'shared-ui';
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
const AS_OF = new Date('2026-12-10T10:30');
const ME = 'You (Asset Controller)';

const RESULT_DEFS: ResultDef[] = [
  { result: 'Found', icon: '✔', meaning: 'Asset scanned at its expected (registered) location', action: 'No action – location confirmed' },
  { result: 'Missing', icon: '❓', meaning: 'Expected in the zone but not scanned after the zone sweep', action: 'Mark Found after re-scan, or Raise Exception' },
  { result: 'Misplaced', icon: '📍', meaning: 'Expected here but scanned in a different location', action: 'Update Location, or return asset and Raise Exception' },
  { result: 'Unexpected', icon: '⚠', meaning: 'Scanned in this zone although registered elsewhere', action: 'Update Location to the scanned zone, or Raise Exception' },
  { result: 'Pending', icon: '⏳', meaning: 'Expected in the zone and not scanned yet', action: 'Continue the sweep (scan or Mark Found)' }
];

/** Zones per site with the expected asset count pulled from the asset register (LM). */
const ZONE_CATALOG: Record<string, { name: string; expected: number }[]> = {
  'Plant A': [{ name: 'Warehouse A', expected: 420 }, { name: 'Warehouse B', expected: 310 }, { name: 'Shop Floor › Line-01', expected: 150 }, { name: 'Assembly Station', expected: 95 }, { name: 'Tool Crib', expected: 120 }],
  'Plant B': [{ name: 'Utility Store', expected: 140 }, { name: 'Maintenance Workshop', expected: 88 }, { name: 'Receiving Bay', expected: 52 }, { name: 'Tool Crib', expected: 130 }],
  HQ: [{ name: 'Floor 14 › Meeting Rooms', expected: 62 }, { name: 'Floor 14 › Open Office', expected: 110 }, { name: 'Floor 16 › Workspaces', expected: 240 }, { name: 'Floor 16 › IT Store', expected: 85 }],
  Hospital: [{ name: 'OT Block', expected: 64 }, { name: 'Ward 4B', expected: 48 }, { name: 'Biomed Store', expected: 36 }],
  'DC-01': [{ name: 'Row-A', expected: 180 }, { name: 'Row-B', expected: 176 }, { name: 'Row-C', expected: 160 }],
  Airport: [{ name: 'GSE Yard Zone-A', expected: 74 }, { name: 'Apron Stands', expected: 36 }, { name: 'Hangar 2', expected: 22 }]
};

const z = (name: string, expected: number, found = 0, missing = 0, misplaced = 0, unexpected = 0): Zone =>
  ({ name, expected, found, missing, misplaced, unexpected, pending: expected - found - missing - misplaced });

const CAMPAIGNS: Campaign[] = [
  { id: 'PV-2026-0034', name: 'Plant A – Q4 Full Physical Audit', site: 'Plant A', scope: 'Full Audit', methods: ['RFID', 'Barcode'], status: 'In Progress', start: '2026-12-08', end: '2026-12-12', completedOn: '', owner: 'Faisal A.', team: 'Audit Team A (4 auditors, 3 handhelds)', notes: 'Year-end statutory audit; RFID sweep followed by barcode for untagged assets.',
    zones: [z('Warehouse A', 420, 398, 2, 6, 3), z('Warehouse B', 310, 180, 0, 4, 2), z('Shop Floor › Line-01', 150, 141, 3, 6, 1), z('Assembly Station', 95)] },
  { id: 'PV-2026-0035', name: 'HQ Floor 16 – IT Cycle Count', site: 'HQ', scope: 'Cycle Count', methods: ['Barcode'], status: 'In Progress', start: '2026-12-09', end: '2026-12-10', completedOn: '', owner: 'IT Asset Desk', team: 'Priya S., Rohan Desai', notes: 'Monthly IT cycle count – laptops, monitors, docking stations.',
    zones: [z('Floor 16 › Workspaces', 240, 212, 1, 5, 2), z('Floor 16 › IT Store', 85, 82, 1, 2, 1)] },
  { id: 'PV-2026-0036', name: 'Hospital – Biomedical Equipment Spot Check', site: 'Hospital', scope: 'Spot Check', methods: ['BLE'], status: 'In Progress', start: '2026-12-10', end: '2026-12-10', completedOn: '', owner: 'Biomedical Engineering', team: 'BLE gateways + Dr. Reem (walk-through)', notes: 'Triggered by unauthorized movement EXC-2026-0216.',
    zones: [z('OT Block', 64, 58, 1, 2, 0), z('Ward 4B', 48, 30, 0, 1, 2), z('Biomed Store', 36)] },
  { id: 'PV-2026-0033', name: 'DC-01 – Annual Rack & Server Audit', site: 'DC-01', scope: 'Full Audit', methods: ['RFID'], status: 'Completed', start: '2026-11-24', end: '2026-11-27', completedOn: '2026-11-27', owner: 'DC Operations', team: 'DC Ops shift B', notes: 'Fixed RFID readers per row plus handheld sweep.',
    zones: [z('Row-A', 180, 178, 1, 1, 0), z('Row-B', 176, 172, 2, 2, 1), z('Row-C', 160, 159, 0, 1, 0)] },
  { id: 'PV-2026-0032', name: 'HQ Floor 14 – AV & Meeting Room Verification', site: 'HQ', scope: 'Spot Check', methods: ['BLE', 'Manual'], status: 'Completed', start: '2026-11-14', end: '2026-11-16', completedOn: '2026-11-16', owner: 'Facilities Helpdesk', team: 'Faisal A.', notes: 'Missing projector raised as EXC-2026-0222.',
    zones: [z('Floor 14 › Meeting Rooms', 62, 58, 2, 2, 1), z('Floor 14 › Open Office', 110, 108, 1, 1, 0)] },
  { id: 'PV-2026-0037', name: 'Plant B – Annual Full Physical Audit', site: 'Plant B', scope: 'Full Audit', methods: ['RFID', 'Barcode'], status: 'Planned', start: '2026-12-15', end: '2026-12-19', completedOn: '', owner: 'Store Keeper – Plant B', team: 'Audit Team B (3 auditors)', notes: 'Supersedes cancelled tool-crib count PV-2026-0031.',
    zones: [z('Utility Store', 140), z('Maintenance Workshop', 88), z('Receiving Bay', 52), z('Tool Crib', 130)] },
  { id: 'PV-2026-0038', name: 'Airport – GSE Fleet Verification', site: 'Airport', scope: 'Cycle Count', methods: ['BLE', 'Manual'], status: 'Planned', start: '2026-12-18', end: '2026-12-18', completedOn: '', owner: 'Kabir S.', team: 'GSE Control', notes: 'Night shift – vehicles parked at yard.',
    zones: [z('GSE Yard Zone-A', 74), z('Apron Stands', 36), z('Hangar 2', 22)] },
  { id: 'PV-2026-0031', name: 'Plant B – Tool Crib Cycle Count', site: 'Plant B', scope: 'Cycle Count', methods: ['Barcode'], status: 'Cancelled', start: '2026-11-20', end: '2026-11-21', completedOn: '', owner: 'Store Keeper – Plant B', team: 'Meera I.', notes: 'Cancelled – superseded by annual audit PV-2026-0037.',
    zones: [z('Tool Crib', 130, 44)] }
];

const S = (key: string, campaignId: string, zone: string, assetId: string, assetName: string, expected: string, scanned: string, method: Method, by: string, at: string, result: Result, exc = ''): Scan =>
  ({ key, campaignId, zone, assetId, assetName, expected, scanned, method, by, at, result, exc });

const SCANS: Scan[] = [
  S('s01', 'PV-2026-0034', 'Warehouse A', 'AST-000123', 'CNC Spindle Motor', 'Plant A › Warehouse A › Bay 03', 'Plant A › Warehouse A › Bay 03', 'RFID', 'Sanjay P.', '2026-12-10T09:12', 'Found'),
  S('s02', 'PV-2026-0034', 'Warehouse A', 'AST-000187', 'Pallet Jack', 'Plant A › Warehouse A › Bay 01', 'Plant A › Warehouse B › Zone 03', 'RFID', 'Sanjay P.', '2026-12-10T09:20', 'Misplaced'),
  S('s03', 'PV-2026-0034', 'Warehouse A', 'AST-000245', 'Forklift Battery Charger', 'Plant A › Warehouse A › Charging Bay', '—', 'RFID', '—', '', 'Missing'),
  S('s04', 'PV-2026-0034', 'Warehouse A', 'AST-000311', 'Barcode Printer (Zebra ZT411)', 'Registered: Plant A › Shop Floor › Line-02', 'Plant A › Warehouse A › Bay 05', 'RFID', 'Vikram J.', '2026-12-10T09:34', 'Unexpected'),
  S('s05', 'PV-2026-0034', 'Warehouse B', 'AST-000402', 'Hydraulic Press Die Set', 'Plant A › Warehouse B › Zone 01', 'Plant A › Warehouse B › Zone 01', 'Barcode', 'Neha K.', '2026-12-10T10:02', 'Found'),
  S('s06', 'PV-2026-0034', 'Warehouse B', 'AST-000418', 'Welding Machine (MIG)', 'Plant A › Warehouse B › Zone 02', '—', 'Barcode', '—', '', 'Pending'),
  S('s07', 'PV-2026-0034', 'Warehouse B', 'AST-000420', 'Tool Trolley', 'Plant A › Warehouse B › Zone 04', 'Plant A › Assembly Station-S3', 'RFID', 'Neha K.', '2026-12-10T10:11', 'Misplaced'),
  S('s08', 'PV-2026-0034', 'Shop Floor › Line-01', 'AST-000512', 'Torque Wrench Set', 'Plant A › Shop Floor › Line-01 › Cell 2', '—', 'RFID', '—', '', 'Missing'),
  S('s09', 'PV-2026-0034', 'Shop Floor › Line-01', 'AST-000530', 'PLC Controller', 'Plant A › Shop Floor › Line-01 › Cell 3', 'Plant A › Shop Floor › Line-01 › Cell 3', 'Barcode', 'Vikram J.', '2026-12-09T15:40', 'Found'),
  S('s10', 'PV-2026-0034', 'Shop Floor › Line-01', 'AST-000548', 'Safety Light Curtain', 'Registered: Plant A › Maintenance Store', 'Plant A › Shop Floor › Line-01 › Cell 4', 'Manual', 'Vikram J.', '2026-12-09T16:05', 'Unexpected'),
  S('s11', 'PV-2026-0034', 'Assembly Station', 'AST-000601', 'Assembly Fixture A-12', 'Plant A › Assembly Station-S1', '—', 'RFID', '—', '', 'Pending'),
  S('s12', 'PV-2026-0035', 'Floor 16 › Workspaces', 'AST-001024', 'Laptop (Dell Latitude 7440)', 'HQ › Floor 16 › Workspace-1624', 'HQ › Floor 16 › Workspace-1624', 'Barcode', 'Priya S.', '2026-12-10T08:45', 'Found'),
  S('s13', 'PV-2026-0035', 'Floor 16 › Workspaces', 'AST-001031', 'Monitor 27" (Dell P2723)', 'HQ › Floor 16 › Workspace-1608', 'HQ › Floor 16 › Workspace-1612', 'Barcode', 'Priya S.', '2026-12-10T08:58', 'Misplaced'),
  S('s14', 'PV-2026-0035', 'Floor 16 › Workspaces', 'AST-001045', 'Docking Station (WD19)', 'HQ › Floor 16 › Workspace-1617', '—', 'Barcode', '—', '', 'Pending'),
  S('s15', 'PV-2026-0035', 'Floor 16 › Workspaces', 'AST-001052', 'Laptop (MacBook Pro 14)', 'HQ › Floor 16 › Workspace-1631', '—', 'Barcode', '—', '', 'Missing'),
  S('s16', 'PV-2026-0035', 'Floor 16 › IT Store', 'AST-001102', 'Network Switch (Cisco C9200)', 'HQ › Floor 16 › IT Store › Shelf B', 'HQ › Floor 16 › IT Store › Shelf B', 'Barcode', 'Rohan Desai', '2026-12-09T16:10', 'Found'),
  S('s17', 'PV-2026-0035', 'Floor 16 › IT Store', 'AST-001117', 'Monitor 24" (HP E24)', 'Registered: HQ › Floor 14 › Open Office', 'HQ › Floor 16 › IT Store › Shelf D', 'Barcode', 'Rohan Desai', '2026-12-09T16:22', 'Unexpected'),
  S('s18', 'PV-2026-0036', 'OT Block', 'AST-002210', 'Anaesthesia Workstation', 'Hospital › OT Block › OT-03', 'Hospital › OT Block › OT-03', 'BLE', 'Auto – GW-HS-03', '2026-12-10T07:55', 'Found'),
  S('s19', 'PV-2026-0036', 'OT Block', 'AST-002233', 'Infusion Pump', 'Hospital › OT Block › OT-02', 'Hospital › Ward 4B › Bed 12', 'BLE', 'Auto – GW-HS-05', '2026-12-10T08:02', 'Misplaced'),
  S('s20', 'PV-2026-0036', 'OT Block', 'AST-002241', 'Patient Monitor', 'Hospital › OT Block › Recovery', '—', 'BLE', '—', '', 'Missing'),
  S('s21', 'PV-2026-0036', 'Ward 4B', 'AST-002305', 'Defibrillator', 'Registered: Hospital › Emergency Dept', 'Hospital › Ward 4B › Nurse Station', 'BLE', 'Dr. Reem', '2026-12-10T09:15', 'Unexpected'),
  S('s22', 'PV-2026-0036', 'Ward 4B', 'AST-002318', 'Wheelchair (Transport)', 'Hospital › Ward 4B › Corridor', '—', 'BLE', '—', '', 'Pending'),
  S('s23', 'PV-2026-0033', 'Row-B', 'AST-003088', 'Server Rack R-12', 'DC-01 › Row-B › Rack-12', 'DC-01 › Row-B › Rack-12', 'RFID', 'DC Operations', '2026-11-25T11:20', 'Found'),
  S('s24', 'PV-2026-0033', 'Row-B', 'AST-003141', 'Blade Server (HPE BL460c)', 'DC-01 › Row-B › Rack-14 › U22', '—', 'RFID', '—', '', 'Missing', 'EXC-2026-0209'),
  S('s25', 'PV-2026-0032', 'Floor 14 › Meeting Rooms', 'AST-000310', 'Projector (Epson EB-L630)', 'HQ › Floor 14 › Meeting Room 1402', '—', 'BLE', '—', '', 'Missing', 'EXC-2026-0222'),
  S('s26', 'PV-2026-0032', 'Floor 14 › Meeting Rooms', 'AST-000356', 'Video Conference Bar', 'HQ › Floor 14 › Meeting Room 1405', 'HQ › Floor 14 › Meeting Room 1405', 'Manual', 'Faisal A.', '2026-11-15T10:40', 'Found')
];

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
  readonly owners = ['Faisal A.', 'IT Asset Desk', 'Biomedical Engineering', 'DC Operations', 'Facilities Helpdesk', 'Store Keeper – Plant B', 'Kabir S.'];
  readonly asOfLabel = fmt(AS_OF);
  /** Next exception number (sample data continues after EXC-2026-0231). */
  private excSeq = 232;

  readonly camps = signal<Campaign[]>(CAMPAIGNS.map((c) => ({ ...c, zones: c.zones.map((x) => ({ ...x })) })));
  readonly scans = signal<Scan[]>(SCANS.map((s) => ({ ...s })));

  siteF = signal(''); statusF = signal(''); methodF = signal(''); q = signal('');
  selectedId = signal(''); resultF = signal<Result | ''>(''); toast = signal('');
  /** Manual scan entry inside the drawer. */
  mAsset = signal(''); mZone = signal('');

  // ---- schedule / start dialog ----
  dlg = signal<'' | 'schedule' | 'start'>('');
  fName = signal(''); fSite = signal('Plant A'); fZones = signal<string[]>([]); fScope = signal<Scope>('Cycle Count');
  fMethods = signal<Method[]>(['Barcode']); fStart = signal(TODAY); fEnd = signal(TODAY); fOwner = signal('Faisal A.'); fNotes = signal('');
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
    if (!/^AST-\d{6}$/.test(id)) { this.flash('Enter an asset ID like AST-000123.'); return; }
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
    this.dlg.set(mode); this.fTried.set(false); this.fName.set(''); this.fSite.set('Plant A'); this.fZones.set([]);
    this.fScope.set('Cycle Count'); this.fMethods.set(['Barcode']); this.fStart.set(TODAY); this.fEnd.set(TODAY); this.fOwner.set('Faisal A.'); this.fNotes.set('');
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
