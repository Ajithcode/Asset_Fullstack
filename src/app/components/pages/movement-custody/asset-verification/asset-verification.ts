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
import {
  CampaignStatus,
  VerificationCampaign,
  VerificationCampaignApi,
  VerificationCampaignRequest,
  VerificationOptions,
  VerificationOwnerOption,
  VerificationSiteOption,
  VerificationZoneOption
} from './verification-campaign.api';

/** Field classification: FD field device, BE backend generated, FE user entered, LM linked module. */
type Result = 'Found' | 'Missing' | 'Misplaced' | 'Unexpected' | 'Pending';
interface ResultDef { result: Result; icon: string; meaning: string; action: string; }
/** Location check of one asset, derived from its current location row. */
type Check = 'Matched' | 'Mismatch' | 'Verified' | 'Verified – Mismatch' | 'Not Located';

const CAMPAIGN_STATUSES: CampaignStatus[] = ['Planned', 'In Progress', 'Completed', 'Cancelled'];
const CHECKS: Check[] = ['Matched', 'Mismatch', 'Verified', 'Verified – Mismatch', 'Not Located'];

const RESULT_DEFS: ResultDef[] = [
  { result: 'Found', icon: '✔', meaning: 'Asset scanned at its expected (registered) location', action: 'No action – location confirmed' },
  { result: 'Missing', icon: '❓', meaning: 'Expected in the zone but not scanned after the zone sweep', action: 'Mark Found after re-scan, or Raise Exception' },
  { result: 'Misplaced', icon: '📍', meaning: 'Expected here but scanned in a different location', action: 'Update Location, or return asset and Raise Exception' },
  { result: 'Unexpected', icon: '⚠', meaning: 'Scanned in this zone although registered elsewhere', action: 'Update Location to the scanned zone, or Raise Exception' },
  { result: 'Pending', icon: '⏳', meaning: 'Expected in the zone and not scanned yet', action: 'Continue the sweep (scan or Mark Found)' }
];

/** Campaign dates are whole UTC days: "18 Nov 2026". */
function fmtDay(iso: string | null | undefined): string {
  if (!iso) return '–';
  const d = new Date(iso);
  return isNaN(d.getTime()) ? '–' : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
}
const isoDay = (iso: string | null | undefined): string => (iso ? iso.slice(0, 10) : '');
const dayToIso = (day: string): string => `${day}T00:00:00Z`;
const todayDay = (): string => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };

@Component({
  selector: 'app-asset-verification',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, RouterLink],
  templateUrl: './asset-verification.html',
  styleUrls: ['../mc-shared.css', './asset-verification.css']
})
export class AssetVerification {
  private readonly api = inject(CurrentLocationApi);
  private readonly campApi = inject(VerificationCampaignApi);

  readonly campaignStatuses = CAMPAIGN_STATUSES;
  readonly resultDefs = RESULT_DEFS;
  readonly checks = CHECKS;
  readonly methods = VERIFICATION_METHODS;
  readonly fmtDateTime = fmtDateTime;
  readonly fmtDay = fmtDay;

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
    this.campApi.options().subscribe({ next: (o) => this.campOptions.set(o), error: () => this.campOptions.set(null) });
    this.campApi.sites().subscribe({ next: (s) => this.campSites.set(s), error: () => this.campSites.set([]) });
    this.loadAllCampaigns();
    effect(() => {
      const status = this.campStatusF(), siteId = this.campSiteF(), search = this.campSearchQ().trim();
      untracked(() => this.loadCampaigns(status, siteId, search));
    });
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
      if (this.campSearchTimer) clearTimeout(this.campSearchTimer);
      if (this.toastTimer) clearTimeout(this.toastTimer);
      [this.listSub, this.summarySub, this.detailsSub, this.campSub, this.zonesSub, this.expectedSub].forEach((s) => s?.unsubscribe());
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

