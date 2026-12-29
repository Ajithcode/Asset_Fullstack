import { AuthService, SiteScopeService } from 'shared-ui';
import { wipJobSite } from '../shared/wip-site';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subject, catchError, debounceTime, distinctUntilChanged, forkJoin, map, of, switchMap, timer } from 'rxjs';
import {
  LucideAngularModule,
  Activity,
  ArrowRight,
  Boxes,
  CircleCheck,
  Clock,
  GitBranch,
  Hourglass,
  MapPin,
  Radio,
  Search,
  Timer,
  TriangleAlert,
  Truck,
  X,
  Pencil,
  Plus,
  Trash2,
  ShieldCheck,
  ListChecks,
} from 'lucide-angular';
import { WipItemRef, WorkCenterRef, jobTitle } from '../shared/wip-reference.data';
import {
  DeviceCommand,
  DeviceEventRow,
  LiveCarrier,
  LiveWipSummary,
  QueueSlaRef,
  RoutingException,
  SaveCarrier,
  StationLoad,
  WipApiService,
  WorkCenterRecord,
  localIso,
} from '../shared/wip-api.service';

/** Carrier dialog: PUT /api/live-wip/carriers/{carrierId} */
interface CarrierDraft extends SaveCarrier {
  carrierId: string;
  isNew: boolean;
}

/** Record-event dialog: POST /api/wip-device-events */
interface EventDraft {
  eventType: string;
  identifier: string;
  assetId: string;
  stationId: string;
  result: string;
}

type Tone = 'green' | 'amber' | 'red' | 'blue' | 'grey';

interface Command {
  state: string;
  at: string;
  note: string;
}

/** Seconds before asking the WIP service whether the tracker acknowledged a find command. */
const ACK_CHECK_MS = 4000;

