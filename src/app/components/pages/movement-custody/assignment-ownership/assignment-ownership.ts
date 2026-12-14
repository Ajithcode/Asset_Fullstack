import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf } from 'shared-ui';

type AsgStatus = 'Assigned' | 'Unassigned' | 'Pending';
type AsgType = 'User' | 'Department' | 'Location';
type Ownership = 'Owned' | 'Leased' | 'Rented';
type Acceptance = 'Accepted' | 'Pending' | '—';
type Tab = 'assigned' | 'unassigned' | 'ownership' | 'reassign' | 'pending' | 'history';
type HistTab = 'assignment' | 'ownership';

interface HistoryItem { title: string; when: string; detail: string; }
interface AssetRow {
  id: string;
  name: string;
  category: string;
  model: string;
  /** Legal owner of the asset (company / lessor / rental company) — never a department. */
  legalOwner: string;
  ownership: Ownership;
  /** Assignment target — three distinct fields; `type` says which one is the primary target. */
  dept: string;
  person: string;
  asgLocation: string;
  type: AsgType | '—';
  costCenter: string;
  date: string;      // assignment start
  endDate: string;   // assignment end
  reason: string;
  prevAssignee: string;
  acceptance: Acceptance;
  /** Who physically holds the asset right now (custody) — independent of owner and assignment. */
  custodian: string;
  location: string;  // current physical location
  status: AsgStatus;
  acquired: string;
  cost: string;
  warranty: string;
  contract: string;
  history: HistoryItem[];      // assignment history
  ownHistory: HistoryItem[];   // ownership change history
}
interface HistRow { id: string; name: string; kind: 'Assignment' | 'Ownership'; title: string; when: string; detail: string; }

const h = (title: string, when: string, detail: string): HistoryItem => ({ title, when, detail });
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** Parses '10 Oct 2026' or '10 Oct 2026, 09:30 AM' to epoch ms (0 when unparseable). */
const toTime = (s: string): number => {
  const m = /(\d{1,2}) (\w{3}) (\d{4})(?:,? (\d{1,2}):(\d{2}) ?(AM|PM))?/.exec(s);
  if (!m) return 0;
  const hr = m[4] ? (+m[4] % 12) + (m[6] === 'PM' ? 12 : 0) : 0;
  return new Date(+m[3], MONTHS.indexOf(m[2]), +m[1], hr, m[5] ? +m[5] : 0).getTime();
};
const fmt =(v: string | number): string => new Date(v).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });

