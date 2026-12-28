import { Component, DestroyRef, HostListener, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  AirVent,
  BatteryCharging,
  Box,
  CalendarDays,
  Cctv,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronUp,
  ChevronsUpDown,
  Cog,
  Columns3,
  Download,
  EllipsisVertical,
  Eye,
  Fan,
  Flame,
  Forklift,
  Funnel,
  GitBranch,
  History,
  Inbox,
  Info,
  Laptop,
  Lightbulb,
  LocateFixed,
  LayoutGrid,
  List,
  Pencil,
  Plus,
  Printer,
  RotateCcw,
  Save,
  Search,
  SolarPanel,
  Trash2,
  UserRound,
  WifiOff,
  Wrench,
  X,
  Zap,
} from 'lucide-angular';
import { Observable, Subject, catchError, debounceTime, map, of, switchMap } from 'rxjs';
import { TODAY, ExportMenu, ExportRequest, pushToast } from 'shared-ui';
import { FilterSelect, FilterSelectOption } from '../shared/filter-select/filter-select';
import { apiErrorMessage } from '../services/asset-api';
import {
  AssetRegistrationFilters, AssetRegistrationResult, AssetRegistrationListResult, AssetRegistrationService,
} from '../services/asset-registration/asset-registration';
import { AssetHierarchyItemDto, AssetHierarchyService } from '../asset-hierarchy/asset-hierarchy.service';
import { TagLinkService } from '../services/tag-link.service';
import {
  AssetListApiItem, AssetListApiQuery, AssetListFilterExtras, AssetListRow, DATA_SOURCES, DataSource, LIFECYCLE_STAGES, toListRow,
} from './asset-list.data';

type ColumnKey =
  | 'tag' | 'category' | 'type' | 'manufacturer' | 'model' | 'location' | 'custodian'
  | 'opStatus' | 'condition' | 'criticality' | 'lastKnown' | 'lastSeen' | 'health' | 'tracking'
  | 'nextMaintenance' | 'nextInspection' | 'warranty' | 'lifecycle' | 'workOrders' | 'verification';
type SortKey = 'name' | ColumnKey;
type MaintenanceDue = '' | 'overdue' | '30' | '90' | 'none';

type AssetRow = AssetListRow;

interface ColumnDef {
  key: ColumnKey;
  label: string;
  source: DataSource;
  /** Owner module / definition, shown as the header tooltip. */
  hint: string;
}

/** A child of an asset in Asset Hierarchy, shown under that asset's name. */
interface SubItem {
  id: string;
  name: string;
  tag: string;
  /** "Asset", "System", "Floor" … (the hierarchy item kind). */
  kind: string;
  type: string;
  status: string;
  /** Items under this child in the hierarchy. */
  childCount: number;
}

interface SelectOption {
  value: string;
  label: string;
}

interface Filters {
  category: string;
  type: string;
  status: string;
  location: string;
  department: string;
  custodian: string;
  criticality: string;
  manufacturer: string;
  maintenanceDue: MaintenanceDue;
  lifecycle: string;
  condition: string;
}

interface StatusCard {
  label: string;
  /** Status filter value the card applies; 'Other' covers every status without its own card. */
  value: string;
  dot: string;
  count: number;
  /** KPI definition (counting rule). */
  hint: string;
}

interface SavedView {
  columns: ColumnKey[];
  filters: Filters;
  sortKey: SortKey | null;
  sortDir: 'asc' | 'desc';
  pageSize: number;
}

interface ViewPreset {
  id: string;
  label: string;
  columns: ColumnKey[];
}

type PageResult = { rows: AssetRow[]; total: number; all: number; summary?: AssetRegistrationListResult['summary'] } | null;

/** API sortBy names (AssetRegistrationRepository.SortFields); columns without one are not sortable. */
const SORT_FIELDS: Partial<Record<SortKey, string>> = {
  name: 'assetName',
  tag: 'assetTag',
  category: 'category',
  type: 'assetType',
  manufacturer: 'manufacturer',
  model: 'model',
  location: 'location',
  custodian: 'custodian',
  opStatus: 'status',
  condition: 'condition',
  criticality: 'criticality',
  nextMaintenance: 'nextMaintenance',
  warranty: 'warranty',
  lifecycle: 'lifecycle',
};

const EMPTY_FILTERS: Filters = {
  category: '',
  type: '',
  status: '',
  location: '',
  department: '',
  custodian: '',
  criticality: '',
  manufacturer: '',
  maintenanceDue: '',
  lifecycle: '',
  condition: '',
};

const MAIN_STATUSES = ['Active', 'Under Maintenance', 'In Repair', 'Disposed'];
const CRITICALITY_RANK: Record<string, number> = { Critical: 0, High: 1, Medium: 2, Low: 3 };
const AVATAR_COLORS = ['#6d4aff', '#2563eb', '#0891b2', '#db2777', '#7c3aed', '#059669', '#ea580c', '#4f46e5'];
const SAVED_VIEW_KEY = 'assets360.assetList.savedView';

