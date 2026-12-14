import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { Subscription } from 'rxjs';
import { DateScopeService } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { mcError, mcSaveFile } from '../mc-api';
import { fmtDate, fmtDateTime } from '../current-location/current-location.api';
import {
  LocationAnalytics,
  LocationHistoryApi,
  LocationHistoryAsset,
  LocationHistoryAssetOption,
  LocationHistoryEntry,
  LocationHistoryFilters,
  LocationHistoryQuery,
  LocationHistorySummary,
  LocationRoute
} from './location-history.api';

/** Longest period the service accepts. */
const MAX_PERIOD_MS = 93 * 24 * 3600 * 1000;

interface AppliedFilters {
  location: string;
  type: string;
  custodian: string;
  event: string;
}
const NO_FILTERS: AppliedFilters = { location: '', type: '', custodian: '', event: '' };

@Component({
  selector: 'app-location-history',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, NgTemplateOutlet],
  templateUrl: './location-history.html',
  styleUrls: ['./location-history.css', './location-history-ext.css']
})
export class LocationHistory {
  private readonly api = inject(LocationHistoryApi);
  /** Date range chosen in the header: the period of the history. */
  private readonly dateScope = inject(DateScopeService);
  readonly fmtDateTime = fmtDateTime;

  /** Backend processing pipeline that turns raw device reads into historical movement events. */
  readonly pipeline = [
    'Raw device observations',
    'Resolve tag to asset / position',
    'Remove duplicates, noise & unstable zone changes',
    'Validate transition & dwell threshold',
    'Correlate with authorized movement & custody',
    'Generate historical movement event'
  ];

  // ---- asset ----
  readonly assetOptions = signal<LocationHistoryAssetOption[]>([]);
  readonly assetId = signal('');
  readonly assetsLoading = signal(true);

  // draft filter values (bound to the selects) and the ones applied on "Apply"
  fLocation = signal('');
  fType = signal('');
  fCustodian = signal('');
  fEvent = signal('');
  applied = signal<AppliedFilters>(NO_FILTERS);

  tab = signal<'timeline' | 'route' | 'analytics'>('timeline');
  panel = signal<'details' | 'event' | 'summary'>('details');
  pageSize = signal(10);
  page = signal(1);
  selectedEventId = signal('');

  // ---- API data ----
  readonly filters = signal<LocationHistoryFilters | null>(null);
  readonly summary = signal<LocationHistorySummary | null>(null);
  readonly entries = signal<LocationHistoryEntry[]>([]);
  readonly totalCount = signal(0);
  readonly pages = signal(1);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly analyticsData = signal<LocationAnalytics | null>(null);
  readonly route = signal<LocationRoute | null>(null);
  readonly routeLoading = signal(false);
  floorPlanId = signal('');
  readonly asset = signal<LocationHistoryAsset | null>(null);
  readonly exporting = signal(false);

  // map playback (UI only)
  playIndex = signal(0);
  playing = signal(false);
  private timer: ReturnType<typeof setInterval> | null = null;

  /** Event whose full record is shown in the drawer (null = closed). */
  drawerId = signal<string | null>(null);

  private subs: Record<string, Subscription | undefined> = {};

  /** Header period → from / to, limited to the 93 days the service accepts. */
  readonly period = computed<{ from?: string; to?: string; clamped: boolean }>(() => {
    const r = this.dateScope.range();
    if (!r) return { clamped: false };
    const end = Math.min(r[1], Date.now());
    const start = Math.max(r[0], end - MAX_PERIOD_MS);
    if (start >= end) return { from: new Date(r[0]).toISOString(), to: new Date(r[1]).toISOString(), clamped: false };
    return { from: new Date(start).toISOString(), to: new Date(end).toISOString(), clamped: start > r[0] };
  });

  readonly query = computed<LocationHistoryQuery>(() => {
    const p = this.period(), f = this.applied();
    return { from: p.from, to: p.to, location: f.location, movementType: f.type, custodian: f.custodian, event: f.event };
  });

