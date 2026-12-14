import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { RowMenu } from '../row-menu/row-menu';

type TStatus = 'Checked-Out' | 'Checked-In' | 'Overdue' | 'Quarantine';
type Tab = 'active' | 'all' | 'overdue' | 'due' | 'extensions' | 'history';
interface Tx {
  no: string; id: string; name: string; category: string; model: string; serial: string; location: string; owner: string; condition: string; warranty: string;
  to: string; purpose: string; out: string; expected: string; status: TStatus; dueToday?: boolean; by: string;
  issueLocation?: string; rv?: string; overdueDays?: number; notified?: boolean; escalatedTo?: string; extended?: boolean; returnedLate?: boolean; maintRequested?: boolean;
}
type ExtStatus = 'Pending' | 'Approved' | 'Rejected';
interface ExtReq { id: string; txNo: string; assetId: string; name: string; by: string; current: string; requested: string; reason: string; status: ExtStatus; }

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** Adds days to a 'DD Mon YYYY, hh:mm AM' string, keeping the time part. */
function addDays(s: string, n: number): string {
  const m = /^(\d{1,2}) (\w{3}) (\d{4})(.*)$/.exec(s);
  if (!m) return s;
  const d = new Date(+m[3], MONTHS.indexOf(m[2]), +m[1] + n);
  return `${String(d.getDate()).padStart(2, '0')} ${MONTHS[d.getMonth()]} ${d.getFullYear()}${m[4]}`;
}
const fmtDT = (v: string | Date) => new Date(v).toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });

