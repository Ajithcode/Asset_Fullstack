import { Component, computed, inject, signal } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { RowMenu } from '../row-menu/row-menu';
import { mcError, mcSaveFile } from '../mc-api';
import { CustodyApi, fmtDate, fmtDateTime, localInput, toIso } from '../custody-management/custody.api';
import {
  CheckOut, CheckOutApi, CheckOutAssetOption, CheckOutBoardFilters, CheckOutBoardQuery, CheckOutBoardRow, CheckOutBoardSummary,
  CheckOutBoardTab, CheckOutBoardTabCounts, CheckOutDetails, CheckOutLocation
} from './check-out.api';

type Tab = CheckOutBoardTab | 'extensions';
interface Filters { category: string; type: string; custodian: string; status: string; range: string; }
const NO_FILTERS: Filters = { category: '', type: '', custodian: '', status: '', range: '' };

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
  private readonly api = inject(CheckOutApi);
  private readonly custody = inject(CustodyApi);

  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;

  // ---- data from the service ----
  readonly summary = signal<CheckOutBoardSummary | null>(null);
  readonly filterLists = signal<CheckOutBoardFilters | null>(null);
  readonly conditions = signal<string[]>([]);
  readonly custodianTypes = signal<string[]>([]);
  readonly rows = signal<CheckOutBoardRow[]>([]);
  readonly total = signal(0);
  readonly tabCounts = signal<CheckOutBoardTabCounts | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly details = signal<CheckOutDetails | null>(null);
  readonly detailsLoading = signal(false);
  readonly detailsError = signal('');
  /** Select Asset(s) list (mode check-out): every asset, available or not. */
  readonly assetOpts = signal<CheckOutAssetOption[]>([]);
  /** Open check-outs, for the Check-Out Reference list. */
  readonly openTxs = signal<CheckOut[]>([]);

  d = signal<Filters>({ ...NO_FILTERS });
  applied = signal<Filters>({ ...NO_FILTERS });
  search = signal(''); tab = signal<Tab>('active'); pageSize = signal(5); page = signal(1); selectedId = signal(''); toast = signal('');
  picked = signal<CheckOutBoardRow[]>([]);
  saving = signal(false);
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  // form – shared
  mode = signal<'out' | 'in'>('out');
  // check-out
  fScan = signal(''); fAsset = signal(''); fWho = signal(''); fWhoType = signal(''); fPurpose = signal('');
  fReturn = signal(''); fLoc = signal(''); fCondOut = signal('Good'); fRemarks = signal('');
  bulkIds = signal<{ assetId: string; code: string }[]>([]);
  // check-in
  fRef = signal(''); fReturnedBy = signal(''); fActual = signal(localInput()); fRetLoc = signal(''); fCondIn = signal('Good'); fDamage = signal('');
  // extend
  extFor = signal<CheckOutBoardRow | null>(null); extDate = signal(''); extReason = signal('');

  readonly categories = computed(() => this.filterLists()?.categories ?? []);
  readonly types = computed(() => this.filterLists()?.assetTypes ?? []);
  readonly custodians = computed(() => this.filterLists()?.custodians ?? []);
  readonly statuses = computed(() => this.filterLists()?.statuses ?? []);

  readonly counts = computed(() => {
    const c = this.tabCounts(), s = this.summary();
    return { active: c?.active ?? 0, due: c?.dueToday ?? 0, overdue: c?.overdue ?? 0, history: c?.history ?? 0, all: c?.all ?? 0, summary: s };
  });
  readonly kpis = computed(() => {
    const s = this.summary(), v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Total Transactions', value: v(s?.totalTransactions), tone: 'purple' }, { label: 'Checked-Out (Active)', value: v(s?.checkedOutActive), tone: 'green' },
      { label: 'Checked-In', value: v(s?.checkedIn), tone: 'blue' }, { label: 'Due Today', value: v(s?.dueToday), tone: 'amber' },
      { label: 'Overdue', value: v(s?.overdue), tone: 'red' },
      { label: 'On-time Return Rate', value: s ? `${s.onTimeReturnRatePercent}%` : '–', tone: 'lilac' }
    ];
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  readonly availableAssets = computed(() => this.assetOpts().filter((a) => a.available));
  readonly refTx = computed(() => this.openTxs().find((t) => t.id === this.fRef()) ?? null);
  readonly allVisiblePicked = computed(() => this.rows().length > 0 && this.rows().every((t) => this.isPicked(t)));
  readonly tx = computed(() => this.details()?.transaction ?? null);
  /** Separate status dimensions for the selected asset. */
  readonly selDims = computed(() => {
    const d = this.details(), t = d?.transaction;
    const open = !!t && !t.checkedInAt;
    return {
      custody: open ? `Temporary – ${t!.checkedOutTo.custodianName}` : '–',
      reservation: t?.reservationNumber ?? 'None',
      availability: d ? (d.assetStatus === 'Available' ? 'Available' : `Unavailable (${d.assetStatus})`) : '–'
    };
  });
  readonly history = computed(() => (this.details()?.timeline ?? []).map((e) => ({
    title: e.title, when: e.at ? fmtDateTime(e.at) : '–', detail: [e.description, e.by && e.key !== 'checked-out' ? `By: ${e.by}` : ''].filter(Boolean).join(' | '), done: e.state === 'done'
  })));

  constructor() {
    this.api.boardFilters().subscribe({ next: (x) => this.filterLists.set(x), error: (e) => this.flash(mcError(e, 'Could not load the filter lists.')) });
    this.api.options().subscribe({ next: (x) => this.conditions.set(x.conditions), error: () => undefined });
    this.custody.options().subscribe({ next: (x) => { this.custodianTypes.set(x.custodianTypes); if (!this.fWhoType()) this.fWhoType.set(x.custodianTypes[0] ?? ''); }, error: () => undefined });
    this.loadSummary();
    this.load();
    this.loadFormLists();
  }

  // ---- loading ----
  private query(): CheckOutBoardQuery {
    const f = this.applied(), t = this.tab();
    return { tab: t === 'extensions' ? 'active' : t, category: f.category, assetType: f.type, custodian: f.custodian, status: f.status, date: f.range, search: this.search().trim() };
  }
  private loadSummary(): void { this.api.boardSummary().subscribe({ next: (s) => this.summary.set(s), error: () => this.summary.set(null) }); }
  load(): void {
    this.loading.set(true); this.error.set('');
    this.api.board(this.query(), this.page(), this.pageSize()).subscribe({
      next: (p) => {
        this.rows.set(p.rows); this.total.set(p.totalCount); this.tabCounts.set(p.tabCounts); this.page.set(p.page); this.loading.set(false);
        if (!this.selectedId() && p.rows.length) this.pick(p.rows[0]);
      },
      error: (e) => { this.rows.set([]); this.total.set(0); this.loading.set(false); this.error.set(mcError(e, 'Could not load the transactions.')); }
    });
  }
  private loadFormLists(): void {
    this.api.assetOptions('check-out').subscribe({
      next: (x) => { this.assetOpts.set(x); if (!this.availableAssets().some((a) => a.assetId === this.fAsset())) this.fAsset.set(this.availableAssets()[0]?.assetId ?? ''); },
      error: () => this.assetOpts.set([])
    });
    this.api.list({ status: 'Checked-Out' }).subscribe({
      next: (x) => { this.openTxs.set(x); if (!x.some((t) => t.id === this.fRef())) this.setRef(x[0]?.id ?? '', false); },
      error: () => this.openTxs.set([])
    });
  }
  private refresh(): void { this.loadSummary(); this.load(); this.loadFormLists(); if (this.selectedId()) this.loadDetails(this.selectedId()); }
  private loadDetails(id: string): void {
    this.detailsLoading.set(true); this.detailsError.set('');
    this.api.details(id).subscribe({
      next: (x) => { if (this.selectedId() === id) { this.details.set(x); this.detailsLoading.set(false); } },
      error: (e) => { this.details.set(null); this.detailsLoading.set(false); this.detailsError.set(mcError(e, 'Could not load the transaction details.')); }
    });
  }

  // ---- filters, tabs, paging ----
  upd(k: keyof Filters, v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); this.load(); }
  reset(): void { this.d.set({ ...NO_FILTERS }); this.applied.set({ ...NO_FILTERS }); this.search.set(''); this.page.set(1); this.load(); }
  onSearch(v: string): void {
    this.search.set(v); this.page.set(1);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.load(), 300);
  }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); if (t !== 'extensions') this.load(); }
  go(p: number): void { const n = Math.min(this.pages(), Math.max(1, p)); if (n !== this.page()) { this.page.set(n); this.load(); } }
  setPageSize(n: number): void { this.pageSize.set(n); this.page.set(1); this.load(); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  // ---- display helpers ----
  isActive(t: CheckOutBoardRow): boolean { return !t.checkedInAt; }
  isDue(t: CheckOutBoardRow): boolean { return t.isDueToday && t.status === 'Checked-Out'; }
  initials(n: string | null | undefined): string { return (n ?? '').replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  statusClass(s: string): string { return s === 'Checked-Out' ? 'ok' : s === 'Overdue' ? 'warn' : 'un'; }
  pick(t: CheckOutBoardRow): void {
    this.selectedId.set(t.transactionId);
    this.loadDetails(t.transactionId);
    if (this.isActive(t)) this.setRef(t.transactionId, false);
    else if (this.availableAssets().some((a) => a.assetId === t.assetId)) this.fAsset.set(t.assetId);
  }
  checkInRow(t: CheckOutBoardRow): void { this.pick(t); this.mode.set('in'); }

  // ---- bulk selection ----
  isPicked(t: CheckOutBoardRow): boolean { return this.picked().some((x) => x.transactionId === t.transactionId); }
  togglePick(t: CheckOutBoardRow): void { this.picked.update((l) => (this.isPicked(t) ? l.filter((x) => x.transactionId !== t.transactionId) : [...l, t])); }
  togglePickAll(): void {
    const ids = new Set(this.rows().map((t) => t.transactionId));
    this.picked.update((l) => (this.allVisiblePicked() ? l.filter((x) => !ids.has(x.transactionId)) : [...l.filter((x) => !ids.has(x.transactionId)), ...this.rows()]));
  }
  bulkCheckIn(): void {
    const sel = this.picked().filter((t) => this.isActive(t));
    if (!sel.length) { this.flash('Select active (checked-out) transactions for bulk check-in.'); return; }
    this.saving.set(true);
    this.api.checkInMany({ assetIds: sel.map((t) => t.assetId), checkedInAt: new Date().toISOString() }).subscribe({
      next: (done) => { this.saving.set(false); this.picked.set([]); this.flash(`${done.length} asset(s) checked in; availability restored.`); this.refresh(); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'Bulk check-in failed.')); }
    });
  }
  bulkCheckOut(): void {
    const avail = new Set(this.availableAssets().map((a) => a.assetId));
    const sel = this.picked().filter((t) => avail.has(t.assetId));
    const ids = [...new Map(sel.map((t) => [t.assetId, { assetId: t.assetId, code: t.assetCode }])).values()];
    if (!ids.length) { this.flash('Select returned / available assets for bulk check-out.'); return; }
    this.bulkIds.set(ids); this.mode.set('out'); this.picked.set([]);
    this.flash(`${ids.length} asset(s) loaded into the check-out form.`);
  }
  clearBulk(): void { this.bulkIds.set([]); }

  // ---- scanning ----
  scan(): void {
    const v = this.fScan().trim();
    if (!v) { this.flash('Scan the QR / barcode tag or type the Asset ID.'); return; }
    this.api.assetOptions('check-out', v, 20).subscribe({
      next: (list) => {
        const a = list.find((x) => x.assetCode.toUpperCase() === v.toUpperCase()) ?? (list.length === 1 ? list[0] : undefined);
        if (!a) { this.flash(`No asset found for tag "${v}".`); return; }
        if (a.available) {
          if (!this.assetOpts().some((x) => x.assetId === a.assetId)) this.assetOpts.update((l) => [a, ...l]);
          this.fAsset.set(a.assetId); this.mode.set('out'); this.flash(`Tag scanned: ${a.assetCode} – ready for check-out.`);
        } else if (a.openTransactionId) {
          this.setRef(a.openTransactionId); this.mode.set('in'); this.flash(`Tag scanned: ${a.assetCode} is checked out – switched to check-in.`);
        } else this.flash(`${a.assetCode} cannot be checked out: ${a.unavailableReason ?? 'not available'}.`);
      },
      error: (e) => this.flash(mcError(e, 'The tag could not be looked up.'))
    });
  }

  // ---- check-in helpers ----
  setRef(id: string, select = true): void {
    this.fRef.set(id);
    const t = this.openTxs().find((x) => x.id === id);
    this.fReturnedBy.set(t?.checkedOutTo.custodianName ?? '');
    if (t && select) { this.selectedId.set(id); this.loadDetails(id); }
  }

  // ---- extensions ----
  openExtend(t: CheckOutBoardRow): void {
    if (!this.isActive(t)) return;
    this.extFor.set(t); this.extReason.set('');
    this.extDate.set(localInput(new Date(Math.max(Date.now(), Date.parse(t.expectedReturnAt)) + 86_400_000)));
  }
  submitExtend(): void {
    const t = this.extFor(), iso = toIso(this.extDate()), why = this.extReason().trim();
    if (!t) return;
    if (!iso || !why) { this.flash('Enter the new return date and a reason.'); return; }
    this.saving.set(true);
    this.api.extend(t.transactionId, { newExpectedReturnAt: iso, reason: why }).subscribe({
      next: (x) => { this.saving.set(false); this.extFor.set(null); this.flash(`${x.transactionNumber} extended – now due ${fmtDateTime(x.expectedReturnAt)}.`); this.refresh(); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The return date could not be extended.')); }
    });
  }

  cancel(): void { this.fPurpose.set(''); this.fRemarks.set(''); this.bulkIds.set([]); this.fDamage.set(''); }
  submit(): void {
    if (this.mode() === 'in') { this.submitIn(); return; }
    const who = this.fWho().trim(), purpose = this.fPurpose().trim(), expected = toIso(this.fReturn());
    if (!who || !this.fWhoType() || !purpose) { this.flash('Fill custodian, custodian type and purpose.'); return; }
    if (!expected) { this.flash('Enter the expected return date & time.'); return; }
    const ids = this.bulkIds().length ? this.bulkIds().map((x) => x.assetId) : this.fAsset() ? [this.fAsset()] : [];
    if (!ids.length) { this.flash('Select an asset to check out.'); return; }
    const loc: CheckOutLocation | null = this.fLoc().trim() ? { name: this.fLoc().trim() } : null;
    this.saving.set(true);
    this.api.checkOut({ assetIds: ids, checkedOutTo: { custodianType: this.fWhoType(), custodianName: who }, expectedReturnAt: expected, location: loc,
      purpose, remarks: this.fRemarks().trim() || null, conditionOut: this.fCondOut() || null }).subscribe({
      next: (created) => {
        this.saving.set(false); this.bulkIds.set([]);
        if (created[0]) { this.selectedId.set(created[0].id); }
        this.flash(`${created.map((c) => c.assetCode ?? c.assetId).join(', ')} checked out to ${who} – temporary custody set, asset(s) marked unavailable.`);
        this.refresh();
      },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The check-out could not be saved.')); }
    });
  }
  private submitIn(): void {
    const t = this.refTx();
    if (!t) { this.flash('Select an active Check-Out Reference.'); return; }
    if (!this.fReturnedBy().trim()) { this.flash('Fill Returned By.'); return; }
    const loc: CheckOutLocation | null = this.fRetLoc().trim() ? { name: this.fRetLoc().trim() } : null;
    this.saving.set(true);
    this.api.checkIn(t.id, { checkedInAt: toIso(this.fActual()), returnedBy: this.fReturnedBy().trim(), conditionIn: this.fCondIn() || null,
      returnLocation: loc, remarks: this.fDamage().trim() || null }).subscribe({
      next: (x) => {
        this.saving.set(false); this.selectedId.set(x.id);
        this.flash(`${x.assetCode ?? x.assetId} checked in${x.returnedOnTime === false ? ' (late)' : ''} – availability restored.`);
        this.fDamage.set(''); this.fCondIn.set('Good'); this.fActual.set(localInput());
        this.refresh();
      },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The check-in could not be saved.')); }
    });
  }
  exportBoard(): void {
    this.api.exportBoard(this.query()).subscribe({
      next: (res) => mcSaveFile(res.body!, res.headers.get('Content-Disposition'), `check-out-check-in-${this.query().tab}.csv`),
      error: (e) => this.flash(mcError(e, 'The export could not be downloaded.'))
    });
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
