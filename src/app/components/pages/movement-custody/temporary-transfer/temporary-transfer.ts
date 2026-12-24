import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError } from '../mc-api';
import { fmtDate, fmtDateTime, localInput, toIso } from '../custody-management/custody.api';
import { AssetMovementApi, MovementAssetOption } from '../movement-request/asset-movement.api';
import {
  TemporaryTransfer as Transfer, TemporaryTransferApi, TemporaryTransferOptions, TemporaryTransferRequest, TemporaryTransferSummary,
  TransferAssetSource, TransferBorrowerOption, TransferDestinationOption, TransferDestinationRequest, TransferBorrowerRequest, destinationTypeFor
} from './temporary-transfer.api';

/**
 * Temporary Asset Transfer, backed by /api/temporary-transfers. Saving a transfer creates its Movement Request (MR-…),
 * which carries the approval (Asset Movement › Approval); the transfer then goes Approved → issued (Active) →
 * Return Initiated → Returned, or is Rejected / Cancelled. Extensions are requested and decided here.
 * The asset picker uses the Movement Request asset list (/api/asset-movements/asset-options), as the transfer API has
 * no asset list of its own; "From" and availability come from /api/temporary-transfers/assets/{id}/source.
 */
type Dialog = '' | 'form' | 'issue' | 'iret' | 'ret' | 'ext' | 'xdec' | 'cancel' | 'del';
interface TForm {
  transferType: string; assetId: string;
  toSiteId: string; toZoneId: string; toId: string; toText: string;
  borrowerType: string; borrowerUserId: string; borrowerName: string; borrowerCompany: string; borrowerPhone: string; borrowerEmail: string;
  startDate: string; expectedReturnDate: string; purpose: string; gatePass: boolean;
}
interface HistoryEntry { at: string; title: string; detail: string; by: string | null; }

const STEPS = ['Requested', 'Approved', 'Issued (Active)', 'Return Initiated', 'Returned'];
const STEP_INDEX: Record<string, number> = { Requested: 0, Approved: 1, Active: 2, 'Return Initiated': 3, Returned: 4 };
const EXT_FILTER = 'Extension Requested';
const DAY = 86_400_000;

const today = (): string => localInput().slice(0, 10);
const addDays = (d: string, n: number): string => { const x = new Date(`${d}T00:00:00`); x.setDate(x.getDate() + n); return localInput(x).slice(0, 10); };
const emptyForm = (): TForm => ({
  transferType: '', assetId: '', toSiteId: '', toZoneId: '', toId: '', toText: '',
  borrowerType: 'Employee', borrowerUserId: '', borrowerName: '', borrowerCompany: '', borrowerPhone: '', borrowerEmail: '',
  startDate: today(), expectedReturnDate: addDays(today(), 7), purpose: '', gatePass: false
});

@Component({
  selector: 'app-temporary-transfer',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './temporary-transfer.html',
  styleUrls: ['../mc-shared.css', './temporary-transfer.css']
})
export class TemporaryTransfer {
  private readonly api = inject(TemporaryTransferApi);
  private readonly movements = inject(AssetMovementApi);
  private readonly route = inject(ActivatedRoute);

  readonly steps = STEPS;
  readonly extFilter = EXT_FILTER;
  readonly todayLabel = fmtDate(new Date().toISOString());
  readonly fmtD = fmtDate;
  readonly fmtDT = fmtDateTime;

