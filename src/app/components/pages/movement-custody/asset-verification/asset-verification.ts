import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { mcError, mcSaveFile } from '../mc-api';
import {
  CurrentLocationApi,
  CurrentLocationDetails,
  CurrentLocationFilters,
  CurrentLocationQuery,
  CurrentLocationRow,
  CurrentLocationSummary,
  VERIFICATION_METHODS,
  fmtDateTime,
  isVerifiedSource
} from '../current-location/current-location.api';

/** Field classification: FD field device, BE backend generated, FE user entered, LM linked module. */
type Result = 'Found' | 'Missing' | 'Misplaced' | 'Unexpected' | 'Pending';
interface ResultDef { result: Result; icon: string; meaning: string; action: string; }
/** Location check of one asset, derived from its current location row. */
type Check = 'Matched' | 'Mismatch' | 'Verified' | 'Verified – Mismatch' | 'Not Located';

const CAMPAIGN_STATUSES = ['Planned', 'In Progress', 'Completed', 'Cancelled'] as const;
const CHECKS: Check[] = ['Matched', 'Mismatch', 'Verified', 'Verified – Mismatch', 'Not Located'];

const RESULT_DEFS: ResultDef[] = [
  { result: 'Found', icon: '✔', meaning: 'Asset scanned at its expected (registered) location', action: 'No action – location confirmed' },
  { result: 'Missing', icon: '❓', meaning: 'Expected in the zone but not scanned after the zone sweep', action: 'Mark Found after re-scan, or Raise Exception' },
  { result: 'Misplaced', icon: '📍', meaning: 'Expected here but scanned in a different location', action: 'Update Location, or return asset and Raise Exception' },
  { result: 'Unexpected', icon: '⚠', meaning: 'Scanned in this zone although registered elsewhere', action: 'Update Location to the scanned zone, or Raise Exception' },
  { result: 'Pending', icon: '⏳', meaning: 'Expected in the zone and not scanned yet', action: 'Continue the sweep (scan or Mark Found)' }
];

/** Shown where the page needs verification campaigns: the backend has no campaign service yet. */
export const NO_CAMPAIGN_API = 'Verification campaigns are not available yet – the Movement & Custody service has no campaign API.';

@Component({
  selector: 'app-asset-verification',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './asset-verification.html',
  styleUrls: ['../mc-shared.css', './asset-verification.css']
})
export class AssetVerification {
  private readonly api = inject(CurrentLocationApi);

  readonly campaignStatuses = CAMPAIGN_STATUSES;
  readonly resultDefs = RESULT_DEFS;
  readonly checks = CHECKS;
  readonly methods = VERIFICATION_METHODS;
  readonly noCampaignApi = NO_CAMPAIGN_API;
  readonly fmtDateTime = fmtDateTime;

  listTab = signal<'assets' | 'campaigns'>('assets');

  // ---- filters (server side, except Check which is evaluated on the loaded page) ----
  locationF = signal('');
  statusF = signal('');
  checkF = signal<Check | ''>('');
  q = signal('');
  private readonly searchQ = signal('');
  page = signal(1);
  pageSize = signal(10);

  // ---- API data ----
  readonly filters = signal<CurrentLocationFilters | null>(null);
  readonly summary = signal<CurrentLocationSummary | null>(null);
  readonly rows = signal<CurrentLocationRow[]>([]);
  readonly totalCount = signal(0);
  readonly totalPages = signal(1);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly exporting = signal(false);
  readonly asOfLabel = signal(fmtDateTime(new Date().toISOString()));

  // ---- asset drawer: details, verify and clear ----
  selectedId = signal('');
  readonly details = signal<CurrentLocationDetails | null>(null);
  readonly detailsLoading = signal(false);
  readonly detailsError = signal('');
  vLocation = signal('');
  vMethod = signal<string>('Manual');
  vRemarks = signal('');
  vTried = signal(false);
  readonly saving = signal(false);
  readonly actionError = signal('');
  toast = signal('');

  private listSub?: Subscription;
  private summarySub?: Subscription;
  private detailsSub?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;
  private toastTimer?: ReturnType<typeof setTimeout>;

