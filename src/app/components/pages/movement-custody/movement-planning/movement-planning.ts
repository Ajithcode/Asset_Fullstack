import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, Subject, catchError, debounceTime, of, switchMap } from 'rxjs';
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { environment } from '../../../../../environments/environment';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError } from '../mc-api';
import { AssetMovementApi, MovementAssetOption, fmtDate, fmtDateTime } from '../movement-request/asset-movement.api';
import {
  MovementPlan, MovementPlanApi, MovementPlanOptions, MovementPlanRequest, MovementPlanSummary, PlanCalendarEvent, PlanConflict,
  PlanDriverOption, PlanLocationOption, PlanSite, PlanVehicleOption, crewText, planToRequest
} from './movement-plan.api';

type View = 'calendar' | 'list' | 'board';
type Side = 'from' | 'to';
interface Day { iso: string; day: number; inMonth: boolean; today: boolean; weekend: boolean; events: PlanCalendarEvent[]; }
interface PickedAsset { assetId: string; label: string; }
interface Draft {
  title: string; planType: string; transportMode: string;
  fromSiteId: string; fromLocation: string; toSiteId: string; toLocation: string;
  start: string; end: string; vehicleId: string; driverId: string; crew: string; cost: number | null; notes: string;
  assets: PickedAsset[];
}

/** Stages a plan goes through; Rejected and Cancelled end it early. */
const STAGES = ['Draft', 'Planned', 'Converted', 'Completed'];
const STATUS_CLASS: Record<string, string> = { Draft: 'dr', Planned: 'pl', Converted: 'cv', Completed: 'cp', Rejected: 'cx', Cancelled: 'cx' };
const TYPE_CLASSES = ['reloc', 'mob', 'rebal', 'demob', 'mnt', 'disp'];
const MODE_ICON: Record<string, string> = { Truck: '🚛', Van: '🚐', Trailer: '🚚', Forklift: '🏗', Crane: '🏗', 'Hand Carry': '🧳', Courier: '📦', 'Third-party Logistics': '📦' };
const CONFLICT_ICON: Record<string, string> = { Asset: '📦', Vehicle: '🚚', Driver: '🧑‍✈️', Crew: '👷' };
const MONTH = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

const pad = (n: number): string => String(n).padStart(2, '0');
const toIso = (d: Date): string => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const parse = (iso: string): Date => new Date(`${iso}T00:00`);
const addDays = (iso: string, n: number): string => { const d = parse(iso); d.setDate(d.getDate() + n); return toIso(d); };
const short = (iso: string): string => { const d = parse(iso); return `${pad(d.getDate())} ${MON[d.getMonth()]}`; };
const mondayOf = (iso: string): string => { const d = parse(iso); return addDays(iso, -((d.getDay() + 6) % 7)); };
/** The service keeps plan days as UTC midnights: their calendar day is the first 10 characters. */
const day = (dt: string): string => (dt ?? '').slice(0, 10);
const todayIso = (): string => toIso(new Date());

const emptyDraft = (): Draft => ({
  title: '', planType: '', transportMode: '', fromSiteId: '', fromLocation: '', toSiteId: '', toLocation: '',
  start: todayIso(), end: todayIso(), vehicleId: '', driverId: '', crew: '', cost: null, notes: '', assets: []
});

@Component({
  selector: 'app-movement-planning',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './movement-planning.html',
  styleUrls: ['../mc-shared.css', './movement-planning.css']
})
export class MovementPlanning {
  private readonly api = inject(MovementPlanApi);
  private readonly movementApi = inject(AssetMovementApi);
  private readonly destroyRef = inject(DestroyRef);
  /** Site chosen in the header; plans touching a site outside the header's list stay visible. */
  private readonly siteScope = inject(SiteScopeService);

  readonly weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  readonly mrLink = '/movement-custody/asset-movement/movement-request';
  readonly stages = STAGES;
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly crewText = crewText;
  readonly conflictIcon = CONFLICT_ICON;