  readonly rows = signal<Transfer[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly opts = signal<TemporaryTransferOptions | null>(null);
  readonly summary = signal<TemporaryTransferSummary | null>(null);
  readonly detail = signal<Transfer | null>(null);

  // filters: status, type and search go to the server; the start-date range filters the loaded rows
  fromF = signal(''); toF = signal(''); statusF = signal(''); typeF = signal(''); q = signal('');
  selectedId = signal(''); toast = signal(''); dialog = signal<Dialog>(''); saving = signal(false);
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  // new / edit form
  editId = signal('');
  f = signal<TForm>(emptyForm()); fTried = signal(false);
  readonly assetOpts = signal<MovementAssetOption[]>([]);
  readonly destOpts = signal<TransferDestinationOption[]>([]);
  readonly zoneOpts = signal<TransferDestinationOption[]>([]);
  readonly borrowerOpts = signal<TransferBorrowerOption[]>([]);
  readonly source = signal<TransferAssetSource | null>(null);
  readonly sourceErr = signal('');
  assetQ = signal(''); borrowerQ = signal('');
  private assetTimer: ReturnType<typeof setTimeout> | undefined;
  private borrowerTimer: ReturnType<typeof setTimeout> | undefined;
  private sourceTimer: ReturnType<typeof setTimeout> | undefined;
  private partyTimer: ReturnType<typeof setTimeout> | undefined;

  // action dialogs
  condition = signal(''); when = signal(''); remarks = signal(''); extDate = signal('');

  readonly filtered = computed(() => {
    const from = this.fromF(), to = this.toF();
    return this.rows().filter((r) => { const d = r.startDate.slice(0, 10); return (!from || d >= from) && (!to || d <= to); });
  });

  readonly kpis = computed(() => {
    const s = this.summary();
    const v = (n: number | undefined | null) => (s ? String(n ?? 0) : '–');
    return [
      { label: 'Pending Approval', value: v(s?.byStatus['Requested']), tone: 'amber' },
      { label: 'Active Loans', value: v(s?.activeLoans), tone: 'purple' },
      { label: 'Overdue', value: v(s?.overdue), tone: 'red' },
      { label: 'Extension Requests', value: v(s?.extensionsRequested), tone: 'blue' },
      { label: 'Returned This Month', value: v(s?.returnedThisMonth), tone: 'green' },
      { label: 'Avg Loan Duration', value: s?.averageLoanDays == null ? '–' : `${s.averageLoanDays.toFixed(1)} d`, tone: 'lilac' }
    ];
  });
  /** Status strip: the server's statuses (incl. Overdue) and pending extensions, counted by /summary. */
  readonly strip = computed(() => {
    const s = this.summary(), statuses = this.opts()?.statuses ?? [];
    return [...statuses.map((st) => ({ status: st, n: s?.byStatus[st] ?? 0 })), { status: EXT_FILTER, n: s?.extensionsRequested ?? 0 }];
  });

  readonly sel = computed(() => {
    const id = this.selectedId(), d = this.detail();
    return d && d.id === id ? d : this.rows().find((r) => r.id === id) ?? null;
  });
  readonly history = computed<HistoryEntry[]>(() => {
    const t = this.sel();
    if (!t) return [];
    const h: HistoryEntry[] = [];
    const add = (at: string | null | undefined, title: string, detail: string, by: string | null | undefined) => { if (at) h.push({ at, title, detail, by: by ?? null }); };
    add(t.requestedAt ?? t.createdAt, 'Requested', `${t.movementNumber} raised for approval`, t.requestedBy);
    add(t.approvedAt, 'Approved', t.movementNumber, t.approvedBy);
    add(t.issuedAt, 'Issued', [t.conditionOut ? `condition ${t.conditionOut}` : '', t.gatePass ? `gate pass ${t.gatePass.number}` : ''].filter(Boolean).join(' · '), t.issuedBy);
    for (const x of [...t.extensions, ...(t.pendingExtension ? [t.pendingExtension] : [])]) {
      add(x.requestedAt, 'Extension requested', `to ${fmtDate(x.requestedReturnDate)} · ${x.reason}`, x.requestedBy);
      add(x.decidedAt, `Extension ${x.status.toLowerCase()}`, x.remarks ?? '', x.decidedBy);
    }
    add(t.returnInitiatedAt, 'Return initiated', '', null);
    add(t.returnedAt, 'Returned', [t.conditionIn ? `condition ${t.conditionIn}` : '', t.returnRemarks ?? ''].filter(Boolean).join(' · '), t.returnedBy);
    add(t.cancelledAt, 'Cancelled', t.cancelReason ?? '', null);
    return h.sort((a, b) => b.at.localeCompare(a.at));
  });

  // ---- form derived values ----
  readonly destType = computed(() => destinationTypeFor(this.f().transferType));
  readonly assetChoices = computed(() => {
    const list = this.assetOpts(), cur = this.editAsset();
    return cur && !list.some((a) => a.assetId === cur.assetId) ? [cur, ...list] : list;
  });
  private readonly editAsset = signal<MovementAssetOption | null>(null);
  readonly fErrors = computed(() => {
    const f = this.f(), e: Record<string, string> = {}, max = this.opts()?.maxDurationDays ?? 0;
    if (!f.transferType) e['type'] = 'Transfer Type is required';
    if (!f.assetId) e['asset'] = 'Asset is required';
    const dt = this.destType();
    if (f.transferType) {
      if (dt === 'Site' && !f.toSiteId) e['to'] = 'Choose the site the asset goes to';
      else if (dt === 'Site' && f.transferType === 'Intra-site' && !f.toZoneId) e['to'] = 'Choose the zone the asset goes to';
      else if ((dt === 'Department' || dt === 'Project') && !f.toId) e['to'] = `Choose the ${dt.toLowerCase()}`;
      else if (dt === 'External Party' && !f.toText.trim()) e['to'] = 'Enter the external party the asset goes to';
    }
    if (f.borrowerType === 'External' ? !f.borrowerName.trim() : !f.borrowerUserId) e['borrower'] = 'Borrower / Custodian is required';
    if (!f.startDate) e['start'] = 'Start Date is required';
    else if (!this.editId() && f.startDate < addDays(today(), -1)) e['start'] = 'Start Date cannot be in the past';
    if (!f.expectedReturnDate) e['expected'] = 'Expected Return is required';
    else if (f.startDate && f.expectedReturnDate < f.startDate) e['expected'] = 'Expected Return must be on or after Start Date';
    else if (f.startDate && max && (Date.parse(f.expectedReturnDate) - Date.parse(f.startDate)) / DAY > max) e['expected'] = `A temporary transfer cannot run longer than ${max} days`;
    if (!f.purpose.trim()) e['purpose'] = 'Purpose is required';
    return e;
  });

  constructor() {
    this.api.options().subscribe({ next: (x) => this.opts.set(x), error: (e) => this.flash(mcError(e, 'Could not load the transfer options.')) });
    this.loadSummary();
    this.load();
    const asset = this.route.snapshot.queryParamMap.get('asset');
    if (asset) this.openNew(asset);
  }

  load(): void {
    this.loading.set(true); this.error.set('');
    this.api.list({ search: this.q().trim(), status: this.statusF(), transferType: this.typeF() }).subscribe({
      next: (x) => { this.rows.set(x); this.loading.set(false); },
      error: (e) => { this.rows.set([]); this.loading.set(false); this.error.set(mcError(e, 'Could not load the temporary transfers.')); }
    });
  }
  private loadSummary(): void { this.api.summary().subscribe({ next: (x) => this.summary.set(x), error: () => this.summary.set(null) }); }
  onSearch(v: string): void { this.q.set(v); clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => this.load(), 300); }
  setStatus(s: string): void { this.statusF.set(s); this.load(); }
  setType(t: string): void { this.typeF.set(t); this.load(); }
  pickStatus(s: string): void { this.setStatus(this.statusF() === s ? '' : s); }
  resetFilters(): void { this.fromF.set(''); this.toF.set(''); this.statusF.set(''); this.typeF.set(''); this.q.set(''); this.load(); this.loadSummary(); }