  constructor() {
    const fromRoute = inject(ActivatedRoute).snapshot.queryParamMap.get('asset') ?? '';
    this.api.assets().subscribe({
      next: (list) => {
        this.assetOptions.set(list);
        this.assetsLoading.set(false);
        if (!this.assetId()) this.assetId.set(fromRoute || list[0]?.assetId || '');
      },
      error: (err) => {
        this.assetsLoading.set(false);
        this.error.set(mcError(err, 'Could not load the assets.'));
        if (fromRoute) this.assetId.set(fromRoute);
      }
    });

    // Asset details (not limited to the period).
    effect(() => {
      const id = this.assetId();
      untracked(() => {
        this.asset.set(null);
        if (!id) return;
        this.track('asset', this.api.asset(id).subscribe({ next: (a) => this.asset.set(a), error: () => this.asset.set(null) }));
      });
    });
    // Dropdown values for the asset and period.
    effect(() => {
      const id = this.assetId(), p = this.period();
      untracked(() => {
        this.filters.set(null);
        if (!id) return;
        this.track('filters', this.api.filters(id, p.from, p.to).subscribe({ next: (f) => this.filters.set(f), error: () => this.filters.set(null) }));
      });
    });
    // Timeline page with the cards.
    effect(() => {
      const id = this.assetId(), q = this.query(), page = this.page(), size = this.pageSize();
      untracked(() => this.loadTimeline(id, q, page, size));
    });
    // Analytics (also gives the data gaps shown in the timeline).
    effect(() => {
      const id = this.assetId(), q = this.query();
      untracked(() => {
        this.analyticsData.set(null);
        if (!id) return;
        this.track('analytics', this.api.analytics(id, q).subscribe({ next: (a) => this.analyticsData.set(a), error: () => this.analyticsData.set(null) }));
      });
    });
    // Route on the floor plan.
    effect(() => {
      const id = this.assetId(), p = this.period(), floor = this.floorPlanId();
      untracked(() => this.loadRoute(id, p.from, p.to, floor));
    });
    effect(() => {
      const n = this.playback().length;
      untracked(() => { if (this.playIndex() > Math.max(0, n - 1)) this.playIndex.set(0); });
    });
    inject(DestroyRef).onDestroy(() => {
      this.stop();
      Object.values(this.subs).forEach((s) => s?.unsubscribe());
    });
  }

  private track(key: string, sub: Subscription): void {
    this.subs[key]?.unsubscribe();
    this.subs[key] = sub;
  }

  private loadTimeline(id: string, q: LocationHistoryQuery, page: number, size: number): void {
    this.subs['timeline']?.unsubscribe();
    if (!id) {
      this.entries.set([]);
      this.summary.set(null);
      this.totalCount.set(0);
      return;
    }
    this.loading.set(true);
    this.track('timeline', this.api.timeline(id, q, page, size).subscribe({
      next: (res) => {
        this.summary.set(res.summary);
        this.entries.set(res.entries);
        this.totalCount.set(res.totalCount);
        this.pages.set(res.totalPages);
        if (res.page !== page) this.page.set(res.page);
        if (!res.entries.some((e) => e.eventId === this.selectedEventId())) this.selectedEventId.set(res.entries[0]?.eventId ?? '');
        this.error.set('');
        this.loading.set(false);
      },
      error: (err) => {
        this.entries.set([]);
        this.summary.set(null);
        this.totalCount.set(0);
        this.pages.set(1);
        this.error.set(mcError(err, 'Could not load the location history.'));
        this.loading.set(false);
      }
    }));
  }

  private loadRoute(id: string, from: string | undefined, to: string | undefined, floor: string): void {
    this.route.set(null);
    if (!id) return;
    this.routeLoading.set(true);
    this.track('route', this.api.route(id, from, to, floor || null).subscribe({
      next: (r) => {
        this.route.set(r);
        this.routeLoading.set(false);
      },
      error: () => this.routeLoading.set(false)
    }));
  }

  // ---- header / KPIs ----
  readonly periodLabel = computed(() => {
    const s = this.summary(), p = this.period();
    if (s) return `${fmtDate(s.from)} – ${fmtDate(s.to)}`;
    return p.from ? `${fmtDate(p.from)} – ${fmtDate(p.to)}` : 'Last 30 days';
  });
  readonly selectedOption = computed(() => this.assetOptions().find((o) => o.assetId === this.assetId()) ?? null);

  readonly kpis = computed(() => {
    const s = this.summary(), a = this.asset(), o = this.selectedOption();
    return [
      { label: 'Asset', value: s?.assetCode ?? a?.assetCode ?? o?.assetCode ?? '–', sub: s?.assetName ?? a?.assetName ?? o?.assetName ?? '', tone: 'purple', small: false },
      { label: 'Total Locations', value: s ? String(s.totalLocations) : '–', sub: '', tone: 'green', small: false },
      { label: 'Total Movements', value: s ? String(s.totalMovements) : '–', sub: '', tone: 'blue', small: false },
      { label: 'Total Duration', value: s?.totalDuration || '–', sub: 'Last Seen − First Seen', tone: 'violet', small: false },
      { label: 'First Seen', value: fmtDateTime(s?.firstSeen), sub: '', tone: 'amber', small: true },
      { label: 'Last Seen', value: fmtDateTime(s?.lastSeen), sub: '', tone: 'lilac', small: true }
    ];
  });

