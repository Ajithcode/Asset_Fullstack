import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellStamp, shellAssetFacts, shellMovableTags } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';

type MType = 'Transfer' | 'Relocation' | 'Deployment' | 'Return';
type DStatus = 'Ready for Dispatch' | 'Partially Dispatched' | 'Dispatched' | 'In Transit' | 'Delayed' | 'Received' | 'Exception';
type Tab = 'transit' | 'received' | 'exception' | 'all';
type Pane = 'tracking' | 'assets' | 'docs' | 'log';
type ScanMethod = 'Barcode' | 'QR' | 'RFID';
type Cond = 'Good' | 'Fair' | 'Damaged';
interface Dis {
  req: string; dis: string; type: MType; qty: number; from: string; to: string; out: string; carrier: string; eta: string; status: DStatus;
  priority: string; driver: string; where: string; speed: number; dist: number; log: string[];
  /** Assets already dispatched (partial dispatch when < qty). */
  sent: number;
  /** Last position fix: when and from which source. */
  ping: string; src: string;
  /** Route / geofence alert on this movement. */
  flag?: string;
}
interface Scan { id: string; name: string; method: ScanMethod; cond: Cond; note: string; at: string; }
interface Alert { id: string; asset: string; where: string; when: string; how: string; text: string; }
interface GatePass { no: string; req: string; kind: 'Returnable' | 'Non-Returnable'; issued: string; validTo: string; vehicle: string; driver: string; from: string; to: string; by: string; assets: string[]; returnBy: string; }

const MOVABLE = mockOnly(() => shellMovableTags(), [] as string[]);
const TRANSIT: DStatus[] = ['Ready for Dispatch', 'Partially Dispatched', 'Dispatched', 'In Transit', 'Delayed'];