const COLUMNS: ColumnDef[] = [
  { key: 'tag', label: 'Asset Tag / ID', source: 'BE', hint: 'Visible Asset Tag generated at registration (the internal asset_id UUID is separate and permanent).' },
  { key: 'category', label: 'Category', source: 'LM', hint: 'Category › Subcategory, from Asset Categories.' },
  { key: 'type', label: 'Asset Type', source: 'LM', hint: 'From Asset Types & Models.' },
  { key: 'manufacturer', label: 'Manufacturer', source: 'LM', hint: 'From the Model / Manufacturer Master.' },
  { key: 'model', label: 'Model', source: 'LM', hint: 'From the Model / Manufacturer Master.' },
  { key: 'location', label: 'Assigned Location', source: 'LM', hint: 'Where the asset should be, from Assignment.' },
  { key: 'custodian', label: 'Custodian', source: 'LM', hint: 'Responsible person, from Assignment.' },
  { key: 'opStatus', label: 'Operational Status', source: 'FE', hint: 'Active, Standby, Under Maintenance, In Repair or Out of Service, from Status & Condition.' },
  { key: 'condition', label: 'Condition', source: 'FE', hint: 'Physical condition, from the Condition Service.' },
  { key: 'criticality', label: 'Criticality', source: 'BE', hint: 'From Asset Criticality assessment.' },
  { key: 'lastKnown', label: 'Last Known Location', source: 'FD', hint: 'Observed physical location from the Location Engine (Tracking & IoT). Not returned by the asset list API yet.' },
  { key: 'lastSeen', label: 'Last Seen', source: 'FD', hint: 'Time of the last tracker read (RFID / BLE / GPS). Not returned by the asset list API yet.' },
  { key: 'health', label: 'Health Score', source: 'BE', hint: '0–100 from the Health Calculation Engine, or Not Assessed. Not returned by the asset list API yet.' },
  { key: 'tracking', label: 'Tracking Status', source: 'FD', hint: 'Online, Offline, Stale or Not Tracked, from Tracking & IoT. Not returned by the asset list API yet.' },
  { key: 'nextMaintenance', label: 'Next Maintenance', source: 'BE', hint: 'Read-only, from Maintenance.' },
  { key: 'nextInspection', label: 'Next Inspection', source: 'BE', hint: 'Read-only, from Inspection. Not returned by the asset list API yet.' },
  { key: 'warranty', label: 'Warranty Expiry', source: 'LM', hint: 'Standard field, from Warranty & Contracts.' },
  { key: 'lifecycle', label: 'Lifecycle Stage', source: 'BE', hint: 'Procured, Installed, In Service, Retired or Disposed, from Asset Lifecycle / Asset Disposal.' },
  { key: 'workOrders', label: 'Open Work Orders', source: 'BE', hint: 'Count of open work orders, read-only from Maintenance. Not returned by the asset list API yet.' },
  { key: 'verification', label: 'Verification Status', source: 'BE', hint: 'Verified, Unverified, Missing or Discrepancy, from Audit & Verification. Not returned by the asset list API yet.' },
];

const VIEW_PRESETS: ViewPreset[] = [
  { id: 'default', label: 'Default', columns: ['tag', 'category', 'type', 'location', 'custodian', 'opStatus', 'condition', 'criticality', 'health', 'tracking', 'nextMaintenance'] },
  { id: 'operations', label: 'Operations & Tracking', columns: ['tag', 'location', 'opStatus', 'condition', 'criticality', 'lastKnown', 'lastSeen', 'tracking', 'health', 'workOrders', 'nextMaintenance'] },
  { id: 'compliance', label: 'Compliance & Lifecycle', columns: ['tag', 'category', 'type', 'manufacturer', 'model', 'lifecycle', 'warranty', 'nextInspection', 'verification'] },
  { id: 'all', label: 'All columns', columns: COLUMNS.map((c) => c.key) },
];

@Component({
  selector: 'app-asset-list',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, FilterSelect, ExportMenu],
  templateUrl: './asset-list.html',
  styleUrls: ['./asset-list.css', './asset-list-drafts.css', './asset-list-ext.css'],
})
export class AssetList {
  readonly icons = {
    Box, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, ChevronsUpDown, Columns3,
    Download, EllipsisVertical, Eye, Funnel, GitBranch, History, Inbox, Info, LayoutGrid, Lightbulb, List, LocateFixed, Pencil, Plus,
    Printer, RotateCcw, Save, Search, Trash2, UserRound, WifiOff, Wrench, X,
  };

  readonly assetIcons = {
    generator: Zap,
    chiller: Fan,
    ups: BatteryCharging,
    forklift: Forklift,
    fire: Flame,
    ac: AirVent,
    laptop: Laptop,
    cctv: Cctv,
    transformer: Cog,
    solar: SolarPanel,
    box: Box,
  };

  readonly columns = COLUMNS;
  readonly dataSources = DATA_SOURCES;
  readonly viewPresets = VIEW_PRESETS;

  private readonly api = inject(AssetRegistrationService);
  private readonly hierarchyApi = inject(AssetHierarchyService);
  private readonly tagLinks = inject(TagLinkService);
  private readonly destroyRef = inject(DestroyRef);

  // ===== Filter options (GET /api/asset-registrations/filters) =====