  readonly query = computed<CurrentLocationQuery>(() => ({ location: this.locationF(), status: this.statusF(), search: this.searchQ().trim() }));

  constructor() {
    this.api.filters().subscribe({ next: (f) => this.filters.set(f), error: () => this.filters.set(null) });
    effect(() => {
      const q = this.query();
      untracked(() => this.loadSummary(q));
    });
    effect(() => {
      const q = this.query(), page = this.page(), size = this.pageSize();
      untracked(() => this.loadList(q, page, size));
    });
    inject(DestroyRef).onDestroy(() => {
      if (this.searchTimer) clearTimeout(this.searchTimer);
      if (this.toastTimer) clearTimeout(this.toastTimer);
      [this.listSub, this.summarySub, this.detailsSub].forEach((s) => s?.unsubscribe());
    });
  }

  private loadList(q: CurrentLocationQuery, page: number, size: number): void {
    this.listSub?.unsubscribe();
    this.loading.set(true);
    this.listSub = this.api.list(q, page, size).subscribe({
      next: (res) => {
        this.rows.set(res.rows);
        this.totalCount.set(res.totalCount);
        this.totalPages.set(res.totalPages);
        if (res.page !== page) this.page.set(res.page);
        this.error.set('');
        this.loading.set(false);
        this.asOfLabel.set(fmtDateTime(new Date().toISOString()));
      },
      error: (err) => {
        this.rows.set([]);
        this.totalCount.set(0);
        this.error.set(mcError(err, 'Could not load the assets.'));
        this.loading.set(false);
      }
    });
  }
  private loadSummary(q: CurrentLocationQuery): void {
    this.summarySub?.unsubscribe();
    this.summarySub = this.api.summary(q).subscribe({ next: (s) => this.summary.set(s), error: () => this.summary.set(null) });
  }
  private reload(): void {
    const q = this.query();
    this.loadList(q, this.page(), this.pageSize());
    this.loadSummary(q);
  }

  // ---- KPI cards (GET /current-locations/summary; campaign figures have no API) ----
  readonly kpis = computed(() => {
    const s = this.summary();
    const n = (v: number | undefined): string => (s && v !== undefined ? v.toLocaleString('en-US') : '–');
    return [
      { label: 'Active Campaigns', value: '–', tone: 'purple' },
      { label: s ? `Assets Located · ${n(s.located)} of ${n(s.trackedAssets)} tracked` : 'Assets Located', value: s ? `${s.locatedOfTrackedPercent}%` : '–', tone: 'green' },
      { label: 'Not Located', value: n(s?.notLocated), tone: 'red' },
      { label: 'Location Mismatches', value: n(s?.locationMismatches), tone: 'amber' },
      { label: s ? `Last Seen > ${s.freshnessHours}h` : 'Last Seen > 24h', value: n(s?.stale), tone: 'blue' },
      { label: 'Last Full Audit', value: '–', tone: 'lilac' }
    ];
  });

  // ---- list ----
  readonly shown = computed(() => {
    const c = this.checkF();
    return this.rows().filter((r) => !c || this.checkOf(r) === c);
  });
  readonly pageNumbers = computed(() => {
    const n = this.totalPages(), c = this.page();
    return [...new Set([1, n, c - 2, c - 1, c, c + 1, c + 2].filter((p) => p >= 1 && p <= n))].sort((a, b) => a - b);
  });
  readonly rangeLabel = computed(() => {
    if (!this.totalCount()) return '0';
    const start = (this.page() - 1) * this.pageSize() + 1;
    return `${start} – ${start + this.rows().length - 1}`;
  });

  isVerified(r: CurrentLocationRow): boolean {
    return isVerifiedSource(r.locationSource);
  }
  checkOf(r: CurrentLocationRow): Check {
    if (this.isVerified(r)) return r.locationMismatch ? 'Verified – Mismatch' : 'Verified';
    if (!r.lastSeenAt) return 'Not Located';
    return r.locationMismatch ? 'Mismatch' : 'Matched';
  }
  checkClass(c: Check): string {
    return c === 'Matched' || c === 'Verified' ? 'found' : c === 'Mismatch' ? 'misplaced' : c === 'Verified – Mismatch' ? 'unexpected' : 'missing';
  }
  resClass(r: Result): string { return r.toLowerCase(); }

