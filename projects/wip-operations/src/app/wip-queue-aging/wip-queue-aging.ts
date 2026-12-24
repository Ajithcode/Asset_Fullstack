import { AuthService, SiteScopeService } from 'shared-ui';
import { Component, DestroyRef, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import { NgClass } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowUp,
  ChartColumn,
  Clock,
  Flag,
  Hourglass,
  Info,
  ListOrdered,
  MapPin,
  RadioTower,
  RotateCcw,
  Search,
  Target,
  Timer,
  TriangleAlert,
  Zap
} from 'lucide-angular';
import { WorkCenterRef, jobRef } from '../shared/wip-reference.data';
import { WipApiService } from '../shared/wip-api.service';
import { QUEUE_SLAS, QueuePriority, QueueSla } from './wip-queue-aging.data';
import { ApiQueueEntry, WipQueueAgingApiService } from './wip-queue-aging-api.service';
import { wipJobSite } from '../shared/wip-site';

type SlaState = 'Within SLA' | 'Start SLA breached' | 'Dwell exceeded' | 'Buffer breached';

interface Row {
  e: ApiQueueEntry;
  wait: number;
  maxDwell: number;
  sla: SlaState;
  pos: number;
  count: number;
}

interface StationStat {
  station: string;
  count: number;
  avg: number;
  oldest: number;
  overSla: number;
  maxDwell: number;
  bottleneck: boolean;
  oldestFlag: boolean;
}

interface Bucket {
  key: string;
  label: string;
  min: number;
  max: number;
  count: number;
  tone: string;
}

const pad = (n: number) => String(n).padStart(2, '0');
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** Default max dwell at a station when the work center does not set one (same default as the WIP service). */
const DEFAULT_MAX_DWELL = 30;