  // ---- per-row display ----
  stCls(s: string): string {
    switch (s) {
      case 'Requested': return 'rq'; case 'Approved': return 'ap'; case 'Active': return 'ol'; case 'Return Initiated': return 'ri';
      case 'Overdue': return 'od'; case 'Returned': return 'rt'; case EXT_FILTER: return 'ex'; default: return 'rj';
    }
  }
  condCls(c: string | null): string { return c ? c.toLowerCase() : 'none'; }
  isOut(t: Transfer): boolean { return t.status === 'Active' || t.status === 'Return Initiated'; }
  /** Badge for the days remaining / overdue column (daysRemaining and isOverdue come from the server). */
  due(t: Transfer): { text: string; cls: string } {
    if (t.status === 'Returned') {
      const late = t.returnedAt ? Math.ceil((Date.parse(t.returnedAt) - (Date.parse(t.expectedReturnDate) + DAY)) / DAY) : 0;
      return late > 0 ? { text: `Returned ${late}d late`, cls: 'warn' } : { text: 'Returned on time', cls: 'ok' };
    }
    if (t.daysRemaining === null) return { text: t.status, cls: 'na' };
    if (t.isOverdue) return { text: `${Math.max(1, -t.daysRemaining)}d overdue`, cls: 'bad' };
    if (t.daysRemaining === 0) return { text: 'Due today', cls: 'warn' };
    if (t.daysRemaining < 0) return { text: `${-t.daysRemaining}d past return`, cls: 'warn' };
    return { text: `${t.daysRemaining}d left`, cls: t.daysRemaining <= 3 ? 'warn' : 'ok' };
  }
  stepCls(t: Transfer, i: number): string {
    if (t.status === 'Returned') return 'done';
    let idx = STEP_INDEX[t.status] ?? 0;
    if (t.status === 'Rejected') idx = 1;
    if (t.status === 'Cancelled') idx = t.approvedAt ? 2 : 1;
    if (i < idx) return 'done';
    if (i > idx) return 'todo';
    return t.status === 'Rejected' || t.status === 'Cancelled' ? 'rej' : 'cur';
  }
  fromLabel(t: Transfer): string {
    const l = t.fromLocation;
    return l.locationPath || [l.siteName, l.buildingName, l.floorName, l.zoneName].filter(Boolean).join(' › ') || '–';
  }
  borrowerOrg(t: Transfer): string { return t.borrower.department ?? t.borrower.company ?? t.borrower.type; }

