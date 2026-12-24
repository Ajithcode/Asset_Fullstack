import { Component, DestroyRef, HostListener, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  AirVent,
  Archive,
  Armchair,
  BatteryCharging,
  BellRing,
  Box,
  Boxes,
  Car,
  Cctv,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  ChevronUp,
  ChevronsUpDown,
  CircuitBoard,
  Cog,
  Container,
  Copy,
  Cpu,
  Drill,
  EllipsisVertical,
  ExternalLink,
  Eye,
  Fan,
  FileStack,
  FileText,
  Flame,
  Folder,
  FolderOpen,
  Forklift,
  Gauge,
  Hammer,
  ImageUp,
  Inbox,
  Info,
  KeyRound,
  Laptop,
  Link2,
  ListTree,
  Lock,
  Monitor,
  Network,
  Package,
  Plus,
  Power,
  PowerOff,
  Printer,
  Ruler,
  Search,
  Server,
  ShieldCheck,
  Snowflake,
  SquarePen,
  ToggleRight,
  Trash2,
  Truck,
  Wind,
  Workflow,
  Wrench,
  X,
  Zap,
} from 'lucide-angular';
import { Observable, finalize, forkJoin } from 'rxjs';
import {
  AssetCategory, AssetCategoryService, AssetCategorySummary, AssetCategoryTemplates, CATEGORY_FIELD_TYPES,
  CategoryFieldType, CategoryStatus,
} from '../services/asset-category/asset-category';
import { AppAssetModel, AppAssetType, AssetTypesModelsService } from '../asset-types-models/asset-types-models.service';
import { FilterSelect, FilterSelectOption } from '../shared/filter-select/filter-select';
import { pushToast } from 'shared-ui';

type DetailTab = 'subcategories' | 'types' | 'fields' | 'attributes' | 'defaults' | 'assets';
type TemplateKey = keyof AssetCategoryTemplates;
/** Where a value comes from: entered here, picked from another module's master, or produced by the backend. */
type DataSource = 'FE' | 'LM' | 'BE';
type CategoryIconKey = keyof AssetCategories['categoryIcons'];

/** Asset type mapped to a category (GET /api/asset-category-types), with its models (GET /api/asset-models). */
interface LinkedType {
  id: string;
  name: string;
  code: string;
  icon: CategoryIconKey;
  /** Registered assets of the type (API assetCount); null is shown as "–". */
  assets: number | null;
  models: number;
  modelNames: string[];
  manufacturers: string[];
}

interface CategoryNode {
  id: string;
  name: string;
  code: string;
  description: string;
  status: CategoryStatus;
  icon: CategoryIconKey;
  /** Image URL saved on the category; the icon is shown when absent. */
  image?: string;
  /** Registered assets classified directly under this category (API assetCount). */
  ownAssets: number;
  /** Fields / attributes defined on this category itself (the API also lists inherited ones). */
  ownFieldCount: number;
  ownAttributeCount: number;
  children: CategoryNode[];
  types: LinkedType[];
  numberingRule?: string;
  templates: Partial<Record<TemplateKey, string>>;
  /** The record as last loaded, for PUTs that change one thing. */
  record: AssetCategory;
}

interface CategoryForm {
  name: string;
  code: string;
  parentId: string | null;
  description: string;
  status: CategoryStatus;
}

/** A custom field or attribute row with where it is defined (own or inherited from a parent). */
interface Inherited<T> {
  item: T;
  from: string;
  inherited: boolean;
}

interface FieldItem {
  id: string;
  name: string;
  type: string;
  required: boolean;
  definedOnCategoryId: string;
}

interface AttributeItem {
  id: string;
  name: string;
  unit: string;
  example: string;
  definedOnCategoryId: string;
}

const EMPTY_FORM: CategoryForm = { name: '', code: '', parentId: null, description: '', status: 'Active' };
const MAX_IMAGE_BYTES = 2 * 1024 * 1024;
const TEMPLATE_KEYS: TemplateKey[] = ['registration', 'maintenance', 'inspection'];

/** Keyword → icon, so categories and types from the API get a fitting icon. First match wins. */
const ICON_KEYWORDS: [RegExp, string][] = [
  [/generat|power/i, 'generator'], [/transformer/i, 'transformer'], [/\bups\b/i, 'ups'], [/switchgear/i, 'switchgear'],
  [/panel/i, 'panel'], [/chiller|hvac|cooling/i, 'chiller'], [/ahu|air handling/i, 'ahu'], [/split|\bac\b|air con/i, 'ac'],
  [/vrf/i, 'vrf'], [/forklift|material handling/i, 'forklift'], [/conveyor/i, 'conveyor'], [/crane/i, 'crane'],
  [/pallet/i, 'pallet'], [/motor/i, 'motor'], [/compressor/i, 'compressor'], [/pump/i, 'pump'], [/laptop|notebook/i, 'laptop'],
  [/desktop|monitor|workstation/i, 'desktop'], [/server/i, 'server'], [/network|switch|router/i, 'network'],
  [/printer|scanner/i, 'printer'], [/\bit\b|computer|cpu/i, 'it'], [/cctv|camera/i, 'cctv'], [/alarm/i, 'alarm'],
  [/access/i, 'access'], [/fire/i, 'fire'], [/security|safety/i, 'security'], [/cabinet|storage/i, 'cabinet'],
  [/furniture|chair|desk/i, 'furniture'], [/truck|van/i, 'truck'], [/vehicle|car|fleet/i, 'vehicle'], [/drill|power tool/i, 'drill'],
  [/measur|instrument|gauge|meter/i, 'gauge'], [/tool/i, 'tools'], [/machin|equipment/i, 'machinery'],
];

