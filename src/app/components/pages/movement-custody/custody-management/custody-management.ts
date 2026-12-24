import { Component, computed, inject, signal } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin, of } from 'rxjs';
import { switchMap } from 'rxjs/operators';
import { RowMenu } from '../row-menu/row-menu';
import { mcError, mcSaveFile } from '../mc-api';
import { CheckOutApi, CheckOutAssetOption } from '../check-out-check-in/check-out.api';
import { ComplianceDashboard, CustodyComplianceApi } from '../custody-compliance/compliance.api';
import {
  CustodyActionInfo, CustodyApi, CustodyBoardFilters, CustodyBoardQuery, CustodyBoardRow, CustodyBoardSummary, CustodyBoardTab,
  CustodyBoardTabCounts, CustodyDetails, CustodyOptions, CustodyRecord, Custodian, CustodyConfirmationResult, HandoverEvidenceResult, fmtDate, fmtDateTime, localInput, toIso
} from './custody.api';

/** Files picked in the Capture Evidence dialog. */
interface EvidenceFiles { sender: File | null; receiver: File | null; photos: File[]; }

type Tab = CustodyBoardTab;
type Dialog = '' | 'assign' | 'handover' | 'extend' | 'return' | 'release' | 'edit';
type StepState = 'done' | 'cur' | 'todo';
interface Step { title: string; note: string; state: StepState; }
/** One line of the chain-of-custody ledger: one custody record of the asset. */
interface ChainRow {
  seq: number; txn: string; from: string; fromType: string; to: string; toType: string; custodyType: string; date: string;
  reason: string; condition: string; receivedBy: string; acceptance: 'Accepted' | 'Pending'; acceptedAt: string; accountable: string; open: boolean;
}
/** Fields of the custody dialogs (assign, transfer, extend, check-in, release, edit). */
interface CForm {
  assetId: string; custodianType: string; custodianName: string; custodianCode: string; department: string; custodyType: string;
  purpose: string; condition: string; when: string; expected: string; reason: string; remarks: string;
}
interface Filters { category: string; type: string; custodian: string; status: string; location: string; range: string; }

const DAY = 86_400_000;
const NO_FILTERS: Filters = { category: '', type: '', custodian: '', status: '', location: '', range: '' };
const OPEN = ['In Custody', 'Pending Handover', 'Overdue'];
const ICONS: Record<string, string> = { transfer: '⇄', handover: '🤝', 'check-out': '↦', 'check-in': '↤', extend: '📅', release: '👤', history: '🕘', report: '⬇' };
/** What each custodian / custody type means; types without a description are listed by name only. */
const CUSTODIAN_DESC: Record<string, string> = {
  Employee: 'An individual employee holds the asset.',
  Department: 'A department or store holds the asset; the store keeper signs for it.',
  Vendor: 'An external vendor, service provider or carrier holds the asset.',
  Other: 'Any other holder, e.g. a team or contractor.'
};
const CUSTODY_DESC: Record<string, string> = {
  Permanent: 'Open-ended custody, no expected return date.',
  Temporary: 'Custody until an expected return date (overdue after it).',
  Transit: 'Carrier / driver holds the asset while it moves between locations.',
  External: 'Asset is with an outside party (repair, calibration, loan).'
};
const emptyForm = (): CForm => ({
  assetId: '', custodianType: '', custodianName: '', custodianCode: '', department: '', custodyType: '',
  purpose: '', condition: '', when: localInput(), expected: '', reason: '', remarks: ''
});