  view(id: string): void {
    this.selectedId.set(id);
    this.api.get(id).subscribe({ next: (d) => { if (this.selectedId() === id) this.detail.set(d); }, error: (e) => this.flash(mcError(e, 'Could not load the transfer.')) });
  }
  close(): void { this.selectedId.set(''); this.detail.set(null); }

  // ---- new / edit ----
  openNew(assetId = ''): void {
    const f = emptyForm();
    f.transferType = this.opts()?.transferTypes[0] ?? 'Inter-site';
    f.gatePass = this.gatePassDefault(f.transferType);
    f.assetId = assetId;
    this.editId.set(''); this.editAsset.set(null);
    this.startForm(f);
  }
  openEdit(): void {
    const t = this.sel();
    if (!t) return;
    this.editId.set(t.id);
    this.editAsset.set({ assetId: t.asset.assetId, assetCode: t.asset.assetCode ?? t.asset.assetId, assetTag: t.asset.assetTag, assetName: t.asset.assetName, category: t.asset.category, assetType: t.asset.assetType });
    const d = t.to;
    const f: TForm = {
      transferType: t.transferType, assetId: t.asset.assetId,
      toSiteId: d.type === 'Site' ? d.siteId ?? '' : '', toZoneId: d.type === 'Site' ? d.zoneId ?? '' : '',
      toId: d.departmentId ?? d.projectId ?? '', toText: d.type === 'External Party' ? d.partyName ?? d.label : '',
      borrowerType: t.borrower.type || 'Employee', borrowerUserId: t.borrower.userId ?? '', borrowerName: t.borrower.name,
      borrowerCompany: t.borrower.company ?? '', borrowerPhone: t.borrower.phone ?? '', borrowerEmail: t.borrower.email ?? '',
      startDate: t.startDate.slice(0, 10), expectedReturnDate: t.expectedReturnDate.slice(0, 10), purpose: t.purpose, gatePass: t.generateGatePass
    };
    this.startForm(f, t.borrower.userId ? { userId: t.borrower.userId, name: t.borrower.name, department: t.borrower.department ?? null, email: t.borrower.email ?? null, jobTitle: null } : null);
  }
  private startForm(f: TForm, currentBorrower: TransferBorrowerOption | null = null): void {
    this.f.set(f); this.fTried.set(false); this.source.set(null); this.sourceErr.set('');
    this.assetQ.set(''); this.borrowerQ.set(''); this.zoneOpts.set([]);
    this.dialog.set('form');
    this.loadAssets();
    this.loadBorrowers(currentBorrower);
    this.loadDestinations();
    if (f.toSiteId) this.loadZones(f.toSiteId);
    this.loadSource();
  }
  private gatePassDefault(type: string): boolean { return (this.opts()?.gatePassByDefaultFor ?? []).includes(type); }

