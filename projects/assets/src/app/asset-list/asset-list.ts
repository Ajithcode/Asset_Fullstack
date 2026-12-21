import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  AirVent,
  Archive,
  ArchiveRestore,
  BatteryCharging,
  Box,
  CalendarDays,
  Cctv,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronUp,
  ChevronsUpDown,
  Cog,
  Columns3,
  Copy,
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
import { ASSET_RECORDS, Criticality, SiteScopeService, TODAY, toIsoDate } from 'shared-ui';
import { HierarchySubItem, hierarchySubAssets } from '../asset-hierarchy/asset-hierarchy.data';
import { RegistrationDraft, deleteDraft as removeDraft, listDrafts } from '../asset-registration/registration-drafts';
import { TagLinkService } from '../services/tag-link.service';
import {
  ARCHIVED,
  AssetListRow,
  CONDITIONS,
  DATA_SOURCES,
  DataSource,
  LIFECYCLE_STAGES,
  LOCAL_ROWS,
  OPERATIONAL_STATUSES,
  TRACKING_STATUSES,
  VERIFICATION_STATUSES,
  fillSerial,
  splitTag,
  toListRow,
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
  tracking: string;
  verification: string;
}

interface StatusCard {
  label: string;
  /** Filter the card applies: operational status, or lifecycle stage for Disposed. */
  field: 'status' | 'lifecycle';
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

function uniqueSorted(values: string[]): string[] {
  return [...new Set(values)].sort((a, b) => a.localeCompare(b));
}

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
  tracking: '',
  verification: '',
};

const CRITICALITY_RANK: Record<Criticality, number> = { Critical: 0, High: 1, Medium: 2, Low: 3 };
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
  { key: 'opStatus', label: 'Operational Status', source: 'FE', hint: 'Active, Standby, Under Maintenance, In Repair or Out of Service, from Status & Condition. Disposed is a lifecycle stage, not a status.' },
  { key: 'condition', label: 'Condition', source: 'FE', hint: 'Physical condition, from the Condition Service.' },
  { key: 'criticality', label: 'Criticality', source: 'BE', hint: 'From Asset Criticality assessment.' },
  { key: 'lastKnown', label: 'Last Known Location', source: 'FD', hint: 'Observed physical location from the Location Engine (Tracking & IoT). Offline trackers show the last known position.' },
  { key: 'lastSeen', label: 'Last Seen', source: 'FD', hint: 'Time of the last tracker read (RFID / BLE / GPS).' },
  { key: 'health', label: 'Health Score', source: 'BE', hint: '0–100 from the Health Calculation Engine, or Not Assessed.' },
  { key: 'tracking', label: 'Tracking Status', source: 'FD', hint: 'Online, Offline, Stale or Not Tracked, from Tracking & IoT. A tracker going offline changes only this, never the operational status.' },
  { key: 'nextMaintenance', label: 'Next Maintenance', source: 'BE', hint: 'Read-only, from Maintenance.' },
  { key: 'nextInspection', label: 'Next Inspection', source: 'BE', hint: 'Read-only, from Inspection.' },
  { key: 'warranty', label: 'Warranty Expiry', source: 'LM', hint: 'Standard field, from Warranty & Contracts.' },
  { key: 'lifecycle', label: 'Lifecycle Stage', source: 'BE', hint: 'Procured, Installed, In Service, Retired or Disposed, from Asset Lifecycle / Asset Disposal.' },
  { key: 'workOrders', label: 'Open Work Orders', source: 'BE', hint: 'Count of open work orders, read-only from Maintenance.' },
  { key: 'verification', label: 'Verification Status', source: 'BE', hint: 'Verified, Unverified, Missing or Discrepancy, from Audit & Verification.' },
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
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './asset-list.html',
  styleUrls: ['./asset-list.css', './asset-list-drafts.css', './asset-list-ext.css'],
})
export class AssetList implements OnDestroy {
  readonly icons = {
    Archive, ArchiveRestore, Box, CalendarDays, Check, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, ChevronsUpDown,
    Columns3, Copy, Download, EllipsisVertical, Eye, Funnel, GitBranch, History, Inbox, Info, LayoutGrid, Lightbulb, List,
    LocateFixed, Pencil, Plus, Printer, RotateCcw, Save, Search, Trash2, UserRound, WifiOff, Wrench, X,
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
  };

