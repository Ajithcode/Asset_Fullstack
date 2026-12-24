import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, forkJoin, of, switchMap } from 'rxjs';
import { DateScopeService } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';
import { mcError, mcSaveFile } from '../mc-api';
import { AssetMovement, AssetMovementApi, MovementAssetTracking, MovementTracking, fmtDate, fmtDateTime, placeText, rangeParams, typeKey } from '../movement-request/asset-movement.api';

/** Display status: stored Approved shows as Ready for Dispatch. */
type DStatus = 'Ready for Dispatch' | 'In Transit' | 'Received' | 'Cancelled';
type Tab = 'transit' | 'received' | 'exception' | 'all';
type Pane = 'tracking' | 'assets' | 'docs' | 'log';
/** Stored statuses this page lists. */
const SHOWN = ['Approved', 'In Transit', 'Received'];
const DAY = 86400000;

@Component({
  selector: 'app-dispatch-transit',
  standalone: true,
  imports: [FormsModule, MovementNav],
  templateUrl: './dispatch-transit.html',
  styleUrls: ['../mc-shared.css', './dispatch-transit.css', '../row-menu/row-menu.css'],
  host: { '(document:click)': 'rowMenu.close()', '(window:resize)': 'rowMenu.close()', '(window:scroll)': 'rowMenu.close()' }
})
export class DispatchTransit {
  /** Row actions (⋯) menu */
  readonly rowMenu = new RowMenu();
  private readonly api = inject(AssetMovementApi);
  private readonly destroyRef = inject(DestroyRef);
  /** Date range chosen in the header: requests raised in it (sent to the service as from / to). */
  private readonly dateScope = inject(DateScopeService);

