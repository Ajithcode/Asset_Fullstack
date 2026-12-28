import { Component, HostListener, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  BatteryCharging,
  BellRing,
  Boxes,
  Building,
  Building2,
  Check,
  ChevronDown,
  ChevronRight,
  ChevronsDownUp,
  ChevronsUpDown,
  CircuitBoard,
  Cog,
  Download,
  Droplets,
  Ellipsis,
  EllipsisVertical,
  Eye,
  Factory,
  Fan,
  Flame,
  Folder,
  FolderOpen,
  FolderPlus,
  Forklift,
  Gauge,
  History,
  Inbox,
  Info,
  Layers,
  Link2,
  Lock,
  MapPin,
  MoveRight,
  Network,
  Package,
  PackagePlus,
  Plus,
  Search,
  Server,
  SolarPanel,
  SquarePen,
  ToggleRight,
  Trash2,
  TriangleAlert,
  Users,
  Warehouse,
  Workflow,
  X,
  Zap,
} from 'lucide-angular';
import { Observable, forkJoin, map, of, switchMap } from 'rxjs';
import { apiErrorMessage } from '../services/asset-api';
import { AssetRegistrationListItem, AssetRegistrationService } from '../services/asset-registration/asset-registration';
import {
  AssetHierarchyItemDto,
  AssetHierarchyService,
  AssetHierarchyTreeNodeDto,
  HierarchyItemInput,
  HierarchyModelOption,
  HierarchyTypeOption,
  toInput,
} from './asset-hierarchy.service';
import { ExportMenu, ExportRequest, pushToast } from 'shared-ui';
import {
  DATA_SOURCES,
  DataSource,
  HIERARCHY_VIEW_TABS,
  HierarchyChange,
  HierarchyView,
  HierarchyViewTab,
  ViewNode,
  buildFunctionalTree,
  buildLocationTree,
  buildOrgTree,
} from './hierarchy-views.data';

/** Grouping levels plus the assets themselves. Assets can also parent other assets (sub-components). */
type NodeKind = 'root' | 'site' | 'building' | 'area' | 'floor' | 'system' | 'asset';
/** The API stores Active / Inactive; other values are shown as they come. */
type AssetStatus = string;

interface HierarchyNode {
  id: string;
  kind: NodeKind;
  name: string;
  /** Asset tag for assets, short code for grouping levels. */
  tag: string;
  type: string;
  model: string;
  manufacturer: string;
  status: AssetStatus;
  description: string;
  icon: keyof AssetHierarchy['assetIcons'];
  children: HierarchyNode[];
  /** The saved item; null for the "All Assets" root, which only exists on screen. */
  dto: AssetHierarchyItemDto | null;
  /** Created on this page in this session: shown with a "New" badge. */
  isNew?: boolean;
}

interface NodeForm {
  kind: Exclude<NodeKind, 'root'>;
  name: string;
  tag: string;
  typeId: string;
  modelId: string;
  manufacturer: string;
  status: AssetStatus | '';
  parentId: string;
}

/** Id of the on-screen "All Assets" root; top-level items are saved with no parent. */
const ROOT_ID = '__root__';
/** Move destination for a registered asset that is not in the hierarchy yet: "reg:" + its Asset ID. */
const REG_PREFIX = 'reg:';
const NODE_KINDS: NodeKind[] = ['site', 'building', 'area', 'floor', 'system', 'asset'];

type GroupKind = Exclude<NodeKind, 'root' | 'asset'>;

interface HierarchyNodeForm {
  name: string;
  kind: GroupKind | '';
  parentId: string;
  code: string;
  description: string;
  status: 'Active' | 'Inactive';
}

function rootNode(children: HierarchyNode[] = []): HierarchyNode {
  return { id: ROOT_ID, kind: 'root', name: 'All Assets', tag: 'ALL', type: '', model: '', manufacturer: '', status: 'Active', description: '', icon: 'generic', children, dto: null };
}

const KIND_LABELS: Record<NodeKind, string> = {
  root: 'Root',
  site: 'Site',
  building: 'Building',
  area: 'Area',
  floor: 'Floor',
  system: 'System',
  asset: 'Asset',
};

/** Children shown per row in the diagram before collapsing into "+N more". */
const DIAGRAM_ROW_LIMIT = 6;

@Component({
  selector: 'app-asset-hierarchy',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-hierarchy.html',
  styleUrls: ['./asset-hierarchy.css', './asset-hierarchy-ext.css'],
})
export class AssetHierarchy implements OnInit {
  readonly icons = {
    Check, ChevronDown, ChevronRight, ChevronsDownUp, ChevronsUpDown, Download, Ellipsis, EllipsisVertical, Eye,
    FolderPlus, History, Inbox, Info, Link2, Lock, MapPin, MoveRight, Network, PackagePlus, Plus, Search, SquarePen, Trash2,
    TriangleAlert, Users, Workflow, X,
  };

  readonly kindIcons = {
    root: Building2,
    site: Building2,
    building: Building,
    area: Factory,
    floor: Layers,
    system: Folder,
  };

  readonly assetIcons = {
    generic: Boxes,
    chiller: Cog,
    ahu: Fan,
    compressor: Gauge,
    pump: Droplets,
    panel: CircuitBoard,
    switchgear: ToggleRight,
    transformer: Zap,
    fire: Flame,
    alarm: BellRing,
    server: Server,
    ups: BatteryCharging,
    generator: Zap,
    solar: SolarPanel,
    conveyor: Package,
    forklift: Forklift,
    pallet: Warehouse,
  };

  readonly kindLabels = KIND_LABELS;
  readonly groupKinds: NodeForm['kind'][] = ['site', 'building', 'area', 'floor', 'system'];
  readonly statusOptions: AssetStatus[] = ['Active', 'Inactive'];
  readonly diagramRowLimit = DIAGRAM_ROW_LIMIT;

  // ===== Separate hierarchy views: Location / Organizational / Physical / Functional =====
  readonly viewTabs = HIERARCHY_VIEW_TABS;
  readonly viewIcons = { location: MapPin, organizational: Users, physical: Network, functional: Workflow };
  private readonly levelIcons: Record<string, typeof Boxes> = {
    Root: Building2, Site: Building2, Building: Building, Floor: Layers, Room: MapPin, Organization: Building2,
    Department: Users, Function: Workflow, Asset: Boxes,
  };
  readonly dataSources = DATA_SOURCES;
  view: HierarchyView = 'physical';
  /** Selected node per read-only view (empty = the view's root). */
  viewSelectedIds: Record<Exclude<HierarchyView, 'physical'>, string> = { location: '', organizational: '', functional: '' };
  /** Collapsed nodes in the read-only view trees (all open by default). */
  viewCollapsed = new Set<string>();
  /** Read-only trees, rebuilt from the registered assets (GET /api/asset-registrations). */
  private viewTrees: Record<Exclude<HierarchyView, 'physical'>, ViewNode> = {
    location: buildLocationTree([]),
    organizational: buildOrgTree([], ''),
    functional: buildFunctionalTree([]),
  };

