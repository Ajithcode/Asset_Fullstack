import { Component, ElementRef, HostListener, ViewChild, effect, inject, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ArrowUpDown,
  Box,
  Building2,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronUp,
  Download,
  Ellipsis,
  Grid3x3,
  Layers,
  ListFilter,
  LucideAngularModule,
  LucideIconData,
  MapPin,
  Network,
  Package,
  Search,
  ShieldCheck,
  Truck,
  Users,
  Wrench
} from 'lucide-angular';
import { SiteScopeService } from 'shared-ui';
import { AdminPage } from '../shared/admin-common';
import { LOCATION_TYPES, TYPE_TONES } from './organization.data';
import { LocationType, OrgLocation, OrgTabId, RecordStatus } from './organization.model';
import { OrganizationService } from './organization.service';
import { LocationTree } from './location-tree/location-tree';
import { SummaryTabView } from './summary-tab/summary-tab';

type SortKey = 'code' | 'name' | 'type' | 'parent' | 'contact' | 'status';

/** Administration > Organization: location hierarchy plus a summary of each master for the organization. */
@Component({
  standalone: true,
  selector: 'app-admin-organization',
  imports: [FormsModule, RouterLink, LucideAngularModule, LocationTree, SummaryTabView, ExportMenu],
  templateUrl: './organization.html',
  styleUrls: ['../shared/admin-workspace.css', './organization.css']
})
export class OrganizationPage extends AdminPage {
  @ViewChild(LocationTree) tree?: LocationTree;

  readonly service = inject(OrganizationService);
  readonly icons = {
    ArrowUpDown, Building2, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, Download, Ellipsis, Grid3x3, Layers,
    ListFilter, MapPin, Network, Search
  };
  readonly tabs: { id: OrgTabId; label: string; icon: LucideIconData }[] = [
    { id: 'location', label: 'Location', icon: MapPin },
    { id: 'asset', label: 'Asset', icon: Box },
    { id: 'people', label: 'People', icon: Users },
    { id: 'vendor', label: 'Vendor', icon: Truck },
    { id: 'maintenance', label: 'Maintenance', icon: Wrench },
    { id: 'inventory', label: 'Inventory', icon: Package },
    { id: 'compliance', label: 'Compliance', icon: ShieldCheck }
  ];
  readonly types = LOCATION_TYPES;
  readonly typeTones = TYPE_TONES;
  readonly pageSizes = [10, 20, 50];
  readonly typeCards: { type: LocationType; label: string; icon: LucideIconData; tone: string }[] = [
    { type: 'Location', label: 'Locations', icon: MapPin, tone: 'purple' },
    { type: 'Building', label: 'Buildings', icon: Building2, tone: 'blue' },
    { type: 'Floor', label: 'Floors', icon: Layers, tone: 'pink' },
    { type: 'Zone', label: 'Zones', icon: Grid3x3, tone: 'green' }
  ];

  activeTab: OrgTabId = 'location';

  selectedNode: string | null = null;
  search = '';
  filterOpen = false;
  typeFilter: '' | LocationType = '';
  statusFilter: '' | RecordStatus = '';
  sortKey: SortKey | null = null;
  sortDir: 1 | -1 = 1;
  page = 0;
  pageSize = 10;
  listCollapsed = false;
  menuFor: string | null = null;

  /** Selected organization (Master Data id); `organization` (from AdminPage) holds its name for the page. */
  orgId = '';
  /** Locations are read-only here; they are managed in Master Data > Organization > Location. */