  private filterData?: AssetRegistrationFilters;
  categoryOptions: string[] = [];
  statusOptions: string[] = [];
  /** value is the locationId filter, label the full path. */
  locationOptions: SelectOption[] = [];
  departmentOptions: string[] = [];
  /** value is custodianUserId. */
  custodianOptions: SelectOption[] = [];
  criticalityOptions: string[] = [];
  manufacturerOptions: string[] = [];
  conditionOptions: string[] = [];
  lifecycleOptions: string[] = [...LIFECYCLE_STAGES];
  readonly pageSizeOptions = [10, 25, 50, 100];
  /** Status filter choices: the API's statuses plus "Other". */
  get statusFilterOptions(): FilterSelectOption[] {
    return this.statusFilterCache.source === this.statusOptions
      ? this.statusFilterCache.list
      : (this.statusFilterCache = {
          source: this.statusOptions,
          list: [...this.statusOptions, { value: 'Other', label: 'Other (Standby / Out of Service)' }],
        }).list;
  }
  private statusFilterCache: { source: readonly string[] | null; list: FilterSelectOption[] } = { source: null, list: [] };

  readonly maintenanceOptions: FilterSelectOption[] = [
    { value: 'overdue', label: 'Overdue' },
    { value: '30', label: 'Due in next 30 days' },
    { value: '90', label: 'Due in next 90 days' },
    { value: 'none', label: 'Not scheduled' },
  ];

  search = '';
  /** Values bound to the filter controls; they take effect on "Apply Filters". */
  draft: Filters = { ...EMPTY_FILTERS };
  applied: Filters = { ...EMPTY_FILTERS };
  showMoreFilters = false;

  sortKey: SortKey | null = null;
  sortDir: 'asc' | 'desc' = 'asc';

  view: 'list' | 'grid' = 'list';
  page = 1;
  pageSize = 10;

  /** Selected rows by id; kept across pages so "Export selected" has their data. */
  readonly selected = new Map<string, AssetRow>();
  openMenuId: string | null = null;

  statusCards: StatusCard[] = this.buildStatusCards();
  /** Assets matching every filter except status; shown as "Total Assets". */
  totalAssets = 0;
  /** Assets matching every filter, across all pages. */
  totalCount = 0;
  pageRows: AssetRow[] = [];
  loading = false;

  private readonly reload$ = new Subject<void>();
  private readonly searchInput$ = new Subject<void>();

  constructor(private readonly router: Router) {
    this.loadSavedView();
    this.reload$
      .pipe(
        switchMap(() => this.fetchPage()),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => this.showPage(result));
    this.searchInput$.pipe(debounceTime(300), takeUntilDestroyed(this.destroyRef)).subscribe(() => this.refresh());
    this.loadFilterOptions();
    this.loadDrafts();
    this.loadSubAssets();
    this.refresh();
  }

  // ===== Drafts (GET /api/asset-registrations/drafts: the signed-in user's saved registration drafts) =====

  drafts: AssetRegistrationResult[] = [];
  draftsOpen = false;
  deletingDraftId: string | null = null;

  private loadDrafts(): void {
    this.api.getDrafts().subscribe({
      next: (drafts) => (this.drafts = drafts ?? []),
      error: () => (this.drafts = []),
    });
  }

  toggleDrafts(): void {
    this.draftsOpen = !this.draftsOpen;
    if (this.draftsOpen) this.loadDrafts();
  }

  /** Opens the registration wizard on this draft (/assets/registration?draft=AR000012). */
  continueDraft(draft: AssetRegistrationResult): void {
    this.router.navigate(['/assets/registration'], { queryParams: { draft: draft.assetRegistrationId } });
  }

  /** DELETE /api/asset-registrations/drafts/{id}, after confirmation. */
  deleteDraft(draft: AssetRegistrationResult): void {
    const name = draft.basicInformation?.assetName || draft.assetRegistrationId;
    if (!confirm(`Delete draft ${draft.assetRegistrationId} (${name})? This cannot be undone.`)) return;
    this.deletingDraftId = draft.assetRegistrationId;
    this.api.deleteDraft(draft.assetRegistrationId).subscribe({
      next: () => {
        this.deletingDraftId = null;
        this.drafts = this.drafts.filter((d) => d.assetRegistrationId !== draft.assetRegistrationId);
      },
      error: () => {
        this.deletingDraftId = null;
        this.loadDrafts();
      },
    });
  }