  // ---- timeline ----
  readonly visible = computed(() => this.entries());
  readonly selectedEvent = computed(() => this.entries().find((r) => r.eventId === this.selectedEventId()) ?? null);
  readonly drawerEvent = computed(() => {
    const id = this.drawerId();
    const r = id ? this.entries().find((x) => x.eventId === id) : undefined;
    return r ? this.normalized(r) : null;
  });

  /**
   * Data gaps (GET analytics): periods of an hour or more without a reading. Keyed by the event id of the row the gap
   * row renders below, i.e. between two consecutive rows on the page.
   */
  readonly gaps = computed(() => {
    const gaps = this.analyticsData()?.dataGaps ?? [];
    const rows = this.entries();
    const out: Record<string, string> = {};
    for (let i = 0; i + 1 < rows.length; i++) {
      const a = Date.parse(rows[i].timestamp), b = Date.parse(rows[i + 1].timestamp);
      const lo = Math.min(a, b), hi = Math.max(a, b);
      const hits = gaps.filter((g) => Date.parse(g.from) >= lo && Date.parse(g.to) <= hi);
      if (hits.length) out[rows[i].eventId] = hits.map((g) => `${g.duration} without observations (${fmtDateTime(g.from)} → ${fmtDateTime(g.to)})`).join('; ');
    }
    return out;
  });

  isObserved(r: LocationHistoryEntry): boolean {
    return r.eventSource === 'Tracking';
  }
  isMove(r: LocationHistoryEntry): boolean {
    return !!r.fromLocation && !!r.toLocation;
  }
  /** Dwell column: time in the place for a stay. */
  dwellOf(r: LocationHistoryEntry): string {
    return r.movementType === 'Movement' ? '—' : r.dwell || '—';
  }
  /** Movement Duration column: time between leaving and arriving for a movement. */
  moveDurationOf(r: LocationHistoryEntry): string {
    return r.movementType === 'Movement' ? r.dwell || '—' : '—';
  }

  /** Full entry as returned by the location history service. */
  normalized(r: LocationHistoryEntry): { label: string; value: string; src: string }[] {
    const s = this.summary();
    return [
      { label: 'Event ID', value: r.eventId, src: 'BE' },
      { label: 'Asset ID', value: s?.assetCode ?? this.assetId(), src: 'LM' },
      { label: 'Movement Type', value: r.movementType, src: 'BE' },
      { label: 'Event Source', value: r.eventSource, src: 'BE' },
      { label: 'Event', value: r.event, src: 'BE' },
      { label: 'Event Timestamp', value: fmtDateTime(r.timestamp), src: 'FD' },
      { label: 'Location', value: r.location, src: 'LM' },
      { label: 'From Location', value: r.fromLocation ?? '—', src: 'LM' },
      { label: 'To Location', value: r.toLocation ?? '—', src: 'LM' },
      { label: 'Arrived', value: fmtDateTime(r.arrivedAt), src: 'FD' },
      { label: 'Departed', value: fmtDateTime(r.departedAt), src: 'FD' },
      { label: 'Dwell', value: r.dwell ?? '—', src: 'BE' },
      { label: 'Custodian', value: r.custodian ?? '—', src: 'LM' },
      { label: 'Floor ID', value: r.floorPlanId ?? '—', src: 'LM' },
      { label: 'Gateways', value: r.gatewayIds.length ? r.gatewayIds.join(', ') : '—', src: 'FD' },
      { label: 'Readings', value: r.readingCount === null ? '—' : String(r.readingCount), src: 'FD' },
      { label: 'Route', value: r.inferred ? 'Inferred (zone reads)' : '—', src: 'BE' },
      { label: 'Transaction Reference', value: r.referenceNumber ?? '—', src: 'LM' }
    ];
  }

