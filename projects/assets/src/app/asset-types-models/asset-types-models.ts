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
  Boxes,
  Car,
  Cctv,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  CircuitBoard,
  Cog,
  Container,
  Drill,
  EllipsisVertical,
  ExternalLink,
  Eye,
  Fan,
  FileStack,
  Factory,
  Flame,
  Forklift,
  GitBranch,
  Globe,
  Hexagon,
  History,
  ImageUp,
  Inbox,
  Info,
  KeyRound,
  Laptop,
  Layers,
  LayoutTemplate,
  Link2,
  Lock,
  Monitor,
  Network,
  Package,
  Plus,
  Power,
  PowerOff,
  Printer,
  Puzzle,
  Ruler,
  Search,
  Server,
  Snowflake,
  SquarePen,
  ToggleRight,
  Trash2,
  Truck,
  Wind,
  X,
  Zap,
} from 'lucide-angular';
import { Observable, finalize, forkJoin } from 'rxjs';
import { pushToast } from 'shared-ui';
import { AssetCategory, AssetCategoryService } from '../services/asset-category/asset-category';
import {
  AppAssetModel, AppAssetType, AppManufacturer, AssetTypesModelsService, Status,
} from './asset-types-models.service';

/** Data-source codes from the owner review: FE frontend input, LM linked master, BE backend-calculated. */
type DataSource = 'FE' | 'LM' | 'BE';
type TypeIconKey = keyof AssetTypesModels['typeIcons'];

/** Model Master record (GET /api/asset-models). Fields the API does not keep are empty and shown as "–". */
interface ModelSpec {
  specs: { label: string; value: string }[];
  warrantyMonths: number | null;
  usefulLifeYears: number | null;
  /** Model Component Template code ('' when none). */
  componentTemplate: string;
  /** No spare-part mapping in the API: always empty. */
  spareParts: string[];
  maintenanceTemplate: string;
  inspectionTemplate: string;
  meters: string[];
  sensors: string[];
  /** ISO date, '' when not announced. */
  endOfSupport: string;
}

interface AssetModel {
  id: string;
  name: string;
  /** Model number (shown as "Model Number"). */
  code: string;
  manufacturer: string;
  manufacturerId: string | null;
  assetCount: number;
  status: Status;
  spec: ModelSpec;
  record: AppAssetModel;
}

/** Manufacturer Master row (Master Data manufacturers API). */
type Manufacturer = AppManufacturer;

/**
 * Model Component Template, as referenced by models (componentTemplate code). The API keeps only the code,
 * so name, version, date, status and component lines are not available.
 */
interface ComponentTemplate {
  code: string;
  typeIds: string[];
}

type DrawerTab = 'overview' | 'components' | 'service' | 'versions' | 'inherit';

interface AssetType {
  id: string;
  name: string;
  code: string;
  categoryId: string;
  /** Category name (from the type record or the categories API). */
  category: string;
  description: string;
  status: Status;
  icon: TypeIconKey;
  /** Saved image URL; the icon is shown when absent. */
  image?: string;
  assetCount: number;
  models: AssetModel[];
  record: AppAssetType;
}

/** A model with the asset type it belongs to, as listed on the Models tab. */
interface ModelRow {
  m: AssetModel;
  t: AssetType;
}

type PageTab = 'types' | 'models' | 'manufacturers' | 'templates';

interface TypeForm {
  name: string;
  code: string;
  categoryId: string;
  description: string;
  status: Status;
}

interface ModelForm {
  name: string;
  code: string;
  /** Manufacturer Master id; CURRENT_MFR keeps a name that is not in the master. */
  manufacturerId: string;
  status: Status;
  warrantyMonths: number | null;
  usefulLifeYears: number | null;
  endOfSupport: string;
}

interface ManufacturerForm {
  name: string;
  code: string;
  country: string;
  website: string;
  support: string;
  status: Status;
}

interface CategoryOption {
  id: string;
  label: string;
}

/**
 * Client-side pagination state for one table. `page` is the requested page; reads clamp it to the
 * row count so deleting or filtering rows never leaves the table on an empty page.
 */
class Pager {
  page = 1;
  size = 10;

  totalPages(count: number): number {
    return Math.max(1, Math.ceil(count / this.size));
  }

  current(count: number): number {
    return Math.min(this.page, this.totalPages(count));
  }

  pages(count: number): number[] {
    return Array.from({ length: this.totalPages(count) }, (_, i) => i + 1);
  }

  slice<T>(rows: T[]): T[] {
    const start = (this.current(rows.length) - 1) * this.size;
    return rows.slice(start, start + this.size);
  }

  start(count: number): number {
    return count ? (this.current(count) - 1) * this.size + 1 : 0;
  }

  end(count: number): number {
    return Math.min(this.current(count) * this.size, count);
  }

  go(p: number, count: number): void {
    if (p >= 1 && p <= this.totalPages(count)) this.page = p;
  }
}