  private loadFilterOptions(): void {
    this.api.getFilters().subscribe({
      next: (res) => {
        const f = res as AssetRegistrationFilters & AssetListFilterExtras;
        this.filterData = f;
        const sorted = (values: string[] | null | undefined = []) => [...new Set(values ?? [])].sort((a, b) => a.localeCompare(b));
        this.categoryOptions = sorted(f.categories);
        this.statusOptions = sorted(f.statuses);
        this.locationOptions = (f.locations ?? []).map((l) => ({ value: l.id, label: l.path || l.name }));
        this.departmentOptions = sorted(f.departments);
        const custodians = new Map<string, string>();
        for (const c of f.custodians ?? []) if (c.userId) custodians.set(c.userId, c.name || c.userId);
        this.custodianOptions = [...custodians].map(([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label));
        this.criticalityOptions = [...new Set(f.criticalities ?? [])].sort((a, b) => (CRITICALITY_RANK[a] ?? 9) - (CRITICALITY_RANK[b] ?? 9));
        this.manufacturerOptions = sorted(f.manufacturers);
        this.conditionOptions = sorted(f.conditions);
        // the API lists the standard stages first, in order; keep that order
        if (f.lifecycleStages?.length) this.lifecycleOptions = [...new Set(f.lifecycleStages)];
      },
      error: () => this.showToast('Could not load the filter options.'),
    });
  }

  // ===== Columns & saved views (kept in this browser) =====

  visible = new Set<ColumnKey>(VIEW_PRESETS[0].columns);
  columnsOpen = false;
  activeViewId = 'default';
  hasSavedView = false;

  get shownColumns(): ColumnDef[] {
    return this.columns.filter((c) => this.visible.has(c.key));
  }

  isShown(key: ColumnKey): boolean {
    return this.visible.has(key);
  }

  toggleColumnsPanel(event: MouseEvent): void {
    event.stopPropagation();
    this.columnsOpen = !this.columnsOpen;
    this.openMenuId = null;
  }

  toggleColumn(key: ColumnKey): void {
    if (this.visible.has(key)) this.visible.delete(key);
    else this.visible.add(key);
    this.activeViewId = 'custom';
  }

  applyPreset(id: string): void {
    if (id === 'saved') {
      this.loadSavedView(true);
      return;
    }
    const preset = VIEW_PRESETS.find((p) => p.id === id);
    if (!preset) return;
    this.visible = new Set(preset.columns);
    this.activeViewId = id;
  }

  /** Saves columns, filters, sort and page size as "My saved view" (this browser). */
  saveView(): void {
    const view: SavedView = {
      columns: this.shownColumns.map((c) => c.key),
      filters: { ...this.applied },
      sortKey: this.sortKey,
      sortDir: this.sortDir,
      pageSize: this.pageSize,
    };
    try {
      localStorage.setItem(SAVED_VIEW_KEY, JSON.stringify(view));
      this.hasSavedView = true;
      this.activeViewId = 'saved';
      this.showToast('View saved. It opens by default next time.');
    } catch {
      this.showToast('Could not save the view in this browser.');
    }
  }

  clearSavedView(): void {
    try {
      localStorage.removeItem(SAVED_VIEW_KEY);
    } catch {
      /* storage unavailable */
    }
    this.hasSavedView = false;
    this.applyPreset('default');
    this.showToast('Saved view removed.');
  }

  private loadSavedView(apply = false): void {
    let view: SavedView | null = null;
    try {
      const raw = localStorage.getItem(SAVED_VIEW_KEY);
      view = raw ? (JSON.parse(raw) as SavedView) : null;
    } catch {
      view = null;
    }
    this.hasSavedView = !!view;
    if (!view) return;
    const known = new Set(COLUMNS.map((c) => c.key));
    this.visible = new Set((view.columns ?? []).filter((k) => known.has(k)));
    this.applied = { ...EMPTY_FILTERS, ...view.filters };
    this.draft = { ...this.applied };
    this.sortKey = view.sortKey && SORT_FIELDS[view.sortKey] ? view.sortKey : null;
    this.sortDir = view.sortDir === 'desc' ? 'desc' : 'asc';
    if (this.pageSizeOptions.includes(view.pageSize)) this.pageSize = view.pageSize;
    this.activeViewId = 'saved';
    if (apply) {
      this.page = 1;
      this.refresh();
    }
  }

  // ===== Filters =====

  /** Types offered depend on the chosen category. */
  get typeOptions(): string[] {
    const types = (this.filterData?.assetTypes ?? []).filter((t) => !this.draft.category || t.category === this.draft.category);
    return [...new Set(types.map((t) => t.assetType))].sort((a, b) => a.localeCompare(b));
  }

  onCategoryChange(): void {
    if (this.draft.type && !this.typeOptions.includes(this.draft.type)) this.draft.type = '';
  }

  get hasPendingChanges(): boolean {
    return (Object.keys(this.draft) as (keyof Filters)[]).some((k) => this.draft[k] !== this.applied[k]);
  }

  get activeFilterCount(): number {
    return (Object.keys(this.applied) as (keyof Filters)[]).filter((k) => this.applied[k] !== '').length;
  }

  get moreFiltersCount(): number {
    const f = this.applied;
    return [f.maintenanceDue, f.lifecycle, f.condition].filter((v) => v !== '').length;
  }

  applyFilters(): void {
    this.applied = { ...this.draft };
    this.page = 1;
    this.refresh();
  }

  resetFilters(): void {
    this.search = '';
    this.draft = { ...EMPTY_FILTERS };
    this.applied = { ...EMPTY_FILTERS };
    this.page = 1;
    this.refresh();
  }

  /** Search runs on the server, 300 ms after typing stops. */
  onSearchChange(): void {
    this.page = 1;
    this.searchInput$.next();
  }

  clearSearch(): void {
    this.search = '';
    this.page = 1;
    this.refresh();
  }

  isCardActive(card: StatusCard): boolean {
    return this.applied.status === card.value;
  }

  /** KPI cards act as a quick filter; clicking the active card clears it. */
  filterByStatusCard(card: StatusCard): void {
    const next = this.isCardActive(card) ? '' : card.value;
    this.draft = { ...this.draft, status: next };
    this.applied = { ...this.applied, status: next };
    this.page = 1;
    this.refresh();
  }

  private matchesStatus(asset: AssetRow, status: string): boolean {
    if (!status) return true;
    if (status === 'Other') return !MAIN_STATUSES.includes(asset.opStatus);
    return asset.opStatus === status;
  }

  private matchesMaintenanceDue(asset: AssetRow, due: MaintenanceDue): boolean {
    if (!due) return true;
    if (due === 'none') return !asset.nextMaintenance;
    if (!asset.nextMaintenance) return false;
    const days = this.daysUntil(asset.nextMaintenance);
    if (due === 'overdue') return days < 0;
    return days >= 0 && days <= Number(due);
  }

  /** KPI cards from the list API's status summary (counted over every filter except status). */
  private buildStatusCards(summary?: AssetRegistrationListResult['summary']): StatusCard[] {
    return [
      { label: 'Active', value: 'Active', dot: '#22a95b', count: summary?.active ?? 0,
        hint: 'Operational Status = Active. Includes assets checked out to a person (custody is tracked separately).' },
      { label: 'Under Maintenance', value: 'Under Maintenance', dot: '#f59e0b', count: summary?.underMaintenance ?? 0,
        hint: 'Operational Status = Under Maintenance (planned / preventive work in Maintenance).' },
      { label: 'In Repair', value: 'In Repair', dot: '#e11d48', count: summary?.inRepair ?? 0,
        hint: 'Operational Status = In Repair (corrective work in progress).' },
      { label: 'Other', value: 'Other', dot: '#4f2bd8', count: summary?.other ?? 0,
        hint: 'Any other status, e.g. Standby or Out of Service.' },
      { label: 'Disposed', value: 'Disposed', dot: '#94a3b8', count: summary?.disposed ?? 0,
        hint: 'Status = Disposed (from Asset Disposal).' },
    ];
  }

  // ===== Sorting (server side) =====

  isSortable(key: SortKey): boolean {
    return !!SORT_FIELDS[key];
  }

  sortBy(key: SortKey): void {
    if (!this.isSortable(key)) return;
    if (this.sortKey === key) {
      if (this.sortDir === 'asc') {
        this.sortDir = 'desc';
      } else {
        this.sortKey = null;
      }
    } else {
      this.sortKey = key;
      this.sortDir = 'asc';
    }
    this.page = 1;
    this.refresh();
  }

  sortIcon(key: SortKey) {
    if (this.sortKey !== key) return this.icons.ChevronsUpDown;
    return this.sortDir === 'asc' ? this.icons.ChevronUp : this.icons.ChevronDown;
  }

  // ===== Loading (GET /api/asset-registrations) =====

  private refresh(): void {
    this.reload$.next();
  }

  /** Search, filters and sort as API query parameters (status and maintenance due are added by the caller). */
  private baseQuery(): AssetListApiQuery {
    const f = this.applied;
    return {
      search: this.search.trim() || undefined,
      category: f.category || undefined,
      assetType: f.type || undefined,
      locationId: f.location || undefined,
      department: f.department || undefined,
      custodianUserId: f.custodian || undefined,
      criticality: f.criticality || undefined,
      manufacturer: f.manufacturer || undefined,
      condition: f.condition || undefined,
      lifecycle: f.lifecycle || undefined,
      sortBy: this.sortKey ? SORT_FIELDS[this.sortKey] : undefined,
      sortDirection: this.sortKey ? this.sortDir : undefined,
    };
  }

  /**
   * The API has no "Other" status. That, and the maintenance-due filter, load every matching asset (page by page)
   * and filter and page here; everything else is filtered, sorted and paged by the API.
   */
  private get filtersLocally(): boolean {
    return this.applied.status === 'Other' || !!this.applied.maintenanceDue;
  }

  private fetchPage(): Observable<PageResult> {
    this.loading = true;
    const query = this.baseQuery();
    const request$ = this.filtersLocally
      ? this.api.getAllMatching(query).pipe(
          map((items) => {
            const all = items.map((i) => toListRow(i as AssetListApiItem));
            const rows = all.filter((a) => this.matchesStatus(a, this.applied.status) && this.matchesMaintenanceDue(a, this.applied.maintenanceDue));
            const count = (fn: (a: AssetRow) => boolean) => all.filter(fn).length;
            const summary = {
              total: all.length,
              active: count((a) => a.opStatus === 'Active'),
              underMaintenance: count((a) => a.opStatus === 'Under Maintenance'),
              inRepair: count((a) => a.opStatus === 'In Repair'),
              disposed: count((a) => a.opStatus === 'Disposed'),
              other: count((a) => !MAIN_STATUSES.includes(a.opStatus)),
            };
            const start = (this.page - 1) * this.pageSize;
            return { rows: rows.slice(start, start + this.pageSize), total: rows.length, all: all.length, summary };
          }),
        )
      : this.api
          .getAll({ ...query, status: this.applied.status || undefined, page: this.page, pageSize: this.pageSize })
          .pipe(
            map((res) => ({
              rows: res.items.map((i) => toListRow(i as AssetListApiItem)),
              total: res.totalCount,
              all: res.summary?.total ?? res.totalCount,
              summary: res.summary,
            })),
          );
    return request$.pipe(
      catchError(() => {
        this.showToast('Could not load assets. Please try again.');
        return of(null);
      }),
    );
  }

  private showPage(result: PageResult): void {
    this.loading = false;
    if (!result) return;
    this.pageRows = result.rows;
    this.totalCount = result.total;
    this.totalAssets = result.all;
    this.statusCards = this.buildStatusCards(result.summary);
    // A filter shrank the result below the current page: go to the last page that exists
    if (this.page > this.totalPages) {
      this.page = this.totalPages;
      this.refresh();
    }
  }

  // ===== Pagination =====

  get totalPages(): number {
    return Math.max(1, Math.ceil(this.totalCount / this.pageSize));
  }

  get rangeStart(): number {
    return this.totalCount ? (this.page - 1) * this.pageSize + 1 : 0;
  }

  get rangeEnd(): number {
    return Math.min(this.page * this.pageSize, this.totalCount);
  }

  /** Page numbers to render, with null standing in for an ellipsis. */
  get pageList(): (number | null)[] {
    const total = this.totalPages;
    if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1);
    if (this.page <= 4) return [1, 2, 3, 4, 5, null, total];
    if (this.page >= total - 3) return [1, null, total - 4, total - 3, total - 2, total - 1, total];
    return [1, null, this.page - 1, this.page, this.page + 1, null, total];
  }

