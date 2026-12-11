import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MovementNav } from '../movement-nav/movement-nav';
import { DateScopeService, SiteScopeService, siteIdOf, mockOnly, shellDates, shellAssetFacts } from 'shared-ui';
import { RowMenu } from '../row-menu/row-menu';

type ReqStatus = 'Pending' | 'Approved' | 'Rejected' | 'In Progress';
type MoveType = 'Transfer' | 'Relocation' | 'Deployment' | 'Return';
type Priority = 'Low' | 'Normal' | 'High';

interface ReqAsset { id: string; name: string; category: string; model: string; serial: string; location: string; }
interface Activity { who: string; text: string; when: string; }
/** One approval level in the configured chain. */
interface Level { role: string; name: string; }
type LevelState = 'Approved' | 'Pending' | 'Rejected' | 'Waiting' | 'Not Reached';
interface MoveRequest {
  no: string;
  date: string;
  type: MoveType;
  qty: number;
  from: string;
  to: string;
  priority: Priority;
  by: string;
  approver: string;
  aging: string;
  status: ReqStatus;
  title: string;
  requiredBy: string;
  reason: string;
  unit: string;
  downtime: string;
  method: string;
  attachment: string;
  assets: ReqAsset[];
  activity: Activity[];
  /** Configured approval chain (frozen once a level decides) and the index of the current level. */
  chain?: Level[];
  lvl?: number;
  /** Decision time per level. */
  stamps?: string[];
}

/** Request asset taken from the register by tag (name, category, model and serial always agree with the id). */
const asset = (id: string, _name: string, _category: string, _model: string, _serial: string, location: string): ReqAsset => {
  const f = shellAssetFacts(id);
  return { id, name: f.name, category: f.category, model: f.model, serial: f.serial, location };
};
const PALLET_JACKS = ['AST-0034', 'AST-0015', 'AST-0036', 'AST-0035', 'AST-0016'];
const cnc = (n: number, loc: string) => asset(PALLET_JACKS[n % PALLET_JACKS.length], '', '', '', '', loc);