@Component({
  selector: 'app-wip-queue-aging',
  standalone: true,
  imports: [NgClass, FormsModule, LucideAngularModule],
  templateUrl: './wip-queue-aging.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './wip-queue-aging.css', '../shared/wip-purple-theme.css']
})
export class WipQueueAging implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  private readonly api = inject(WipQueueAgingApiService);
  private readonly wipApi = inject(WipApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly icons = { ArrowDown, ArrowUp, ChartColumn, Clock, Flag, Hourglass, Info, ListOrdered, MapPin, RadioTower, RotateCcw, Search, Target, Timer, TriangleAlert, Zap };

  /** Work centers from GET /api/work-centers */
  readonly workCenters = signal<WorkCenterRef[]>([]);
  /** Queue SLAs from the queue board (defaults until it loads) */
  readonly slas = signal<QueueSla[]>(QUEUE_SLAS);
  private readonly startSla = computed(() => this.slas().find((s) => s.code === 'SLA-Q-START')?.limitMin ?? 15);
  private readonly bufferSla = computed(() => this.slas().find((s) => s.code === 'SLA-Q-BUFFER')?.limitMin ?? 120);
  readonly priorities: QueuePriority[] = ['High', 'Medium', 'Low'];

  // ===== State =====
  /** Queued items from GET /api/live-wip/queue-board */
  readonly entries = signal<ApiQueueEntry[]>([]);
  private readonly boardStations = signal<string[]>([]);
  private readonly stationMaxDwell = signal<Record<string, number>>({});
  /** When the WIP service calculated the waits */
  private readonly asOf = signal(Date.now());
  readonly loading = signal(true);
  readonly error = signal('');
  readonly busy = signal(false);
  /** Minutes added to the board time by "+5 min" to preview how the queue ages */
  readonly offset = signal(0);
  /** Selected work center code ('' = all work centers) */
  readonly wc = signal('');
  readonly station = signal('');
  readonly fPriority = signal('');
  readonly overOnly = signal(false);
  readonly search = signal('');

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.wipApi
      .workCenters()
      .pipe(takeUntilDestroyed())
      .subscribe({ next: (list) => this.workCenters.set(list), error: () => undefined });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the queue board for the selected work center. */
  load(): void {
    this.loading.set(true);
    this.error.set('');
    this.api
      .board(this.wc())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (b) => {
          this.entries.set(b.entries);
          this.boardStations.set(b.stations);
          this.stationMaxDwell.set(b.stationMaxDwell);
          if (b.slas.length) this.slas.set(b.slas);
          const at = Date.parse(b.asOf);
          this.asOf.set(Number.isNaN(at) ? Date.now() : at);
          this.offset.set(0);
          this.loading.set(false);
        },
        error: (err) => {
          this.entries.set([]);
          this.boardStations.set([]);
          this.error.set(this.auth.errorMessage(err, 'Could not load the WIP queues. Check that the WIP service is running.'));
          this.loading.set(false);
        },
      });
  }

  // ===== Derived =====

  readonly nowLabel = computed(() => {
    const d = new Date(this.asOf() + this.offset() * 60_000);
    return `${pad(d.getDate())}-${MONTHS[d.getMonth()]}-${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
  });
  /** Stations of the work center (all stations with queued items when no work center is chosen) */
  readonly stations = computed(() => this.boardStations());

  /** Every queued item of the work center with its wait and SLA state, in queue order per station. */
  readonly wcRows = computed<Row[]>(() => {
    const offset = this.offset();
    const start = this.startSla();
    const buffer = this.bufferSla();
    const list = this.entries()
      .filter((e) => {
        const site = wipJobSite(e.jobCode);
        return !site || this.siteScope.matches(site);
      })
      .sort((a, b) => this.stations().indexOf(a.station) - this.stations().indexOf(b.station) || a.seq - b.seq);
    const counts = new Map<string, number>();
    list.forEach((e) => counts.set(e.station, (counts.get(e.station) || 0) + 1));
    const seen = new Map<string, number>();
    return list.map((e) => {
      const wait = Math.round(e.waitMin) + offset;
      const maxDwell = e.maxDwellMin || DEFAULT_MAX_DWELL;
      const sla: SlaState = wait > buffer ? 'Buffer breached' : wait > maxDwell ? 'Dwell exceeded' : wait > start ? 'Start SLA breached' : 'Within SLA';
      const pos = (seen.get(e.station) || 0) + 1;
      seen.set(e.station, pos);
      return { e, wait, maxDwell, sla, pos, count: counts.get(e.station) || 0 };
    });
  });

  readonly rows = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.wcRows().filter(
      (r) =>
        (!this.station() || r.e.station === this.station()) &&
        (!this.fPriority() || r.e.priority === this.fPriority()) &&
        (!this.overOnly() || r.wait > this.startSla()) &&
        (!q || `${r.e.itemId} ${r.e.jobCode} ${r.e.carrier} ${r.e.productCode}`.toLowerCase().includes(q))
    );
  });

  readonly stationStats = computed<StationStat[]>(() => {
    const rows = this.wcRows();
    const stats = this.stations().map((s): StationStat => {
      const at = rows.filter((r) => r.e.station === s);
      const waits = at.map((r) => r.wait);
      return {
        station: s,
        count: at.length,
        avg: at.length ? Math.round(waits.reduce((a, b) => a + b, 0) / at.length) : 0,
        oldest: at.length ? Math.max(...waits) : 0,
        overSla: at.filter((r) => r.wait > this.startSla()).length,
        maxDwell: this.stationMaxDwell()[s] || DEFAULT_MAX_DWELL,
        bottleneck: false,
        oldestFlag: false
      };
    });
    const busy = stats.filter((s) => s.count > 0);
    if (busy.length) {
      const b = [...busy].sort((x, y) => y.count - x.count || y.oldest - x.oldest)[0];
      b.bottleneck = true;
      const o = [...busy].sort((x, y) => y.oldest - x.oldest)[0];
      o.oldestFlag = true;
    }
    return stats;
  });
  readonly maxCount = computed(() => Math.max(1, ...this.stationStats().map((s) => s.count)));
  readonly bottleneck = computed(() => this.stationStats().find((s) => s.bottleneck) || null);

  readonly buckets = computed<Bucket[]>(() => {
    const defs: Omit<Bucket, 'count'>[] = [
      { key: 'b1', label: '< 15 min', min: 0, max: 15, tone: 'ag-1' },
      { key: 'b2', label: '15–30 min', min: 15, max: 30, tone: 'ag-2' },
      { key: 'b3', label: '30–60 min', min: 30, max: 60, tone: 'ag-3' },
      { key: 'b4', label: '1–2 h', min: 60, max: 120, tone: 'ag-4' },
      { key: 'b5', label: '> 2 h', min: 120, max: Infinity, tone: 'ag-5' }
    ];
    const rows = this.station() ? this.wcRows().filter((r) => r.e.station === this.station()) : this.wcRows();
    return defs.map((d) => ({ ...d, count: rows.filter((r) => r.wait >= d.min && r.wait < d.max).length }));
  });
  readonly bucketMax = computed(() => Math.max(1, ...this.buckets().map((b) => b.count)));

  readonly kpi = computed(() => {
    const rows = this.wcRows();
    const oldest = rows.length ? rows.reduce((a, b) => (b.wait > a.wait ? b : a)) : null;
    return {
      inQueue: rows.length,
      avg: rows.length ? Math.round(rows.reduce((s, r) => s + r.wait, 0) / rows.length) : 0,
      oldestWait: oldest ? oldest.wait : 0,
      oldestId: oldest ? oldest.e.itemId : '–',
      overSla: rows.filter((r) => r.wait > this.startSla()).length,
      buffer: rows.filter((r) => r.wait > this.bufferSla()).length,
      dwell: rows.filter((r) => r.wait > r.maxDwell).length
    };
  });

  readonly excessive = computed(() => this.wcRows().filter((r) => r.wait > r.maxDwell).sort((a, b) => b.wait - b.maxDwell - (a.wait - a.maxDwell)));

  // ===== Template helpers =====

  dur(min: number): string {
    if (min < 60) return `${min} min`;
    const h = Math.floor(min / 60);
    const m = min % 60;
    return m ? `${h} h ${m} min` : `${h} h`;
  }
  hhmm(s: string): string {
    return s.slice(11, 16);
  }
  jobName(code: string): string {
    const j = jobRef(code);
    return j ? j.name : code;
  }
  isExtJob(code: string): boolean {
    const j = jobRef(code);
    return !!j && !!j.externalRef;
  }
  carrierType(id: string): string {
    return this.entries().find((e) => e.carrier === id)?.carrierType || 'Carrier';
  }
  slaClass(s: SlaState): string {
    return 'sla--' + s.toLowerCase().replace(/\s+/g, '-');
  }
  waitPct(r: Row): number {
    const buffer = this.bufferSla();
    return buffer ? Math.min(100, Math.round((r.wait / buffer) * 100)) : 0;
  }
  stationShort(s: string): string {
    return s.split(' ')[0];
  }
  pct(n: number, max: number): number {
    return max ? Math.round((n / max) * 100) : 0;
  }

  // ===== Actions =====

  pickWc(code: string): void {
    this.wc.set(code);
    this.station.set('');
    this.load();
  }
  pickStation(s: string): void {
    this.station.set(this.station() === s ? '' : s);
  }
  resetFilters(): void {
    this.station.set('');
    this.fPriority.set('');
    this.overOnly.set(false);
    this.search.set('');
  }
  tick(): void {
    this.offset.update((o) => o + 5);
  }
  resetClock(): void {
    this.offset.set(0);
  }

  /** Move the item one place up / down in its station queue (POST /api/live-wip/queues/{station}/move). */
  move(r: Row, dir: -1 | 1): void {
    this.run(this.api.move(r.e.station, r.e.uid, dir < 0 ? 'up' : 'down'), `${r.e.itemId} moved ${dir < 0 ? 'up' : 'down'} at ${r.e.station}.`, `Could not move ${r.e.itemId}.`);
  }

  /** Put the item first in its station queue with High priority (POST /api/live-wip/queues/{station}/expedite). */
  expedite(r: Row): void {
    this.run(this.api.expedite(r.e.station, r.e.uid, `Expedited from WIP Queue & Aging (${r.sla})`), `${r.e.itemId} expedited – now first in the ${r.e.station} queue.`, `Could not expedite ${r.e.itemId}.`);
  }

  /** Raise a queue-delay issue in Issues & Delays (POST /api/wip-issues). */
  raiseIssue(r: Row): void {
    const title = `${r.e.itemId} waiting ${this.dur(r.wait)} at ${r.e.station}`;
    const description = `Queue delay: ${r.sla}. Max dwell ${r.maxDwell} min; position ${r.pos} of ${r.count}.`;
    const severity = r.sla === 'Buffer breached' ? 'High' : r.sla === 'Within SLA' ? 'Low' : 'Medium';
    this.busy.set(true);
    this.api
      .raiseIssue(r.e, title, description, severity)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (id) => {
          this.busy.set(false);
          this.showToast(`Issue ${id || ''} created in Issues & Delays – ${r.e.itemId} waiting ${this.dur(r.wait)} at ${r.e.station} (${r.sla}).`.replace('Issue  ', 'Issue '));
          this.load();
        },
        error: (err) => {
          this.busy.set(false);
          this.showToast(this.auth.errorMessage(err, `Could not raise an issue for ${r.e.itemId}.`), true);
        },
      });
  }

  private run(call: Observable<string>, done: string, failed: string): void {
    if (this.busy()) return;
    this.busy.set(true);
    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (message) => {
        this.busy.set(false);
        this.showToast(message || done);
        this.load();
      },
      error: (err) => {
        this.busy.set(false);
        this.showToast(this.auth.errorMessage(err, failed), true);
      },
    });
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.toast = '';
  }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4500);
  }
}
