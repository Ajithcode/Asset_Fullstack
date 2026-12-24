import { Component, computed, inject, signal } from '@angular/core';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { Observable, forkJoin } from 'rxjs';
import { mcError, mcSaveFile } from '../mc-api';
import { CustodyApi, CustodyRecord, fmtDate, fmtDateTime } from '../custody-management/custody.api';
import {
  OwnershipApi, OwnershipAssignment, OwnershipBoardFilters, OwnershipBoardQuery, OwnershipBoardRow, OwnershipBoardSummary, OwnershipBoardTab,
  OwnershipBoardTabCounts, OwnershipChange
} from './ownership.api';

type Tab = OwnershipBoardTab | 'history';
type HistTab = 'assignment' | 'ownership';
interface HistoryItem { title: string; when: string; detail: string; at: number; }
interface HistRow extends HistoryItem { assetId: string; id: string; name: string; kind: 'Assignment' | 'Ownership'; }
interface Filters { category: string; type: string; asg: string; own: string; status: string; }
const NO_FILTERS: Filters = { category: '', type: '', asg: '', own: '', status: '' };
const today = (): string => new Date().toISOString().slice(0, 10);
const time = (v: string | null | undefined): number => (v ? Date.parse(v) || 0 : 0);

/** Assignment history entries of one assignment, newest first. */
function assignmentEvents(a: OwnershipAssignment): HistoryItem[] {
  const out: HistoryItem[] = [{
    title: `${a.isReassignment ? 'Reassigned' : 'Assigned'} to ${a.assignedTo.name}`, when: fmtDate(a.effectiveFrom), at: time(a.effectiveFrom),
    detail: [`${a.assignmentType} · ${a.assignmentNumber}`, a.effectiveTo ? `Until ${fmtDate(a.effectiveTo)}` : '', a.assignedBy ? `By ${a.assignedBy}` : '', a.remarks ?? ''].filter(Boolean).join(' | ')
  }];
  if (a.releasedAt) {
    out.unshift({ title: `Released from ${a.assignedTo.name}`, when: fmtDate(a.releasedAt), at: time(a.releasedAt),
      detail: [a.releasedBy ? `By ${a.releasedBy}` : '', a.releaseRemarks ?? ''].filter(Boolean).join(' | ') || a.assignmentNumber });
  }
  return out;
}
/** Ownership change request, as one history entry. */
function changeEvent(c: OwnershipChange): HistoryItem {
  const to = [c.toOwner, c.toOwnershipType].filter(Boolean).join(' · ');
  const at = c.decidedAt ?? c.createdAt;
  return {
    title: `Ownership change ${c.status === 'Pending Approval' ? 'requested' : (c.status ?? '').toLowerCase()}: ${to}`, when: fmtDateTime(at), at: time(at),
    detail: [c.requestNumber, `From ${[c.fromOwner, c.fromOwnershipType].filter(Boolean).join(' · ') || '–'}`, `Effective ${fmtDate(c.effectiveDate)}`, c.reason ?? '', c.decisionRemarks ?? ''].filter(Boolean).join(' | ')
  };
}

@Component({
  selector: 'app-assignment-ownership',
  standalone: true,
  imports: [McBreadcrumb, FormsModule],
  templateUrl: './assignment-ownership.html',
  styleUrls: ['./assignment-ownership.css', '../mc-shared.css']
})
export class AssignmentOwnership {
  private readonly api = inject(OwnershipApi);
  private readonly custody = inject(CustodyApi);
  readonly fmtDate = fmtDate;

