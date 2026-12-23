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
} from 'lucide-angular';
import { WipItemRef, WorkCenterRef, jobTitle } from '../shared/wip-reference.data';
import { DeviceCommand, LiveCarrier, LiveWipSummary, RoutingException, StationLoad, WipApiService } from '../shared/wip-api.service';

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
 */
@Component({
  selector: 'app-live-wip-tracking',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './live-wip-tracking.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './live-wip-tracking.css', '../shared/wip-purple-theme.css'],
})
export class LiveWipTracking {
  readonly icons = { Activity, ArrowRight, Boxes, CircleCheck, Clock, GitBranch, Hourglass, MapPin, Radio, Search, Timer, TriangleAlert, Truck, X };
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
    this.api
      .workCenters()
      .pipe(takeUntilDestroyed())
      .subscribe({ next: (list) => this.workCenters.set(list), error: () => undefined });
    this.refresh();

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
      carriers: this.api.carriers(wc),
      routing: this.api.routingExceptions().pipe(catchError(() => of([] as RoutingException[]))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (r) => {
          this.summary.set(r.summary);
          this.stations.set(r.stations);
          this.items.set(r.items);
          this.carrierRows.set(r.carriers);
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
