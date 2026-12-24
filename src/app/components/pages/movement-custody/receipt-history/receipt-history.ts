import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, forkJoin, of, switchMap } from 'rxjs';
import { DateScopeService } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';
import { mcError, mcSaveFile } from '../mc-api';
import { AssetMovement, AssetMovementApi, fmtDateTime, initialsOf, isoDay, placeText, rangeParams, typeKey } from '../movement-request/asset-movement.api';

type Tab = 'receipt' | 'history';
/** Receipt status shown: stored In Transit is Pending Receipt; other stored statuses show as they are. */
type RcStatus = 'Received' | 'Pending Receipt' | string;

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
  private readonly api = inject(AssetMovementApi);
  /** Date range chosen in the header: requests raised in it (sent to the service as from / to). */
  private readonly dateScope = inject(DateScopeService);

  readonly rows = signal<AssetMovement[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly types = signal<string[]>([]);
  readonly kpis = signal<{ label: string; value: string; tone: string }[]>([
    { label: 'Total Movements', value: '–', tone: 'purple' }, { label: 'Received', value: '–', tone: 'green' }, { label: 'In Transit', value: '–', tone: 'blue' },
    { label: 'Pending Receipt', value: '–', tone: 'amber' }, { label: 'Exception / Dispute', value: '–', tone: 'red' }, { label: 'History Records', value: '–', tone: 'lilac' }
  ]);
  /** Stored statuses for the Status filter (Pending Receipt = In Transit). */
  readonly statusOptions = [{ label: 'Received', value: 'Received' }, { label: 'Pending Receipt', value: 'In Transit' }, { label: 'Approved', value: 'Approved' }, { label: 'Pending Approval', value: 'Requested' }, { label: 'Rejected', value: 'Rejected' }, { label: 'Cancelled', value: 'Cancelled' }];
  /** Condition noted on arrival (free text on the service, e.g. "Good", "Damaged"). */
  readonly conds = ['Good', 'Fair', 'Damaged'];

  d = signal({ type: '', status: '', from: '', to: '', date: '' });
  applied = signal({ type: '', status: '', from: '', to: '', date: '' });
  tab = signal<Tab>('receipt'); search = signal(''); pageSize = signal(5); page = signal(1); selectedId = signal<string | null>(null); toast = signal('');
  busy = signal(false);
  /** Receive form for a movement In Transit (POST /{id}/receive). */
  rcCond = signal('Good'); rcAt = signal(''); rcRemarks = signal('');

  private readonly reload$ = new Subject<void>();

  constructor() {
    this.reload$.pipe(
      switchMap(() => {
        const f = this.applied();
        this.loading.set(true); this.error.set('');
        // Receipt tab: received movements; History: every submitted movement. Status and type filter on the service.
        const status = f.status || (this.tab() === 'receipt' ? 'Received' : undefined);
        return forkJoin([
          this.api.list({ ...rangeParams(this.dateScope.range()), status, movementType: f.type || undefined, search: this.search().trim() || undefined }),
          this.api.summary()
        ]).pipe(catchError((e) => { this.error.set(mcError(e, 'Could not load receipts.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((res) => {
      this.loading.set(false);
      this.rows.set(res?.[0] ?? []);
      const s = res?.[1];
      if (s) this.kpis.set([
        { label: 'Total Movements', value: String(s.total), tone: 'purple' }, { label: 'Received', value: String(s.received), tone: 'green' }, { label: 'In Transit', value: String(s.inTransit), tone: 'blue' },
        { label: 'Pending Receipt', value: String(s.inTransit), tone: 'amber' }, { label: 'Exception / Dispute', value: '–', tone: 'red' }, { label: 'History Records', value: String(s.total), tone: 'lilac' }
      ]);
      const sel = this.selectedId();
      if (!sel || !this.filtered().some((r) => r.id === sel)) this.selectedId.set(this.filtered()[0]?.id ?? null);
      this.resetReceive();
    });
    effect(() => { this.dateScope.value(); untracked(() => { this.page.set(1); this.load(); }); });
    this.api.options().pipe(takeUntilDestroyed()).subscribe({ next: (o) => this.types.set(o.movementTypes), error: () => this.types.set([]) });
  }

  readonly locs = computed(() => [...new Set(this.rows().flatMap((r) => [placeText(r.fromLocation), placeText(r.toLocation)]).filter((x) => x !== '–'))].sort());
  readonly filtered = computed(() => {
    const f = this.applied();
    return this.rows().filter((r) => (!f.from || placeText(r.fromLocation) === f.from) && (!f.to || placeText(r.toLocation) === f.to) && (!f.date || (!!r.receivedAt && isoDay(new Date(r.receivedAt).getTime()) === f.date)));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  /** Receipt can be recorded while the movement is In Transit. */
  readonly editable = computed(() => this.sel()?.status === 'In Transit');
  readonly recon = computed(() => { const r = this.sel(), n = r?.assets.length ?? 0; return { expected: n, received: r?.status === 'Received' ? n : 0 }; });
  /** The movement's trail, newest first, from its own timestamps. */
  readonly trail = computed(() => {
    const r = this.sel();
    if (!r) return [];
    return [
      { t: r.status === 'Received' ? `Received at ${placeText(r.toLocation)}` : 'Receipt', n: r.receivedAt ? `${r.receivedBy || '–'} · ${fmtDateTime(r.receivedAt)}` : 'Pending', done: !!r.receivedAt },
      { t: 'In Transit', n: r.dispatchedAt ? (r.carrier || r.trackingReference || 'Dispatched') : 'Pending', done: !!r.dispatchedAt },
      { t: 'Dispatched', n: r.dispatchedAt ? `${r.dispatchedBy || '–'} · ${fmtDateTime(r.dispatchedAt)}` : 'Pending', done: !!r.dispatchedAt },
      { t: r.status === 'Rejected' ? 'Request Rejected' : 'Request Approved', n: r.status === 'Rejected' ? r.rejectionReason || '–' : r.approvedAt ? `${r.approvedBy || '–'} · ${fmtDateTime(r.approvedAt)}` : 'Pending', done: !!r.approvedAt || r.status === 'Rejected' },
      { t: 'Movement Request Created', n: `${r.requestedByName || r.requestedBy || '–'} · ${fmtDateTime(r.requestedAt ?? r.createdAt)}`, done: true },
      ...(r.status === 'Cancelled' ? [{ t: 'Cancelled', n: r.cancellationReason || '–', done: true }] : [])
    ];
  });
  /** What completing the receipt writes back (done once the movement is Received). */
  readonly updates = computed(() => {
    const r = this.sel();
    if (!r) return [];
    const done = r.status === 'Received';
    return [
      { t: 'Current Location', n: `→ ${placeText(r.toLocation)}`, done },
      { t: 'Movement History', n: `${r.movementNumber} closed on receipt`, done },
      { t: 'Custody Record', n: done ? `Received by ${r.receivedBy || '–'}` : 'Transferred on receipt', done }
    ];
  });

  load(): void { this.reload$.next(); }
  upd(k: 'type' | 'status' | 'from' | 'to' | 'date', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); this.load(); }
  reset(): void { const e = { type: '', status: '', from: '', to: '', date: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.page.set(1); this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); this.load(); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  select(id: string): void { this.selectedId.set(id); this.resetReceive(); }
  initials(n?: string | null): string { return initialsOf(n); }
  typeKey(t?: string | null): string { return typeKey(t); }
  where(l: AssetMovement['fromLocation'] | undefined): string { return placeText(l); }
  dt(iso?: string | null): string { return fmtDateTime(iso); }
  rcStatus(r: AssetMovement): RcStatus { return r.status === 'In Transit' ? 'Pending Receipt' : r.status === 'Requested' ? 'Pending Approval' : r.status ?? '–'; }
  statusClass(s: RcStatus): string { return s === 'Received' ? 'ap' : s === 'Rejected' ? 'rj' : s === 'Pending Receipt' || s === 'Pending Approval' ? 'pa' : s === 'Approved' ? 'ip' : 'un'; }
  condClass(c?: string | null): string { return /damag/i.test(c ?? '') ? 'dmg' : /fair/i.test(c ?? '') ? 'fair' : ''; }
  size(b?: number | null): string { return b == null ? '–' : b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB'; }

  confirmReceipt(): void {
    const r = this.sel();
    if (!r || !this.editable() || this.busy()) return;
    const at = this.rcAt() ? new Date(this.rcAt()) : null;
    this.busy.set(true);
    this.api.receive(r.id, { receivedCondition: this.rcCond() || null, receivedAt: at && !isNaN(at.getTime()) ? at.toISOString() : null, remarks: this.rcRemarks().trim() || null }).subscribe({
      next: (m) => { this.busy.set(false); this.flash(`${m.movementNumber}: Received. Location, movement history and custody updated.`); this.load(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The receipt could not be recorded.')); }
    });
  }
  /** Opens the first movement waiting for receipt. */
  recordReceipt(): void {
    const p = this.rows().find((r) => r.status === 'In Transit');
    if (p) { this.select(p.id); return; }
    if (this.tab() === 'receipt' || this.applied().status) {
      // Received tab hides in-transit movements: switch to history and look again.
      this.tab.set('history'); this.applied.set({ ...this.applied(), status: 'In Transit' }); this.d.set({ ...this.d(), status: 'In Transit' }); this.load();
      this.flash('Showing movements pending receipt.');
      return;
    }
    this.flash('No pending receipts.');
  }
  exportCsv(): void {
    const f = this.applied();
    const status = f.status === 'Received' ? 'Completed' : f.status === 'Requested' ? 'Pending Approval' : f.status || (this.tab() === 'receipt' ? 'Completed' : undefined);
    this.api.boardExport({ stage: 'receipt', movementType: f.type || undefined, status, search: this.search().trim(), ...rangeParams(this.dateScope.range()) }).subscribe({
      next: (r) => mcSaveFile(r.body as Blob, r.headers.get('Content-Disposition'), 'movement-receipts.csv'),
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }
  print(): void { window.print(); }

  private resetReceive(): void {
    const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset());
    this.rcCond.set('Good'); this.rcRemarks.set(''); this.rcAt.set(d.toISOString().slice(0, 16));
  }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 4000); }
}