  goToPage(p: number): void {
    if (p < 1 || p > this.totalPages || p === this.page) return;
    this.page = p;
    this.refresh();
  }

  onPageSizeChange(): void {
    this.page = 1;
    this.refresh();
  }

  // ===== Selection =====

  get allOnPageSelected(): boolean {
    return this.pageRows.length > 0 && this.pageRows.every((r) => this.selected.has(r.id));
  }

  get someOnPageSelected(): boolean {
    return !this.allOnPageSelected && this.pageRows.some((r) => this.selected.has(r.id));
  }

  toggleAllOnPage(): void {
    const selectAll = !this.allOnPageSelected;
    for (const r of this.pageRows) {
      if (selectAll) this.selected.set(r.id, r);
      else this.selected.delete(r.id);
    }
  }

  toggleRow(row: AssetRow): void {
    if (this.selected.has(row.id)) this.selected.delete(row.id);
    else this.selected.set(row.id, row);
  }

  clearSelection(): void {
    this.selected.clear();
  }

  // ===== Row actions =====

  toggleMenu(id: string, event: MouseEvent): void {
    event.stopPropagation();
    this.openMenuId = this.openMenuId === id ? null : id;
    this.columnsOpen = false;
  }

  @HostListener('document:click')
  closeMenu(): void {
    this.openMenuId = null;
    this.columnsOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.openMenuId = null;
    this.columnsOpen = false;
  }

