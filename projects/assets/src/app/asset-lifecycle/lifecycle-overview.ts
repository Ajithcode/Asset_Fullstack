import { Component, DestroyRef, HostListener, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient } from '@angular/common/http';
import { Subscription, catchError, concatMap, forkJoin, from, map, mergeMap, of } from 'rxjs';
import {
  LucideAngularModule, AlertTriangle, Archive, ArrowRightLeft, Boxes, CalendarClock, ChartColumn, CheckCircle2, Columns3, Download,
  Eye, Hourglass, List, MoreVertical, Recycle, RefreshCw, Search, Settings2, Trash2, Wrench, X, ShieldCheck,
} from 'lucide-angular';
import { DateScopeService, TODAY, toIsoDate } from 'shared-ui';
import { ASSET_API, apiErrorMessage } from '../services/asset-api';
import { AssetListItemDto, AssetLookupService, AssetRegistrationDto, isoDay } from '../asset-maintenance/asset-lookup.service';
import { AssetLifecycleService, LifecycleRecordDto } from './asset-lifecycle.service';
import { AssetDisposalService, DisposalListItemDto, toUiStatus } from '../asset-disposal/asset-disposal.service';
import { AssetLifecycle } from './asset-lifecycle';

type View = 'summary' | 'events' | 'analytics' | 'replacement' | 'rules';
type ColKey = 'category' | 'site' | 'acquired' | 'installed' | 'commissioned' | 'stage' | 'status' | 'condition' | 'age' | 'life' | 'used' | 'replacement' | 'nbv' | 'disposal';
type KpiKey = '' | 'inService' | 'commissioning' | 'nearing' | 'exceeded' | 'retired' | 'pendingDisposal' | 'disposed';
type DisposalProgress = 'Not Started' | 'Draft' | 'Pending' | 'Approved' | 'Completed' | 'Rejected' | 'Cancelled';

/** The 10 lifecycle stages of /api/asset-lifecycle (AssetLifecycleOptions.StageKeys), in order. */
interface StageDef { code: string; name: string; color: string; sequence: number }
const STAGES: StageDef[] = [
  { code: 'planning', name: 'Planning', color: '#64748b' },
  { code: 'procurement', name: 'Procurement', color: '#0ea5e9' },
  { code: 'received', name: 'Received', color: '#06b6d4' },
  { code: 'installation', name: 'Installation', color: '#8b5cf6' },
  { code: 'commissioning', name: 'Commissioning', color: '#f59e0b' },
  { code: 'operation', name: 'In Operation', color: '#16a34a' },
  { code: 'maintenance', name: 'Maintenance', color: '#0d9488' },
  { code: 'upgrade', name: 'Upgrade', color: '#6366f1' },
  { code: 'decommissioning', name: 'Decommissioning', color: '#ea580c' },
  { code: 'disposal', name: 'Disposal', color: '#dc2626' },
].map((s, i) => ({ ...s, sequence: i + 1 }));

/** One asset on the landing page: registration list row + registration + lifecycle record + latest disposal request. */
export interface LifecycleRow {
  id: string;
  tag: string;
  name: string;
  category: string;
  type: string;
  site: string;
  area: string;
  status: string;
  criticality: string;
  department: string;
  custodian: string;
  manufacturer: string;
  model: string;
  /** yyyy-MM-dd, '' when the registration has none. */
  purchaseDate: string;
  installed: string;
  commissioned: string;
  /** Expected lifespan in years (registration technical info), null when not recorded. */
  lifeYears: number | null;
  stage: string;
  condition: string;
  age: number | null;
  used: number | null;
  eol: 'ok' | 'nearing' | 'exceeded' | 'na';
  replacement: string;
  disposal: DisposalProgress;
  disposalReq: DisposalListItemDto | null;
  record: LifecycleRecordDto | null;
  /** False until the registration and lifecycle record are read. */
  loaded: boolean;
}

interface EventRow { date: string; tag: string; name: string; title: string; kind: string; by: string }

const COLUMNS: { key: ColKey; label: string; on: boolean }[] = [
  { key: 'category', label: 'Category / Type', on: true },
  { key: 'site', label: 'Site / Location', on: true },
  { key: 'acquired', label: 'Purchase Date', on: false },
  { key: 'installed', label: 'Installation Date', on: false },
  { key: 'commissioned', label: 'Commissioning Date', on: false },
  { key: 'stage', label: 'Lifecycle Stage', on: true },
  { key: 'status', label: 'Operational Status', on: true },
  { key: 'condition', label: 'Condition', on: true },
  { key: 'age', label: 'Asset Age', on: true },
  { key: 'life', label: 'Expected Useful Life', on: false },
  { key: 'used', label: 'Life Used (%)', on: true },
  { key: 'replacement', label: 'Planned Replacement', on: true },
  { key: 'nbv', label: 'Net Book Value', on: false },
  { key: 'disposal', label: 'Disposal Status', on: true },
];