function toStatus(status: string | null | undefined): CategoryStatus {
  return status?.trim().toLowerCase() === 'inactive' ? 'Inactive' : 'Active';
}

@Component({
  selector: 'app-asset-categories',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, FilterSelect],
  templateUrl: './asset-categories.html',
  styleUrl: './asset-categories.css',
})
export class AssetCategories {
  readonly icons = {
    Boxes, Check, ChevronDown, ChevronLeft, ChevronRight, ChevronUp, ChevronsUpDown, Copy, EllipsisVertical, ExternalLink,
    Eye, FileStack, FileText, Folder, FolderOpen, ImageUp, Inbox, Info, Link2, ListTree, Lock, Plus, Power, PowerOff,
    Search, SquarePen, Trash2, Workflow, X,
  };

  /** Legend for the data-source tags shown on fields and columns. */
  readonly dataSources: { code: DataSource; label: string; hint: string }[] = [
    { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured on this screen' },
    { code: 'LM', label: 'Linked Master', hint: "Selected from another module's master" },
    { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated' },
  ];

  readonly templateKeys: { key: TemplateKey; label: string; source: DataSource; owner: string }[] = [
    { key: 'registration', label: 'Default Registration Template', source: 'FE', owner: 'Asset Registration' },
    { key: 'maintenance', label: 'Default Maintenance Template', source: 'LM', owner: 'from Maintenance' },
    { key: 'inspection', label: 'Default Inspection Template', source: 'LM', owner: 'from Inspection' },
  ];
  readonly tokenType = '{TYPE}';
  readonly tokenCat = '{CAT}';

  readonly categoryIcons = {
    machinery: Wrench,
    generator: Zap,
    transformer: Cog,
    ups: BatteryCharging,
    switchgear: ToggleRight,
    panel: CircuitBoard,
    chiller: Snowflake,
    ahu: Fan,
    ac: AirVent,
    vrf: Wind,
    forklift: Forklift,
    conveyor: Package,
    crane: Container,
    pallet: Boxes,
    motor: Cog,
    compressor: Gauge,
    pump: Cog,
    it: Cpu,
    laptop: Laptop,
    desktop: Monitor,
    server: Server,
    network: Network,
    printer: Printer,
    security: ShieldCheck,
    cctv: Cctv,
    alarm: BellRing,
    access: KeyRound,
    fire: Flame,
    furniture: Armchair,
    cabinet: Archive,
    vehicle: Car,
    truck: Truck,
    tools: Hammer,
    drill: Drill,
    gauge: Ruler,
    other: Box,
  };

  readonly fieldTypes: CategoryFieldType[] = CATEGORY_FIELD_TYPES;
  /** How the API's field types are shown (the API calls the yes/no type "Checkbox"). */
  readonly fieldTypeLabels: Record<CategoryFieldType, string> = {
    Text: 'Text', Number: 'Number', Date: 'Date', Dropdown: 'Dropdown', Checkbox: 'Yes / No',
  };
  readonly pageSizeOptions = [10, 25, 50];

  private readonly api = inject(AssetCategoryService);
  private readonly typesApi = inject(AssetTypesModelsService);
  private readonly destroyRef = inject(DestroyRef);

  tree: CategoryNode[] = [];
  loading = false;
  loadError = '';
  saving = false;
  expanded = new Set<string>();
  selectedId: string | null = null;
  treeSearch = '';
  /** Asset Type filter (GET /api/asset-categories/asset-types); '' shows every category. */
  assetTypeFilter = '';
  assetTypeOptions: FilterSelectOption[] = [];
  /** Cards above the page (GET /api/asset-categories/summary); null until loaded. */
  summary: AssetCategorySummary | null = null;

  /** Asset types and models (Asset Types & Models master), grouped onto categories on load. */
  private types: AppAssetType[] = [];
  private models: AppAssetModel[] = [];

  // Details form (read-only until "Edit")
  editing = false;
  detailForm: CategoryForm = { ...EMPTY_FORM };
  submitted = false;

  activeTab: DetailTab = 'subcategories';

  // Subcategories table
  subSearch = '';
  subStatus: '' | CategoryStatus = '';
  subSortDir: 'asc' | 'desc' | null = null;
  page = 1;
  pageSize = 10;
  selectedRows = new Set<string>();
  openMenuId: string | null = null;

  // Add-category modal
  modalOpen = false;
  modalForm: CategoryForm = { ...EMPTY_FORM };
  modalSubmitted = false;
  modalCodeTouched = false;

  // Add custom field / attribute inline rows
  newField: { name: string; type: CategoryFieldType; required: boolean } = { name: '', type: 'Text', required: false };
  newAttribute = { name: '', unit: '', example: '' };

  numberingDraft = '';

  deleteTarget: CategoryNode | null = null;

  constructor(private readonly router: Router) {
    this.loadCategories();
  }

  // ===== Loading =====

  /**
   * GET /api/asset-categories (+ asset types and models) and build the tree from parentCategoryId.
   * Keeps the selection and open branches where they still exist; `selectId` picks a category after a save.
   */
  loadCategories(selectId?: string): void {
    this.loading = true;
    this.loadError = '';
    this.loadSummaryAndTypes();
    forkJoin({ rows: this.api.getAll(), types: this.typesApi.getTypes(), models: this.typesApi.getModels() })
      .pipe(finalize(() => (this.loading = false)), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ rows, types, models }) => {
          const firstLoad = !this.tree.length;
          this.types = types ?? [];
          this.models = models ?? [];
          this.tree = this.buildTree(rows ?? []);
          if (selectId) this.selectedId = selectId;
          if (!this.find(this.selectedId)) this.selectedId = this.tree[0]?.id ?? null;
          if (firstLoad && this.tree[0]) {
            // Open the first branch, as in the design.
            this.expanded.add(this.tree[0].id);
            this.tree[0].children.filter((c) => c.children.length).forEach((c) => this.expanded.add(c.id));
          }
          if (this.selectedId) this.lineage(this.selectedId).slice(0, -1).forEach((a) => this.expanded.add(a.id));
          [...this.expanded].forEach((id) => !this.find(id) && this.expanded.delete(id));
          [...this.selectedRows].forEach((id) => !this.find(id) && this.selectedRows.delete(id));
          if (!this.editing) this.loadDetailForm();
        },
        error: (err) => (this.loadError = this.api.errorMessage(err, 'Could not load asset categories.')),
      });
  }

  /** Summary cards and Asset Type choices; reloaded with the tree so they follow every save. */
  private loadSummaryAndTypes(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (summary) => (this.summary = summary),
      error: (err) => this.showToast(this.api.errorMessage(err, 'Could not load the category summary.')),
    });
    this.api.assetTypes().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (types) => {
        this.assetTypeOptions = (types ?? []).map((t) => ({ value: t, label: t }));
        if (this.assetTypeFilter && !types?.some((t) => t.toLowerCase() === this.assetTypeFilter.toLowerCase())) this.assetTypeFilter = '';
      },
      error: (err) => this.showToast(this.api.errorMessage(err, 'Could not load asset types.')),
    });
  }

  private buildTree(rows: AssetCategory[]): CategoryNode[] {
    const nodes = new Map<string, CategoryNode>();
    for (const r of rows) nodes.set(r.id, this.toNode(r));
    const roots: CategoryNode[] = [];
    for (const r of rows) {
      const n = nodes.get(r.id)!;
      const parent = r.parentCategoryId ? nodes.get(r.parentCategoryId) : undefined;
      // A missing parent (e.g. deleted) leaves the category at the top level rather than hiding it.
      (parent ? parent.children : roots).push(n);
    }
    const byName = (list: CategoryNode[]) => {
      list.sort((a, b) => a.name.localeCompare(b.name));
      list.forEach((n) => byName(n.children));
    };
    byName(roots);
    return roots;
  }

  private iconFor(...texts: (string | null | undefined)[]): CategoryIconKey {
    for (const text of texts) {
      if (!text) continue;
      if (text in this.categoryIcons) return text as CategoryIconKey;
      const hit = ICON_KEYWORDS.find(([re]) => re.test(text))?.[1];
      if (hit) return hit as CategoryIconKey;
    }
    return 'other';
  }

  private toNode(r: AssetCategory): CategoryNode {
    const templates: Partial<Record<TemplateKey, string>> = {};
    for (const key of TEMPLATE_KEYS) {
      const value = r.templates?.[key]?.trim();
      if (value) templates[key] = value;
    }
    return {
      id: r.id,
      name: r.name,
      code: r.code,
      description: r.description ?? '',
      status: toStatus(r.status),
      icon: this.iconFor(r.icon, r.name, r.parentCategoryName),
      image: r.imageUrl || undefined,
      ownAssets: r.assetCount ?? 0,
      ownFieldCount: (r.customFields ?? []).filter((f) => !f.inherited).length,
      ownAttributeCount: (r.attributes ?? []).filter((a) => !a.inherited).length,
      children: [],
      types: this.types.filter((t) => t.categoryId === r.id).map((t) => this.toLinkedType(t)),
      numberingRule: r.numberingRule?.trim() || undefined,
      templates,
      record: r,
    };
  }

  private toLinkedType(t: AppAssetType): LinkedType {
    const models = this.models.filter((m) => m.assetTypeId === t.id);
    const manufacturers = [...new Set(models.map((m) => m.manufacturer.trim()).filter(Boolean))].sort((a, b) => a.localeCompare(b));
    return {
      id: t.id,
      name: t.name,
      code: t.code,
      icon: this.iconFor(t.name),
      assets: t.assetCount,
      models: models.length || t.modelCount,
      modelNames: models.map((m) => m.name),
      manufacturers,
    };
  }

  /** Runs a write, then reloads; shows the API's message on failure. */
  private write<T>(call: Observable<T>, success: (result: T) => string, selectId?: string, after?: (result: T) => void): void {
    this.saving = true;
    call.pipe(finalize(() => (this.saving = false)), takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => {
        after?.(result);
        this.showToast(success(result));
        this.loadCategories(selectId);
      },
      error: (err) => this.showToast(this.api.errorMessage(err, 'Something went wrong. Please try again.')),
    });
  }

  // ===== Tree helpers =====

  private walk(nodes: CategoryNode[], fn: (n: CategoryNode, parent: CategoryNode | null) => void, parent: CategoryNode | null = null): void {
    for (const n of nodes) {
      fn(n, parent);
      this.walk(n.children, fn, n);
    }
  }

  private find(id: string | null): CategoryNode | null {
    let found: CategoryNode | null = null;
    if (id === null) return null;
    this.walk(this.tree, (n) => {
      if (n.id === id) found = n;
    });
    return found;
  }

  private parentOf(id: string): CategoryNode | null {
    let parent: CategoryNode | null = null;
    this.walk(this.tree, (n, p) => {
      if (n.id === id) parent = p;
    });
    return parent;
  }

  /** Root-first chain of ancestors, including the node itself. */
  private lineage(id: string | null): CategoryNode[] {
    const chain: CategoryNode[] = [];
    let current = this.find(id);
    while (current) {
      chain.unshift(current);
      current = this.parentOf(current.id);
    }
    return chain;
  }

  /** Assets registered under the category and all of its subcategories. */
  assetCount(n: CategoryNode): number {
    return n.ownAssets + n.children.reduce((sum, c) => sum + this.assetCount(c), 0);
  }

  /** The selected category; null only while nothing is loaded. */
  get selected(): CategoryNode | null {
    return this.find(this.selectedId) ?? this.tree[0] ?? null;
  }

  get selectedPath(): string {
    return this.lineage(this.selected?.id ?? null).map((n) => n.name).join(' › ');
  }

  get selectedParentName(): string {
    const n = this.selected;
    return (n && this.parentOf(n.id)?.name) || '— None (top-level) —';
  }

  /** Parent picker for the details form: every category except the selection and its descendants. */
  get moveParentOptions(): { id: string; label: string }[] {
    const blocked = new Set<string>();
    const n = this.selected;
    if (n) this.walk([n], (c) => blocked.add(c.id));
    return this.parentOptions.filter((o) => !blocked.has(o.id));
  }

  /** Every category as a flat, indented list for the "Parent Category" picker. */
  get parentOptions(): { id: string; label: string }[] {
    const out: { id: string; label: string }[] = [];
    const visit = (nodes: CategoryNode[], depth: number) => {
      for (const n of nodes) {
        out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name}` });
        visit(n.children, depth + 1);
      }
    };
    visit(this.tree, 0);
    return out;
  }

  /**
   * Classification structure, illustrated with the selected category's own lineage, its first asset type and
   * that type's first model. Levels with nothing recorded show "–".
   */
  get classificationChain(): { level: string; example: string; owner: string; here: boolean }[] {
    const chain = this.lineage(this.selected?.id ?? null);
    const firstType = this.selected ? this.typesUnder(this.selected)[0]?.type : undefined;
    return [
      { level: 'Category', example: chain[0]?.name ?? '–', owner: 'Asset Categories', here: true },
      { level: 'Subcategory', example: chain[1]?.name ?? chain[0]?.children[0]?.name ?? '–', owner: 'Asset Categories', here: true },
      { level: 'Asset Type', example: firstType?.name ?? '–', owner: 'Asset Types & Models', here: false },
      { level: 'Manufacturer', example: firstType?.manufacturers[0] ?? '–', owner: 'Manufacturer Master', here: false },
      { level: 'Model', example: firstType?.modelNames[0] ?? '–', owner: 'Model Master', here: false },
      { level: 'Asset', example: '–', owner: 'Asset Registration', here: false },
    ];
  }

  // ===== Tree interaction =====

  isExpanded(n: CategoryNode): boolean {
    return this.treeSearch.trim() || this.assetTypeFilter ? true : this.expanded.has(n.id);
  }

  toggleExpand(n: CategoryNode, event?: Event): void {
    event?.stopPropagation();
    if (this.expanded.has(n.id)) this.expanded.delete(n.id);
    else this.expanded.add(n.id);
  }

  selectCategory(n: CategoryNode): void {
    if (this.editing && n.id !== this.selectedId && !confirm('Discard unsaved changes to this category?')) return;
    this.selectedId = n.id;
    this.lineage(n.id).slice(0, -1).forEach((a) => this.expanded.add(a.id));
    this.editing = false;
    this.activeTab = 'subcategories';
    this.subSearch = '';
    this.subStatus = '';
    this.page = 1;
    this.selectedRows.clear();
    this.numberingDraft = '';
    this.loadDetailForm();
  }

  /** Nodes to render while searching / filtering: matches plus the ancestors needed to reach them. */
  visibleChildren(nodes: CategoryNode[]): CategoryNode[] {
    const q = this.treeSearch.trim().toLowerCase();
    if (!q && !this.assetTypeFilter) return nodes;
    return nodes.filter((n) => this.subtreeMatches(n, q));
  }

  /** Search (name / code) and Asset Type both apply; a node stays when it or a descendant matches both. */
  private subtreeMatches(n: CategoryNode, q: string): boolean {
    return this.nodeMatches(n, q) || n.children.some((c) => this.subtreeMatches(c, q));
  }

  private nodeMatches(n: CategoryNode, q: string): boolean {
    const text = !q || n.name.toLowerCase().includes(q) || n.code.toLowerCase().includes(q);
    return text && this.typeMatches(n);
  }

  /** Same rule as the API's assetType filter: the category's details name the type (case-insensitive). */
  private typeMatches(n: CategoryNode): boolean {
    if (!this.assetTypeFilter) return true;
    return (n.record.details?.assetType ?? '').trim().toLowerCase() === this.assetTypeFilter.toLowerCase();
  }

  isMatch(n: CategoryNode): boolean {
    const q = this.treeSearch.trim().toLowerCase();
    if (!q && !this.assetTypeFilter) return false;
    return this.nodeMatches(n, q);
  }

  get treeHasResults(): boolean {
    return this.visibleChildren(this.tree).length > 0;
  }

  // ===== Category details =====

  private loadDetailForm(): void {
    const n = this.selected;
    this.detailForm = n
      ? { name: n.name, code: n.code, parentId: this.parentOf(n.id)?.id ?? null, description: n.description, status: n.status }
      : { ...EMPTY_FORM };
    this.submitted = false;
  }

  startEdit(): void {
    if (!this.selected) return;
    this.loadDetailForm();
    this.editing = true;
  }

  cancelEdit(): void {
    this.editing = false;
    this.loadDetailForm();
  }

  /** PUT /api/asset-categories/{id}: name, code, parent (move), description and status. */
  saveDetails(): void {
    this.submitted = true;
    const n = this.selected;
    if (!n || this.saving) return;
    const error = this.validate(this.detailForm, n.id);
    if (error) {
      this.showToast(error);
      return;
    }
    const f = this.detailForm;
    // Moving into its own subtree is not offered by the picker; guard anyway.
    const target = this.find(f.parentId);
    const parentId = target && !this.lineage(target.id).some((a) => a.id === n.id) ? target.id : f.parentId === null ? null : this.parentOf(n.id)?.id ?? null;
    this.write(
      this.api.update(n.id, {
        ...this.api.toUpdateRequest(n.record),
        parentCategoryId: parentId,
        name: f.name.trim(),
        code: f.code.trim().toUpperCase(),
        description: f.description.trim() || null,
        status: f.status,
      }),
      (saved) => `${saved.name} updated.`,
      n.id,
      () => {
        this.editing = false;
        if (parentId) this.expanded.add(parentId);
      },
    );
  }

  isCodeTaken(code: string, exceptId: string | null): boolean {
    const c = code.trim().toUpperCase();
    let taken = false;
    this.walk(this.tree, (n) => {
      if (n.id !== exceptId && n.code.toUpperCase() === c) taken = true;
    });
    return !!c && taken;
  }

  private validate(form: CategoryForm, exceptId: string | null): string | null {
    if (!form.name.trim()) return 'Category name is required.';
    if (!form.code.trim()) return 'Category code is required.';
    if (this.isCodeTaken(form.code, exceptId)) return `Code "${form.code.trim().toUpperCase()}" is already used by another category.`;
    return null;
  }

  /** Uploads to the media service, then saves the returned URL on the category (PUT). */
  onImageSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const n = this.selected;
    if (!file || !n || this.saving) return;
    if (!['image/jpeg', 'image/png'].includes(file.type)) {
      this.showToast('Please choose a JPG or PNG image.');
      return;
    }
    if (file.size > MAX_IMAGE_BYTES) {
      this.showToast('Image must be 2 MB or smaller.');
      return;
    }
    this.saving = true;
    this.api.uploadImage(file).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (url) => {
        this.saving = false;
        this.write(this.api.update(n.id, { ...this.api.toUpdateRequest(n.record), imageUrl: url }), () => 'Category image updated.', n.id);
      },
      error: (err) => {
        this.saving = false;
        this.showToast(this.api.errorMessage(err, 'Could not upload the image.'));
      },
    });
  }

  removeImage(): void {
    const n = this.selected;
    if (!n || this.saving) return;
    this.write(this.api.update(n.id, { ...this.api.toUpdateRequest(n.record), imageUrl: null }), () => 'Category image removed.', n.id);
  }

  // ===== Duplicate =====

  /**
   * POST /api/asset-categories/{id}/duplicate with no name/code: the API names the copy "Copy of …" / "…-COPY"
   * (numbered when taken) and copies details, custom fields and attributes, not child categories.
   */
  duplicate(n: CategoryNode | null, event?: Event): void {
    event?.stopPropagation();
    this.openMenuId = null;
    if (!n || this.saving) return;
    this.write(this.api.duplicate(n.id), (copy) => `${n.name} duplicated as ${copy.name}.`, undefined, (copy) => {
      this.editing = false;
      this.selectedId = copy.id;
    });
  }

  // ===== Delete =====

  /** Why a category cannot be deleted (the API refuses it), or null when deletion is allowed. */
  deleteBlockReason(n: CategoryNode | null): string | null {
    if (!n) return null;
    const assets = this.assetCount(n);
    if (assets > 0) return `In use by ${assets.toLocaleString()} asset${assets === 1 ? '' : 's'}. Reassign them before deleting.`;
    const subs = n.children.length;
    if (subs > 0) return `Has ${subs} subcategor${subs === 1 ? 'y' : 'ies'}. Move or delete ${subs === 1 ? 'it' : 'them'} first.`;
    const types = this.typesUnder(n).length;
    if (types > 0) return `${types} asset type${types === 1 ? ' is' : 's are'} mapped here. Re-map ${types === 1 ? 'it' : 'them'} in Asset Types & Models first.`;
    return null;
  }

  askDelete(n: CategoryNode | null): void {
    this.openMenuId = null;
    if (!n) return;
    const reason = this.deleteBlockReason(n);
    if (reason) {
      this.showToast(`${n.name} cannot be deleted. ${reason}`);
      return;
    }
    this.deleteTarget = n;
  }

  /** DELETE /api/asset-categories/{id} */
  confirmDelete(): void {
    const target = this.deleteTarget;
    if (!target || this.saving) return;
    const parent = this.parentOf(target.id);
    const wasSelected = this.lineage(this.selected?.id ?? null).some((a) => a.id === target.id);
    this.write(
      this.api.delete(target.id),
      () => `${target.name} deleted.`,
      wasSelected ? parent?.id : undefined,
      () => {
        this.deleteTarget = null;
        this.selectedRows.delete(target.id);
        if (wasSelected) {
          this.editing = false;
          this.selectedId = parent?.id ?? null;
        }
      },
    );
  }

  // ===== Add category modal =====

  openAddModal(parentId: string | null): void {
    this.modalForm = { ...EMPTY_FORM, parentId };
    this.modalSubmitted = false;
    this.modalCodeTouched = false;
    this.modalOpen = true;
  }

  closeModal(): void {
    this.modalOpen = false;
  }

  /** Suggests a code from the name until the user types their own. */
  onModalNameChange(): void {
    if (this.modalCodeTouched) return;
    const words = this.modalForm.name.trim().split(/\s+/).filter(Boolean);
    this.modalForm.code = (words.length > 1 ? words.map((w) => w[0]).join('') : (words[0] ?? '').slice(0, 3)).toUpperCase().replace(/[^A-Z0-9]/g, '');
  }

  /** POST /api/asset-categories */
  saveModal(): void {
    this.modalSubmitted = true;
    if (this.validate(this.modalForm, null) || this.saving) return;
    const f = this.modalForm;
    const parent = this.find(f.parentId);
    this.write(
      this.api.create({
        parentCategoryId: parent?.id ?? null,
        name: f.name.trim(),
        code: f.code.trim().toUpperCase(),
        description: f.description.trim() || null,
        status: f.status,
      }),
      (created) => `${created.name} added${parent ? ` under ${parent.name}` : ''}.`,
      undefined,
      (created) => {
        this.modalOpen = false;
        this.modalCodeTouched = false;
        if (parent) this.expanded.add(parent.id);
        // Stay on the parent so the new subcategory shows in its table; a new top-level category gets selected.
        if (!parent) {
          this.editing = false;
          this.selectedId = created.id;
        }
      },
    );
  }

  // ===== Subcategories tab =====

  get filteredSubs(): CategoryNode[] {
    const q = this.subSearch.trim().toLowerCase();
    let rows = (this.selected?.children ?? []).filter(
      (c) =>
        (!q || [c.name, c.code, c.description].some((v) => v.toLowerCase().includes(q))) &&
        (!this.subStatus || c.status === this.subStatus),
    );
    if (this.subSortDir) {
      const dir = this.subSortDir === 'asc' ? 1 : -1;
      rows = [...rows].sort((a, b) => a.name.localeCompare(b.name) * dir);
    }
    return rows;
  }

  get pageSubs(): CategoryNode[] {
    const start = (this.page - 1) * this.pageSize;
    return this.filteredSubs.slice(start, start + this.pageSize);
  }

  get totalPages(): number {
    return Math.max(1, Math.ceil(this.filteredSubs.length / this.pageSize));
  }

  get rangeStart(): number {
    return this.filteredSubs.length ? (this.page - 1) * this.pageSize + 1 : 0;
  }

  get rangeEnd(): number {
    return Math.min(this.page * this.pageSize, this.filteredSubs.length);
  }

  get pageList(): number[] {
    return Array.from({ length: this.totalPages }, (_, i) => i + 1);
  }

  goToPage(p: number): void {
    if (p >= 1 && p <= this.totalPages) this.page = p;
  }

  onSubFilterChange(): void {
    this.page = 1;
  }

  toggleSubSort(): void {
    this.subSortDir = this.subSortDir === null ? 'asc' : this.subSortDir === 'asc' ? 'desc' : null;
  }

  get subSortIcon() {
    if (!this.subSortDir) return this.icons.ChevronsUpDown;
    return this.subSortDir === 'asc' ? this.icons.ChevronUp : this.icons.ChevronDown;
  }

  get allOnPageSelected(): boolean {
    return this.pageSubs.length > 0 && this.pageSubs.every((r) => this.selectedRows.has(r.id));
  }

  get someOnPageSelected(): boolean {
    return !this.allOnPageSelected && this.pageSubs.some((r) => this.selectedRows.has(r.id));
  }

  toggleAllOnPage(): void {
    const selectAll = !this.allOnPageSelected;
    for (const r of this.pageSubs) {
      if (selectAll) this.selectedRows.add(r.id);
      else this.selectedRows.delete(r.id);
    }
  }

  toggleRow(id: string): void {
    if (this.selectedRows.has(id)) this.selectedRows.delete(id);
    else this.selectedRows.add(id);
  }

  /** Bulk Activate / Deactivate: one PUT per selected subcategory whose status changes. */
  setStatusForSelected(status: CategoryStatus): void {
    const rows = (this.selected?.children ?? []).filter((c) => this.selectedRows.has(c.id) && c.status !== status);
    if (!rows.length || this.saving) {
      this.selectedRows.clear();
      return;
    }
    this.write(
      forkJoin(rows.map((c) => this.api.update(c.id, { ...this.api.toUpdateRequest(c.record), status }))),
      () => `${rows.length} subcategor${rows.length === 1 ? 'y' : 'ies'} marked ${status.toLowerCase()}.`,
      undefined,
      () => this.selectedRows.clear(),
    );
  }

  /** PUT with the other status. */
  toggleStatus(n: CategoryNode): void {
    this.openMenuId = null;
    if (this.saving) return;
    const status: CategoryStatus = n.status === 'Active' ? 'Inactive' : 'Active';
    this.write(
      this.api.update(n.id, { ...this.api.toUpdateRequest(n.record), status }),
      (saved) => `${saved.name} is now ${status.toLowerCase()}.`,
    );
  }

  editSub(n: CategoryNode): void {
    this.openMenuId = null;
    this.selectCategory(n);
    if (this.selectedId === n.id) this.editing = true;
  }

  toggleMenu(id: string, event: MouseEvent): void {
    event.stopPropagation();
    this.openMenuId = this.openMenuId === id ? null : id;
  }

  @HostListener('document:click')
  closeMenu(): void {
    this.openMenuId = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.openMenuId = null;
    this.modalOpen = false;
    this.deleteTarget = null;
  }

  // ===== Custom fields & attributes (the API lists inherited ones before the category's own) =====

  get fieldRows(): Inherited<FieldItem>[] {
    const n = this.selected;
    return (n?.record.customFields ?? []).map((f) => ({
      item: { id: f.id, name: f.fieldName, type: this.fieldTypeLabels[f.type] ?? f.type, required: f.required, definedOnCategoryId: f.definedOnCategoryId },
      from: f.definedOnCategoryName,
      inherited: f.inherited,
    }));
  }

  get attributeRows(): Inherited<AttributeItem>[] {
    const n = this.selected;
    return (n?.record.attributes ?? []).map((a) => ({
      item: { id: a.id, name: a.attribute, unit: a.unit ?? '', example: a.exampleValue ?? '', definedOnCategoryId: a.definedOnCategoryId },
      from: a.definedOnCategoryName,
      inherited: a.inherited,
    }));
  }

  /** POST /api/asset-categories/{id}/custom-fields */
  addField(): void {
    const n = this.selected;
    const name = this.newField.name.trim();
    if (!n || !name || this.saving) return;
    if (this.fieldRows.some((r) => r.item.name.toLowerCase() === name.toLowerCase())) {
      this.showToast(`A field named "${name}" already exists.`);
      return;
    }
    this.write(
      this.api.addCustomField(n.id, { fieldName: name, type: this.newField.type, required: this.newField.required }),
      (f) => `Field "${f.fieldName}" added.`,
      n.id,
      () => (this.newField = { name: '', type: 'Text', required: false }),
    );
  }

  /** DELETE /api/asset-categories/{id}/custom-fields/{fieldId} */
  removeField(f: FieldItem): void {
    if (this.saving) return;
    this.write(this.api.deleteCustomField(f.definedOnCategoryId, f.id), () => `Field "${f.name}" removed.`);
  }

  /** POST /api/asset-categories/{id}/attributes */
  addAttribute(): void {
    const n = this.selected;
    const name = this.newAttribute.name.trim();
    if (!n || !name || this.saving) return;
    if (this.attributeRows.some((r) => r.item.name.toLowerCase() === name.toLowerCase())) {
      this.showToast(`An attribute named "${name}" already exists.`);
      return;
    }
    this.write(
      this.api.addAttribute(n.id, {
        attribute: name,
        unit: this.newAttribute.unit.trim() || null,
        exampleValue: this.newAttribute.example.trim() || null,
      }),
      (a) => `Attribute "${a.attribute}" added.`,
      n.id,
      () => (this.newAttribute = { name: '', unit: '', example: '' }),
    );
  }

  /** DELETE /api/asset-categories/{id}/attributes/{attributeId} */
  removeAttribute(a: AttributeItem): void {
    if (this.saving) return;
    this.write(this.api.deleteAttribute(a.definedOnCategoryId, a.id), () => `Attribute "${a.name}" removed.`);
  }

  // ===== Asset types (linked master, owned by Asset Types & Models) =====

  /** Asset types mapped to a category or any of its subcategories, with the subcategory path. */
  typesUnder(root: CategoryNode): { type: LinkedType; path: string }[] {
    const rows: { type: LinkedType; path: string }[] = [];
    const visit = (n: CategoryNode, path: string[]) => {
      n.types.forEach((type) => rows.push({ type, path: path.join(' › ') }));
      n.children.forEach((c) => visit(c, [...path, c.name]));
    };
    visit(root, [root.name]);
    return rows;
  }

  get typeRows(): { type: LinkedType; path: string }[] {
    const n = this.selected;
    return n ? this.typesUnder(n) : [];
  }

  openTypesModels(): void {
    this.router.navigate(['/assets/types-models']);
  }

  // ===== Defaults, numbering & inheritance =====

  /** Nearest value in the lineage (selection first), with where it was defined; "–" when none is set. */
  private resolve(pick: (n: CategoryNode) => string | undefined): { value: string; from: string; inherited: boolean } {
    const selectedId = this.selected?.id ?? null;
    const chain = this.lineage(selectedId).reverse();
    for (const n of chain) {
      const v = pick(n);
      if (v) return { value: v, from: n.name, inherited: n.id !== selectedId };
    }
    return { value: '–', from: 'not set', inherited: true };
  }

  get numbering(): { value: string; from: string; inherited: boolean } {
    return this.resolve((n) => n.numberingRule);
  }

  template(key: TemplateKey): { value: string; from: string; inherited: boolean } {
    return this.resolve((n) => n.templates[key]);
  }

  /** Own (non-inherited) template value for the override box; '' means "inherit". */
  ownTemplate(key: TemplateKey): string {
    return this.selected?.templates[key] ?? '';
  }

  /** Template names already saved on any category, offered as suggestions for the override box. */
  templateOptions(key: TemplateKey): string[] {
    const names = new Set<string>();
    this.walk(this.tree, (n) => {
      const v = n.templates[key];
      if (v) names.add(v);
    });
    return [...names].sort((a, b) => a.localeCompare(b));
  }

  /** Sample tag produced by the effective numbering rule (first mapped asset type, else the category code). */
  get numberingExample(): string {
    const n = this.selected;
    const rule = this.numbering.value;
    if (!n || rule === '–') return '–';
    const typeCode = this.typeRows[0]?.type.code ?? n.code;
    return rule
      .replace('{TYPE}', typeCode)
      .replace('{CAT}', n.code)
      .replace(/#+/, (m) => '45'.padStart(m.length, '0'));
  }

  /** PUT numberingRule (applies to newly registered assets). */
  setNumbering(): void {
    const n = this.selected;
    const rule = this.numberingDraft.trim().toUpperCase();
    if (!n || !rule || this.saving) return;
    if (!rule.includes('#')) {
      this.showToast('A numbering rule needs a running number, e.g. {TYPE}-#####.');
      return;
    }
    this.write(
      this.api.update(n.id, { ...this.api.toUpdateRequest(n.record), numberingRule: rule }),
      () => `Numbering rule for ${n.name} set to ${rule}. Applies to newly registered assets only.`,
      n.id,
      () => (this.numberingDraft = ''),
    );
  }

  /** PUT numberingRule "" (cleared): the category inherits its parent's rule. */
  clearNumbering(): void {
    const n = this.selected;
    if (!n || this.saving) return;
    this.write(
      this.api.update(n.id, { ...this.api.toUpdateRequest(n.record), numberingRule: '' }),
      () => `${n.name} now inherits its numbering rule.`,
      n.id,
    );
  }

  /** PUT templates with one entry changed ('' inherits from the parent). */
  setTemplate(key: TemplateKey, value: string): void {
    const n = this.selected;
    const v = value.trim();
    if (!n || this.saving || (n.templates[key] ?? '') === v) return;
    const templates: AssetCategoryTemplates = {
      registration: n.templates.registration ?? null,
      maintenance: n.templates.maintenance ?? null,
      inspection: n.templates.inspection ?? null,
      [key]: v || null,
    };
    this.write(
      this.api.update(n.id, { ...this.api.toUpdateRequest(n.record), templates }),
      () => (v ? `${this.templateKeys.find((t) => t.key === key)?.label ?? 'Template'} set to ${v}.` : `${n.name} now inherits this template.`),
      n.id,
    );
  }

  get inheritedFieldCount(): number {
    return this.fieldRows.filter((r) => r.inherited).length;
  }

  get inheritedAttributeCount(): number {
    return this.attributeRows.filter((r) => r.inherited).length;
  }

  // ===== Related assets =====

  /** Asset counts per category under the selection (assets are counted by category, not by asset type). */
  get assetBreakdown(): { icon: CategoryIconKey; name: string; path: string; count: number }[] {
    const rows: { icon: CategoryIconKey; name: string; path: string; count: number }[] = [];
    const visit = (n: CategoryNode, path: string[]) => {
      if (n.ownAssets) rows.push({ icon: n.icon, name: n.name, path: path.join(' › '), count: n.ownAssets });
      n.children.forEach((c) => visit(c, [...path, c.name]));
    };
    const root = this.selected;
    if (root) visit(root, []);
    return rows.sort((a, b) => b.count - a.count);
  }

  openAssetList(): void {
    const n = this.selected;
    if (n) this.router.navigate(['/assets/list'], { queryParams: { category: n.code } });
  }

  // ===== Misc =====

  trackById(_: number, n: CategoryNode): string {
    return n.id;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