  /* ---- reference data (API) ---- */
  readonly options = signal<MovementPlanOptions | null>(null);
  readonly sites = signal<PlanSite[]>([]);
  readonly summary = signal<MovementPlanSummary | null>(null);
  readonly summaryError = signal('');

  /* ---- list / board ---- */
  readonly rows = signal<MovementPlan[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');

  /* ---- calendar ---- */
  readonly events = signal<PlanCalendarEvent[]>([]);
  readonly calLoading = signal(false);
  readonly calError = signal('');

  view = signal<View>('calendar'); calMode = signal<'month' | 'week'>('month'); anchor = signal(todayIso());
  siteF = signal(''); typeF = signal(''); statusF = signal(''); dateFrom = signal(''); dateTo = signal('');
  qInput = signal(''); q = signal('');
  toast = signal('');

  /* ---- detail drawer ---- */
  selectedId = signal('');
  readonly sel = signal<MovementPlan | null>(null);
  readonly selLoading = signal(false);
  readonly selError = signal('');
  readonly selConflicts = signal<PlanConflict[] | null>(null);
  readonly conflictsAt = signal('');
  readonly conflictsLoading = signal(false);
  readonly acting = signal(false);

  /* ---- cancel / delete confirmation ---- */
  act = signal<{ kind: 'cancel' | 'delete'; plan: MovementPlan } | null>(null); actReason = signal(''); actErr = signal('');

  /* ---- new / edit dialog ---- */
  dialog = signal(false); editingId = signal<string | null>(null); draft = signal<Draft>(emptyDraft());
  formErr = signal(''); busy = signal(false);
  readonly formConflicts = signal<PlanConflict[] | null>(null);
  readonly fromPlaces = signal<PlanLocationOption[]>([]);
  readonly toPlaces = signal<PlanLocationOption[]>([]);
  readonly vehicles = signal<PlanVehicleOption[]>([]);
  readonly drivers = signal<PlanDriverOption[]>([]);
  readonly resourcesLoading = signal(false);
  assetQ = signal('');
  readonly assetOptions = signal<MovementAssetOption[]>([]);
  readonly assetTotal = signal(0);
  readonly assetsLoading = signal(false);

  private readonly reload$ = new Subject<void>();
  private readonly calendar$ = new Subject<{ from: string; to: string; siteId: string }>();
  private readonly search$ = new Subject<string>();
  private readonly assetSearch$ = new Subject<string>();

  constructor() {
    this.reload$.pipe(
      switchMap(() => {
        this.loading.set(true); this.error.set('');
        return this.api.list({
          search: this.q().trim(), status: this.statusF(), planType: this.typeF(), siteId: this.siteF(), from: this.dateFrom(), to: this.dateTo()
        }).pipe(catchError((e) => { this.error.set(mcError(e, 'Could not load movement plans.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((list) => { this.loading.set(false); this.rows.set(list ?? []); });

    this.calendar$.pipe(
      switchMap(({ from, to, siteId }) => {
        this.calLoading.set(true); this.calError.set('');
        return this.api.calendar(from, to, siteId || undefined)
          .pipe(catchError((e) => { this.calError.set(mcError(e, 'Could not load the planning calendar.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((ev) => { this.calLoading.set(false); this.events.set(ev ?? []); });

    this.search$.pipe(debounceTime(300), takeUntilDestroyed()).subscribe((v) => this.q.set(v));

    this.assetSearch$.pipe(
      debounceTime(300),
      switchMap((q) => {
        this.assetsLoading.set(true);
        return this.movementApi.assetOptions({ search: q.trim(), pageSize: 50 })
          .pipe(catchError((e) => { this.formErr.set(mcError(e, 'Could not load assets.')); return of(null); }));
      }),
      takeUntilDestroyed()
    ).subscribe((p) => { this.assetsLoading.set(false); this.assetOptions.set(p?.assets ?? []); this.assetTotal.set(p?.totalCount ?? 0); });

    // List: reload when a server-side filter changes.
    effect(() => {
      this.q(); this.statusF(); this.typeF(); this.siteF(); this.dateFrom(); this.dateTo();
      untracked(() => this.load());
    });
    // Calendar: the visible grid's days.
    effect(() => {
      const range = this.gridRange(), siteId = this.siteF();
      untracked(() => this.calendar$.next({ ...range, siteId }));
    });

    this.loadSummary();
    this.api.options().pipe(takeUntilDestroyed()).subscribe({
      next: (o) => this.options.set(o),
      error: (e) => this.flash(mcError(e, 'Could not load plan types and transport modes.'))
    });
    this.api.sites().pipe(takeUntilDestroyed()).subscribe({ next: (s) => this.sites.set(s), error: () => this.sites.set([]) });
  }

  // ================================================================ derived

  readonly planTypes = computed(() => this.options()?.planTypes ?? []);
  readonly modes = computed(() => this.options()?.transportModes ?? []);
  readonly statuses = computed(() => this.options()?.statuses ?? []);
  readonly currency = computed(() => this.options()?.currency ?? this.summary()?.currency ?? '');
  readonly boardStatuses = computed(() => this.statuses().filter((s) => s !== 'Cancelled' && s !== 'Rejected'));

  /** Rows inside the header's site scope. */
  readonly filtered = computed(() => this.rows()
    .filter((r) => [r.fromLocation?.siteName, r.toLocation?.siteName].some((s) => !siteIdOf(s) || this.siteScope.matches(s)))
    .sort((a, b) => a.plannedStart.localeCompare(b.plannedStart) || a.planNumber.localeCompare(b.planNumber)));

  readonly board = computed(() => this.boardStatuses().map((s) => ({ status: s, items: this.filtered().filter((r) => r.status === s) })));
  readonly offBoardCount = computed(() => this.filtered().filter((r) => r.status === 'Cancelled' || r.status === 'Rejected').length);

  readonly kpis = computed(() => {
    const s = this.summary(), v = (n?: number | null) => (s ? String(n ?? 0) : '–');
    return [
      { label: `Planned Moves (next ${s?.days ?? 30} days)`, value: v(s?.plannedNext), tone: 'purple' },
      { label: 'Drafts', value: v(s?.byStatus?.['Draft']), tone: 'blue' },
      { label: 'Planned', value: v(s?.byStatus?.['Planned']), tone: 'amber' },
      { label: 'Est. Cost (active plans)', value: s ? this.money(s.estimatedCostActive, s.currency) : '–', tone: 'lilac' },
      { label: 'Converted to Requests', value: v(s?.convertedToRequests), tone: 'green' },
      { label: 'Completed', value: v(s?.completed), tone: 'green' }
    ];
  });

  /** First and last day shown by the calendar grid. */
  readonly gridRange = computed(() => {
    const a = parse(this.anchor()), month = this.calMode() === 'month';
    const from = month ? mondayOf(toIso(new Date(a.getFullYear(), a.getMonth(), 1))) : mondayOf(this.anchor());
    return { from, to: addDays(from, month ? 41 : 6) };
  });

  readonly calTitle = computed(() => {
    const a = parse(this.anchor());
    if (this.calMode() === 'month') return `${MONTH[a.getMonth()]} ${a.getFullYear()}`;
    const m = mondayOf(this.anchor());
    return `Week of ${short(m)} – ${short(addDays(m, 6))} ${parse(addDays(m, 6)).getFullYear()}`;
  });

  /** Calendar events after the type / status / search filters and the header site scope. */
  readonly calEvents = computed(() => {
    const t = this.typeF(), st = this.statusF(), q = this.q().trim().toLowerCase();
    return this.events().filter((e) =>
      (!t || e.planType === t) && (!st || e.status === st) &&
      [e.fromLabel, e.toLabel].some((s) => !siteIdOf(s) || this.siteScope.matches(s)) &&
      (!q || [e.planNumber, e.title, e.fromLabel, e.toLabel, e.vehicleName ?? '', e.driverName ?? ''].some((v) => v.toLowerCase().includes(q))));
  });

  readonly days = computed<Day[]>(() => {
    const a = parse(this.anchor()), month = this.calMode() === 'month', { from } = this.gridRange(), today = todayIso(), events = this.calEvents();
    return Array.from({ length: month ? 42 : 7 }, (_, i) => {
      const iso = addDays(from, i), d = parse(iso);
      return {
        iso, day: d.getDate(), inMonth: !month || d.getMonth() === a.getMonth(), today: iso === today,
        weekend: d.getDay() === 0 || d.getDay() === 6, events: events.filter((e) => day(e.start) <= iso && iso <= day(e.end))
      };
    });
  });

  // ================================================================ display helpers

  money(n: number, currency = this.currency()): string { return `${currency} ${Number(n ?? 0).toLocaleString('en-US')}`.trim(); }
  window(start: string, end: string): string { const s = day(start), e = day(end); return s === e ? short(s) : `${short(s)} – ${short(e)}`; }
  stClass(s: string): string { return STATUS_CLASS[s] ?? 'dr'; }
  typeClass(t: string): string { const i = this.planTypes().indexOf(t); return i < 0 ? 'reloc' : TYPE_CLASSES[i % TYPE_CLASSES.length]; }
  modeIcon(m: string): string { return MODE_ICON[m] ?? '🚚'; }
  stageClass(stage: string, status: string): string {
    const i = STAGES.indexOf(stage), cur = STAGES.indexOf(status);
    return i < cur || status === 'Completed' ? 'done' : i === cur ? 'cur' : 'todo';
  }
  needsVehicle(mode: string): boolean { return (this.options()?.modesNeedingVehicle ?? []).includes(mode); }
  canEdit(p: MovementPlan): boolean { return p.status === 'Draft' || p.status === 'Planned'; }
  canCancel(p: MovementPlan): boolean { return p.status === 'Draft' || p.status === 'Planned' || p.status === 'Converted'; }
  canDelete(p: MovementPlan): boolean { return p.status !== 'Converted' && p.status !== 'Completed'; }

  // ================================================================ loading

  load(): void { this.reload$.next(); }
  reloadCalendar(): void { this.calendar$.next({ ...this.gridRange(), siteId: this.siteF() }); }
  loadSummary(): void {
    this.summaryError.set('');
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (s) => this.summary.set(s),
      error: (e) => this.summaryError.set(mcError(e, 'Could not load the planning summary.'))
    });
  }
  private refreshAll(): void { this.load(); this.reloadCalendar(); this.loadSummary(); }

  // ================================================================ view / calendar / filters

  setSearch(v: string): void { this.qInput.set(v); this.search$.next(v); }
  shift(dir: number): void {
    if (this.calMode() === 'week') { this.anchor.set(addDays(this.anchor(), dir * 7)); return; }
    const a = parse(this.anchor());
    this.anchor.set(toIso(new Date(a.getFullYear(), a.getMonth() + dir, 1)));
  }
  goToday(): void { this.anchor.set(todayIso()); }
  openDay(iso: string): void { this.anchor.set(iso); this.calMode.set('week'); }
  resetFilters(): void {
    this.siteF.set(''); this.typeF.set(''); this.statusF.set(''); this.dateFrom.set(''); this.dateTo.set(''); this.qInput.set(''); this.q.set('');
  }

  // ================================================================ detail drawer

  open(id: string): void {
    this.selectedId.set(id); this.sel.set(null); this.selError.set(''); this.selConflicts.set(null); this.conflictsAt.set('');
    this.selLoading.set(true);
    this.api.get(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (p) => {
        this.selLoading.set(false);
        if (this.selectedId() !== id) return;
        this.sel.set(p);
        if (p.status === 'Draft' || p.status === 'Planned') this.checkOne(p, true);
      },
      error: (e) => { this.selLoading.set(false); this.selError.set(mcError(e, 'Could not load the movement plan.')); }
    });
  }
  close(): void { this.selectedId.set(''); this.sel.set(null); }

  /** GET {id}/conflicts: what stands in the plan's way on its days. */
  checkOne(p: MovementPlan, quiet = false): void {
    this.conflictsLoading.set(true);
    this.api.conflicts(p.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.conflictsLoading.set(false);
        if (this.selectedId() !== p.id) return;
        this.selConflicts.set(r.conflicts); this.conflictsAt.set(fmtDateTime(new Date().toISOString()));
        if (!quiet) this.flash(r.hasConflicts ? `${p.planNumber}: ${r.conflicts.length} conflict(s) found.` : `${p.planNumber}: no conflicts.`);
      },
      error: (e) => { this.conflictsLoading.set(false); this.flash(mcError(e, 'Could not check conflicts.')); }
    });
  }

  /** Draft → Planned: re-saves the plan as Planned (the service refuses it while it has conflicts). */
  markPlanned(p: MovementPlan): void {
    this.acting.set(true);
    this.api.update(p.id, planToRequest(p, 'Planned')).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (u) => { this.acting.set(false); this.sel.set(u); this.flash(`${u.planNumber} → Planned`); this.refreshAll(); this.checkOne(u, true); },
      error: (e) => {
        this.acting.set(false);
        const conflicts = conflictsOf(e);
        if (conflicts) { this.selConflicts.set(conflicts); this.flash(`Resolve ${conflicts.length} conflict(s) before planning ${p.planNumber}.`); }
        else this.flash(mcError(e, 'Could not mark the plan as Planned.'));
      }
    });
  }

  /** POST {id}/convert: creates the Movement Request, which then follows the approval workflow. */
  convert(p: MovementPlan): void {
    this.acting.set(true);
    this.api.convert(p.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (u) => {
        this.acting.set(false); this.sel.set(u); this.selConflicts.set(null);
        this.flash(`${u.planNumber} converted to Movement Request ${u.movementNumber ?? ''}.`.replace(' .', '.'));
        this.refreshAll();
      },
      error: (e) => {
        this.acting.set(false);
        const conflicts = conflictsOf(e);
        if (conflicts) { this.selConflicts.set(conflicts); this.flash(`Resolve ${conflicts.length} conflict(s) before converting.`); }
        else this.flash(mcError(e, 'Could not convert the plan.'));
      }
    });
  }

  askCancel(p: MovementPlan): void { this.act.set({ kind: 'cancel', plan: p }); this.actReason.set(''); this.actErr.set(''); }
  askDelete(p: MovementPlan): void { this.act.set({ kind: 'delete', plan: p }); this.actErr.set(''); }
  closeAct(): void { this.act.set(null); }
  confirmAct(): void {
    const a = this.act();
    if (!a) return;
    if (a.kind === 'cancel') {
      const reason = this.actReason().trim();
      if (!reason) { this.actErr.set('A reason is required to cancel the plan.'); return; }
      this.acting.set(true);
      this.api.cancel(a.plan.id, reason).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (u) => {
          this.acting.set(false); this.act.set(null);
          if (this.selectedId() === u.id) { this.sel.set(u); this.selConflicts.set(null); }
          this.flash(`${u.planNumber} cancelled.`); this.refreshAll();
        },
        error: (e) => { this.acting.set(false); this.actErr.set(mcError(e, 'Could not cancel the plan.')); }
      });
    } else {
      this.acting.set(true);
      this.api.remove(a.plan.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: () => { this.acting.set(false); this.act.set(null); this.close(); this.flash(`${a.plan.planNumber} deleted.`); this.refreshAll(); },
        error: (e) => { this.acting.set(false); this.actErr.set(mcError(e, 'Could not delete the plan.')); }
      });
    }
  }

  // ================================================================ new / edit dialog

  newPlan(): void {
    const o = this.options();
    this.openForm(null, { ...emptyDraft(), planType: o?.planTypes[0] ?? '', transportMode: o?.transportModes[0] ?? '' });
  }
  edit(p: MovementPlan): void { this.openForm(p.id, this.draftOf(p)); }
  /** A new plan pre-filled from this one (dates reset to today). */
  duplicate(p: MovementPlan): void {
    this.openForm(null, { ...this.draftOf(p), title: `${p.title} (copy)`, start: todayIso(), end: addDays(todayIso(), Math.max(0, (p.durationDays || 1) - 1)) });
  }
  closeDialog(): void { this.dialog.set(false); }

  private draftOf(p: MovementPlan): Draft {
    return {
      title: p.title, planType: p.planType, transportMode: p.transportMode,
      fromSiteId: p.fromLocation.siteId ?? '', fromLocation: this.placePart(p.fromLocation.locationPath, p.fromLocation.siteName),
      toSiteId: p.toLocation.siteId ?? '', toLocation: this.placePart(p.toLocation.locationPath, p.toLocation.siteName),
      start: day(p.plannedStart), end: day(p.plannedEnd), vehicleId: p.vehicle?.assetId ?? '', driverId: p.driver?.userId ?? '',
      crew: crewText(p.crew), cost: p.estimatedCost, notes: p.notes ?? '',
      assets: p.assets.map((a) => ({ assetId: a.assetId, label: [a.assetTag, a.assetName].filter(Boolean).join(' · ') || a.assetId }))
    };
  }
  /** The location path when it goes below the site, else '' (= the site itself). */
  private placePart(path: string, siteName?: string | null): string { return path && path !== siteName ? path : ''; }

  private openForm(id: string | null, d: Draft): void {
    this.editingId.set(id); this.draft.set(d); this.formErr.set(''); this.formConflicts.set(null); this.busy.set(false);
    this.fromPlaces.set([]); this.toPlaces.set([]); this.vehicles.set([]); this.drivers.set([]);
    this.assetQ.set(''); this.dialog.set(true);
    if (d.fromSiteId) this.loadPlaces('from', d.fromSiteId);
    if (d.toSiteId) this.loadPlaces('to', d.toSiteId);
    this.loadResources();
    this.assetSearch$.next('');
  }

  setD<K extends keyof Draft>(k: K, v: Draft[K]): void {
    this.draft.update((d) => ({ ...d, [k]: v }));
    this.formConflicts.set(null);
    if (k === 'start' || k === 'end') this.loadResources();
    if (k === 'transportMode' && !this.needsVehicle(String(v))) this.draft.update((d) => ({ ...d, vehicleId: '' }));
  }
  setSite(side: Side, siteId: string): void {
    this.draft.update((d) => (side === 'from' ? { ...d, fromSiteId: siteId, fromLocation: '' } : { ...d, toSiteId: siteId, toLocation: '' }));
    this.formConflicts.set(null);
    this.loadPlaces(side, siteId);
  }
  private loadPlaces(side: Side, siteId: string): void {
    const target = side === 'from' ? this.fromPlaces : this.toPlaces;
    target.set([]);
    if (!siteId) return;
    this.api.locations(siteId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (l) => target.set(l),
      error: (e) => this.formErr.set(mcError(e, 'Could not load the locations of the site.'))
    });
  }
  /** Vehicles and drivers, each with whether it is free for the plan's dates. */
  loadResources(): void {
    const d = this.draft(), q = { from: d.start || undefined, to: d.end || d.start || undefined, excludePlanId: this.editingId() ?? undefined, limit: 200 };
    this.resourcesLoading.set(true);
    let pending = 2;
    const done = () => { if (--pending === 0) this.resourcesLoading.set(false); };
    this.api.vehicles(q).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (v) => { this.vehicles.set(v); done(); },
      error: (e) => { this.vehicles.set([]); this.formErr.set(mcError(e, 'Could not load vehicles.')); done(); }
    });
    this.api.drivers(q).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (v) => { this.drivers.set(v); done(); },
      error: (e) => { this.drivers.set([]); this.formErr.set(mcError(e, 'Could not load drivers.')); done(); }
    });
  }
  /** Keeps the plan's current vehicle / driver choosable even when it is outside the loaded list. */
  readonly vehicleMissing = computed(() => { const id = this.draft().vehicleId; return !!id && !this.vehicles().some((v) => v.id === id); });
  readonly driverMissing = computed(() => { const id = this.draft().driverId; return !!id && !this.drivers().some((v) => v.userId === id); });

  searchAssets(v: string): void { this.assetQ.set(v); this.assetSearch$.next(v); }
  isPicked(id: string): boolean { return this.draft().assets.some((a) => a.assetId === id); }
  toggleAsset(a: MovementAssetOption): void {
    this.formConflicts.set(null);
    this.draft.update((d) => ({
      ...d,
      assets: d.assets.some((x) => x.assetId === a.assetId)
        ? d.assets.filter((x) => x.assetId !== a.assetId)
        : [...d.assets, { assetId: a.assetId, label: [a.assetCode, a.assetName].filter(Boolean).join(' · ') }]
    }));
  }
  removeAsset(id: string): void { this.draft.update((d) => ({ ...d, assets: d.assets.filter((x) => x.assetId !== id) })); }

  private request(saveAs: 'Draft' | 'Planned'): MovementPlanRequest {
    const d = this.draft(), site = (id: string) => this.sites().find((s) => s.id === id)?.name ?? '';
    return {
      title: d.title.trim(), planType: d.planType, transportMode: d.transportMode,
      fromSiteId: d.fromSiteId || null, fromLocation: d.fromLocation || site(d.fromSiteId),
      toSiteId: d.toSiteId || null, toLocation: d.toLocation || site(d.toSiteId),
      plannedStart: d.start || null, plannedEnd: d.end || null,
      vehicleId: this.needsVehicle(d.transportMode) ? d.vehicleId || null : null, driverId: d.driverId || null,
      crew: d.crew.trim() || null, estimatedCost: d.cost === null || (d.cost as unknown) === '' ? null : Number(d.cost),
      assetIds: d.assets.map((a) => a.assetId), notes: d.notes.trim() || null, saveAs, clientId: environment.clientId
    };
  }
  private validate(): boolean {
    const d = this.draft();
    if (!d.title.trim()) { this.formErr.set('Plan Title is required.'); return false; }
    if (!d.planType || !d.transportMode) { this.formErr.set('Choose the plan type and transport mode.'); return false; }
    if (!d.fromSiteId || !d.toSiteId) { this.formErr.set('Choose the From and To sites.'); return false; }
    if (!d.start || !d.end || d.end < d.start) { this.formErr.set('Enter a valid planned window (end on or after start).'); return false; }
    this.formErr.set('');
    return true;
  }

  /** POST check-conflicts with the form as it stands. */
  checkForm(): void {
    if (!this.validate()) return;
    this.busy.set(true);
    this.api.checkConflicts(this.request('Planned'), this.editingId()).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => { this.busy.set(false); this.formConflicts.set(r.conflicts); },
      error: (e) => { this.busy.set(false); this.formErr.set(mcError(e, 'Could not check conflicts.')); }
    });
  }

  save(saveAs: 'Draft' | 'Planned'): void {
    if (!this.validate()) return;
    const id = this.editingId(), body = this.request(saveAs);
    const call: Observable<MovementPlan> = id ? this.api.update(id, body) : this.api.create(body);
    this.busy.set(true);
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (p) => {
        this.busy.set(false); this.dialog.set(false);
        this.flash(`${p.planNumber} ${id ? 'saved' : 'created'} as ${p.status}.`);
        this.refreshAll(); this.open(p.id);
      },
      error: (e) => {
        this.busy.set(false);
        const conflicts = conflictsOf(e);
        if (conflicts) { this.formConflicts.set(conflicts); this.formErr.set('The plan has conflicts: resolve them or save it as a Draft.'); }
        else this.formErr.set(mcError(e, 'Could not save the movement plan.'));
      }
    });
  }

  private flash(m: string): void { this.toast.set(m); setTimeout(() => this.toast.set(''), 3200); }
}

/** The conflicts of a 409 "The plan has conflicts." response. */
function conflictsOf(e: unknown): PlanConflict[] | null {
  if (!(e instanceof HttpErrorResponse) || e.status !== 409) return null;
  const list = (e.error as { conflicts?: PlanConflict[] } | null)?.conflicts;
  return Array.isArray(list) ? list : null;
}
