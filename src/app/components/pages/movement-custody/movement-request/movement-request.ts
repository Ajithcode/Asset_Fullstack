import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteIdOf, mockOnly, shellDates, shellDateText, shellMonthPeriod } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';

type MType = 'Transfer' | 'Relocation' | 'Deployment' | 'Return';
type RStatus = 'Pending Approval' | 'In Progress' | 'Approved' | 'Completed' | 'Rejected' | 'Cancelled';
type Tab = 'requests' | 'mine' | 'awaiting';
type ActKind = 'cancel' | 'reschedule';
interface DocFile { name: string; size: string; }
interface Req {
  no: string; date: string; type: MType; assets: number; from: string; to: string; by: string; status: RStatus; priority: string; title: string; unit: string; reason: string;
  /** Reason category (Movement Type & Reason). */
  reasonCode?: string;
  /** Requested movement date / expected arrival / expected return – ISO yyyy-mm-dd. */
  moveDate?: string; arrival?: string; returnReq?: boolean; returnDate?: string;
  srcCust?: string; dstCust?: string; transport?: string; vehicle?: string; docs?: DocFile[];
  /** Last cancel / reschedule note and how many times the request was rescheduled. */
  note?: string; resched?: number;
}

@Component({
  selector: 'app-movement-request',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './movement-request.html',
  styleUrls: ['../mc-shared.css', './movement-request.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class MovementRequest {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  /** Site chosen in the header; records whose location names no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: requests raised in it. */
  private readonly dateScope = inject(DateScopeService);

  readonly me = 'Demo Admin';
  readonly rows = signal<Req[]>(mockOnly(() => shellDates<Req[]>([
    { no: 'MR-2026-0118', date: '18 Nov 2026, 10:24 AM', type: 'Transfer', assets: 5, from: 'Riverside Plant › Store', to: 'Riverside Plant › Zone B', by: 'Rohan Desai', status: 'Pending Approval', priority: 'Normal', title: 'Transfer pallet jacks to Zone B', unit: 'Manufacturing', reason: 'Production capacity increase at Zone B.',
      reasonCode: 'Operational Requirement', moveDate: '2026-11-20', arrival: '2026-11-20', returnReq: false, srcCust: 'Rohan Desai', dstCust: 'Kabir Shah', transport: 'Internal Transfer', vehicle: 'Fleet Van 01', docs: [{ name: 'Movement_Plan.pdf', size: '1.2 MB' }] },
    { no: 'MR-2026-0117', date: '17 Nov 2026, 04:10 PM', type: 'Relocation', assets: 12, from: 'Tech Park Office › Floor 1', to: 'Tech Park Office › Floor 1', by: 'Neha Kulkarni', status: 'In Progress', priority: 'High', title: 'Relocate IT desks to Floor 1', unit: 'IT Services', reason: 'Team relocation after refurbishment.',
      reasonCode: 'Relocation / Re-organisation', moveDate: '2026-11-18', arrival: '2026-11-18', returnReq: false, srcCust: 'Neha Kulkarni', dstCust: 'Neha Kulkarni', transport: 'Vendor Relocation', vehicle: 'Northwind Equipment Co.', docs: [{ name: 'Floor_Plan.pdf', size: '0.8 MB' }] },
    { no: 'MR-2026-0116', date: '16 Nov 2026, 11:36 AM', type: 'Deployment', assets: 3, from: 'Central Warehouse › Store', to: 'Central Warehouse › Store', by: 'Vikram Joshi', status: 'Approved', priority: 'Normal', title: 'Deploy tool kits to Central Warehouse', unit: 'Operations', reason: 'New workshop commissioning.',
      reasonCode: 'Project Deployment', moveDate: '2026-11-21', arrival: '2026-11-22', returnReq: true, returnDate: '2027-02-28', srcCust: 'Isha Verma', dstCust: 'Vikram Joshi', transport: 'Truck Delivery', vehicle: 'Fleet Van 02', docs: [{ name: 'Deployment_Checklist.pdf', size: '0.4 MB' }] },
    { no: 'MR-2026-0115', date: '15 Nov 2026, 02:20 PM', type: 'Return', assets: 1, from: 'Central Warehouse › Zone D', to: 'Riverside Plant › Store', by: 'Sanjay Patil', status: 'Completed', priority: 'Low', title: 'Return trolley to Riverside Plant › Store', unit: 'Projects', reason: 'Project completed.',
      reasonCode: 'Return to Store', moveDate: '2026-11-16', arrival: '2026-11-16', returnReq: false, srcCust: 'Sanjay Patil', dstCust: 'Isha Verma', transport: 'Hand Carry', vehicle: '—', docs: [{ name: 'Return_Note.pdf', size: '0.2 MB' }] },
    { no: 'MR-2026-0114', date: '14 Nov 2026, 09:05 AM', type: 'Transfer', assets: 8, from: 'Central Warehouse › Zone A', to: 'Central Warehouse › Zone C', by: 'Meera Iyer', status: 'Rejected', priority: 'Normal', title: 'Move packaging units to Zone C', unit: 'Packaging', reason: 'Zone A shutdown for maintenance.',
      reasonCode: 'Maintenance / Repair', moveDate: '2026-11-17', arrival: '2026-11-17', returnReq: true, returnDate: '2026-12-15', srcCust: 'Meera Iyer', dstCust: 'Meera Iyer', transport: 'Internal Transfer', vehicle: 'Fleet Van 03', docs: [] },
    { no: 'MR-2026-0113', date: '13 Nov 2026, 08:40 AM', type: 'Transfer', assets: 2, from: 'Tech Park Office › Store', to: 'Tech Park Office › Floor 2', by: 'Demo Admin', status: 'Pending Approval', priority: 'Low', title: 'Move monitors to Floor 2', unit: 'IT Services', reason: 'New joiners.',
      reasonCode: 'Operational Requirement', moveDate: '2026-11-19', arrival: '2026-11-19', returnReq: false, srcCust: 'Isha Verma', dstCust: 'Demo Admin', transport: 'Hand Carry', vehicle: '—', docs: [] }
  ], '2026-11-18'), []));

  /**
   * One reporting period for every KPI tile. Each request raised in the period is counted once,
   * by its current status, so Total = sum of the status tiles.
   */
  readonly period = shellMonthPeriod();
  /** Sample counts for requests raised in the period that are not in the sample list below. */
  private readonly periodBase: Record<RStatus, number> = { 'Pending Approval': 0, Approved: 0, 'In Progress': 0, Completed: 0, Rejected: 0, Cancelled: 0 };
  readonly kpis = computed(() => {
    const c: Record<RStatus, number> = { ...this.periodBase };
    for (const r of this.rows()) if (r.date.includes(this.period.match)) c[r.status]++;
    const total = c['Pending Approval'] + c.Approved + c['In Progress'] + c.Completed + c.Rejected + c.Cancelled;
    return [
      { label: 'Total Requests', value: total, tone: 'purple' }, { label: 'Approved', value: c.Approved, tone: 'green' }, { label: 'In Progress', value: c['In Progress'], tone: 'blue' },
      { label: 'Pending Approval', value: c['Pending Approval'], tone: 'amber' }, { label: 'Rejected', value: c.Rejected, tone: 'red' }, { label: 'Completed', value: c.Completed, tone: 'lilac' },
      { label: 'Cancelled', value: c.Cancelled, tone: 'grey' }
    ];
  });
  readonly types: MType[] = ['Transfer', 'Relocation', 'Deployment', 'Return'];
  readonly reasons = ['Operational Requirement', 'Maintenance / Repair', 'Project Deployment', 'Relocation / Re-organisation', 'Return to Store', 'Disposal Staging'];
  readonly units = ['Manufacturing', 'IT Services', 'Operations', 'Projects', 'Packaging'];
  readonly locations = ['Riverside Plant › Store', 'Riverside Plant › Zone B', 'Central Warehouse › Zone A', 'Central Warehouse › Zone C', 'Tech Park Office › Floor 1', 'Tech Park Office › Floor 2', 'Central Warehouse › Store', 'Riverside Plant › Zone A'];
  readonly custodians = ['Rohan Desai', 'Kabir Shah', 'Neha Kulkarni', 'Vikram Joshi', 'Sanjay Patil', 'Meera Iyer', 'Isha Verma', 'Demo Admin'];
  readonly transports = ['Internal Transfer', 'Hand Carry', 'Truck Delivery', 'Vendor Relocation', 'Courier', 'Northwind Equipment Co.'];
  readonly availableAssets = mockOnly(() => ['AST-0015', 'AST-0016', 'AST-0034', 'AST-0035', 'AST-0036', 'AST-0013', 'AST-0012', 'AST-0017'], [] as string[]);
  readonly stepNames = ['Request Details', 'Select Assets', 'Movement Details', 'Review & Submit'];

  tab = signal<Tab>('requests'); search = signal(''); pageSize = signal(5); page = signal(1); selectedNo = signal('MR-2026-0118'); toast = signal('');
  step = signal(1); tried = signal(false);
  fType = signal<MType>('Transfer'); fPriority = signal('Normal'); fTitle = signal('Transfer pallet jacks to Zone B'); fUnit = signal('Manufacturing');
  fReason = signal('Production capacity increase at Zone B.'); fAssets = signal<string[]>(['AST-0015', 'AST-0016', 'AST-0034', 'AST-0035', 'AST-0036']);
  fFrom = signal('Riverside Plant › Store'); fTo = signal('Riverside Plant › Zone B'); fDate = signal(shellDateText('2026-11-20', '2026-11-18'));
  fReasonCode = signal('Operational Requirement'); fArrival = signal(shellDateText('2026-11-20', '2026-11-18'));
  fSrcCust = signal('Rohan Desai'); fDstCust = signal('Kabir Shah'); fTransport = signal('Internal Transfer'); fVehicle = signal('Fleet Van 01');
  fReturn = signal(false); fReturnDate = signal(''); fDocs = signal<DocFile[]>([{ name: 'Movement_Plan.pdf', size: '1.2 MB' }]);
  assetQuery = signal(''); bulkFile = signal('');

  /** Cancel / reschedule dialog. */
  act = signal<{ kind: ActKind; no: string } | null>(null); actReason = signal(''); actDate = signal(''); actArrival = signal(''); actTried = signal(false);

  /** Records in the header site: either end names it (records naming no known site stay visible). */
  readonly siteRows = computed(() => this.rows().filter((r) => { if (!this.dateScope.matches(r.date)) return false; const ends = [r.from, r.to].filter((t) => siteIdOf(t)); return !ends.length || ends.some((t) => this.siteScope.matches(t)); }));

  constructor() {
    effect(() => { this.siteScope.selected(); this.dateScope.value(); untracked(() => this.page.set(1)); });
  }

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase(), t = this.tab();
    return this.siteRows().filter((r) => (t === 'requests' || (t === 'mine' && r.by === this.me) || (t === 'awaiting' && r.status === 'Pending Approval')) && (!q || [r.no, r.from, r.to, r.title, r.by].some((v) => v.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.siteRows().find((r) => r.no === this.selectedNo()) ?? this.siteRows()[0] ?? this.rows()[0]);
  readonly flow = computed(() => {
    const s = this.sel().status;
    const idx = s === 'Pending Approval' ? 1 : s === 'Rejected' || s === 'Cancelled' ? 1 : s === 'Approved' || s === 'In Progress' ? 2 : 3;
    const second = s === 'Cancelled' ? 'Cancelled' : 'Pending Approval';
    return [['Submitted', this.sel().date], [second, 'Operations Head'], ['Approval', '(Asset Manager)'], ['Completed', '(Movement)']].map((x, i) => ({ t: x[0], s: x[1], cls: i < idx ? 'done' : i === idx ? 'cur' : '' }));
  });
  readonly shownAssets = computed(() => { const q = this.assetQuery().trim().toLowerCase(); return this.availableAssets.filter((a) => !q || a.toLowerCase().includes(q)); });
  readonly actRow = computed(() => { const a = this.act(); return a ? this.rows().find((r) => r.no === a.no) ?? null : null; });

  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  initials(n: string): string { return n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  statusClass(s: RStatus): string { return { 'Pending Approval': 'pa', 'In Progress': 'ip', Approved: 'ap', Completed: 'cp', Rejected: 'rj', Cancelled: 'un' }[s]; }
  toggleAsset(id: string): void { this.fAssets.update((l) => (l.includes(id) ? l.filter((x) => x !== id) : [...l, id])); }
  selectShown(): void { this.fAssets.update((l) => [...new Set([...l, ...this.shownAssets()])]); }
  clearAssets(): void { this.fAssets.set([]); }
  /** UI only: pretend the uploaded list matched every available asset. */
  importBulk(e: Event): void {
    const f = (e.target as HTMLInputElement).files?.[0];
    if (!f) return;
    this.bulkFile.set(f.name); this.fAssets.set([...this.availableAssets]);
    this.flash(`${f.name}: ${this.availableAssets.length} asset IDs matched and selected.`);
  }
  onFiles(e: Event): void {
    const input = e.target as HTMLInputElement, list: File[] = input.files ? Array.from(input.files) : [];
    this.fDocs.update((d) => [...d, ...list.map((f) => ({ name: f.name, size: this.size(f.size) }))]);
    input.value = '';
  }
  removeDoc(name: string): void { this.fDocs.update((d) => d.filter((x) => x.name !== name)); }
  setReturn(v: boolean): void { this.fReturn.set(v); if (!v) this.fReturnDate.set(''); }
  canChange(r: Req): boolean { return r.status === 'Pending Approval' || r.status === 'Approved'; }
  fmt(iso?: string): string {
    if (!iso) return '—';
    const d = new Date(iso + 'T00:00:00');
    return isNaN(d.getTime()) ? iso : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  valid(s: number): boolean {
    if (s === 1) return !!this.fTitle().trim() && !!this.fReason().trim() && !!this.fReasonCode();
    if (s === 2) return this.fAssets().length > 0;
    if (s === 3) return !!this.fFrom() && !!this.fTo() && this.fFrom() !== this.fTo() && !!this.fDate() && this.arrivalOk() && !!this.fSrcCust() && !!this.fDstCust() && !!this.fTransport() && this.returnOk();
    return true;
  }
  arrivalOk(): boolean { return !!this.fArrival() && this.fArrival() >= this.fDate(); }
  returnOk(): boolean { return !this.fReturn() || (!!this.fReturnDate() && this.fReturnDate() >= this.fArrival()); }
  goStep(n: number): void { if (n <= this.step() || this.valid(this.step())) { this.step.set(n); this.tried.set(false); } else this.tried.set(true); }
  next(): void { if (this.step() === 4) { this.submit(); } else this.goStep(this.step() + 1); }
  back(): void { this.step.update((s) => Math.max(1, s - 1)); }
  cancel(): void { this.step.set(1); this.tried.set(false); }
  submit(): void {
    for (const s of [1, 2, 3]) if (!this.valid(s)) { this.step.set(s); this.tried.set(true); return; }
    const no = 'MR-2026-' + String(119 + this.rows().length - 6).padStart(4, '0');
    const date = new Date().toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
    this.rows.update((l) => [{
      no, date, type: this.fType(), assets: this.fAssets().length, from: this.fFrom(), to: this.fTo(), by: this.me, status: 'Pending Approval' as const, priority: this.fPriority(), title: this.fTitle(), unit: this.fUnit(), reason: this.fReason(),
      reasonCode: this.fReasonCode(), moveDate: this.fDate(), arrival: this.fArrival(), returnReq: this.fReturn(), returnDate: this.fReturn() ? this.fReturnDate() : undefined,
      srcCust: this.fSrcCust(), dstCust: this.fDstCust(), transport: this.fTransport(), vehicle: this.fVehicle(), docs: [...this.fDocs()]
    }, ...l]);
    this.selectedNo.set(no); this.step.set(1); this.tab.set('requests'); this.page.set(1);
    this.flash(`${no} submitted for approval.`);
  }

  openAct(kind: ActKind, r: Req): void {
    this.selectedNo.set(r.no);
    this.act.set({ kind, no: r.no }); this.actReason.set(''); this.actTried.set(false);
    this.actDate.set(r.moveDate ?? ''); this.actArrival.set(r.arrival ?? r.moveDate ?? '');
  }
  closeAct(): void { this.act.set(null); }
  actValid(): boolean {
    const a = this.act();
    if (!a || !this.actReason().trim()) return false;
    return a.kind === 'cancel' || (!!this.actDate() && !!this.actArrival() && this.actArrival() >= this.actDate());
  }
  confirmAct(): void {
    const a = this.act(), r = this.actRow();
    if (!a || !r) return;
    if (!this.actValid()) { this.actTried.set(true); return; }
    const why = this.actReason().trim();
    if (a.kind === 'cancel') {
      this.rows.update((l) => l.map((x) => (x.no === r.no ? { ...x, status: 'Cancelled' as const, note: `Cancelled by ${this.me}: ${why}` } : x)));
      this.flash(`${r.no} cancelled.`);
    } else {
      const note = `Rescheduled ${this.fmt(r.moveDate)} → ${this.fmt(this.actDate())}: ${why}`;
      this.rows.update((l) => l.map((x) => (x.no === r.no ? { ...x, moveDate: this.actDate(), arrival: this.actArrival(), note, resched: (x.resched ?? 0) + 1 } : x)));
      this.flash(`${r.no} rescheduled to ${this.fmt(this.actDate())}.`);
    }
    this.act.set(null);
  }

  private size(b: number): string { return b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB'; }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
}
