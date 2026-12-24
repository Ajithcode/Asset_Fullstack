import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';
import { mcError, mcSaveFile } from '../mc-api';
import {
  CurrentLocationApi,
  CurrentLocationDetails,
  CurrentLocationFilters,
  CurrentLocationMap,
  CurrentLocationQuery,
  CurrentLocationRow,
  CurrentLocationSummary,
  fmtDateTime,
  isVerifiedSource
} from './current-location.api';

type ReconResult = 'Matched' | 'Mismatch' | 'Resolved (Verified)' | 'Mismatch Confirmed' | 'Not Located';
type Freshness = 'Fresh' | 'Stale';

/** Live tracking refresh interval. */
const LIVE_MS = 10_000;

@Component({
  selector: 'app-current-location',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './current-location.html',
  styleUrls: ['./current-location.css', './current-location-ext.css']
})
export class CurrentLocation {
  private readonly api = inject(CurrentLocationApi);

  readonly reconResults: ReconResult[] = ['Matched', 'Mismatch', 'Resolved (Verified)', 'Mismatch Confirmed', 'Not Located'];
  readonly manualReasons = ['Tag not reporting', 'Device battery dead', 'Physical audit / cycle count', 'Asset moved without tag', 'Correction of wrong reading', 'Other'];
  readonly fmtDateTime = fmtDateTime;

  // ---- filters (server side, except Reconciliation which is evaluated on the loaded page) ----
  search = signal('');
  private readonly searchQ = signal('');
  assetType = signal('');
  category = signal('');
  site = signal('');
  custodian = signal('');
  status = signal('');
  recon = signal('');
  page = signal(1);
  pageSize = signal(10);

  live = signal(true);
  view = signal<'map' | 'floor'>('map');
  tab = signal<'details' | 'history'>('details');
  listTab = signal<'list' | 'recon'>('list');
  selectedId = signal('');

  // ---- API data ----
  readonly filters = signal<CurrentLocationFilters | null>(null);
  readonly summary = signal<CurrentLocationSummary | null>(null);
  readonly rows = signal<CurrentLocationRow[]>([]);
  readonly totalCount = signal(0);
  readonly totalPages = signal(1);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly mapData = signal<CurrentLocationMap | null>(null);
  readonly mapLoading = signal(false);
  readonly mapError = signal('');
  floorPlanId = signal('');
  readonly details = signal<CurrentLocationDetails | null>(null);
  readonly detailsLoading = signal(false);
  readonly detailsError = signal('');
  readonly exporting = signal(false);
  readonly actionError = signal('');
  readonly saving = signal(false);

  showPolicy = signal(false);

  // ---- verify / manual update forms (POST /current-locations/{assetId}/verify) ----
  verifying = signal(false);
  verifyLocation = signal('');
  verifyNote = signal('');
  manualOpen = signal(false);
  manualLocation = signal('');
  manualReason = signal('');
  manualNote = signal('');

  private listSub?: Subscription;
  private summarySub?: Subscription;
  private mapSub?: Subscription;
  private detailsSub?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;
  private liveTimer?: ReturnType<typeof setInterval>;

  /** Query sent to the list, summary, map and export endpoints. */
  readonly query = computed<CurrentLocationQuery>(() => ({
    assetType: this.assetType(),
    category: this.category(),
    location: this.site(),
    custodian: this.custodian(),
    status: this.status(),
    search: this.searchQ().trim()
  }));

  constructor() {
    this.api.filters().subscribe({ next: (f) => this.filters.set(f), error: () => this.filters.set(null) });
    effect(() => {
      const q = this.query();
      untracked(() => {
        this.loadSummary(q);
        this.loadMap(q, this.floorPlanId());
      });
    });
    effect(() => {
      const q = this.query(), page = this.page(), size = this.pageSize();
      untracked(() => this.loadList(q, page, size));
    });
    effect(() => {
      const id = this.selectedId();
      untracked(() => this.loadDetails(id));
    });
    effect(() => {
      const on = this.live();
      untracked(() => {
        if (this.liveTimer) clearInterval(this.liveTimer);
        this.liveTimer = on ? setInterval(() => this.refresh(), LIVE_MS) : undefined;
      });
    });
    inject(DestroyRef).onDestroy(() => {
      if (this.liveTimer) clearInterval(this.liveTimer);
      if (this.searchTimer) clearTimeout(this.searchTimer);
      [this.listSub, this.summarySub, this.mapSub, this.detailsSub].forEach((s) => s?.unsubscribe());
    });
  }