  setF<K extends keyof TForm>(k: K, v: TForm[K]): void {
    this.f.update((f) => ({ ...f, [k]: v }));
    if (k === 'transferType') {
      const type = v as string;
      this.f.update((f) => ({ ...f, toSiteId: '', toZoneId: '', toId: '', toText: '', gatePass: this.gatePassDefault(type) }));
      this.zoneOpts.set([]);
      this.loadDestinations();
    }
    if (k === 'toSiteId') { this.f.update((f) => ({ ...f, toZoneId: '' })); this.zoneOpts.set([]); if (v) this.loadZones(v as string); }
    if (k === 'borrowerType') this.f.update((f) => ({ ...f, borrowerUserId: '', borrowerName: '' }));
    if (k === 'assetId' || k === 'transferType' || k === 'startDate' || k === 'expectedReturnDate') { clearTimeout(this.sourceTimer); this.sourceTimer = setTimeout(() => this.loadSource(), 250); }
  }
  bad(field: string): boolean { return this.fTried() && !!this.fErrors()[field]; }

  onAssetSearch(v: string): void { this.assetQ.set(v); clearTimeout(this.assetTimer); this.assetTimer = setTimeout(() => this.loadAssets(), 300); }
  onBorrowerSearch(v: string): void { this.borrowerQ.set(v); clearTimeout(this.borrowerTimer); this.borrowerTimer = setTimeout(() => this.loadBorrowers(), 300); }
  onPartySearch(v: string): void {
    this.setF('toText', v);
    clearTimeout(this.partyTimer);
    this.partyTimer = setTimeout(() => this.loadDestinations(v.trim()), 300);
  }

