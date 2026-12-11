import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, SAMPLE_ASSETS, shellDayText } from 'shared-ui';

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

  /** One row per sample asset: assigned when it has a custodian, otherwise unassigned (in storage / disposed). */
  readonly assets = signal<AssetRow[]>(mockOnly(() => SAMPLE_ASSETS.map((a): AssetRow => {
    const held = !!a.custodian;
    const dept = `${a.department} Dept.`;
    const loc = `${a.siteName} › ${a.zone}`;
    const bought = shellDayText(a.purchaseDate);
    return {
      id: a.tag, name: a.name.replace(/ 14"$/, ''), category: a.category, model: a.model, legalOwner: 'Demo Manufacturing Co.', ownership: 'Owned',
      dept: held ? dept : '—', person: held ? a.custodian : '—', asgLocation: held ? loc : '—', type: held ? 'User' : '—', costCenter: held ? `CC-${a.department}` : '—',
      date: held ? bought : '—', endDate: '—', reason: held ? 'Operations' : '—', prevAssignee: '—', acceptance: held ? 'Accepted' : '—', custodian: a.custodian || '—', location: loc,
      status: held ? 'Assigned' : 'Unassigned', acquired: bought, cost: 'INR ' + a.cost.toLocaleString('en-IN'), warranty: shellDayText(a.warrantyEnd), contract: '—',
      history: held ? [h(`Assigned to ${a.custodian}`, `${bought}, 10:00 AM`, `Location: ${loc}`)] : [],
      ownHistory: [h('Owned by Demo Manufacturing Co.', `${bought}, 10:00 AM`, 'Purchased')]
    };
  }), []));

  readonly kpis = computed(() => {
    const l = this.siteAssets();
    const asg = l.filter((x) => x.status === 'Assigned').length, un = l.filter((x) => x.status === 'Unassigned').length;
    const pct = (n: number) => (l.length ? ` (${((n / l.length) * 100).toFixed(1)}%)` : '');
    const hist = l.reduce((n, x) => n + x.history.length, 0);
    return [
      { label: 'Total Assets', value: String(l.length), tone: 'purple' },
      { label: 'Assigned' + pct(asg), value: String(asg), tone: 'green' },
      { label: 'Unassigned' + pct(un), value: String(un), tone: 'blue' },
      { label: 'Assignments Recorded', value: String(hist), tone: 'amber' },
      { label: 'Ownership Changes', value: '0', tone: 'red' },
      { label: 'Pending Approvals', value: String(l.filter((x) => x.status === 'Pending').length), tone: 'lilac' }
    ];
  });

  readonly categories = [...new Set(this.assets().map((a) => a.category))];
  readonly assetTypes = [...new Set(this.assets().map((a) => a.name))];
  readonly people = ['Rohan Desai', 'Neha Kulkarni', 'Vikram Joshi', 'Meera Iyer', 'Sanjay Patil', 'Kabir Shah'];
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
  selectedId = signal('AST-0012');

  // assign form
  fAssetId = signal('AST-0021');
  fType = signal<AsgType>('User');
  fDept = signal('Manufacturing Dept.');
  fPerson = signal('Rohan Desai');
  fLoc = signal('Riverside Plant › Zone B');
  fCostCenter = signal('CC-1102 Production');
  fReason = signal('Production operations');
  fFrom = signal(shellDateText('2026-11-18', '2026-11-18'));
  fUntil = signal('');
  fRemarks = signal('Assigned for production operations at Zone B.');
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