  // ---- analytics (GET analytics) ----
  readonly analytics = computed(() => {
    const a = this.analyticsData();
    const count = (...types: string[]): string =>
      a ? String(a.byMovementType.filter((t) => types.includes(t.movementType)).reduce((s, t) => s + t.count, 0)) : '–';
    return [
      { label: 'Observed movements', value: count('Movement'), tone: 'blue' },
      { label: 'Authorized transfers', value: count('Transfer In', 'Transfer Out'), tone: 'green' },
      { label: 'Check-outs / check-ins', value: count('Check-Out', 'Check-In'), tone: 'amber' },
      { label: 'Avg dwell', value: a?.averageDwell || '–', tone: 'violet' },
      { label: 'Tracking coverage', value: a ? a.coveragePercent + '%' : '–', tone: 'lilac' },
      { label: 'Data gaps (≥ 1 h)', value: a ? String(a.dataGaps.length) : '–', tone: 'purple' }
    ];
  });
  /** Dwell time per location. */
  readonly byLocation = computed(() => {
    const list = this.analyticsData()?.timeByLocation ?? [];
    const max = Math.max(1, ...list.map((x) => x.dwellSeconds));
    return list.map((x) => ({ name: x.location, pct: Math.round((x.dwellSeconds / max) * 100), label: `${x.dwell} (${x.percent}%)` }));
  });
  readonly byType = computed(() => {
    const list = (this.analyticsData()?.byMovementType ?? []).filter((x) => x.count > 0);
    const max = Math.max(1, ...list.map((x) => x.count));
    return list.map((x) => ({ name: x.movementType, pct: Math.round((x.count / max) * 100), label: x.count + (x.count === 1 ? ' event' : ' events') }));
  });
  readonly perDay = computed(() => {
    const list = this.analyticsData()?.movementsPerDay ?? [];
    const max = Math.max(1, ...list.map((x) => x.movements));
    return list.map((x) => ({ name: fmtDate(x.date + 'T00:00:00'), pct: Math.round((x.movements / max) * 100), label: `${x.movements} movement${x.movements === 1 ? '' : 's'} · ${x.locations} location${x.locations === 1 ? '' : 's'}` }));
  });
  /** Location heatmap – visits per location, darker = more frequently visited. */
  readonly heatmap = computed(() => {
    const list = this.analyticsData()?.timeByLocation ?? [];
    const max = Math.max(1, ...list.map((x) => x.visits));
    return list.map((x) => ({ zone: x.location.split(' › ').pop() ?? x.location, full: x.location, visits: x.visits, level: x.visits / max, dwell: x.dwell }));
  });

  // ---- route / playback (GET route) ----
  readonly playback = computed(() => this.route()?.points ?? []);
  readonly playEvent = computed(() => this.playback()[Math.min(this.playIndex(), Math.max(0, this.playback().length - 1))] ?? null);
  readonly playPos = computed(() => {
    const e = this.playEvent();
    return { x: e?.x ?? 50, y: e?.y ?? 50 };
  });
  readonly routeLine = computed(() => this.playback().map((p) => `${p.x},${p.y}`).join(' '));
  zonePoints(points: { x: number; y: number }[]): string {
    return points.map((p) => `${p.x},${p.y}`).join(' ');
  }
  floorLabel(f: { name: string | null; locationPath: string | null; floorPlanId: string }): string {
    return [f.locationPath, f.name].filter(Boolean).join(' – ') || f.floorPlanId;
  }
  setFloor(id: string): void {
    this.stop();
    this.playIndex.set(0);
    this.floorPlanId.set(id);
  }

  // ---- actions ----
  setAsset(id: string): void {
    this.stop();
    this.playIndex.set(0);
    this.floorPlanId.set('');
    this.page.set(1);
    this.assetId.set(id);
  }
  apply(): void {
    this.applied.set({ location: this.fLocation(), type: this.fType(), custodian: this.fCustodian(), event: this.fEvent() });
    this.page.set(1);
  }
  reset(): void {
    this.fLocation.set(''); this.fType.set(''); this.fCustodian.set(''); this.fEvent.set('');
    this.apply();
  }
  setPageSize(n: number | string): void {
    this.pageSize.set(+n);
    this.page.set(1);
  }
  go(p: number): void {
    this.page.set(Math.min(this.pages(), Math.max(1, p)));
  }
  pageNumbers(): number[] {
    const n = this.pages(), c = this.page();
    return [...new Set([1, n, c - 2, c - 1, c, c + 1, c + 2].filter((p) => p >= 1 && p <= n))].sort((a, b) => a - b);
  }
  typeClass(t: string): string {
    return t === 'Stationary' ? 'stat' : t === 'Movement' ? 'move' : t === 'Check-In' ? 'in' : t === 'Transfer In' ? 'tin' : 'tout';
  }
  selectEvent(id: string): void {
    this.selectedEventId.set(id);
    this.panel.set('event');
  }
  exportCsv(): void {
    const id = this.assetId();
    if (!id || this.exporting()) return;
    this.exporting.set(true);
    this.api.export(id, this.query()).subscribe({
      next: (res) => {
        if (res.body) mcSaveFile(res.body, res.headers.get('Content-Disposition'), `location-history-${this.summary()?.assetCode ?? id}.csv`);
        this.exporting.set(false);
      },
      error: (err) => {
        this.error.set(mcError(err, 'Export failed.'));
        this.exporting.set(false);
      }
    });
  }

  togglePlay(): void {
    if (this.playing()) { this.stop(); return; }
    if (this.playIndex() >= this.playback().length - 1) this.playIndex.set(0);
    this.playing.set(true);
    this.timer = setInterval(() => {
      if (this.playIndex() >= this.playback().length - 1) { this.stop(); return; }
      this.playIndex.update((i) => i + 1);
    }, 1200);
  }
  seek(v: number | string): void {
    this.playIndex.set(+v);
  }
  stop(): void {
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
    this.playing.set(false);
  }
}