@Component({
  selector: 'app-assignment-ownership',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './assignment-ownership.html',
  styleUrls: ['./assignment-ownership.css', '../mc-shared.css']
})
export class AssignmentOwnership {
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly assets = signal<AssetRow[]>([
    { id: 'CNC-00123', name: 'CNC Machine', category: 'Production Equipment', model: 'VF-3SS', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: 'Manufacturing Dept.', person: 'Rohan Desai', asgLocation: 'Plant A › Line-02', type: 'User', costCenter: 'CC-1102 Production', date: '10 Oct 2026', endDate: '—', reason: 'Production operations', prevAssignee: 'Manufacturing Dept.', acceptance: 'Accepted', custodian: 'Sanjay P.', location: 'Plant A › Line-02', status: 'Assigned', acquired: '15 Jan 2024', cost: 'INR 450,000', warranty: '14 Jan 2029', contract: 'PO-2024-0156',
      history: [h('Assigned to Rohan Desai', '10 Oct 2026, 09:30 AM', 'Location: Plant A › Line-02'), h('Reassigned to Manufacturing Dept.', '05 Jun 2026, 02:15 PM', 'Location: Plant A'), h('Assigned to Sanjay P.', '20 Jan 2025, 11:20 AM', 'Location: Plant A › Line-01')],
      ownHistory: [h('Owned by Demo Manufacturing Co.', '15 Jan 2024, 10:00 AM', 'Purchased | PO-2024-0156')] },
    { id: 'FL-00056', name: 'Forklift', category: 'Material Handling', model: 'H25D', legalOwner: 'Apex Leasing Co.', ownership: 'Leased', dept: 'Operations Dept.', person: 'Neha K.', asgLocation: 'Plant A › Warehouse', type: 'User', costCenter: 'CC-2040 Warehouse Ops', date: '08 Oct 2026', endDate: '01 Mar 2027', reason: 'Warehouse loading', prevAssignee: '—', acceptance: 'Accepted', custodian: 'Neha K.', location: 'Plant A › Warehouse', status: 'Assigned', acquired: '02 Mar 2023', cost: 'INR 120,000', warranty: '01 Mar 2027', contract: 'LS-2023-0044',
      history: [h('Assigned to Neha K.', '08 Oct 2026, 10:00 AM', 'Location: Plant A › Warehouse')],
      ownHistory: [h('Lease renewed with Apex Leasing Co.', '01 Mar 2025, 09:00 AM', 'Lease LS-2023-0044 extended to 01 Mar 2027'), h('Leased from Apex Leasing Co.', '02 Mar 2023, 09:00 AM', 'Ownership: Leased')] },
    { id: 'LT-00341', name: 'Laptop', category: 'IT Equipment', model: 'ThinkPad T14', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: 'IT Dept.', person: 'Vikram J.', asgLocation: 'HQ › Floor 5', type: 'User', costCenter: 'CC-3001 IT Services', date: '05 Oct 2026', endDate: '04 Oct 2027', reason: 'Employee equipment', prevAssignee: 'IT Store (pool)', acceptance: 'Accepted', custodian: 'Rohan Desai', location: 'HQ › Floor 5', status: 'Assigned', acquired: '11 Feb 2025', cost: 'INR 5,200', warranty: '10 Feb 2028', contract: 'PO-2025-0031',
      history: [h('Assigned to Vikram J.', '05 Oct 2026, 08:45 AM', 'Location: HQ › Floor 5')],
      ownHistory: [h('Owned by Demo Manufacturing Co.', '11 Feb 2025, 10:00 AM', 'Purchased | PO-2025-0031')] },
    { id: 'PR-00218', name: 'Printer', category: 'Office Equipment', model: 'HP M506', legalOwner: 'PrintCo Rentals', ownership: 'Rented', dept: 'Admin Dept.', person: 'Meera I.', asgLocation: 'HQ › Admin Area', type: 'Department', costCenter: 'CC-4010 Administration', date: '02 Oct 2026', endDate: '19 Jun 2027', reason: 'Shared office printing', prevAssignee: 'Facilities Dept.', acceptance: 'Accepted', custodian: 'Vikram J.', location: 'HQ › Admin Area', status: 'Assigned', acquired: '20 Jun 2024', cost: 'INR 900 / mo', warranty: '19 Jun 2026', contract: 'RN-2024-0210',
      history: [h('Assigned to Admin Dept.', '02 Oct 2026, 09:10 AM', 'Location: HQ › Admin Area | Focal point: Meera I.')],
      ownHistory: [h('Rented from PrintCo Rentals', '20 Jun 2024, 10:00 AM', 'Ownership: Rented | RN-2024-0210')] },
    { id: 'MM-00567', name: 'Measurement Meter', category: 'Test & Measurement', model: 'Fluke 87V', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: 'Maintenance Dept.', person: 'Sanjay P.', asgLocation: 'Plant B › Maintenance', type: 'Location', costCenter: 'CC-5020 Maintenance', date: '01 Oct 2026', endDate: '—', reason: 'Calibration bench', prevAssignee: 'Maintenance Dept.', acceptance: 'Accepted', custodian: 'Meera I.', location: 'Plant B › Maintenance', status: 'Assigned', acquired: '05 May 2024', cost: 'INR 2,400', warranty: '04 May 2027', contract: 'PO-2024-0098',
      history: [h('Assigned to Plant B › Maintenance', '01 Oct 2026, 11:00 AM', 'Focal point: Sanjay P.'), h('Reassigned to Maintenance Dept.', '10 Jan 2026, 02:00 PM', 'Location: Plant B')],
      ownHistory: [h('Ownership transferred to Demo Manufacturing Co.', '01 Jan 2025, 09:00 AM', 'Intercompany transfer from Summit Service Partners'), h('Owned by Summit Service Partners', '05 May 2024, 10:00 AM', 'Purchased | PO-2024-0098')] },
    { id: 'TAB-00412', name: 'Tablet', category: 'IT Equipment', model: 'Galaxy Tab S9', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: 'Operations Dept.', person: 'Neha K.', asgLocation: 'Plant A › Warehouse', type: 'User', costCenter: 'CC-2040 Warehouse Ops', date: '18 Nov 2026', endDate: '17 Nov 2027', reason: 'Inventory scanning', prevAssignee: 'IT Store (pool)', acceptance: 'Pending', custodian: 'IT Store (Vikram J.)', location: 'HQ › Floor 16 › IT Store', status: 'Assigned', acquired: '01 Nov 2026', cost: 'INR 3,100', warranty: '31 Oct 2028', contract: 'PO-2026-0412',
      history: [h('Assigned to Neha K.', '18 Nov 2026, 10:20 AM', 'Awaiting assignee acceptance')],
      ownHistory: [h('Owned by Demo Manufacturing Co.', '01 Nov 2026, 10:00 AM', 'Purchased | PO-2026-0412')] },
    { id: 'TB-00992', name: 'Tool Box', category: 'Tools & Spares', model: 'TB-12', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: '—', person: '—', asgLocation: '—', type: '—', costCenter: 'CC-5020 Maintenance', date: '—', endDate: '—', reason: '—', prevAssignee: 'Sanjay P.', acceptance: '—', custodian: 'Maintenance Store', location: 'Plant A › Maintenance Store', status: 'Unassigned', acquired: '12 Aug 2024', cost: 'INR 800', warranty: '11 Aug 2026', contract: 'PO-2024-0120',
      history: [h('Unassigned (returned to store)', '30 Sep 2026, 04:00 PM', 'Previous assignee: Sanjay P.')],
      ownHistory: [h('Owned by Demo Manufacturing Co.', '12 Aug 2024, 10:00 AM', 'Purchased | PO-2024-0120')] },
    { id: 'MON-07710', name: 'Monitor', category: 'IT Equipment', model: 'U2723QE', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: '—', person: '—', asgLocation: '—', type: '—', costCenter: 'CC-3001 IT Services', date: '—', endDate: '—', reason: '—', prevAssignee: '—', acceptance: '—', custodian: 'IT Store (Vikram J.)', location: 'HQ › Floor 16 › IT Store', status: 'Unassigned', acquired: '03 Apr 2025', cost: 'INR 1,900', warranty: '02 Apr 2028', contract: 'PO-2025-0052',
      history: [],
      ownHistory: [h('Owned by Demo Manufacturing Co.', '03 Apr 2025, 10:00 AM', 'Purchased | PO-2025-0052')] },
    { id: 'PMP-00211', name: 'Water Pump', category: 'Production Equipment', model: 'WP-90', legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned', dept: 'Utilities Dept.', person: 'Kabir S.', asgLocation: 'Plant B › Utility Room', type: 'User', costCenter: 'CC-6005 Utilities', date: '17 Nov 2026', endDate: '—', reason: 'Pump room operations', prevAssignee: 'Utilities Dept.', acceptance: 'Pending', custodian: 'Utilities Store', location: 'Plant B › Utility Room', status: 'Pending', acquired: '09 Sep 2023', cost: 'INR 14,000', warranty: '08 Sep 2026', contract: 'PO-2023-0210',
      history: [h('Assignment requested for Kabir S.', '17 Nov 2026, 03:00 PM', 'Awaiting approval')],
      ownHistory: [h('Owned by Demo Manufacturing Co.', '09 Sep 2023, 10:00 AM', 'Purchased | PO-2023-0210')] }
  ]);

