import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellAssetFacts, shellMovableTags } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';

type MType = 'Transfer' | 'Relocation' | 'Deployment' | 'Return';
type RcStatus = 'Received' | 'Partially Received' | 'Pending Receipt' | 'Exception';
type Tab = 'receipt' | 'history';
type Cond = 'Good' | 'Fair' | 'Damaged';
interface Doc { name: string; size: string; }
/** One asset on the receipt: whether it arrived and its condition at receipt. */
interface RItem { id: string; name: string; category: string; got: boolean; cond: Cond; note: string; }
interface Rc {
  no: string; req: string; type: MType; from: string; to: string; qty: number; date: string; by: string; status: RcStatus; remarks: string;
  docs: Doc[]; inspection: boolean; verified: boolean; discrepancy: boolean; trail: { t: string; n: string; done: boolean }[];
  items: RItem[];
}
const trail = (to: string, by: string) => [
  { t: `Received at ${to}`, n: `${by}`, done: true }, { t: 'In Transit', n: 'Fleet Van 01', done: true },
  { t: 'Dispatched from Store', n: 'Rohan Desai', done: true }, { t: 'Request Approved', n: 'Demo Admin', done: true }, { t: 'Movement Request Created', n: 'Rohan Desai', done: false }
];
const items = (qty: number, got: boolean): RItem[] => {
  const pool = shellMovableTags();
  return Array.from({ length: qty }, (_, i) => { const f = shellAssetFacts(pool[i % pool.length]); return { id: f.tag, name: f.name, category: f.category, got, cond: 'Good' as Cond, note: '' }; });
};