  private loadAssets(): void {
    this.movements.assetOptions({ search: this.assetQ().trim(), pageSize: 100 }).subscribe({
      next: (x) => this.assetOpts.set(x.assets),
      error: (e) => { this.assetOpts.set([]); this.flash(mcError(e, 'Could not load the assets.')); }
    });
  }
  private loadBorrowers(keep: TransferBorrowerOption | null = null): void {
    this.api.borrowers({ search: this.borrowerQ().trim(), limit: 100 }).subscribe({
      next: (x) => this.borrowerOpts.set(keep && !x.some((b) => b.userId === keep.userId) ? [keep, ...x] : x),
      error: (e) => { this.borrowerOpts.set(keep ? [keep] : []); this.flash(mcError(e, 'Could not load the borrowers.')); }
    });
  }
  private loadDestinations(search = ''): void {
    const type = this.destType();
    this.api.destinations({ type, search, limit: 200 }).subscribe({
      next: (x) => { if (this.destType() === type) this.destOpts.set(x); },
      error: (e) => { this.destOpts.set([]); this.flash(mcError(e, 'Could not load the destinations.')); }
    });
  }
  private loadZones(siteId: string): void {
    this.api.destinations({ type: 'Site', siteId, limit: 200 }).subscribe({
      next: (x) => { if (this.f().toSiteId === siteId) this.zoneOpts.set(x); },
      error: () => this.zoneOpts.set([])
    });
  }
  private loadSource(): void {
    const f = this.f();
    this.source.set(null); this.sourceErr.set('');
    if (!f.assetId) return;
    const id = f.assetId;
    this.api.assetSource(id, { startDate: f.startDate, expectedReturnDate: f.expectedReturnDate, transferType: f.transferType }).subscribe({
      next: (x) => { if (this.f().assetId === id) this.source.set(x); },
      error: (e) => { if (this.f().assetId === id) this.sourceErr.set(mcError(e, 'Could not check the asset.')); }
    });
  }
  sourceFrom(s: TransferAssetSource): string {
    const l = s.fromLocation;
    return l.locationPath || [l.siteName, l.buildingName, l.floorName, l.zoneName].filter(Boolean).join(' › ') || 'Unknown';
  }