  readonly kpis = [
    { label: 'Total Assets', value: '25,430', tone: 'purple' },
    { label: 'Assigned (85.2%)', value: '21,680', tone: 'green' },
    { label: 'Unassigned (14.8%)', value: '3,750', tone: 'blue' },
    { label: 'Reassignment (MTD)', value: '326', tone: 'amber' },
    { label: 'Ownership Changes', value: '118', tone: 'red' },
    { label: 'Pending Approvals', value: '5', tone: 'lilac' }
  ];

  readonly categories = [...new Set(this.assets().map((a) => a.category))];
  readonly assetTypes = [...new Set(this.assets().map((a) => a.name))];
  readonly people = ['Rohan Desai', 'Neha K.', 'Vikram J.', 'Meera I.', 'Sanjay P.', 'Kabir S.'];
  readonly departments = ['Manufacturing Dept.', 'Operations Dept.', 'IT Dept.', 'Admin Dept.', 'Maintenance Dept.', 'Utilities Dept.'];
  readonly costCenters = ['CC-1102 Production', 'CC-2040 Warehouse Ops', 'CC-3001 IT Services', 'CC-4010 Administration', 'CC-5020 Maintenance', 'CC-6005 Utilities'];
  readonly reasons = ['Production operations', 'Employee equipment', 'Project deployment', 'Shared department use', 'Temporary replacement', 'Calibration bench', 'Other'];