  // ===== Hierarchy change history =====
  /** Changes made on this page in this session; new changes are added on top. */
  history: HierarchyChange[] = [];
  historyScope: 'selected' | 'all' = 'all';
  /** Items created on this page in this session ("New" badge). */
  private createdIds = new Set<string>();

  root: HierarchyNode = rootNode();
  expanded = new Set<string>([ROOT_ID]);
  selectedId: string = ROOT_ID;
  treeSearch = '';

  /** True while the hierarchy is being fetched. */
  loading = false;
  /** Set when the hierarchy could not be loaded. */
  loadError = '';
  /** True while a create / update / move / delete request is running. */
  saving = false;
  /** Error from the add / edit form's save request. */
  formError = '';

  /** Asset type and model masters for the add / edit form. */
  assetTypes: HierarchyTypeOption[] = [];
  models: HierarchyModelOption[] = [];

  checkedChildren = new Set<string>();
  openMenu: string | null = null;

  // Add / edit modal
  formOpen = false;
  editingNode: HierarchyNode | null = null;
  form: NodeForm = this.emptyForm(ROOT_ID);
  formSubmitted = false;

  // "+" action menu and Create Hierarchy Node modal
  addMenuOpen = false;
  nodeFormOpen = false;
  nodeForm: HierarchyNodeForm = this.emptyNodeForm(ROOT_ID);
  nodeFormSubmitted = false;
  readonly nodeKinds: GroupKind[] = ['site', 'building', 'area', 'floor', 'system'];

  // Move modal
  moveTarget: HierarchyNode | null = null;
  moveParentId: string | null = null;

  // Assign-assets modal
  assignOpen = false;
  assignSearch = '';
  assignChecked = new Set<string>();

  deleteTarget: HierarchyNode | null = null;

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  private readonly router = inject(Router);
  private readonly api = inject(AssetHierarchyService);
  private readonly registrations = inject(AssetRegistrationService);

  /** Registered assets (GET /api/asset-registrations), offered as destinations in the Move popup. */
  registeredAssets: AssetRegistrationListItem[] = [];

  ngOnInit(): void {
    this.reload(true);
    this.api.getAssetTypes().subscribe({ next: (types) => (this.assetTypes = types), error: () => (this.assetTypes = []) });
    this.api.getModels().subscribe({ next: (models) => (this.models = models), error: () => (this.models = []) });
    this.loadRegisteredAssets();
  }

  private loadRegisteredAssets(): void {
    this.registrations.getAllMatching().subscribe({
      next: (items) => {
        this.registeredAssets = items;
        this.viewTrees = {
          location: buildLocationTree(items),
          organizational: buildOrgTree(items, ''),
          functional: buildFunctionalTree(items),
        };
      },
      error: () => (this.registeredAssets = []),
    });
  }

  // ===== Loading =====

  /** Fetches every item and rebuilds the tree, keeping the selection and open branches where they still exist. */
  reload(first = false): void {
    this.loading = true;
    this.loadError = '';
    forkJoin({ items: this.api.getItems(), tree: this.api.getTree() }).subscribe({
      next: ({ items, tree }) => {
        this.root = this.buildTree(items, tree);
        this.loading = false;
        if (!this.find(this.selectedId)) this.selectedId = ROOT_ID;
        if (first) {
          // Open the top two levels so the structure is visible straight away.
          this.root.children.forEach((c) => this.expanded.add(c.id));
        }
        this.lineage(this.selectedId).slice(0, -1).forEach((a) => this.expanded.add(a.id));
        [...this.checkedChildren].forEach((id) => {
          if (!this.find(id)) this.checkedChildren.delete(id);
        });
      },
      error: (err) => {
        this.loading = false;
        this.loadError = apiErrorMessage(err, 'Could not load the asset hierarchy.');
      },
    });
  }

  /**
   * Structure and order come from GET /api/asset-hierarchy/tree; each node carries its full saved record from the
   * flat list (the edit forms need parent, type and model ids, which the tree omits). Items the tree can't reach
   * (e.g. a deleted parent) stay at the top level, as before.
   */
  private buildTree(items: AssetHierarchyItemDto[], tree: AssetHierarchyTreeNodeDto[]): HierarchyNode {
    const nodes = new Map<string, HierarchyNode>();
    for (const dto of items) {
      const raw = (dto.itemKind ?? '').trim().toLowerCase();
      const kind: NodeKind = (NODE_KINDS as string[]).includes(raw) ? (raw as NodeKind) : 'asset';
      nodes.set(dto.id, {
        id: dto.id,
        kind,
        name: dto.name,
        tag: dto.assetTag ?? '',
        type: dto.assetTypeName ?? '',
        model: dto.modelName ?? '',
        manufacturer: dto.manufacturerName ?? '',
        status: dto.status || 'Active',
        description: '',
        icon: kind === 'asset' ? this.guessIcon(dto.assetTypeName ?? '') : 'generic',
        children: [],
        dto,
        isNew: this.createdIds.has(dto.id),
      });
    }
    const root = rootNode();
    const placed = new Set<string>();
    const attach = (parent: HierarchyNode, branch: AssetHierarchyTreeNodeDto[]) => {
      for (const t of branch ?? []) {
        const node = nodes.get(t.id);
        if (!node || placed.has(t.id)) continue;
        placed.add(t.id);
        parent.children.push(node);
        attach(node, t.children);
      }
    };
    attach(root, tree);
    for (const dto of items) {
      if (placed.has(dto.id)) continue;
      const parent = (dto.parentId && placed.has(dto.parentId) && nodes.get(dto.parentId)) || root;
      parent.children.push(nodes.get(dto.id)!);
      placed.add(dto.id);
    }
    return root;
  }

  /** Runs a change request, then reloads the tree and shows the message (or the API's error). */
  private run(request: Observable<unknown>, success: string, done?: () => void): void {
    this.saving = true;
    request.subscribe({
      next: () => {
        this.saving = false;
        done?.();
        this.showToast(success);
        this.reload();
      },
      error: (err) => {
        this.saving = false;
        this.showToast(apiErrorMessage(err));
        this.reload();
      },
    });
  }

  /** The saved fields of a node with a new parent, for a move. */
  private movedInput(n: HierarchyNode, dest: HierarchyNode): HierarchyItemInput {
    return { ...toInput(n.dto!), parentId: dest.id === ROOT_ID ? null : dest.id };
  }

  // ===== Tree helpers =====