  // ---- KPI cards (GET /current-locations/summary and GET /asset-verifications) ----
  readonly kpis = computed(() => {
    const s = this.summary(), all = this.allCampaigns(), loaded = this.allCampaignsLoaded();
    const lastAudit = all
      .filter((c) => c.status === 'Completed' && c.scope === 'Full Audit' && c.completedAt)
      .map((c) => c.completedAt!)
      .sort()
      .pop();
    const n = (v: number | undefined): string => (s && v !== undefined ? v.toLocaleString('en-US') : '–');
    return [
      { label: 'Active Campaigns', value: loaded ? String(this.campaignCount('In Progress')) : '–', tone: 'purple' },
      { label: s ? `Assets Located · ${n(s.located)} of ${n(s.trackedAssets)} tracked` : 'Assets Located', value: s ? `${s.locatedOfTrackedPercent}%` : '–', tone: 'green' },
      { label: 'Not Located', value: n(s?.notLocated), tone: 'red' },
      { label: 'Location Mismatches', value: n(s?.locationMismatches), tone: 'amber' },
      { label: s ? `Last Seen > ${s.freshnessHours}h` : 'Last Seen > 24h', value: n(s?.stale), tone: 'blue' },
      { label: 'Last Full Audit', value: lastAudit ? fmtDay(lastAudit) : '–', tone: 'lilac' }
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

  // ================================================================ Verification campaigns (/asset-verifications)

  readonly campOptions = signal<VerificationOptions | null>(null);
  readonly campSites = signal<VerificationSiteOption[]>([]);
  /** Every campaign (no filters): KPI cards, the status strip and the result reference. */
  readonly allCampaigns = signal<VerificationCampaign[]>([]);
  readonly allCampaignsLoaded = signal(false);
  /** The Verification Campaigns tab (filtered by the service). */
  readonly campaigns = signal<VerificationCampaign[]>([]);
  readonly campLoading = signal(false);
  readonly campError = signal('');
  campStatusF = signal('');
  campSiteF = signal('');
  campQ = signal('');
  private readonly campSearchQ = signal('');
  private campSub?: Subscription;
  private campSearchTimer?: ReturnType<typeof setTimeout>;

  campaignCount(status: string): number {
    return this.allCampaigns().filter((c) => c.status === status).length;
  }
  /** Active & Completed column of the result reference: totals over In Progress and Completed campaigns. */
  resultTotal(r: Result): string {
    const done = this.allCampaigns().filter((c) => c.status === 'In Progress' || c.status === 'Completed');
    if (!done.length) return '–';
    const sum = (f: (c: VerificationCampaign) => number): string => done.reduce((n, c) => n + f(c), 0).toLocaleString('en-US');
    if (r === 'Found') return sum((c) => c.verifiedAssets);
    if (r === 'Missing') return sum((c) => c.missingAssets);
    if (r === 'Unexpected') return sum((c) => c.unexpectedAssets);
    return '–';
  }
  cstClass(s: string): string {
    return s === 'Planned' ? 'pl' : s === 'In Progress' ? 'ip' : s === 'Completed' ? 'cp' : 'cx';
  }
  zonesLabel(c: VerificationCampaign): string {
    return c.wholeSite ? 'Whole site' : c.zones.map((z) => z.zoneName).join(', ');
  }

  private loadAllCampaigns(): void {
    this.campApi.list().subscribe({
      next: (list) => { this.allCampaigns.set(list); this.allCampaignsLoaded.set(true); },
      error: () => { this.allCampaigns.set([]); this.allCampaignsLoaded.set(false); }
    });
  }
  private loadCampaigns(status: string, siteId: string, search: string): void {
    this.campSub?.unsubscribe();
    this.campLoading.set(true);
    this.campSub = this.campApi.list({ status, siteId, search }).subscribe({
      next: (list) => { this.campaigns.set(list); this.campError.set(''); this.campLoading.set(false); },
      error: (err) => {
        this.campaigns.set([]);
        this.campError.set(mcError(err, 'Could not load the verification campaigns.'));
        this.campLoading.set(false);
      }
    });
  }
  private reloadCampaigns(): void {
    this.loadAllCampaigns();
    this.loadCampaigns(this.campStatusF(), this.campSiteF(), this.campSearchQ().trim());
  }
  pickStatus(s: string): void {
    this.campStatusF.set(this.campStatusF() === s ? '' : s);
    this.listTab.set('campaigns');
  }
  onCampSearch(v: string): void {
    this.campQ.set(v);
    if (this.campSearchTimer) clearTimeout(this.campSearchTimer);
    this.campSearchTimer = setTimeout(() => this.campSearchQ.set(v), 300);
  }
  resetCampFilters(): void {
    this.campStatusF.set(''); this.campSiteF.set(''); this.campQ.set(''); this.campSearchQ.set('');
  }

  // ---- campaign drawer: GET /asset-verifications/{id}, status changes (PUT) and delete ----
  readonly campaign = signal<VerificationCampaign | null>(null);
  readonly campaignLoading = signal(false);
  readonly campActionError = signal('');
  readonly campSaving = signal(false);
  cancelOpen = signal(false);
  cancelReason = signal('');
  deleteArmed = signal(false);

  openCampaign(c: VerificationCampaign): void {
    this.campaign.set(c);
    this.campActionError.set('');
    this.cancelOpen.set(false);
    this.cancelReason.set('');
    this.deleteArmed.set(false);
    this.campaignLoading.set(true);
    this.campApi.get(c.id).subscribe({
      next: (d) => { if (this.campaign()?.id === d.id) this.campaign.set(d); this.campaignLoading.set(false); },
      error: (err) => { this.campActionError.set(mcError(err, 'Could not load the campaign.')); this.campaignLoading.set(false); }
    });
  }
  closeCampaign(): void { this.campaign.set(null); }

  /** The campaign as a PUT body: every field is sent again. */
  private toRequest(c: VerificationCampaign, extra: Partial<VerificationCampaignRequest> = {}): VerificationCampaignRequest {
    return {
      campaignName: c.campaignName,
      siteId: c.siteId,
      scope: c.scope,
      zoneIds: c.zones.map((z) => z.zoneId),
      scanMethods: c.scanMethods,
      startDate: c.startDate,
      endDate: c.endDate,
      ownerId: c.owner.userId,
      notes: c.notes,
      ...extra
    };
  }
  /** PUT /asset-verifications/{id} with a new status: In Progress, Completed or Cancelled (with a reason). */
  setCampaignStatus(status: CampaignStatus): void {
    const c = this.campaign();
    if (!c || this.campSaving()) return;
    const reason = this.cancelReason().trim();
    if (status === 'Cancelled' && !reason) { this.campActionError.set('A reason is required to cancel the campaign.'); return; }
    this.campSaving.set(true);
    this.campActionError.set('');
    this.campApi.update(c.id, this.toRequest(c, { status, cancelReason: status === 'Cancelled' ? reason : null })).subscribe({
      next: (d) => {
        this.campSaving.set(false);
        this.campaign.set(d);
        this.cancelOpen.set(false);
        this.cancelReason.set('');
        this.flash(`${d.campaignNumber}: ${d.status}.`);
        this.reloadCampaigns();
      },
      error: (err) => { this.campSaving.set(false); this.campActionError.set(mcError(err, 'Could not change the campaign status.')); }
    });
  }
  /** DELETE /asset-verifications/{id}: planned or cancelled campaigns only. Needs a second click to confirm. */
  deleteCampaign(): void {
    const c = this.campaign();
    if (!c || this.campSaving()) return;
    if (!this.deleteArmed()) { this.deleteArmed.set(true); return; }
    this.campSaving.set(true);
    this.campActionError.set('');
    this.campApi.delete(c.id).subscribe({
      next: () => {
        this.campSaving.set(false);
        this.campaign.set(null);
        this.flash(`${c.campaignNumber} deleted.`);
        this.reloadCampaigns();
      },
      error: (err) => { this.campSaving.set(false); this.deleteArmed.set(false); this.campActionError.set(mcError(err, 'Could not delete the campaign.')); }
    });
  }

  // ---- schedule / edit campaign form: POST and PUT /asset-verifications with the option lists ----
  readonly formMode = signal<'create' | 'edit' | null>(null);
  private readonly editing = signal<VerificationCampaign | null>(null);
  readonly owners = signal<VerificationOwnerOption[]>([]);
  private ownersLoaded = false;
  readonly zones = signal<VerificationZoneOption[]>([]);
  readonly zonesLoading = signal(false);
  readonly expected = signal<number | null>(null);
  readonly expectedError = signal('');
  fName = signal('');
  fSiteId = signal('');
  fScope = signal('');
  fZoneIds = signal<string[]>([]);
  fMethods = signal<string[]>([]);
  fStart = signal('');
  fEnd = signal('');
  fOwnerId = signal('');
  fNotes = signal('');
  fTried = signal(false);
  readonly formSaving = signal(false);
  readonly formError = signal('');
  private zonesSub?: Subscription;
  private expectedSub?: Subscription;

  /** Site, zones and start date are fixed once a campaign is in progress. */
  readonly locationLocked = computed(() => this.formMode() === 'edit' && this.editing()?.status === 'In Progress');
  readonly formValid = computed(() =>
    !!this.fName().trim() && !!this.fSiteId() && !!this.fScope() && this.fMethods().length > 0 && !!this.fStart() && !!this.fEnd()
    && this.fEnd() >= this.fStart() && !!this.fOwnerId());
  /** The edited campaign's owner stays in the list even if User Management no longer returns it. */
  readonly ownerOptions = computed<VerificationOwnerOption[]>(() => {
    const list = this.owners(), c = this.editing();
    return c && !list.some((o) => o.userId === c.owner.userId)
      ? [{ userId: c.owner.userId, name: c.owner.name, userName: null, email: c.owner.email, department: c.owner.department, jobTitle: null }, ...list]
      : list;
  });

  private loadOwners(): void {
    if (this.ownersLoaded) return;
    this.campApi.owners().subscribe({
      next: (o) => { this.owners.set(o); this.ownersLoaded = true; },
      error: (err) => this.formError.set(mcError(err, 'Could not load the owners.'))
    });
  }
  /** GET /asset-verifications/options/sites/{siteId}/zones */
  private loadZones(siteId: string): void {
    this.zonesSub?.unsubscribe();
    this.zones.set([]);
    if (!siteId) return;
    this.zonesLoading.set(true);
    this.zonesSub = this.campApi.zones(siteId).subscribe({
      next: (z) => { this.zones.set(z); this.zonesLoading.set(false); },
      error: (err) => { this.zonesLoading.set(false); this.formError.set(mcError(err, 'Could not load the zones of the site.')); }
    });
  }
  /** GET /asset-verifications/expected: "N assets expected" before saving. */
  private loadExpected(): void {
    const siteId = this.fSiteId(), zoneIds = this.fZoneIds();
    this.expectedSub?.unsubscribe();
    this.expected.set(null);
    this.expectedError.set('');
    if (!siteId) return;
    this.expectedSub = this.campApi.expected(siteId, zoneIds).subscribe({
      next: (e) => this.expected.set(e.expectedAssets),
      error: (err) => this.expectedError.set(mcError(err, 'Could not count the expected assets.'))
    });
  }

  openCreate(): void {
    const o = this.campOptions();
    this.editing.set(null);
    this.fName.set('');
    this.fSiteId.set('');
    this.fScope.set(o?.defaultScope ?? '');
    this.fZoneIds.set([]);
    this.fMethods.set([...(o?.defaultScanMethods ?? [])]);
    this.fStart.set(todayDay());
    this.fEnd.set('');
    this.fOwnerId.set('');
    this.fNotes.set('');
    this.openForm('create');
  }
  openEdit(): void {
    const c = this.campaign();
    if (!c) return;
    this.editing.set(c);
    this.fName.set(c.campaignName);
    this.fSiteId.set(c.siteId);
    this.fScope.set(c.scope);
    this.fZoneIds.set(c.zones.map((z) => z.zoneId));
    this.fMethods.set([...c.scanMethods]);
    this.fStart.set(isoDay(c.startDate));
    this.fEnd.set(isoDay(c.endDate));
    this.fOwnerId.set(c.owner.userId);
    this.fNotes.set(c.notes ?? '');
    this.openForm('edit');
  }
  private openForm(mode: 'create' | 'edit'): void {
    this.fTried.set(false);
    this.formError.set('');
    this.formMode.set(mode);
    this.loadOwners();
    this.loadZones(this.fSiteId());
    this.loadExpected();
  }
  closeForm(): void {
    this.formMode.set(null);
    this.editing.set(null);
    this.zonesSub?.unsubscribe();
    this.expectedSub?.unsubscribe();
  }
  onSiteChange(id: string): void {
    this.fSiteId.set(id ?? '');
    this.fZoneIds.set([]);
    this.loadZones(this.fSiteId());
    this.loadExpected();
  }
  toggleZone(id: string): void {
    this.fZoneIds.update((ids) => (ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]));
    this.loadExpected();
  }
  wholeSite(): void {
    this.fZoneIds.set([]);
    this.loadExpected();
  }
  toggleMethod(m: string): void {
    this.fMethods.update((ms) => (ms.includes(m) ? ms.filter((x) => x !== m) : [...ms, m]));
  }
  ownerLabel(o: VerificationOwnerOption): string {
    return [o.name, o.department || o.email].filter(Boolean).join(' – ');
  }

  saveForm(): void {
    this.fTried.set(true);
    if (!this.formValid() || this.formSaving()) return;
    const editing = this.formMode() === 'edit' ? this.editing() : null;
    const body: VerificationCampaignRequest = {
      campaignName: this.fName().trim(),
      siteId: this.fSiteId(),
      scope: this.fScope(),
      zoneIds: this.fZoneIds(),
      scanMethods: this.fMethods(),
      startDate: dayToIso(this.fStart()),
      endDate: dayToIso(this.fEnd()),
      ownerId: this.fOwnerId(),
      notes: this.fNotes().trim() || null
    };
    this.formSaving.set(true);
    this.formError.set('');
    (editing ? this.campApi.update(editing.id, body) : this.campApi.create(body)).subscribe({
      next: (c) => {
        this.formSaving.set(false);
        this.closeForm();
        if (editing) this.campaign.set(c);
        this.flash(editing ? `${c.campaignNumber} updated.` : `${c.campaignNumber} scheduled – ${c.expectedAssets} assets expected.`);
        this.listTab.set('campaigns');
        this.reloadCampaigns();
      },
      error: (err) => { this.formSaving.set(false); this.formError.set(mcError(err, 'Could not save the campaign.')); }
    });
  }

  private flash(m: string): void {
    this.toast.set(m);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 2800);
  }
}