  // filters: draft vs applied
  d = signal({ category: '', type: '', asg: '', own: '', status: '' });
  applied = signal({ category: '', type: '', asg: '', own: '', status: '' });
  search = signal('');
  tab = signal<Tab>('assigned');
  histTab = signal<HistTab>('assignment');
  pageSize = signal(5);
  page = signal(1);
  selectedId = signal('CNC-00123');

  // assign form
  fAssetId = signal('CNC-00123');
  fType = signal<AsgType>('User');
  fDept = signal('Manufacturing Dept.');
  fPerson = signal('Rohan Desai');
  fLoc = signal('Plant A › Line-02');
  fCostCenter = signal('CC-1102 Production');
  fReason = signal('Production operations');
  fFrom = signal('2026-11-18');
  fUntil = signal('');
  fRemarks = signal('Assigned for production operations at Line-02.');
  toast = signal('');

  readonly siteAssets = computed(() => this.assets().filter((a) => !siteIdOf(a.location) || this.siteScope.matches(a.location)));

  constructor() {
    effect(() => { this.siteScope.selected(); untracked(() => this.page.set(1)); });
  }

  readonly counts = computed(() => {
    const l = this.siteAssets();
    return { assigned: l.filter((a) => a.status === 'Assigned').length, unassigned: l.filter((a) => a.status === 'Unassigned').length, pending: l.filter((a) => a.status === 'Pending').length, reassign: l.filter((a) => this.isReassigned(a)).length, history: this.historyRows().length };
  });

