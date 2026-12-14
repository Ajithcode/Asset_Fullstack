import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable, Subject, catchError, debounceTime, forkJoin, of, switchMap } from 'rxjs';
import { AccessService, AuthService, DateScopeService } from 'shared-ui';
import { MovementNav } from '../movement-nav/movement-nav';
import { RowMenu } from '../row-menu/row-menu';
import { mcError, mcSaveFile } from '../mc-api';
import {
  AssetMovement, AssetMovementApi, AssetMovementRequest, BoardView, MovementAssetOption, MovementAttachment, MovementBoardRow, MovementBusinessUnit,
  MovementPlace, MovementWorkflow, fmtDate, fmtDateTime, initialsOf, placeText, rangeParams, typeKey
} from './asset-movement.api';

type Tab = 'requests' | 'mine' | 'awaiting';
type ActKind = 'cancel' | 'reschedule';
const VIEW: Record<Tab, BoardView> = { requests: 'requests', mine: 'my-requests', awaiting: 'awaiting-my-approval' };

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
  private readonly api = inject(AssetMovementApi);
  private readonly destroyRef = inject(DestroyRef);
  /** Date range chosen in the header: requests raised in it (sent to the service as from / to). */
  private readonly dateScope = inject(DateScopeService);
  private readonly access = inject(AccessService);
  private readonly auth = inject(AuthService);

  /** Signed-in user: the service records the request under this user. */
  readonly me = computed(() => this.access.access()?.displayName || this.auth.getUser()?.userName || '–');

  /* ---- list ---- */
  readonly rows = signal<MovementBoardRow[]>([]);
  readonly total = signal(0);
  readonly totalPages = signal(1);
  readonly loading = signal(false);
  readonly error = signal('');

  /** Submitted requests (drafts excluded), each counted once by its current status: Total = sum of the status tiles. */
  readonly kpis = signal<{ label: string; value: string; tone: string }[]>([
    { label: 'Total Requests', value: '–', tone: 'purple' }, { label: 'Approved', value: '–', tone: 'green' }, { label: 'In Progress', value: '–', tone: 'blue' },
    { label: 'Pending Approval', value: '–', tone: 'amber' }, { label: 'Rejected', value: '–', tone: 'red' }, { label: 'Completed', value: '–', tone: 'lilac' },
    { label: 'Cancelled', value: '–', tone: 'grey' }
  ]);

  /* ---- form sources ---- */
  readonly types = signal<string[]>([]);
  readonly priorities = signal<string[]>([]);
  readonly units = signal<MovementBusinessUnit[]>([]);
  readonly locations = signal<MovementPlace[]>([]);
  readonly drafts = signal<AssetMovement[]>([]);
  readonly assetOptions = signal<MovementAssetOption[]>([]);
  readonly assetTotal = signal(0);
  readonly assetsLoading = signal(false);
  readonly stepNames = ['Request Details', 'Select Assets', 'Movement Details', 'Review & Submit'];

  tab = signal<Tab>('requests'); search = signal(''); pageSize = signal(5); page = signal(1); selectedId = signal<string | null>(null); toast = signal('');
  step = signal(1); tried = signal(false); busy = signal(false);
  draftId = signal<string | null>(null);
  fType = signal(''); fPriority = signal('Normal'); fTitle = signal(''); fUnit = signal('');
  fReason = signal(''); fAssets = signal<MovementAssetOption[]>([]);
  fFrom = signal(''); fTo = signal(''); fDate = signal(''); fArrival = signal('');
  fDocs = signal<MovementAttachment[]>([]); uploading = signal(0);
  assetQuery = signal(''); bulkFile = signal('');

  /** Selected request: details and its Workflow & Approvals panel (the configured template when none is selected). */
  readonly sel = signal<AssetMovement | null>(null);
  readonly workflow = signal<MovementWorkflow | null>(null);

  /** Cancel / reschedule dialog. */
  act = signal<{ kind: ActKind; id: string; no: string } | null>(null); actReason = signal(''); actDate = signal(''); actArrival = signal(''); actTried = signal(false);

  private readonly reload$ = new Subject<void>();
  private readonly assetSearch$ = new Subject<string>();

  constructor() {
    this.reload$.pipe(
      switchMap(() => {
        this.loading.set(true); this.error.set('');
        return this.api.board({ view: VIEW[this.tab()], stage: 'request', search: this.search().trim(), page: this.page(), pageSize: this.pageSize(), ...rangeParams(this.dateScope.range()) })
          .pipe(catchError((e) => { this.error.set(mcError(e, 'Could not load movement requests.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((res) => {
      this.loading.set(false);
      this.rows.set(res?.rows ?? []); this.total.set(res?.totalCount ?? 0); this.totalPages.set(res?.totalPages ?? 1);
      if (res && res.page !== this.page()) this.page.set(res.page);
      if (res && !this.selectedId() && res.rows.length) this.select(res.rows[0].id);
    });
    this.assetSearch$.pipe(
      debounceTime(300),
      switchMap((q) => {
        this.assetsLoading.set(true);
        return this.api.assetOptions({ search: q.trim(), pageSize: 50, excludeMovementId: this.draftId() ?? undefined })
          .pipe(catchError((e) => { this.flash(mcError(e, 'Could not load assets.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((p) => { this.assetsLoading.set(false); this.assetOptions.set(p?.assets ?? []); this.assetTotal.set(p?.totalCount ?? 0); });

    effect(() => { this.dateScope.value(); untracked(() => { this.page.set(1); this.load(); }); });
    this.loadSummary();
    this.loadDrafts();
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => { this.types.set(o.movementTypes); this.priorities.set(o.priorities); if (!this.fType()) this.fType.set(o.movementTypes[0] ?? ''); },
      error: (e) => this.flash(mcError(e, 'Could not load movement types.'))
    });
    this.api.businessUnits().pipe(takeUntilDestroyed()).subscribe({ next: (u) => this.units.set(u), error: () => this.units.set([]) });
    this.api.places().pipe(takeUntilDestroyed()).subscribe({ next: (p) => this.locations.set(p), error: () => this.locations.set([]) });
    this.api.workflowTemplate().pipe(takeUntilDestroyed()).subscribe({ next: (w) => { if (!this.selectedId()) this.workflow.set(w); }, error: () => undefined });
    this.assetSearch$.next('');
  }

  readonly pages = computed(() => Math.max(1, this.totalPages()));
  readonly flow = computed(() =>
    (this.workflow()?.stages ?? []).map((s) => ({
      t: s.role ? `${s.label} (${s.role})` : s.label,
      s: s.badge ?? (s.at ? fmtDateTime(s.at) : s.assigneeName ?? (s.state === 'skipped' ? 'Not Required' : '')),
      cls: s.state === 'done' ? 'done' : s.state === 'current' ? 'cur' : ''
    }))
  );
  readonly actRow = computed(() => { const a = this.act(), s = this.sel(); return a && s?.id === a.id ? s : null; });
  readonly selNote = computed(() => {
    const s = this.sel();
    if (!s) return '';
    if (s.cancellationReason) return `Cancelled: ${s.cancellationReason}`;
    if (s.rejectionReason) return `Rejected: ${s.rejectionReason}`;
    return s.remarks ?? '';
  });

  load(): void { this.reload$.next(); }
  loadSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (s) => this.kpis.set([
        { label: 'Total Requests', value: String(s.total), tone: 'purple' }, { label: 'Approved', value: String(s.approved), tone: 'green' }, { label: 'In Progress', value: String(s.inTransit), tone: 'blue' },
        { label: 'Pending Approval', value: String(s.requested), tone: 'amber' }, { label: 'Rejected', value: String(s.rejected), tone: 'red' }, { label: 'Completed', value: String(s.received), tone: 'lilac' },
        { label: 'Cancelled', value: String(s.cancelled), tone: 'grey' }
      ]),
      error: () => undefined
    });
  }
  loadDrafts(): void { this.api.drafts().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (d) => this.drafts.set(d), error: () => this.drafts.set([]) }); }

  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); this.load(); }
  setSearch(v: string): void { this.search.set(v); this.page.set(1); this.load(); }
  setPageSize(n: number): void { this.pageSize.set(n); this.page.set(1); this.load(); }
  go(p: number): void { const n = Math.min(this.pages(), Math.max(1, p)); if (n !== this.page()) { this.page.set(n); this.load(); } }
  pageNumbers(): number[] { return Array.from({ length: this.pages() }, (_, i) => i + 1); }
  initials(n?: string | null): string { return initialsOf(n); }
  typeKey(t?: string | null): string { return typeKey(t); }
  dt(iso?: string | null): string { return fmtDateTime(iso); }
  fmt(iso?: string | null): string { return fmtDate(iso); }
  where(l: AssetMovement['fromLocation'] | undefined): string { return placeText(l); }
  statusClass(s: string): string { return ({ 'Pending Approval': 'pa', 'In Transit': 'ip', Approved: 'ap', Completed: 'cp', Rejected: 'rj', Cancelled: 'un' } as Record<string, string>)[s] ?? 'un'; }
  canCancel(s?: string | null): boolean { return s === 'Pending Approval' || s === 'Approved' || s === 'In Transit' || s === 'Requested'; }
  canReschedule(s?: string | null): boolean { return s === 'Pending Approval' || s === 'Requested'; }

  select(id: string): void {
    this.selectedId.set(id);
    forkJoin([this.api.get(id), this.api.workflow(id)]).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ([m, w]) => { if (this.selectedId() === id) { this.sel.set(m); this.workflow.set(w); } },
      error: (e) => this.flash(mcError(e, 'Could not load the request.'))
    });
  }

  exportCsv(): void {
    this.api.boardExport({ view: VIEW[this.tab()], stage: 'request', search: this.search().trim(), ...rangeParams(this.dateScope.range()) }).subscribe({
      next: (r) => mcSaveFile(r.body as Blob, r.headers.get('Content-Disposition'), 'movement-requests.csv'),
      error: (e) => this.flash(mcError(e, 'Export failed.'))
    });
  }

  /* ---- Create Movement Request ---- */
  setAssetQuery(v: string): void { this.assetQuery.set(v); this.assetSearch$.next(v); }
  isPicked(a: MovementAssetOption): boolean { return this.fAssets().some((x) => x.assetId === a.assetId); }
  toggleAsset(a: MovementAssetOption): void {
    if (a.openMovementNumber && !this.isPicked(a)) return;
    this.fAssets.update((l) => (l.some((x) => x.assetId === a.assetId) ? l.filter((x) => x.assetId !== a.assetId) : [...l, a]));
  }
  selectShown(): void { this.fAssets.update((l) => [...l, ...this.assetOptions().filter((a) => !a.openMovementNumber && !l.some((x) => x.assetId === a.assetId))]); }
  clearAssets(): void { this.fAssets.set([]); }
  /** Bulk import: a CSV of asset codes / tags / ids, matched against the registered assets. */
  importBulk(e: Event): void {
    const input = e.target as HTMLInputElement, f = input.files?.[0];
    input.value = '';
    if (!f) return;
    this.bulkFile.set(f.name);
    f.text().then((txt) => {
      const ids = new Set(txt.split(/[\s,;"]+/).map((x) => x.trim().toLowerCase()).filter(Boolean));
      this.api.assetOptions({ pageSize: 200 }).subscribe({
        next: (p) => {
          const hit = p.assets.filter((a) => !a.openMovementNumber && [a.assetId, a.assetCode, a.assetTag].some((v) => v && ids.has(v.toLowerCase())));
          this.fAssets.update((l) => [...l, ...hit.filter((a) => !l.some((x) => x.assetId === a.assetId))]);
          this.flash(`${f.name}: ${hit.length} asset(s) matched and selected.`);
        },
        error: (err) => this.flash(mcError(err, 'Could not match the imported assets.'))
      });
    });
  }
  onFiles(e: Event): void {
    const input = e.target as HTMLInputElement, list: File[] = input.files ? Array.from(input.files) : [];
    input.value = '';
    for (const f of list) {
      this.uploading.update((n) => n + 1);
      this.api.upload(f).subscribe({
        next: (a) => { this.uploading.update((n) => n - 1); this.fDocs.update((d) => [...d, a]); },
        error: (err) => { this.uploading.update((n) => n - 1); this.flash(mcError(err, `${f.name} could not be uploaded.`)); }
      });
    }
  }
  removeDoc(url: string): void { this.fDocs.update((d) => d.filter((x) => x.fileUrl !== url)); }
  size(b?: number | null): string { return b == null ? '–' : b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB'; }

  valid(s: number): boolean {
    if (s === 1) return !!this.fType() && !!this.fTitle().trim() && !!this.fReason().trim() && !!this.fUnit() && !!this.fPriority();
    if (s === 2) return this.fAssets().length > 0;
    if (s === 3) return !!this.fFrom() && !!this.fTo() && this.fFrom() !== this.fTo() && !!this.fDate() && this.arrivalOk();
    return true;
  }
  arrivalOk(): boolean { return !!this.fArrival() && this.fArrival() >= this.fDate(); }
  goStep(n: number): void { if (n <= this.step() || this.valid(this.step())) { this.step.set(n); this.tried.set(false); } else this.tried.set(true); }
  next(): void { if (this.step() === 4) { this.submit(); } else this.goStep(this.step() + 1); }
  back(): void { this.step.update((s) => Math.max(1, s - 1)); }
  cancel(): void { this.resetForm(); }
  newRequest(): void { this.resetForm(); }

  private body(assets = this.fAssets()): AssetMovementRequest {
    const place = (label: string) => this.locations().find((l) => l.label === label)?.location ?? null;
    const bu = this.units().find((u) => (u.id ?? u.name) === this.fUnit()) ?? null;
    return {
      movementType: this.fType() || null, priority: this.fPriority() || null, title: this.fTitle().trim() || null, reason: this.fReason().trim() || null,
      businessUnit: bu ? { id: bu.id ?? null, code: bu.code ?? null, name: bu.name } : null,
      assets: assets.map((a) => ({ assetId: a.assetId, assetTag: a.assetTag || a.assetCode || null, assetName: a.assetName ?? null, category: a.category ?? null })),
      fromLocation: place(this.fFrom()), toLocation: place(this.fTo()),
      scheduledDate: this.fDate() || null, requiredBy: this.fArrival() || null, attachments: this.fDocs()
    };
  }
  submit(): void {
    for (const s of [1, 2, 3]) if (!this.valid(s)) { this.step.set(s); this.tried.set(true); return; }
    if (this.busy() || this.uploading()) return;
    const draft = this.draftId(), body = this.body();
    const call: Observable<AssetMovement> = draft ? this.api.update(draft, body).pipe(switchMap(() => this.api.submit(draft))) : this.api.create(body);
    this.busy.set(true);
    call.subscribe({
      next: (m) => { this.busy.set(false); this.afterSave(m.id); this.flash(`${m.movementNumber} submitted for approval.`); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The request could not be submitted.')); }
    });
  }
  saveDraft(): void {
    if (this.busy() || this.uploading()) return;
    const draft = this.draftId(), body = this.body();
    this.busy.set(true);
    (draft ? this.api.update(draft, body) : this.api.createDraft(body)).subscribe({
      next: (m) => { this.busy.set(false); this.draftId.set(m.id); this.loadDrafts(); this.flash(`Draft ${m.movementNumber} saved.`); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The draft could not be saved.')); }
    });
  }
  /** Bulk Request: one request per selected asset, saved together (nothing is saved if any one is invalid). */
  submitBulk(): void {
    for (const s of [1, 2, 3]) if (!this.valid(s)) { this.step.set(s); this.tried.set(true); this.flash('Fill in the request (with at least one asset) first; Bulk Request sends one request per selected asset.'); return; }
    if (this.busy() || this.uploading()) return;
    this.busy.set(true);
    this.api.bulk(this.fAssets().map((a) => this.body([a]))).subscribe({
      next: (list) => { this.busy.set(false); this.afterSave(list[0]?.id ?? null); this.flash(`${list.length} movement request(s) submitted for approval.`); },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, 'The bulk request could not be submitted.')); }
    });
  }
  resumeDraft(id: string): void {
    const d = this.drafts().find((x) => x.id === id);
    if (!d) return;
    const label = (l: AssetMovement['fromLocation']) => this.locations().find((p) => p.location.siteId === l?.siteId && (p.location.buildingId ?? null) === (l?.buildingId ?? null) && (p.location.floorId ?? null) === (l?.floorId ?? null))?.label ?? '';
    this.draftId.set(d.id);
    this.fType.set(d.movementType || this.types()[0] || ''); this.fPriority.set(d.priority || 'Normal'); this.fTitle.set(d.title ?? ''); this.fReason.set(d.reason ?? '');
    this.fUnit.set(d.businessUnit ? d.businessUnit.id ?? d.businessUnit.name : '');
    this.fAssets.set(d.assets.map((a) => ({ assetId: a.assetId, assetCode: a.assetTag ?? a.assetId, assetTag: a.assetTag, assetName: a.assetName, category: a.category })));
    this.fFrom.set(label(d.fromLocation)); this.fTo.set(label(d.toLocation));
    this.fDate.set(d.scheduledDate?.slice(0, 10) ?? ''); this.fArrival.set(d.requiredBy?.slice(0, 10) ?? '');
    this.fDocs.set(d.attachments ?? []);
    this.step.set(1); this.tried.set(false);
  }
  private afterSave(id: string | null): void {
    this.resetForm(); this.loadDrafts(); this.loadSummary();
    this.tab.set('requests'); this.page.set(1);
    if (id) this.select(id);
    this.load();
  }
  private resetForm(): void {
    this.draftId.set(null); this.step.set(1); this.tried.set(false);
    this.fType.set(this.types()[0] ?? ''); this.fPriority.set('Normal'); this.fTitle.set(''); this.fUnit.set(''); this.fReason.set('');
    this.fAssets.set([]); this.fFrom.set(''); this.fTo.set(''); this.fDate.set(''); this.fArrival.set(''); this.fDocs.set([]); this.bulkFile.set('');
  }

  /* ---- cancel / reschedule ---- */
  openAct(kind: ActKind, r: { id: string; no: string }): void {
    if (this.selectedId() !== r.id) this.select(r.id);
    this.act.set({ kind, id: r.id, no: r.no }); this.actReason.set(''); this.actTried.set(false);
    const s = this.sel()?.id === r.id ? this.sel() : null;
    this.actDate.set(s?.scheduledDate?.slice(0, 10) ?? ''); this.actArrival.set(s?.requiredBy?.slice(0, 10) ?? '');
  }
  closeAct(): void { this.act.set(null); }
  actValid(): boolean {
    const a = this.act();
    if (!a || !this.actReason().trim()) return false;
    return a.kind === 'cancel' || (!!this.actDate() && !!this.actArrival() && this.actArrival() >= this.actDate());
  }
  confirmAct(): void {
    const a = this.act();
    if (!a || this.busy()) return;
    if (!this.actValid()) { this.actTried.set(true); return; }
    const why = this.actReason().trim();
    let call: Observable<AssetMovement>;
    if (a.kind === 'cancel') call = this.api.cancel(a.id, why);
    else {
      const m = this.actRow();
      if (!m) { this.flash('The request is still loading. Try again.'); return; }
      // PUT replaces the whole form: send the request as stored with the new dates; the reason is kept in Remarks.
      call = this.api.update(m.id, {
        movementType: m.movementType, assets: m.assets, fromLocation: m.fromLocation, toLocation: m.toLocation, reason: m.reason, priority: m.priority,
        scheduledDate: this.actDate(), requiredBy: this.actArrival(), remarks: `Rescheduled: ${why}`, attachments: m.attachments, title: m.title,
        businessUnit: m.businessUnit, requestedByName: m.requestedByName
      });
    }
    this.busy.set(true);
    call.subscribe({
      next: (m) => {
        this.busy.set(false); this.act.set(null);
        this.flash(a.kind === 'cancel' ? `${m.movementNumber} cancelled.` : `${m.movementNumber} rescheduled to ${this.fmt(m.scheduledDate)}.`);
        this.loadSummary(); this.load(); this.select(m.id);
      },
      error: (e) => { this.busy.set(false); this.flash(mcError(e, a.kind === 'cancel' ? 'The request could not be cancelled.' : 'The request could not be rescheduled.')); }
    });
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 4000); }
}