@Component({
  selector: 'app-asset-movement-approval',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './asset-movement-approval.html',
  styleUrls: ['./asset-movement-approval.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class AssetMovementApproval {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: requests raised in it. */
  private readonly dateScope = inject(DateScopeService);

  readonly requests = signal<MoveRequest[]>(mockOnly(() => shellDates<MoveRequest[]>([
    { no: 'MR-2026-0118', date: '18 Nov 2026, 10:24 AM', type: 'Transfer', qty: 5, from: 'Riverside Plant › Store', to: 'Riverside Plant › Zone B', priority: 'Normal', by: 'Rohan Desai', approver: 'Isha Verma', aging: '2h 15m', status: 'Pending',
      title: 'Transfer pallet jacks to Zone B', requiredBy: '20 Nov 2026, 06:00 PM', reason: 'Production capacity increase at Zone B.', unit: 'Manufacturing', downtime: '2h 00m', method: 'Internal Transfer', attachment: 'Movement_Plan.pdf (1.2 MB)',
      assets: [cnc(3, 'Riverside Plant › Store'), cnc(4, 'Riverside Plant › Store'), cnc(5, 'Riverside Plant › Store'), cnc(6, 'Riverside Plant › Store'), cnc(7, 'Riverside Plant › Store')],
      activity: [{ who: 'Rohan Desai', text: 'Submitted the request with the movement plan attached.', when: '18 Nov 2026, 10:24 AM' }] },
    { no: 'MR-2026-0117', date: '17 Nov 2026, 04:10 PM', type: 'Relocation', qty: 12, from: 'Tech Park Office › Floor 1', to: 'Tech Park Office › Floor 1', priority: 'High', by: 'Neha Kulkarni', approver: 'Demo Admin', aging: '4h 03m', status: 'Pending', lvl: 1, stamps: ['17 Nov 2026, 06:20 PM'],
      chain: [{ role: 'Department Head', name: 'Isha Verma' }, { role: 'Asset Manager', name: 'Demo Admin' }, { role: 'Finance Controller', name: 'Isha Verma' }],
      title: 'Relocate IT desks to Floor 1', requiredBy: '19 Nov 2026, 09:00 AM', reason: 'Team relocation after floor refurbishment.', unit: 'IT Services', downtime: '4h 00m', method: 'Vendor Relocation', attachment: 'Floor_Plan.pdf (0.8 MB)',
      assets: [asset('AST-0049', 'Business Laptop', 'IT Equipment', 'ThinkPad T14', 'PF3K9921', 'Tech Park Office › Floor 1'), asset('AST-0053', 'UPS 60 kVA', 'IT Accessory', 'U2723QE', 'CN0W9921', 'Tech Park Office › Floor 1')],
      activity: [{ who: 'Neha Kulkarni', text: 'Marked the request as high priority.', when: '17 Nov 2026, 04:10 PM' }] },
    { no: 'MR-2026-0116', date: '16 Nov 2026, 11:36 AM', type: 'Deployment', qty: 3, from: 'Central Warehouse › Store', to: 'Central Warehouse › Store', priority: 'Normal', by: 'Vikram Joshi', approver: 'Demo Admin', aging: '5h 20m', status: 'Pending',
      title: 'Deploy tool kits to Central Warehouse', requiredBy: '21 Nov 2026, 08:00 AM', reason: 'New workshop commissioning.', unit: 'Operations', downtime: '0h 30m', method: 'Truck Delivery', attachment: 'Deployment_Checklist.pdf (0.4 MB)',
      assets: [asset('AST-0017', 'Platform Trolley', 'Tools & Spares', 'TB-12', 'TB12-0092', 'Central Warehouse › Store')], activity: [] },
    { no: 'MR-2026-0114', date: '14 Nov 2026, 09:05 AM', type: 'Transfer', qty: 8, from: 'Central Warehouse › Zone A', to: 'Central Warehouse › Zone C', priority: 'Normal', by: 'Meera Iyer', approver: 'Isha Verma', aging: '6h 10m', status: 'Pending',
      title: 'Move packaging units to Zone C', requiredBy: '22 Nov 2026, 06:00 PM', reason: 'Zone A shutdown for maintenance.', unit: 'Packaging', downtime: '3h 00m', method: 'Internal Transfer', attachment: 'Movement_Plan.pdf (1.0 MB)',
      assets: [asset('AST-0025', 'Fire Pump', 'Utility', 'WP-90', 'WP90-5521', 'Central Warehouse › Zone A')], activity: [] },
    { no: 'MR-2026-0113', date: '14 Nov 2026, 08:40 AM', type: 'Return', qty: 1, from: 'Central Warehouse › Zone D', to: 'Riverside Plant › Store', priority: 'Low', by: 'Sanjay Patil', approver: 'Demo Admin', aging: '7h 45m', status: 'Pending',
      title: 'Return trolley to Riverside Plant › Store', requiredBy: '23 Nov 2026, 05:00 PM', reason: 'Project completed.', unit: 'Projects', downtime: '0h 00m', method: 'Hand Carry', attachment: 'Return_Note.pdf (0.2 MB)',
      assets: [asset('AST-0017', 'Platform Trolley', 'Operations Trolley', 'TR-200', 'TR200-3381', 'Central Warehouse › Zone D')], activity: [] },
    { no: 'MR-2026-0112', date: '12 Nov 2026, 02:10 PM', type: 'Transfer', qty: 2, from: 'Riverside Plant › Zone A', to: 'Riverside Plant › Assembly', priority: 'Normal', by: 'Rohan Desai', approver: 'Isha Verma', aging: '—', status: 'Approved',
      title: 'Transfer fixtures to Assembly', requiredBy: '14 Nov 2026, 10:00 AM', reason: 'Assembly station setup.', unit: 'Manufacturing', downtime: '1h 00m', method: 'Internal Transfer', attachment: 'Movement_Plan.pdf (0.9 MB)',
      assets: [cnc(8, 'Riverside Plant › Zone A')], activity: [{ who: 'Isha Verma', text: 'Approved the request.', when: '12 Nov 2026, 04:00 PM' }] },
    { no: 'MR-2026-0111', date: '11 Nov 2026, 09:30 AM', type: 'Relocation', qty: 4, from: 'Tech Park Office › Floor 2', to: 'Tech Park Office › Floor 1', priority: 'High', by: 'Neha Kulkarni', approver: 'Demo Admin', aging: '—', status: 'Approved',
      title: 'Relocate meeting room equipment', requiredBy: '13 Nov 2026, 09:00 AM', reason: 'Meeting room consolidation.', unit: 'Facilities', downtime: '2h 00m', method: 'Vendor Relocation', attachment: 'Floor_Plan.pdf (0.7 MB)',
      assets: [asset('AST-0054', 'UPS 60 kVA', 'IT Accessory', 'U2723QE', 'CN0W9922', 'Tech Park Office › Floor 2')], activity: [] },
    { no: 'MR-2026-0109', date: '08 Nov 2026, 01:15 PM', type: 'Deployment', qty: 6, from: 'Central Warehouse › Store', to: 'Site C', priority: 'Low', by: 'Vikram Joshi', approver: 'Isha Verma', aging: '—', status: 'Rejected',
      title: 'Deploy spare units to Site C', requiredBy: '12 Nov 2026, 08:00 AM', reason: 'Spare stock for Site C.', unit: 'Operations', downtime: '0h 00m', method: 'Truck Delivery', attachment: 'Deployment_Checklist.pdf (0.3 MB)',
      assets: [asset('AST-0018', 'Platform Trolley', 'Tools & Spares', 'TB-12', 'TB12-0093', 'Central Warehouse › Store')], activity: [{ who: 'Isha Verma', text: 'Rejected: Site C not yet commissioned.', when: '09 Nov 2026, 10:00 AM' }] },
    { no: 'MR-2026-0108', date: '07 Nov 2026, 11:00 AM', type: 'Transfer', qty: 3, from: 'Tech Park Office › Floor 1', to: 'Tech Park Office › Floor 1', priority: 'Normal', by: 'Sanjay Patil', approver: 'Demo Admin', aging: '1d 2h', status: 'In Progress',
      title: 'Asset transfer within Tech Park Office', requiredBy: '16 Nov 2026, 06:00 PM', reason: 'Cooling optimisation.', unit: 'IT Infrastructure', downtime: '5h 00m', method: 'Vendor Relocation', attachment: 'Rack_Plan.pdf (1.5 MB)',
      assets: [asset('AST-0011', 'UPS 100 kVA', 'IT Infrastructure', 'RK-42U', 'RK42-0045', 'Tech Park Office › Floor 1')], activity: [] }
  ], '2026-11-18'), []));

  readonly kpis = computed(() => {
    const l = this.siteRequests();
    const n = (st: ReqStatus) => l.filter((r) => r.status === st).length;
    return [
      { label: 'Pending My Approval', value: String(this.pendingCount()), tone: 'purple' },
      { label: 'Approved', value: String(n('Approved')), tone: 'green' },
      { label: 'In Progress', value: String(n('In Progress')), tone: 'blue' },
      { label: 'Awaiting Others', value: String(l.filter((r) => r.status === 'Pending' && r.approver !== 'Demo Admin').length), tone: 'amber' },
      { label: 'Rejected', value: String(n('Rejected')), tone: 'red' },
      { label: 'Total Requests', value: String(l.length), tone: 'lilac' }
    ];
  });

  tab = signal<'Pending' | 'Approved' | 'Rejected' | 'All'>('Pending');
  search = signal('');
  pageSize = signal(5);
  page = signal(1);
  selectedNo = signal('MR-2026-0118');
  rightTab = signal<'workflow' | 'comments'>('workflow');
  comment = signal('');
  extraActivity = signal<Record<string, Activity[]>>({});
  showAllAssets = signal(false);

  /** Requests in the header site: either end names it (requests naming no known site stay visible). */
  readonly siteRequests = computed(() => this.requests().filter((r) => { if (!this.dateScope.matches(r.date)) return false; const ends = [r.from, r.to].filter((t) => siteIdOf(t)); return !ends.length || ends.some((t) => this.siteScope.matches(t)); }));

  constructor() {
    effect(() => { this.siteScope.selected(); this.dateScope.value(); untracked(() => this.page.set(1)); });
  }

  readonly pendingCount = computed(() => this.siteRequests().filter((r) => r.status === 'Pending').length);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const t = this.tab();
    return this.siteRequests().filter(
      (r) =>
        (t === 'All' || r.status === t) &&
        (!q || [r.no, r.by, r.title, r.from, r.to, ...r.assets.map((a) => a.id + a.name)].some((v) => v.toLowerCase().includes(q)))
    );
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => {
    const s = (this.page() - 1) * this.pageSize();
    return this.filtered().slice(s, s + this.pageSize());
  });
  readonly selected = computed(() => this.siteRequests().find((r) => r.no === this.selectedNo()) ?? this.siteRequests()[0] ?? this.requests()[0]);
  readonly shownAssets = computed(() => (this.showAllAssets() ? this.selected().assets : this.selected().assets.slice(0, 3)));
  readonly activity = computed(() => [...(this.extraActivity()[this.selected().no] ?? []), ...this.selected().activity]);

  /** Approval chain for a request: stored chain, else the configured rule (single vs multi-level). */
  chainOf(r: MoveRequest): Level[] {
    if (r.chain) return r.chain;
    const multi = r.priority === 'High' || r.qty >= 5 || r.type === 'Deployment';
    if (!multi) return [{ role: 'Asset Manager', name: r.approver }];
    const lv: Level[] = [{ role: 'Department Head', name: r.approver }, { role: 'Asset Manager', name: r.approver === 'Demo Admin' ? 'Isha Verma' : 'Demo Admin' }];
    if (r.priority === 'High' || r.qty >= 10) lv.push({ role: 'Finance Controller', name: 'Isha Verma' });
    return lv;
  }
  /** Which approval rule applies, shown above the chain. */
  readonly chainRule = computed(() => {
    const n = this.chainOf(this.selected()).length;
    return n === 1 ? 'Single-level rule: standard movement (qty < 5, normal priority)' : n === 2 ? 'Multi-level rule: qty ≥ 5 or deployment' : 'Multi-level rule: high priority or qty ≥ 10';
  });
  readonly levels = computed(() => {
    const r = this.selected(), chain = this.chainOf(r), cur = r.lvl ?? 0;
    return chain.map((l, i) => {
      let state: LevelState;
      if (r.status === 'Approved' || r.status === 'In Progress') state = 'Approved';
      else if (r.status === 'Rejected') state = i < cur ? 'Approved' : i === cur ? 'Rejected' : 'Not Reached';
      else state = i < cur ? 'Approved' : i === cur ? 'Pending' : 'Waiting';
      return { ...l, no: i + 1, state, when: r.stamps?.[i] ?? '', cls: state === 'Approved' ? 'done' : state === 'Rejected' ? 'bad' : state === 'Pending' ? 'cur' : '' };
    });
  });
  readonly levelText = computed(() => {
    const r = this.selected(), n = this.chainOf(r).length;
    if (n === 1) return 'Single-level';
    return r.status === 'Pending' ? `Multi-level · Level ${(r.lvl ?? 0) + 1} of ${n}` : `Multi-level · ${n} levels`;
  });
  levelClass(s: LevelState): string { return s === 'Approved' ? 'ap' : s === 'Rejected' ? 'rj' : s === 'Pending' ? 'pa' : 'un'; }

  setTab(t: 'Pending' | 'Approved' | 'Rejected' | 'All'): void {
    this.tab.set(t);
    this.page.set(1);
  }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  select(no: string): void { this.selectedNo.set(no); this.showAllAssets.set(false); }

  decide(no: string, status: 'Approved' | 'Rejected'): void {
    const r = this.requests().find((x) => x.no === no);
    if (!r || r.status !== 'Pending') return;
    const chain = this.chainOf(r), cur = r.lvl ?? 0, stamps = [...(r.stamps ?? [])];
    stamps[cur] = this.now();
    if (status === 'Approved' && cur < chain.length - 1) {
      // Multi-level: this level approves and the request moves on to the next approver.
      const nxt = chain[cur + 1];
      this.requests.update((list) => list.map((x) => (x.no === no ? { ...x, chain, stamps, lvl: cur + 1, approver: nxt.name, aging: '0h 00m' } : x)));
      this.log(no, `Approved Level ${cur + 1} (${chain[cur].role}). Forwarded to Level ${cur + 2} – ${nxt.role} (${nxt.name}).`);
      return;
    }
    this.requests.update((list) => list.map((x) => (x.no === no ? { ...x, chain, stamps, status, aging: '—' } : x)));
    this.log(no, `${status === 'Approved' ? 'Approved' : 'Rejected'} the request${chain.length > 1 ? ` at Level ${cur + 1} (${chain[cur].role})` : ''}.`);
    this.page.set(Math.min(this.page(), this.pages()));
  }
  addComment(): void {
    const t = this.comment().trim();
    if (!t) return;
    this.log(this.selected().no, t);
    this.comment.set('');
  }
  private log(no: string, text: string): void {
    const a: Activity = { who: 'Isha Verma', text, when: this.now() };
    this.extraActivity.update((m) => ({ ...m, [no]: [a, ...(m[no] ?? [])] }));
  }
  private now(): string { return new Date().toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }); }

  initials(n: string): string { return n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  typeClass(t: MoveType): string { return t === 'Transfer' ? 'tr' : t === 'Relocation' ? 'rel' : t === 'Deployment' ? 'dep' : 'ret'; }
  prioClass(p: Priority): string { return p === 'High' ? 'high' : p === 'Low' ? 'low' : 'norm'; }
}