  readonly columns = COLUMNS;
  readonly dataSources = DATA_SOURCES;
  readonly viewPresets = VIEW_PRESETS;

  /** Register records plus the consolidated values from other modules; archived and cloned rows included. */
  readonly rows: AssetRow[] = [...ASSET_RECORDS.map((r) => toListRow(r, ARCHIVED)), ...LOCAL_ROWS];

  /** Site chosen in the header: the list, status counts and export show only its assets. */
  private readonly siteScope = inject(SiteScopeService);

  /** Register (not archived) assets in the selected site: the base of every KPI. */
  get siteAssets(): AssetRow[] {
    return this.siteScope.filter(this.rows, (a) => a.site).filter((a) => !a.archived);
  }

  get archivedAssets(): AssetRow[] {
    return this.siteScope.filter(this.rows, (a) => a.site).filter((a) => a.archived);
  }

  readonly categoryOptions = uniqueSorted(this.rows.map((a) => a.categoryGroup));
  readonly statusOptions = OPERATIONAL_STATUSES;
  readonly lifecycleOptions = LIFECYCLE_STAGES;
  readonly conditionOptions = CONDITIONS;
  readonly trackingOptions = TRACKING_STATUSES;
  readonly verificationOptions = VERIFICATION_STATUSES;
  readonly locationOptions = uniqueSorted(this.rows.map((a) => a.site));
  readonly departmentOptions = uniqueSorted(this.rows.map((a) => a.department));
  readonly custodianOptions = uniqueSorted(this.rows.map((a) => a.custodian));
  readonly criticalityOptions: Criticality[] = ['Critical', 'High', 'Medium', 'Low'];
  readonly manufacturerOptions = uniqueSorted(this.rows.map((a) => a.manufacturer));
  readonly pageSizeOptions = [10, 25, 50, 100];

  search = '';
  /** Values bound to the filter controls; they take effect on "Apply Filters". */
  draft: Filters = { ...EMPTY_FILTERS };
  applied: Filters = { ...EMPTY_FILTERS };
  showMoreFilters = false;

  sortKey: SortKey | null = null;
  sortDir: 'asc' | 'desc' = 'asc';

  view: 'list' | 'grid' = 'list';
  /** Register (default) or the Archived view. */
  recordView: 'register' | 'archived' = 'register';
  page = 1;
  pageSize = 10;

  selected = new Set<number>();
  openMenuId: number | null = null;

  statusCards: StatusCard[] = [];
  filtered: AssetRow[] = [];
  pageRows: AssetRow[] = [];

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  private readonly tagLinks = inject(TagLinkService);