  /** Asset filters + search, independent of the active tab. */
  private readonly matching = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase();
    return this.siteAssets().filter(
      (a) =>
        (!f.category || a.category === f.category) &&
        (!f.type || a.name === f.type) &&
        (!f.asg || a.type === f.asg) &&
        (!f.own || a.ownership === f.own) &&
        (!f.status || a.status === f.status) &&
        (!q || [a.id, a.name, a.person, a.dept, a.asgLocation, a.legalOwner, a.custodian, a.costCenter].some((v) => v.toLowerCase().includes(q)))
    );
  });

  readonly filtered = computed(() => {
    const t = this.tab();
    return this.matching().filter(
      (a) => t === 'ownership' || t === 'history' || (t === 'assigned' && a.status === 'Assigned') || (t === 'unassigned' && a.status === 'Unassigned') || (t === 'pending' && a.status === 'Pending') || (t === 'reassign' && this.isReassigned(a))
    );
  });

  /** Assignment + ownership change events of all (filtered, in-scope) assets, newest first. */
  readonly historyRows = computed<HistRow[]>(() => {
    const out: HistRow[] = [];
    for (const a of this.matching()) {
      for (const x of a.history) out.push({ id: a.id, name: a.name, kind: 'Assignment', ...x });
      for (const x of a.ownHistory) out.push({ id: a.id, name: a.name, kind: 'Ownership', ...x });
    }
    return out.sort((x, y) => toTime(y.when) - toTime(x.when));
  });

  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => {
    const s = (this.page() - 1) * this.pageSize();
    return this.filtered().slice(s, s + this.pageSize());
  });
  readonly selected = computed(() => this.siteAssets().find((a) => a.id === this.selectedId()) ?? this.siteAssets()[0] ?? this.assets()[0]);

  isReassigned(a: AssetRow): boolean { return a.history.some((x) => x.title.startsWith('Reassigned')); }
  /** The primary assignment target according to the assignment type. */
  target(a: AssetRow): string { return a.type === 'User' ? a.person : a.type === 'Department' ? a.dept : a.type === 'Location' ? a.asgLocation : '—'; }
  initials(n: string): string { return n === '—' ? '' : n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  upd(k: 'category' | 'type' | 'asg' | 'own' | 'status', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); }
  reset(): void { const e = { category: '', type: '', asg: '', own: '', status: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  select(id: string): void {
    this.selectedId.set(id);
    this.fAssetId.set(id);
    const a = this.assets().find((x) => x.id === id);
    if (!a) return;
    if (a.type !== '—') this.fType.set(a.type);
    this.fDept.set(a.dept === '—' ? '' : a.dept);
    this.fPerson.set(a.person === '—' ? '' : a.person);
    this.fLoc.set(a.asgLocation === '—' ? '' : a.asgLocation);
    this.fCostCenter.set(a.costCenter);
    this.fReason.set(a.reason === '—' ? '' : a.reason);
  }
  cancel(): void { this.fUntil.set(''); this.fRemarks.set(''); this.fPerson.set(''); this.fReason.set(''); }
  assign(): void {
    const type = this.fType(), dept = this.fDept().trim(), person = this.fPerson().trim(), loc = this.fLoc().trim();
    const to = type === 'User' ? person : type === 'Department' ? dept : loc;
    if (!to) { this.flash(`Select the assigned ${type === 'User' ? 'person' : type === 'Department' ? 'department' : 'location'}.`); return; }
    if (!dept) { this.flash('Select the assigned department.'); return; }
    const id = this.fAssetId();
    const date = fmt(this.fFrom() || Date.now());
    const end = this.fUntil() ? fmt(this.fUntil()) : '—';
    // Assignment changes only the assignment fields; legal owner and current custodian stay as they are.
    this.assets.update((l) => l.map((a) => a.id !== id ? a : { ...a, type, dept, person: person || '—', asgLocation: loc || '—', costCenter: this.fCostCenter(), reason: this.fReason() || '—',
      date, endDate: end, prevAssignee: a.status === 'Unassigned' ? a.prevAssignee : this.target(a), acceptance: type === 'User' ? 'Pending' as const : 'Accepted' as const, status: 'Assigned' as const,
      history: [h(`${a.status === 'Assigned' ? 'Reassigned' : 'Assigned'} to ${to}`, date, `Cost center: ${this.fCostCenter()}${this.fRemarks() ? ' | ' + this.fRemarks() : ''}`), ...a.history] }));
    this.selectedId.set(id);
    this.flash(`${id} assigned to ${to}.${type === 'User' ? ' Awaiting acceptance.' : ''} Owner and custodian unchanged.`);
  }
  accept(): void {
    const a = this.selected();
    if (a.acceptance !== 'Pending' || a.status !== 'Assigned') return;
    const who = a.type === 'User' ? a.person : this.target(a);
    this.assets.update((l) => l.map((x) => x.id !== a.id ? x : { ...x, acceptance: 'Accepted' as const, history: [h(`Assignment accepted by ${who}`, fmt(Date.now()), 'Acceptance recorded'), ...x.history] }));
    this.flash(`${a.id}: assignment accepted by ${who}.`);
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
  statusClass(s: AsgStatus): string { return s === 'Assigned' ? 'ok' : s === 'Pending' ? 'pend' : 'un'; }
  accClass(s: Acceptance): string { return s === 'Accepted' ? 'ok' : s === 'Pending' ? 'pend' : 'un'; }
  ownClass(o: Ownership): string { return o === 'Owned' ? 'ok' : o === 'Leased' ? 'lease' : 'rent'; }
}