  registerAsset(): void {
    this.router.navigateByUrl('/assets/registration');
  }

  openAssetModule(path: string, asset: AssetRow): void {
    this.openMenuId = null;
    this.router.navigate([path], { queryParams: { tag: asset.tag } });
  }

  /** Opens Asset Registration in edit mode for this asset (GET / PUT /api/asset-registrations/{id}). */
  editAsset(asset: AssetRow): void {
    this.openMenuId = null;
    this.router.navigate(['/assets/registration'], { queryParams: { id: asset.registrationId, tag: asset.tag } });
  }

  /** Registration id of the asset being deleted. */
  deletingId: string | null = null;

  /** DELETE /api/asset-registrations/{id} (soft delete), after confirmation; then reloads the list and filters. */
  deleteAsset(asset: AssetRow): void {
    this.openMenuId = null;
    if (!window.confirm(`Delete ${asset.name} (${asset.tag})? It will be removed from the asset list.`)) return;
    this.deletingId = asset.registrationId;
    this.api.delete(asset.registrationId).subscribe({
      next: () => {
        this.deletingId = null;
        this.selected.delete(asset.id);
        this.showToast(`${asset.name} deleted.`);
        this.loadFilterOptions();
        this.loadSubAssets();
        this.refresh();
      },
      error: (err) => {
        this.deletingId = null;
        this.showToast(apiErrorMessage(err, 'Could not delete the asset. Please try again.'));
      },
    });
  }

  /** Opens the asset's detail page (Overview tab) for this row. */
  viewAsset(asset: AssetRow): void {
    this.openMenuId = null;
    // id: the overview reads GET /api/asset-registrations/{id}; tag: the other detail tabs find the asset by tag
    this.router.navigate(['/assets/overview'], { queryParams: { id: asset.registrationId, tag: asset.tag } });
  }

  // ===== Sub assets (GET /api/asset-hierarchy: the items created under an asset in Asset Hierarchy) =====

  /** Children per asset tag (upper case): the hierarchy items directly under the hierarchy asset with that tag. */
  private subAssetsByTag = new Map<string, SubItem[]>();
  /** Parent asset name per child asset tag (upper case), for the "Sub asset of" note. */
  private parentByTag = new Map<string, string>();
  /** Rows whose sub assets are shown (closed by default). */
  readonly expanded = new Set<string>();
  /** Search text per expanded row. */
  subSearch: Record<string, string> = {};