@Component({
  selector: 'app-check-out-check-in',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './check-out-check-in.html',
  styleUrls: ['../mc-shared.css', './check-out-check-in.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class CheckOutCheckIn {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: check-outs made in it. */
  private readonly dateScope = inject(DateScopeService);

  /** Sample "today" is 18 Nov 2026. Due Today and Overdue are subsets of the active (not yet returned) transactions. */
  readonly txs = signal<Tx[]>([
    { no: 'CO-2026-0456', id: 'LT-00341', name: 'Laptop (ThinkPad T14)', category: 'IT Equipment', model: 'ThinkPad T14', serial: 'PF3S784522', location: 'HQ › IT Store', owner: 'IT Department', condition: 'Good', warranty: '15 Jan 2029', to: 'Rohan Desai', purpose: 'Site Visit / Project Work', out: '18 Nov 2026, 10:30 AM', expected: '20 Nov 2026, 06:00 PM', status: 'Checked-Out', by: 'Demo Admin', issueLocation: 'Site A – Client Location', rv: 'RV-2026-0145' },
    { no: 'CO-2026-0455', id: 'FL-00056', name: 'Forklift (H25D)', category: 'Material Handling', model: 'H25D', serial: 'FK88120', location: 'Plant A › Warehouse', owner: 'Operations Dept.', condition: 'Good', warranty: '01 Mar 2027', to: 'Neha K.', purpose: 'Warehouse Operations', out: '18 Nov 2026, 09:15 AM', expected: '25 Nov 2026, 06:00 PM', status: 'Checked-Out', by: 'Demo Admin', issueLocation: 'Site B – Warehouse' },
    { no: 'CO-2026-0454', id: 'PR-00218', name: 'Printer (HP M506)', category: 'Office Equipment', model: 'HP M506', serial: 'PR55012', location: 'HQ › Admin Area', owner: 'Admin Dept.', condition: 'Fair', warranty: '19 Jun 2026', to: 'Vikram J.', purpose: 'Event / Temporary Setup', out: '15 Nov 2026, 04:20 PM', expected: '17 Nov 2026, 06:00 PM', status: 'Overdue', by: 'Demo Admin', issueLocation: 'HQ – Floor 5', overdueDays: 1, notified: true, escalatedTo: 'Admin Supervisor (Fatima S.)' },
    { no: 'CO-2026-0453', id: 'MM-00567', name: 'Measurement Meter', category: 'Test & Measurement', model: 'Fluke 87V', serial: 'FL87V991', location: 'Plant B › Maintenance', owner: 'Maintenance Dept.', condition: 'Good', warranty: '04 May 2027', to: 'Meera I.', purpose: 'Calibration Activity', out: '17 Nov 2026, 02:10 PM', expected: '18 Nov 2026, 06:00 PM', status: 'Checked-Out', dueToday: true, by: 'Demo Admin', issueLocation: 'Site B – Warehouse' },
    { no: 'CO-2026-0452', id: 'TL-00127', name: 'Tool Kit (Heavy Duty)', category: 'Tools', model: '–', serial: 'TK00127', location: 'Plant A › Line-02', owner: 'Maintenance Dept.', condition: 'Good', warranty: '—', to: 'Sanjay P.', purpose: 'Maintenance Task', out: '16 Nov 2026, 11:05 AM', expected: '18 Nov 2026, 06:00 PM', status: 'Checked-Out', dueToday: true, by: 'Demo Admin', issueLocation: 'Site B – Warehouse' },
    { no: 'CO-2026-0451', id: 'DR-00412', name: 'Drill (DCD996)', category: 'Tools', model: 'DCD996', serial: 'DR44120', location: 'Plant B › Utility Room', owner: 'Utilities Dept.', condition: 'Good', warranty: '—', to: 'Kabir S.', purpose: 'Installation', out: '12 Nov 2026, 08:00 AM', expected: '14 Nov 2026, 05:00 PM', status: 'Checked-In', by: 'Demo Admin', issueLocation: 'HQ – Floor 5', extended: true },
    { no: 'CO-2026-0450', id: 'CM-00125', name: 'Camera (4K)', category: 'AV Equipment', model: 'Sony FX30', serial: 'SN4K2231', location: 'Plant A › AV Store', owner: 'Marketing', condition: 'Good', warranty: '30 Sep 2027', to: 'Rohan Desai', purpose: 'Event Coverage', out: '13 Nov 2026, 09:00 AM', expected: '15 Nov 2026, 06:00 PM', status: 'Overdue', by: 'Demo Admin', issueLocation: 'Site A – Client Location', rv: 'RV-2026-0131', overdueDays: 3, notified: true, escalatedTo: 'Marketing Supervisor (Layla H.)' },
    { no: 'CO-2026-0449', id: 'LT-00288', name: 'Laptop (Latitude 5440)', category: 'IT Equipment', model: 'Latitude 5440', serial: 'DL5440871', location: 'HQ › IT Store', owner: 'IT Department', condition: 'Damaged', warranty: '11 Aug 2028', to: 'Vikram J.', purpose: 'Training Session', out: '10 Nov 2026, 09:00 AM', expected: '12 Nov 2026, 05:00 PM', status: 'Quarantine', by: 'Demo Admin', issueLocation: 'HQ – Floor 5', maintRequested: true },
    { no: 'CO-2026-0448', id: 'TB-00410', name: 'Tablet (Galaxy Tab S9)', category: 'IT Equipment', model: 'Galaxy Tab S9', serial: 'GT9S00410', location: 'HQ › IT Store', owner: 'IT Department', condition: 'Good', warranty: '02 Feb 2028', to: 'Kabir S.', purpose: 'Site Survey', out: '09 Nov 2026, 10:00 AM', expected: '11 Nov 2026, 05:00 PM', status: 'Checked-In', by: 'Demo Admin', issueLocation: 'Site A – Client Location', returnedLate: true },
    { no: 'CO-2026-0447', id: 'CM-00098', name: 'Camera (DSLR)', category: 'AV Equipment', model: 'Canon EOS R7', serial: 'CN7R0098', location: 'Plant A › AV Store', owner: 'Marketing', condition: 'Good', warranty: '14 Mar 2028', to: 'Meera I.', purpose: 'Product Shoot', out: '18 Nov 2026, 08:00 AM', expected: '21 Nov 2026, 06:00 PM', status: 'Checked-Out', by: 'Demo Admin', issueLocation: 'HQ – Floor 5', rv: 'RV-2026-0149' }
  ]);

  readonly extensions = signal<ExtReq[]>([
    { id: 'EXT-2026-0012', txNo: 'CO-2026-0455', assetId: 'FL-00056', name: 'Forklift (H25D)', by: 'Neha K.', current: '25 Nov 2026, 06:00 PM', requested: '27 Nov 2026, 06:00 PM', reason: 'Warehouse stock-take extended', status: 'Pending' },
    { id: 'EXT-2026-0011', txNo: 'CO-2026-0454', assetId: 'PR-00218', name: 'Printer (HP M506)', by: 'Vikram J.', current: '17 Nov 2026, 06:00 PM', requested: '20 Nov 2026, 06:00 PM', reason: 'Event postponed by 3 days', status: 'Pending' },
    { id: 'EXT-2026-0010', txNo: 'CO-2026-0451', assetId: 'DR-00412', name: 'Drill (DCD996)', by: 'Kabir S.', current: '12 Nov 2026, 05:00 PM', requested: '14 Nov 2026, 05:00 PM', reason: 'Installation delayed', status: 'Approved' }
  ]);

  readonly categories = [...new Set(this.txs().map((t) => t.category))];
  readonly types = [...new Set(this.txs().map((t) => t.name))];
  readonly custodians = [...new Set(this.txs().map((t) => t.to))];
  readonly staff = ['Demo Admin', 'Ananya R.', 'Ananya R.'];
  readonly locationsList = ['Site A – Client Location', 'Site B – Warehouse', 'HQ – Floor 5'];
  readonly conditionsOut = ['Good', 'Fair', 'Poor'];
  readonly conditionsIn = ['Good', 'Fair', 'Damaged'];
  readonly reservations = ['RV-2026-0145', 'RV-2026-0146', 'RV-2026-0149'];

  d = signal({ category: '', type: '', custodian: '', status: '', range: '2026-11-01' });
  applied = signal({ category: '', type: '', custodian: '', status: '' });
  search = signal(''); tab = signal<Tab>('active'); pageSize = signal(5); page = signal(1); selectedNo = signal('CO-2026-0456'); toast = signal('');
  picked = signal<string[]>([]);
  private nextNo = 457;
  private nextExt = 13;

  // form – shared
  mode = signal<'out' | 'in'>('out');
  // check-out
  fScan = signal(''); fAsset = signal('DR-00412'); fWho = signal('Rohan Desai'); fBy = signal('Demo Admin'); fPurpose = signal('Site Visit / Project Work');
  fReturn = signal('2026-11-20T18:00'); fLoc = signal('Site A – Client Location'); fCondOut = signal('Good'); fRes = signal(''); fSigned = signal(false);
  fRemarks = signal('For on-site configuration and testing.');
  bulkIds = signal<string[]>([]);
  // check-in
  fRef = signal('CO-2026-0456'); fReturnedBy = signal('Rohan Desai'); fReceivedBy = signal('Demo Admin'); fActual = signal('2026-11-18T17:00');
  fRetLoc = signal('HQ – Floor 5'); fCondIn = signal('Good'); fDamage = signal(''); fMaint = signal(false); evidence = signal<string[]>([]);
  accessories = signal([
    { name: 'Charger / Power Adapter', ok: true }, { name: 'Carry Case / Bag', ok: true },
    { name: 'Cables & Connectors', ok: true }, { name: 'Asset Tag / Label intact', ok: true }
  ]);

  readonly siteTxs = computed(() => this.txs().filter((t) => (!siteIdOf(t.location) || this.siteScope.matches(t.location)) && this.dateScope.matches(t.out)));

  constructor() {
    effect(() => { this.siteScope.selected(); this.dateScope.value(); untracked(() => this.page.set(1)); });
  }

  isActive(t: Tx): boolean { return t.status === 'Checked-Out' || t.status === 'Overdue'; }
  isDue(t: Tx): boolean { return !!t.dueToday && t.status === 'Checked-Out'; }

  /** One dataset: Active = not yet returned; Due Today and Overdue are subsets of Active. */
  readonly counts = computed(() => {
    const l = this.siteTxs();
    const active = l.filter((t) => this.isActive(t));
    const overdue = active.filter((t) => t.status === 'Overdue').length, due = active.filter((t) => this.isDue(t)).length;
    return {
      total: l.length, active: active.length, overdue, due, onSchedule: active.length - overdue - due,
      checkedIn: l.filter((t) => t.status === 'Checked-In').length, quarantine: l.filter((t) => t.status === 'Quarantine').length,
      history: l.filter((t) => !this.isActive(t)).length, extPending: this.extensions().filter((e) => e.status === 'Pending').length
    };
  });
  readonly kpis = computed(() => {
    const c = this.counts(), l = this.siteTxs();
    const returned = l.filter((t) => !this.isActive(t));
    const onTime = returned.length ? (returned.filter((t) => !t.returnedLate).length / returned.length) * 100 : 100;
    return [
      { label: 'Total Transactions', value: String(c.total), tone: 'purple' }, { label: 'Checked-Out (Active)', value: String(c.active), tone: 'green' },
      { label: 'Checked-In', value: String(c.checkedIn), tone: 'blue' }, { label: 'Due Today', value: String(c.due), tone: 'amber' },
      { label: 'Overdue', value: String(c.overdue), tone: 'red' }, { label: 'Quarantine', value: String(c.quarantine), tone: 'lilac' },
      { label: 'On-time Return Rate', value: onTime.toFixed(1) + '%', tone: 'lilac' }
    ];
  });
  readonly filtered = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteTxs().filter((x) =>
      (t === 'all' || (t === 'active' && this.isActive(x)) || (t === 'overdue' && x.status === 'Overdue') || (t === 'due' && this.isDue(x)) || (t === 'history' && !this.isActive(x))) &&
      (!f.category || x.category === f.category) && (!f.type || x.name === f.type) && (!f.custodian || x.to === f.custodian) && (!f.status || x.status === f.status) &&
      (!q || [x.no, x.id, x.name, x.to].some((v) => v.toLowerCase().includes(q))));
  });
  readonly extRows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const nos = new Set(this.siteTxs().map((t) => t.no));
    return this.extensions().filter((e) => nos.has(e.txNo) && (!q || [e.id, e.txNo, e.assetId, e.name, e.by].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteTxs().find((t) => t.no === this.selectedNo()) ?? this.siteTxs()[0] ?? this.txs()[0]);
  /** Separate status dimensions for the selected asset. */
  readonly selDims = computed(() => {
    const t = this.sel(), active = this.isActive(t);
    return {
      custody: active ? `Temporary – ${t.to}` : `Permanent – ${t.owner}`,
      usage: active ? 'In Use' : 'Idle',
      reservation: t.rv ? (active ? `${t.rv} – In Use` : `${t.rv} – Completed`) : 'None',
      availability: active ? 'Unavailable (Checked-Out)' : t.status === 'Quarantine' ? 'Unavailable (Quarantine)' : 'Available',
      maintenance: t.maintRequested ? 'Request Raised' : 'None'
    };
  });
  readonly history = computed(() => {
    const t = this.sel(), returned = !this.isActive(t), quarantined = t.status === 'Quarantine';
    return [
      { title: 'Checked-Out', when: t.out, detail: `By: ${t.by} | To: ${t.to} | Expected Return: ${t.expected}`, done: true },
      { title: 'Extension (if any)', when: t.extended ? 'Approved' : '–', detail: '', done: !!t.extended },
      { title: 'Checked-In', when: returned ? t.expected : '–', detail: quarantined ? 'Condition check failed → Quarantine, maintenance requested' : '', done: returned },
      { title: 'Completed', when: t.status === 'Checked-In' ? 'Closed' : '–', detail: '', done: t.status === 'Checked-In' }
    ];
  });
  /** Assets that can be checked out (latest transaction returned and not quarantined). */
  readonly availableAssets = computed(() => {
    const latest = new Map<string, Tx>();
    for (const t of this.txs()) if (!latest.has(t.id)) latest.set(t.id, t);
    return [...latest.values()].filter((t) => t.status === 'Checked-In');
  });
  readonly activeTxs = computed(() => this.siteTxs().filter((t) => this.isActive(t)));
  readonly refTx = computed(() => this.txs().find((t) => t.no === this.fRef()));
  readonly allVisiblePicked = computed(() => this.visible().length > 0 && this.visible().every((t) => this.picked().includes(t.no)));
  readonly accOk = computed(() => this.accessories().every((a) => a.ok));
  readonly passesChecks = computed(() => this.fCondIn() !== 'Damaged' && !this.fDamage().trim() && !this.fMaint() && this.accOk());

  upd(k: 'category' | 'type' | 'custodian' | 'status' | 'range', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { const { range, ...f } = this.d(); this.applied.set(f); this.page.set(1); }
  reset(): void { this.d.set({ category: '', type: '', custodian: '', status: '', range: '2026-11-01' }); this.applied.set({ category: '', type: '', custodian: '', status: '' }); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  initials(n: string): string { return n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  statusClass(s: TStatus): string { return s === 'Checked-Out' ? 'ok' : s === 'Overdue' ? 'warn' : s === 'Quarantine' ? 'qt' : 'un'; }
  extClass(s: ExtStatus): string { return s === 'Pending' ? 'pend' : s === 'Approved' ? 'ok' : 'warn'; }
  pick(no: string): void {
    this.selectedNo.set(no);
    const t = this.txs().find((x) => x.no === no);
    if (!t) return;
    this.fWho.set(t.to); this.fPurpose.set(t.purpose);
    if (this.isActive(t)) this.setRef(no);
    else if (t.status === 'Checked-In') this.fAsset.set(t.id);
  }
  checkInRow(no: string): void { this.pick(no); this.mode.set('in'); }

  // ---- bulk selection ----
  togglePick(no: string): void { this.picked.update((l) => (l.includes(no) ? l.filter((x) => x !== no) : [...l, no])); }
  togglePickAll(): void {
    const nos = this.visible().map((t) => t.no);
    this.picked.update((l) => (this.allVisiblePicked() ? l.filter((x) => !nos.includes(x)) : [...new Set([...l, ...nos])]));
  }
  bulkCheckIn(): void {
    const sel = this.txs().filter((t) => this.picked().includes(t.no) && this.isActive(t));
    if (!sel.length) { this.flash('Select active (checked-out) transactions for bulk check-in.'); return; }
    const nos = sel.map((t) => t.no);
    this.txs.update((l) => l.map((t) => (nos.includes(t.no) ? { ...t, status: 'Checked-In' as const, dueToday: false, returnedLate: t.status === 'Overdue' } : t)));
    this.picked.set([]);
    this.flash(`${sel.length} asset(s) checked in (condition Good, accessories verified); availability restored.`);
  }
  bulkCheckOut(): void {
    const avail = new Set(this.availableAssets().map((t) => t.id));
    const ids = [...new Set(this.txs().filter((t) => this.picked().includes(t.no) && avail.has(t.id)).map((t) => t.id))];
    if (!ids.length) { this.flash('Select returned / available assets for bulk check-out.'); return; }
    this.bulkIds.set(ids); this.mode.set('out'); this.picked.set([]);
    this.flash(`${ids.length} asset(s) loaded into the check-out form.`);
  }
  clearBulk(): void { this.bulkIds.set([]); }

  // ---- scanning ----
  scan(): void {
    const v = this.fScan().trim().toUpperCase();
    if (!v) { this.flash('Scan the QR / barcode tag or type the Asset ID.'); return; }
    const t = this.txs().find((x) => x.id.toUpperCase() === v || x.serial.toUpperCase() === v);
    if (!t) { this.flash(`No asset found for tag "${v}".`); return; }
    const avail = this.availableAssets().some((a) => a.id === t.id);
    if (avail) { this.fAsset.set(t.id); this.mode.set('out'); this.flash(`Tag scanned: ${t.id} – ready for check-out.`); }
    else if (this.isActive(t)) { this.setRef(t.no); this.mode.set('in'); this.flash(`Tag scanned: ${t.id} is checked out – switched to check-in.`); }
    else this.flash(`${t.id} is in quarantine and cannot be checked out.`);
  }

  // ---- check-in helpers ----
  setRef(no: string, select = true): void {
    this.fRef.set(no);
    const t = this.txs().find((x) => x.no === no);
    if (t) { this.fReturnedBy.set(t.to); if (select) this.selectedNo.set(no); }
  }
  setCondIn(v: string): void { this.fCondIn.set(v); if (v === 'Damaged') this.fMaint.set(true); }
  toggleAcc(i: number): void { this.accessories.update((l) => l.map((a, x) => (x === i ? { ...a, ok: !a.ok } : a))); }
  addEvidence(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    if (!input.files) return;
    const names = Array.from(input.files).map((f) => f.name);
    this.evidence.update((l) => [...l, ...names]);
    input.value = '';
  }
  removeEvidence(i: number): void { this.evidence.update((l) => l.filter((_, x) => x !== i)); }

  // ---- extensions ----
  requestExtension(no: string): void {
    const t = this.txs().find((x) => x.no === no);
    if (!t || !this.isActive(t)) return;
    if (this.extensions().some((e) => e.txNo === no && e.status === 'Pending')) { this.flash(`An extension for ${no} is already pending.`); return; }
    const id = 'EXT-2026-' + String(this.nextExt++).padStart(4, '0');
    this.extensions.update((l) => [{ id, txNo: no, assetId: t.id, name: t.name, by: t.to, current: t.expected, requested: addDays(t.expected, 2), reason: 'Additional time required', status: 'Pending' }, ...l]);
    this.flash(`Extension ${id} requested for ${t.id} (+2 days).`);
  }
  decideExt(id: string, status: 'Approved' | 'Rejected'): void {
    const e = this.extensions().find((x) => x.id === id);
    if (!e || e.status !== 'Pending') return;
    this.extensions.update((l) => l.map((x) => (x.id === id ? { ...x, status } : x)));
    if (status === 'Approved') {
      this.txs.update((l) => l.map((t) => (t.no === e.txNo && this.isActive(t)
        ? { ...t, expected: e.requested, status: 'Checked-Out' as const, dueToday: false, overdueDays: undefined, escalatedTo: undefined, extended: true }
        : t)));
    }
    this.flash(`${id} ${status.toLowerCase()}${status === 'Approved' ? ` – ${e.assetId} now due ${e.requested}` : ''}.`);
  }
  escalate(no: string): void {
    const t = this.txs().find((x) => x.no === no);
    if (!t) return;
    this.txs.update((l) => l.map((x) => (x.no === no ? { ...x, escalatedTo: `${t.owner} Supervisor`, notified: true } : x)));
    this.flash(`${no} escalated to ${t.owner} supervisor.`);
  }

  cancel(): void { this.fPurpose.set(''); this.fRemarks.set(''); this.bulkIds.set([]); this.fSigned.set(false); this.fDamage.set(''); this.evidence.set([]); }
  submit(): void {
    if (this.mode() === 'in') { this.submitIn(); return; }
    const who = this.fWho().trim();
    if (!who || !this.fPurpose().trim()) { this.flash('Fill custodian and purpose.'); return; }
    if (!this.fSigned()) { this.flash('Receiver signature is required for check-out.'); return; }
    const ids = this.bulkIds().length ? this.bulkIds() : [this.fAsset()];
    const avail = new Set(this.availableAssets().map((t) => t.id));
    const blocked = ids.find((id) => !avail.has(id));
    if (blocked) { this.flash(`${blocked} is not available (already checked out or in quarantine).`); return; }
    const when = fmtDT(new Date());
    const expected = fmtDT(this.fReturn());
    const created: Tx[] = ids.map((id) => {
      const base = this.txs().find((t) => t.id === id) ?? this.txs()[0];
      const no = 'CO-2026-' + String(this.nextNo++).padStart(4, '0');
      return { ...base, no, id, to: who, by: this.fBy(), purpose: this.fPurpose(), out: when, expected, status: 'Checked-Out' as const, dueToday: false,
        condition: this.fCondOut(), issueLocation: this.fLoc(), rv: this.fRes() || undefined, overdueDays: undefined, notified: false, escalatedTo: undefined, extended: false, returnedLate: false, maintRequested: false };
    });
    this.txs.update((l) => [...created, ...l]);
    this.selectedNo.set(created[0].no);
    this.bulkIds.set([]); this.fSigned.set(false);
    this.flash(`${ids.join(', ')} checked out to ${who} – temporary custody set, asset(s) marked unavailable${this.fRes() ? `, ${this.fRes()} → In Use` : ''}.`);
  }
  private submitIn(): void {
    const t = this.refTx();
    if (!t || !this.isActive(t)) { this.flash('Select an active Check-Out Reference.'); return; }
    if (!this.fReturnedBy().trim() || !this.fReceivedBy().trim()) { this.flash('Fill Returned By and Received By.'); return; }
    const pass = this.passesChecks();
    const late = t.status === 'Overdue';
    this.txs.update((l) => l.map((x) => (x.no === t.no
      ? { ...x, status: pass ? 'Checked-In' as const : 'Quarantine' as const, condition: this.fCondIn(), dueToday: false, returnedLate: late, maintRequested: this.fMaint() }
      : x)));
    this.selectedNo.set(t.no);
    if (pass) this.flash(`${t.id} checked in – condition checks passed, availability restored.`);
    else this.flash(`${t.id} returned to Quarantine – availability not restored${this.fMaint() ? '; maintenance request raised' : ''}${this.accOk() ? '' : '; accessories missing'}.`);
    this.fDamage.set(''); this.evidence.set([]); this.fMaint.set(false); this.fCondIn.set('Good');
    this.accessories.update((l) => l.map((a) => ({ ...a, ok: true })));
    const next = this.activeTxs()[0];
    if (next) this.setRef(next.no, false);
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
