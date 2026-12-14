import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError, mcSaveFile } from '../mc-api';
import { CustodyApi, CustodyTimelineEntry, fmtDate, fmtDateTime, localInput, toIso } from '../custody-management/custody.api';
import { CheckOut, CheckOutApi, CheckOutAssetOption } from '../check-out-check-in/check-out.api';

/**
 * Temporary Asset Transfer is backed by check-outs (/api/check-outs): each check-out lends the asset to a borrower
 * until an expected return date and opens Temporary custody. Approval, transit, gate pass and reminder steps have
 * no API yet, so a transfer goes straight from issue (check-out) to on loan and returned (check-in).
 */
type Status = 'On Loan' | 'Extended' | 'Overdue' | 'Returned';
type Dialog = '' | 'new' | 'ext' | 'ret';
interface NewForm { assetId: string; custodianType: string; borrower: string; to: string; expected: string; condition: string; purpose: string; }

const STEPS = ['Issued (Checked-Out)', 'On Loan', 'Returned'];
const STATUSES: Status[] = ['On Loan', 'Extended', 'Overdue', 'Returned'];
const DAY = 86_400_000;

const emptyForm = (): NewForm => ({ assetId: '', custodianType: '', borrower: '', to: '', expected: localInput(new Date(Date.now() + 7 * DAY)), condition: 'Good', purpose: '' });

@Component({
  selector: 'app-temporary-transfer',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './temporary-transfer.html',
  styleUrls: ['../mc-shared.css', './temporary-transfer.css']
})
export class TemporaryTransfer {
  private readonly api = inject(CheckOutApi);
  private readonly custody = inject(CustodyApi);

  readonly steps = STEPS;
  readonly statuses = STATUSES;
  readonly todayLabel = fmtDate(new Date().toISOString());
  readonly fmtD = fmtDate;
  readonly fmtDT = fmtDateTime;