  private loadSubAssets(): void {
    this.hierarchyApi.getItems().subscribe({
      next: (items) => {
        const byId = new Map(items.map((i) => [i.id, i]));
        const byTag = new Map<string, SubItem[]>();
        const parents = new Map<string, string>();
        const kindLabel = (k: string | null) => (k ? k.charAt(0).toUpperCase() + k.slice(1).toLowerCase() : 'Item');
        const isAsset = (i: AssetHierarchyItemDto) => (i.itemKind ?? '').toLowerCase() === 'asset';
        for (const child of items) {
          const parent = child.parentId ? byId.get(child.parentId) : undefined;
          const parentTag = parent && isAsset(parent) ? (parent.assetTag ?? '').trim().toUpperCase() : '';
          if (!parent || !parentTag) continue;
          byTag.set(parentTag, [
            ...(byTag.get(parentTag) ?? []),
            {
              id: child.id,
              name: child.name,
              tag: child.assetTag ?? '',
              kind: kindLabel(child.itemKind),
              type: child.assetTypeName ?? '',
              status: child.status ?? '',
              childCount: child.childCount ?? 0,
            },
          ]);
          const childTag = (child.assetTag ?? '').trim().toUpperCase();
          if (childTag && isAsset(child)) parents.set(childTag, parent.name);
        }
        byTag.forEach((list) => list.sort((x, y) => x.name.localeCompare(y.name)));
        this.subAssetsByTag = byTag;
        this.parentByTag = parents;
      },
      // the list still works without them; the dropdowns just don't appear
      error: () => {
        this.subAssetsByTag = new Map();
        this.parentByTag = new Map();
      },
    });
  }

  subAssetsOf(row: AssetRow): SubItem[] {
    return this.subAssetsByTag.get(row.tag.trim().toUpperCase()) ?? [];
  }

  /** The asset this row sits under in Asset Hierarchy, e.g. "laptop". */
  mainAssetsOf(row: AssetRow): string {
    return this.parentByTag.get(row.tag.trim().toUpperCase()) ?? '';
  }

  toggleSubAssets(row: AssetRow): void {
    if (this.expanded.has(row.id)) this.expanded.delete(row.id);
    else this.expanded.add(row.id);
  }

  /** The row's sub assets matching its search (name, tag, kind, type or status). */
  filteredSubAssets(row: AssetRow): SubItem[] {
    const subs = this.subAssetsOf(row);
    const q = (this.subSearch[row.id] ?? '').trim().toLowerCase();
    if (!q) return subs;
    return subs.filter((s) => [s.name, s.tag, s.kind, s.type, s.status].some((v) => v.toLowerCase().includes(q)));
  }

  /** Sub assets live in Asset Hierarchy: open it there. */
  openSubAsset(): void {
    this.router.navigateByUrl('/assets/hierarchy');
  }

  trackSub(_: number, sub: SubItem): string {
    return sub.id;
  }

  // ===== Locate a sub asset (same two actions as Real-Time Location › Locate asset) =====

  /** Sub asset whose tag link is being checked. */
  checkingSubId: string | null = null;
  /** Asset with no tag linked (and, from a sub asset, which one asked): shown in the "not linked" popup. */
  noTagFor: { name: string; tag: string; sub: string } | null = null;
  /** Row whose tag link is being checked from its Actions menu. */
  checkingRowId: string | null = null;

  /**
   * Bulb (blink LED / buzzer) or location (live tracking) button on a sub asset. A sub asset has no tag of its own: it
   * moves with its parent, so this locates the PARENT asset (the row it is listed under, e.g. laptop for mouse wire).
   * Checks Tag Management for a tag linked to the parent first; with one, opens Real-Time Location on the parent and
   * action, otherwise explains that the parent has no tag.
   */
  locateSub(sub: SubItem, main: AssetRow, action: 'signal' | 'live'): void {
    if (this.checkingSubId || this.checkingRowId) return;
    this.checkingSubId = sub.id;
    this.locateAsset(main, action, sub.name, () => (this.checkingSubId = null));
  }

  /** Actions menu › Blink LED / Buzzer or Live Tracking on the asset itself. */
  locateRow(a: AssetRow, action: 'signal' | 'live'): void {
    this.openMenuId = null;
    if (this.checkingSubId || this.checkingRowId) return;
    this.checkingRowId = a.id;
    this.locateAsset(a, action, '', () => (this.checkingRowId = null));
  }

  /**
   * Checks Tag Management for a tag linked to the asset; with one, opens Real-Time Location on it (bulb: the LED /
   * buzzer form, live: live tracking), otherwise shows the "No tag linked" popup.
   */
  private locateAsset(asset: AssetRow, action: 'signal' | 'live', fromSub: string, done: () => void): void {
    this.tagLinks.linkedTags().subscribe({
      next: (tags) => {
        done();
        const link =
          tags.find((t) => t.assetRegistrationId === asset.registrationId) ?? TagLinkService.findFor(tags, { tag: asset.tag, name: asset.name });
        if (!link?.assetRegistrationId) {
          this.noTagFor = { name: asset.name, tag: asset.tag, sub: fromSub };
          return;
        }
        this.router.navigate(['/tracking-iot/real-time-location'], {
          queryParams: { asset: link.assetRegistrationId, tag: link.tagId, action },
        });
      },
      error: () => {
        done();
        this.showToast('Could not check the tag link. Please try again.');
      },
    });
  }