  // ---- loading ----
  private loadList(q: CurrentLocationQuery, page: number, size: number, quiet = false): void {
    this.listSub?.unsubscribe();
    if (!quiet) this.loading.set(true);
    this.listSub = this.api.list(q, page, size).subscribe({
      next: (res) => {
        this.rows.set(res.rows);
        this.totalCount.set(res.totalCount);
        this.totalPages.set(res.totalPages);
        if (res.page !== page) this.page.set(res.page);
        this.error.set('');
        this.loading.set(false);
        const sel = this.selectedId();
        if (res.rows.length && (!sel || (!quiet && !res.rows.some((r) => r.assetId === sel)))) this.selectedId.set(res.rows[0].assetId);
      },
      error: (err) => {
        this.error.set(mcError(err, 'Could not load the asset locations.'));
        if (!quiet) this.rows.set([]);
        this.loading.set(false);
      }
    });
  }
  private loadSummary(q: CurrentLocationQuery): void {
    this.summarySub?.unsubscribe();
    this.summarySub = this.api.summary(q).subscribe({ next: (s) => this.summary.set(s), error: () => this.summary.set(null) });
  }
  private loadMap(q: CurrentLocationQuery, floorPlanId: string, quiet = false): void {
    this.mapSub?.unsubscribe();
    if (!quiet) this.mapLoading.set(true);
    this.mapSub = this.api.map(q, floorPlanId || null).subscribe({
      next: (m) => {
        this.mapData.set(m);
        this.mapError.set('');
        this.mapLoading.set(false);
      },
      error: (err) => {
        this.mapError.set(mcError(err, 'Could not load the floor plan.'));
        this.mapLoading.set(false);
      }
    });
  }
  private loadDetails(id: string, quiet = false): void {
    this.detailsSub?.unsubscribe();
    if (!id) {
      this.details.set(null);
      return;
    }
    if (!quiet) this.detailsLoading.set(true);
    this.detailsSub = this.api.details(id).subscribe({
      next: (d) => {
        this.details.set(d);
        this.detailsError.set('');
        this.detailsLoading.set(false);
      },
      error: (err) => {
        if (!quiet) this.details.set(null);
        this.detailsError.set(mcError(err, 'Could not load the asset details.'));
        this.detailsLoading.set(false);
      }
    });
  }

  /** Reloads everything shown (Refresh button and live tracking). */
  refresh(): void {
    const q = this.query();
    this.loadList(q, this.page(), this.pageSize(), true);
    this.loadSummary(q);
    this.loadMap(q, this.floorPlanId(), true);
    if (this.selectedId() && !this.verifying() && !this.manualOpen()) this.loadDetails(this.selectedId(), true);
  }