  constructor() {
    super();
    // Load failures show up as a toast
    effect(() => {
      const error = this.service.error();
      if (error) this.notify(error, 'error');
    });
    // A new header site: back to the first page; a selected node of another site gives way to the organization
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        if (this.selectedNode && !this.inSite(this.selectedNode)) this.selectedNode = null;
        this.checked.clear();
        this.page = 0;
      });
    });
  }

  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Codes of the header site's branch (its top-level locations and everything below them); null for All Sites. */
  private siteCodes(): Set<string> | null {
    if (this.siteScope.isAll()) return null;
    const tops = this.service.childrenOf(null).filter((l) => this.siteScope.matches(l.name));
    return new Set(tops.flatMap((l) => [l.code, ...this.service.descendantsOf(l.code)]));
  }

  private inSite(code: string): boolean {
    return this.siteCodes()?.has(code) ?? true;
  }

  /* ===== Tabs ===== */

  setTab(id: OrgTabId): void {
    this.activeTab = id;
    this.menuFor = null;
  }

  get summaryTab() {
    return this.service.tab(this.activeTab);
  }

  /* ===== Stats ===== */

  countOf(type: LocationType): number {
    const codes = this.siteCodes();
    return this.service.ofType(type).filter((l) => !codes || codes.has(l.code)).length;
  }

  // A stat card narrows the table to its type across the whole organization
  showType(type: LocationType): void {
    this.selectedNode = null;
    this.typeFilter = this.typeFilter === type ? '' : type;
    this.filterOpen = this.filterOpen || !!this.typeFilter;
    this.page = 0;
  }

  /* ===== Hierarchy ===== */

  get selectedLocation(): OrgLocation | undefined {
    return this.service.find(this.selectedNode);
  }

  selectNode(code: string | null): void {
    this.menuFor = null;
    this.selectedNode = code;
    this.page = 0;
  }

  /** The selected node with the branch above it and everything below it. */
  private scope(): OrgLocation[] {
    const site = this.siteCodes();
    const all = site ? this.service.all().filter((l) => site.has(l.code)) : this.service.all();
    const node = this.selectedLocation;
    if (!node) return all;
    const codes = new Set([...this.service.ancestorsOf(node.code).map((a) => a.code), node.code, ...this.service.descendantsOf(node.code)]);
    return all.filter((l) => codes.has(l.code));
  }

  /* ===== Table ===== */

  get rows(): OrgLocation[] {
    const term = this.search.trim().toLowerCase();
    const rows = this.scope().filter(
      (l) =>
        (!this.typeFilter || l.type === this.typeFilter) &&
        (!this.statusFilter || l.status === this.statusFilter) &&
        (!term || [l.code, l.name, l.type, this.parentName(l), l.contact, l.city].some((v) => v.toLowerCase().includes(term)))
    );
    const key = this.sortKey;
    if (!key) return rows;
    return [...rows].sort((a, b) => this.sortDir * this.sortValue(a, key).localeCompare(this.sortValue(b, key), undefined, { numeric: true }));
  }

  private sortValue(l: OrgLocation, key: SortKey): string {
    if (key === 'parent') return this.parentName(l);
    if (key === 'type') return String(LOCATION_TYPES.indexOf(l.type));
    return l[key];
  }

  get pageRows(): OrgLocation[] {
    return this.rows.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.rows.length / this.pageSize));
  }

  /** Up to five page buttons around the current page. */
  get pageNumbers(): number[] {
    const count = this.pageCount;
    const start = Math.max(0, Math.min(this.page - 2, count - 5));
    return Array.from({ length: Math.min(5, count) }, (_, i) => start + i);
  }

  get showingFrom(): number {
    return this.rows.length ? this.page * this.pageSize + 1 : 0;
  }

  get showingTo(): number {
    return Math.min((this.page + 1) * this.pageSize, this.rows.length);
  }

  goTo(page: number): void {
    this.page = Math.min(Math.max(0, page), this.pageCount - 1);
  }

  onFilterChange(): void {
    this.page = 0;
  }

  clearFilters(): void {
    this.search = '';
    this.typeFilter = '';
    this.statusFilter = '';
    this.page = 0;
  }

  get filterCount(): number {
    return (this.typeFilter ? 1 : 0) + (this.statusFilter ? 1 : 0);
  }

  sortBy(key: SortKey): void {
    if (this.sortKey === key) this.sortDir = this.sortDir === 1 ? -1 : 1;
    else {
      this.sortKey = key;
      this.sortDir = 1;
    }
  }

  ariaSort(key: SortKey): string {
    return this.sortKey !== key ? 'none' : this.sortDir === 1 ? 'ascending' : 'descending';
  }

  parentName(l: OrgLocation): string {
    return this.service.find(l.parent)?.name ?? '';
  }

  toggleList(): void {
    this.listCollapsed = !this.listCollapsed;
  }

  toggleFilters(): void {
    this.filterOpen = !this.filterOpen;
  }

  /* ===== Row menu ===== */

  toggleMenu(l: OrgLocation, event: Event): void {
    event.stopPropagation();
    this.menuFor = this.menuFor === l.code ? null : l.code;
  }

  toggleToolbarMenu(event: Event): void {
    event.stopPropagation();
    this.menuFor = this.menuFor === '__toolbar' ? null : '__toolbar';
  }

  @HostListener('document:click')
  closeMenu(): void {
    this.menuFor = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.menuFor = null;
    this.pendingDelete = [];
  }

  /* ===== Drawer ===== */

  edit(l: OrgLocation): void {
    this.menuFor = null;
    this.formMode = 'edit';
    this.formRecord = l;
  }

  /** New location under the selected node (or a top-level location when the organization is selected). */
  addLocation(): void {
    const node = this.selectedLocation;
    // A zone can't hold children, so a new sibling goes under the zone's floor
    const parent = node && node.type === 'Zone' ? this.service.find(node.parent) : node;
    this.openAdd(parent ? CHILD_TYPE[parent.type] ?? 'Zone' : 'Location', parent);
  }

  addChild(l: OrgLocation): void {
    this.menuFor = null;
    const type = CHILD_TYPE[l.type];
    if (type) this.openAdd(type, l);
  }

  private openAdd(type: LocationType, parent: OrgLocation | undefined): void {
    this.formMode = 'add';
    this.formRecord = {
      code: this.service.nextCode(),
      name: '',
      type,
      parent: parent && PARENT_TYPE[type] === parent.type ? parent.code : null,
      address: parent ? parent.address : '',
      // Children inherit the parent's country / city / time zone; otherwise the dropdowns start unselected
      country: parent?.country ?? '',
      city: parent?.city ?? '',
      timeZone: parent?.timeZone ?? '',
      contact: '',
      status: '' as OrgLocation['status']
    };
  }

  duplicate(l: OrgLocation): void {
    this.menuFor = null;
    this.formMode = 'add';
    this.formRecord = { ...l, code: this.service.nextCode(), name: `${l.name} (Copy)` };
  }

  closeForm(): void {
    this.formRecord = null;
  }

  onSaved(event: { record: OrgLocation; originalCode: string | null }): void {
    const { record, originalCode } = event;
    if (originalCode === null) {
      this.service.create(record).subscribe({
        next: (saved) => this.afterSave(saved, `${saved.name} (${saved.code}) added.`),
        error: (err) => this.notify(apiErrorMessage(err, `${record.name} could not be added.`))
      });
      return;
    }
    this.service.update(record, originalCode).subscribe({
      next: (saved) => {
        if (this.selectedNode === originalCode) this.selectedNode = saved.code;
        if (this.checked.delete(originalCode)) this.checked.add(saved.code);
        this.afterSave(saved, `${saved.name} updated.`);
      },
      error: (err) => this.notify(apiErrorMessage(err, `${record.name} could not be updated.`))
    });
  }

  private afterSave(record: OrgLocation, message: string): void {
    this.tree?.reveal(record.code);
    this.notify(message);
    this.formMode = 'edit';
    this.formRecord = this.service.find(record.code) ?? null;
  }

  toggleStatus(l: OrgLocation): void {
    this.menuFor = null;
    const status: RecordStatus = l.status === 'Active' ? 'Inactive' : 'Active';
    this.service.update({ ...l, status }, l.code).subscribe({
      next: (saved) => {
        if (this.formRecord?.code === l.code && this.formMode === 'edit') this.formRecord = this.service.find(saved.code) ?? null;
        this.notify(`${saved.name} is now ${status.toLowerCase()}.`);
      },
      error: (err) => this.notify(apiErrorMessage(err, `${l.name} could not be updated.`))
    });
  }

  /* ===== Delete ===== */

  askDelete(l: OrgLocation): void {
    this.menuFor = null;
    this.confirmDelete([l]);
  }

  deleteChecked(): void {
    this.confirmDelete(this.service.all().filter((l) => this.checked.has(l.code)));
  }

  /** Nodes that still have children outside the selection can't go. */
  private confirmDelete(list: OrgLocation[]): void {
    const codes = new Set(list.map((l) => l.code));
    const blocked = list.find((l) => this.service.childrenOf(l.code).some((c) => !codes.has(c.code)));
    if (blocked) {
      this.notify(`${blocked.name} still has child locations. Move or delete them first.`);
      return;
    }
    this.pendingDelete = list;
  }

  get deleteMessage(): string {
    const list = this.pendingDelete;
    return list.length === 1
      ? `${list[0].name} (${list[0].code}) will be removed from the hierarchy. This can't be undone.`
      : `${list.length} locations will be removed from the hierarchy. This can't be undone.`;
  }

  cancelDelete(): void {
    this.pendingDelete = [];
  }

  doDelete(): void {
    const codes = this.pendingDelete.map((l) => l.code);
    const label = codes.length === 1 ? this.pendingDelete[0].name : `${codes.length} locations`;
    this.pendingDelete = [];
    // Clears whatever the server already removed, also when a later delete in the batch fails
    const tidy = () => {
      for (const c of codes) {
        if (this.service.find(c)) continue;
        this.checked.delete(c);
        if (this.selectedNode === c) this.selectedNode = null;
        if (this.formRecord && this.formMode === 'edit' && this.formRecord.code === c) this.formRecord = null;
      }
      this.goTo(this.page);
    };
    this.service.remove(codes).subscribe({
      next: () => {
        tidy();
        this.notify(`${label} deleted.`);
      },
      error: (err) => {
        tidy();
        this.notify(apiErrorMessage(err, `${label} could not be deleted.`));
      }
    });
  }

  /* ===== Import / Export ===== */

  /** Export menu (CSV / PDF): every location in the selected branch matching search, type and status, in table order. */
  readonly exportRequest = (): ExportRequest<OrgLocation> => ({
    title: 'Organization Locations',
    fileBase: 'locations',
    columns: [
      { label: 'Location Code', key: 'code' }, { label: 'Location Name', key: 'name' }, { label: 'Type', key: 'type' },
      { label: 'Parent Code', value: (l) => l.parent ?? '' }, { label: 'Address', key: 'address' }, { label: 'Country', key: 'country' },
      { label: 'City', key: 'city' }, { label: 'Time Zone', key: 'timeZone' }, { label: 'Manager', key: 'contact' }, { label: 'Status', key: 'status' }
    ],
    filters: { Search: this.search, Type: this.typeFilter, Status: this.statusFilter, Branch: this.selectedNode },
    rows: () => this.rows
  });
}