const pad = (n: number) => String(n).padStart(2, '0');
const clock = (iso?: string | null) => {
  const d = iso ? new Date(iso) : new Date();
  return Number.isNaN(d.getTime()) ? '' : `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
};

/**
 * Live WIP Tracking & Visibility. Everything comes from the WIP service (port 5440):
 * /api/live-wip/summary (KPIs), /stations (occupancy), /items (active items), /carriers, /search,
 * /carriers/{id}/blink | read + /commands/{id} (find item), /api/work-centers and /api/wip-alerts/feed (routing exceptions).
 * Also: PUT /carriers/{carrierId} (add / edit carrier), /queue-slas, POST /monitor/run, PUT / DELETE /api/work-centers/{id},
 * and /api/wip-device-events (event log, types, record a manual event).
 */
@Component({
  selector: 'app-live-wip-tracking',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './live-wip-tracking.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './live-wip-tracking.css', '../shared/wip-purple-theme.css'],
})
export class LiveWipTracking {
  readonly icons = { Activity, ArrowRight, Boxes, CircleCheck, Clock, GitBranch, Hourglass, ListChecks, MapPin, Pencil, Plus, Radio, Search, ShieldCheck, Timer, Trash2, TriangleAlert, Truck, X };
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(WipApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly workCenters = signal<WorkCenterRef[]>([]);
  /** Selected work center code ('' = all work centers) */
  readonly workCenterCode = signal('');
  private readonly summary = signal<LiveWipSummary | null>(null);
  private readonly stations = signal<StationLoad[]>([]);
  private readonly items = signal<WipItemRef[]>([]);
  private readonly carrierRows = signal<LiveCarrier[]>([]);
  private readonly routing = signal<RoutingException[]>([]);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly toast = signal('');
  readonly toastError = signal(false);
  private toastTimer?: ReturnType<typeof setTimeout>;

  /** Queue SLA rules from GET /api/live-wip/queue-slas */
  readonly slas = signal<QueueSlaRef[]>([]);
  /** Carrier types / tracker technologies from GET /api/live-wip/carriers */
  readonly carrierTypes = signal<string[]>([]);
  readonly trackerTechs = signal<string[]>([]);
  /** Last POST /api/live-wip/monitor/run result line */
  readonly monitorNote = signal('');

  /** Device events (GET /api/wip-device-events) and their types (GET /types) */
  readonly events = signal<DeviceEventRow[]>([]);
  readonly eventTotal = signal(0);
  readonly eventTypes = signal<string[]>([]);
  readonly eventType = signal('');
  readonly eventsError = signal('');
  readonly eventsLoading = signal(false);

  /** Open dialogs */
  readonly carrierDraft = signal<CarrierDraft | null>(null);
  readonly wcDraft = signal<WorkCenterRecord | null>(null);
  readonly eventDraft = signal<EventDraft | null>(null);

  get workCenter(): WorkCenterRef | undefined {
    const code = this.workCenterCode();
    return code ? this.workCenters().find((w) => w.code === code) : undefined;
  }

  get load(): StationLoad[] {
    return this.stations();
  }
  get carriers(): LiveCarrier[] {
    return this.carrierRows();
  }
  get exceptions(): (RoutingException & { tone: Tone })[] {
    return this.routing().map((e) => ({ ...e, tone: 'red' as Tone }));
  }
  get activeItems(): WipItemRef[] {
    const codes = this.workCenter?.stations;
    return this.items().filter((i) => {
      const site = wipJobSite(i.jobCode);
      if (site && !this.siteScope.matches(site)) return false;
      return !codes || codes.includes(i.station);
    });
  }

  get kpis() {
    const s = this.summary();
    return {
      activeWip: s?.activeWip ?? 0,
      capacity: this.stations().reduce((sum, l) => sum + l.capacity, 0),
      trolleys: s?.activeCarriers ?? 0,
      delayed: s?.delayedItems ?? 0,
      completed: s?.completedToday ?? 0,
      avgCycle: s?.averageCycleTimeMinutes ?? 0,
      targetCycle: s?.targetCycleTimeMinutes ?? '—',
      routing: s?.routingExceptionsToday ?? 0,
    };
  }

  /* ---------- Search (GET /api/live-wip/search, from 2 characters) ---------- */

  readonly query = signal('');
  private readonly hits = signal<{ item: WipItemRef; previousStation: string }[]>([]);
  readonly searching = signal(false);
  readonly results = computed(() => this.hits().map((h) => h.item));
  private readonly query$ = new Subject<string>();

  readonly commands = signal<Record<string, Command>>({});

  constructor() {
    this.loadWorkCenters();
    this.api
      .queueSlas()
      .pipe(takeUntilDestroyed())
      .subscribe({ next: (list) => this.slas.set(list), error: (err) => this.flash(this.auth.errorMessage(err, 'Could not load the queue SLAs.'), true) });
    this.api
      .deviceEventTypes()
      .pipe(takeUntilDestroyed())
      .subscribe({ next: (list) => this.eventTypes.set(list), error: (err) => this.eventsError.set(this.auth.errorMessage(err, 'Could not load the device event types.')) });
    this.refresh();
    this.loadEvents();

    this.query$
      .pipe(
        map((q) => q.trim()),
        debounceTime(300),
        distinctUntilChanged(),
        switchMap((q) => {
          if (q.length < 2) return of([]);
          this.searching.set(true);
          return this.api.search(q).pipe(catchError(() => of([])));
        }),
        takeUntilDestroyed(),
      )
      .subscribe((hits) => {
        this.hits.set(hits);
        this.searching.set(false);
      });
  }

  /** Loads the KPIs, stations, items, carriers and routing exceptions for the selected work center. */
  refresh(): void {
    const wc = this.workCenterCode() || undefined;
    this.loading.set(true);
    this.error.set('');
    forkJoin({
      summary: this.api.liveSummary(wc),
      stations: this.api.stations(wc),
      items: this.api.liveItems(),
      carriers: this.api.carrierList(wc),
      routing: this.api.routingExceptions().pipe(catchError(() => of([] as RoutingException[]))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => {
          this.summary.set(r.summary);
          this.stations.set(r.stations);
          this.items.set(r.items);
          this.carrierRows.set(r.carriers.carriers);
          this.carrierTypes.set(r.carriers.carrierTypes);
          this.trackerTechs.set(r.carriers.trackerTechs);
          this.routing.set(r.routing);
          this.loading.set(false);
        },
        error: (err) => {
          this.error.set(this.auth.errorMessage(err, 'Could not load live WIP data. Check that the WIP service is running.'));
          this.loading.set(false);
        },
      });
  }

  selectWorkCenter(code: string): void {
    this.workCenterCode.set(code);
    this.refresh();
  }

  setQuery(q: string): void {
    this.query.set(q);
    this.query$.next(q);
  }

  /* ---------- Occupancy ---------- */

  loadPct(l: StationLoad): number {
    return l.capacity ? Math.min(100, Math.round((l.wip / l.capacity) * 100)) : 0;
  }

  nearCapacity(l: StationLoad): boolean {
    return !!l.capacity && l.wip / l.capacity >= 0.8;
  }

  loadTone(l: StationLoad): Tone {
    if (l.overCapacity) return 'red';
    return this.nearCapacity(l) ? 'amber' : 'green';
  }

  dwellTone(avg: number, max: number): Tone {
    if (!max) return 'green';
    if (avg > max) return 'red';
    return avg >= max * 0.8 ? 'amber' : 'green';
  }

  itemsAt(station: string): WipItemRef[] {
    return this.activeItems.filter((i) => i.station === station);
  }

  carriersAt(station: string): LiveCarrier[] {
    return this.carrierRows().filter((c) => c.station === station);
  }

  /* ---------- Carriers ---------- */

  itemCount(c: LiveCarrier): number {
    return c.itemCount;
  }

  lastSeen(c: LiveCarrier): string {
    return c.lastSeen || '—';
  }

  batteryTone(b: number | null): Tone {
    if (b === null) return 'grey';
    return b < 25 ? 'red' : b < 50 ? 'amber' : 'green';
  }

  /* ---------- Search result helpers ---------- */

  tracker(i: WipItemRef): LiveCarrier | undefined {
    return i.carrier ? this.carrierRows().find((c) => c.assetId === i.carrier) : undefined;
  }

  prevStation(i: WipItemRef): string {
    return this.hits().find((h) => h.item.id === i.id)?.previousStation || '—';
  }

  jobTitle(code: string): string {
    return jobTitle(code);
  }

  time(iso: string): string {
    return iso && iso.length >= 16 ? iso.slice(11, 16) : iso || '—';
  }

  /* ---------- Find item / blink tracker (WIP service → IoT & Tracking device commands) ---------- */

  command(carrierId: string): Command | undefined {
    return this.commands()[carrierId];
  }

  isRfid(c: LiveCarrier): boolean {
    return c.trackerTech === 'RFID';
  }

  /** Sends blink (or an RFID read request), then checks once whether the tracker acknowledged it. */
  find(c: LiveCarrier): void {
    const id = c.assetId;
    const rfid = this.isRfid(c);
    this.setCmd(id, { state: 'Sent', at: clock(), note: rfid ? 'Read request sent to the nearest RFID portal' : 'Blink + buzzer command sent to tracker' });
    this.api
      .findCarrier(id, rfid)
      .pipe(
        switchMap((sent: DeviceCommand) => {
          this.setCmd(id, this.toCmd(sent));
          return sent.id && sent.state === 'Sent'
            ? timer(ACK_CHECK_MS).pipe(switchMap(() => this.api.command(sent.id!)))
            : of(null);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (checked) => {
          if (checked) this.setCmd(id, this.toCmd(checked));
        },
        error: (err) => this.setCmd(id, { state: 'Failed', at: clock(), note: this.auth.errorMessage(err, `Could not send the command to ${id}.`) }),
      });
  }

  /* ---------- Monitor (POST /api/live-wip/monitor/run) ---------- */

  runMonitor(): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.api.runMonitor().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.busy.set(false);
        const findings = r.findings ?? [];
        this.monitorNote.set(
          `Checked ${r.stagesChecked} stages and ${r.itemsChecked} items · ${r.issuesRaised} issue(s) raised · ${r.slaInstancesUpdated} SLA clock(s) updated · ${r.permitAlerts} permit alert(s)` +
            (findings.length ? ` – ${findings.join(' · ')}` : ''),
        );
        this.refresh();
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, 'Could not run the WIP monitor.'), true);
      },
    });
  }

  /* ---------- Carriers (PUT /api/live-wip/carriers/{carrierId}) ---------- */

  openCarrier(c?: LiveCarrier): void {
    this.carrierDraft.set(
      c
        ? { carrierId: c.assetId, isNew: false, carrierType: c.type, trackerId: c.trackerId || null, trackerTech: c.trackerTech || null, batteryPercent: c.battery, stationId: c.station || null, locationName: c.location || null }
        : { carrierId: '', isNew: true, carrierType: this.carrierTypes()[0] ?? '', trackerId: null, trackerTech: null, batteryPercent: null, stationId: null, locationName: null },
    );
  }

  saveCarrier(): void {
    const d = this.carrierDraft();
    if (!d || this.busy()) return;
    const id = d.carrierId.trim();
    if (!id) return this.flash('Enter the carrier ID (its asset ID).', true);
    this.busy.set(true);
    const battery = d.batteryPercent === null || (d.batteryPercent as unknown) === '' ? null : Number(d.batteryPercent);
    const body: SaveCarrier = {
      carrierType: d.carrierType,
      trackerId: d.trackerId?.trim() || null,
      trackerTech: d.trackerTech || null,
      batteryPercent: battery,
      stationId: d.stationId?.trim() || null,
      locationName: d.locationName?.trim() || null,
    };
    this.api.saveCarrier(id, body).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.carrierDraft.set(null);
        this.flash(`${id} ${d.isNew ? 'registered' : 'saved'}.`);
        this.refresh();
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, `Could not save ${id}.`), true);
      },
    });
  }

  patchCarrier(change: Partial<CarrierDraft>): void {
    this.carrierDraft.update((d) => (d ? { ...d, ...change } : d));
  }

  /* ---------- Work center (GET / PUT / DELETE /api/work-centers/{id}) ---------- */

  private loadWorkCenters(): void {
    this.api
      .workCenters()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (list) => this.workCenters.set(list), error: (err) => this.flash(this.auth.errorMessage(err, 'Could not load the work centers.'), true) });
  }

  editWorkCenter(): void {
    const id = this.workCenter?.id;
    if (!id || this.busy()) return;
    this.busy.set(true);
    this.api.workCenter(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (w) => {
        this.busy.set(false);
        this.wcDraft.set({ ...w, stations: w.stations ?? [] });
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, 'Could not load the work center.'), true);
      },
    });
  }

  stationCodes(w: WorkCenterRecord): string {
    return (w.stations ?? []).map((s) => s.stationCode).join(', ');
  }

  patchWorkCenter(change: Partial<WorkCenterRecord>): void {
    this.wcDraft.update((d) => (d ? { ...d, ...change } : d));
  }

  saveWorkCenter(): void {
    const d = this.wcDraft();
    if (!d || this.busy()) return;
    if (!d.workCenterName?.trim()) return this.flash('Enter a work center name.', true);
    const num = (v: unknown) => (v === null || v === undefined || v === '' ? null : Number(v));
    this.busy.set(true);
    this.api
      .updateWorkCenter({ ...d, capacity: num(d.capacity), maxWip: num(d.maxWip), targetCycleMinutes: num(d.targetCycleMinutes), capacityHoursPerDay: num(d.capacityHoursPerDay) })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) => {
          this.busy.set(false);
          this.wcDraft.set(null);
          this.flash(`${saved.workCenterCode} saved.`);
          this.loadWorkCenters();
          this.refresh();
        },
        error: (err) => {
          this.busy.set(false);
          this.flash(this.auth.errorMessage(err, `Could not save ${d.workCenterCode}.`), true);
        },
      });
  }

  deleteWorkCenter(): void {
    const w = this.workCenter;
    if (!w?.id || this.busy()) return;
    if (!confirm(`Delete work center ${w.code} – ${w.name}?`)) return;
    this.busy.set(true);
    this.api.deleteWorkCenter(w.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.flash(`${w.code} deleted.`);
        this.workCenterCode.set('');
        this.loadWorkCenters();
        this.refresh();
      },
      error: (err) => {
        this.busy.set(false);
        this.flash(this.auth.errorMessage(err, `Could not delete ${w.code}.`), true);
      },
    });
  }

  /* ---------- Device events (/api/wip-device-events) ---------- */

  loadEvents(): void {
    this.eventsLoading.set(true);
    this.eventsError.set('');
    this.api
      .deviceEvents({ eventType: this.eventType() || undefined, pageSize: 50 })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => {
          this.events.set(r.items);
          this.eventTotal.set(r.totalCount);
          this.eventsLoading.set(false);
        },
        error: (err) => {
          this.events.set([]);
          this.eventsLoading.set(false);
          this.eventsError.set(this.auth.errorMessage(err, 'Could not load the device events.'));
        },
      });
  }

  selectEventType(t: string): void {
    this.eventType.set(t);
    this.loadEvents();
  }

  openEvent(): void {
    this.eventDraft.set({ eventType: this.eventTypes().includes('OperatorConfirm') ? 'OperatorConfirm' : (this.eventTypes()[0] ?? ''), identifier: '', assetId: '', stationId: '', result: '' });
  }

  patchEvent(change: Partial<EventDraft>): void {
    this.eventDraft.update((d) => (d ? { ...d, ...change } : d));
  }

  /** Records a manual event (e.g. operator confirmation or a hand-scanned barcode) through the same ingestion as devices. */
  recordEvent(): void {
    const d = this.eventDraft();
    if (!d || this.busy()) return;
    if (!d.eventType) return this.flash('Choose an event type.', true);
    if (!d.identifier.trim() && !d.assetId.trim()) return this.flash('Enter an item identifier or a carrier / asset ID.', true);
    this.busy.set(true);
    this.api
      .ingestDeviceEvent({
        sourceSystem: 'WIP Live Tracking',
        sourceEventId: `UI-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
        eventType: d.eventType,
        technology: 'Manual',
        identifier: d.identifier.trim() || null,
        assetId: d.assetId.trim() || null,
        stationId: d.stationId.trim() || null,
        result: d.result.trim() || null,
        eventTime: new Date().toISOString(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => {
          this.busy.set(false);
          this.eventDraft.set(null);
          const notes = r?.processingNotes?.length ? ` – ${r.processingNotes.join(' ')}` : '';
          this.flash(`${d.eventType} recorded${r?.processingStatus ? ` (${r.processingStatus})` : ''}${notes}`);
          this.loadEvents();
          this.refresh();
        },
        error: (err) => {
          this.busy.set(false);
          this.flash(this.auth.errorMessage(err, 'Could not record the event.'), true);
        },
      });
  }

  eventTone(status: string): Tone {
    const s = (status ?? '').toLowerCase();
    if (s.includes('reject') || s.includes('fail') || s.includes('error')) return 'red';
    if (s.includes('ignor') || s.includes('unmatched') || s.includes('duplicate')) return 'amber';
    if (s.includes('process') || s.includes('applied')) return 'green';
    return 'grey';
  }

  stamp(iso: string): string {
    const v = localIso(iso);
    return v ? `${v.slice(8, 10)}/${v.slice(5, 7)} ${v.slice(11, 16)}` : '—';
  }

  private flash(msg: string, error = false): void {
    this.toast.set(msg);
    this.toastError.set(error);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 5000);
  }

  cmdTone(s: string): Tone {
    return s === 'Acknowledged' ? 'green' : s === 'Sent' ? 'amber' : 'red';
  }

  private toCmd(c: DeviceCommand): Command {
    return { state: c.state, at: clock(c.at), note: c.note };
  }

  private setCmd(id: string, cmd: Command): void {
    this.commands.update((all) => ({ ...all, [id]: cmd }));
  }
}