/** Keyword → icon for types from the API. First match wins. */
const ICON_KEYWORDS: [RegExp, TypeIconKey][] = [
  [/generat/i, 'generator'], [/transformer/i, 'transformer'], [/\bups\b/i, 'ups'], [/switchgear/i, 'switchgear'],
  [/panel/i, 'panel'], [/chiller|hvac|cooling/i, 'chiller'], [/ahu|air handling/i, 'ahu'], [/split|\bac\b|air con/i, 'ac'],
  [/vrf/i, 'vrf'], [/cctv|camera/i, 'cctv'], [/laptop|notebook/i, 'laptop'], [/desktop|monitor|workstation/i, 'desktop'],
  [/server/i, 'server'], [/network|switch|router/i, 'network'], [/printer|scanner/i, 'printer'], [/fire alarm|alarm/i, 'alarm'],
  [/access/i, 'access'], [/fire/i, 'fire'], [/forklift/i, 'forklift'], [/conveyor/i, 'conveyor'], [/crane/i, 'crane'],
  [/car\b|vehicle|suv/i, 'car'], [/truck|van/i, 'truck'], [/drill|tool/i, 'drill'], [/meter|gauge|instrument/i, 'meter'],
  [/cabinet|storage/i, 'cabinet'], [/furniture|chair|desk/i, 'furniture'],
];

const EMPTY_TYPE: TypeForm = { name: '', code: '', categoryId: '', description: '', status: 'Active' };
const EMPTY_MODEL: ModelForm = { name: '', code: '', manufacturerId: '', status: 'Active', warrantyMonths: null, usefulLifeYears: null, endOfSupport: '' };
const EMPTY_MANUFACTURER: ManufacturerForm = { name: '', code: '', country: '', website: '', support: '', status: 'Active' };
const CURRENT_MFR = '__current__';
const TODAY_ISO = new Date().toISOString().slice(0, 10);
const MAX_IMAGE_BYTES = 2 * 1024 * 1024;

@Component({
  selector: 'app-asset-types-models',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './asset-types-models.html',
  styleUrl: './asset-types-models.css',
})
export class AssetTypesModels {
  readonly icons = {
    Check, ChevronDown, ChevronLeft, ChevronRight, EllipsisVertical, ExternalLink, Eye, Factory, FileStack, GitBranch, Globe, Hexagon,
    History, ImageUp, Inbox, Info, Layers, LayoutTemplate, Link2, Lock, Plus, Power, PowerOff, Puzzle, Search, SquarePen,
    Trash2, X,
  };

  /** Legend for the data-source tags shown on fields and columns. */
  readonly dataSources: { code: DataSource; label: string; hint: string }[] = [
    { code: 'FE', label: 'Frontend Input', hint: 'Entered or configured on this screen' },
    { code: 'LM', label: 'Linked Master', hint: "Selected from another module's master" },
    { code: 'BE', label: 'Backend Processing', hint: 'Generated, calculated or aggregated' },
  ];

  readonly typeIcons = {
    generator: Zap,
    transformer: Cog,
    ups: BatteryCharging,
    switchgear: ToggleRight,
    panel: CircuitBoard,
    chiller: Snowflake,
    ahu: Fan,
    ac: AirVent,
    vrf: Wind,
    cctv: Cctv,
    laptop: Laptop,
    desktop: Monitor,
    server: Server,
    network: Network,
    printer: Printer,
    alarm: BellRing,
    access: KeyRound,
    fire: Flame,
    forklift: Forklift,
    conveyor: Package,
    crane: Container,
    pallet: Boxes,
    car: Car,
    truck: Truck,
    drill: Drill,
    meter: Ruler,
    cabinet: Archive,
    furniture: Armchair,
  };

  readonly pageSizeOptions = [10, 25, 50];
  readonly currentMfr = CURRENT_MFR;

  private readonly api = inject(AssetTypesModelsService);
  private readonly categoryApi = inject(AssetCategoryService);
  private readonly destroyRef = inject(DestroyRef);

  loading = false;
  loadError = '';
  saving = false;

  types: AssetType[] = [];
  manufacturers: Manufacturer[] = [];
  /** Categories from the Asset Categories API (picker, path and numbering rule). */
  private categories: AssetCategory[] = [];
  selectedTypeId: string | null = null;
  /** Asset Types tab (types table + details) or Models tab (models of every type). */
  tab: PageTab = 'types';

  // Types table
  typeSearch = '';
  /** Category filter (category id), '' for all. */
  typeCategory = '';
  typePager = new Pager();
  checkedTypes = new Set<string>();

  // Type details (read-only until "Edit")
  editing = false;
  detailForm: TypeForm = { ...EMPTY_TYPE };
  detailSubmitted = false;

  // Models table
  modelSearch = '';
  /** Asset type filter (type id), '' for all types. */
  modelType: string = '';
  modelStatus: '' | Status = '';
  modelPager = new Pager();
  checkedModels = new Set<string>();

  // Add-type modal
  typeModalOpen = false;
  typeModal: TypeForm = { ...EMPTY_TYPE };
  typeModalSubmitted = false;
  private typeCodeTouched = false;

  // Add/edit-model modal
  modelModalOpen = false;
  editingModel: AssetModel | null = null;
  modelModal: ModelForm = { ...EMPTY_MODEL };
  /** Asset type the model in the modal belongs to. */
  modelModalTypeId: string | null = null;
  modelModalSubmitted = false;

  // Manufacturer Master
  mfrSearch = '';
  mfrStatus: '' | Status = '';
  mfrPager = new Pager();
  mfrModalOpen = false;
  editingMfr: Manufacturer | null = null;
  mfrModal: ManufacturerForm = { ...EMPTY_MANUFACTURER };
  mfrModalSubmitted = false;

  // Model Component Templates
  tplSearch = '';
  expandedTpl: string | null = null;

  // Model Master details drawer
  detailModel: AssetModel | null = null;
  drawerTab: DrawerTab = 'overview';