  constructor(private readonly router: Router) {
    this.loadSavedView();
    this.statusCards = this.buildStatusCards();
    this.loadDrafts();
    this.loadSubAssets();
    this.refresh();
    // Header site changed: recount and refilter
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        this.statusCards = this.buildStatusCards();
        this.page = 1;
        this.refresh();
      });
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Drafts (Save as Draft in Register Asset; kept in memory for the session) =====

  drafts: RegistrationDraft[] = [];
  draftsOpen = false;
  deletingDraftId: string | null = null;

  private loadDrafts(): void {
    this.drafts = listDrafts();
  }

  toggleDrafts(): void {
    this.draftsOpen = !this.draftsOpen;
    if (this.draftsOpen) this.loadDrafts();
  }

  /** Opens the registration wizard on this draft (/assets/registration?draft=AR000021). */
  continueDraft(draft: RegistrationDraft): void {
    this.router.navigate(['/assets/registration'], { queryParams: { draft: draft.assetRegistrationId } });
  }

  deleteDraft(draft: RegistrationDraft): void {
    const name = draft.basicInformation?.assetName || draft.assetRegistrationId;
    if (!confirm(`Delete draft ${draft.assetRegistrationId} (${name})? This cannot be undone.`)) return;
    removeDraft(draft.assetRegistrationId);
    this.loadDrafts();
  }

  // ===== Columns & saved views =====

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
    this.sortKey = view.sortKey ?? null;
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
    const source = this.draft.category ? this.rows.filter((a) => a.categoryGroup === this.draft.category) : this.rows;
    return uniqueSorted(source.map((a) => a.type));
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
    return [f.maintenanceDue, f.lifecycle, f.condition, f.tracking, f.verification].filter((v) => v !== '').length;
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

  onSearchChange(): void {
    this.page = 1;
    this.refresh();
  }

  clearSearch(): void {
    this.search = '';
    this.onSearchChange();
  }

  isCardActive(card: StatusCard): boolean {
    return card.field === 'status'
      ? this.applied.status === card.value && !this.applied.lifecycle
      : this.applied.lifecycle === card.value && !this.applied.status;
  }

  /** KPI cards act as a quick filter; clicking the active card clears it. */
  filterByStatusCard(card: StatusCard): void {
    const off = this.isCardActive(card);
    const status = !off && card.field === 'status' ? card.value : '';
    const lifecycle = !off && card.field === 'lifecycle' ? card.value : '';
    this.draft = { ...this.draft, status, lifecycle };
    this.applied = { ...this.applied, status, lifecycle };
    this.recordView = 'register';
    this.page = 1;
    this.refresh();
  }

  private matchesStatus(asset: AssetRow, status: string): boolean {
    if (!status) return true;
    if (status === 'Other') return (asset.opStatus === 'Standby' || asset.opStatus === 'Out of Service') && asset.lifecycle !== 'Disposed';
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

  /**
   * KPI counting rules (review §11): Total Assets = register parent assets in the selected site, all lifecycle
   * stages, excluding drafts, archived records and sub assets. Disposed counts the lifecycle stage; the status cards
   * count only assets that are not disposed, so Active + Under Maintenance + In Repair + Other + Disposed = Total.
   */
  private buildStatusCards(): StatusCard[] {
    const base = this.siteAssets;
    const live = base.filter((a) => a.lifecycle !== 'Disposed');
    const count = (fn: (a: AssetRow) => boolean) => live.filter(fn).length;
    return [
      { label: 'Active', field: 'status', value: 'Active', dot: '#22a95b', count: count((a) => a.opStatus === 'Active'),
        hint: 'Operational Status = Active and not disposed. Includes assets checked out to a person (custody is tracked separately).' },
      { label: 'Under Maintenance', field: 'status', value: 'Under Maintenance', dot: '#f59e0b', count: count((a) => a.opStatus === 'Under Maintenance'),
        hint: 'Operational Status = Under Maintenance (planned / preventive work in Maintenance).' },
      { label: 'In Repair', field: 'status', value: 'In Repair', dot: '#e11d48', count: count((a) => a.opStatus === 'In Repair'),
        hint: 'Operational Status = In Repair (corrective work in progress).' },
      { label: 'Other', field: 'status', value: 'Other', dot: '#4f2bd8', count: count((a) => a.opStatus === 'Standby' || a.opStatus === 'Out of Service'),
        hint: 'Operational Status = Standby or Out of Service, not disposed.' },
      { label: 'Disposed', field: 'lifecycle', value: 'Disposed', dot: '#94a3b8', count: base.filter((a) => a.lifecycle === 'Disposed').length,
        hint: 'Lifecycle Stage = Disposed (from Asset Disposal). Disposed is a lifecycle stage, not an operational status.' },
    ];
  }

  get reconciles(): boolean {
    return this.statusCards.reduce((s, c) => s + c.count, 0) === this.siteAssets.length;
  }

  // ===== Sorting =====

  sortBy(key: SortKey): void {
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
    this.refresh();
  }

  sortIcon(key: SortKey) {
    if (this.sortKey !== key) return this.icons.ChevronsUpDown;
    return this.sortDir === 'asc' ? this.icons.ChevronUp : this.icons.ChevronDown;
  }

  private sortValue(a: AssetRow, key: SortKey): string | number {
    switch (key) {
      case 'location':
        return `${a.site} ${a.area}`;
      case 'category':
        return `${a.categoryGroup} ${a.subcategory}`;
      case 'criticality':
        return CRITICALITY_RANK[a.criticality];
      case 'opStatus':
        return OPERATIONAL_STATUSES.indexOf(a.opStatus);
      case 'condition':
        return CONDITIONS.indexOf(a.condition);
      case 'lifecycle':
        return LIFECYCLE_STAGES.indexOf(a.lifecycle);
      case 'tracking':
        return TRACKING_STATUSES.indexOf(a.tracking);
      case 'verification':
        return VERIFICATION_STATUSES.indexOf(a.verification);
      case 'health':
        return a.healthScore ?? -1;
      case 'workOrders':
        return a.openWorkOrders;
      case 'lastSeen':
        return a.lastSeenMins ?? Number.MAX_SAFE_INTEGER;
      case 'lastKnown':
        return a.lastKnownLocation ?? '~';
      // Missing dates sort last in ascending order.
      case 'nextMaintenance':
        return a.nextMaintenance ?? '9999-12-31';
      case 'nextInspection':
        return a.nextInspection ?? '9999-12-31';
      case 'warranty':
        return a.warrantyExpiry ?? '9999-12-31';
      default:
        return a[key];
    }
  }

  // ===== Derived rows =====

  private refresh(): void {
    const q = this.search.trim().toLowerCase();
    const f = this.applied;
    const base = this.recordView === 'archived' ? this.archivedAssets : this.siteAssets;

    let rows = base.filter(
      (a) =>
        (!q ||
          [a.name, a.tag, a.categoryGroup, a.subcategory, a.type, a.site, a.area, a.custodian, a.manufacturer, a.model, a.serialNumber ?? ''].some((v) =>
            v.toLowerCase().includes(q),
          )) &&
        (!f.category || a.categoryGroup === f.category) &&
        (!f.type || a.type === f.type) &&
        this.matchesStatus(a, f.status) &&
        (!f.location || a.site === f.location) &&
        (!f.department || a.department === f.department) &&
        (!f.custodian || a.custodian === f.custodian) &&
        (!f.criticality || a.criticality === f.criticality) &&
        (!f.manufacturer || a.manufacturer === f.manufacturer) &&
        (!f.lifecycle || a.lifecycle === f.lifecycle) &&
        (!f.condition || a.condition === f.condition) &&
        (!f.tracking || a.tracking === f.tracking) &&
        (!f.verification || a.verification === f.verification) &&
        this.matchesMaintenanceDue(a, f.maintenanceDue),
    );

    if (this.sortKey) {
      const key = this.sortKey;
      const dir = this.sortDir === 'asc' ? 1 : -1;
      rows = [...rows].sort((x, y) => {
        const vx = this.sortValue(x, key);
        const vy = this.sortValue(y, key);
        const cmp = typeof vx === 'number' && typeof vy === 'number' ? vx - vy : String(vx).localeCompare(String(vy));
        return cmp * dir;
      });
    }

    this.filtered = rows;
    this.page = Math.min(this.page, this.totalPages);
    const start = (this.page - 1) * this.pageSize;
    this.pageRows = rows.slice(start, start + this.pageSize);
  }

  setRecordView(view: 'register' | 'archived'): void {
    if (this.recordView === view) return;
    this.recordView = view;
    this.selected.clear();
    this.page = 1;
    this.refresh();
  }

  // ===== Pagination =====

  get totalPages(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get rangeStart(): number {
    return this.filtered.length ? (this.page - 1) * this.pageSize + 1 : 0;
  }

  get rangeEnd(): number {
    return Math.min(this.page * this.pageSize, this.filtered.length);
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
      if (selectAll) this.selected.add(r.id);
      else this.selected.delete(r.id);
    }
  }

  toggleRow(id: number): void {
    if (this.selected.has(id)) this.selected.delete(id);
    else this.selected.add(id);
  }

  clearSelection(): void {
    this.selected.clear();
  }

  private get selectedRows(): AssetRow[] {
    return this.filtered.filter((a) => this.selected.has(a.id));
  }

  // ===== Row actions =====

  toggleMenu(id: number, event: MouseEvent): void {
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

  /** Opens the Asset 360° view (Overview tab) for this row. */
  viewAsset(asset: AssetRow): void {
    this.openMenuId = null;
    this.router.navigate(['/assets/overview'], { queryParams: { tag: asset.tag } });
  }

  /** Opens Asset Registration for this asset. */
  editAsset(asset: AssetRow): void {
    this.openAssetModule('/assets/registration', asset);
  }

  // ===== Archive / Restore (never delete) =====

  archiveTargets: AssetRow[] = [];
  archiveReason = '';

  openArchive(rows: AssetRow[]): void {
    this.openMenuId = null;
    if (!rows.length) return;
    this.archiveTargets = rows;
    this.archiveReason = '';
  }

  archiveSelected(): void {
    this.openArchive(this.selectedRows);
  }

  confirmArchive(): void {
    const reason = this.archiveReason.trim() || 'Archived from Asset List';
    for (const a of this.archiveTargets) {
      a.archived = true;
      a.archivedReason = reason;
      ARCHIVED.set(a.tag, reason);
      this.selected.delete(a.id);
      this.expanded.delete(a.id);
    }
    const n = this.archiveTargets.length;
    this.archiveTargets = [];
    this.statusCards = this.buildStatusCards();
    this.refresh();
    this.showToast(`${n} asset${n === 1 ? '' : 's'} archived. History kept; restore any time from Archived.`);
  }

  restore(rows: AssetRow[]): void {
    this.openMenuId = null;
    for (const a of rows) {
      a.archived = false;
      a.archivedReason = undefined;
      ARCHIVED.delete(a.tag);
      this.selected.delete(a.id);
    }
    this.statusCards = this.buildStatusCards();
    this.refresh();
    this.showToast(`${rows.length} asset${rows.length === 1 ? '' : 's'} restored to the register.`);
  }

  restoreSelected(): void {
    this.restore(this.selectedRows);
  }

  // ===== Clone Asset (copy as template) =====

  cloneSource: AssetRow | null = null;
  clone = {
    copies: 1,
    name: '',
    serialPattern: '',
    serialStart: 1,
    copyLocation: false,
    copyCustodian: false,
    copyDocuments: true,
    copyTemplates: true,
  };

  readonly cloneCopied = [
    'Asset name, category, subcategory and asset type',
    'Manufacturer, model and technical specifications',
    'Criticality, department and custom field values',
  ];
  readonly cloneNotCopied = [
    'Status, condition, location and lifecycle history',
    'RFID / BLE / QR tag and IoT device associations',
    'Maintenance records, work orders and inspection results',
    'Assignment and custody history',
    'Health score, verification and audit results',
  ];

  openClone(asset: AssetRow): void {
    this.openMenuId = null;
    this.cloneSource = asset;
    this.clone = {
      copies: 1,
      name: asset.name,
      serialPattern: `${asset.model.replace(/\s+/g, '').toUpperCase()}-####`,
      serialStart: 1,
      copyLocation: false,
      copyCustodian: false,
      copyDocuments: true,
      copyTemplates: true,
    };
  }

  get cloneCopies(): number {
    const n = Math.floor(Number(this.clone.copies));
    return Number.isFinite(n) ? n : 0;
  }

  get cloneError(): string {
    if (this.cloneCopies < 1 || this.cloneCopies > 500) return 'Number of copies must be between 1 and 500.';
    if (!this.clone.name.trim()) return 'Enter a name for the new assets.';
    if (!this.clone.serialPattern.includes('#')) return 'The serial number pattern needs # for the running number.';
    return '';
  }

  /** New asset tags continue after the highest tag with the same prefix. */
  private cloneTags(source: AssetRow, count: number): string[] {
    const { prefix, width } = splitTag(source.tag);
    const max = Math.max(0, ...this.rows.map((r) => splitTag(r.tag)).filter((t) => t.prefix === prefix).map((t) => t.num));
    return Array.from({ length: count }, (_, i) => prefix + String(max + 1 + i).padStart(width, '0'));
  }

  /** First three and the last new tag / serial pair. */
  get clonePreview(): { tag: string; serial: string; gap: boolean }[] {
    const source = this.cloneSource;
    const n = this.cloneCopies;
    if (!source || n < 1 || n > 500) return [];
    const tags = this.cloneTags(source, n);
    const start = Math.max(0, Math.floor(Number(this.clone.serialStart)) || 0);
    const pick = n <= 4 ? tags.map((_, i) => i) : [0, 1, 2, n - 1];
    return pick.map((i, k) => ({ tag: tags[i], serial: fillSerial(this.clone.serialPattern, start + i), gap: n > 4 && k === 3 }));
  }

  createClones(): void {
    const source = this.cloneSource;
    if (!source || this.cloneError) return;
    const n = this.cloneCopies;
    const tags = this.cloneTags(source, n);
    const start = Math.max(0, Math.floor(Number(this.clone.serialStart)) || 0);
    let nextId = Math.max(10000, ...this.rows.map((r) => r.id)) + 1;
    const created: AssetRow[] = tags.map((tag, i): AssetRow => ({
      ...source,
      id: nextId++,
      tag,
      name: this.clone.name.trim(),
      serialNumber: fillSerial(this.clone.serialPattern, start + i),
      area: this.clone.copyLocation ? source.area : 'Not assigned',
      custodian: this.clone.copyCustodian ? source.custodian : 'Unassigned',
      status: 'In Storage',
      opStatus: 'Standby',
      lifecycle: 'Procured',
      condition: 'Excellent',
      healthScore: null,
      tracking: 'Not Tracked',
      lastKnownLocation: null,
      lastSeenMins: null,
      nextMaintenance: null,
      nextInspection: null,
      warrantyExpiry: null,
      openWorkOrders: 0,
      verification: 'Unverified',
      archived: false,
      archivedReason: undefined,
      clonedFrom: source.tag,
    }));
    LOCAL_ROWS.push(...created);
    this.rows.push(...created);
    this.cloneSource = null;
    this.statusCards = this.buildStatusCards();
    this.refresh();
    this.showToast(n === 1 ? `${tags[0]} created from ${source.tag}.` : `${n} assets created from ${source.tag} (${tags[0]} – ${tags[n - 1]}).`);
  }

  // ===== Sub assets (the items under an asset in Asset Hierarchy) =====

  /** Children per asset tag (upper case): the hierarchy items directly under the hierarchy asset with that tag. */
  private subAssetsByTag = new Map<string, HierarchySubItem[]>();
  /** Parent asset name per child asset tag (upper case), for the "Sub asset of" note. */
  private parentByTag = new Map<string, string>();
  /** Rows whose sub assets are shown (closed by default). */
  readonly expanded = new Set<number>();
  /** Search text per expanded row. */
  subSearch: Record<number, string> = {};

  private loadSubAssets(): void {
    const { byTag, parentByTag } = hierarchySubAssets();
    this.subAssetsByTag = byTag;
    this.parentByTag = parentByTag;
  }

  subAssetsOf(row: AssetRow): HierarchySubItem[] {
    return this.subAssetsByTag.get(row.tag.trim().toUpperCase()) ?? [];
  }

  /** The asset this row sits under in Asset Hierarchy. */
  mainAssetsOf(row: AssetRow): string {
    return this.parentByTag.get(row.tag.trim().toUpperCase()) ?? '';
  }

  toggleSubAssets(row: AssetRow): void {
    if (this.expanded.has(row.id)) this.expanded.delete(row.id);
    else this.expanded.add(row.id);
  }

  /** The row's sub assets matching its search (name, tag, kind, type or status). */
  filteredSubAssets(row: AssetRow): HierarchySubItem[] {
    const subs = this.subAssetsOf(row);
    const q = (this.subSearch[row.id] ?? '').trim().toLowerCase();
    if (!q) return subs;
    return subs.filter((s) => [s.name, s.tag, s.kind, s.type, s.status].some((v) => v.toLowerCase().includes(q)));
  }

  trackSub(_: number, sub: HierarchySubItem): string {
    return sub.id;
  }

  // ===== Locate a sub asset: opens Tracking & IoT › Real-Time Location on it =====

  /** Sub asset whose tag link is being checked. */
  checkingSubId: string | null = null;
  /** Sub asset with no tag linked: shown in the "not linked" popup. */
  noTagFor: HierarchySubItem | null = null;

  /**
   * Sub asset row or locate button (zoom in on it) and bulb button (blink its tag's LED and sound its buzzer): checks
   * Tag Management for a tag linked to the asset first, then opens Real-Time Location, which does the action on the
   * map. Without a tag, a popup explains it can't be located.
   */
  locateSub(sub: HierarchySubItem, parent: AssetRow, action: 'zoom' | 'signal'): void {
    if (this.checkingSubId) return;
    this.checkingSubId = sub.id;
    this.tagLinks.linkedTags().subscribe((tags) => {
      this.checkingSubId = null;
      const link = TagLinkService.findFor(tags, sub);
      if (!link?.assetRegistrationId) {
        this.noTagFor = sub;
        return;
      }
      this.router.navigate(['/tracking-iot/real-time-location'], {
        queryParams: { asset: sub.tag || sub.name, name: sub.name, tag: link.tagId, parent: parent.name, action },
      });
    });
  }

  openTagManagement(): void {
    this.noTagFor = null;
    this.router.navigateByUrl('/tracking-iot/tag-ids');
  }

  // ===== Sub assets (GET /api/asset-hierarchy: the items created under an asset in Asset Hierarchy) =====

  exportCsv(): void {
    const rows = this.selected.size ? this.selectedRows : this.filtered;
    const header = [
      'Asset Name', 'Asset Tag', 'Category', 'Subcategory', 'Asset Type', 'Manufacturer', 'Model', 'Site', 'Area', 'Custodian',
      'Department', 'Operational Status', 'Condition', 'Criticality', 'Last Known Location', 'Last Seen', 'Health Score',
      'Tracking Status', 'Next Maintenance', 'Next Inspection', 'Warranty Expiry', 'Lifecycle Stage', 'Open Work Orders',
      'Verification Status', 'Archived',
    ];
    const escape = (v: string) => (/[",\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v);
    const lines = [
      header,
      ...rows.map((a) => [
        a.name, a.tag, a.categoryGroup, a.subcategory, a.type, a.manufacturer, a.model, a.site, a.area, a.custodian,
        a.department, a.opStatus, a.condition, a.criticality, a.lastKnownLocation ?? '', a.lastSeenMins === null ? '' : this.seenAgo(a.lastSeenMins),
        a.healthScore === null ? 'Not Assessed' : String(a.healthScore), a.tracking, a.nextMaintenance ?? '', a.nextInspection ?? '',
        a.warrantyExpiry ?? '', a.lifecycle, String(a.openWorkOrders), a.verification, a.archived ? 'Yes' : 'No',
      ]),
    ].map((cols) => cols.map(escape).join(','));

    const blob = new Blob([lines.join('\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `asset-list-${toIsoDate(new Date())}.csv`;
    link.click();
    URL.revokeObjectURL(url);
    this.showToast(`Exported ${rows.length} asset${rows.length === 1 ? '' : 's'}.`);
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
      { label: 'Asset Name', key: 'name' }, { label: 'Asset Tag', key: 'tag' }, { label: 'Category', key: 'category' }, { label: 'Type', key: 'type' },
      { label: 'Site', key: 'site' }, { label: 'Area', key: 'area' }, { label: 'Custodian', key: 'custodian' }, { label: 'Department', key: 'department' },
      { label: 'Status', key: 'status' }, { label: 'Criticality', key: 'criticality' }, { label: 'Manufacturer', key: 'manufacturer' },
      { label: 'Next Maintenance', value: (a) => a.nextMaintenance ?? '' },
    ],
    filters: this.selected.size
      ? { Selection: `${this.selected.size} selected asset${this.selected.size === 1 ? '' : 's'}` }
      : { Search: this.search.trim(), Category: this.applied.category, Type: this.applied.type, Status: this.applied.status, Location: this.applied.location, Department: this.applied.department, Criticality: this.applied.criticality, Manufacturer: this.applied.manufacturer, 'Maintenance Due': this.applied.maintenanceDue },
    rows: () =>
      this.selected.size
        ? [...this.selected.values()]
        : this.api
            .getAllMatching({ ...this.baseQuery(), status: this.applied.status && this.applied.status !== 'Other' ? this.applied.status : undefined })
            .pipe(map((items) => items.map(toRow).filter((a) => this.matchesStatus(a, this.applied.status) && this.matchesMaintenanceDue(a, this.applied.maintenanceDue)))),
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

  criticalityClass(c: Criticality): string {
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

  trackById(_: number, row: AssetRow): number {
    return row.id;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