  private walk(n: HierarchyNode, fn: (n: HierarchyNode, parent: HierarchyNode | null) => void, parent: HierarchyNode | null = null): void {
    fn(n, parent);
    n.children.forEach((c) => this.walk(c, fn, n));
  }

  private findBy(pred: (n: HierarchyNode) => boolean): HierarchyNode | null {
    let found: HierarchyNode | null = null;
    this.walk(this.root, (n) => {
      if (!found && pred(n)) found = n;
    });
    return found;
  }

  find(id: string | null): HierarchyNode | null {
    return id === null ? null : this.findBy((n) => n.id === id);
  }

  parentOf(id: string): HierarchyNode | null {
    let parent: HierarchyNode | null = null;
    this.walk(this.root, (n, p) => {
      if (n.id === id) parent = p;
    });
    return parent;
  }

  /** Root-first chain from "All Assets" down to the node itself. */
  lineage(id: string): HierarchyNode[] {
    const chain: HierarchyNode[] = [];
    let current = this.find(id);
    while (current) {
      chain.unshift(current);
      current = this.parentOf(current.id);
    }
    return chain;
  }

  private isInSubtree(candidate: HierarchyNode, ancestor: HierarchyNode): boolean {
    let inside = false;
    this.walk(ancestor, (n) => {
      if (n.id === candidate.id) inside = true;
    });
    return inside;
  }

  /** Number of assets at or below a node (grouping levels themselves are not counted). */
  assetCount(n: HierarchyNode): number {
    return (n.kind === 'asset' ? 1 : 0) + n.children.reduce((sum, c) => sum + this.assetCount(c), 0);
  }

  nodeIcon(n: HierarchyNode, open = false) {
    if (n.kind === 'asset') return this.assetIcons[n.icon];
    if (n.kind === 'system') return open ? FolderOpen : Folder;
    return this.kindIcons[n.kind];
  }

  get selected(): HierarchyNode {
    return this.find(this.selectedId) ?? this.root;
  }

  get selectedPath(): HierarchyNode[] {
    return this.lineage(this.selectedId);
  }

  /** "Bldg A - Floor 1" style location built from the building / area / floor ancestors. */
  locationOf(n: HierarchyNode): string {
    const parts = this.lineage(n.id)
      .slice(0, -1)
      .filter((a) => a.kind === 'building' || a.kind === 'area' || a.kind === 'floor')
      .map((a) => a.name.replace(/^Building\s+/, 'Bldg '));
    if (parts.length) return parts.join(' - ');
    const site = this.lineage(n.id).find((a) => a.kind === 'site');
    return site && site.id !== n.id ? site.name : '–';
  }

  // ===== Hierarchy views =====

  setView(v: HierarchyView): void {
    this.view = v;
    this.openMenu = null;
  }

  get viewTab(): HierarchyViewTab {
    return this.viewTabs.find((t) => t.key === this.view) ?? this.viewTabs[2];
  }

  /** Root of the read-only tree for the current view (the Physical view uses the editable tree instead). */
  get viewRoot(): ViewNode {
    return this.viewTrees[this.viewKey()];
  }

  private viewKey(): Exclude<HierarchyView, 'physical'> {
    return this.view === 'physical' ? 'location' : this.view;
  }

  private findView(n: ViewNode, id: string, trail: ViewNode[] = []): ViewNode[] | null {
    const path = [...trail, n];
    if (n.id === id) return path;
    for (const c of n.children) {
      const hit = this.findView(c, id, path);
      if (hit) return hit;
    }
    return null;
  }

  /** Root-first path to the selected node of the current read-only view. */
  get viewPath(): ViewNode[] {
    const id = this.viewSelectedIds[this.viewKey()];
    return (id && this.findView(this.viewRoot, id)) || [this.viewRoot];
  }

  get viewSelected(): ViewNode {
    const path = this.viewPath;
    return path[path.length - 1];
  }

  get viewParent(): ViewNode | null {
    const path = this.viewPath;
    return path.length > 1 ? path[path.length - 2] : null;
  }

  viewNodeIcon(n: ViewNode) {
    return this.levelIcons[n.level] ?? Boxes;
  }

  selectView(n: ViewNode): void {
    this.viewSelectedIds[this.viewKey()] = n.id;
  }

  toggleViewNode(n: ViewNode, event: Event): void {
    event.stopPropagation();
    if (this.viewCollapsed.has(n.id)) this.viewCollapsed.delete(n.id);
    else this.viewCollapsed.add(n.id);
  }

  /** Assets at or below a view node. */
  viewAssetCount(n: ViewNode): number {
    return (n.assetTag ? 1 : 0) + n.children.reduce((sum, c) => sum + this.viewAssetCount(c), 0);
  }

  viewPathText(path: ViewNode[]): string {
    return path.slice(1).map((p) => p.name).join(' › ') || path[0].name;
  }

  /** Physical parent of a registered asset in the editable (physical) tree, by tag. */
  physicalParentOf(tag: string): string {
    const t = tag.toUpperCase();
    const node = this.findBy((x) => x.kind === 'asset' && x.tag.toUpperCase() === t);
    const parent = node ? this.parentOf(node.id) : null;
    return parent && parent.kind !== 'root' ? `${parent.name}${parent.kind === 'asset' ? ' (' + parent.tag + ')' : ''}` : '–';
  }

  /** Physical level of a node in the editable tree: System → Equipment → Assembly; other levels are location context. */
  physicalLevel(n: HierarchyNode): string {
    if (n.kind === 'system') return 'System';
    if (n.kind !== 'asset') return n.kind === 'root' ? 'Root' : `${KIND_LABELS[n.kind]} (Location context)`;
    return this.parentOf(n.id)?.kind === 'asset' ? 'Assembly / Sub-asset' : 'Equipment';
  }

  /** Registered asset (Asset Registration) of an asset node, matched by tag: department and location. */
  recordFor(n: HierarchyNode): AssetRegistrationListItem | undefined {
    const t = n.tag.toUpperCase();
    return n.kind === 'asset' && t ? this.registeredAssets.find((r) => (r.assetTag ?? '').trim().toUpperCase() === t) : undefined;
  }

  /** "Site › Building › Floor" of a registered asset; '–' when not recorded. */
  recordLocation(r: AssetRegistrationListItem): string {
    return [r.siteName, r.buildingName, r.floorName, r.zoneName].map((v) => (v ?? '').trim()).filter(Boolean).join(' › ') || r.locationPath || '–';
  }

  /** Permanent internal id of the item (the record id, separate from the visible tag); '–' when unknown. */
  internalId(n: HierarchyNode): string {
    return this.recordFor(n)?.id ?? n.dto?.id ?? '–';
  }