  readonly rows = signal<CheckOut[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly assets = signal<CheckOutAssetOption[]>([]);
  readonly conds = signal<string[]>([]);
  readonly custodianTypes = signal<string[]>([]);
  readonly timeline = signal<CustodyTimelineEntry[]>([]);

  fromF = signal(''); toF = signal(''); statusF = signal<Status | ''>(''); q = signal('');
  selectedId = signal(''); toast = signal(''); dialog = signal<Dialog>(''); saving = signal(false);
  nf = signal<NewForm>(emptyForm()); nfTried = signal(false);
  extDate = signal(''); extReason = signal('');
  retCond = signal('Good'); retNotes = signal(''); retBy = signal('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  /** Rows after every filter except status — status strip counts come from here. */
  private readonly base = computed(() => {
    const from = this.fromF(), to = this.toF();
    return this.rows().filter((r) => { const d = r.checkedOutAt.slice(0, 10); return (!from || d >= from) && (!to || d <= to); });
  });
  readonly strip = computed(() => STATUSES.map((s) => ({ status: s, n: this.base().filter((r) => this.statusOf(r) === s).length })));
  readonly filtered = computed(() => {
    const st = this.statusF();
    const rank = (r: CheckOut): number => { const s = this.statusOf(r); return s === 'Overdue' ? 0 : s === 'Returned' ? 2 : 1; };
    return this.base().filter((r) => !st || this.statusOf(r) === st)
      .sort((a, b) => rank(a) - rank(b) || a.expectedReturnAt.localeCompare(b.expectedReturnAt));
  });

  readonly kpis = computed(() => {
    const rows = this.rows(), month = new Date().toISOString().slice(0, 7);
    const active = rows.filter((r) => this.isActive(r));
    const week = active.filter((r) => { const d = this.daysLeft(r); return d >= 0 && d <= 7; });
    const done = rows.filter((r) => !!r.checkedInAt);
    const avg = done.length ? done.reduce((s, r) => s + (Date.parse(r.checkedInAt!) - Date.parse(r.checkedOutAt)) / DAY, 0) / done.length : null;
    return [
      { label: 'Active Loans', value: String(active.length), tone: 'purple' },
      { label: 'Due This Week', value: String(week.length), tone: 'amber' },
      { label: 'Overdue', value: String(active.filter((r) => r.isOverdue).length), tone: 'red' },
      { label: 'Extended Loans', value: String(active.filter((r) => r.extensions.length).length), tone: 'blue' },
      { label: 'Returned This Month', value: String(done.filter((r) => r.checkedInAt!.startsWith(month)).length), tone: 'green' },
      { label: 'Avg Loan Duration', value: avg === null ? '–' : `${avg.toFixed(1)} d`, tone: 'lilac' }
    ];
  });

  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  readonly availableAssets = computed(() => this.assets().filter((a) => a.available));
  readonly nfErrors = computed(() => {
    const f = this.nf(), e: string[] = [];
    if (!f.assetId) e.push('asset');
    if (!f.borrower.trim()) e.push('borrower');
    if (!f.custodianType) e.push('type');
    if (!f.purpose.trim()) e.push('purpose');
    if (!f.expected || Date.parse(f.expected) <= Date.now()) e.push('expected');
    return e;
  });

  constructor() {
    this.api.options().subscribe({ next: (x) => this.conds.set(x.conditions), error: () => undefined });
    this.custody.options().subscribe({ next: (x) => this.custodianTypes.set(x.custodianTypes), error: () => undefined });
    this.load();
  }

  load(): void {
    this.loading.set(true); this.error.set('');
    this.api.list({ search: this.q().trim() }).subscribe({
      next: (x) => { this.rows.set(x); this.loading.set(false); },
      error: (e) => { this.rows.set([]); this.loading.set(false); this.error.set(mcError(e, 'Could not load the temporary transfers.')); }
    });
  }
  onSearch(v: string): void { this.q.set(v); clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => this.load(), 300); }

  // ---- derived per-row values ----
  statusOf(r: CheckOut): Status { return r.checkedInAt ? 'Returned' : r.isOverdue ? 'Overdue' : r.extensions.length ? 'Extended' : 'On Loan'; }
  isActive(r: CheckOut): boolean { return !r.checkedInAt; }
  daysLeft(r: CheckOut): number { return Math.floor((Date.parse(r.expectedReturnAt) - Date.now()) / DAY); }
  /** Badge for the days remaining / overdue column. */
  due(r: CheckOut): { text: string; cls: string } {
    if (r.checkedInAt) {
      const late = Math.ceil((Date.parse(r.checkedInAt) - Date.parse(r.expectedReturnAt)) / DAY);
      return r.returnedOnTime === false ? { text: `Returned ${Math.max(1, late)}d late`, cls: 'warn' } : { text: 'Returned on time', cls: 'ok' };
    }
    if (r.isOverdue) return { text: `${Math.max(1, Math.ceil((Date.now() - Date.parse(r.expectedReturnAt)) / DAY))}d overdue`, cls: 'bad' };
    const d = this.daysLeft(r);
    if (d === 0) return { text: 'Due today', cls: 'warn' };
    return { text: `${d}d left`, cls: d <= 3 ? 'warn' : 'ok' };
  }
  stCls(s: Status): string { return s === 'On Loan' ? 'ol' : s === 'Extended' ? 'ex' : s === 'Overdue' ? 'od' : 'rt'; }
  condCls(c: string | null): string { return c ? c.toLowerCase() : 'none'; }
  stepCls(r: CheckOut, i: number): string {
    const idx = r.checkedInAt ? 2 : 1;
    if (r.checkedInAt || i < idx) return 'done';
    return i === idx ? 'cur' : 'todo';
  }
  borrowerOrg(r: CheckOut): string { return r.checkedOutTo.departmentName ?? r.checkedOutTo.custodianType; }

  view(id: string): void {
    this.selectedId.set(id); this.timeline.set([]);
    this.api.details(id).subscribe({ next: (d) => { if (this.selectedId() === id) this.timeline.set([...d.timeline].reverse()); }, error: () => this.timeline.set([]) });
  }
  close(): void { this.selectedId.set(''); }
  resetFilters(): void { this.fromF.set(''); this.toF.set(''); this.statusF.set(''); if (this.q()) { this.q.set(''); this.load(); } }
  pickStatus(s: Status): void { this.statusF.set(this.statusF() === s ? '' : s); }

  // ---- new transfer (check-out) ----
  openNew(): void {
    const f = emptyForm();
    f.custodianType = this.custodianTypes()[0] ?? '';
    this.nf.set(f); this.nfTried.set(false); this.dialog.set('new');
    this.api.assetOptions('check-out').subscribe({ next: (x) => this.assets.set(x), error: (e) => this.flash(mcError(e, 'Could not load the assets.')) });
  }
  setNf<K extends keyof NewForm>(k: K, v: NewForm[K]): void { this.nf.update((f) => ({ ...f, [k]: v })); }
  bad(field: string): boolean { return this.nfTried() && this.nfErrors().includes(field); }
  submitNew(): void {
    this.nfTried.set(true);
    const f = this.nf();
    if (this.nfErrors().length) { this.flash('Complete the highlighted fields (expected return must be in the future).'); return; }
    this.saving.set(true);
    this.api.checkOut({ assetIds: [f.assetId], checkedOutTo: { custodianType: f.custodianType, custodianName: f.borrower.trim() }, expectedReturnAt: toIso(f.expected)!,
      location: f.to.trim() ? { name: f.to.trim() } : null, purpose: f.purpose.trim(), conditionOut: f.condition || null }).subscribe({
      next: (created) => {
        this.saving.set(false); this.dialog.set('');
        this.flash(`${created[0]?.transactionNumber ?? 'Transfer'} issued to ${f.borrower.trim()} – temporary custody opened.`);
        this.load();
        if (created[0]) this.view(created[0].id);
      },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The temporary transfer could not be created.')); }
    });
  }

  // ---- lifecycle actions ----
  openExt(): void { const s = this.sel(); if (!s) return; this.extDate.set(localInput(new Date(Math.max(Date.now(), Date.parse(s.expectedReturnAt)) + 7 * DAY))); this.extReason.set(''); this.dialog.set('ext'); }
  submitExt(): void {
    const s = this.sel(), d = toIso(this.extDate()), why = this.extReason().trim();
    if (!s) return;
    if (!d || Date.parse(d) <= Date.parse(s.expectedReturnAt)) { this.flash('New return date must be after the current expected return.'); return; }
    if (!why) { this.flash('Enter a reason for the extension.'); return; }
    this.saving.set(true);
    this.api.extend(s.id, { newExpectedReturnAt: d, reason: why }).subscribe({
      next: (x) => { this.saving.set(false); this.dialog.set(''); this.flash(`${x.transactionNumber} extended to ${fmtDate(x.expectedReturnAt)}.`); this.load(); this.view(x.id); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The loan could not be extended.')); }
    });
  }
  openRet(): void { const s = this.sel(); this.retCond.set(s?.conditionOut ?? 'Good'); this.retNotes.set(''); this.retBy.set(s?.checkedOutTo.custodianName ?? ''); this.dialog.set('ret'); }
  submitRet(): void {
    const s = this.sel(), notes = this.retNotes().trim(), c = this.retCond();
    if (!s) return;
    if ((c === 'Poor' || c === 'Damaged') && !notes) { this.flash('Describe the damage / condition issue.'); return; }
    this.saving.set(true);
    this.api.checkIn(s.id, { checkedInAt: new Date().toISOString(), returnedBy: this.retBy().trim() || null, conditionIn: c || null, remarks: notes || null }).subscribe({
      next: (x) => { this.saving.set(false); this.dialog.set(''); this.flash(`${x.transactionNumber} returned${x.returnedOnTime === false ? ' late' : ''}.`); this.load(); this.view(x.id); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The return could not be confirmed.')); }
    });
  }
  exportList(): void {
    this.api.exportBoard({ tab: 'all', search: this.q().trim() }).subscribe({
      next: (res) => mcSaveFile(res.body!, res.headers.get('Content-Disposition'), 'temporary-transfers.csv'),
      error: (e) => this.flash(mcError(e, 'The export could not be downloaded.'))
    });
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3000); }
}