@Component({
  selector: 'app-receipt-history',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './receipt-history.html',
  styleUrls: ['../mc-shared.css', './receipt-history.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class ReceiptHistory {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: receipts recorded in it. */
  private readonly dateScope = inject(DateScopeService);

  readonly rows = signal<Rc[]>(mockOnly(() => shellDates<Rc[]>([
    { no: 'RC-2026-0098', req: 'MR-2026-0118', type: 'Transfer', from: 'Riverside Plant › Store', to: 'Riverside Plant › Zone B', qty: 5, date: '18 Nov 2026, 01:45 PM', by: 'Isha Verma', status: 'Received', remarks: 'Received in good condition with complete accessories.', docs: [{ name: 'GRN_RC-2026-0098.pdf', size: '256 KB' }, { name: 'Delivery_Note.pdf', size: '420 KB' }, { name: 'Inspection_Report.pdf', size: '510 KB' }], inspection: true, verified: true, discrepancy: false, trail: trail('Zone B', 'Isha Verma'), items: items(5, true) },
    { no: 'RC-2026-0097', req: 'MR-2026-0117', type: 'Relocation', from: 'Tech Park Office › Floor 1', to: 'Tech Park Office › Floor 1', qty: 12, date: '18 Nov 2026, 11:20 AM', by: 'Neha Kulkarni', status: 'Received', remarks: 'All desks set up.', docs: [{ name: 'GRN_RC-2026-0097.pdf', size: '210 KB' }], inspection: true, verified: true, discrepancy: false, trail: trail('Floor 1', 'Neha Kulkarni'), items: items(12, true) },
    { no: 'RC-2026-0096', req: 'MR-2026-0116', type: 'Deployment', from: 'Central Warehouse › Store', to: 'Central Warehouse › Store', qty: 3, date: '17 Nov 2026, 04:50 PM', by: 'Vikram Joshi', status: 'Received', remarks: '—', docs: [{ name: 'GRN_RC-2026-0096.pdf', size: '198 KB' }], inspection: true, verified: true, discrepancy: false, trail: trail('Store', 'Vikram Joshi'), items: items(3, true) },
    { no: 'RC-2026-0095', req: 'MR-2026-0115', type: 'Transfer', from: 'Central Warehouse › Zone A', to: 'Central Warehouse › Zone C', qty: 8, date: '17 Nov 2026, 02:40 PM', by: 'Meera Iyer', status: 'Partially Received', remarks: '7 of 8 received; 1 damaged in transit, 1 not yet received.', docs: [{ name: 'GRN_RC-2026-0095.pdf', size: '240 KB' }], inspection: true, verified: true, discrepancy: true,
      trail: [{ t: 'Partially received at Zone C (7/8)', n: 'Meera Iyer', done: true }, ...trail('Zone C', 'Meera Iyer').slice(1)],
      items: items(8, true).map((x, i) => (i === 6 ? { ...x, cond: 'Damaged' as Cond, note: 'Dented side panel – transit damage' } : i === 7 ? { ...x, got: false, note: 'Not on vehicle at receipt' } : x)) },
    { no: 'RC-2026-0094', req: 'MR-2026-0114', type: 'Return', from: 'Central Warehouse › Zone D', to: 'Riverside Plant › Store', qty: 1, date: '16 Nov 2026, 03:30 PM', by: 'Sanjay Patil', status: 'Received', remarks: '—', docs: [{ name: 'GRN_RC-2026-0094.pdf', size: '120 KB' }], inspection: true, verified: true, discrepancy: false, trail: trail('Riverside Plant › Store', 'Sanjay Patil'), items: items(1, true) },
    { no: 'RC-2026-0093', req: 'MR-2026-0112', type: 'Transfer', from: 'Riverside Plant › Zone A', to: 'Riverside Plant › Store', qty: 2, date: '16 Nov 2026, 10:00 AM', by: 'Kabir Shah', status: 'Pending Receipt', remarks: 'Awaiting acknowledgement.', docs: [], inspection: false, verified: false, discrepancy: false, trail: trail('Store', 'Kabir Shah').map((x, i) => ({ ...x, done: i > 1 })), items: items(2, true) }
  ], '2026-11-18'), []));
  readonly kpis = computed(() => {
    const l = this.siteRows();
    const n = (st: RcStatus) => l.filter((r) => r.status === st).length;
    return [
      { label: 'Total Receipts', value: String(l.length), tone: 'purple' }, { label: 'Received', value: String(n('Received')), tone: 'green' }, { label: 'Partially Received', value: String(n('Partially Received')), tone: 'blue' },
      { label: 'Pending Receipt', value: String(n('Pending Receipt')), tone: 'amber' }, { label: 'Exception / Dispute', value: String(n('Exception')), tone: 'red' }, { label: 'History Records', value: String(l.length), tone: 'lilac' }
    ];
  });
  readonly locs = [...new Set(this.rows().flatMap((r) => [r.from, r.to]))];
  readonly conds: Cond[] = ['Good', 'Fair', 'Damaged'];

  d = signal({ type: '', status: '', from: '', to: '', date: shellDateText('2026-11-18', '2026-11-18') });
  applied = signal({ type: '', status: '', from: '', to: '' });
  tab = signal<Tab>('receipt'); search = signal(''); pageSize = signal(5); page = signal(1); selectedNo = signal('RC-2026-0098'); toast = signal('');
  /** Unsaved receipt verification per receipt no. */
  draft = signal<Record<string, RItem[]>>({});

  /** Records in the header site: either end names it (records naming no known site stay visible). */
  readonly siteRows = computed(() => this.rows().filter((r) => { if (!this.dateScope.matches(r.date)) return false; const ends = [r.from, r.to].filter((t) => siteIdOf(t)); return !ends.length || ends.some((t) => this.siteScope.matches(t)); }));

  constructor() {
    effect(() => { this.siteScope.selected(); this.dateScope.value(); untracked(() => this.page.set(1)); });
  }

  readonly filtered = computed(() => {
    const f = this.applied(), q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteRows().filter((r) =>
      (t === 'history' || r.status === 'Received' || r.status === 'Partially Received') && (!f.type || r.type === f.type) && (!f.status || r.status === f.status) && (!f.from || r.from === f.from) && (!f.to || r.to === f.to) &&
      (!q || [r.no, r.req, r.by].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((r) => r.no === this.selectedNo()) ?? this.siteRows()[0] ?? this.rows()[0]);
  /** Receipt can be (re)verified while it is pending or only partially received. */
  readonly editable = computed(() => this.sel().status === 'Pending Receipt' || this.sel().status === 'Partially Received');
  readonly assetList = computed(() => this.draft()[this.sel().no] ?? this.sel().items);
  /** Expected vs received reconciliation for the selected receipt. */
  readonly recon = computed(() => {
    const l = this.assetList(), got = l.filter((a) => a.got);
    const issues = l.filter((a) => !a.got || a.cond === 'Damaged').map((a) => ({
      id: a.id, issue: a.got ? 'Damaged' : 'Missing', note: a.note || '—',
      action: a.got ? 'Quarantine & raise maintenance / insurance claim' : 'Investigate with carrier; raise loss incident'
    }));
    return { expected: this.sel().qty, received: got.length, missing: l.length - got.length, damaged: got.filter((a) => a.cond === 'Damaged').length, issues };
  });
  /** What completing the receipt writes back to the asset records. */
  readonly updates = computed(() => {
    const r = this.sel(), n = this.recon().received, done = r.status === 'Received' || r.status === 'Partially Received';
    const scope = r.status === 'Partially Received' ? ` (${n} of ${r.qty} assets)` : '';
    return [
      { t: 'Current Location', n: `→ ${r.to}${scope}`, done },
      { t: 'Movement History', n: `${r.req} closed with receipt ${r.no}${scope}`, done },
      { t: 'Custody Record', n: `Custody transferred to ${r.by}${scope}`, done }
    ];
  });

  upd(k: 'type' | 'status' | 'from' | 'to' | 'date', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { const { date, ...f } = this.d(); this.applied.set(f); this.page.set(1); }
  reset(): void { this.d.set({ type: '', status: '', from: '', to: '', date: shellDateText('2026-11-18', '2026-11-18') }); this.applied.set({ type: '', status: '', from: '', to: '' }); this.search.set(''); this.page.set(1); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  initials(n: string): string { return n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  statusClass(s: RcStatus): string { return s === 'Received' ? 'ap' : s === 'Exception' ? 'rj' : s === 'Partially Received' ? 'pt' : 'pa'; }
  condClass(a: RItem): string { return !a.got ? 'miss' : a.cond === 'Damaged' ? 'dmg' : a.cond === 'Fair' ? 'fair' : ''; }

  setGot(id: string, got: boolean): void { this.patch(id, { got }); }
  setCond(id: string, cond: Cond): void { this.patch(id, { cond }); }
  setNote(id: string, note: string): void { this.patch(id, { note }); }
  /** Confirm the verified receipt: all arrived = Received, otherwise Partially Received with a discrepancy. */
  confirmReceipt(): void {
    const r = this.sel(), list = this.assetList(), n = list.filter((a) => a.got).length;
    if (!n) { this.flash('Mark at least one asset as received.'); return; }
    const status: RcStatus = n === r.qty ? 'Received' : 'Partially Received', rc = this.recon();
    const discrepancy = rc.missing > 0 || rc.damaged > 0, date = this.now();
    const head = status === 'Received' ? `Received at ${r.to.split('› ').pop()}` : `Partially received at ${r.to.split('› ').pop()} (${n}/${r.qty})`;
    this.rows.update((l) => l.map((x) => (x.no === r.no ? {
      ...x, status, date, items: list, inspection: true, verified: true, discrepancy,
      remarks: discrepancy ? `${n} of ${r.qty} received; ${rc.damaged} damaged, ${rc.missing} missing.` : 'Received in good condition.',
      docs: x.docs.length ? x.docs : [{ name: `GRN_${x.no}.pdf`, size: '180 KB' }],
      trail: [{ t: head, n: x.by, done: true }, ...x.trail.slice(1).map((t) => ({ ...t, done: true }))]
    } : x)));
    this.draft.update((m) => { const c = { ...m }; delete c[r.no]; return c; });
    this.flash(`${r.no}: ${status}. Location, movement history and custody updated${discrepancy ? ' – discrepancy logged' : ''}.`);
  }
  recordReceipt(): void {
    const p = this.rows().find((r) => r.status === 'Pending Receipt');
    if (!p) { this.flash('No pending receipts.'); return; }
    const date = this.now();
    this.rows.update((l) => l.map((r) => (r.no === p.no ? { ...r, status: 'Received' as const, date, inspection: true, verified: true, items: r.items.map((a) => ({ ...a, got: true })), docs: [{ name: `GRN_${r.no}.pdf`, size: '180 KB' }], trail: r.trail.map((x) => ({ ...x, done: true })) } : r)));
    this.selectedNo.set(p.no); this.tab.set('receipt'); this.flash(`${p.no} recorded as received.`);
  }
  yn(v: boolean): string { return v ? 'Yes' : 'No'; }
  private patch(id: string, p: Partial<RItem>): void {
    const k = this.sel().no, base = this.assetList();
    this.draft.update((m) => ({ ...m, [k]: base.map((a) => (a.id === id ? { ...a, ...p } : a)) }));
  }
  private now(): string { return new Date().toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
}