@Component({
  selector: 'app-dispatch-transit',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './dispatch-transit.html',
  styleUrls: ['../mc-shared.css', './dispatch-transit.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class DispatchTransit {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: dispatches sent out in it. */
  private readonly dateScope = inject(DateScopeService);

  readonly rows = signal<Dis[]>(mockOnly(() => shellDates<Dis[]>([
    { req: 'MR-2026-0118', dis: 'DIS-000456', type: 'Transfer', qty: 5, from: 'Riverside Plant › Store', to: 'Riverside Plant › Zone B', out: '18 Nov 2026, 10:45 AM', carrier: 'Fleet Van 01', eta: '18 Nov, 01:30 PM', status: 'In Transit', priority: 'Normal', driver: 'Vikram Joshi | +91 98200 10137', where: 'E311, Sample City', speed: 62, dist: 14.8, log: ['Request approved – Rohan Desai', 'Dispatched – Operations Head', 'In transit – E311, Sample City'], sent: 5, ping: '18 Nov 2026, 11:58 AM (2 min ago)', src: 'GPS (vehicle tracker)' },
    { req: 'MR-2026-0117', dis: 'DIS-000455', type: 'Relocation', qty: 12, from: 'Tech Park Office › Floor 1', to: 'Tech Park Office › Floor 1', out: '18 Nov 2026, 09:20 AM', carrier: 'Northwind Equipment Co.', eta: '18 Nov, 02:00 PM', status: 'In Transit', priority: 'High', driver: 'Rohan Desai | +91 98200 10274', where: 'Tech Park Office › Lift Lobby', speed: 12, dist: 0.2, log: ['Dispatched', 'In transit'], sent: 12, ping: '18 Nov 2026, 11:52 AM (8 min ago)', src: 'BLE gateway – Lift Lobby' },
    { req: 'MR-2026-0116', dis: 'DIS-000454', type: 'Deployment', qty: 3, from: 'Central Warehouse › Store', to: 'Central Warehouse › Store', out: '17 Nov 2026, 04:30 PM', carrier: 'Fleet Van 02', eta: '18 Nov, 11:00 AM', status: 'Dispatched', priority: 'Normal', driver: 'Vikram Joshi | +91 98200 10411', where: 'Central Warehouse › Store', speed: 0, dist: 28.4, log: ['Dispatched'], sent: 3, ping: '17 Nov 2026, 04:31 PM', src: 'RFID gate reader – Store exit' },
    { req: 'MR-2026-0115', dis: 'DIS-000453', type: 'Transfer', qty: 8, from: 'Central Warehouse › Zone A', to: 'Central Warehouse › Zone C', out: '17 Nov 2026, 02:10 PM', carrier: 'Fleet Van 03', eta: '18 Nov, 10:30 AM', status: 'Delayed', priority: 'Normal', driver: 'Aarav Mehta | +91 98200 10548', where: 'Central Warehouse › Store', speed: 0, dist: 1.1, log: ['Dispatched', 'Delayed – gate queue'], sent: 8, ping: '18 Nov 2026, 10:05 AM (1h 55m ago)', src: 'GPS (vehicle tracker)', flag: 'Vehicle stopped outside approved route for 45 min' },
    { req: 'MR-2026-0114', dis: 'DIS-000452', type: 'Return', qty: 1, from: 'Central Warehouse › Zone D', to: 'Riverside Plant › Store', out: '16 Nov 2026, 11:15 AM', carrier: 'Northwind Equipment Co.', eta: '17 Nov, 04:00 PM', status: 'In Transit', priority: 'Low', driver: 'Northwind Equipment Co. | +91 98200 10685', where: 'NH48', speed: 48, dist: 6.4, log: ['Dispatched', 'In transit'], sent: 1, ping: '18 Nov 2026, 11:40 AM (20 min ago)', src: 'Courier API' },
    { req: 'MR-2026-0111', dis: 'DIS-000457', type: 'Relocation', qty: 4, from: 'Tech Park Office › Floor 2', to: 'Tech Park Office › Floor 1', out: '18 Nov 2026, 08:30 AM', carrier: 'Fleet Van 04', eta: '18 Nov, 03:00 PM', status: 'Ready for Dispatch', priority: 'High', driver: 'Rohan Desai | +91 98200 10822', where: 'Tech Park Office › Floor 2', speed: 0, dist: 0.3, log: ['Request approved – Demo Admin', 'Ready for dispatch'], sent: 0, ping: '—', src: '—' }
  ], '2026-11-18'), []));
  readonly kpis = computed(() => {
    const l = this.siteRows();
    const n = (st: DStatus) => l.filter((r) => r.status === st).length;
    const todayTxt = shellStamp(0).slice(0, 11);
    return [
      { label: 'Dispatched (Today)', value: String(l.filter((r) => r.out.startsWith(todayTxt)).length), tone: 'purple' }, { label: 'In Transit', value: String(n('In Transit')), tone: 'green' },
      { label: 'Expected (This Week)', value: String(l.filter((r) => TRANSIT.includes(r.status)).length), tone: 'blue' },
      { label: 'Delayed', value: String(n('Delayed')), tone: 'amber' }, { label: 'Exception', value: String(n('Exception')), tone: 'red' }, { label: 'Completed', value: String(n('Received')), tone: 'lilac' }
    ];
  });
  readonly requests = this.rows().map((r) => r.req);
  readonly locs = [...new Set(this.rows().flatMap((r) => [r.from, r.to]))];
  readonly statuses: DStatus[] = ['Ready for Dispatch', 'Partially Dispatched', 'Dispatched', 'In Transit', 'Delayed', 'Received', 'Exception'];
  readonly methods: ScanMethod[] = ['Barcode', 'QR', 'RFID'];
  readonly conds: Cond[] = ['Good', 'Fair', 'Damaged'];

  d = signal({ req: '', type: '', status: '', from: '', to: '' });
  applied = signal({ req: '', type: '', status: '', from: '', to: '' });
  tab = signal<Tab>('transit'); pane = signal<Pane>('tracking'); search = signal(''); pageSize = signal(5); page = signal(1); selectedReq = signal('MR-2026-0118'); toast = signal('');

  /** Dispatch execution: scan method, input, scans per request and the condition checklist. */
  method = signal<ScanMethod>('Barcode'); code = signal('');
  scans = signal<Record<string, Scan[]>>({});
  checks = signal({ physical: false, accessories: false, photos: false });
  /** Unauthorized movement detections (RFID gate / geofence / scan of an asset not on an approved request). */
  alerts = signal<Alert[]>(mockOnly(() => shellDates<Alert[]>([
    { id: 'UA-0012', asset: 'AST-0012 · Electric Forklift 2 Ton', where: 'Central Warehouse › Store (exit)', when: '18 Nov 2026, 09:12 AM', how: 'RFID gate reader', text: 'Asset left site with no approved movement request.' }
  ], '2026-11-18'), []));
  gatePasses = signal<Record<string, GatePass>>({});
  gpOpen = signal<string | null>(null);

  /** Records in the header site: either end names it (records naming no known site stay visible). */
  readonly siteRows = computed(() => this.rows().filter((r) => { if (!this.dateScope.matches(r.out)) return false; const ends = [r.from, r.to].filter((t) => siteIdOf(t)); return !ends.length || ends.some((t) => this.siteScope.matches(t)); }));

  constructor() {
    effect(() => { this.siteScope.selected(); this.dateScope.value(); untracked(() => this.page.set(1)); });
  }

  readonly counts = computed(() => ({ transit: this.siteRows().filter((r) => TRANSIT.includes(r.status)).length }));
  readonly filtered = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteRows().filter((r) =>
      (t === 'all' || (t === 'transit' && TRANSIT.includes(r.status)) || (t === 'received' && r.status === 'Received') || (t === 'exception' && (r.status === 'Exception' || !!r.flag))) &&
      (!f.req || r.req === f.req) && (!f.type || r.type === f.type) && (!f.status || r.status === f.status) && (!f.from || r.from === f.from) && (!f.to || r.to === f.to) &&
      (!q || [r.req, r.dis, r.carrier].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((r) => r.req === this.selectedReq()) ?? this.siteRows()[0] ?? this.rows()[0]);
  readonly progress = computed(() => {
    const r = this.sel(), s = r.status, rank = s === 'Ready for Dispatch' ? 0 : s === 'Dispatched' || s === 'Partially Dispatched' ? 1 : s === 'Received' ? 3 : 2;
    return [
      { t: 'Request Approved', n: r.log[0] ?? '', done: true },
      { t: s === 'Partially Dispatched' ? `Partially Dispatched (${r.sent}/${r.qty})` : 'Dispatched', n: rank >= 1 ? `${r.out} – Operations Head` : 'Pending – scan assets to dispatch', done: rank >= 1 },
      { t: s === 'Delayed' ? 'Delayed' : 'In Transit', n: rank >= 2 ? `Current Location: ${r.where}` : 'Pending', done: rank >= 2, cur: rank === 2 },
      { t: 'Received', n: rank === 3 ? 'Completed' : 'Pending', done: rank === 3 }
    ];
  });

  /** Assets on the approved request (sample IDs). */
  readonly expected = computed(() => Array.from({ length: this.sel().qty }, (_, i) => ({ id: MOVABLE[i % MOVABLE.length], name: shellAssetFacts(MOVABLE[i % MOVABLE.length]).name, sent: i < this.sel().sent })));
  readonly selScans = computed(() => this.scans()[this.sel().req] ?? []);
  /** Scanned, not damaged and not already dispatched: what "Confirm Dispatch" will send. */
  readonly dispatchable = computed(() => this.selScans().filter((s) => s.cond !== 'Damaged'));
  readonly remaining = computed(() => this.sel().qty - this.sel().sent);
  readonly canScan = computed(() => this.remaining() > 0 && ['Ready for Dispatch', 'Partially Dispatched'].includes(this.sel().status));
  readonly checksDone = computed(() => { const c = this.checks(); return c.physical && c.accessories && c.photos; });
  readonly gp = computed(() => { const k = this.gpOpen(); return k ? this.gatePasses()[k] ?? null : null; });
  /** QR placeholder: 25×25 module grid derived from the gate pass no., with the three finder squares. */
  readonly qrCells = computed(() => {
    const g = this.gp();
    if (!g) return [] as { x: number; y: number }[];
    const n = 25, out: { x: number; y: number }[] = [];
    let h = 0;
    for (const ch of g.no + g.req) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    const finder = (x: number, y: number) => [[0, 0], [n - 7, 0], [0, n - 7]].some(([fx, fy]) => x >= fx && x < fx + 7 && y >= fy && y < fy + 7);
    const finderOn = (x: number, y: number) => { for (const [fx, fy] of [[0, 0], [n - 7, 0], [0, n - 7]]) { const dx = x - fx, dy = y - fy; if (dx >= 0 && dx < 7 && dy >= 0 && dy < 7) return dx === 0 || dx === 6 || dy === 0 || dy === 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4); } return false; };
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
      if (finder(x, y)) { if (finderOn(x, y)) out.push({ x, y }); continue; }
      h = (h * 1103515245 + 12345) >>> 0;
      if ((h >>> 16) & 1) out.push({ x, y });
    }
    return out;
  });
  readonly qrPath = computed(() => this.qrCells().map((c) => `M${c.x} ${c.y}h1v1h-1z`).join(''));

  upd(k: 'req' | 'type' | 'status' | 'from' | 'to', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); }
  reset(): void { const e = { req: '', type: '', status: '', from: '', to: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  statusClass(s: DStatus): string { return { 'Ready for Dispatch': 'rd', 'Partially Dispatched': 'pt', Dispatched: 'ds', 'In Transit': 'ip', Delayed: 'pa', Received: 'ap', Exception: 'rj' }[s]; }
  advanceLabel(): string { const s = this.sel().status; return s === 'Ready for Dispatch' || s === 'Partially Dispatched' ? 'Dispatch via scan' : s === 'Dispatched' ? 'Mark In Transit' : 'Mark Received'; }
  canAdvance(): boolean { return ['Dispatched', 'In Transit', 'Delayed'].includes(this.sel().status); }
  advance(): void {
    const r = this.sel(), next: DStatus = r.status === 'Dispatched' ? 'In Transit' : 'Received';
    if (!this.canAdvance()) return;
    this.rows.update((l) => l.map((x) => (x.req === r.req ? { ...x, status: next, where: next === 'Received' ? x.to : x.where, dist: next === 'Received' ? 0 : x.dist, speed: 0, log: [...x.log, next] } : x)));
    this.flash(`${r.dis} marked ${next}.`);
  }
  dispatchNew(): void {
    const n = this.rows().length, now = this.now();
    const base = this.rows()[0];
    this.rows.update((l) => [{ ...base, req: `MR-2026-${String(119 + n).padStart(4, '0')}`, dis: `DIS-${String(457 + n).padStart(6, '0')}`, out: now, status: 'Dispatched' as const, speed: 0, log: ['Dispatched'], flag: undefined, sent: base.qty }, ...l]);
    this.selectedReq.set(this.rows()[0].req); this.flash('New movement dispatched.');
  }

  /** Scan an asset tag; an asset not on the approved request raises an unauthorized-movement alert. */
  scan(raw?: string): void {
    const r = this.sel(), id = (raw ?? this.code()).trim().toUpperCase();
    if (!id) return;
    this.code.set('');
    if (!this.canScan()) { this.flash(`${r.req} has nothing left to dispatch.`); return; }
    const item = this.expected().find((a) => a.id === id);
    if (!item) {
      this.alerts.update((l) => [{ id: 'UA-' + String(13 + l.length).padStart(4, '0'), asset: id, where: r.from, when: this.now(), how: `${this.method()} scan at dispatch`, text: `Not on approved request ${r.req} – blocked from dispatch.` }, ...l]);
      this.flash(`⚠ ${id} is not on ${r.req}: unauthorized movement flagged.`);
      return;
    }
    if (item.sent) { this.flash(`${id} was already dispatched.`); return; }
    if (this.selScans().some((s) => s.id === id)) { this.flash(`${id} already scanned.`); return; }
    this.scans.update((m) => ({ ...m, [r.req]: [...(m[r.req] ?? []), { id, name: item.name, method: this.method(), cond: 'Good', note: '', at: this.now() }] }));
  }
  /** Demo helper: scan the next asset that is still to be dispatched. */
  scanNext(): void {
    const next = this.expected().find((a) => !a.sent && !this.selScans().some((s) => s.id === a.id));
    if (next) this.scan(next.id); else this.flash('All remaining assets are scanned.');
  }
  setCond(id: string, cond: Cond): void { this.patchScan(id, { cond }); }
  setNote(id: string, note: string): void { this.patchScan(id, { note }); }
  removeScan(id: string): void { const k = this.sel().req; this.scans.update((m) => ({ ...m, [k]: (m[k] ?? []).filter((s) => s.id !== id) })); }
  setCheck(k: 'physical' | 'accessories' | 'photos', v: boolean): void { this.checks.update((c) => ({ ...c, [k]: v })); }

  /** Dispatch the scanned (non-damaged) assets; fewer than remaining = partial dispatch. */
  confirmDispatch(): void {
    const r = this.sel(), go = this.dispatchable();
    if (!go.length) { this.flash('Scan at least one asset in acceptable condition.'); return; }
    if (!this.checksDone()) { this.flash('Complete the condition verification checklist first.'); return; }
    const sent = r.sent + go.length, full = sent >= r.qty, now = this.now();
    const damaged = this.selScans().filter((s) => s.cond === 'Damaged').map((s) => s.id);
    const status: DStatus = full ? 'Dispatched' : 'Partially Dispatched';
    const line = `${full ? 'Dispatched' : 'Partially dispatched'} ${go.length} asset(s) (${sent}/${r.qty}) via ${go[0].method} scan` + (damaged.length ? ` – held back as damaged: ${damaged.join(', ')}` : '');
    this.rows.update((l) => l.map((x) => (x.req === r.req ? { ...x, sent, status, out: x.sent ? x.out : now, ping: now, src: 'Dispatch scan', log: [...x.log, line] } : x)));
    this.scans.update((m) => ({ ...m, [r.req]: [] }));
    this.checks.set({ physical: false, accessories: false, photos: false });
    this.makeGatePass(r.req, go.map((s) => s.id), now);
    this.flash(`${r.dis}: ${line}. Gate pass generated.`);
  }
  /** Generate (or open) the gate pass for the selected movement. */
  openGatePass(): void {
    const r = this.sel();
    if (!this.gatePasses()[r.req]) {
      if (!r.sent) { this.flash('Dispatch at least one asset before generating a gate pass.'); return; }
      this.makeGatePass(r.req, this.expected().filter((a) => a.sent).map((a) => a.id), r.out);
    }
    this.gpOpen.set(r.req);
  }
  setGpKind(kind: 'Returnable' | 'Non-Returnable'): void {
    const k = this.gpOpen();
    if (k) this.gatePasses.update((m) => ({ ...m, [k]: { ...m[k], kind, returnBy: kind === 'Returnable' ? (m[k].returnBy !== '—' ? m[k].returnBy : shellDateText('28 Feb 2027', '2026-11-18')) : '—' } }));
  }
  printGatePass(): void { const g = this.gp(); if (g) this.flash(`Sending ${g.no} to printer…`); }

  private makeGatePass(req: string, assets: string[], issued: string): void {
    const r = this.rows().find((x) => x.req === req);
    if (!r) return;
    const prev = this.gatePasses()[req];
    // Deployments (and moves to another site) are expected back: returnable pass by default.
    const kind: GatePass['kind'] = r.type === 'Deployment' || (r.type === 'Relocation' && r.from.split(' ›')[0] !== r.to.split(' ›')[0]) ? 'Returnable' : 'Non-Returnable';
    const g: GatePass = {
      no: 'GP-2026-' + r.dis.slice(-4), req, kind: prev?.kind ?? kind, issued, validTo: issued.split(',')[0] + ', 11:59 PM',
      vehicle: r.carrier, driver: r.driver, from: r.from, to: r.to, by: 'Operations Head', assets: [...new Set([...(prev?.assets ?? []), ...assets])], returnBy: (prev?.kind ?? kind) === 'Returnable' ? '28 Feb 2027' : '—'
    };
    this.gatePasses.update((m) => ({ ...m, [req]: g }));
  }
  private patchScan(id: string, p: Partial<Scan>): void { const k = this.sel().req; this.scans.update((m) => ({ ...m, [k]: (m[k] ?? []).map((s) => (s.id === id ? { ...s, ...p } : s)) })); }
  private now(): string { return new Date().toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
}