  /** Internal id of a registered asset shown in a read-only view. */
  viewInternalId(n: ViewNode): string {
    return n.recordId ?? '–';
  }

  /** Text path of a node in the editable tree. */
  pathText(n: HierarchyNode): string {
    return this.lineage(n.id).slice(1).map((a) => a.name).join(' › ') || n.name;
  }

  /** Parent asset (not grouping level) of an asset node, or '–'. */
  parentAssetOf(n: HierarchyNode): string {
    const p = this.parentOf(n.id);
    return p && p.kind === 'asset' ? `${p.name} (${p.tag})` : '–';
  }

  // ===== Change history (changes made on this page in this session) =====

  get historyRows(): HierarchyChange[] {
    if (this.view !== 'physical' || this.historyScope === 'all' || this.selected.kind === 'root') return this.history;
    const tags = new Set<string>();
    this.walk(this.selected, (x) => tags.add(x.tag.toUpperCase()));
    return this.history.filter((h) => tags.has(h.tag.toUpperCase()));
  }

  private logChange(n: { tag: string; name: string }, change: HierarchyChange['change'], from: string, to: string, note: string, source: DataSource = 'FE'): void {
    const d = new Date();
    const pad = (v: number) => String(v).padStart(2, '0');
    const date = `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
    this.history.unshift({ date, tag: n.tag, name: n.name, change, hierarchy: 'Physical', from, to, by: 'You', note, source });
  }

  historyClass(change: HierarchyChange['change']): string {
    return 'hist--' + change.toLowerCase().replace(/\s+/g, '-');
  }

  private nodeLabel(n: HierarchyNode | null): string {
    return !n ? '–' : n.kind === 'root' || !n.tag ? n.name : `${n.name} (${n.tag})`;
  }

  // ===== Circular parent-child check =====

  /** A node can never be placed under itself or one of its own descendants. */
  cycleError(nodes: HierarchyNode[], parent: HierarchyNode | null): string {
    if (!parent) return '';
    const hit = nodes.find((m) => this.isInSubtree(parent, m));
    if (!hit) return '';
    return parent.id === hit.id
      ? `Circular hierarchy not allowed: ${hit.name} cannot be its own parent.`
      : `Circular hierarchy not allowed: ${parent.name} (${parent.tag}) is a descendant of ${hit.name} (${hit.tag}). Choose a parent outside its branch.`;
  }

  /** Edit form: the chosen registered parent, as it sits in the hierarchy. */
  get formCycleError(): string {
    const reg = this.registeredFor(this.form.parentId);
    const parent = reg ? this.hierarchyNodeForAsset(reg) : null;
    return this.editingNode ? this.cycleError([this.editingNode], parent) : '';
  }

  get moveCycleError(): string {
    if (!this.moveParentId || this.moveParentId.startsWith(REG_PREFIX)) return '';
    return this.cycleError(this.movingNodes, this.find(this.moveParentId));
  }

  // ===== Tree interaction =====

  isExpanded(n: HierarchyNode): boolean {
    return this.treeSearch.trim() ? true : this.expanded.has(n.id);
  }

  toggleExpand(n: HierarchyNode, event?: Event): void {
    event?.stopPropagation();
    if (this.expanded.has(n.id)) this.expanded.delete(n.id);
    else this.expanded.add(n.id);
  }

  select(n: HierarchyNode): void {
    this.selectedId = n.id;
    this.lineage(n.id).slice(0, -1).forEach((a) => this.expanded.add(a.id));
    this.checkedChildren.clear();
    this.openMenu = null;
  }

  expandAll(): void {
    this.openMenu = null;
    this.walk(this.root, (n) => {
      if (n.children.length) this.expanded.add(n.id);
    });
  }

  collapseAll(): void {
    this.openMenu = null;
    this.expanded.clear();
    this.expanded.add(this.root.id);
  }

  get allExpanded(): boolean {
    let all = true;
    this.walk(this.root, (n) => {
      if (n.children.length && !this.expanded.has(n.id)) all = false;
    });
    return all;
  }

  visibleChildren(n: HierarchyNode): HierarchyNode[] {
    const q = this.treeSearch.trim().toLowerCase();
    if (!q) return n.children;
    return n.children.filter((c) => this.subtreeMatches(c, q));
  }

  private subtreeMatches(n: HierarchyNode, q: string): boolean {
    return this.matchesQuery(n, q) || n.children.some((c) => this.subtreeMatches(c, q));
  }

  private matchesQuery(n: HierarchyNode, q: string): boolean {
    return [n.name, n.tag, n.type, n.model].some((v) => (v ?? '').toLowerCase().includes(q));
  }

  isMatch(n: HierarchyNode): boolean {
    const q = this.treeSearch.trim().toLowerCase();
    return !!q && this.matchesQuery(n, q);
  }

  get treeHasResults(): boolean {
    const q = this.treeSearch.trim().toLowerCase();
    return !q || this.subtreeMatches(this.root, q);
  }

  // ===== Diagram =====

  /** Top node of the diagram: the tree root, so the full chain down to the selection is drawn. */
  get diagramRoot(): HierarchyNode {
    return this.selectedPath[0];
  }

  /**
   * Which children to draw under a node in the diagram. Levels well above the selection show only the
   * branch leading to it; from the grandparent down, all children are shown so siblings are visible.
   */
  diagramChildren(n: HierarchyNode): HierarchyNode[] {
    const path = this.selectedPath;
    const index = path.findIndex((p) => p.id === n.id);
    if (index === -1) return [];
    if (index < path.length - 3) return [path[index + 1]];

    const children = n.children;
    if (children.length <= DIAGRAM_ROW_LIMIT) return children;
    // Keep the on-path child visible when trimming.
    const onPath = children.find((c) => path.some((p) => p.id === c.id));
    const head = children.slice(0, DIAGRAM_ROW_LIMIT - 1);
    return onPath && !head.includes(onPath) ? [...head.slice(0, -1), onPath] : head;
  }

  hiddenDiagramChildren(n: HierarchyNode): number {
    const shown = this.diagramChildren(n).length;
    const index = this.selectedPath.findIndex((p) => p.id === n.id);
    return index >= this.selectedPath.length - 3 ? Math.max(0, n.children.length - shown) : 0;
  }

  isOnPath(n: HierarchyNode): boolean {
    return this.selectedPath.some((p) => p.id === n.id);
  }

  // ===== Child assets table =====

  get children(): HierarchyNode[] {
    return this.selected.children;
  }

  get allChildrenChecked(): boolean {
    return this.children.length > 0 && this.children.every((c) => this.checkedChildren.has(c.id));
  }

  get someChildrenChecked(): boolean {
    return !this.allChildrenChecked && this.children.some((c) => this.checkedChildren.has(c.id));
  }

  toggleAllChildren(): void {
    const on = !this.allChildrenChecked;
    this.children.forEach((c) => (on ? this.checkedChildren.add(c.id) : this.checkedChildren.delete(c.id)));
  }

  toggleChild(id: string): void {
    if (this.checkedChildren.has(id)) this.checkedChildren.delete(id);
    else this.checkedChildren.add(id);
  }

  moveCheckedChildren(): void {
    const first = this.children.find((c) => this.checkedChildren.has(c.id));
    if (first) this.openMove(first);
  }

  statusClass(status: AssetStatus): string {
    return 'status--' + (status || 'active').toLowerCase().replace(/\s+/g, '-');
  }

  typeLabel(n: HierarchyNode): string {
    return n.kind === 'asset' ? n.type || '–' : KIND_LABELS[n.kind];
  }

  // ===== Menus =====

  toggleMenu(key: string, event: MouseEvent): void {
    event.stopPropagation();
    this.openMenu = this.openMenu === key ? null : key;
  }

  @HostListener('document:click')
  closeMenu(): void {
    this.openMenu = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.openMenu = null;
    this.formOpen = false;
    this.addMenuOpen = false;
    this.nodeFormOpen = false;
    this.moveTarget = null;
    this.assignOpen = false;
    this.deleteTarget = null;
  }

  viewDetails(n: HierarchyNode): void {
    this.openMenu = null;
    if (n.kind === 'asset') {
      this.router.navigate(['/assets/list'], { queryParams: { tag: n.tag } });
    } else {
      this.select(n);
    }
  }

  // ===== Add / edit =====

  private emptyForm(parentId: string): NodeForm {
    return { kind: 'asset', name: '', tag: '', typeId: '', modelId: '', manufacturer: '', status: '', parentId };
  }

  /** Parents a new node can be placed under, indented by depth. */
  get parentOptions(): { id: string; label: string }[] {
    const out: { id: string; label: string }[] = [];
    const visit = (n: HierarchyNode, depth: number) => {
      if (this.editingNode && this.isInSubtree(n, this.editingNode)) return;
      out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name}` });
      n.children.forEach((c) => visit(c, depth + 1));
    };
    visit(this.root, 0);
    return out;
  }

  /** Models of the asset type picked in the form (all models while no type is picked). */
  get modelOptions(): HierarchyModelOption[] {
    const typeId = this.form.typeId;
    return typeId ? this.models.filter((m) => m.assetTypeId === typeId) : this.models;
  }

  onTypeChange(typeId: string): void {
    this.form.typeId = typeId;
    const model = this.models.find((m) => m.id === this.form.modelId);
    if (model && model.assetTypeId !== typeId) this.form.modelId = '';
  }

  onModelChange(modelId: string): void {
    this.form.modelId = modelId;
    const model = this.models.find((m) => m.id === modelId);
    if (!model) return;
    // A model belongs to one asset type; fill it (and the manufacturer when empty) to match.
    if (!this.form.typeId) this.form.typeId = model.assetTypeId;
    if (!this.form.manufacturer.trim()) this.form.manufacturer = model.manufacturerName;
  }

  openAdd(parent: HierarchyNode = this.selected, kind: NodeForm['kind'] = 'asset'): void {
    this.openMenu = null;
    this.editingNode = null;
    this.form = { ...this.emptyForm(this.registeredChoiceFor(parent)), kind };
    this.formSubmitted = false;
    this.formError = '';
    this.resetParentInput();
    this.formOpen = true;
  }

  openEdit(n: HierarchyNode = this.selected): void {
    this.openMenu = null;
    if (n.kind === 'root' || !n.dto) return;
    this.editingNode = n;
    this.form = {
      kind: n.kind,
      name: n.name,
      tag: n.tag,
      typeId: n.dto.assetTypeId ?? '',
      modelId: n.dto.modelId ?? '',
      manufacturer: n.manufacturer,
      status: n.status === 'Inactive' ? 'Inactive' : 'Active',
      parentId: this.registeredChoiceFor(this.parentOf(n.id)),
    };
    this.formSubmitted = false;
    this.formError = '';
    this.resetParentInput();
    this.formOpen = true;
    // Opened from the loaded tree; refresh from GET /api/asset-hierarchy/{id} so the edit starts from what is saved now
    const opened = this.form;
    const untouched = JSON.stringify(opened);
    this.api.getItem(n.id).subscribe({
      next: (dto) => {
        Object.assign(n, {
          name: dto.name,
          tag: dto.assetTag ?? '',
          type: dto.assetTypeName ?? '',
          model: dto.modelName ?? '',
          manufacturer: dto.manufacturerName ?? '',
          status: dto.status || 'Active',
          dto,
        });
        if (this.editingNode !== n || !this.formOpen || this.form !== opened || JSON.stringify(this.form) !== untouched) return;
        this.form = {
          ...opened,
          name: n.name,
          tag: n.tag,
          typeId: dto.assetTypeId ?? '',
          modelId: dto.modelId ?? '',
          manufacturer: n.manufacturer,
          status: n.status === 'Inactive' ? 'Inactive' : 'Active',
        };
      },
      error: (err) => this.showToast(apiErrorMessage(err, `Could not load the latest details of ${n.name}.`)),
    });
  }

  isTagTaken(tag: string): boolean {
    const t = tag.trim().toUpperCase();
    return !!t && !!this.findBy((n) => n !== this.editingNode && n.kind !== 'root' && n.tag.toUpperCase() === t);
  }

  get formValid(): boolean {
    const f = this.form;
    return !!f.name.trim() && !!f.tag.trim() && !this.isTagTaken(f.tag) && (f.kind !== 'asset' || (!!f.typeId && !!f.status)) && !!this.registeredFor(f.parentId);
  }

  saveForm(): void {
    this.formSubmitted = true;
    if (this.editingNode && this.formCycleError) {
      const reg = this.registeredFor(this.form.parentId);
      this.logChange(this.editingNode, 'Circular Link Blocked', this.editingNode.name, reg ? `${reg.assetName} (${reg.assetTag})` : '–', this.formCycleError, 'BE');
      return;
    }
    if (!this.formValid || this.saving) return;
    const oldParent = this.editingNode ? this.parentOf(this.editingNode.id) : null;
    const f = this.form;
    const isAsset = f.kind === 'asset';
    const manufacturer = isAsset ? f.manufacturer.trim() : '';
    const editing = this.editingNode;
    // the parent is a registered asset: the hierarchy asset with its tag, or (not there yet) it is added first
    const reg = this.registeredFor(f.parentId)!;
    const existing = this.hierarchyNodeForAsset(reg);
    const input: HierarchyItemInput = {
      itemKind: f.kind,
      parentId: null,
      name: f.name.trim(),
      assetTag: f.tag.trim().toUpperCase(),
      assetTypeId: isAsset ? f.typeId || null : null,
      modelId: isAsset ? f.modelId || null : null,
      // Keep the master link while the manufacturer name is unchanged.
      manufacturerId: editing?.dto && manufacturer && manufacturer === (editing.dto.manufacturerName ?? '') ? editing.dto.manufacturerId : null,
      manufacturerName: manufacturer || null,
      status: isAsset ? (f.status as AssetStatus) : 'Active',
    };
    const parent = existing ?? this.root;
    const parentName = reg.assetName || reg.assetRegistrationId;
    const parentId$: Observable<string | null> = existing ? of(existing.id) : this.addRegisteredToHierarchy(reg).pipe(map((created) => created.id));
    const request = parentId$.pipe(
      switchMap((parentId) => (editing ? this.api.update(editing.id, { ...input, parentId }) : this.api.create({ ...input, parentId }))),
    );

    this.saving = true;
    this.formError = '';
    request.subscribe({
      next: (saved) => {
        this.saving = false;
        this.formOpen = false;
        this.expanded.add(parent.id);
        if (saved.parentId) this.expanded.add(saved.parentId);
        this.showToast(editing ? `${saved.name} updated.` : `${saved.name} added under ${parentName}.`);
        const node = { tag: saved.assetTag ?? '', name: saved.name };
        if (!editing) {
          this.createdIds.add(saved.id);
          this.logChange(node, 'Node Created', '–', parentName, 'Added to the hierarchy.');
        } else if ((oldParent && oldParent.id !== ROOT_ID ? oldParent.id : null) !== (saved.parentId ?? null)) {
          this.logChange(node, 'Parent Changed', this.nodeLabel(oldParent), parentName, 'Parent changed in Edit. Assigned location is not changed by this.');
        } else {
          this.logChange(node, 'Node Edited', '–', '–', 'Name / tag / type details updated.');
        }
        this.reload();
      },
      error: (err) => {
        this.saving = false;
        this.formError = apiErrorMessage(err);
        // the registered parent may already have been added to the hierarchy
        if (!existing) this.reload();
      },
    });
  }

  private guessIcon(type: string): HierarchyNode['icon'] {
    const t = type.toLowerCase();
    const match = (Object.keys(this.assetIcons) as HierarchyNode['icon'][]).find((k) => k !== 'generic' && t.includes(k));
    return match ?? 'generic';
  }

  // ===== "+" action menu =====

  openAddMenu(): void {
    this.openMenu = null;
    this.addMenuOpen = true;
  }

  chooseCreateNode(): void {
    this.addMenuOpen = false;
    this.openCreateNode();
  }

  chooseAddExisting(): void {
    this.addMenuOpen = false;
    this.openAssign();
  }

  // ===== Create Hierarchy Node =====

  private emptyNodeForm(parentId: string): HierarchyNodeForm {
    return { name: '', kind: '', parentId, code: '', description: '', status: 'Active' };
  }

  /** Nearest non-asset node at or above `n` – hierarchy nodes can only sit under other hierarchy nodes. */
  private nearestGroup(n: HierarchyNode): HierarchyNode {
    return [...this.lineage(n.id)].reverse().find((a) => a.kind !== 'asset') ?? this.root;
  }

  openCreateNode(parent: HierarchyNode = this.selected): void {
    const p = this.nearestGroup(parent);
    this.nodeForm = this.emptyNodeForm(p.id);
    this.nodeFormSubmitted = false;
    this.nodeFormOpen = true;
  }

  /** Grouping nodes (no assets) a new hierarchy node can be placed under, indented by depth. */
  get nodeParentOptions(): { id: string; label: string }[] {
    const out: { id: string; label: string }[] = [];
    const visit = (n: HierarchyNode, depth: number) => {
      if (n.kind === 'asset') return;
      out.push({ id: n.id, label: `${'\u00a0\u00a0\u00a0'.repeat(depth)}${n.name}` });
      n.children.forEach((c) => visit(c, depth + 1));
    };
    visit(this.root, 0);
    return out;
  }

  /** "Head Office / Building A / Floor 1 / HVAC System" preview of where the new node lands. */
  get nodePreview(): string {
    const parent = this.find(this.nodeForm.parentId) ?? this.root;
    const names = this.lineage(parent.id).slice(1).map((a) => a.name);
    names.push(this.nodeForm.name.trim() || 'New Node');
    return names.join(' / ');
  }

  get nodeFormValid(): boolean {
    const f = this.nodeForm;
    return !!f.name.trim() && !!f.kind && !!f.code.trim() && !this.isCodeTaken(f.code) && !!this.find(f.parentId);
  }

  isCodeTaken(code: string): boolean {
    const t = code.trim().toUpperCase();
    return !!t && !!this.findBy((n) => n.tag.toUpperCase() === t);
  }

  saveNode(): void {
    this.nodeFormSubmitted = true;
    if (!this.nodeFormValid || this.saving) return;
    const f = this.nodeForm;
    const parent = this.find(f.parentId) ?? this.root;
    const input: HierarchyItemInput = {
      itemKind: f.kind as GroupKind,
      parentId: parent.id === ROOT_ID ? null : parent.id,
      name: f.name.trim(),
      assetTag: f.code.trim().toUpperCase(),
      assetTypeId: null,
      modelId: null,
      manufacturerId: null,
      manufacturerName: null,
      status: f.status,
    };
    this.saving = true;
    this.api.create(input).subscribe({
      next: (saved) => {
        this.saving = false;
        this.nodeFormOpen = false;
        this.expanded.add(parent.id);
        this.selectedId = saved.id;
        this.createdIds.add(saved.id);
        this.logChange({ tag: saved.assetTag ?? '', name: saved.name }, 'Node Created', '–', parent.name, `${KIND_LABELS[f.kind as GroupKind]} node created.`);
        this.showToast(`${saved.name} created under ${parent.name}.`);
        this.reload();
      },
      error: (err) => {
        this.saving = false;
        this.showToast(apiErrorMessage(err));
      },
    });
  }

  // ===== Move =====

  openMove(n: HierarchyNode): void {
    this.openMenu = null;
    this.moveTarget = n;
    this.moveParentId = this.parentOf(n.id)?.id ?? null;
  }

  /** Destinations for a move: anywhere outside the moved nodes' own subtrees. */
  get moveOptions(): { id: string; label: string }[] {
    const moving = this.movingNodes;
    const out: { id: string; label: string }[] = [];
    const visit = (n: HierarchyNode, depth: number) => {
      if (moving.some((m) => m.id === n.id)) return;
      out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name}` });
      n.children.forEach((c) => visit(c, depth + 1));
    };
    visit(this.root, 0);
    return out;
  }

  /** The move modal acts on all checked child rows when the target is one of them. */
  get movingNodes(): HierarchyNode[] {
    const t = this.moveTarget;
    if (!t) return [];
    const checked = this.children.filter((c) => this.checkedChildren.has(c.id));
    return checked.some((c) => c.id === t.id) ? checked : [t];
  }

  /** Registered assets not in the hierarchy yet, as Move destinations: "laptop (lp002) · main asset · hardware". */
  /**
   * Parent choices in Add to Hierarchy (Add Child) / edit: the registered assets only (Asset Registration), each once.
   * When editing, assets placed at or below the edited item are left out (an item cannot go under itself).
   */
  get registeredParentOptions(): { value: string; label: string }[] {
    const editing = this.editingNode;
    const list = this.registeredAssets
      .filter((a) => {
        const node = this.hierarchyNodeForAsset(a);
        return !(editing && node && this.isInSubtree(node, editing));
      })
      // asset name and Asset ID, e.g. "laptop · AR000012" (the search box matches either)
      .map((a) => ({ value: REG_PREFIX + a.assetRegistrationId, label: `${a.assetName || a.assetRegistrationId} · ${a.assetRegistrationId}` }))
      .sort((x, y) => x.label.localeCompare(y.label));
    // same array while nothing changed, so the open dropdown keeps its search and position
    const key = list.map((o) => o.value).join('|');
    if (key !== this.parentOptionsKey) {
      this.parentOptionsKey = key;
      this.parentOptionsCache = list;
    }
    return this.parentOptionsCache;
  }
  private parentOptionsKey = '';

  // ----- Parent field: type in the box to search, pick from the list below it -----

  /** Text in the Parent box: the chosen asset's label, or what the user is typing. */
  parentQuery = '';
  parentListOpen = false;
  parentActive = 0;
  private parentCloseTimer?: ReturnType<typeof setTimeout>;

  private resetParentInput(): void {
    this.parentQuery = this.registeredParentOptions.find((o) => o.value === this.form.parentId)?.label ?? '';
    this.parentListOpen = false;
    this.parentActive = 0;
  }

  /** Assets matching the typed text (name or Asset ID); all of them while the box shows the chosen asset. */
  get parentMatches(): { value: string; label: string }[] {
    const all = this.registeredParentOptions;
    const q = this.parentQuery.trim().toLowerCase();
    const chosen = all.find((o) => o.value === this.form.parentId);
    if (!q || (chosen && chosen.label.toLowerCase() === q)) return all;
    return all.filter((o) => o.label.toLowerCase().includes(q));
  }

  onParentInput(): void {
    // typing replaces the choice until an asset is picked again
    const chosen = this.registeredParentOptions.find((o) => o.value === this.form.parentId);
    if (!chosen || chosen.label !== this.parentQuery) this.form.parentId = '';
    this.parentListOpen = true;
    this.parentActive = 0;
  }

  openParentList(): void {
    clearTimeout(this.parentCloseTimer);
    this.parentListOpen = true;
    const i = this.parentMatches.findIndex((o) => o.value === this.form.parentId);
    this.parentActive = Math.max(0, i);
  }

  pickParent(o: { value: string; label: string }): void {
    this.form.parentId = o.value;
    this.parentQuery = o.label;
    this.parentListOpen = false;
  }

  /** Closes after a moment, so a click on the list still lands; restores the chosen asset's label. */
  closeParentListSoon(): void {
    clearTimeout(this.parentCloseTimer);
    this.parentCloseTimer = setTimeout(() => {
      this.parentListOpen = false;
      const chosen = this.registeredParentOptions.find((o) => o.value === this.form.parentId);
      if (chosen) this.parentQuery = chosen.label;
    }, 150);
  }

  onParentKey(e: KeyboardEvent): void {
    const list = this.parentMatches;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!this.parentListOpen) {
        this.openParentList();
        return;
      }
      const step = e.key === 'ArrowDown' ? 1 : -1;
      this.parentActive = list.length ? (this.parentActive + step + list.length) % list.length : 0;
      setTimeout(() => document.getElementById('parent-opt-' + this.parentActive)?.scrollIntoView({ block: 'nearest' }));
    } else if (e.key === 'Enter') {
      // pick the highlighted asset instead of submitting the form
      if (this.parentListOpen && list[this.parentActive]) {
        e.preventDefault();
        this.pickParent(list[this.parentActive]);
      }
    } else if (e.key === 'Escape' && this.parentListOpen) {
      e.preventDefault();
      e.stopPropagation();
      this.parentListOpen = false;
    }
  }
  private parentOptionsCache: { value: string; label: string }[] = [];

  /** The Parent choice for a hierarchy node: its registered asset (matched by tag), else none. */
  private registeredChoiceFor(n: HierarchyNode | null): string {
    if (!n || n.kind !== 'asset' || !n.tag) return '';
    const tag = n.tag.toUpperCase();
    const reg = this.registeredAssets.find((a) => (a.assetTag ?? '').trim().toUpperCase() === tag);
    return reg ? REG_PREFIX + reg.assetRegistrationId : '';
  }

  get registeredMoveOptions(): { id: string; label: string }[] {
    return this.registeredAssets
      .filter((a) => !this.hierarchyNodeForAsset(a))
      .map((a) => ({
        id: REG_PREFIX + a.assetRegistrationId,
        label: [`${a.assetName || a.assetRegistrationId}${a.assetTag ? ' (' + a.assetTag + ')' : ''}`, a.category, a.assetType].filter(Boolean).join(' · '),
      }))
      .sort((x, y) => x.label.localeCompare(y.label));
  }

  /** The hierarchy asset with the registered asset's tag, if it is already in the hierarchy. */
  private hierarchyNodeForAsset(a: AssetRegistrationListItem): HierarchyNode | null {
    const tag = (a.assetTag ?? '').trim().toUpperCase();
    return tag ? this.findBy((n) => n.kind === 'asset' && n.tag.toUpperCase() === tag) : null;
  }

  confirmMove(): void {
    const reg = this.moveParentId?.startsWith(REG_PREFIX)
      ? this.registeredAssets.find((a) => REG_PREFIX + a.assetRegistrationId === this.moveParentId)
      : undefined;
    if (reg) {
      this.moveUnderRegistered(reg);
      return;
    }
    const dest = this.find(this.moveParentId);
    if (!dest || this.saving || this.moveCycleError) return;
    const nodes = this.movingNodes.filter((n) => this.canReparent(n, dest));
    this.moveTarget = null;
    this.checkedChildren.clear();
    if (!nodes.length) return;
    this.expanded.add(dest.id);
    nodes.forEach((n) =>
      this.logChange(n, 'Parent Changed', this.nodeLabel(this.parentOf(n.id)), this.nodeLabel(dest), 'Moved in the hierarchy. Assigned location is not changed by this.'),
    );
    this.run(
      forkJoin(nodes.map((n) => this.api.update(n.id, this.movedInput(n, dest)))),
      nodes.length === 1 ? `${nodes[0].name} moved to ${dest.name}.` : `${nodes.length} items moved to ${dest.name}.`,
    );
  }

  /** Adds the registered asset to the hierarchy (top level, as an asset), then moves the items under it. */
  /** Adds a registered asset to the hierarchy at the top level, as an asset (POST /api/asset-hierarchy). */
  private addRegisteredToHierarchy(reg: AssetRegistrationListItem): Observable<AssetHierarchyItemDto> {
    return this.api.create({
      itemKind: 'asset',
      parentId: null,
      name: reg.assetName || reg.assetRegistrationId,
      assetTag: (reg.assetTag || reg.assetRegistrationId).trim().toUpperCase(),
      assetTypeId: null,
      modelId: null,
      manufacturerId: null,
      manufacturerName: reg.manufacturer || null,
      status: reg.status === 'Inactive' ? 'Inactive' : 'Active',
    });
  }

  private registeredFor(id: string | null): AssetRegistrationListItem | undefined {
    return id?.startsWith(REG_PREFIX) ? this.registeredAssets.find((a) => REG_PREFIX + a.assetRegistrationId === id) : undefined;
  }

  private moveUnderRegistered(reg: AssetRegistrationListItem): void {
    const nodes = this.movingNodes.filter((n) => !!n.dto);
    this.moveTarget = null;
    this.checkedChildren.clear();
    if (!nodes.length || this.saving) return;
    const name = reg.assetName || reg.assetRegistrationId;
    nodes.forEach((n) =>
      this.logChange(n, 'Parent Changed', this.nodeLabel(this.parentOf(n.id)), `${name} (${reg.assetTag || reg.assetRegistrationId})`, 'Moved under a registered asset. Assigned location is not changed by this.'),
    );
    const request = this.addRegisteredToHierarchy(reg)
      .pipe(
        switchMap((created) => {
          this.expanded.add(created.id);
          return forkJoin(nodes.map((n) => this.api.update(n.id, { ...toInput(n.dto!), parentId: created.id })));
        }),
        map(() => undefined),
      );
    this.run(request, nodes.length === 1 ? `${nodes[0].name} moved to ${name}.` : `${nodes.length} items moved to ${name}.`);
  }

  /** False when the node is already there or the move would put it under itself. */
  private canReparent(n: HierarchyNode, dest: HierarchyNode): boolean {
    const current = this.parentOf(n.id);
    return !!n.dto && !!current && current.id !== dest.id && !this.isInSubtree(dest, n);
  }

  // ===== Assign existing assets =====

  openAssign(): void {
    this.assignSearch = '';
    this.assignChecked.clear();
    this.assignOpen = true;
  }

  /** Assets elsewhere in the hierarchy that could be placed under the selection. */
  get assignCandidates(): { node: HierarchyNode; location: string }[] {
    const sel = this.selected;
    const ancestors = new Set(this.selectedPath.map((p) => p.id));
    const q = this.assignSearch.trim().toLowerCase();
    const out: { node: HierarchyNode; location: string }[] = [];
    this.walk(this.root, (n, parent) => {
      if (n.kind !== 'asset' || parent?.id === sel.id || ancestors.has(n.id) || this.isInSubtree(n, sel)) return;
      if (q && !this.matchesQuery(n, q)) return;
      out.push({ node: n, location: this.lineage(n.id).slice(1, -1).map((a) => a.name).join(' › ') });
    });
    return out;
  }

  toggleAssign(id: string): void {
    if (this.assignChecked.has(id)) this.assignChecked.delete(id);
    else this.assignChecked.add(id);
  }

  confirmAssign(): void {
    const sel = this.selected;
    // Never move a node underneath itself.
    const nodes = [...this.assignChecked]
      .map((id) => this.find(id))
      .filter((n): n is HierarchyNode => !!n && this.canReparent(n, sel));
    this.assignOpen = false;
    if (!nodes.length || this.saving) return;
    this.expanded.add(sel.id);
    nodes.forEach((n) => this.logChange(n, 'Parent Changed', this.nodeLabel(this.parentOf(n.id)), this.nodeLabel(sel), 'Assigned to this node. Assigned location is not changed by this.'));
    this.run(
      forkJoin(nodes.map((n) => this.api.update(n.id, this.movedInput(n, sel)))),
      `${nodes.length} asset${nodes.length === 1 ? '' : 's'} assigned to ${sel.name}.`,
    );
  }

  // ===== Delete =====

  askDelete(n: HierarchyNode): void {
    this.openMenu = null;
    if (n.kind === 'root') return;
    if (n.children.length) {
      this.showToast(`${n.name} still has ${n.children.length} item${n.children.length === 1 ? '' : 's'} under it. Move or remove them first.`);
      return;
    }
    this.deleteTarget = n;
  }

  confirmDelete(): void {
    const n = this.deleteTarget;
    if (!n || this.saving) return;
    const parent = this.parentOf(n.id);
    this.deleteTarget = null;
    this.run(this.api.delete(n.id), `${n.name} removed from the hierarchy.`, () => {
      if (parent && this.selectedId === n.id) this.selectedId = parent.id;
      this.checkedChildren.delete(n.id);
      this.logChange(n, 'Node Removed', this.nodeLabel(parent), '–', 'Removed from the hierarchy (the registered asset is kept).');
    });
  }

  // ===== Export =====

  exportRequest = (): ExportRequest => ({
    title: 'Asset Hierarchy',
    fileBase: 'asset-hierarchy',
    columns: [
      { label: 'Path', key: 'path', width: 3 }, { label: 'Level', key: 'level' }, { label: 'Name', key: 'name', width: 2 }, { label: 'Tag / Code', key: 'tag' },
      { label: 'Type', key: 'type' }, { label: 'Model', key: 'model' }, { label: 'Manufacturer', key: 'manufacturer' }, { label: 'Status', key: 'status' },
    ],
    rows: () => {
      const rows: Record<string, string>[] = [];
      this.walk(this.root, (n) => {
        if (n.kind === 'root') return;
        const path = this.lineage(n.id).slice(1, -1).map((a) => a.name).join(' > ');
        rows.push({ path, level: KIND_LABELS[n.kind], name: n.name, tag: n.tag, type: n.type, model: n.model, manufacturer: n.manufacturer, status: n.kind === 'asset' ? n.status : '' });
      });
      return rows;
    },
  });

  trackById(_: number, n: HierarchyNode): string {
    return n.id;
  }

  trackByViewId(_: number, n: ViewNode): string {
    return n.id;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
