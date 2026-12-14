import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MovementNav } from '../movement-nav/movement-nav';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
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

const asset = (id: string, name: string, category: string, model: string, serial: string, location: string): ReqAsset => ({ id, name, category, model, serial, location });
const cnc = (n: number, loc: string) => asset('CNC-0012' + n, 'CNC Machine', 'Production Equipment', 'VF-3SS', 'VF3SS-78452' + (n + 0), loc);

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

  readonly requests = signal<MoveRequest[]>([
    { no: 'MR-2026-0118', date: '18 Nov 2026, 10:24 AM', type: 'Transfer', qty: 5, from: 'Plant A › Store', to: 'Plant A › Line-02', priority: 'Normal', by: 'Rohan Desai', approver: 'Isha Verma', aging: '2h 15m', status: 'Pending',
      title: 'Transfer CNC machines to Line-02', requiredBy: '20 Nov 2026, 06:00 PM', reason: 'Production capacity increase at Line-02.', unit: 'Manufacturing', downtime: '2h 00m', method: 'Internal Transfer', attachment: 'Movement_Plan.pdf (1.2 MB)',
      assets: [cnc(3, 'Plant A › Store'), cnc(4, 'Plant A › Store'), cnc(5, 'Plant A › Store'), cnc(6, 'Plant A › Store'), cnc(7, 'Plant A › Store')],
      activity: [{ who: 'Rohan Desai', text: 'Submitted the request with the movement plan attached.', when: '18 Nov 2026, 10:24 AM' }] },
    { no: 'MR-2026-0117', date: '17 Nov 2026, 04:10 PM', type: 'Relocation', qty: 12, from: 'HQ › Floor 3', to: 'HQ › Floor 5', priority: 'High', by: 'Neha K.', approver: 'Demo Admin', aging: '4h 03m', status: 'Pending', lvl: 1, stamps: ['17 Nov 2026, 06:20 PM'],
      chain: [{ role: 'Department Head', name: 'Isha Verma' }, { role: 'Asset Manager', name: 'Demo Admin' }, { role: 'Finance Controller', name: 'Layla H.' }],
      title: 'Relocate IT desks to Floor 5', requiredBy: '19 Nov 2026, 09:00 AM', reason: 'Team relocation after floor refurbishment.', unit: 'IT Services', downtime: '4h 00m', method: 'Vendor Relocation', attachment: 'Floor_Plan.pdf (0.8 MB)',
      assets: [asset('LAP-03211', 'Laptop', 'IT Equipment', 'ThinkPad T14', 'PF3K9921', 'HQ › Floor 3'), asset('MON-07710', 'Monitor', 'IT Accessory', 'U2723QE', 'CN0W9921', 'HQ › Floor 3')],
      activity: [{ who: 'Neha K.', text: 'Marked the request as high priority.', when: '17 Nov 2026, 04:10 PM' }] },
    { no: 'MR-2026-0116', date: '16 Nov 2026, 11:36 AM', type: 'Deployment', qty: 3, from: 'Central Store', to: 'Site B › Workshop', priority: 'Normal', by: 'Vikram J.', approver: 'Demo Admin', aging: '5h 20m', status: 'Pending',
      title: 'Deploy tool kits to Site B', requiredBy: '21 Nov 2026, 08:00 AM', reason: 'New workshop commissioning.', unit: 'Operations', downtime: '0h 30m', method: 'Truck Delivery', attachment: 'Deployment_Checklist.pdf (0.4 MB)',
      assets: [asset('TB-00992', 'Tool Box', 'Tools & Spares', 'TB-12', 'TB12-0092', 'Central Store')], activity: [] },
    { no: 'MR-2026-0114', date: '14 Nov 2026, 09:05 AM', type: 'Transfer', qty: 8, from: 'Plant B › Line-01', to: 'Plant B › Line-03', priority: 'Normal', by: 'Meera I.', approver: 'Isha Verma', aging: '6h 10m', status: 'Pending',
      title: 'Move packaging units to Line-03', requiredBy: '22 Nov 2026, 06:00 PM', reason: 'Line-01 shutdown for maintenance.', unit: 'Packaging', downtime: '3h 00m', method: 'Internal Transfer', attachment: 'Movement_Plan.pdf (1.0 MB)',
      assets: [asset('PMP-00211', 'Water Pump', 'Utility', 'WP-90', 'WP90-5521', 'Plant B › Line-01')], activity: [] },
    { no: 'MR-2026-0113', date: '14 Nov 2026, 08:40 AM', type: 'Return', qty: 1, from: 'Project Site-01', to: 'Main Store', priority: 'Low', by: 'Sanjay P.', approver: 'Demo Admin', aging: '7h 45m', status: 'Pending',
      title: 'Return trolley to Main Store', requiredBy: '23 Nov 2026, 05:00 PM', reason: 'Project completed.', unit: 'Projects', downtime: '0h 00m', method: 'Hand Carry', attachment: 'Return_Note.pdf (0.2 MB)',
      assets: [asset('AST-0017', 'Trolley', 'Operations Trolley', 'TR-200', 'TR200-3381', 'Project Site-01')], activity: [] },
    { no: 'MR-2026-0112', date: '12 Nov 2026, 02:10 PM', type: 'Transfer', qty: 2, from: 'Plant A › Line-01', to: 'Plant A › Assembly', priority: 'Normal', by: 'Rohan Desai', approver: 'Isha Verma', aging: '—', status: 'Approved',
      title: 'Transfer fixtures to Assembly', requiredBy: '14 Nov 2026, 10:00 AM', reason: 'Assembly station setup.', unit: 'Manufacturing', downtime: '1h 00m', method: 'Internal Transfer', attachment: 'Movement_Plan.pdf (0.9 MB)',
      assets: [cnc(8, 'Plant A › Line-01')], activity: [{ who: 'Isha Verma', text: 'Approved the request.', when: '12 Nov 2026, 04:00 PM' }] },
    { no: 'MR-2026-0111', date: '11 Nov 2026, 09:30 AM', type: 'Relocation', qty: 4, from: 'HQ › Floor 2', to: 'HQ › Floor 4', priority: 'High', by: 'Neha K.', approver: 'Demo Admin', aging: '—', status: 'Approved',
      title: 'Relocate meeting room equipment', requiredBy: '13 Nov 2026, 09:00 AM', reason: 'Meeting room consolidation.', unit: 'Facilities', downtime: '2h 00m', method: 'Vendor Relocation', attachment: 'Floor_Plan.pdf (0.7 MB)',
      assets: [asset('MON-07711', 'Monitor', 'IT Accessory', 'U2723QE', 'CN0W9922', 'HQ › Floor 2')], activity: [] },
    { no: 'MR-2026-0109', date: '08 Nov 2026, 01:15 PM', type: 'Deployment', qty: 6, from: 'Central Store', to: 'Site C', priority: 'Low', by: 'Vikram J.', approver: 'Isha Verma', aging: '—', status: 'Rejected',
      title: 'Deploy spare units to Site C', requiredBy: '12 Nov 2026, 08:00 AM', reason: 'Spare stock for Site C.', unit: 'Operations', downtime: '0h 00m', method: 'Truck Delivery', attachment: 'Deployment_Checklist.pdf (0.3 MB)',
      assets: [asset('TB-00993', 'Tool Box', 'Tools & Spares', 'TB-12', 'TB12-0093', 'Central Store')], activity: [{ who: 'Isha Verma', text: 'Rejected: Site C not yet commissioned.', when: '09 Nov 2026, 10:00 AM' }] },
    { no: 'MR-2026-0108', date: '07 Nov 2026, 11:00 AM', type: 'Transfer', qty: 3, from: 'DC-01 › Row-A', to: 'DC-01 › Row-B', priority: 'Normal', by: 'Sanjay P.', approver: 'Demo Admin', aging: '1d 2h', status: 'In Progress',
      title: 'Rack transfer within DC-01', requiredBy: '16 Nov 2026, 06:00 PM', reason: 'Cooling optimisation.', unit: 'IT Infrastructure', downtime: '5h 00m', method: 'Vendor Relocation', attachment: 'Rack_Plan.pdf (1.5 MB)',
      assets: [asset('RCK-00045', 'Server Rack', 'IT Infrastructure', 'RK-42U', 'RK42-0045', 'DC-01 › Row-A')], activity: [] }
  ]);

  readonly kpis = [
    { label: 'Pending My Approval', tone: 'purple', key: 'pending' },
    { label: 'Approved (This Month)', value: '86', tone: 'green' },
    { label: 'In Progress', value: '28', tone: 'blue' },
    { label: 'Awaiting Others', value: '4', tone: 'amber' },
    { label: 'Rejected', value: '6', tone: 'red' },
    { label: 'Total Requests (MTD)', value: '136', tone: 'lilac' }
  ];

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
    if (r.priority === 'High' || r.qty >= 10) lv.push({ role: 'Finance Controller', name: 'Layla H.' });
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

  kpiValue(k:{ value?: string; key?: string }): string {
    return k.key === 'pending' ? String(this.pendingCount()) : (k.value ?? '');
  }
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
