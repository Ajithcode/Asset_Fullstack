import { Component, HostListener, effect, inject, untracked } from '@angular/core';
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
import { ASSET_RECORDS, AssetRecord, SiteScopeService } from 'shared-ui';
import {
  HIERARCHY_ROOT, HierarchyNode, HierarchyStatus, NodeKind, group, registeredAsset,
} from './asset-hierarchy.data';
import {
  DATA_SOURCES, DataSource, HIERARCHY_HISTORY, HIERARCHY_VIEW_TABS, HierarchyChange, HierarchyView, HierarchyViewTab, VIEW_TREES, ViewNode,
} from './hierarchy-views.data';

type AssetStatus = HierarchyStatus;

interface NodeForm {
  kind: Exclude<NodeKind, 'root'>;
  name: string;
  tag: string;
  type: string;
  model: string;
  manufacturer: string;
  status: AssetStatus;
  parentId: number;
}

type GroupKind = Exclude<NodeKind, 'root' | 'asset'>;

interface HierarchyNodeForm {
  name: string;
  kind: GroupKind;
  parentId: number;
  code: string;
  description: string;
  status: 'Active' | 'Inactive';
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
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './asset-hierarchy.html',
  styleUrls: ['./asset-hierarchy.css', './asset-hierarchy-ext.css'],
})
export class AssetHierarchy {
  readonly icons = {
    Check, ChevronDown, ChevronRight, ChevronsDownUp, ChevronsUpDown, Download, Ellipsis, EllipsisVertical, Eye,
    FolderPlus, History, Inbox, Info, Link2, Lock, MapPin, MoveRight, Network, PackagePlus, Plus, Search, SquarePen, Trash2, TriangleAlert, Users, Workflow, X,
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
  readonly statusOptions: AssetStatus[] = ['Active', 'Under Maintenance', 'In Repair', 'Inactive'];
  readonly diagramRowLimit = DIAGRAM_ROW_LIMIT;

  // ===== Separate hierarchy views (review 4.5): Location / Organizational / Physical / Functional =====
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

  // ===== Hierarchy change history =====
  /** Shared for the session; new changes are added on top. */
  history: HierarchyChange[] = HIERARCHY_HISTORY;
  historyScope: 'selected' | 'all' = 'all';

  // Shared with Asset List (sub assets), kept for the session
  root: HierarchyNode = HIERARCHY_ROOT;
  expanded = new Set<number>();
  selectedId: number;
  treeSearch = '';

  checkedChildren = new Set<number>();
  openMenu: string | null = null;

  // Add / edit modal
  formOpen = false;
  editingNode: HierarchyNode | null = null;
  form: NodeForm = this.emptyForm(0);
  formSubmitted = false;

  // "+" action menu and Create Hierarchy Node modal
  addMenuOpen = false;
  nodeFormOpen = false;
  nodeForm: HierarchyNodeForm = this.emptyNodeForm(0);
  nodeFormSubmitted = false;
  readonly nodeKinds: GroupKind[] = ['site', 'building', 'area', 'floor', 'system'];

  // Move modal
  moveTarget: HierarchyNode | null = null;
  moveParentId: number | null = null;

  // Assign-assets modal
  assignOpen = false;
  assignSearch = '';
  assignChecked = new Set<number>();

  deleteTarget: HierarchyNode | null = null;

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  constructor(private readonly router: Router) {
    const chiller = this.findBy((n) => n.kind === 'asset' && n.type === 'Chiller') ?? this.root;
    this.selectedId = chiller.id;
    // Open the path to the first chiller plus each site.
    this.lineage(chiller.id).slice(0, -1).forEach((n) => this.expanded.add(n.id));
    this.root.children.forEach((site) => this.expanded.add(site.id));
    // New header site: a selection under another site goes back to "All Assets"
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        if (!this.selectedPath.every((n) => this.inScope(n))) this.selectedId = this.root.id;
      });
    });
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
    return VIEW_TREES[this.view === 'physical' ? 'location' : this.view];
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
    return parent ? `${parent.name}${parent.kind === 'asset' ? ' (' + parent.tag + ')' : ''}` : '–';
  }

  /** Physical level of a node in the editable tree: System → Equipment → Assembly; other levels are Location Master context. */
  physicalLevel(n: HierarchyNode): string {
    if (n.kind === 'system') return 'System';
    if (n.kind !== 'asset') return n.kind === 'root' ? 'Root' : `${KIND_LABELS[n.kind]} (Location context)`;
    return this.parentOf(n.id)?.kind === 'asset' ? 'Assembly / Sub-asset' : 'Equipment';
  }

  /** Register record for an asset node (department, site, area). */
  recordFor(n: HierarchyNode): AssetRecord | undefined {
    const t = n.tag.toUpperCase();
    return n.kind === 'asset' ? ASSET_RECORDS.find((r) => r.tag.toUpperCase() === t) : undefined;
  }

  /** Permanent internal asset_id (UUID), separate from the visible tag; deterministic for the demo. */
  internalId(tag: string): string {
    let h = 0x811c9dc5;
    for (const ch of tag) h = Math.imul(h ^ ch.charCodeAt(0), 16777619) >>> 0;
    const hex = (seed: number, len: number) => ((Math.imul(h ^ seed, 2654435761) >>> 0).toString(16).padStart(8, '0')).slice(0, len);
    return `${hex(1, 8)}-${hex(2, 4)}-4${hex(3, 3)}-a${hex(4, 3)}-${hex(5, 8)}${hex(6, 4)}`;
  }

  /** Text path of a node in the editable tree ("Riverside Plant › Production Block 1 › …"). */
  pathText(n: HierarchyNode): string {
    return this.lineage(n.id).slice(1).map((a) => a.name).join(' › ') || n.name;
  }

  /** Parent asset (not grouping level) of an asset node, or '–'. */
  parentAssetOf(n: HierarchyNode): string {
    const p = this.parentOf(n.id);
    return p && p.kind === 'asset' ? `${p.name} (${p.tag})` : '–';
  }

  // ===== Change history =====

  get historyRows(): HierarchyChange[] {
    if (this.view !== 'physical' || this.historyScope === 'all' || this.selected.kind === 'root') return this.history;
    const tags = new Set<string>();
    this.walk(this.selected, (x) => tags.add(x.tag.toUpperCase()));
    return this.history.filter((h) => tags.has(h.tag.toUpperCase()));
  }

  private logChange(n: HierarchyNode, change: HierarchyChange['change'], from: string, to: string, note: string, source: DataSource = 'FE'): void {
    const d = new Date();
    const pad = (v: number) => String(v).padStart(2, '0');
    const date = `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
    this.history.unshift({ date, tag: n.tag, name: n.name, change, hierarchy: 'Physical', from, to, by: 'You', note, source });
  }

  historyClass(change: HierarchyChange['change']): string {
    return 'hist--' + change.toLowerCase().replace(/\s+/g, '-');
  }

  // ===== Tree helpers =====

  /** Site nodes outside the header site are left out; other levels follow their site. */
  private inScope(n: HierarchyNode): boolean {
    return n.kind !== 'site' || this.siteScope.matches(n.name);
  }

  scopedChildren(n: HierarchyNode): HierarchyNode[] {
    return n.children.filter((c) => this.inScope(c));
  }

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

  find(id: number | null): HierarchyNode | null {
    return id === null ? null : this.findBy((n) => n.id === id);
  }

  parentOf(id: number): HierarchyNode | null {
    let parent: HierarchyNode | null = null;
    this.walk(this.root, (n, p) => {
      if (n.id === id) parent = p;
    });
    return parent;
  }

  /** Root-first chain from "All Assets" down to the node itself. */
  lineage(id: number): HierarchyNode[] {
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
    return (n.kind === 'asset' ? 1 : 0) + this.scopedChildren(n).reduce((sum, c) => sum + this.assetCount(c), 0);
  }

  nodeIcon(n: HierarchyNode, open = false) {
    if (n.kind === 'asset') return this.assetIcons[n.icon];
    if (n.isNew) return FolderPlus;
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
    if (!q) return this.scopedChildren(n);
    return this.scopedChildren(n).filter((c) => this.subtreeMatches(c, q));
  }

  private subtreeMatches(n: HierarchyNode, q: string): boolean {
    return this.matchesQuery(n, q) || n.children.some((c) => this.subtreeMatches(c, q));
  }

  private matchesQuery(n: HierarchyNode, q: string): boolean {
    return [n.name, n.tag, n.type, n.model].some((v) => v.toLowerCase().includes(q));
  }

  isMatch(n: HierarchyNode): boolean {
    const q = this.treeSearch.trim().toLowerCase();
    return !!q && this.matchesQuery(n, q);
  }

  get treeHasResults(): boolean {
    const q = this.treeSearch.trim().toLowerCase();
    return !q || this.matchesQuery(this.root, q) || this.visibleChildren(this.root).length > 0;
  }

  // ===== Diagram =====

  /** Top node of the diagram: the selection's site (the "All Assets" root is skipped unless selected). */
  get diagramRoot(): HierarchyNode {
    const path = this.selectedPath;
    return path.length > 1 ? path[1] : path[0];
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

    const children = this.scopedChildren(n);
    if (children.length <= DIAGRAM_ROW_LIMIT) return children;
    // Keep the on-path child visible when trimming.
    const onPath = children.find((c) => path.some((p) => p.id === c.id));
    const head = children.slice(0, DIAGRAM_ROW_LIMIT - 1);
    return onPath && !head.includes(onPath) ? [...head.slice(0, -1), onPath] : head;
  }

  hiddenDiagramChildren(n: HierarchyNode): number {
    const shown = this.diagramChildren(n).length;
    const index = this.selectedPath.findIndex((p) => p.id === n.id);
    return index >= this.selectedPath.length - 3 ? Math.max(0, this.scopedChildren(n).length - shown) : 0;
  }

  isOnPath(n: HierarchyNode): boolean {
    return this.selectedPath.some((p) => p.id === n.id);
  }

  // ===== Child assets table =====

  get children(): HierarchyNode[] {
    return this.scopedChildren(this.selected);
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

  toggleChild(id: number): void {
    if (this.checkedChildren.has(id)) this.checkedChildren.delete(id);
    else this.checkedChildren.add(id);
  }

  moveCheckedChildren(): void {
    const first = this.children.find((c) => this.checkedChildren.has(c.id));
    if (first) this.openMove(first);
  }

  statusClass(status: AssetStatus): string {
    return 'status--' + status.toLowerCase().replace(/\s+/g, '-');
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

  trackByViewId(_: number, n: ViewNode): string {
    return n.id;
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

  private emptyForm(parentId: number): NodeForm {
    return { kind: 'asset', name: '', tag: '', type: '', model: '', manufacturer: '', status: 'Active', parentId };
  }

  /**
   * Parents a node can be placed under, indented by depth. The node itself and its descendants are listed (marked)
   * so choosing one shows the circular-hierarchy validation message instead of silently disappearing.
   */
  get parentOptions(): { id: number; label: string }[] {
    const out: { id: number; label: string }[] = [];
    const editing = this.editingNode;
    const visit = (n: HierarchyNode, depth: number) => {
      const inside = !!editing && this.isInSubtree(n, editing);
      const mark = inside ? (n.id === editing?.id ? ' (this item)' : ' (descendant)') : '';
      out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name}${mark}` });
      n.children.forEach((c) => visit(c, depth + 1));
    };
    visit(this.root, 0);
    return out;
  }

  /** Circular parent-child check: a node can never be placed under itself or one of its own descendants. */
  cycleError(nodes: HierarchyNode[], parentId: number | null): string {
    const parent = this.find(parentId);
    if (!parent) return '';
    const hit = nodes.find((m) => this.isInSubtree(parent, m));
    if (!hit) return '';
    return parent.id === hit.id
      ? `Circular hierarchy not allowed: ${hit.name} cannot be its own parent.`
      : `Circular hierarchy not allowed: ${parent.name} (${parent.tag}) is a descendant of ${hit.name} (${hit.tag}). Choose a parent outside its branch.`;
  }

  get formCycleError(): string {
    return this.editingNode ? this.cycleError([this.editingNode], Number(this.form.parentId)) : '';
  }

  openEdit(n: HierarchyNode = this.selected): void {
    this.openMenu = null;
    if (n.kind === 'root') return;
    this.editingNode = n;
    this.form = {
      kind: n.kind,
      name: n.name,
      tag: n.tag,
      type: n.type,
      model: n.model,
      manufacturer: n.manufacturer,
      status: n.status,
      parentId: this.parentOf(n.id)?.id ?? this.root.id,
    };
    this.formSubmitted = false;
    this.formOpen = true;
  }

  isTagTaken(tag: string): boolean {
    const t = tag.trim().toUpperCase();
    return !!t && !!this.findBy((n) => n !== this.editingNode && n.tag.toUpperCase() === t);
  }

  get formValid(): boolean {
    const f = this.form;
    return !!f.name.trim() && !!f.tag.trim() && !this.isTagTaken(f.tag) && (f.kind !== 'asset' || !!f.type.trim()) && !this.formCycleError;
  }

  /** Saves the Edit form. New nodes are added through the Create Hierarchy Node form (saveNode). */
  saveForm(): void {
    this.formSubmitted = true;
    if (this.editingNode && this.formCycleError) {
      const p = this.find(Number(this.form.parentId));
      this.logChange(this.editingNode, 'Circular Link Blocked', this.editingNode.name, p ? `${p.name} (${p.tag})` : '–', this.formCycleError, 'BE');
    }
    if (!this.formValid || !this.editingNode) return;
    const f = this.form;
    const isAsset = f.kind === 'asset';
    const values = {
      kind: f.kind,
      name: f.name.trim(),
      tag: f.tag.trim().toUpperCase(),
      type: isAsset ? f.type.trim() : '',
      model: isAsset ? f.model.trim() : '',
      manufacturer: isAsset ? f.manufacturer.trim() : '',
      status: isAsset ? f.status : ('Active' as AssetStatus),
    };
    const parent = this.find(f.parentId) ?? this.root;

    const n = this.editingNode;
    const kindChanged = n.kind !== values.kind;
    const oldParent = this.parentOf(n.id);
    Object.assign(n, values);
    if (kindChanged) n.icon = n.kind === 'asset' ? this.guessIcon(n.type) : 'generic';
    this.reparent(n, parent);
    if (oldParent && oldParent.id !== parent.id) {
      this.logChange(n, 'Parent Changed', `${oldParent.name} (${oldParent.tag})`, `${parent.name} (${parent.tag})`, 'Parent changed in Edit. Assigned location is not changed by this.');
    } else {
      this.logChange(n, 'Node Edited', '–', '–', 'Name / tag / type details updated.');
    }
    this.showToast(`${n.name} updated.`);
    this.formOpen = false;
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

  private emptyNodeForm(parentId: number): HierarchyNodeForm {
    return { name: '', kind: 'system', parentId, code: '', description: '', status: 'Active' };
  }

  /** Nearest non-asset node at or above `n` - hierarchy nodes can only sit under other hierarchy nodes. */
  private nearestGroup(n: HierarchyNode): HierarchyNode {
    return [...this.lineage(n.id)].reverse().find((a) => a.kind !== 'asset') ?? this.root;
  }

  /** Opens the Create Hierarchy Node form under `parent` (or its nearest grouping node), optionally with a preset type. */
  openCreateNode(parent: HierarchyNode = this.selected, kind?: GroupKind): void {
    this.openMenu = null;
    const p = this.nearestGroup(parent);
    this.nodeForm = { ...this.emptyNodeForm(p.id), kind: kind ?? this.suggestKind(p) };
    this.nodeFormSubmitted = false;
    this.nodeFormOpen = true;
  }

  /** Sensible default level for a node created under `parent`. */
  private suggestKind(parent: HierarchyNode): GroupKind {
    switch (parent.kind) {
      case 'root': return 'site';
      case 'site': return 'building';
      case 'building': return 'floor';
      default: return 'system';
    }
  }

  /** Grouping nodes (no assets) a new hierarchy node can be placed under, indented by depth. */
  get nodeParentOptions(): { id: number; label: string }[] {
    const out: { id: number; label: string }[] = [];
    const visit = (n: HierarchyNode, depth: number) => {
      if (n.kind === 'asset') return;
      out.push({ id: n.id, label: `${'\u00a0\u00a0\u00a0'.repeat(depth)}${n.name}` });
      n.children.forEach((c) => visit(c, depth + 1));
    };
    visit(this.root, 0);
    return out;
  }

  /** "Riverside Plant / Production Block 1 / Zone A" preview of where the new node lands. */
  get nodePreview(): string {
    const parent = this.find(Number(this.nodeForm.parentId)) ?? this.root;
    const names = this.lineage(parent.id).slice(1).map((a) => a.name);
    names.push(this.nodeForm.name.trim() || 'New Node');
    return names.join(' / ');
  }

  get nodeFormValid(): boolean {
    const f = this.nodeForm;
    return !!f.name.trim() && !!f.code.trim() && !this.isCodeTaken(f.code) && !!this.find(Number(f.parentId));
  }

  isCodeTaken(code: string): boolean {
    const t = code.trim().toUpperCase();
    return !!t && !!this.findBy((n) => n.tag.toUpperCase() === t);
  }

  saveNode(): void {
    this.nodeFormSubmitted = true;
    if (!this.nodeFormValid) return;
    const f = this.nodeForm;
    const parent = this.find(Number(f.parentId)) ?? this.root;
    const created: HierarchyNode = {
      ...group(f.kind, f.name.trim(), f.code.trim().toUpperCase()),
      status: f.status,
      description: f.description.trim(),
      isNew: true,
    };
    parent.children.push(created);
    this.logChange(created, 'Node Created', '–', `${parent.name} (${parent.tag})`, `${KIND_LABELS[created.kind]} node created.`);
    this.nodeFormOpen = false;
    // Show the new node in place: clear any search that could hide it and open every level above it
    this.treeSearch = '';
    this.lineage(parent.id).forEach((a) => this.expanded.add(a.id));
    this.expanded.add(created.id);
    this.selectedId = created.id;
    setTimeout(() => document.querySelector('.tree-row.is-selected')?.scrollIntoView({ block: 'nearest', behavior: 'smooth' }));
    this.showToast(`${created.name} created under ${parent.name}. Use + > Add Existing Asset to place assets under it.`);
  }

  // ===== Move =====

  openMove(n: HierarchyNode): void {
    this.openMenu = null;
    this.moveTarget = n;
    this.moveParentId = this.parentOf(n.id)?.id ?? null;
  }

  /**
   * Destinations for a move. The moved nodes' own subtrees are listed (marked) so choosing one shows the
   * circular-hierarchy validation message.
   */
  get moveOptions(): { id: number; label: string }[] {
    const moving = this.movingNodes;
    const out: { id: number; label: string }[] = [];
    const visit = (n: HierarchyNode, depth: number) => {
      const inside = moving.some((m) => this.isInSubtree(n, m));
      const mark = inside ? (moving.some((m) => m.id === n.id) ? ' (moving item)' : ' (descendant)') : '';
      out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name}${mark}` });
      n.children.forEach((c) => visit(c, depth + 1));
    };
    visit(this.root, 0);
    return out;
  }

  get moveCycleError(): string {
    return this.moveParentId !== null && this.moveParentId > 0 ? this.cycleError(this.movingNodes, this.moveParentId) : '';
  }

  /** The move modal acts on all checked child rows when the target is one of them. */
  get movingNodes(): HierarchyNode[] {
    const t = this.moveTarget;
    if (!t) return [];
    const checked = this.children.filter((c) => this.checkedChildren.has(c.id));
    return checked.some((c) => c.id === t.id) ? checked : [t];
  }

  /**
   * Registered assets (asset register) not in the hierarchy yet, as Move destinations:
   * "HVAC Chiller 120 TR (AST-0004) · HVAC · Chiller". Their option id is the negative register id.
   */
  get registeredMoveOptions(): { id: number; label: string }[] {
    return ASSET_RECORDS.filter((a) => !this.hierarchyNodeForAsset(a))
      .map((a) => ({ id: -a.id, label: [`${a.name} (${a.tag})`, a.category, a.type].filter(Boolean).join(' · ') }))
      .sort((x, y) => x.label.localeCompare(y.label));
  }

  /** The hierarchy asset with the registered asset's tag, if it is already in the hierarchy. */
  private hierarchyNodeForAsset(a: AssetRecord): HierarchyNode | null {
    const tag = a.tag.trim().toUpperCase();
    return this.findBy((n) => n.kind === 'asset' && n.tag.toUpperCase() === tag);
  }

  confirmMove(): void {
    const reg = this.moveParentId !== null && this.moveParentId < 0 ? ASSET_RECORDS.find((a) => a.id === -this.moveParentId!) : undefined;
    if (reg) {
      this.moveUnderRegistered(reg);
      return;
    }
    const dest = this.find(this.moveParentId);
    if (!dest || this.moveCycleError) return;
    const nodes = this.movingNodes;
    nodes.forEach((n) => {
      const from = this.parentOf(n.id);
      if (from && from.id !== dest.id) {
        this.logChange(n, 'Parent Changed', `${from.name} (${from.tag})`, `${dest.name} (${dest.tag})`, 'Moved in the hierarchy. Assigned location is not changed by this.');
      }
      this.reparent(n, dest);
    });
    this.expanded.add(dest.id);
    this.checkedChildren.clear();
    this.moveTarget = null;
    this.showToast(nodes.length === 1 ? `${nodes[0].name} moved to ${dest.name}.` : `${nodes.length} items moved to ${dest.name}.`);
  }

  /** Adds the registered asset to the hierarchy (top level, as an asset), then moves the items under it. */
  private moveUnderRegistered(reg: AssetRecord): void {
    const nodes = this.movingNodes;
    this.moveTarget = null;
    this.checkedChildren.clear();
    if (!nodes.length) return;
    const created: HierarchyNode = { ...registeredAsset(reg), isNew: true };
    this.root.children.push(created);
    nodes.forEach((n) => this.reparent(n, created));
    this.expanded.add(created.id);
    this.showToast(nodes.length === 1 ? `${nodes[0].name} moved to ${reg.name}.` : `${nodes.length} items moved to ${reg.name}.`);
  }

  private reparent(n: HierarchyNode, dest: HierarchyNode): void {
    const current = this.parentOf(n.id);
    if (!current || current.id === dest.id || this.isInSubtree(dest, n)) return;
    current.children.splice(current.children.indexOf(n), 1);
    dest.children.push(n);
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

  toggleAssign(id: number): void {
    if (this.assignChecked.has(id)) this.assignChecked.delete(id);
    else this.assignChecked.add(id);
  }

  confirmAssign(): void {
    const sel = this.selected;
    const nodes = [...this.assignChecked].map((id) => this.find(id)).filter((n): n is HierarchyNode => !!n);
    // Never move a node underneath itself.
    nodes.filter((n) => !this.isInSubtree(sel, n)).forEach((n) => {
      const from = this.parentOf(n.id);
      if (from) this.logChange(n, 'Parent Changed', `${from.name} (${from.tag})`, `${sel.name} (${sel.tag})`, 'Assigned under a new parent.');
      this.reparent(n, sel);
    });
    this.expanded.add(sel.id);
    this.assignOpen = false;
    this.showToast(`${nodes.length} asset${nodes.length === 1 ? '' : 's'} assigned to ${sel.name}.`);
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
    if (!n) return;
    const parent = this.parentOf(n.id);
    if (parent) {
      this.logChange(n, 'Node Removed', `${parent.name} (${parent.tag})`, '–', 'Removed from the hierarchy (asset record itself is kept).');
      parent.children.splice(parent.children.indexOf(n), 1);
      if (this.selectedId === n.id) this.selectedId = parent.id;
    }
    this.checkedChildren.delete(n.id);
    this.deleteTarget = null;
    this.showToast(`${n.name} removed from the hierarchy.`);
  }

  // ===== Export =====

  exportCsv(): void {
    this.openMenu = null;
    const rows: string[][] = [['Path', 'Level', 'Name', 'Tag / Code', 'Type', 'Model', 'Manufacturer', 'Status']];
    this.walk(this.root, (n) => {
      if (n.kind === 'root') return;
      const path = this.lineage(n.id).slice(1, -1).map((a) => a.name).join(' > ');
      rows.push([path, KIND_LABELS[n.kind], n.name, n.tag, n.type, n.model, n.manufacturer, n.kind === 'asset' ? n.status : '']);
    });
    const escape = (v: string) => (/[",\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v);
    const blob = new Blob([rows.map((r) => r.map(escape).join(',')).join('\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'asset-hierarchy.csv';
    link.click();
    URL.revokeObjectURL(url);
  }

  trackById(_: number, n: HierarchyNode): number {
    return n.id;
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 2800);
  }
}