  openMenu: string | null = null;
  deleteTarget:
    | { kind: 'type'; item: AssetType }
    | { kind: 'model'; item: AssetModel }
    | { kind: 'manufacturer'; item: Manufacturer }
    | null = null;

  constructor(private readonly router: Router) {
    this.load();
  }

  // ===== Loading =====

  /** Types, models, categories and manufacturers; keeps the selection where it still exists. */
  load(selectTypeId?: string): void {
    this.loading = true;
    this.loadError = '';
    forkJoin({ types: this.api.getTypes(), models: this.api.getModels(), categories: this.categoryApi.getAll() })
      .pipe(finalize(() => (this.loading = false)), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ types, models, categories }) => {
          this.categories = categories ?? [];
          this.types = (types ?? [])
            .map((t) => this.toType(t, models ?? []))
            .sort((a, b) => a.name.localeCompare(b.name));
          if (selectTypeId) this.selectedTypeId = selectTypeId;
          if (!this.types.some((t) => t.id === this.selectedTypeId)) this.selectedTypeId = this.types[0]?.id ?? null;
          [...this.checkedTypes].forEach((id) => !this.types.some((t) => t.id === id) && this.checkedTypes.delete(id));
          const modelIds = new Set(this.modelRows.map((r) => r.m.id));
          [...this.checkedModels].forEach((id) => !modelIds.has(id) && this.checkedModels.delete(id));
          if (this.modelType && !this.types.some((t) => t.id === this.modelType)) this.modelType = '';
          if (this.detailModel) this.detailModel = this.modelRows.find((r) => r.m.id === this.detailModel?.id)?.m ?? null;
          if (!this.editing) this.loadDetailForm();
        },
        error: (err) => (this.loadError = this.api.errorMessage(err, 'Could not load asset types.')),
      });
    this.loadManufacturers();
  }

  private loadManufacturers(): void {
    this.api.getManufacturers().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => (this.manufacturers = list.sort((a, b) => a.name.localeCompare(b.name))),
      error: (err) => this.showToast(this.api.errorMessage(err, 'Could not load the Manufacturer Master.')),
    });
  }

  private toType(t: AppAssetType, models: AppAssetModel[]): AssetType {
    const category = this.categories.find((c) => c.id === t.categoryId);
    return {
      id: t.id,
      name: t.name,
      code: t.code,
      categoryId: t.categoryId,
      category: category?.name ?? t.categoryName ?? '',
      description: t.description,
      status: t.status,
      icon: ICON_KEYWORDS.find(([re]) => re.test(t.name))?.[1] ?? 'pallet',
      image: t.imageUrl || undefined,
      assetCount: t.assetCount,
      models: models
        .filter((m) => m.assetTypeId === t.id)
        .map((m) => this.toModel(m))
        .sort((a, b) => a.name.localeCompare(b.name)),
      record: t,
    };
  }

  private toModel(m: AppAssetModel): AssetModel {
    return {
      id: m.id,
      name: m.name,
      code: m.code,
      manufacturer: m.manufacturer,
      manufacturerId: m.manufacturerId,
      assetCount: m.assetCount,
      status: m.status,
      spec: {
        specs: m.specs,
        warrantyMonths: m.warrantyMonths,
        usefulLifeYears: m.usefulLifeYears,
        componentTemplate: m.componentTemplate,
        spareParts: [],
        maintenanceTemplate: m.maintenanceTemplate,
        inspectionTemplate: m.inspectionTemplate,
        meters: m.meters.map((x) => (x.unit ? `${x.name} (${x.unit})` : x.name)),
        sensors: m.sensors,
        endOfSupport: m.endOfSupport,
      },
      record: m,
    };
  }

  /** Runs a write, then reloads; shows the API's message on failure. */
  private write<T>(call: Observable<T>, success: (result: T) => string, after?: (result: T) => void, selectTypeId?: string): void {
    this.saving = true;
    call.pipe(finalize(() => (this.saving = false)), takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => {
        after?.(result);
        this.showToast(success(result));
        this.load(selectTypeId);
      },
      error: (err) => this.showToast(this.api.errorMessage(err, 'Something went wrong. Please try again.')),
    });
  }

  /** Same for Manufacturer Master writes (only the manufacturers and models reload). */
  private writeMfr<T>(call: Observable<T>, success: (result: T) => string, after?: (result: T) => void): void {
    this.saving = true;
    call.pipe(finalize(() => (this.saving = false)), takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => {
        after?.(result);
        this.showToast(success(result));
        this.load(this.selectedTypeId ?? undefined);
      },
      error: (err) => this.showToast(this.api.errorMessage(err, 'Something went wrong. Please try again.')),
    });
  }

  // ===== Lookups =====

  /** Every category as "Parent › Child" for the pickers and the category filter. */
  get categoryOptions(): CategoryOption[] {
    return this.categories
      .map((c) => ({ id: c.id, label: this.categoryPath(c.id) }))
      .sort((a, b) => a.label.localeCompare(b.label));
  }

  get selectedType(): AssetType | null {
    return this.types.find((t) => t.id === this.selectedTypeId) ?? null;
  }

  typeAssetCount(t: AssetType): number {
    return t.assetCount;
  }

  private lineage(categoryId: string): AssetCategory[] {
    const chain: AssetCategory[] = [];
    let current = this.categories.find((c) => c.id === categoryId);
    while (current && !chain.includes(current)) {
      chain.unshift(current);
      const parentId = current.parentCategoryId;
      current = parentId ? this.categories.find((c) => c.id === parentId) : undefined;
    }
    return chain;
  }

  /** "Category › Subcategory" for a category id; '–' when unknown. */
  categoryPath(categoryId: string): string {
    const chain = this.lineage(categoryId);
    return chain.length ? chain.map((c) => c.name).join(' › ') : this.types.find((t) => t.categoryId === categoryId)?.category || '–';
  }

  /** Asset tag numbering rule inherited from the type's category lineage, resolved for this type; '–' when none is set. */
  numberingFor(t: AssetType): string {
    const rule = [...this.lineage(t.categoryId)].reverse().find((c) => c.numberingRule?.trim())?.numberingRule?.trim();
    if (!rule) return '–';
    const cat = this.categories.find((c) => c.id === t.categoryId)?.code ?? '';
    return rule.replace('{TYPE}', t.code).replace('{CAT}', cat);
  }

  /** Numbering rule with an example tag, for the read-only details field. */
  numberingDisplay(t: AssetType): string {
    const rule = this.numberingFor(t);
    if (rule === '–') return '– (no numbering rule on the category)';
    return `${rule}  (e.g. ${rule.replace(/#+/, (m) => '1'.padStart(m.length, '0'))})`;
  }

  /** Delete restriction for a type in use, or null when it can be deleted. */
  typeDeleteBlock(t: AssetType): string | null {
    const assets = this.typeAssetCount(t);
    if (assets > 0) return `In use by ${assets} asset${assets === 1 ? '' : 's'}. Reassign them before deleting.`;
    if (t.models.length) return `Has ${t.models.length} model${t.models.length === 1 ? '' : 's'}. Delete or move them first.`;
    return null;
  }

  // ===== Types table =====

  get filteredTypes(): AssetType[] {
    const q = this.typeSearch.trim().toLowerCase();
    return this.types.filter(
      (t) =>
        (!q || [t.name, t.code, t.category, t.description].some((v) => v.toLowerCase().includes(q))) &&
        (!this.typeCategory || t.categoryId === this.typeCategory),
    );
  }

  get pageTypes(): AssetType[] {
    return this.typePager.slice(this.filteredTypes);
  }

  onTypeFilterChange(): void {
    this.typePager.page = 1;
  }

  selectType(t: AssetType): void {
    if (t.id === this.selectedTypeId) return;
    if (this.editing && !confirm('Discard unsaved changes to this asset type?')) return;
    this.selectedTypeId = t.id;
    this.editing = false;
    this.loadDetailForm();
  }

  // ===== Tabs =====

  setTab(tab: PageTab): void {
    if (tab === this.tab) return;
    if (this.editing && !confirm('Discard unsaved changes to this asset type?')) return;
    this.editing = false;
    this.loadDetailForm();
    this.tab = tab;
    this.openMenu = null;
  }

  /** Opens the Models tab filtered to one asset type. */
  showModelsOf(t: AssetType): void {
    this.openMenu = null;
    this.setTab('models');
    if (this.tab !== 'models') return;
    this.modelType = t.id;
    this.modelSearch = '';
    this.modelStatus = '';
    this.onModelFilterChange();
  }

  get modelCount(): number {
    return this.types.reduce((sum, t) => sum + t.models.length, 0);
  }

  get allTypesChecked(): boolean {
    return this.pageTypes.length > 0 && this.pageTypes.every((t) => this.checkedTypes.has(t.id));
  }

  get someTypesChecked(): boolean {
    return !this.allTypesChecked && this.pageTypes.some((t) => this.checkedTypes.has(t.id));
  }

  toggleAllTypes(): void {
    const on = !this.allTypesChecked;
    this.pageTypes.forEach((t) => (on ? this.checkedTypes.add(t.id) : this.checkedTypes.delete(t.id)));
  }

  toggleChecked(set: Set<string>, id: string): void {
    if (set.has(id)) set.delete(id);
    else set.add(id);
  }

  /** Bulk Activate / Deactivate: one PUT per checked type whose status changes. */
  setTypeStatusForChecked(status: Status): void {
    const rows = this.types.filter((t) => this.checkedTypes.has(t.id) && t.status !== status);
    if (!rows.length || this.saving) {
      this.checkedTypes.clear();
      return;
    }
    this.write(
      forkJoin(rows.map((t) => this.api.updateType(t.id, { ...this.api.typeForm(t.record), status }))),
      () => `${rows.length} asset type${rows.length === 1 ? '' : 's'} marked ${status.toLowerCase()}.`,
      () => this.checkedTypes.clear(),
    );
  }

  // ===== Type details =====

  private loadDetailForm(): void {
    const t = this.selectedType;
    this.detailForm = t
      ? { name: t.name, code: t.code, categoryId: t.categoryId, description: t.description, status: t.status }
      : { ...EMPTY_TYPE };
    this.detailSubmitted = false;
  }

  /** Edit starts from the type as saved now (GET /api/asset-category-types/{id}); its models stay as listed. */
  startEdit(t?: AssetType): void {
    this.openMenu = null;
    if (!t) return this.beginEdit();
    this.api.getType(t.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (dto) => {
        const fresh = { ...this.toType(dto, []), models: t.models };
        this.types = this.types.map((x) => (x.id === t.id ? fresh : x));
        this.beginEdit(fresh);
      },
      error: (err) => this.showToast(this.api.errorMessage(err, 'Could not load the asset type.')),
    });
  }

  private beginEdit(t?: AssetType): void {
    if (t) this.selectType(t);
    if (this.selectedTypeId === t?.id || !t) {
      this.loadDetailForm();
      this.editing = !!this.selectedType;
    }
  }

  cancelEdit(): void {
    this.editing = false;
    this.loadDetailForm();
  }

  /** PUT /api/asset-category-types/{id} */
  saveDetails(): void {
    const t = this.selectedType;
    if (!t || this.saving) return;
    this.detailSubmitted = true;
    const error = this.validateType(this.detailForm, t.id);
    if (error) {
      this.showToast(error);
      return;
    }
    const f = this.cleanType(this.detailForm);
    this.write(
      this.api.updateType(t.id, { ...this.api.typeForm(t.record), ...f, categoryId: f.categoryId }),
      (saved) => `${saved.name} updated.`,
      () => (this.editing = false),
      t.id,
    );
  }

  private cleanType(f: TypeForm): TypeForm {
    return { ...f, name: f.name.trim(), code: f.code.trim().toUpperCase(), categoryId: f.categoryId, description: f.description.trim() };
  }

  isTypeCodeTaken(code: string, exceptId: string | null): boolean {
    const c = code.trim().toUpperCase();
    return !!c && this.types.some((t) => t.id !== exceptId && t.code.toUpperCase() === c);
  }

  private validateType(f: TypeForm, exceptId: string | null): string | null {
    if (!f.name.trim()) return 'Type name is required.';
    if (!f.code.trim()) return 'Type code is required.';
    if (!f.categoryId) return 'Category is required.';
    if (this.isTypeCodeTaken(f.code, exceptId)) return `Code "${f.code.trim().toUpperCase()}" is already used by another type.`;
    return null;
  }

  /** Uploads to the media service, then saves the URL on the type (PUT). */
  onImageSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const target = this.selectedType;
    if (!file || !target || this.saving) return;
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
        this.write(this.api.updateType(target.id, { ...this.api.typeForm(target.record), imageUrl: url }), () => 'Type image updated.', undefined, target.id);
      },
      error: (err) => {
        this.saving = false;
        this.showToast(this.api.errorMessage(err, 'Could not upload the image.'));
      },
    });
  }

  removeImage(): void {
    const t = this.selectedType;
    if (!t || this.saving) return;
    this.write(this.api.updateType(t.id, { ...this.api.typeForm(t.record), imageUrl: null }), () => 'Type image removed.', undefined, t.id);
  }

  toggleTypeStatus(t: AssetType): void {
    this.openMenu = null;
    if (this.saving) return;
    const status: Status = t.status === 'Active' ? 'Inactive' : 'Active';
    this.write(this.api.updateType(t.id, { ...this.api.typeForm(t.record), status }), (saved) => `${saved.name} is now ${status.toLowerCase()}.`);
  }

  // ===== Add type modal =====

  openTypeModal(): void {
    this.typeModal = { ...EMPTY_TYPE, categoryId: this.typeCategory };
    this.typeModalSubmitted = false;
    this.typeCodeTouched = false;
    this.typeModalOpen = true;
  }

  /** Suggests a code from the name until the user types their own. */
  onTypeNameChange(): void {
    if (this.typeCodeTouched) return;
    const words = this.typeModal.name.trim().split(/\s+/).filter(Boolean);
    this.typeModal.code = (words.length > 1 ? words.map((w) => w[0]).join('') : (words[0] ?? '').slice(0, 3))
      .toUpperCase()
      .replace(/[^A-Z0-9]/g, '');
  }

  markTypeCodeTouched(): void {
    this.typeCodeTouched = true;
  }

  /** POST /api/asset-category-types */
  saveTypeModal(): void {
    this.typeModalSubmitted = true;
    if (this.validateType(this.typeModal, null) || this.saving) return;
    const f = this.cleanType(this.typeModal);
    this.write(
      this.api.createType({ ...f, imageUrl: null }),
      (created) => `${created.name} added.`,
      (created) => {
        this.typeModalOpen = false;
        this.typeSearch = '';
        this.typeCategory = '';
        this.editing = false;
        this.selectedTypeId = created.id;
      },
    );
  }

  // ===== Models table =====

  /** Every model with its asset type, in type order. */
  private get modelRows(): ModelRow[] {
    return this.types.flatMap((t) => t.models.map((m) => ({ m, t })));
  }

  get filteredModels(): ModelRow[] {
    const q = this.modelSearch.trim().toLowerCase();
    return this.modelRows.filter(
      ({ m, t }) =>
        (this.modelType === '' || t.id === this.modelType) &&
        (!q || [m.name, m.code, m.manufacturer, t.name].some((v) => v.toLowerCase().includes(q))) &&
        (!this.modelStatus || m.status === this.modelStatus),
    );
  }

  get pageModels(): ModelRow[] {
    return this.modelPager.slice(this.filteredModels);
  }

  /** The type the Models tab is filtered to, if any. */
  get modelFilterType(): AssetType | null {
    return this.modelType === '' ? null : (this.types.find((t) => t.id === this.modelType) ?? null);
  }

  onModelFilterChange(): void {
    this.modelPager.page = 1;
  }

  /** Asset type a model belongs to. */
  typeOf(m: AssetModel): AssetType | null {
    return this.types.find((t) => t.models.includes(m)) ?? null;
  }

  get allModelsChecked(): boolean {
    return this.pageModels.length > 0 && this.pageModels.every((r) => this.checkedModels.has(r.m.id));
  }

  get someModelsChecked(): boolean {
    return !this.allModelsChecked && this.pageModels.some((r) => this.checkedModels.has(r.m.id));
  }

  toggleAllModels(): void {
    const on = !this.allModelsChecked;
    this.pageModels.forEach((r) => (on ? this.checkedModels.add(r.m.id) : this.checkedModels.delete(r.m.id)));
  }

  setModelStatusForChecked(status: Status): void {
    const rows = this.modelRows.filter((r) => this.checkedModels.has(r.m.id) && r.m.status !== status);
    if (!rows.length || this.saving) {
      this.checkedModels.clear();
      return;
    }
    this.write(
      forkJoin(rows.map((r) => this.api.updateModel(r.m.record, { ...this.api.modelForm(r.m.record), status }))),
      () => `${rows.length} model${rows.length === 1 ? '' : 's'} marked ${status.toLowerCase()}.`,
      () => this.checkedModels.clear(),
    );
  }

  toggleModelStatus(m: AssetModel): void {
    this.openMenu = null;
    if (this.saving) return;
    const status: Status = m.status === 'Active' ? 'Inactive' : 'Active';
    this.write(this.api.updateModel(m.record, { ...this.api.modelForm(m.record), status }), (saved) => `${saved.name} is now ${status.toLowerCase()}.`);
  }

  viewModelAssets(m: AssetModel): void {
    this.openMenu = null;
    this.router.navigate(['/assets/list'], { queryParams: { type: this.typeOf(m)?.code, model: m.code } });
  }

  // ===== Add / edit model modal =====

  get modalType(): AssetType | null {
    return this.types.find((t) => t.id === this.modelModalTypeId) ?? null;
  }

  /** Edit starts from the model as saved now (GET /api/asset-models/{id}). */
  openModelModal(m?: AssetModel): void {
    this.openMenu = null;
    if (!m) return this.showModelModal();
    this.api.getModel(m.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (dto) => {
        const fresh = this.toModel(dto);
        for (const t of this.types) t.models = t.models.map((x) => (x.id === m.id ? fresh : x));
        this.showModelModal(fresh);
      },
      error: (err) => this.showToast(this.api.errorMessage(err, 'Could not load the model.')),
    });
  }

  private showModelModal(m?: AssetModel): void {
    this.editingModel = m ?? null;
    this.modelModal = m
      ? {
          name: m.name,
          code: m.code,
          manufacturerId: this.manufacturerIdOf(m),
          status: m.status,
          warrantyMonths: m.spec.warrantyMonths,
          usefulLifeYears: m.spec.usefulLifeYears,
          endOfSupport: m.spec.endOfSupport,
        }
      : { ...EMPTY_MODEL };
    // a new model goes to the type the table is filtered to, else the selected type
    this.modelModalTypeId = m ? (this.typeOf(m)?.id ?? null) : this.modelType === '' ? this.selectedTypeId : this.modelType;
    this.modelModalSubmitted = false;
    this.modelModalOpen = true;
  }

  /** The model's manufacturer in the master (by id, else by name); CURRENT_MFR when it is not in the master. */
  private manufacturerIdOf(m: AssetModel): string {
    if (m.manufacturerId && this.manufacturers.some((x) => x.id === m.manufacturerId)) return m.manufacturerId;
    const byName = this.manufacturers.find((x) => x.name.toLowerCase() === m.manufacturer.toLowerCase());
    return byName?.id ?? (m.manufacturer ? CURRENT_MFR : '');
  }

  /** Manufacturer picker (Manufacturer Master, active only) plus the model's current one if it was deactivated or is not in the master. */
  get modalManufacturerOptions(): { id: string; name: string }[] {
    const options = this.activeManufacturers.map((x) => ({ id: x.id, name: x.name }));
    const id = this.modelModal.manufacturerId;
    if (id === CURRENT_MFR && this.editingModel) return [{ id: CURRENT_MFR, name: this.editingModel.manufacturer }, ...options];
    const current = this.manufacturers.find((x) => x.id === id);
    return current && !options.some((o) => o.id === id) ? [{ id: current.id, name: current.name }, ...options] : options;
  }

  /** Model codes are unique within their asset type. */
  isModelCodeTaken(code: string): boolean {
    const c = code.trim().toUpperCase();
    return !!c && (this.modalType?.models ?? []).some((m) => m.id !== this.editingModel?.id && m.code.toUpperCase() === c);
  }

  /** POST or PUT /api/asset-models */
  saveModelModal(): void {
    this.modelModalSubmitted = true;
    const f = this.modelModal;
    const t = this.modalType;
    if (!t || !f.name.trim() || !f.code.trim() || !f.manufacturerId || this.isModelCodeTaken(f.code) || this.saving) return;
    const mfr = this.manufacturers.find((x) => x.id === f.manufacturerId);
    const editing = this.editingModel;
    const values = {
      assetTypeId: t.id,
      name: f.name.trim(),
      code: f.code.trim().toUpperCase(),
      manufacturerId: mfr?.id ?? (f.manufacturerId === CURRENT_MFR ? editing?.manufacturerId ?? null : null),
      manufacturer: mfr?.name ?? editing?.manufacturer ?? '',
      status: f.status,
      warrantyMonths: f.warrantyMonths === null || (f.warrantyMonths as unknown) === '' ? null : Number(f.warrantyMonths),
      usefulLifeYears: f.usefulLifeYears === null || (f.usefulLifeYears as unknown) === '' ? null : Number(f.usefulLifeYears),
      endOfSupport: f.endOfSupport,
    };
    this.write(
      editing ? this.api.updateModel(editing.record, values) : this.api.createModel(values),
      (saved) => (editing ? `${saved.name} updated.` : `${saved.name} added to ${t.name}.`),
      () => {
        this.modelModalOpen = false;
        if (!editing) {
          // show the new model: filter to its type
          this.modelType = t.id;
          this.modelSearch = '';
          this.modelStatus = '';
          this.modelPager.page = this.modelPager.totalPages(t.models.length + 1);
        }
      },
    );
  }

  // ===== Delete =====

  askDeleteType(t: AssetType): void {
    this.openMenu = null;
    const reason = this.typeDeleteBlock(t);
    if (reason) {
      this.showToast(`${t.name} cannot be deleted. ${reason}`);
      return;
    }
    this.deleteTarget = { kind: 'type', item: t };
  }

  modelDeleteBlock(m: AssetModel): string | null {
    return m.assetCount > 0 ? `In use by ${m.assetCount} asset${m.assetCount === 1 ? '' : 's'}. Deactivate it instead.` : null;
  }

  askDeleteModel(m: AssetModel): void {
    this.openMenu = null;
    if (m.assetCount > 0) {
      this.showToast(`${m.name} has ${m.assetCount} asset${m.assetCount === 1 ? '' : 's'} registered. Reassign them before deleting.`);
      return;
    }
    this.deleteTarget = { kind: 'model', item: m };
  }

  confirmDelete(): void {
    const target = this.deleteTarget;
    if (!target || this.saving) return;
    const done = () => {
      this.deleteTarget = null;
      if (target.kind === 'type') {
        this.checkedTypes.delete(target.item.id);
        if (target.item.id === this.selectedTypeId) {
          this.editing = false;
          this.selectedTypeId = null;
        }
      } else if (target.kind === 'model') {
        this.checkedModels.delete(target.item.id);
        if (this.detailModel?.id === target.item.id) this.detailModel = null;
      }
    };
    const message = () => `${target.item.name} deleted.`;
    if (target.kind === 'type') this.write(this.api.deleteType(target.item.id), message, done);
    else if (target.kind === 'model') this.write(this.api.deleteModel(target.item.id), message, done);
    else this.writeMfr(this.api.deleteManufacturer(target.item.id), message, done);
  }

  // ===== Manufacturer Master =====

  /** Active manufacturers for the model picker (linked master). */
  get activeManufacturers(): Manufacturer[] {
    return this.manufacturers.filter((x) => x.status === 'Active').sort((a, b) => a.name.localeCompare(b.name));
  }

  private modelsOfManufacturer(x: Manufacturer): ModelRow[] {
    return this.modelRows.filter((r) => r.m.manufacturerId === x.id || (!r.m.manufacturerId && r.m.manufacturer.toLowerCase() === x.name.toLowerCase()));
  }

  mfrModelCount(x: Manufacturer): number {
    return Math.max(this.modelsOfManufacturer(x).length, x.modelCount);
  }

  mfrTypeNames(x: Manufacturer): string {
    return [...new Set(this.modelsOfManufacturer(x).map((r) => r.t.name))].join(', ');
  }

  get filteredMfrs(): Manufacturer[] {
    const q = this.mfrSearch.trim().toLowerCase();
    return this.manufacturers.filter(
      (x) =>
        (!q || [x.name, x.code, x.country, x.website].some((v) => v.toLowerCase().includes(q))) &&
        (!this.mfrStatus || x.status === this.mfrStatus),
    );
  }

  get pageMfrs(): Manufacturer[] {
    return this.mfrPager.slice(this.filteredMfrs);
  }

  onMfrFilterChange(): void {
    this.mfrPager.page = 1;
  }

  /** Opens the Models tab searched to one manufacturer. */
  showModelsOfMfr(x: Manufacturer): void {
    this.openMenu = null;
    this.setTab('models');
    if (this.tab !== 'models') return;
    this.modelType = '';
    this.modelStatus = '';
    this.modelSearch = x.name;
    this.onModelFilterChange();
  }

  openMfrModal(x?: Manufacturer): void {
    this.openMenu = null;
    this.editingMfr = x ?? null;
    this.mfrModal = x ? this.api.manufacturerForm(x) : { ...EMPTY_MANUFACTURER };
    this.mfrModalSubmitted = false;
    this.mfrModalOpen = true;
  }

  isMfrTaken(field: 'name' | 'code', value: string): boolean {
    const v = value.trim().toLowerCase();
    return !!v && this.manufacturers.some((x) => x.id !== this.editingMfr?.id && x[field].toLowerCase() === v);
  }

  /** POST / PUT /api/master-data/manufacturers */
  saveMfrModal(): void {
    this.mfrModalSubmitted = true;
    const f = this.mfrModal;
    if (!f.name.trim() || !f.code.trim() || this.isMfrTaken('name', f.name) || this.isMfrTaken('code', f.code) || this.saving) return;
    const values: ManufacturerForm = {
      name: f.name.trim(),
      code: f.code.trim().toUpperCase(),
      country: f.country.trim(),
      website: f.website.trim(),
      support: f.support.trim(),
      status: f.status,
    };
    const x = this.editingMfr;
    this.writeMfr(
      x ? this.api.updateManufacturer(x, values) : this.api.createManufacturer(values),
      () => (x ? `${values.name} updated.` : `${values.name} added to the Manufacturer Master.`),
      () => {
        this.mfrModalOpen = false;
        if (!x) {
          this.mfrSearch = '';
          this.mfrStatus = '';
          this.mfrPager.page = this.mfrPager.totalPages(this.manufacturers.length + 1);
        }
      },
    );
  }

  toggleMfrStatus(x: Manufacturer): void {
    this.openMenu = null;
    if (this.saving) return;
    const status: Status = x.status === 'Active' ? 'Inactive' : 'Active';
    this.writeMfr(this.api.updateManufacturer(x, { ...this.api.manufacturerForm(x), status }), () => `${x.name} is now ${status.toLowerCase()}.`);
  }

  mfrDeleteBlock(x: Manufacturer): string | null {
    const n = this.mfrModelCount(x);
    return n > 0 ? `Linked to ${n} model${n === 1 ? '' : 's'}. Deactivate it instead.` : null;
  }

  askDeleteMfr(x: Manufacturer): void {
    this.openMenu = null;
    const reason = this.mfrDeleteBlock(x);
    if (reason) {
      this.showToast(`${x.name} cannot be deleted. ${reason}`);
      return;
    }
    this.deleteTarget = { kind: 'manufacturer', item: x };
  }

  // ===== Model Component Templates (codes referenced by models) =====

  get componentTemplates(): ComponentTemplate[] {
    const byCode = new Map<string, ComponentTemplate>();
    for (const { m, t } of this.modelRows) {
      const code = m.spec.componentTemplate.trim();
      if (!code) continue;
      const tpl = byCode.get(code) ?? { code, typeIds: [] };
      if (!tpl.typeIds.includes(t.id)) tpl.typeIds.push(t.id);
      byCode.set(code, tpl);
    }
    return [...byCode.values()].sort((a, b) => a.code.localeCompare(b.code));
  }

  get filteredTemplates(): ComponentTemplate[] {
    const q = this.tplSearch.trim().toLowerCase();
    return this.componentTemplates.filter((c) => !q || [c.code, this.typeNamesOf(c), this.templateModels(c)].some((v) => v.toLowerCase().includes(q)));
  }

  template(code: string): ComponentTemplate | null {
    return code ? (this.componentTemplates.find((c) => c.code === code) ?? null) : null;
  }

  typeNamesOf(c: ComponentTemplate): string {
    return c.typeIds.map((id) => this.types.find((t) => t.id === id)?.name ?? '').filter(Boolean).join(', ');
  }

  /** Models that use a component template. */
  templateModels(c: ComponentTemplate): string {
    return this.modelRows
      .filter((r) => r.m.spec.componentTemplate === c.code)
      .map((r) => r.m.name)
      .join(', ');
  }

  toggleTemplate(c: ComponentTemplate): void {
    this.expandedTpl = this.expandedTpl === c.code ? null : c.code;
  }

  // ===== Model Master details =====

  openModelDetail(m: AssetModel, tab: DrawerTab = 'overview'): void {
    this.openMenu = null;
    this.detailModel = m;
    this.drawerTab = tab;
  }

  closeModelDetail(): void {
    this.detailModel = null;
  }

  isEndOfSupport(m: AssetModel): boolean {
    return !!m.spec.endOfSupport && m.spec.endOfSupport < TODAY_ISO;
  }

  /** Fields that registration auto-fills when this model is selected (model inheritance). */
  inheritance(m: AssetModel): { field: string; value: string; source: DataSource; owner: string }[] {
    const t = this.typeOf(m);
    const s = m.spec;
    return [
      { field: 'Asset Type', value: t?.name ?? '–', source: 'LM', owner: 'Asset Types' },
      { field: 'Category › Subcategory', value: t ? this.categoryPath(t.categoryId) : '–', source: 'LM', owner: 'Asset Categories' },
      { field: 'Manufacturer', value: m.manufacturer || '–', source: 'LM', owner: 'Manufacturer Master' },
      { field: 'Model / Model Number', value: `${m.name} (${m.code})`, source: 'LM', owner: 'Model Master' },
      { field: 'Asset Tag Numbering', value: t ? this.numberingFor(t) : '–', source: 'BE', owner: 'Category rule' },
      { field: 'Technical Specifications', value: s.specs.map((x) => `${x.label}: ${x.value || '–'}`).join(' · ') || '–', source: 'LM', owner: 'Model Master' },
      { field: 'Installed Components', value: s.componentTemplate || 'No template', source: 'LM', owner: 'Component Template' },
      { field: 'Maintenance Plan', value: s.maintenanceTemplate || '–', source: 'LM', owner: 'from Maintenance' },
      { field: 'Inspection Checklist', value: s.inspectionTemplate || '–', source: 'LM', owner: 'from Inspection' },
      { field: 'Warranty Expiry', value: s.warrantyMonths !== null ? `Install date + ${s.warrantyMonths} months` : '–', source: 'BE', owner: 'Warranty & Contracts' },
      { field: 'Expected End of Life', value: s.usefulLifeYears !== null ? `Install date + ${s.usefulLifeYears} years` : '–', source: 'BE', owner: 'Asset Lifecycle' },
      { field: 'Meters & Sensors', value: [...s.meters, ...s.sensors].join(', ') || 'None', source: 'LM', owner: 'Tracking & IoT' },
    ];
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
    this.typeModalOpen = false;
    this.modelModalOpen = false;
    this.mfrModalOpen = false;
    if (!this.deleteTarget) this.detailModel = null;
    this.deleteTarget = null;
  }

  trackById(_: number, row: { id: string }): string {
    return row.id;
  }

  private showToast(message: string): void {
    pushToast(message);
  }
}
