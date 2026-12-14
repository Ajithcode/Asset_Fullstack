import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, forkJoin, of, switchMap } from 'rxjs';
import { DateScopeService } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';
import { mcError } from '../mc-api';
import { AssetMovement, AssetMovementApi, MovementBoardRow, fmtDate, fmtDateTime, initialsOf, placeText, rangeParams } from '../movement-request/asset-movement.api';

type Tab = 'Pending' | 'Approved' | 'Rejected' | 'All';
/** Board status sent for each tab (the approval step lists Pending Approval, Approved and Rejected requests). */
const TAB_STATUS: Record<Tab, string | undefined> = { Pending: 'Pending Approval', Approved: 'Approved', Rejected: 'Rejected', All: undefined };
type LevelState = 'Approved' | 'Pending' | 'Rejected' | 'Waiting' | 'Not Reached';
interface Activity { who: string; text: string; when: string; }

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
  private readonly api = inject(AssetMovementApi);
  private readonly destroyRef = inject(DestroyRef);
  /** Date range chosen in the header: requests raised in it (sent to the service as from / to). */
  private readonly dateScope = inject(DateScopeService);

  readonly kpis = signal<{ label: string; value: string; tone: string }[]>([
    { label: 'Pending My Approval', value: '–', tone: 'purple' }, { label: 'Approved (Awaiting Dispatch)', value: '–', tone: 'green' }, { label: 'In Progress', value: '–', tone: 'blue' },
    { label: 'Awaiting Others', value: '–', tone: 'amber' }, { label: 'Rejected', value: '–', tone: 'red' }, { label: 'Total Requests', value: '–', tone: 'lilac' }
  ]);
  readonly pendingCount = signal(0);

  readonly rows = signal<MovementBoardRow[]>([]);
  readonly total = signal(0);
  readonly totalPages = signal(1);
  readonly loading = signal(false);
  readonly error = signal('');

  tab = signal<Tab>('Pending');
  search = signal('');
  pageSize = signal(5);
  page = signal(1);
  selectedId = signal<string | null>(null);
  readonly selected = signal<AssetMovement | null>(null);
  /** Whether the signed-in user may approve / reject the selected request now (from its board row). */
  readonly selCan = signal(false);
  rightTab = signal<'workflow' | 'comments'>('workflow');
  showAllAssets = signal(false);
  busy = signal(false);
  toast = signal('');
  /** Reject dialog: the service requires a reason. */
  rejectFor = signal<{ id: string; no: string } | null>(null);
  rejectReason = signal('');
  approveRemarks = signal('');

  private readonly reload$ = new Subject<void>();

  constructor() {
    this.reload$.pipe(
      switchMap(() => {
        this.loading.set(true); this.error.set('');
        return this.api.board({ stage: 'approval', status: TAB_STATUS[this.tab()], search: this.search().trim(), page: this.page(), pageSize: this.pageSize(), ...rangeParams(this.dateScope.range()) })
          .pipe(catchError((e) => { this.error.set(mcError(e, 'Could not load approval requests.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((res) => {
      this.loading.set(false);
      const rows = res?.rows ?? [];
      this.rows.set(rows); this.total.set(res?.totalCount ?? 0); this.totalPages.set(res?.totalPages ?? 1);
      if (res && res.page !== this.page()) this.page.set(res.page);
      const cur = rows.find((r) => r.id === this.selectedId());
      if (cur) this.selCan.set(cur.canApprove);
      else if (rows.length && !this.selectedId()) this.select(rows[0]);
    });
    effect(() => { this.dateScope.value(); untracked(() => { this.page.set(1); this.load(); }); });
    this.loadKpis();
  }

  readonly pages = computed(() => Math.max(1, this.totalPages()));
  readonly shownAssets = computed(() => { const a = this.selected()?.assets ?? []; return this.showAllAssets() ? a : a.slice(0, 3); });

  /** Approval levels of the selected request, as stored by the service. */
  readonly levels = computed(() =>
    (this.selected()?.approvalSteps ?? []).map((l) => {
      const state: LevelState = l.status === 'Approved' ? 'Approved' : l.status === 'Rejected' ? 'Rejected' : l.status === 'Pending' ? 'Pending' : l.status === 'Skipped' ? 'Not Reached' : 'Waiting';
      return { no: l.level, role: l.role, name: l.name || l.userName || 'Any approver with this role', state, when: l.actedAt ? fmtDateTime(l.actedAt) : '', by: l.actedBy, remarks: l.remarks,
        cls: state === 'Approved' ? 'done' : state === 'Rejected' ? 'bad' : state === 'Pending' ? 'cur' : '' };
    })
  );
  readonly chainRule = computed(() => { const n = this.levels().length; return n ? `${n} approval level${n > 1 ? 's' : ''} configured for this request` : 'No approval levels: one approval decides'; });
  readonly levelText = computed(() => {
    const l = this.levels(), n = l.length;
    if (n <= 1) return 'Single-level';
    const cur = l.findIndex((x) => x.state === 'Pending');
    return cur >= 0 ? `Multi-level · Level ${cur + 1} of ${n}` : `Multi-level · ${n} levels`;
  });
  /** Activity from the request's own record: submission, each level's decision, rejection or cancellation. */
  readonly activity = computed<Activity[]>(() => {
    const s = this.selected();
    if (!s) return [];
    const out: { at: string; a: Activity }[] = [];
    if (s.requestedAt) out.push({ at: s.requestedAt, a: { who: s.requestedByName || s.requestedBy || '–', text: 'Submitted the request.', when: fmtDateTime(s.requestedAt) } });
    for (const l of s.approvalSteps) if (l.actedAt) out.push({ at: l.actedAt, a: { who: l.actedBy || l.name || '–', text: `${l.status} Level ${l.level} (${l.role})${l.remarks ? ': ' + l.remarks : '.'}`, when: fmtDateTime(l.actedAt) } });
    if (!s.approvalSteps.length && s.approvedAt) out.push({ at: s.approvedAt, a: { who: s.approvedBy || '–', text: 'Approved the request.', when: fmtDateTime(s.approvedAt) } });
    if (s.cancellationReason) out.push({ at: s.updatedAt ?? '', a: { who: s.updatedBy || '–', text: `Cancelled: ${s.cancellationReason}`, when: fmtDateTime(s.updatedAt) } });
    return out.sort((x, y) => y.at.localeCompare(x.at)).map((x) => x.a);
  });

  load(): void { this.reload$.next(); }
  loadKpis(): void {
    forkJoin([this.api.boardSummary(), this.api.board({ stage: 'approval', view: 'awaiting-my-approval', pageSize: 1 })]).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ([s, mine]) => {
        const my = mine.viewCounts.awaitingMyApproval;
        this.pendingCount.set(s.pendingApproval);
        this.kpis.set([
          { label: 'Pending My Approval', value: String(my), tone: 'purple' }, { label: 'Approved (Awaiting Dispatch)', value: String(s.approved), tone: 'green' }, { label: 'In Progress', value: String(s.inProgress), tone: 'blue' },
          { label: 'Awaiting Others', value: String(Math.max(0, s.pendingApproval - my)), tone: 'amber' }, { label: 'Rejected', value: String(s.rejected), tone: 'red' }, { label: 'Total Requests', value: String(s.totalRequests), tone: 'lilac' }
        ]);
      },
      error: () => undefined
    });
  }

  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setPageSize(n: string | number): void { this.pageSize.set(+n); this.page.set(1); this.load(); }
  go(p: number): void { const n = Math.min(this.pages(), Math.max(1, p)); if (n !== this.page()) { this.page.set(n); this.load(); } }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  select(r: MovementBoardRow): void {
    this.selectedId.set(r.id); this.selCan.set(r.canApprove); this.showAllAssets.set(false);
    this.api.get(r.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (m) => { if (this.selectedId() === r.id) this.selected.set(m); },
      error: (e) => this.flash(mcError(e, 'Could not load the request.'))
    });
  }

  approve(id: string): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.api.approve(id, this.approveRemarks().trim()).subscribe({
      next: (m) => { this.busy.set(false); this.approveRemarks.set(''); this.flash(m.status === 'Approved' ? `${m.movementNumber} approved.` : `${m.movementNumber}: level approved, forwarded to the next approver.`); this.refresh(m); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The request could not be approved.')); }
    });
  }
  openReject(id: string, no: string): void {
    const r = this.rows().find((x) => x.id === id);
    if (r && this.selectedId() !== id) this.select(r);
    this.rightTab.set('workflow'); this.rejectFor.set({ id, no }); this.rejectReason.set('');
  }
  confirmReject(): void {
    const r = this.rejectFor(), why = this.rejectReason().trim();
    if (!r || this.busy()) return;
    if (!why) { this.flash('A rejection reason is required.'); return; }
    this.busy.set(true);
    this.api.reject(r.id, why).subscribe({
      next: (m) => { this.busy.set(false); this.rejectFor.set(null); this.flash(`${m.movementNumber} rejected.`); this.refresh(m); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The request could not be rejected.')); }
    });
  }
  private refresh(m: AssetMovement): void {
    if (this.selectedId() === m.id) { this.selected.set(m); this.selCan.set(false); }
    this.loadKpis(); this.load();
  }

  initials(n?: string | null): string { return initialsOf(n); }
  dt(iso?: string | null): string { return fmtDateTime(iso); }
  fmt(iso?: string | null): string { return fmtDate(iso); }
  where(l: AssetMovement['fromLocation'] | undefined): string { return placeText(l); }
  /** Time since the request was raised, e.g. "2h 15m" or "1d 2h". */
  aging(iso?: string | null): string {
    if (!iso) return '–';
    const m = Math.max(0, Math.floor((Date.now() - new Date(iso).getTime()) / 60000));
    return m >= 1440 ? `${Math.floor(m / 1440)}d ${Math.floor((m % 1440) / 60)}h` : `${Math.floor(m / 60)}h ${String(m % 60).padStart(2, '0')}m`;
  }
  levelClass(s: LevelState): string { return s === 'Approved' ? 'ap' : s === 'Rejected' ? 'rj' : s === 'Pending' ? 'pa' : 'un'; }
  typeClass(t?: string | null): string { const k = (t ?? '').toLowerCase(); return k.startsWith('reloc') ? 'rel' : k.startsWith('deploy') ? 'dep' : k.startsWith('return') ? 'ret' : 'tr'; }
  prioClass(p?: string | null): string { return p === 'High' || p === 'Urgent' ? 'high' : p === 'Low' ? 'low' : 'norm'; }
  stateClass(s: string): string { return s === 'Approved' ? 'approved' : s === 'Rejected' ? 'rejected' : 'in'; }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 4000); }
}