  // ---- data from the service ----
  readonly summary = signal<OwnershipBoardSummary | null>(null);
  readonly filterLists = signal<OwnershipBoardFilters | null>(null);
  readonly assignmentTypes = signal<string[]>([]);
  readonly ownershipTypes = signal<string[]>([]);
  readonly remarksMax = signal(500);
  readonly rows = signal<OwnershipBoardRow[]>([]);
  readonly total = signal(0);
  readonly tabCounts = signal<OwnershipBoardTabCounts | null>(null);
  readonly historyRows = signal<HistRow[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  /** Every asset (Ownership tab), for the form's asset list and the selection panels. */
  readonly assets = signal<OwnershipBoardRow[]>([]);
  // selected asset
  readonly current = signal<OwnershipAssignment | null>(null);
  readonly asgHistory = signal<OwnershipAssignment[]>([]);
  readonly ownHistory = signal<OwnershipChange[]>([]);
  readonly custodyNow = signal<CustodyRecord | null>(null);

  // filters: draft vs applied
  d = signal<Filters>({ ...NO_FILTERS });
  applied = signal<Filters>({ ...NO_FILTERS });
  search = signal('');
  tab = signal<Tab>('assigned');
  histTab = signal<HistTab>('assignment');
  pageSize = signal(5);
  page = signal(1);
  selectedId = signal('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  // assign form
  fAssetId = signal('');
  fType = signal('');
  fTo = signal('');
  fToCode = signal('');
  fFrom = signal(today());
  fUntil = signal('');
  fRemarks = signal('');
  toast = signal('');
  saving = signal(false);
  // ownership change form / decision
  ownOpen = signal(false);
  oTo = signal(''); oType = signal(''); oDate = signal(today()); oReason = signal('');
  decision = signal('');

  readonly kpis = computed(() => {
    const s = this.summary(), v = (n: number | undefined) => (s ? String(n) : '–');
    return [
      { label: 'Total Assets', value: v(s?.totalAssets), tone: 'purple' },
      { label: s ? `Assigned (${s.assignedPercent}%)` : 'Assigned', value: v(s?.assigned), tone: 'green' },
      { label: s ? `Unassigned (${s.unassignedPercent}%)` : 'Unassigned', value: v(s?.unassigned), tone: 'blue' },
      { label: 'Reassignment (MTD)', value: v(s?.reassignmentsThisMonth), tone: 'amber' },
      { label: 'Ownership Changes (MTD)', value: v(s?.ownershipChangesThisMonth), tone: 'red' },
      { label: 'Pending Approvals', value: v(s?.pendingApprovals), tone: 'lilac' }
    ];
  });
  readonly categories = computed(() => this.filterLists()?.categories ?? []);
  readonly assetTypes = computed(() => this.filterLists()?.assetTypes ?? []);
  readonly asgTypes = computed(() => this.filterLists()?.assignmentTypes ?? this.assignmentTypes());
  readonly ownTypes = computed(() => this.filterLists()?.ownershipTypes ?? this.ownershipTypes());
  readonly statuses = computed(() => this.filterLists()?.statuses ?? []);
  readonly counts = computed(() => {
    const c = this.tabCounts();
    return { assigned: c?.assigned ?? 0, unassigned: c?.unassigned ?? 0, ownership: c?.ownership ?? 0, reassign: c?.reassignment ?? 0, pending: c?.pendingApproval ?? 0 };
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  /** The selected asset as on the board (rows of the current tab first, then the asset list). */
  readonly selected = computed(() => this.rows().find((a) => a.assetId === this.selectedId()) ?? this.assets().find((a) => a.assetId === this.selectedId()) ?? null);
  /** The asset picked in the form: an active assignment is moved (reassigned), otherwise a new one is created. */
  readonly formAsset = computed(() => this.assets().find((a) => a.assetId === this.fAssetId()) ?? null);
  readonly isReassign = computed(() => { const a = this.formAsset(); return !!a?.assignmentId && (a.status === 'Assigned' || a.status === 'Expired' || a.status === 'Reassigned'); });
  readonly pendingChange = computed(() => this.ownHistory().find((c) => c.status === 'Pending Approval') ?? null);
  readonly selAssignmentHistory = computed(() => [...this.asgHistory()].sort((a, b) => time(b.effectiveFrom) - time(a.effectiveFrom)).flatMap(assignmentEvents));
  readonly selOwnershipHistory = computed(() => this.ownHistory().map(changeEvent).sort((a, b) => b.at - a.at));

  constructor() {
    this.api.boardFilters().subscribe({ next: (x) => this.filterLists.set(x), error: (e) => this.flash(mcError(e, 'Could not load the filter lists.')) });
    this.api.assignmentOptions().subscribe({
      next: (x) => { this.assignmentTypes.set(x.assignmentTypes); this.remarksMax.set(x.remarksMaxLength); if (!this.fType()) this.fType.set(x.assignmentTypes[0] ?? ''); },
      error: () => undefined
    });
    this.api.changeOptions().subscribe({ next: (x) => this.ownershipTypes.set(x.ownershipTypes), error: () => undefined });
    this.loadSummary();
    this.loadAssets();
    this.load();
  }

  // ---- loading ----
  private query(): OwnershipBoardQuery {
    const f = this.applied(), t = this.tab();
    return { tab: t === 'history' ? undefined : t, category: f.category, assetType: f.type, assignmentType: f.asg, ownershipType: f.own, status: f.status, search: this.search().trim() };
  }
  private loadSummary(): void { this.api.boardSummary().subscribe({ next: (s) => this.summary.set(s), error: () => this.summary.set(null) }); }
  private loadAssets(): void {
    this.api.board({ tab: 'ownership' }, 1, 100).subscribe({
      next: (p) => { this.assets.set(p.rows); if (!this.selectedId() && p.rows.length) this.select(p.rows[0].assetId); },
      error: () => this.assets.set([])
    });
  }
  load(): void {
    this.loading.set(true); this.error.set('');
    if (this.tab() === 'history') { this.loadHistory(); return; }
    this.api.board(this.query(), this.page(), this.pageSize()).subscribe({
      next: (p) => { this.rows.set(p.rows); this.total.set(p.totalCount); this.tabCounts.set(p.tabCounts); this.page.set(p.page); this.loading.set(false); },
      error: (e) => { this.rows.set([]); this.total.set(0); this.loading.set(false); this.error.set(mcError(e, 'Could not load the assets.')); }
    });
  }
  /** History tab: every assignment and ownership change matching the search, newest first. */
  private loadHistory(): void {
    const search = this.search().trim();
    forkJoin([this.api.assignments({ search, assignmentType: this.applied().asg }), this.api.changes({ search })]).subscribe({
      next: ([asg, chg]) => {
        const out: HistRow[] = [
          ...asg.flatMap((a) => assignmentEvents(a).map((e) => ({ ...e, assetId: a.assetId, id: a.assetTag ?? a.assetId, name: a.assetName ?? '–', kind: 'Assignment' as const }))),
          ...chg.map((c) => ({ ...changeEvent(c), assetId: c.assetId, id: c.assetTag ?? c.assetId, name: c.assetName ?? '–', kind: 'Ownership' as const }))
        ];
        this.historyRows.set(out.sort((a, b) => b.at - a.at));
        this.loading.set(false);
      },
      error: (e) => { this.historyRows.set([]); this.loading.set(false); this.error.set(mcError(e, 'Could not load the history.')); }
    });
  }
  private refresh(): void {
    this.loadSummary(); this.loadAssets(); this.load();
    if (this.selectedId()) this.select(this.selectedId());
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
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); this.load(); }
  go(p: number): void { const n = Math.min(this.pages(), Math.max(1, p)); if (n !== this.page()) { this.page.set(n); this.load(); } }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }

  /** Selects an asset: loads its current assignment, assignment and ownership history and current custodian. */
  select(assetId: string): void {
    this.selectedId.set(assetId);
    this.fAssetId.set(assetId);
    this.decision.set('');
    this.current.set(null); this.asgHistory.set([]); this.ownHistory.set([]); this.custodyNow.set(null);
    this.api.currentForAsset(assetId).subscribe({ next: (a) => { if (this.selectedId() === assetId) { this.current.set(a); this.fType.set(a.assignmentType); } }, error: () => undefined });
    this.api.historyForAsset(assetId).subscribe({ next: (x) => { if (this.selectedId() === assetId) this.asgHistory.set(x); }, error: () => undefined });
    this.api.changes({ assetId }).subscribe({ next: (x) => { if (this.selectedId() === assetId) this.ownHistory.set(x); }, error: () => undefined });
    this.custody.currentForAsset(assetId).subscribe({ next: (c) => { if (this.selectedId() === assetId) this.custodyNow.set(c); }, error: () => undefined });
  }

  initials(n: string | null | undefined): string { return !n || n === '—' ? '' : n.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(); }
  statusClass(s: string | null | undefined): string { return s === 'Assigned' || s === 'Reassigned' ? 'ok' : s === 'Pending Approval' || s === 'Expired' ? 'pend' : 'un'; }
  ownClass(o: string | null | undefined): string { return !o ? 'un' : o === 'Company Owned' ? 'ok' : o === 'Leased' || o === 'Financed' ? 'lease' : 'rent'; }

  cancel(): void { this.fUntil.set(''); this.fRemarks.set(''); this.fTo.set(''); this.fToCode.set(''); }
  assign(): void {
    const a = this.formAsset(), to = this.fTo().trim(), type = this.fType();
    if (!a) { this.flash('Select the asset to assign.'); return; }
    if (!type) { this.flash('Select the assignment type.'); return; }
    if (!to) { this.flash(`Enter who the asset is assigned to (${type}).`); return; }
    if (!this.isReassign() && !this.fFrom()) { this.flash('Enter the assignment start date.'); return; }
    const assignedTo = { name: to, code: this.fToCode().trim() || null };
    const remarks = this.fRemarks().trim() || null, until = this.fUntil() || null;
    this.saving.set(true);
    const call: Observable<unknown> = this.isReassign()
      ? this.api.reassign(a.assignmentId!, { assignmentType: type, assignedTo, effectiveFrom: this.fFrom() || null, effectiveTo: until, remarks })
      : this.api.assign({ assets: [{ assetId: a.assetId, assetTag: a.assetTag, assetName: a.assetName }], assignmentType: type, assignedTo, effectiveFrom: this.fFrom(), effectiveTo: until, remarks });
    const reassigned = this.isReassign();
    call.subscribe({
      next: () => {
        this.saving.set(false); this.selectedId.set(a.assetId); this.cancel();
        this.flash(`${a.assetCode} ${reassigned ? 'reassigned' : 'assigned'} to ${to}. Owner and custodian unchanged.`);
        this.refresh();
      },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The assignment could not be saved.')); }
    });
  }
  release(): void {
    const c = this.current();
    if (!c) return;
    this.saving.set(true);
    this.api.release(c.id, { releasedAt: today() }).subscribe({
      next: () => { this.saving.set(false); this.flash(`${c.assignmentNumber}: released from ${c.assignedTo.name}.`); this.refresh(); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The assignment could not be released.')); }
    });
  }

  // ---- ownership change ----
  openOwnership(): void {
    const a = this.selected();
    if (!a) { this.flash('Select an asset first.'); return; }
    this.oTo.set(''); this.oType.set(a.ownershipType ?? ''); this.oDate.set(today()); this.oReason.set(''); this.ownOpen.set(true);
  }
  requestChange(): void {
    const a = this.selected();
    if (!a) return;
    if (!this.oTo().trim() && !this.oType()) { this.flash('Give a new owner, a new ownership type, or both.'); return; }
    this.saving.set(true);
    this.api.requestChange({ assets: [{ assetId: a.assetId, assetTag: a.assetTag, assetName: a.assetName }], toOwner: this.oTo().trim() || null,
      toOwnershipType: this.oType() || null, effectiveDate: this.oDate() || null, reason: this.oReason().trim() || null }).subscribe({
      next: (x) => { this.saving.set(false); this.ownOpen.set(false); this.flash(`${x[0]?.requestNumber ?? 'Ownership change'} submitted for approval.`); this.refresh(); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, 'The ownership change could not be requested.')); }
    });
  }
  /** Approve or reject a pending ownership change (rejecting needs remarks). */
  decide(changeId: string | null | undefined, approve: boolean): void {
    if (!changeId) return;
    const remarks = this.decision().trim() || null;
    if (!approve && !remarks) { this.flash('Enter remarks to reject the ownership change.'); return; }
    this.saving.set(true);
    (approve ? this.api.approve(changeId, { remarks }) : this.api.reject(changeId, { remarks })).subscribe({
      next: (c) => { this.saving.set(false); this.decision.set(''); this.flash(`${c.requestNumber} ${approve ? 'approved' : 'rejected'}.`); this.refresh(); },
      error: (e) => { this.saving.set(false); this.flash(mcError(e, `The ownership change could not be ${approve ? 'approved' : 'rejected'}.`)); }
    });
  }

  exportBoard(): void {
    if (this.tab() === 'history') { this.flash('Export is available for the asset tabs.'); return; }
    this.api.exportBoard(this.query()).subscribe({
      next: (res) => mcSaveFile(res.body!, res.headers.get('Content-Disposition'), `assignment-ownership-${this.tab()}.csv`),
      error: (e) => this.flash(mcError(e, 'The export could not be downloaded.'))
    });
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3500); }
}