  private buildRequest(): TemporaryTransferRequest {
    const f = this.f(), dt = this.destType();
    let to: TransferDestinationRequest;
    if (dt === 'Site') to = { type: dt, siteId: f.toSiteId, zoneId: f.toZoneId || null };
    else if (dt === 'Department') to = { type: dt, departmentId: f.toId };
    else if (dt === 'Project') to = { type: dt, projectId: f.toId };
    else {
      const text = f.toText.trim(), lc = text.toLowerCase();
      const party = this.destOpts().find((o) => o.label.toLowerCase() === lc || o.name.toLowerCase() === lc);
      to = party ? { type: dt, partyId: party.id } : { type: dt, text };
    }
    const borrower: TransferBorrowerRequest = f.borrowerType === 'External'
      ? { type: 'External', name: f.borrowerName.trim(), company: f.borrowerCompany.trim() || null, phone: f.borrowerPhone.trim() || null, email: f.borrowerEmail.trim() || null }
      : { type: 'Employee', userId: f.borrowerUserId };
    return { assetId: f.assetId, transferType: f.transferType, to, borrower, startDate: f.startDate, expectedReturnDate: f.expectedReturnDate, purpose: f.purpose.trim(), generateGatePass: f.gatePass };
  }
  submitForm(): void {
    this.fTried.set(true);
    const errs = Object.values(this.fErrors());
    if (errs.length) { this.flash(errs[0]); return; }
    const id = this.editId(), body = this.buildRequest();
    this.saving.set(true);
    (id ? this.api.update(id, body) : this.api.create(body)).subscribe({
      next: (x) => {
        this.done(x, id ? `${x.transferNumber} updated.` : `${x.transferNumber} requested – ${x.movementNumber} sent for approval.`);
      },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, id ? 'The transfer could not be updated.' : 'The temporary transfer could not be created.')); }
    });
  }

  // ---- lifecycle actions ----
  openIssue(): void { this.condition.set('Good'); this.when.set(localInput()); this.remarks.set(''); this.dialog.set('issue'); }
  submitIssue(): void {
    const s = this.sel(), at = toIso(this.when());
    if (!s) return;
    if (at && Date.parse(at) > Date.now() + 5 * 60_000) { this.flash('Issued At cannot be in the future.'); return; }
    this.run(this.api.issue(s.id, { conditionOut: this.condition() || null, issuedAt: at, remarks: this.remarks().trim() || null }),
      (x) => `${x.transferNumber} issued to ${x.borrower.name}${x.gatePass ? ` · gate pass ${x.gatePass.number}` : ''}.`, 'The asset could not be issued.');
  }
  openInitReturn(): void { this.remarks.set(''); this.dialog.set('iret'); }
  submitInitReturn(): void {
    const s = this.sel();
    if (!s) return;
    this.run(this.api.initiateReturn(s.id, this.remarks().trim() || null), (x) => `Return started for ${x.transferNumber}.`, 'The return could not be started.');
  }
  openReturn(): void { const s = this.sel(); this.condition.set(s?.conditionOut ?? 'Good'); this.when.set(localInput()); this.remarks.set(s?.returnRemarks ?? ''); this.dialog.set('ret'); }
  submitReturn(): void {
    const s = this.sel(), c = this.condition(), notes = this.remarks().trim(), at = toIso(this.when());
    if (!s) return;
    if (!c) { this.flash('The condition on return is required.'); return; }
    if ((c === 'Poor' || c === 'Damaged') && !notes) { this.flash('Describe the damage / condition issue.'); return; }
    if (at && Date.parse(at) > Date.now() + 5 * 60_000) { this.flash('Returned At cannot be in the future.'); return; }
    this.run(this.api.returnAsset(s.id, { conditionIn: c, returnedAt: at, remarks: notes || null }), (x) => `${x.transferNumber} returned.`, 'The return could not be confirmed.');
  }
  openExt(): void { const s = this.sel(); if (!s) return; this.extDate.set(addDays(s.expectedReturnDate.slice(0, 10), 7)); this.remarks.set(''); this.dialog.set('ext'); }
  submitExt(): void {
    const s = this.sel(), d = this.extDate(), why = this.remarks().trim();
    if (!s) return;
    if (!d || d <= s.expectedReturnDate.slice(0, 10)) { this.flash('New return date must be after the current expected return.'); return; }
    if (!why) { this.flash('Enter a reason for the extension.'); return; }
    this.run(this.api.requestExtension(s.id, d, why), (x) => `Extension to ${fmtDate(x.pendingExtension?.requestedReturnDate ?? d)} requested for ${x.transferNumber}.`, 'The extension could not be requested.');
  }
  openDecide(): void { this.remarks.set(''); this.dialog.set('xdec'); }
  decide(approve: boolean): void {
    const s = this.sel(), r = this.remarks().trim();
    if (!s) return;
    if (!approve && !r) { this.flash('A reason is required to reject the extension.'); return; }
    this.run(approve ? this.api.approveExtension(s.id, r || null) : this.api.rejectExtension(s.id, r),
      (x) => approve ? `${x.transferNumber} extended to ${fmtDate(x.expectedReturnDate)}.` : `Extension rejected for ${x.transferNumber}.`, 'The extension could not be decided.');
  }
  openCancel(): void { this.remarks.set(''); this.dialog.set('cancel'); }
  submitCancel(): void {
    const s = this.sel(), why = this.remarks().trim();
    if (!s) return;
    if (!why) { this.flash('A reason is required to cancel the transfer.'); return; }
    this.run(this.api.cancel(s.id, why), (x) => `${x.transferNumber} cancelled.`, 'The transfer could not be cancelled.');
  }
  submitDelete(): void {
    const s = this.sel();
    if (!s) return;
    this.saving.set(true);
    this.api.remove(s.id).subscribe({
      next: () => { this.saving.set(false); this.dialog.set(''); this.close(); this.flash(`${s.transferNumber} deleted.`); this.load(); this.loadSummary(); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The transfer could not be deleted.')); }
    });
  }

  private run(call: ReturnType<TemporaryTransferApi['get']>, msg: (x: Transfer) => string, fail: string): void {
    this.saving.set(true);
    call.subscribe({ next: (x) => this.done(x, msg(x)), error: (e) => { this.saving.set(false); this.flash(mcError(e, fail)); } });
  }
  private done(x: Transfer, msg: string): void {
    this.saving.set(false); this.dialog.set(''); this.flash(msg);
    this.load(); this.loadSummary(); this.view(x.id);
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