  // ---- filter handlers ----
  setFilter(sig: { set(v: string): void }, v: string): void {
    sig.set(v ?? '');
    this.page.set(1);
  }
  onSearch(v: string): void {
    this.search.set(v);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => {
      this.searchQ.set(v);
      this.page.set(1);
    }, 300);
  }
  setFloor(id: string): void {
    this.floorPlanId.set(id);
    this.loadMap(this.query(), id);
  }
  go(p: number): void {
    this.page.set(Math.min(this.totalPages(), Math.max(1, p)));
  }
  setPageSize(n: number | string): void {
    this.pageSize.set(+n);
    this.page.set(1);
  }
  /** Page buttons: first, last and two around the current page. */
  readonly pageNumbers = computed(() => {
    const n = this.totalPages(), c = this.page();
    const set = new Set([1, n, c - 2, c - 1, c, c + 1, c + 2].filter((p) => p >= 1 && p <= n));
    return [...set].sort((a, b) => a - b);
  });
  readonly rangeLabel = computed(() => {
    const total = this.totalCount();
    if (!total) return '0';
    const start = (this.page() - 1) * this.pageSize() + 1;
    return `${start.toLocaleString('en-US')} – ${(start + this.rows().length - 1).toLocaleString('en-US')}`;
  });

  exportCsv(): void {
    if (this.exporting()) return;
    this.exporting.set(true);
    this.api.export(this.query()).subscribe({
      next: (res) => {
        if (res.body) mcSaveFile(res.body, res.headers.get('Content-Disposition'), 'current-location.csv');
        this.exporting.set(false);
      },
      error: (err) => {
        this.error.set(mcError(err, 'Export failed.'));
        this.exporting.set(false);
      }
    });
  }

  // ---- KPI cards (GET /current-locations/summary) ----
  readonly kpis = computed(() => {
    const s = this.summary();
    const n = (v: number | undefined): string => (s && v !== undefined ? v.toLocaleString('en-US') : '–');
    return [
      { label: 'Total Assets', value: n(s?.totalAssets), tone: 'purple' },
      { label: s ? `Located (${s.locatedPercent}%)` : 'Located', value: n(s?.located), tone: 'green' },
      { label: s ? `Last Seen > ${s.freshnessHours}h` : 'Last Seen > 24h', value: n(s?.stale), tone: 'amber' },
      { label: 'Not Located', value: n(s?.notLocated), tone: 'red' },
      { label: 'Not Tracked', value: n(s?.notTracked), tone: 'red' },
      { label: 'In Movement', value: n(s?.inMovement), tone: 'blue' },
      { label: 'Under Custody', value: n(s?.underCustody), tone: 'violet' }
    ];
  });
  readonly breakdown = computed(() => {
    const s = this.summary();
    if (!s) return '';
    const f = (v: number): string => v.toLocaleString('en-US');
    return `Total ${f(s.totalAssets)} = Located ${f(s.located)} + Last Seen > ${s.freshnessHours}h ${f(s.stale)} + Not Located ${f(s.notLocated)} + Not Tracked ${f(s.notTracked)}. ` +
      `In Movement (${f(s.inMovement)}) is part of Located. Under Custody is an independent dimension (assets with a named custodian) and is not part of the total.`;
  });

  // ---- table (current page) ----
  /** Reconciliation result is derived per row, so its filter applies to the loaded page. */
  readonly filtered = computed(() => {
    const r = this.recon();
    return this.rows().filter((a) => !r || this.reconOf(a) === r);
  });
  readonly selectedRow = computed(() => this.details()?.location ?? this.rows().find((a) => a.assetId === this.selectedId()) ?? null);

  readonly reconSummary = computed(() => {
    const rows = this.rows();
    const count = (r: ReconResult) => rows.filter((a) => this.reconOf(a) === r).length;
    return [
      { label: 'Matched', value: count('Matched'), tone: 'green' },
      { label: 'Open Mismatch', value: count('Mismatch'), tone: 'red' },
      { label: 'Verified', value: count('Resolved (Verified)') + count('Mismatch Confirmed'), tone: 'blue' },
      { label: 'Not Located', value: count('Not Located'), tone: 'amber' }
    ];
  });

  /** Locations offered in the verification / manual update forms. */
  readonly verifyOptions = computed(() => {
    const d = this.details();
    const a = d?.location;
    const known = this.filters()?.locations ?? [];
    return [...new Set([a?.currentLocation, d?.tracking?.locationPath, a?.registeredLocation, d?.verification?.location, ...known].filter((v): v is string => !!v))];
  });

  // ---- map / floor plan (GET /current-locations/map) ----
  readonly selectedMarker = computed(() => this.mapData()?.markers.find((m) => m.assetId === this.selectedId()) ?? null);
  zonePoints(points: { x: number; y: number }[]): string {
    return points.map((p) => `${p.x},${p.y}`).join(' ');
  }
  floorLabel(f: { name: string | null; locationPath: string | null; floorPlanId: string }): string {
    return [f.locationPath, f.name].filter(Boolean).join(' – ') || f.floorPlanId;
  }

  // ---- row helpers ----
  initials(name: string | null): string {
    return !name ? '' : name.replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase();
  }
  statusClass(s: string): string {
    return s === 'Located' ? 'ok' : s === 'In Movement' ? 'move' : s === 'Not Located' || s === 'Not Tracked' ? 'bad' : 'warn';
  }
  /** Fresh while within the freshness threshold, Stale beyond it; null when never seen. */
  freshnessOf(a: CurrentLocationRow): Freshness | null {
    if (!a.lastSeenAt) return null;
    return a.status === 'Stale' ? 'Stale' : 'Fresh';
  }
  freshClass(f: Freshness | null): string {
    return f === 'Fresh' ? 'ok' : 'bad';
  }
  isVerified(a: CurrentLocationRow): boolean {
    return isVerifiedSource(a.locationSource);
  }
  /** Observed location reported by a tracking device; empty when none (registered or verified only). */
  observed(a: CurrentLocationRow): string {
    return a.lastSeenAt && !this.isVerified(a) ? a.currentLocation ?? '' : '';
  }
  lastKnown(a: CurrentLocationRow): string {
    return a.lastSeenAt ? a.currentLocation ?? '–' : '–';
  }
  reconOf(a: CurrentLocationRow): ReconResult {
    if (this.isVerified(a)) return a.locationMismatch ? 'Mismatch Confirmed' : 'Resolved (Verified)';
    if (!a.lastSeenAt) return 'Not Located';
    return a.locationMismatch ? 'Mismatch' : 'Matched';
  }
  reconClass(r: ReconResult): string {
    return r === 'Matched' || r === 'Resolved (Verified)' ? 'ok' : r === 'Mismatch' ? 'bad' : r === 'Mismatch Confirmed' ? 'warn' : 'muted';
  }
  healthClass(h: string | null | undefined): string {
    return h === 'Online' ? 'ok' : h === 'Offline' ? 'bad' : 'warn';
  }
  batteryLabel(a: CurrentLocationRow): string {
    if (a.battery === null || a.battery === undefined) return a.batteryState ?? '–';
    return `${a.battery}%` + (a.batteryState ? ` (${a.batteryState})` : '');
  }
  actionOf(key: string): { enabled: boolean; disabledReason: string | null } | null {
    return this.details()?.actions.find((x) => x.key === key) ?? null;
  }
  shortName(path: string | null | undefined): string {
    return path ? path.split('› ').pop()?.trim() ?? path : '–';
  }

  select(id: string): void {
    if (id !== this.selectedId()) {
      this.verifying.set(false);
      this.actionError.set('');
    }
    this.selectedId.set(id);
  }
  openReconciliation(a: CurrentLocationRow): void {
    this.select(a.assetId);
    this.tab.set('details');
    this.startVerify();
  }

  // ---- Verify Location ----
  startVerify(): void {
    const a = this.selectedRow();
    this.verifyLocation.set(a?.currentLocation ?? a?.registeredLocation ?? '');
    this.verifyNote.set('');
    this.actionError.set('');
    this.verifying.set(true);
  }
  confirmVerify(): void {
    const location = this.verifyLocation().trim();
    if (!location) return;
    this.submitVerification(location, this.verifyNote().trim(), () => this.verifying.set(false));
  }
  clearVerification(): void {
    const id = this.selectedId();
    if (!id || this.saving()) return;
    this.saving.set(true);
    this.actionError.set('');
    this.api.clearVerification(id).subscribe({
      next: () => {
        this.saving.set(false);
        this.refresh();
        this.loadDetails(id, true);
      },
      error: (err) => {
        this.saving.set(false);
        this.actionError.set(mcError(err, 'Could not clear the verification.'));
      }
    });
  }

  // ---- Manual Location Update (also POST /verify, method Manual) ----
  openManual(): void {
    const a = this.selectedRow();
    this.manualLocation.set(a?.currentLocation ?? '');
    this.manualReason.set('');
    this.manualNote.set('');
    this.actionError.set('');
    this.manualOpen.set(true);
  }
  saveManual(): void {
    const location = this.manualLocation().trim();
    if (!location || !this.manualReason()) return;
    const remarks = [this.manualReason(), this.manualNote().trim()].filter(Boolean).join(' – ');
    this.submitVerification(location, remarks, () => this.manualOpen.set(false));
  }

  private submitVerification(location: string, remarks: string, done: () => void): void {
    const id = this.selectedId();
    if (!id || this.saving()) return;
    this.saving.set(true);
    this.actionError.set('');
    this.api.verify(id, { location: { name: location }, method: 'Manual', remarks: remarks || null }).subscribe({
      next: (d) => {
        this.saving.set(false);
        this.details.set(d);
        done();
        this.refresh();
      },
      error: (err) => {
        this.saving.set(false);
        this.actionError.set(mcError(err, 'Could not save the location.'));
      }
    });
  }
}