  /** Every movement in the date range (for the cards and filter lists). */
  readonly all = signal<AssetMovement[]>([]);
  /** Movements matching the server-side filters (status, type, search). */
  readonly rows = signal<AssetMovement[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly types = signal<string[]>([]);
  readonly statuses: { label: DStatus; value: string }[] = [
    { label: 'Ready for Dispatch', value: 'Approved' }, { label: 'In Transit', value: 'In Transit' }, { label: 'Received', value: 'Received' }
  ];

  d = signal({ req: '', type: '', status: '', from: '', to: '' });
  applied = signal({ req: '', type: '', status: '', from: '', to: '' });
  tab = signal<Tab>('transit'); pane = signal<Pane>('tracking'); search = signal(''); pageSize = signal(5); page = signal(1); selectedId = signal<string | null>(null); toast = signal('');
  busy = signal(false);
  readonly tracking = signal<MovementTracking | null>(null);
  readonly trackingError = signal('');

  /** Dispatch form (POST /{id}/dispatch) and the condition checklist done before it. */
  carrier = signal(''); trackingRef = signal(''); dispatchAt = signal(''); dispatchRemarks = signal('');
  checks = signal({ physical: false, accessories: false, photos: false });

  private readonly reload$ = new Subject<void>();

  constructor() {
    this.reload$.pipe(
      switchMap(() => {
        const f = this.applied(), range = rangeParams(this.dateScope.range());
        this.loading.set(true); this.error.set('');
        return forkJoin([
          this.api.list({ ...range }),
          this.api.list({ ...range, status: f.status || undefined, movementType: f.type || undefined, search: this.search().trim() || undefined })
        ]).pipe(catchError((e) => { this.error.set(mcError(e, 'Could not load movements.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((res) => {
      this.loading.set(false);
      this.all.set(res?.[0] ?? []); this.rows.set(res?.[1] ?? []);
      const sel = this.selectedId();
      if (!sel || !this.rows().some((r) => r.id === sel)) { const first = this.filtered()[0]; if (first) this.select(first.id); else { this.selectedId.set(null); this.tracking.set(null); } }
    });
    effect(() => { this.dateScope.value(); untracked(() => { this.page.set(1); this.load(); }); });
    this.api.options().pipe(takeUntilDestroyed()).subscribe({ next: (o) => this.types.set(o.movementTypes), error: () => this.types.set([]) });
  }

  private readonly today = (() => { const d = new Date(); d.setHours(0, 0, 0, 0); return d.getTime(); })();
  private ms(iso?: string | null): number { return iso ? new Date(iso).getTime() : NaN; }
  /** In transit and past the date the assets were required at the destination. */
  late(r: AssetMovement): boolean { return r.status === 'In Transit' && this.ms(r.requiredBy) < this.today; }

  readonly kpis = computed(() => {
    const l = this.all(), month = new Date(new Date(this.today).getFullYear(), new Date(this.today).getMonth(), 1).getTime();
    const transit = l.filter((r) => r.status === 'In Transit');
    const n = (v: number) => String(v).padStart(2, '0');
    return [
      { label: 'Dispatched (Today)', value: n(l.filter((r) => this.ms(r.dispatchedAt) >= this.today).length), tone: 'purple' },
      { label: 'In Transit', value: n(transit.length), tone: 'green' },
      { label: 'Expected (This Week)', value: n(transit.filter((r) => { const t = this.ms(r.requiredBy); return t >= this.today && t < this.today + 7 * DAY; }).length), tone: 'blue' },
      { label: 'Delayed', value: n(transit.filter((r) => this.late(r)).length), tone: 'amber' },
      { label: 'Exception', value: '–', tone: 'red' },
      { label: 'Completed (MTD)', value: n(l.filter((r) => r.status === 'Received' && this.ms(r.receivedAt) >= month).length), tone: 'lilac' }
    ];
  });
  readonly requests = computed(() => this.all().filter((r) => SHOWN.includes(r.status ?? '')).map((r) => r.movementNumber));
  readonly locs = computed(() => [...new Set(this.all().flatMap((r) => [placeText(r.fromLocation), placeText(r.toLocation)]).filter((x) => x !== '–'))].sort());
  readonly filtered = computed(() => {
    const f = this.applied(), t = this.tab();
    return this.rows().filter((r) =>
      SHOWN.includes(r.status ?? '') &&
      (t === 'all' || (t === 'transit' && (r.status === 'Approved' || r.status === 'In Transit')) || (t === 'received' && r.status === 'Received')) &&
      (!f.req || r.movementNumber === f.req) && (!f.from || placeText(r.fromLocation) === f.from) && (!f.to || placeText(r.toLocation) === f.to));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly sel = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? this.all().find((r) => r.id === this.selectedId()) ?? null);
  readonly progress = computed(() => {
    const r = this.sel();
    if (!r) return [];
    const tr = this.tracking(), seen = tr?.assets.find((a) => a.observedLocation)?.observedLocation;
    return [
      { t: 'Request Approved', n: r.approvedAt ? `${fmtDateTime(r.approvedAt)}${r.approvedBy ? ' – ' + r.approvedBy : ''}` : 'Approved', done: true },
      { t: 'Dispatched', n: r.dispatchedAt ? `${fmtDateTime(r.dispatchedAt)}${r.dispatchedBy ? ' – ' + r.dispatchedBy : ''}` : 'Pending – confirm dispatch below', done: !!r.dispatchedAt },
      { t: this.late(r) ? 'Delayed' : 'In Transit', n: r.status === 'In Transit' ? (seen ? `Current Location: ${seen}` : 'No location reported yet') : r.status === 'Received' ? 'Completed' : 'Pending', done: r.status === 'In Transit' || r.status === 'Received' },
      { t: 'Received', n: r.receivedAt ? `${fmtDateTime(r.receivedAt)}${r.receivedBy ? ' – ' + r.receivedBy : ''}` : 'Pending', done: r.status === 'Received' }
    ];
  });
  /** Activity from the movement's own timestamps. */
  readonly log = computed(() => {
    const r = this.sel();
    if (!r) return [];
    return [
      r.requestedAt && `Requested – ${r.requestedByName || r.requestedBy || '–'} · ${fmtDateTime(r.requestedAt)}`,
      r.approvedAt && `Approved – ${r.approvedBy || '–'} · ${fmtDateTime(r.approvedAt)}`,
      r.dispatchedAt && `Dispatched – ${r.dispatchedBy || '–'}${r.carrier ? ' via ' + r.carrier : ''} · ${fmtDateTime(r.dispatchedAt)}`,
      r.receivedAt && `Received – ${r.receivedBy || '–'}${r.receivedCondition ? ' (' + r.receivedCondition + ')' : ''} · ${fmtDateTime(r.receivedAt)}`,
      r.remarks && `Remarks: ${r.remarks}`
    ].filter((x): x is string => !!x);
  });
  /** First asset with a reported position: what the Live Tracking stats show. */
  readonly fix = computed<MovementAssetTracking | null>(() => { const a = this.tracking()?.assets ?? []; return a.find((x) => x.observedLocation || x.latitude != null) ?? a[0] ?? null; });
  readonly checksDone = computed(() => { const c = this.checks(); return c.physical && c.accessories && c.photos; });
  readonly canDispatch = computed(() => this.sel()?.status === 'Approved');

  load(): void { this.reload$.next(); }
  upd(k: 'req' | 'type' | 'status' | 'from' | 'to', v: string): void { this.d.update((x) => ({ ...x, [k]: v })); }
  apply(): void { this.applied.set(this.d()); this.page.set(1); this.load(); }
  reset(): void { const e = { req: '', type: '', status: '', from: '', to: '' }; this.d.set(e); this.applied.set(e); this.search.set(''); this.page.set(1); this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }
  go(p: number): void { this.page.set(Math.min(this.pages(), Math.max(1, p))); }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  status(r: AssetMovement): DStatus { return r.status === 'Approved' ? 'Ready for Dispatch' : (r.status as DStatus); }
  statusClass(s: DStatus): string { return ({ 'Ready for Dispatch': 'rd', 'In Transit': 'ip', Received: 'ap', Cancelled: 'un' } as Record<string, string>)[s] ?? 'un'; }
  typeKey(t?: string | null): string { return typeKey(t); }
  where(l: AssetMovement['fromLocation'] | undefined): string { return placeText(l); }
  dt(iso?: string | null): string { return fmtDateTime(iso); }
  fmt(iso?: string | null): string { return fmtDate(iso); }
  num(v: number | null | undefined, unit: string): string { return v == null ? '–' : `${Math.round(v * 10) / 10} ${unit}`; }

  select(id: string): void {
    this.selectedId.set(id); this.tracking.set(null); this.trackingError.set('');
    this.checks.set({ physical: false, accessories: false, photos: false });
    this.carrier.set(''); this.trackingRef.set(''); this.dispatchRemarks.set(''); this.dispatchAt.set(this.localNow());
    this.api.tracking(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (t) => { if (this.selectedId() === id) this.tracking.set(t); },
      error: (e) => { if (this.selectedId() === id) this.trackingError.set(mcError(e, 'Tracking is not available for this movement.')); }
    });
  }

  advanceLabel(): string { const s = this.sel()?.status; return s === 'Approved' ? 'Dispatch (below)' : s === 'In Transit' ? 'Mark Received' : 'Completed'; }
  canAdvance(): boolean { return this.sel()?.status === 'In Transit'; }
  /** In Transit → Received (condition and remarks are recorded on the Receipt / History page). */
  advance(): void {
    const r = this.sel();
    if (!r || !this.canAdvance() || this.busy()) return;
    this.busy.set(true);
    this.api.receive(r.id, { receivedAt: new Date().toISOString() }).subscribe({
      next: (m) => { this.busy.set(false); this.flash(`${m.movementNumber} marked Received.`); this.load(); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The movement could not be marked received.')); }
    });
  }
  /** Picks the first movement ready for dispatch. */
  dispatchNew(): void {
    const next = this.rows().find((r) => r.status === 'Approved') ?? this.all().find((r) => r.status === 'Approved');
    if (!next) { this.flash('No approved movement is waiting for dispatch.'); return; }
    this.tab.set('transit'); this.select(next.id);
  }
  setCheck(k: 'physical' | 'accessories' | 'photos', v: boolean): void { this.checks.update((c) => ({ ...c, [k]: v })); }
  confirmDispatch(): void {
    const r = this.sel();
    if (!r || !this.canDispatch() || this.busy()) return;
    if (!this.checksDone()) { this.flash('Complete the condition verification checklist first.'); return; }
    const at = this.dispatchAt() ? new Date(this.dispatchAt()) : null;
    this.busy.set(true);
    this.api.dispatch(r.id, {
      carrier: this.carrier().trim() || null, trackingReference: this.trackingRef().trim() || null,
      dispatchedAt: at && !isNaN(at.getTime()) ? at.toISOString() : null, remarks: this.dispatchRemarks().trim() || null
    }).subscribe({
      next: (m) => { this.busy.set(false); this.flash(`${m.movementNumber} dispatched – now In Transit.`); this.load(); this.select(m.id); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The movement could not be dispatched.')); }
    });
  }

  exportCsv(): void {
    const f = this.applied(), st = this.statuses.find((s) => s.value === f.status)?.label;
    const status = st === 'Ready for Dispatch' ? 'Approved' : st === 'Received' ? 'Completed' : st;
    this.api.boardExport({ stage: 'dispatch', movementType: f.type || undefined, status, search: this.search().trim(), ...rangeParams(this.dateScope.range()) }).subscribe({
      next: (r) => mcSaveFile(r.body as Blob, r.headers.get('Content-Disposition'), 'movement-dispatch.csv'),
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }

  private localNow(): string { const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 16); }
  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 4000); }
}