@Component({
  selector: 'app-custody-management',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './custody-management.html',
  styleUrls: ['../mc-shared.css', './custody-management.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class CustodyManagement {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  private readonly api = inject(CustodyApi);
  private readonly checkOuts = inject(CheckOutApi);
  private readonly complianceApi = inject(CustodyComplianceApi);
  /** Custody Compliance KPIs (invalid custodians, open discrepancies) for the definition panel. */
  readonly complianceDash = signal<ComplianceDashboard | null>(null);

  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;

  // ---- data from the service ----
  readonly summary = signal<CustodyBoardSummary | null>(null);
  readonly filterLists = signal<CustodyBoardFilters | null>(null);
  readonly options = signal<CustodyOptions | null>(null);
  readonly rows = signal<CustodyBoardRow[]>([]);
  readonly total = signal(0);
  readonly tabCounts = signal<CustodyBoardTabCounts | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly details = signal<CustodyDetails | null>(null);
  readonly detailsLoading = signal(false);
  readonly detailsError = signal('');
  readonly chain = signal<CustodyRecord[]>([]);
  readonly assetOptions = signal<CheckOutAssetOption[]>([]);

  readonly stepTitles = ['Custody Assigned', 'Receiver Accepts', 'Custody Closed'];

  d = signal<Filters>({ ...NO_FILTERS });
  applied = signal<Filters>({ ...NO_FILTERS });
  search = signal(''); tab = signal<Tab>('register'); pageSize = signal(5); page = signal(1); selectedId = signal(''); toast = signal('');
  dialog = signal<Dialog>(''); f = signal<CForm>(emptyForm()); saving = signal(false); formError = signal('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  // ---- handover evidence (CR-04) and secondary custodian (CR-05) ----
  /** The custody record API does not return these yet, so only what was saved here (per record id) is shown. */
  readonly savedEvidence = signal<Record<string, HandoverEvidenceResult>>({});
  readonly savedSecondary = signal<Record<string, Custodian | null>>({});
  evDialog = signal(false); evFiles = signal<EvidenceFiles>({ sender: null, receiver: null, photos: [] });
  secDialog = signal(false); secUser = signal(''); secRemarks = signal('');
  /** Re-confirmations saved here (the record API does not return them). */
  readonly savedConfirm = signal<Record<string, CustodyConfirmationResult>>({});
  confDialog = signal(false); confCondition = signal(''); confRemarks = signal('');
  readonly lastConfirm = computed(() => { const r = this.rec(); const c = r ? this.savedConfirm()[r.id] : undefined; return c ? c.confirmations[c.confirmations.length - 1] ?? null : null; });
  readonly evidence = computed(() => { const r = this.rec(); return r ? this.savedEvidence()[r.id] ?? null : null; });
  readonly secondary = computed(() => { const r = this.rec(); return r && r.id in this.savedSecondary() ? { known: true, c: this.savedSecondary()[r.id] } : { known: false, c: null }; });

  readonly kpis = computed(() => {
    const s = this.summary(), v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Assets Under Custody', value: v(s?.assetsUnderCustody), tone: 'purple' }, { label: 'Active Custodians', value: v(s?.activeCustodians), tone: 'green' },
      { label: 'Custody Transfers (MTD)', value: v(s?.custodyTransfersThisMonth), tone: 'blue' }, { label: 'Overdue Returns', value: v(s?.overdueReturns), tone: 'amber' },
      { label: 'Custody Exceptions', value: v(s?.custodyExceptions), tone: 'red' }, { label: 'Custody Compliance', value: s ? `${s.custodyCompliancePercent}%` : '–', tone: 'lilac' }
    ];
  });
  readonly categories = computed(() => this.filterLists()?.categories ?? []);
  readonly types = computed(() => this.filterLists()?.assetTypes ?? []);
  readonly custodians = computed(() => this.filterLists()?.custodians ?? []);
  readonly locations = computed(() => this.filterLists()?.locations ?? []);
  readonly statuses = computed(() => this.filterLists()?.statuses ?? []);
  readonly custodianTypes = computed(() => (this.options()?.custodianTypes ?? []).map((t) => ({ name: t, desc: CUSTODIAN_DESC[t] ?? '' })));
  readonly custodyTypes = computed(() => (this.options()?.custodyTypes ?? []).map((t) => ({ name: t, desc: CUSTODY_DESC[t] ?? '' })));

  readonly counts = computed(() => {
    const c = this.tabCounts();
    return { register: c?.register ?? 0, handover: c?.pendingHandover ?? 0, transfers: c?.transfers ?? 0, overdue: c?.overdue ?? 0, history: c?.history ?? 0 };
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  /** The selected board row (row data such as "transferred from" is only on the board). */
  readonly selRow = computed(() => this.rows().find((r) => r.custodyId === this.selectedId()) ?? null);
  readonly rec = computed(() => this.details()?.record ?? null);
  readonly isOpen = computed(() => this.rec()?.status === 'Checked Out');

  /** Custody workflow of the selected record: assigned (check-out / handover), accepted by the custodian, closed. */
  readonly workflow = computed<Step[]>(() => {
    const r = this.rec();
    if (!r) return [];
    const closed = r.status !== 'Checked Out';
    return [
      { title: this.stepTitles[0], note: `By ${r.checkedOutBy ?? '–'} · ${fmtDateTime(r.checkedOutAt)}`, state: 'done' },
      { title: this.stepTitles[1], note: r.acknowledged ? `Accepted ${fmtDateTime(r.acknowledgedAt)}` : `Awaiting ${r.custodian.custodianName}`, state: r.acknowledged || closed ? 'done' : 'cur' },
      { title: this.stepTitles[2], note: closed ? `${r.status} ${fmtDateTime(r.returnedAt)}` : 'Open', state: closed ? 'done' : 'todo' }
    ];
  });

  /** Full chain of custody of the selected asset (every custody record), newest first. */
  readonly chainRows = computed<ChainRow[]>(() => {
    const list = [...this.chain()].sort((a, b) => Date.parse(a.checkedOutAt) - Date.parse(b.checkedOutAt));
    const byId = new Map(list.map((x) => [x.id, x]));
    return list.map((x, i): ChainRow => {
      const prev = x.previousCustodyId ? byId.get(x.previousCustodyId) : undefined;
      const from = prev ? prev.custodian.custodianName : `Issued by ${x.checkedOutBy ?? '–'}`;
      const open = x.status === 'Checked Out' && !x.acknowledged;
      return {
        seq: i + 1, txn: x.custodyNumber, from, fromType: prev?.custodian.custodianType ?? '', to: x.custodian.custodianName, toType: x.custodian.custodianType,
        custodyType: x.custodyType ?? '–', date: fmtDateTime(x.checkedOutAt), reason: x.purpose ?? '–', condition: x.conditionOut ?? '–',
        receivedBy: x.acknowledged ? x.custodian.custodianName : '–', acceptance: x.acknowledged ? 'Accepted' : 'Pending',
        acceptedAt: fmtDateTime(x.acknowledgedAt), accountable: x.acknowledged || !prev ? x.custodian.custodianName : prev.custodian.custodianName, open
      };
    }).reverse();
  });

  /** Custody compliance of the records matching the filters (counts of the board tabs). */
  readonly compliance = computed(() => {
    const c = this.counts();
    const d = this.complianceDash();
    return { total: c.register, acknowledged: Math.max(0, c.register - c.handover), overdue: c.overdue, pct: this.summary()?.custodyCompliancePercent, invalid: d?.invalidCustodians, discrepancies: d?.openDiscrepancies };
  });

  /** Custody timeline of the selected record, newest first (the expected return, when upcoming, comes first). */
  readonly timeline = computed(() => {
    const items = [...(this.details()?.timeline ?? [])].reverse();
    const firstDone = items.findIndex((e) => e.state === 'done');
    return items.map((e, i) => ({
      title: e.title, when: fmtDateTime(e.at), note: [e.description, e.by ? `By ${e.by}` : ''].filter(Boolean).join(' | '),
      cur: i === firstDone, upcoming: e.state !== 'done'
    }));
  });
  readonly actions = computed(() => this.details()?.actions ?? []);

  constructor() {
    this.api.boardFilters().subscribe({ next: (x) => this.filterLists.set(x), error: (e) => this.flash(mcError(e, 'Could not load the filter lists.')) });
    this.api.options().subscribe({ next: (x) => this.options.set(x), error: () => undefined });
    this.loadSummary();
    this.load();
  }

  // ---- loading ----
  private query(): CustodyBoardQuery {
    const f = this.applied();
    return { tab: this.tab(), category: f.category, assetType: f.type, custodian: f.custodian, status: f.status, location: f.location, date: f.range, search: this.search().trim() };
  }
  private loadSummary(): void {
    this.api.boardSummary().subscribe({ next: (s) => this.summary.set(s), error: () => this.summary.set(null) });
    this.complianceApi.dashboard().subscribe({ next: (d) => this.complianceDash.set(d), error: () => this.complianceDash.set(null) });
  }
  load(): void {
    this.loading.set(true); this.error.set('');
    this.api.board(this.query(), this.page(), this.pageSize()).subscribe({
      next: (p) => {
        this.rows.set(p.rows); this.total.set(p.totalCount); this.tabCounts.set(p.tabCounts); this.page.set(p.page); this.loading.set(false);
        const keep = p.rows.find((r) => r.custodyId === this.selectedId());
        if (keep) this.loadDetails(keep.custodyId);
        else if (p.rows.length) this.select(p.rows[0]);
        else if (!this.selectedId()) this.details.set(null);
      },
      error: (e) => { this.rows.set([]); this.total.set(0); this.loading.set(false); this.error.set(mcError(e, 'Could not load custody records.')); }
    });
  }
  private refresh(): void { this.loadSummary(); this.load(); }

  select(r: CustodyBoardRow): void {
    this.selectedId.set(r.custodyId);
    this.loadDetails(r.custodyId);
    this.chain.set([]);
    this.api.historyForAsset(r.assetId).subscribe({ next: (x) => this.chain.set(x), error: () => this.chain.set([]) });
  }
  private loadDetails(id: string): void {
    this.detailsLoading.set(true); this.detailsError.set('');
    this.api.details(id).subscribe({
      next: (x) => { if (this.selectedId() === id) { this.details.set(x); this.detailsLoading.set(false); } },
      error: (e) => { this.details.set(null); this.detailsLoading.set(false); this.detailsError.set(mcError(e, 'Could not load the custody details.')); }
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
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); this.load(); }
  go(p: number): void { const n = Math.min(this.pages(), Math.max(1, p)); if (n !== this.page()) { this.page.set(n); this.load(); } }
  setPageSize(n: number): void { this.pageSize.set(n); this.page.set(1); this.load(); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  // ---- display helpers ----
  /** Whole days past the expected return date (0 if not overdue). */
  overdueDays(expected: string | null | undefined, open = true): number {
    if (!expected || !open) return 0;
    const diff = Date.now() - Date.parse(expected);
    return diff > 0 ? Math.max(1, Math.floor(diff / DAY)) : 0;
  }
  initials(n: string | null | undefined): string { return (n ?? '').replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  isOpenStatus(s: string): boolean { return OPEN.includes(s); }
  statusClass(s: string | null | undefined): string { return s === 'In Custody' ? 'ok' : s === 'Overdue' ? 'warn' : s === 'Pending Handover' ? 'pend' : 'un'; }
  typeClass(t: string | null | undefined): string { return t === 'Permanent' ? 'perm' : t === 'Temporary' ? 'temp' : t === 'External' || t === 'Loan' ? 'ext' : 'trans'; }
  ctClass(t: string | null | undefined): string { return t === 'Employee' ? 'ct-p' : t === 'Department' ? 'ct-d' : t === 'Vendor' ? 'ct-v' : 'ct-t'; }
  actionIcon(a: CustodyActionInfo): string { return ICONS[a.key] ?? '•'; }

  // ---- actions ----
  act(a: CustodyActionInfo): void {
    if (!a.enabled) { this.flash(a.disabledReason ?? `${a.label} is not available.`); return; }
    switch (a.key) {
      case 'transfer': this.open('handover'); break;
      case 'handover': this.acknowledge(); break;
      case 'check-out': this.open('assign', this.rec()?.assetId); break;
      case 'check-in': this.open('return'); break;
      case 'extend': this.open('extend'); break;
      case 'release': this.open('release'); break;
      case 'history': { const r = this.selRow(); this.search.set(r?.assetCode ?? ''); this.setTab('history'); break; }
      case 'report': this.downloadReport(); break;
    }
  }
  /** Assign Custody (header). Transfer Custody needs an open, selected record. */
  open(kind: Dialog, assetId = ''): void {
    const r = this.rec();
    if (kind !== 'assign' && (!r || !this.isOpen())) { this.flash('Select an open custody record first.'); return; }
    const f = emptyForm();
    f.custodianType = this.options()?.custodianTypes[0] ?? '';
    f.condition = 'Good';
    if (kind === 'assign') {
      f.assetId = assetId;
      this.checkOuts.assetOptions('check-out').subscribe({ next: (x) => this.assetOptions.set(x), error: (e) => this.formError.set(mcError(e, 'Could not load the assets.')) });
    } else if (r) {
      f.custodyType = r.custodyType ?? '';
      f.purpose = r.purpose ?? '';
      f.expected = r.expectedReturnDate ? localInput(new Date(r.expectedReturnDate)) : '';
      if (kind === 'edit') f.remarks = r.remarks ?? '';
      if (kind === 'extend') f.expected = '';
    }
    this.f.set(f); this.formError.set(''); this.dialog.set(kind);
  }
  edit(row: CustodyBoardRow): void {
    if (row.custodyId !== this.selectedId()) this.select(row);
    if (!this.isOpenStatus(row.status)) { this.flash(`${row.custodyNumber} is ${row.status} and cannot be edited.`); return; }
    if (this.details()?.record.id === row.custodyId) this.open('edit');
    else this.flash('Loading the record – try Edit again in a moment.');
  }
  setF<K extends keyof CForm>(k: K, v: CForm[K]): void { this.f.update((x) => ({ ...x, [k]: v })); }
  close(): void { this.dialog.set(''); }

  submit(): void {
    const kind = this.dialog(), f = this.f(), r = this.rec(), actions = this.actions();
    const custodian = (): Custodian => ({
      custodianType: f.custodianType, custodianName: f.custodianName.trim(), custodianCode: f.custodianCode.trim() || null, departmentName: f.department.trim() || null
    });
    const fail = (m: string) => this.formError.set(m);
    if ((kind === 'assign' || kind === 'handover') && (!f.custodianName.trim() || !f.custodianType)) { fail('Enter the custodian and custodian type.'); return; }
    if (kind === 'assign' && !f.assetId) { fail('Select an asset.'); return; }
    if (kind === 'extend' && (!f.expected || !f.reason.trim())) { fail('Enter the new expected return date and a reason.'); return; }
    if (kind === 'release' && !f.reason.trim()) { fail('Enter the reason for releasing custody.'); return; }

    /** Check-in and extend of a record opened by a check-out go through that check-out. */
    const managedId = (key: string): string | null => /^\/api\/check-outs\/([^/]+)\//.exec(actions.find((a) => a.key === key)?.path ?? '')?.[1] ?? null;
    const opt = (v: string) => v.trim() || null;
    let call: Observable<unknown>;
    switch (kind) {
      case 'assign': {
        const a = this.assetOptions().find((x) => x.assetId === f.assetId);
        call = this.api.checkOut({ assetId: f.assetId, assetTag: a?.assetCode ?? null, assetName: a?.assetName ?? null, custodian: custodian(), custodyType: opt(f.custodyType),
          purpose: opt(f.purpose), checkedOutAt: toIso(f.when), conditionOut: opt(f.condition), expectedReturnDate: toIso(f.expected), remarks: opt(f.remarks) });
        break;
      }
      case 'handover':
        call = this.api.handover(r!.id, { custodian: custodian(), custodyType: opt(f.custodyType), purpose: opt(f.purpose), handedOverAt: toIso(f.when),
          condition: opt(f.condition), expectedReturnDate: toIso(f.expected), remarks: opt(f.remarks) });
        break;
      case 'extend': {
        const co = managedId('extend');
        call = co ? this.checkOuts.extend(co, { newExpectedReturnAt: toIso(f.expected)!, reason: f.reason.trim() })
          : this.api.extend(r!.id, { newExpectedReturnDate: toIso(f.expected)!, reason: f.reason.trim() });
        break;
      }
      case 'return': {
        const co = managedId('check-in');
        call = co ? this.checkOuts.checkIn(co, { checkedInAt: toIso(f.when), conditionIn: opt(f.condition), remarks: opt(f.remarks) })
          : this.api.returnCustody(r!.id, { returnedAt: toIso(f.when), conditionIn: opt(f.condition), remarks: opt(f.remarks) });
        break;
      }
      case 'release':
        call = this.api.release(r!.id, { releasedAt: toIso(f.when), reason: f.reason.trim(), conditionIn: opt(f.condition), remarks: opt(f.remarks) });
        break;
      case 'edit':
        call = this.api.update(r!.id, { custodyType: opt(f.custodyType), purpose: opt(f.purpose), expectedReturnDate: toIso(f.expected), remarks: opt(f.remarks) });
        break;
      default: return;
    }
    const done: Record<string, string> = { assign: 'Custody assigned', handover: 'Custody transferred', extend: 'Custody extended', return: 'Asset checked in', release: 'Custody released', edit: 'Custody record updated' };
    this.saving.set(true); this.formError.set('');
    call.subscribe({
      next: (res) => {
        this.saving.set(false); this.dialog.set('');
        const created = res as Partial<CustodyRecord> | null;
        if ((kind === 'assign' || kind === 'handover') && created?.id) this.selectedId.set(created.id);
        this.flash(`${done[kind]}${created?.custodyNumber ? ` (${created.custodyNumber})` : ''}.`);
        this.refresh();
      },
      error: (e) => { this.saving.set(false); this.formError.set(mcError(e, 'The custody record could not be saved.')); }
    });
  }

  /** The custodian accepts the handover (acknowledge). */
  acknowledge(): void {
    const r = this.rec();
    if (!r) return;
    this.api.acknowledge(r.id).subscribe({
      next: () => { this.flash(`${r.custodyNumber}: accepted by ${r.custodian.custodianName}.`); this.refresh(); },
      error: (e) => this.flash(mcError(e, 'The handover could not be accepted.'))
    });
  }
  downloadReport(): void {
    const r = this.rec();
    if (!r) return;
    this.api.report(r.id).subscribe({
      next: (res) => mcSaveFile(res.body!, res.headers.get('Content-Disposition'), `custody-report-${r.custodyNumber}.csv`),
      error: (e) => this.flash(mcError(e, 'The report could not be downloaded.'))
    });
  }
  exportBoard(): void {
    this.api.exportBoard(this.query()).subscribe({
      next: (res) => mcSaveFile(res.body!, res.headers.get('Content-Disposition'), `custody-management-${this.tab()}.csv`),
      error: (e) => this.flash(mcError(e, 'The export could not be downloaded.'))
    });
  }

  // ---- handover evidence: files go to the Media service first, then their URLs to POST /{id}/evidence ----
  openEvidence(): void {
    if (!this.rec()) return;
    this.evFiles.set({ sender: null, receiver: null, photos: [] }); this.formError.set(''); this.evDialog.set(true);
  }
  pickEvidence(kind: 'sender' | 'receiver' | 'photos', input: HTMLInputElement): void {
    const files = Array.from(input.files ?? []);
    this.evFiles.update((f) => (kind === 'photos' ? { ...f, photos: files } : { ...f, [kind]: files[0] ?? null }));
  }
  saveEvidence(): void {
    const r = this.rec(), f = this.evFiles();
    if (!r) return;
    if (!f.sender && !f.receiver && !f.photos.length) { this.formError.set('Choose a signature or at least one photo.'); return; }
    const up = (file: File | null): Observable<string | null> => (file ? this.api.uploadEvidenceFile(file) : of(null));
    this.saving.set(true); this.formError.set('');
    forkJoin({ sender: up(f.sender), receiver: up(f.receiver), photos: f.photos.length ? forkJoin(f.photos.map((p) => this.api.uploadEvidenceFile(p))) : of([] as string[]) })
      .pipe(switchMap((u) => this.api.recordEvidence(r.id, {
        senderSignatureUrl: u.sender || null, receiverSignatureUrl: u.receiver || null, photoUrls: u.photos.filter(Boolean), source: 'Web'
      })))
      .subscribe({
        next: (res) => {
          this.saving.set(false); this.evDialog.set(false);
          this.savedEvidence.update((m) => ({ ...m, [r.id]: res }));
          this.flash(`${res.custodyNumber}: handover evidence saved${res.complete ? ' (complete)' : ' – still incomplete (both signatures and a photo are needed)'}.`);
          this.loadSummary();
        },
        error: (e) => { this.saving.set(false); this.formError.set(mcError(e, 'The evidence could not be saved.')); }
      });
  }

  // ---- periodic custody re-confirmation ----
  openConfirm(): void {
    if (!this.rec() || !this.isOpen()) { this.flash('Select an open custody record first.'); return; }
    this.confCondition.set(this.options()?.conditions[0] ?? ''); this.confRemarks.set(''); this.formError.set(''); this.confDialog.set(true);
  }
  saveConfirm(): void {
    const r = this.rec(), condition = this.confCondition().trim();
    if (!r) return;
    if (!condition) { this.formError.set("Give the asset's condition."); return; }
    this.saving.set(true); this.formError.set('');
    this.api.confirm(r.id, { condition, remarks: this.confRemarks().trim() || null }).subscribe({
      next: (res) => {
        this.saving.set(false); this.confDialog.set(false);
        this.savedConfirm.update((m) => ({ ...m, [r.id]: res }));
        this.flash(`${res.custodyNumber}: custody re-confirmed (${condition}).`);
        this.loadSummary();
      },
      error: (e) => { this.saving.set(false); this.formError.set(mcError(e, 'The custody could not be re-confirmed.')); }
    });
  }

  // ---- secondary custodian ----
  openSecondary(): void {
    if (!this.rec() || !this.isOpen()) { this.flash('Select an open custody record first.'); return; }
    this.secUser.set(''); this.secRemarks.set(''); this.formError.set(''); this.secDialog.set(true);
  }
  saveSecondary(): void {
    const r = this.rec(), user = this.secUser().trim();
    if (!r) return;
    if (!user) { this.formError.set('Enter the secondary custodian (user id, username or email).'); return; }
    this.saving.set(true); this.formError.set('');
    this.api.setSecondaryCustodian(r.id, user, this.secRemarks().trim() || null).subscribe({
      next: (res) => {
        this.saving.set(false); this.secDialog.set(false);
        this.savedSecondary.update((m) => ({ ...m, [r.id]: res.secondaryCustodian }));
        this.flash(`${res.custodyNumber}: secondary custodian ${res.secondaryCustodian?.custodianName ?? user} assigned.`);
        this.loadSummary();
      },
      error: (e) => { this.saving.set(false); this.formError.set(mcError(e, 'The secondary custodian could not be set.')); }
    });
  }
  removeSecondary(): void {
    const r = this.rec();
    if (!r || !window.confirm(`Remove the secondary custodian of ${r.custodyNumber}?`)) return;
    this.api.removeSecondaryCustodian(r.id).subscribe({
      next: () => { this.savedSecondary.update((m) => ({ ...m, [r.id]: null })); this.flash(`${r.custodyNumber}: secondary custodian removed.`); this.loadSummary(); },
      error: (e) => this.flash(mcError(e, 'The secondary custodian could not be removed.'))
    });
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
