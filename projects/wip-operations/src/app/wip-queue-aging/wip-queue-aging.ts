import { SiteScopeService } from 'shared-ui';
import { Component, HostListener, OnDestroy, computed, signal, inject } from '@angular/core';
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
import { WORK_CENTERS, carrierRef, jobRef, workCenterRef } from '../shared/wip-reference.data';
import { QUEUE_ENTRIES, QUEUE_NOW, QUEUE_SLAS, QueueEntry, QueuePriority, STATION_MAX_DWELL } from './wip-queue-aging.data';
import { wipJobSite, wipSiteOf } from '../shared/wip-site';

type SlaState = 'Within SLA' | 'Start SLA breached' | 'Dwell exceeded' | 'Buffer breached';

interface Row {
  e: QueueEntry;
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
const START_SLA = QUEUE_SLAS[0]?.limitMin ?? 0;
const BUFFER_SLA = QUEUE_SLAS[1].limitMin;

function toMin(s: string): number {
  const [d, t] = s.split('T');
  const [y, m, dd] = d.split('-').map(Number);
  const [h, mi] = t.split(':').map(Number);
  return Date.UTC(y, m - 1, dd, h, mi) / 60_000;
}

@Component({
  selector: 'app-wip-queue-aging',
  standalone: true,
  imports: [NgClass, FormsModule, LucideAngularModule],
  templateUrl: './wip-queue-aging.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './wip-queue-aging.css', '../shared/wip-purple-theme.css']
})
export class WipQueueAging implements OnDestroy {
  private readonly siteScope = inject(SiteScopeService);
  readonly icons = { ArrowDown, ArrowUp, ChartColumn, Clock, Flag, Hourglass, Info, ListOrdered, MapPin, RadioTower, RotateCcw, Search, Target, Timer, TriangleAlert, Zap };

  readonly workCenters = WORK_CENTERS;
  readonly slas = QUEUE_SLAS;
  readonly priorities: QueuePriority[] = ['High', 'Medium', 'Low'];

  // ===== State =====
  readonly entries = signal<QueueEntry[]>(QUEUE_ENTRIES.map((e) => ({ ...e })));
  /** Minutes added to the sample clock by "Simulate +5 min" */
  readonly offset = signal(0);
  readonly wc = signal('WC-ASM-01');
  readonly station = signal('');
  readonly fPriority = signal('');
  readonly overOnly = signal(false);
  readonly search = signal('');

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private issueNo = 1046;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Derived =====

  readonly now = computed(() => toMin(QUEUE_NOW) + this.offset());
  readonly nowLabel = computed(() => {
    const d = new Date(this.now() * 60_000);
    return `${pad(d.getUTCDate())}-${MONTHS[d.getUTCMonth()]}-${d.getUTCFullYear()} ${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}`;
  });
  readonly stations = computed(() => {
    const w = workCenterRef(this.wc());
    return w ? w.stations : [];
  });

  /** Every queued item of the work center with its wait and SLA state, in queue order per station. */
  readonly wcRows = computed<Row[]>(() => {
    const now = this.now();
    const list = this.entries()
      .filter((e) => e.workCenter === this.wc() && this.siteScope.matches(wipJobSite(e.jobCode)))
      .sort((a, b) => this.stations().indexOf(a.station) - this.stations().indexOf(b.station) || a.seq - b.seq);
    const counts = new Map<string, number>();
    list.forEach((e) => counts.set(e.station, (counts.get(e.station) || 0) + 1));
    const seen = new Map<string, number>();
    return list.map((e) => {
      const wait = Math.max(0, now - toMin(e.arrival));
      const maxDwell = STATION_MAX_DWELL[e.station] || 30;
      const sla: SlaState = wait > BUFFER_SLA ? 'Buffer breached' : wait > maxDwell ? 'Dwell exceeded' : wait > START_SLA ? 'Start SLA breached' : 'Within SLA';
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
        (!this.overOnly() || r.wait > START_SLA) &&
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
        overSla: at.filter((r) => r.wait > START_SLA).length,
        maxDwell: STATION_MAX_DWELL[s] || 30,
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
      overSla: rows.filter((r) => r.wait > START_SLA).length,
      buffer: rows.filter((r) => r.wait > BUFFER_SLA).length,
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
    const c = carrierRef(id);
    return c ? `${c.type} · ${c.trackerTech}` : 'Carrier';
  }
  slaClass(s: SlaState): string {
    return 'sla--' + s.toLowerCase().replace(/\s+/g, '-');
  }
  waitPct(r: Row): number {
    return Math.min(100, Math.round((r.wait / BUFFER_SLA) * 100));
  }
  stationShort(s: string): string {
    return s.split(' ')[0];
  }
  pct(n: number, max: number): number {
    return Math.round((n / max) * 100);
  }

  // ===== Actions =====

  pickWc(code: string): void {
    this.wc.set(code);
    this.station.set('');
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

  /** Swap the item with its neighbour in the same station queue. */
  move(r: Row, dir: -1 | 1): void {
    const same = this.wcRows().filter((x) => x.e.station === r.e.station);
    const i = same.findIndex((x) => x.e.itemId === r.e.itemId);
    const other = same[i + dir];
    if (!other) return;
    const a = r.e.seq;
    const b = other.e.seq;
    this.entries.update((list) => list.map((e) => (e.itemId === r.e.itemId ? { ...e, seq: b } : e.itemId === other.e.itemId ? { ...e, seq: a } : e)));
    this.showToast(`${r.e.itemId} moved ${dir < 0 ? 'up' : 'down'} to position ${i + 1 + dir} at ${r.e.station}.`);
  }

  expedite(r: Row): void {
    const min = Math.min(...this.entries().map((e) => e.seq));
    this.entries.update((list) => list.map((e) => (e.itemId === r.e.itemId ? { ...e, seq: min - 1, expedited: true, priority: 'High' } : e)));
    this.showToast(`${r.e.itemId} expedited – now first in the ${r.e.station} queue.`);
  }

  raiseIssue(r: Row): void {
    const id = `ISS-${this.issueNo++}`;
    this.entries.update((list) => list.map((e) => (e.itemId === r.e.itemId ? { ...e, issue: id } : e)));
    this.showToast(`Issue ${id} created in Issues & Delays – ${r.e.itemId} waiting ${this.dur(r.wait)} at ${r.e.station} (${r.sla}).`);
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