  openTagManagement(): void {
    this.noTagFor = null;
    this.router.navigateByUrl('/tracking-iot/tag-ids');
  }

  // ===== Export / print =====

  /** Export menu source: the selected rows, or else every asset matching the search and filters (all pages). */
  exportRequest = (): ExportRequest<AssetRow> => ({
    title: 'Asset List',
    fileBase: 'asset-list',
    columns: [
      { label: 'Asset Name', key: 'name' }, { label: 'Asset Tag', key: 'tag' }, { label: 'Category', key: 'category' },
      { label: 'Subcategory', key: 'subcategory' }, { label: 'Asset Type', key: 'type' }, { label: 'Manufacturer', key: 'manufacturer' },
      { label: 'Model', key: 'model' }, { label: 'Serial Number', key: 'serialNumber' }, { label: 'Site', key: 'site' }, { label: 'Area', key: 'area' },
      { label: 'Custodian', key: 'custodian' }, { label: 'Department', key: 'department' }, { label: 'Operational Status', key: 'opStatus' },
      { label: 'Condition', key: 'condition' }, { label: 'Criticality', key: 'criticality' }, { label: 'Lifecycle Stage', key: 'lifecycle' },
      { label: 'Next Maintenance', value: (a) => a.nextMaintenance ?? '' },
      { label: 'Warranty Expiry', value: (a) => a.warrantyExpiry ?? '' },
    ],
    filters: this.selected.size
      ? { Selection: `${this.selected.size} selected asset${this.selected.size === 1 ? '' : 's'}` }
      : {
          Search: this.search.trim(), Category: this.applied.category, Type: this.applied.type, Status: this.applied.status,
          Location: this.locationOptions.find((l) => l.value === this.applied.location)?.label ?? this.applied.location,
          Department: this.applied.department, Criticality: this.applied.criticality, Manufacturer: this.applied.manufacturer,
          'Maintenance Due': this.applied.maintenanceDue, 'Lifecycle Stage': this.applied.lifecycle, Condition: this.applied.condition,
        },
    rows: () =>
      this.selected.size
        ? [...this.selected.values()]
        : this.api
            .getAllMatching({ ...this.baseQuery(), status: this.applied.status && this.applied.status !== 'Other' ? this.applied.status : undefined })
            .pipe(
              map((items) =>
                items
                  .map((i) => toListRow(i as AssetListApiItem))
                  .filter((a) => this.matchesStatus(a, this.applied.status) && this.matchesMaintenanceDue(a, this.applied.maintenanceDue)),
              ),
            ),
  });

  print(): void {
    window.print();
  }

  // ===== Display helpers =====

  initials(name: string): string {
    return name
      .split(/\s+/)
      .slice(0, 2)
      .map((p) => p[0]?.toUpperCase() ?? '')
      .join('');
  }

  avatarColor(name: string): string {
    let h = 0;
    for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    return AVATAR_COLORS[h % AVATAR_COLORS.length];
  }

  private slug(v: string): string {
    return v.toLowerCase().replace(/\s+/g, '-');
  }

  statusClass(status: string): string {
    return 'status--' + this.slug(status);
  }

  criticalityClass(c: string): string {
    return 'crit--' + c.toLowerCase();
  }

  conditionClass(c: string): string {
    return 'cond--' + this.slug(c);
  }

  lifecycleClass(c: string): string {
    return 'life--' + this.slug(c);
  }

  trackingClass(c: string): string {
    return 'trk--' + this.slug(c);
  }

  verificationClass(c: string): string {
    return 'ver--' + this.slug(c);
  }

  healthClass(score: number | null): string {
    if (score === null) return 'hs--na';
    if (score >= 80) return 'hs--good';
    if (score >= 50) return 'hs--fair';
    return 'hs--poor';
  }

  sourceLabel(code: DataSource): string {
    return DATA_SOURCES.find((s) => s.code === code)?.label ?? code;
  }

  /** "4 min ago", "3 h ago", "2 d ago". */
  seenAgo(mins: number): string {
    if (mins < 60) return `${mins} min ago`;
    if (mins < 1440) return `${Math.round(mins / 60)} h ago`;
    return `${Math.round(mins / 1440)} d ago`;
  }

  seenAt(mins: number): Date {
    return new Date(Date.now() - mins * 60_000);
  }

  daysUntil(iso: string): number {
    const [y, m, d] = iso.split('-').map(Number);
    return Math.round((new Date(y, m - 1, d).getTime() - TODAY.getTime()) / 86_400_000);
  }

  isPast(iso: string | null): boolean {
    return !!iso && this.daysUntil(iso) < 0;
  }

  isWithin(iso: string | null, days: number): boolean {
    if (!iso) return false;
    const d = this.daysUntil(iso);
    return d >= 0 && d <= days;
  }

  isOverdue(asset: AssetRow): boolean {
    return this.isPast(asset.nextMaintenance);
  }

  isDueSoon(asset: AssetRow): boolean {
    return this.isWithin(asset.nextMaintenance, 14);
  }

  trackById(_: number, row: AssetRow): string {
    return row.id;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