const REPLACEMENT_DUE = [
  { value: '', label: 'Any Time' },
  { value: 'overdue', label: 'Overdue' },
  { value: '6', label: 'Within 6 Months' },
  { value: '12', label: 'Within 12 Months' },
  { value: '24', label: 'Within 24 Months' },
];

const DAY = 86_400_000;
const YEAR = 365.25 * DAY;
/** Registrations read in parallel while building the landing rows. */
const CONCURRENCY = 6;
const DASH = '–';

@Component({
  selector: 'app-lifecycle-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, AssetLifecycle],
  templateUrl: './lifecycle-overview.html',
  styleUrls: ['./lifecycle-base.css', './lifecycle-overview.css', './lifecycle-ext.css'],
})
export class LifecycleOverview {
  readonly icons = {
    AlertTriangle, Archive, ArrowRightLeft, Boxes, CalendarClock, ChartColumn, CheckCircle2, Columns3, Download, Eye, Hourglass, List,
    MoreVertical, Recycle, RefreshCw, Search, Settings2, Trash2, Wrench, X, ShieldCheck,
  };
  readonly columns = COLUMNS.map((c) => ({ ...c }));
  readonly dueOptions = REPLACEMENT_DUE;
  readonly disposalOptions: DisposalProgress[] = ['Not Started', 'Draft', 'Pending', 'Approved', 'Completed', 'Rejected', 'Cancelled'];
  readonly stages = STAGES;
  readonly dash = DASH;
  readonly Math = Math;

  private readonly router = inject(Router);
  private readonly http = inject(HttpClient);
  private readonly lookup = inject(AssetLookupService);
  private readonly lifecycleApi = inject(AssetLifecycleService);
  private readonly disposalApi = inject(AssetDisposalService);
  private readonly dateScope = inject(DateScopeService);

  /** ?tag=…: one asset's lifecycle page (the API page with stages, events and compliance holds). */
  tag = '';
  view: View = 'summary';

  allRows: LifecycleRow[] = [];
  loading = false;
  loadedCount = 0;
  loadError = '';
  /** Disposal requests by status (statusCounts of GET /api/asset-disposals). */
  private disposalCounts: Record<string, number> = {};
  private loadSub?: Subscription;

  // filters
  search = '';
  stageFilter = '';
  categoryFilter = '';
  typeFilter = '';
  statusFilter = '';
  conditionFilter = '';
  criticalityFilter = '';
  disposalFilter = '';
  dueFilter = '';
  siteFilter = '';
  departmentFilter = '';
  custodianFilter = '';
  acquiredFrom = '';
  acquiredTo = '';
  kpi: KpiKey = '';
  moreFilters = false;
  columnsOpen = false;
  menuTag = '';