  setFilter(sig: { set(v: string): void }, v: string): void {
    sig.set(v ?? '');
    this.page.set(1);
  }
  onSearch(v: string): void {
    this.q.set(v);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => {
      this.searchQ.set(v);
      this.page.set(1);
    }, 300);
  }
  resetFilters(): void {
    this.locationF.set(''); this.statusF.set(''); this.checkF.set(''); this.q.set(''); this.searchQ.set('');
    this.page.set(1);
  }
  go(p: number): void { this.page.set(Math.min(this.totalPages(), Math.max(1, p))); }
  setPageSize(n: number | string): void { this.pageSize.set(+n); this.page.set(1); }

  exportCsv(): void {
    if (this.exporting()) return;
    this.exporting.set(true);
    this.api.export(this.query()).subscribe({
      next: (res) => {
        if (res.body) mcSaveFile(res.body, res.headers.get('Content-Disposition'), 'asset-locations.csv');
        this.exporting.set(false);
      },
      error: (err) => {
        this.flash(mcError(err, 'Export failed.'));
        this.exporting.set(false);
      }
    });
  }

  // ---- asset drawer ----
  readonly selRow = computed(() => this.details()?.location ?? this.rows().find((r) => r.assetId === this.selectedId()) ?? null);
  readonly locationOptions = computed(() => {
    const d = this.details(), a = this.selRow();
    return [...new Set([a?.registeredLocation, a?.currentLocation, d?.tracking?.locationPath, d?.verification?.location, ...(this.filters()?.locations ?? [])]
      .filter((v): v is string => !!v))];
  });

  view(r: CurrentLocationRow): void {
    this.selectedId.set(r.assetId);
    this.vLocation.set(r.registeredLocation ?? r.currentLocation ?? '');
    this.vMethod.set('Manual');
    this.vRemarks.set('');
    this.vTried.set(false);
    this.actionError.set('');
    this.loadDetails(r.assetId);
  }
  close(): void {
    this.detailsSub?.unsubscribe();
    this.selectedId.set('');
    this.details.set(null);
  }
  private loadDetails(id: string): void {
    this.detailsSub?.unsubscribe();
    this.details.set(null);
    this.detailsError.set('');
    this.detailsLoading.set(true);
    this.detailsSub = this.api.details(id).subscribe({
      next: (d) => { this.details.set(d); this.detailsLoading.set(false); },
      error: (err) => { this.detailsError.set(mcError(err, 'Could not load the asset.')); this.detailsLoading.set(false); }
    });
  }

  /** POST /current-locations/{assetId}/verify */
  verify(): void {
    this.vTried.set(true);
    const id = this.selectedId(), location = this.vLocation().trim();
    if (!id || !location || this.saving()) return;
    this.saving.set(true);
    this.actionError.set('');
    this.api.verify(id, { location: { name: location }, method: this.vMethod(), remarks: this.vRemarks().trim() || null }).subscribe({
      next: (d) => {
        this.saving.set(false);
        this.details.set(d);
        this.vRemarks.set('');
        this.vTried.set(false);
        this.flash(`${d.location.assetCode}: location verified at ${location}.`);
        this.reload();
      },
      error: (err) => {
        this.saving.set(false);
        this.actionError.set(mcError(err, 'Could not verify the location.'));
      }
    });
  }
  /** DELETE /current-locations/{assetId}/verify */
  clearVerification(): void {
    const id = this.selectedId();
    if (!id || this.saving()) return;
    this.saving.set(true);
    this.actionError.set('');
    this.api.clearVerification(id).subscribe({
      next: () => {
        this.saving.set(false);
        this.flash('Verification removed – the tracked or registered location is shown again.');
        this.loadDetails(id);
        this.reload();
      },
      error: (err) => {
        this.saving.set(false);
        this.actionError.set(mcError(err, 'Could not clear the verification.'));
      }
    });
  }

  private flash(m: string): void {
    this.toast.set(m);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 2800);
  }
}