  selectedTag = '';
  page = 0;
  readonly pageSize = 10;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    const route = inject(ActivatedRoute);
    route.data.pipe(takeUntilDestroyed()).subscribe((d) => (this.view = (d['view'] as View) ?? 'summary'));
    route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((q) => {
      const v = q.get('view') as View | null;
      if (v && ['summary', 'events', 'analytics', 'replacement', 'rules'].includes(v)) this.view = v;
      this.tag = (q.get('tag') ?? '').trim();
      if (!this.tag && !this.loadSub) this.load();
    });
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.toastTimer);
      this.loadSub?.unsubscribe();
    });
  }

  // ===== Data (Asset API) =====

  /**
   * Registered assets (GET asset-registrations), disposal requests (GET asset-disposals), then per asset
   * GET asset-registrations/{id} (purchase date, expected lifespan, condition) and GET asset-lifecycle/{id} (stored stages and events).
   */
  load(): void {
    this.loadSub?.unsubscribe();
    this.loading = true;
    this.loadError = '';
    this.loadedCount = 0;
    this.loadSub = forkJoin({
      items: this.lookup.list(),
      disposals: this.disposalApi.list({ pageSize: 500 }).pipe(catchError(() => of({ items: [], totalCount: 0, statusCounts: {}, page: 1, pageSize: 0 }))),
    })
      .pipe(
        concatMap(({ items, disposals }) => {
          this.disposalCounts = disposals.statusCounts ?? {};
          const latest = new Map<string, DisposalListItemDto>();
          for (const d of [...disposals.items].sort((a, b) => (a.requestDate ?? a.createdAt ?? '').localeCompare(b.requestDate ?? b.createdAt ?? ''))) {
            const id = d.firstAsset?.assetRegistrationId;
            if (id) latest.set(id, d);
          }
          this.allRows = items.map((i) => this.baseRow(i, latest.get(i.assetRegistrationId) ?? null));
          if (!items.length) this.loading = false;
          return from(this.allRows).pipe(
            mergeMap(
              (row) =>
                forkJoin({
                  reg: this.lookup.registration(row.id).pipe(catchError(() => of(null))),
                  rec: this.http.get<LifecycleRecordDto>(`${ASSET_API}asset-lifecycle/${encodeURIComponent(row.id)}`).pipe(catchError(() => of(null))),
                }).pipe(map((r) => ({ row, ...r }))),
              CONCURRENCY,
            ),
          );
        }),
      )
      .subscribe({
        next: ({ row, reg, rec }) => {
          this.complete(row, reg, rec);
          this.loadedCount++;
          if (this.loadedCount >= this.allRows.length) this.loading = false;
        },
        error: (err) => {
          this.loading = false;
          this.loadError = `Assets could not be loaded: ${apiErrorMessage(err)}`;
        },
        complete: () => (this.loading = false),
      });
  }

  private baseRow(i: AssetListItemDto, disposalReq: DisposalListItemDto | null): LifecycleRow {
    const area = [i.buildingName, i.floorName, i.zoneName, i.roomName].filter(Boolean).join(' / ');
    const row: LifecycleRow = {
      id: i.assetRegistrationId,
      tag: i.assetTag || i.assetRegistrationId,
      name: i.assetName || i.assetTag || i.assetRegistrationId,
      category: i.category ?? '',
      type: i.assetType ?? '',
      site: i.siteName ?? '',
      area: area || i.locationPath || '',
      status: i.status ?? '',
      criticality: i.criticality ?? '',
      department: i.department ?? '',
      custodian: i.custodianName ?? '',
      manufacturer: i.manufacturer ?? '',
      model: '',
      purchaseDate: '',
      installed: '',
      commissioned: '',
      lifeYears: null,
      stage: '',
      condition: '',
      age: null,
      used: null,
      eol: 'na',
      replacement: '',
      disposal: disposalReq ? toUiStatus(disposalReq.status) : 'Not Started',
      disposalReq,
      record: null,
      loaded: false,
    };
    row.stage = this.workOutStage(row);
    return row;
  }

  /** Fills a row from its registration and lifecycle record. */
  private complete(row: LifecycleRow, reg: AssetRegistrationDto | null, rec: LifecycleRecordDto | null): void {
    row.record = rec;
    if (reg) {
      const purchase = reg.purchaseWarranty?.purchase;
      row.model = reg.basicInformation?.model ?? '';
      row.condition = reg.basicInformation?.condition ?? '';
      row.purchaseDate = isoDay(purchase?.purchaseDate) || isoDay(purchase?.deliveryDate);
      const tech = reg.additionalInformation?.technical;
      if (tech?.expectedLifespan) row.lifeYears = /month/i.test(tech.expectedLifespanUnit ?? '') ? Math.round((tech.expectedLifespan / 12) * 10) / 10 : tech.expectedLifespan;
    }
    const stageDate = (key: string) => {
      const s = rec?.stages.find((x) => x.key === key && (x.status === 'Completed' || x.status === 'Current'));
      return isoDay(s?.date);
    };
    row.installed = stageDate('installation');
    row.commissioned = stageDate('commissioning');
    row.stage = this.workOutStage(row);
    const start = row.purchaseDate || row.commissioned || row.installed;
    if (start) row.age = Math.max(0, Math.round(((TODAY.getTime() - new Date(`${start}T00:00:00`).getTime()) / YEAR) * 10) / 10);
    if (start && row.lifeYears) {
      const end = new Date(`${start}T00:00:00`);
      end.setMonth(end.getMonth() + Math.round(row.lifeYears * 12));
      row.replacement = toIsoDate(end);
      row.used = Math.max(0, Math.round(((row.age ?? 0) / row.lifeYears) * 100));
      row.eol = this.isDisposed(row) ? 'na' : row.used >= 100 ? 'exceeded' : row.used >= 80 ? 'nearing' : 'ok';
    }
    row.loaded = true;
  }

  /**
   * Current stage: the stage stored as Current in /api/asset-lifecycle; otherwise worked out the same way as the
   * single-asset page (disposed → Disposal, open disposal request → Decommissioning, else In Operation).
   */
  private workOutStage(row: LifecycleRow): string {
    const current = row.record?.stages.find((s) => s.status === 'Current');
    if (current) return current.key;
    if (/dispos/i.test(row.status) || row.disposal === 'Completed') return 'disposal';
    if (row.disposal === 'Draft' || row.disposal === 'Pending' || row.disposal === 'Approved') return 'decommissioning';
    return 'operation';
  }

  private isDisposed(r: LifecycleRow): boolean {
    return r.stage === 'disposal' && (/dispos/i.test(r.status) || r.disposal === 'Completed' || r.record?.stages.some((s) => s.key === 'disposal' && s.status === 'Completed') === true);
  }

  // ===== Filtering =====

  get rows(): LifecycleRow[] {
    const q = this.search.trim().toLowerCase();
    const today = toIsoDate(TODAY);
    return this.allRows.filter((r) => {
      if (q && !`${r.tag} ${r.name} ${r.manufacturer} ${r.model}`.toLowerCase().includes(q)) return false;
      if (this.stageFilter && r.stage !== this.stageFilter) return false;
      if (this.categoryFilter && r.category !== this.categoryFilter) return false;
      if (this.typeFilter && r.type !== this.typeFilter) return false;
      if (this.statusFilter && r.status !== this.statusFilter) return false;
      if (this.conditionFilter && r.condition !== this.conditionFilter) return false;
      if (this.criticalityFilter && r.criticality !== this.criticalityFilter) return false;
      if (this.disposalFilter && r.disposal !== this.disposalFilter) return false;
      if (this.siteFilter && r.site !== this.siteFilter) return false;
      if (this.departmentFilter && r.department !== this.departmentFilter) return false;
      if (this.custodianFilter && r.custodian !== this.custodianFilter) return false;
      if (this.acquiredFrom && (!r.purchaseDate || r.purchaseDate < this.acquiredFrom)) return false;
      if (this.acquiredTo && (!r.purchaseDate || r.purchaseDate > this.acquiredTo)) return false;
      if (this.dueFilter) {
        if (!this.inService(r) || !r.replacement) return false;
        if (this.dueFilter === 'overdue') {
          if (r.replacement >= today) return false;
        } else {
          const limit = toIsoDate(new Date(TODAY.getTime() + Number(this.dueFilter) * 30.44 * DAY));
          if (r.replacement > limit) return false;
        }
      }
      return this.kpiMatches(r);
    });
  }

  private inService(r: LifecycleRow): boolean {
    return r.stage === 'operation' || r.stage === 'maintenance' || r.stage === 'upgrade';
  }

  private kpiMatches(r: LifecycleRow): boolean {
    switch (this.kpi) {
      case '': return true;
      case 'inService': return this.inService(r);
      case 'commissioning': return r.stage === 'installation' || r.stage === 'commissioning';
      case 'nearing': return r.eol === 'nearing';
      case 'exceeded': return r.eol === 'exceeded';
      case 'retired': return r.stage === 'decommissioning';
      case 'pendingDisposal': return this.isPendingDisposal(r);
      case 'disposed': return this.isDisposed(r);
    }
  }

  /** Open disposal request (draft / pending / approved) and not yet disposed. */
  isPendingDisposal(r: LifecycleRow): boolean {
    return !this.isDisposed(r) && (r.disposal === 'Draft' || r.disposal === 'Pending' || r.disposal === 'Approved');
  }

  get kpis() {
    const rows = this.allRows;
    const count = (f: (r: LifecycleRow) => boolean) => rows.filter(f).length;
    return {
      total: rows.length,
      inService: count((r) => this.inService(r)),
      commissioning: count((r) => r.stage === 'installation' || r.stage === 'commissioning'),
      nearing: count((r) => r.eol === 'nearing'),
      exceeded: count((r) => r.eol === 'exceeded'),
      retired: count((r) => r.stage === 'decommissioning'),
      pendingDisposal: count((r) => this.isPendingDisposal(r)),
      disposed: count((r) => this.isDisposed(r)),
    };
  }

  setKpi(k: KpiKey): void {
    this.kpi = this.kpi === k ? '' : k;
    this.view = 'summary';
    this.onFilter();
  }

  get pageRows(): LifecycleRow[] {
    return this.rows.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.rows.length / this.pageSize));
  }

  get selected(): LifecycleRow | undefined {
    return this.allRows.find((r) => r.tag === this.selectedTag);
  }

  selectedEvents(): EventRow[] {
    const r = this.selected;
    return r ? this.eventsOf(r).slice(0, 5) : [];
  }

  private uniq(values: string[]): string[] {
    return [...new Set(values.filter(Boolean))].sort((a, b) => a.localeCompare(b));
  }
  get categoryOptions(): string[] { return this.uniq(this.allRows.map((a) => a.category)); }
  get typeOptions(): string[] { return this.uniq(this.allRows.filter((a) => !this.categoryFilter || a.category === this.categoryFilter).map((a) => a.type)); }
  get statusOptions(): string[] { return this.uniq(this.allRows.map((a) => a.status)); }
  get siteOptions(): string[] { return this.uniq(this.allRows.map((a) => a.site)); }
  get departmentOptions(): string[] { return this.uniq(this.allRows.map((a) => a.department)); }
  get custodianOptions(): string[] { return this.uniq(this.allRows.map((a) => a.custodian)); }
  get conditionOptions(): string[] { return this.uniq(this.allRows.map((a) => a.condition)); }

  get filtersActive(): boolean {
    return !!(this.search || this.stageFilter || this.categoryFilter || this.typeFilter || this.statusFilter || this.conditionFilter || this.criticalityFilter || this.disposalFilter ||
      this.dueFilter || this.siteFilter || this.departmentFilter || this.custodianFilter || this.acquiredFrom || this.acquiredTo || this.kpi);
  }

  onFilter(): void {
    this.page = 0;
  }

  resetFilters(): void {
    this.search = this.stageFilter = this.categoryFilter = this.typeFilter = this.statusFilter = this.conditionFilter = this.criticalityFilter = '';
    this.disposalFilter = this.dueFilter = this.siteFilter = this.departmentFilter = this.custodianFilter = this.acquiredFrom = this.acquiredTo = '';
    this.kpi = '';
    this.page = 0;
  }

  isOn(key: ColKey): boolean {
    return this.columns.find((c) => c.key === key)?.on ?? false;
  }

  get visibleCount(): number {
    return this.columns.filter((c) => c.on).length;
  }

  get stageMix(): { code: string; name: string; color: string; n: number }[] {
    const rows = this.allRows;
    return STAGES.map((s) => ({ code: s.code, name: s.name, color: s.color, n: rows.filter((r) => r.stage === s.code).length }));
  }

  // ===== Views =====

  setView(v: View): void {
    this.view = v;
    this.page = 0;
    this.router.navigate(['/assets/lifecycle'], { queryParams: v === 'summary' ? {} : { view: v }, replaceUrl: true });
  }

  private eventsOf(r: LifecycleRow): EventRow[] {
    return (r.record?.events ?? [])
      .map((e) => ({ date: isoDay(e.date), tag: r.tag, name: r.name, title: e.title, kind: e.kind, by: e.by ?? '' }))
      .sort((a, b) => b.date.localeCompare(a.date));
  }

  /** Events stored in /api/asset-lifecycle for the assets matching the filters (header date range), newest first. */
  get events(): EventRow[] {
    return this.rows
      .flatMap((r) => this.eventsOf(r))
      .filter((e) => this.dateScope.matches(e.date))
      .sort((a, b) => b.date.localeCompare(a.date));
  }

  get eventPageRows(): EventRow[] {
    return this.events.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get eventPageCount(): number {
    return Math.max(1, Math.ceil(this.events.length / this.pageSize));
  }

  // ===== Analytics =====

  get stageDistribution() {
    const rows = this.rows;
    const counts = STAGES.map((s) => rows.filter((r) => r.stage === s.code).length);
    const max = Math.max(1, ...counts);
    return STAGES.map((s, i) => ({ code: s.code, name: s.name, color: s.color, n: counts[i], w: (counts[i] / max) * 100 }));
  }

  get ageProfile() {
    const rows = this.rows.filter((r) => !this.isDisposed(r) && r.age !== null);
    const buckets = [
      { label: '< 2 years', f: (a: number) => a < 2 },
      { label: '2 – 5 years', f: (a: number) => a >= 2 && a < 5 },
      { label: '5 – 10 years', f: (a: number) => a >= 5 && a < 10 },
      { label: '10+ years', f: (a: number) => a >= 10 },
    ].map((b) => ({ label: b.label, n: rows.filter((r) => b.f(r.age ?? 0)).length }));
    const max = Math.max(1, ...buckets.map((b) => b.n));
    return buckets.map((b) => ({ ...b, w: (b.n / max) * 100 }));
  }

  /** Replacements due per year (in-service assets with a purchase date and expected lifespan); overdue grouped first. */
  get replacementForecast() {
    const rows = this.rows.filter((r) => this.inService(r) && r.replacement);
    const today = toIsoDate(TODAY);
    const thisYear = TODAY.getFullYear();
    const groups = [
      { label: 'Overdue', f: (r: LifecycleRow) => r.replacement < today },
      ...[0, 1, 2, 3, 4].map((i) => ({ label: String(thisYear + i), f: (r: LifecycleRow) => r.replacement >= today && Number(r.replacement.slice(0, 4)) === thisYear + i })),
    ].map((g) => ({ label: g.label, n: rows.filter(g.f).length }));
    const max = Math.max(1, ...groups.map((g) => g.n));
    return groups.map((g) => ({ ...g, w: (g.n / max) * 100 }));
  }

  /** Disposal requests by status (statusCounts of GET /api/asset-disposals). */
  get disposalBacklog(): { status: DisposalProgress; n: number }[] {
    const c = this.disposalCounts;
    const n = (api: string) => c[api] ?? 0;
    return [
      { status: 'Draft', n: n('Draft') },
      { status: 'Pending', n: n('Pending Approval') },
      { status: 'Approved', n: n('Approved') },
      { status: 'Completed', n: n('Completed') },
      { status: 'Rejected', n: n('Rejected') },
      { status: 'Cancelled', n: n('Cancelled') },
    ];
  }

  get nearingList(): LifecycleRow[] {
    return this.rows.filter((r) => r.eol === 'nearing' || r.eol === 'exceeded').sort((a, b) => (b.used ?? 0) - (a.used ?? 0) || a.replacement.localeCompare(b.replacement));
  }

  // ===== Replacement planning =====

  get replacementRows(): LifecycleRow[] {
    return this.rows
      .filter((r) => this.inService(r) || r.stage === 'installation' || r.stage === 'commissioning')
      .sort((a, b) => (a.replacement || '9999').localeCompare(b.replacement || '9999'));
  }

  get replacementTotals() {
    const list = this.replacementRows;
    return { planned: list.filter((r) => r.replacement).length, overdue: list.filter((r) => r.replacement && r.replacement < toIsoDate(TODAY)).length };
  }

  monthsLeft(r: LifecycleRow): number | null {
    if (!r.replacement) return null;
    return Math.round((new Date(`${r.replacement}T00:00:00`).getTime() - TODAY.getTime()) / (30.44 * DAY));
  }

  // ===== Display helpers =====

  stageDef(code: string): StageDef | undefined {
    return STAGES.find((s) => s.code === code);
  }

  stageName(code: string): string {
    return this.stageDef(code)?.name ?? (code || DASH);
  }

  stageColor(code: string): string {
    return this.stageDef(code)?.color ?? '#64748b';
  }

  seqOf(code: string): number {
    return this.stageDef(code)?.sequence ?? 0;
  }

  usedClass(r: LifecycleRow): string {
    return r.eol === 'exceeded' ? 'u-red' : r.eol === 'nearing' ? 'u-amber' : r.stage === 'commissioning' || r.stage === 'installation' ? 'u-gray' : 'u-green';
  }

  statusClass(status: string): string {
    const s = status.toLowerCase();
    if (s === 'active' || s === 'in use' || s === 'operational') return 'st-green';
    if (s.includes('maintenance') || s.includes('checked out')) return 'st-amber';
    if (s.includes('repair') || s.includes('dispos')) return 'st-red';
    return 'st-gray';
  }

  conditionClass(c: string): string {
    const s = c.toLowerCase();
    return s === 'excellent' || s === 'good' || s === 'new' ? 'st-green' : s === 'fair' ? 'st-amber' : s ? 'st-red' : 'st-gray';
  }

  disposalClass(d: DisposalProgress): string {
    return d === 'Completed' ? 'st-green' : d === 'Approved' ? 'st-blue' : d === 'Pending' || d === 'Draft' ? 'st-amber' : d === 'Not Started' ? 'st-gray' : 'st-red';
  }

  fmtDate(iso: string | null | undefined): string {
    if (!iso) return DASH;
    return new Date(`${iso.slice(0, 10)}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  // ===== Row actions =====

  open(tag: string): void {
    this.menuTag = '';
    this.router.navigate(['/assets/lifecycle'], { queryParams: { tag } });
  }

  select(r: LifecycleRow): void {
    this.selectedTag = this.selectedTag === r.tag ? '' : r.tag;
  }

  toggleMenu(tag: string, e: Event): void {
    e.stopPropagation();
    this.menuTag = this.menuTag === tag ? '' : tag;
  }

  // ----- Update Stage: PUT asset-lifecycle/{id}/stages/{key} + POST asset-lifecycle/{id}/events -----

  stageOpen = false;
  stageAsset: LifecycleRow | null = null;
  stageForm = { to: '', date: '', reason: '', approvalRef: '' };
  stageErrors: string[] = [];
  stageSaving = false;
  stageQuery = '';
  stageMenu = false;
  stageActive = 0;

  openStage(tag = ''): void {
    this.menuTag = '';
    this.stageAsset = tag ? this.allRows.find((r) => r.tag === tag) ?? null : null;
    this.stageQuery = this.stageAsset ? this.stageLabel(this.stageAsset) : '';
    this.stageMenu = false;
    this.stageForm = { to: '', date: toIsoDate(TODAY), reason: '', approvalRef: '' };
    this.stageErrors = [];
    this.stageOpen = true;
  }

  stageLabel(a: LifecycleRow): string {
    return `${a.tag} · ${a.name}`;
  }

  get stageAssetOptions(): LifecycleRow[] {
    return this.allRows.filter((r) => !this.isDisposed(r));
  }

  get stageMatches(): LifecycleRow[] {
    const q = this.stageQuery.trim().toLowerCase();
    const all = this.stageAssetOptions;
    if (!q || (this.stageAsset && this.stageQuery === this.stageLabel(this.stageAsset))) return all.slice(0, 100);
    return all.filter((a) => a.tag.toLowerCase().includes(q) || a.name.toLowerCase().includes(q)).slice(0, 100);
  }

  openStageMenu(): void {
    this.stageMenu = true;
    const i = this.stageAsset ? this.stageMatches.findIndex((a) => a.tag === this.stageAsset?.tag) : 0;
    this.stageActive = Math.max(0, i);
  }

  onStageQuery(value: string): void {
    this.stageQuery = value;
    this.stageMenu = true;
    this.stageActive = 0;
    if (this.stageAsset && value !== this.stageLabel(this.stageAsset)) {
      this.stageAsset = null;
      this.stageForm.to = '';
      this.stageErrors = [];
    }
  }

  chooseStageAsset(tag: string): void {
    this.stageAsset = this.allRows.find((r) => r.tag === tag) ?? null;
    this.stageForm.to = '';
    this.stageErrors = [];
    if (this.stageAsset) this.stageQuery = this.stageLabel(this.stageAsset);
    this.stageMenu = false;
  }

  onStageKey(e: KeyboardEvent): void {
    const list = this.stageMatches;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!this.stageMenu) return this.openStageMenu();
      const step = e.key === 'ArrowDown' ? 1 : -1;
      this.stageActive = list.length ? (this.stageActive + step + list.length) % list.length : 0;
      setTimeout(() => document.querySelector('#lc-asset-list .is-active')?.scrollIntoView({ block: 'nearest' }));
    } else if (e.key === 'Enter' && this.stageMenu) {
      e.preventDefault();
      const a = list[this.stageActive];
      if (a) this.chooseStageAsset(a.tag);
    } else if (e.key === 'Escape' && this.stageMenu) {
      e.stopPropagation();
      this.stageMenu = false;
    }
  }

  get currentStage(): string {
    return this.stageAsset?.stage ?? '';
  }

  /** Every other stage; Disposal is set through the Disposal module (shown disabled). */
  get nextStages(): StageDef[] {
    return this.stageAsset ? STAGES.filter((s) => s.code !== this.currentStage) : [];
  }

  isDisposalStage(code: string): boolean {
    return code === 'disposal';
  }

  get targetStage(): StageDef | undefined {
    return this.stageForm.to ? this.stageDef(this.stageForm.to) : undefined;
  }

  saveStage(): void {
    const a = this.stageAsset;
    const errors: string[] = [];
    if (!a) errors.push('Choose the asset.');
    if (!this.stageForm.to) errors.push('Choose the new stage.');
    if (!this.stageForm.date) errors.push('Enter the effective date.');
    if (!this.stageForm.reason.trim()) errors.push('Enter the reason.');
    this.stageErrors = errors;
    if (!a || errors.length || this.stageSaving) return;
    const to = this.stageForm.to;
    const from = a.stage;
    const user = this.lifecycleApi.user;
    const notes = [this.stageForm.reason.trim(), this.stageForm.approvalRef.trim() ? `Approval ref: ${this.stageForm.approvalRef.trim()}` : ''].filter(Boolean).join(' · ');
    this.stageSaving = true;
    this.lifecycleApi
      .saveStage(a.id, to, { status: 'Current', date: this.stageForm.date, owner: user, notes, completePrevious: from || undefined })
      .pipe(concatMap(() => this.lifecycleApi.addEvent(a.id, { date: this.stageForm.date, title: `Moved to ${this.stageName(to)} (from ${this.stageName(from)})`, by: user, kind: 'Stage' })))
      .subscribe({
        next: (rec) => {
          this.stageSaving = false;
          a.record = rec;
          a.stage = this.workOutStage(a);
          this.stageOpen = false;
          this.selectedTag = a.tag;
          this.showToast(`${a.tag}: ${this.stageName(from)} → ${this.stageName(to)} recorded`);
        },
        error: (err) => {
          this.stageSaving = false;
          this.stageErrors = [`The stage could not be saved: ${apiErrorMessage(err)}`];
        },
      });
  }

  // ----- Request Disposal (hand-over to the Disposal module) -----

  disposalAsset: LifecycleRow | null = null;
  /** Active compliance holds of the asset (GET compliance-holds?assetId=), null while loading. */
  disposalHolds: { holdNumber: string; holdType: string; reason: string }[] | null = null;

  openDisposal(tag: string): void {
    this.menuTag = '';
    const a = this.allRows.find((r) => r.tag === tag) ?? null;
    this.disposalAsset = a;
    this.disposalHolds = null;
    if (a) {
      this.lifecycleApi
        .holds(a.id)
        .pipe(catchError(() => of([])))
        .subscribe((h) => {
          if (this.disposalAsset === a) this.disposalHolds = h.filter((x) => x.active);
        });
    }
  }

  get disposalCheck(): { blockers: string[]; warnings: string[] } {
    const a = this.disposalAsset;
    if (!a) return { blockers: [], warnings: [] };
    const blockers: string[] = [];
    const warnings: string[] = [];
    if (this.isDisposed(a)) blockers.push('The asset is already disposed.');
    if (a.disposalReq && this.isPendingDisposal(a)) blockers.push(`Disposal request ${a.disposalReq.requestNumber} is already open (${a.disposal}).`);
    for (const h of this.disposalHolds ?? []) warnings.push(`Compliance hold ${h.holdNumber} (${h.holdType}): ${h.reason}`);
    return { blockers, warnings };
  }

  /** Checks read from the API before continuing. */
  get preChecks(): { label: string; owner: string; detail: string; state: 'pass' | 'blocked' }[] {
    const a = this.disposalAsset;
    if (!a) return [];
    const open = !!a.disposalReq && this.isPendingDisposal(a);
    const holds = this.disposalHolds;
    return [
      { label: 'Open disposal request', owner: 'Asset Disposal', detail: open ? `${a.disposalReq?.requestNumber} · ${a.disposal}` : 'None', state: open ? 'blocked' : 'pass' },
      { label: 'Compliance holds', owner: 'Asset Lifecycle', detail: holds === null ? 'Checking…' : holds.length ? `${holds.length} active hold(s)` : 'None active', state: holds?.length ? 'blocked' : 'pass' },
    ];
  }

  get handoffFields(): { label: string; value: string }[] {
    const a = this.disposalAsset;
    if (!a) return [];
    return [
      { label: 'Asset', value: `${a.tag} · ${a.name}` },
      { label: 'Category / Type', value: `${a.category || DASH} / ${a.type || DASH}` },
      { label: 'Lifecycle Stage', value: this.stageName(a.stage) },
      { label: 'Status / Condition', value: `${a.status || DASH} / ${a.condition || DASH}` },
      { label: 'Acquired / Commissioned', value: `${this.fmtDate(a.purchaseDate)} / ${this.fmtDate(a.commissioned)}` },
      { label: 'Expected Useful Life', value: a.lifeYears ? `${a.lifeYears} years${a.used !== null ? ` (${a.used}% used)` : ''}` : DASH },
      { label: 'Location / Custodian', value: `${[a.site, a.area].filter(Boolean).join(' - ') || DASH} / ${a.custodian || DASH}` },
      { label: 'Net Book Value', value: DASH },
    ];
  }

  continueToDisposal(): void {
    const a = this.disposalAsset;
    if (!a || this.disposalCheck.blockers.length) return;
    this.disposalAsset = null;
    this.router.navigate(['/assets/disposal/new-disposal'], { queryParams: { tag: a.tag } });
  }

  // ===== Export =====

  export(): void {
    const head = ['Asset ID', 'Asset Name', 'Category', 'Type', 'Site', 'Location', 'Purchase Date', 'Installation Date', 'Commissioning Date', 'Lifecycle Stage', 'Operational Status', 'Condition',
      'Asset Age (years)', 'Expected Useful Life (years)', 'Life Used (%)', 'Planned Replacement', 'Disposal Status'];
    const lines = [head, ...this.rows.map((r) => [r.tag, r.name, r.category, r.type, r.site, r.area, r.purchaseDate, r.installed, r.commissioned,
      this.stageName(r.stage), r.status, r.condition, r.age ?? '', r.lifeYears ?? '', r.used ?? '', r.replacement, r.disposal])];
    const csv = lines.map((l) => l.map((v) => `"${String(v).replace(/"/g, '""')}"`).join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    const link = Object.assign(document.createElement('a'), { href: url, download: `asset-lifecycle-${toIsoDate(TODAY)}.csv` });
    link.click();
    URL.revokeObjectURL(url);
    this.showToast(`Exported ${this.rows.length} assets`);
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuTag = '';
    this.columnsOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.stageOpen = false;
    this.disposalAsset = null;
    this.menuTag = '';
    this.columnsOpen = false;
  }

  private showToast(text: string): void {
    this.toast = text;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
