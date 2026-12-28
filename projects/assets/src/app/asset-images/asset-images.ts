import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  CloudUpload,
  Download,
  EllipsisVertical,
  Eye,
  History,
  Image as ImageIcon,
  LayoutGrid,
  List,
  Maximize2,
  Pencil,
  Plus,
  Printer,
  RefreshCw,
  Search,
  Star,
  Trash2,
  Upload,
  X,
} from 'lucide-angular';
import {
  ASSET_TYPE_ICONS,
  AssetHeader,
  AssetTabLink,
  assetTabs,
  conditionPill,
  criticalityPill,
  statusPill, pushToast } from 'shared-ui';
import { Observable, Subscription, finalize, of, switchMap } from 'rxjs';
import { ImageEvent } from '../asset-details/asset-details';
import { apiErrorMessage } from '../services/asset-api';
import { AssetLookupService, AssetOption } from '../asset-documents/asset-lookup.service';
import { ApiImage, AssetImagesService } from './asset-images.service';
import { ExportMenu, ExportRequest } from 'shared-ui';

type AssetImage = ApiImage;

type ViewMode = 'grid' | 'list';

/** Images of one asset uploaded together: one row in the all-assets list. */
interface ImageGroup {
  key: string;
  images: AssetImage[];
}

/** Sample images have no batch, so those of one asset uploaded on the same day by the same person count as one upload. */
function uploadKey(img: AssetImage): string {
  return img.batch ?? `${img.assetTag}|${img.uploadedAt.slice(0, 10)}|${img.uploadedBy}`;
}

/** One file waiting in the upload dialog. */
interface PendingUpload {
  file: File;
  previewUrl: string;
  title: string;
  width: number;
  height: number;
}

interface UploadForm {
  items: PendingUpload[];
  /** Assets that receive the images (each gets its own copy). */
  assets: string[];
  type: string;
  tags: string;
  location: string;
  description: string;
  remarks: string;
}

interface EditForm {
  id: number;
  title: string;
  description: string;
  type: string;
  tags: string;
  location: string;
  remarks: string;
}

const MAX_FILE_BYTES = 50 * 1024 * 1024;
const MB = 1024 * 1024;

/** Each asset's primary image (isPrimary from the API), by asset key, so the header finds it quickly. */
const ASSET_PHOTO = new Map<string, string>();

/** Remembers the primary image of every asset in the list. */
function rememberPrimary(images: AssetImage[]): void {
  for (const i of images as ApiImage[]) if (i.isPrimary && i.assetTag) ASSET_PHOTO.set(i.assetTag, i.apiId);
}

@Component({
  selector: 'app-asset-images',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ExportMenu],
  templateUrl: './asset-images.html',
  // Split to keep each stylesheet under the anyComponentStyle budget
  styleUrls: ['./asset-images.css', './asset-images-preview.css', '../asset-documents/asset-documents-all.css'],
})
export class AssetImages implements OnDestroy {
  readonly icons = {
    ChevronDown, ChevronLeft, ChevronRight, CloudUpload, Download, EllipsisVertical, Eye, History, ImageIcon,
    LayoutGrid, List, Maximize2, Pencil, Plus, Printer, RefreshCw, Search, Star, Trash2, Upload, X,
  };

  /** The asset named by ?tag=; when it is missing or unknown the page shows a "not found" message. */
  asset: AssetHeader = EMPTY_HEADER;
  /** The registered asset behind `asset` (per-asset page). */
  private currentAsset: AssetOption | null = null;
  private loadSub?: Subscription;
  /** True while the asset's images are being fetched. */
  loading = false;
  /** Shown in the list when the images could not be loaded. */
  loadError = '';
  /** True while an upload, edit, replace or delete is being saved. */
  saving = false;
  notFound = false;
  requestedTag = '';
  readonly tabs: AssetTabLink[] = assetTabs('Images');
  readonly typeIcons = ASSET_TYPE_ICONS;
  readonly statusPill = statusPill;
  readonly conditionPill = conditionPill;
  readonly criticalityPill = criticalityPill;

  readonly imageTypes = ['Asset Overview', 'Component', 'Nameplate', 'Installation', 'Inspection', 'Maintenance', 'Damage / Defect', 'Other'];
  readonly pageSizes = [12, 24, 48];

  images: AssetImage[] = [];
  /** Asset Images menu page: images of every asset, with their asset name and ID. */
  allAssets = false;
  /** Registered assets for the asset filter and the upload dialog's asset picker. */
  assetOptions: AssetOption[] = [];
  assetFilter = '';
  /** Asset dropdown in the upload dialog. */
  assetPickerOpen = false;
  assetPickerSearch = '';
  /** Image used as the asset photo in the header. */
  headerImageId = 0;

  // ===== Filters, view, paging, selection =====
  search = '';
  typeFilter = '';
  tagFilter = '';
  uploaderFilter = '';
  /** '', 'last30', 'last365', or a year such as '2024'. */
  dateFilter = '';
  view: ViewMode = 'grid';
  pageSize = 12;
  page = 1;
  readonly checked = new Set<number>();

  // ===== Menus =====
  actionsOpen = false;
  bulkOpen = false;
  menuId: number | null = null;

  // ===== Preview =====
  previewOpen = true;
  previewId: number | null = null;
  lightboxOpen = false;
  /** Gallery popup for one upload's images (all-assets list). */
  gallery: AssetImage[] | null = null;
  galleryIndex = 0;

  // ===== Modals =====
  upload: UploadForm | null = null;
  uploadError = '';
  isDragging = false;
  edit: EditForm | null = null;
  editError = '';
  historyId: number | null = null;
  deleteIds: number[] | null = null;
  /** Image whose file is being replaced through the hidden file input. */
  private replaceId: number | null = null;

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  private readonly api = inject(AssetImagesService);
  private readonly lookup = inject(AssetLookupService);
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    const route = inject(ActivatedRoute);
    this.allAssets = route.snapshot.data['allAssets'] === true;
    if (this.allAssets) {
      // The menu page opens on the table (one row per upload); the asset tab keeps the grid
      this.view = 'list';
      this.loadAll();
      return;
    }
    route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => this.load(params.get('tag')));
  }

  /** Lists the images of every asset, and the registered assets for the picker and filter. */
  private loadAll(): void {
    this.loading = true;
    this.loadError = '';
    this.lookup.listAssets().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (assets) => (this.assetOptions = assets),
      error: (err) => this.showToast(apiErrorMessage(err, 'Could not load the asset list.')),
    });
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef), finalize(() => (this.loading = false))).subscribe({
      next: (images) => {
        rememberPrimary(images);
        this.images = images;
        this.previewId = images[0]?.id ?? null;
        this.loadFilterOptions();
      },
      error: (err) => (this.loadError = apiErrorMessage(err, 'Could not load the images.')),
    });
  }

  assetName(img: AssetImage): string {
    return img.assetName || this.assetOptions.find((a) => a.id === img.assetRegistrationId)?.name || '-';
  }

  /** True for the image used as its asset's photo. */
  isAssetPhoto(img: AssetImage): boolean {
    return !!img.assetTag && ASSET_PHOTO.get(img.assetTag) === img.apiId;
  }

  /** Shows the asset named in the URL (asset tag or registration id), with its images. */
  private load(tag: string | null): void {
    this.loadSub?.unsubscribe(); // the user moved on to another asset
    this.requestedTag = tag ?? '';
    this.notFound = false;
    this.currentAsset = null;
    this.images = [];
    this.headerImageId = 0;
    this.previewOpen = true;
    this.previewId = null;
    this.loading = true;
    this.loadError = '';
    this.loadSub = this.lookup
      .findAsset(tag)
      .pipe(
        switchMap((asset) => {
          if (!asset) {
            this.notFound = true;
            return of(null);
          }
          this.currentAsset = asset;
          this.asset = asset.header;
          this.assetOptions = [asset];
          return this.api.list(asset.id);
        }),
        finalize(() => (this.loading = false)),
      )
      .subscribe({
        next: (images) => {
          if (!images) return;
          rememberPrimary(images);
          this.images = images;
          const photo = ASSET_PHOTO.get(this.asset.tag);
          this.headerImageId = images.find((i) => i.apiId === photo)?.id ?? 0;
          this.previewId = images[0]?.id ?? null;
          this.loadFilterOptions(this.currentAsset?.id);
        },
        error: (err) => {
          this.loadError = apiErrorMessage(err, 'Could not load the images.');
          this.showToast(this.loadError);
        },
      });
    this.lightboxOpen = false;
    this.checked.clear();
    this.clearFilters();
    this.closeMenus();
  }

  ngOnDestroy(): void {
    this.loadSub?.unsubscribe();
    this.upload?.items.forEach((p) => URL.revokeObjectURL(p.previewUrl));
    clearTimeout(this.toastTimer);
  }

  // ===== Lookups =====

  /** The chosen asset photo, else the asset's default picture, else null (the header shows the type icon). */
  get headerImage(): string | null {
    return this.images.find((i) => i.id === this.headerImageId)?.src ?? this.asset.image;
  }

  /** Filter bar options, from GET /api/asset-images/filters (values in use) */
  filterTypes: string[] = [];
  tagOptions: string[] = [];
  uploaderOptions: string[] = [];

  private loadFilterOptions(assetRegistrationId?: string): void {
    this.api.filters(assetRegistrationId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (f) => {
        this.filterTypes = f.imageTypes ?? [];
        this.tagOptions = f.tags ?? [];
        this.uploaderOptions = f.uploaders ?? [];
      },
      error: (err) => this.showToast(apiErrorMessage(err, 'Could not load the image filters.')),
    });
  }

  /** Reloads the filter options after images were added, changed or deleted. */
  private refreshFilterOptions(): void {
    this.loadFilterOptions(this.allAssets ? undefined : this.currentAsset?.id);
  }

  get yearOptions(): string[] {
    return [...new Set(this.images.map((i) => i.uploadedAt.slice(0, 4)))].sort().reverse();
  }

  formatSize(bytes: number): string {
    return bytes >= MB ? `${(bytes / MB).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  private matchesDate(image: AssetImage): boolean {
    if (!this.dateFilter) return true;
    if (/^\d{4}$/.test(this.dateFilter)) return image.uploadedAt.startsWith(this.dateFilter);
    const days = this.dateFilter === 'last30' ? 30 : 365;
    const since = toIsoDate(new Date(Date.now() - days * 86_400_000));
    return image.uploadedAt.slice(0, 10) >= since;
  }

  get filtered(): AssetImage[] {
    const q = this.search.trim().toLowerCase();
    return this.images.filter(
      (i) =>
        (!this.assetFilter || i.assetTag === this.assetFilter) &&
        (!this.typeFilter || i.type === this.typeFilter) &&
        (!this.tagFilter || i.tags.includes(this.tagFilter)) &&
        (!this.uploaderFilter || i.uploadedBy === this.uploaderFilter) &&
        this.matchesDate(i) &&
        (!q ||
          [i.title, i.description, i.type, i.fileName, i.remarks, i.assetTag ?? '', this.allAssets ? this.assetName(i) : '', ...i.tags]
            .some((v) => v.toLowerCase().includes(q))),
    );
  }

  /** The all-assets list shows one row per upload instead of one per image. */
  get listGrouped(): boolean {
    return this.allAssets && this.view === 'list';
  }

  /** Filtered images grouped by upload, in list order. */
  get groups(): ImageGroup[] {
    const map = new Map<string, ImageGroup>();
    for (const img of this.filtered) {
      const key = uploadKey(img);
      const group = map.get(key);
      if (group) group.images.push(img);
      else map.set(key, { key, images: [img] });
    }
    return [...map.values()];
  }

  get pageGroups(): ImageGroup[] {
    const start = (this.safePage - 1) * this.pageSize;
    return this.groups.slice(start, start + this.pageSize);
  }

  get pageCount(): number {
    const total = this.listGrouped ? this.groups.length : this.filtered.length;
    return Math.max(1, Math.ceil(total / this.pageSize));
  }

  get pageNumbers(): number[] {
    return Array.from({ length: this.pageCount }, (_, i) => i + 1);
  }

  get safePage(): number {
    return Math.min(this.page, this.pageCount);
  }

  get pageItems(): AssetImage[] {
    if (this.listGrouped) return this.pageGroups.flatMap((g) => g.images);
    const start = (this.safePage - 1) * this.pageSize;
    return this.filtered.slice(start, start + this.pageSize);
  }

  get rangeLabel(): string {
    const total = this.listGrouped ? this.groups.length : this.filtered.length;
    if (!total) return 'No images';
    const start = (this.safePage - 1) * this.pageSize + 1;
    const range = `Showing ${start} - ${Math.min(start + this.pageSize - 1, total)} of ${total}`;
    return this.listGrouped ? `${range} uploads (${this.filtered.length} images)` : `${range} images`;
  }

  rowNumber(index: number): number {
    return (this.safePage - 1) * this.pageSize + index + 1;
  }

  goToPage(page: number): void {
    this.page = Math.min(Math.max(1, page), this.pageCount);
  }

  onFilterChange(): void {
    this.page = 1;
  }

  get hasFilters(): boolean {
    return !!(this.search || this.assetFilter || this.typeFilter || this.tagFilter || this.uploaderFilter || this.dateFilter);
  }

  clearFilters(): void {
    this.search = this.assetFilter = this.typeFilter = this.tagFilter = this.uploaderFilter = this.dateFilter = '';
    this.page = 1;
  }

  // ===== Selection =====

  get selectedIds(): number[] {
    return this.images.filter((i) => this.checked.has(i.id)).map((i) => i.id);
  }

  get allPageChecked(): boolean {
    return this.pageItems.length > 0 && this.pageItems.every((i) => this.checked.has(i.id));
  }

  get somePageChecked(): boolean {
    return !this.allPageChecked && this.pageItems.some((i) => this.checked.has(i.id));
  }

  toggleAll(on: boolean): void {
    this.pageItems.forEach((i) => (on ? this.checked.add(i.id) : this.checked.delete(i.id)));
  }

  groupChecked(g: ImageGroup): boolean {
    return g.images.every((i) => this.checked.has(i.id));
  }

  groupPartlyChecked(g: ImageGroup): boolean {
    return !this.groupChecked(g) && g.images.some((i) => this.checked.has(i.id));
  }

  toggleGroup(g: ImageGroup, on: boolean): void {
    g.images.forEach((i) => (on ? this.checked.add(i.id) : this.checked.delete(i.id)));
  }

  /** Distinct values across a group, e.g. its image types or tags. */
  distinct(g: ImageGroup, pick: (i: AssetImage) => string[]): string[] {
    return [...new Set(g.images.flatMap(pick))];
  }

  readonly typeOf = (i: AssetImage): string[] => [i.type];
  readonly tagsOf = (i: AssetImage): string[] => i.tags;

  groupIds(g: ImageGroup): number[] {
    return g.images.map((i) => i.id);
  }

  isGroupSelected(g: ImageGroup): boolean {
    return this.previewOpen && g.images.some((i) => i.id === this.previewId);
  }

  downloadGroup(g: ImageGroup): void {
    this.closeMenus();
    g.images.forEach((i) => this.download(i));
  }

  groupSize(g: ImageGroup): number {
    return g.images.reduce((sum, i) => sum + i.size, 0);
  }

  // ===== Gallery popup =====

  openGallery(g: ImageGroup, index = 0): void {
    this.closeMenus();
    this.gallery = g.images;
    this.galleryIndex = index;
  }

  get galleryImage(): AssetImage | undefined {
    return this.gallery?.[this.galleryIndex];
  }

  galleryStep(direction: 1 | -1): void {
    const n = this.gallery?.length ?? 0;
    if (n) this.galleryIndex = (this.galleryIndex + direction + n) % n;
  }

  /** Closes the popup and shows the image in the preview panel. */
  galleryDetails(img: AssetImage): void {
    this.gallery = null;
    this.openPreview(img);
  }

  toggleChecked(id: number, on: boolean): void {
    if (on) this.checked.add(id);
    else this.checked.delete(id);
  }

  // ===== Menus =====

  toggleActions(event: Event): void {
    event.stopPropagation();
    const open = !this.actionsOpen;
    this.closeMenus();
    this.actionsOpen = open;
  }

  toggleBulk(event: Event): void {
    event.stopPropagation();
    const open = !this.bulkOpen;
    this.closeMenus();
    this.bulkOpen = open;
  }

  toggleMenu(event: Event, id: number): void {
    event.stopPropagation();
    const open = this.menuId !== id;
    this.closeMenus();
    this.menuId = open ? id : null;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.actionsOpen = this.bulkOpen = this.assetPickerOpen = false;
    this.menuId = null;
  }

  @HostListener('document:keydown', ['$event'])
  onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      this.closeMenus();
      if (this.gallery) {
        this.gallery = null;
        return;
      }
      if (this.lightboxOpen) {
        this.lightboxOpen = false;
        return;
      }
      this.upload = this.edit = null;
      this.historyId = null;
      this.deleteIds = null;
      return;
    }
    // Arrow keys page through images, unless the user is typing or a dialog is open
    const target = event.target as HTMLElement;
    const typing = /^(INPUT|SELECT|TEXTAREA)$/.test(target.tagName);
    if (this.gallery && !typing) {
      if (event.key === 'ArrowLeft') this.galleryStep(-1);
      if (event.key === 'ArrowRight') this.galleryStep(1);
      return;
    }
    const dialogOpen = !!(this.upload || this.edit || this.historyId !== null || this.deleteIds);
    if (typing || dialogOpen || !(this.previewOpen || this.lightboxOpen)) return;
    if (event.key === 'ArrowLeft') this.step(-1);
    if (event.key === 'ArrowRight') this.step(1);
  }

  tabClick(tab: AssetTabLink): void {
    if (!tab.path && !tab.active) this.showToast(`${tab.label} is not available in this demo.`);
  }

  // ===== Preview =====

  get previewImage(): AssetImage | undefined {
    return this.images.find((i) => i.id === this.previewId);
  }

  /** Position of the previewed image within the filtered list, e.g. "1 / 24". */
  get previewCounter(): string {
    const list = this.filtered;
    const index = list.findIndex((i) => i.id === this.previewId);
    return index >= 0 ? `${index + 1} / ${list.length}` : `– / ${list.length}`;
  }

  openPreview(image: AssetImage): void {
    this.closeMenus();
    this.previewOpen = true;
    this.previewId = image.id;
  }

  closePreview(): void {
    this.previewOpen = false;
  }

  /** Previous / next image in the filtered list, wrapping round. */
  step(direction: 1 | -1): void {
    const list = this.filtered;
    if (!list.length) return;
    const index = list.findIndex((i) => i.id === this.previewId);
    const next = index < 0 ? 0 : (index + direction + list.length) % list.length;
    this.previewId = list[next].id;
    // Keep the grid on the page that holds the previewed image
    this.page = Math.floor(next / this.pageSize) + 1;
  }

  openLightbox(image?: AssetImage): void {
    this.closeMenus();
    if (image) this.previewId = image.id;
    this.lightboxOpen = true;
  }

  /** POST /api/asset-images/{id}/primary: the image becomes the asset's primary image (header and Asset 360 profile). */
  setAsAssetPhoto(image: AssetImage): void {
    this.closeMenus();
    if (this.isAssetPhoto(image)) return;
    this.api.setPrimary(image.apiId).subscribe({
      next: () => {
        // The asset's other images lose the flag
        for (const i of this.images as ApiImage[]) if (i.assetRegistrationId === (image as ApiImage).assetRegistrationId) i.isPrimary = i.apiId === image.apiId;
        if (image.assetTag) ASSET_PHOTO.set(image.assetTag, image.apiId);
        if (!this.allAssets) this.headerImageId = image.id;
        this.showToast(`${image.title} is now the primary image.`);
      },
      error: (err) => this.showToast(apiErrorMessage(err, 'Could not set the primary image.')),
    });
  }

  // ===== Download / export =====

  download(image: AssetImage): void {
    this.closeMenus();
    this.lookup.download(image.src, image.fileName);
  }

  downloadSelected(): void {
    this.closeMenus();
    const items = this.images.filter((i) => this.checked.has(i.id));
    if (!items.length) {
      this.showToast('Select images first (switch to the list view to tick them).');
      return;
    }
    items.forEach((i) => this.download(i));
    this.showToast(`Downloading ${items.length} image(s).`);
  }

  exportRequest = (): ExportRequest<AssetImage> => ({
    title: this.allAssets ? 'Asset Images' : `Asset Images - ${this.asset.tag}`,
    fileBase: this.allAssets ? 'asset-images' : `${this.asset.tag}-images`,
    columns: [
      ...(this.allAssets ? [{ label: 'Asset Name', value: (i: AssetImage) => this.assetName(i) }, { label: 'Asset ID', value: (i: AssetImage) => i.assetTag ?? '' }] : []),
      { label: 'Image Name', key: 'title', width: 2 }, { label: 'Image Type', key: 'type' }, { label: 'Tags', value: (i) => i.tags.join('; ') },
      { label: 'Uploaded By', key: 'uploadedBy' }, { label: 'Upload Date', value: (i) => i.uploadedAt.replace('T', ' ') }, { label: 'Location', key: 'location' },
      { label: 'File Name', key: 'fileName' }, { label: 'File Size', value: (i) => this.formatSize(i.size) },
      { label: 'Resolution', value: (i) => (i.width ? `${i.width} x ${i.height}` : '-') },
      { label: 'Description', key: 'description', width: 2 }, { label: 'Remarks', key: 'remarks' },
    ],
    filters: this.allAssets ? { Search: this.search } : { Asset: `${this.asset.name} (${this.asset.tag})`, Search: this.search },
    rows: () => this.filtered,
  });

  print(): void {
    this.closeMenus();
    window.print();
  }

  // ===== Upload =====

  openUpload(): void {
    this.closeMenus();
    this.uploadError = '';
    this.upload = {
      items: [], assets: this.allAssets || !this.currentAsset ? [] : [this.currentAsset.tag], type: '', tags: '',
      // On the all-assets page an empty location means "each asset's own location"
      location: this.allAssets ? '' : this.asset.location, description: '', remarks: '',
    };
  }

  // Asset dropdown (all-assets page): pick one or more assets by name or ID

  toggleAssetPicker(event: Event): void {
    event.stopPropagation();
    this.assetPickerOpen = !this.assetPickerOpen;
    this.assetPickerSearch = '';
  }

  get pickerAssets(): AssetOption[] {
    const q = this.assetPickerSearch.trim().toLowerCase();
    return q ? this.assetOptions.filter((a) => a.name.toLowerCase().includes(q) || a.tag.toLowerCase().includes(q)) : this.assetOptions;
  }

  toggleUploadAsset(tag: string): void {
    const u = this.upload;
    if (!u) return;
    u.assets = u.assets.includes(tag) ? u.assets.filter((t) => t !== tag) : [...u.assets, tag];
  }

  get allPickerAssetsChosen(): boolean {
    const u = this.upload;
    return !!u && this.pickerAssets.length > 0 && this.pickerAssets.every((a) => u.assets.includes(a.tag));
  }

  toggleAllUploadAssets(on: boolean): void {
    const u = this.upload;
    if (!u) return;
    const tags = this.pickerAssets.map((a) => a.tag);
    u.assets = on ? [...new Set([...u.assets, ...tags])] : u.assets.filter((t) => !tags.includes(t));
  }

  /** Summary shown on the closed dropdown. */
  get uploadAssetsLabel(): string {
    const tags = this.upload?.assets ?? [];
    if (!tags.length) return 'Select assets';
    if (tags.length === 1) return `${this.assetOptions.find((a) => a.tag === tags[0])?.name ?? tags[0]} (${tags[0]})`;
    return `${tags.length} assets selected`;
  }

  closeUpload(): void {
    this.upload?.items.forEach((p) => URL.revokeObjectURL(p.previewUrl));
    this.upload = null;
  }

  onUploadFiles(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.addPending(Array.from(input.files ?? []));
    input.value = '';
  }

  onUploadDrop(event: DragEvent): void {
    event.preventDefault();
    this.isDragging = false;
    this.addPending(Array.from(event.dataTransfer?.files ?? []));
  }

  private addPending(files: File[]): void {
    const upload = this.upload;
    if (!upload) return;
    const rejected: string[] = [];
    for (const file of files) {
      if (!file.type.startsWith('image/') || file.size > MAX_FILE_BYTES) {
        rejected.push(file.name);
        continue;
      }
      const item: PendingUpload = {
        file,
        previewUrl: URL.createObjectURL(file),
        title: titleFromFileName(file.name),
        width: 0,
        height: 0,
      };
      upload.items = [...upload.items, item];
      readDimensions(item.previewUrl).then(([w, h]) => {
        item.width = w;
        item.height = h;
      });
    }
    this.uploadError = rejected.length ? `Not added (images only, up to 50 MB): ${rejected.join(', ')}` : '';
  }

  removePending(index: number): void {
    if (!this.upload) return;
    URL.revokeObjectURL(this.upload.items[index].previewUrl);
    this.upload.items = this.upload.items.filter((_, i) => i !== index);
  }

  saveUpload(): void {
    const u = this.upload;
    if (!u) return;
    if (!u.items.length) {
      this.uploadError = 'Choose at least one image.';
      return;
    }
    if (!u.assets.length) {
      this.uploadError = 'Select at least one asset.';
      return;
    }
    if (!u.type) {
      this.uploadError = 'Select the image type.';
      return;
    }
    if (u.items.some((p) => !p.title.trim())) {
      this.uploadError = 'Give every image a name.';
      return;
    }
    if (this.saving) return;
    // Every image goes to every selected asset; the copies share the uploaded file
    const ids = u.assets.map((tag) => this.assetOptions.find((a) => a.tag === tag)?.id ?? tag);
    const items = u.items.map((p) => ({ file: p.file, title: p.title, width: p.width, height: p.height }));
    const value = { type: u.type, tags: splitTags(u.tags), location: u.location, description: u.description, remarks: u.remarks };
    this.runSave(
      this.api.uploadToAssets(ids, items, value),
      (added) => {
        this.closeUpload();
        if (!added.length) {
          // The API saved the images but returned no records: reload the list to show them
          this.showToast(`${u.items.length} image${u.items.length > 1 ? 's' : ''} uploaded.`);
          if (this.allAssets) this.loadAll();
          else this.load(this.requestedTag || null);
          return;
        }
        this.images = [...added, ...this.images];
        this.refreshFilterOptions();
        this.clearFilters();
        this.page = 1;
        this.openPreview(added[0]);
        const perAsset = u.items.length;
        this.showToast(
          u.assets.length > 1
            ? `${perAsset} image${perAsset > 1 ? 's' : ''} uploaded to ${u.assets.length} assets.`
            : added.length === 1 ? `${added[0].title} uploaded.` : `${added.length} images uploaded.`,
        );
      },
      (message) => (this.uploadError = message),
    );
  }

  /** Runs a save request with the saving flag set, reporting errors through `onError`. */
  private runSave<T>(request: Observable<T>, onDone: (result: T) => void, onError: (message: string) => void): void {
    this.saving = true;
    request.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => (this.saving = false))).subscribe({
      next: onDone,
      error: (err) => onError(apiErrorMessage(err)),
    });
  }

  /** Puts an updated image in place of the one with the same local id. */
  private replaceImage(updated: AssetImage): void {
    this.images = this.images.map((i) => (i.id === updated.id ? updated : i));
    this.refreshFilterOptions();
    if (this.gallery) this.gallery = this.gallery.map((i) => (i.id === updated.id ? updated : i));
  }

  /** Values of the edit form for an image as it is now. */
  private editValue(image: AssetImage) {
    return {
      title: image.title, type: image.type, tags: image.tags, location: image.location, description: image.description, remarks: image.remarks,
    };
  }

  // ===== Replace file =====

  startReplace(image: AssetImage, input: HTMLInputElement): void {
    this.closeMenus();
    this.replaceId = image.id;
    input.click();
  }

  onReplaceFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const image = this.images.find((i) => i.id === this.replaceId);
    this.replaceId = null;
    if (!file || !image) return;
    if (!file.type.startsWith('image/') || file.size > MAX_FILE_BYTES) {
      this.showToast('Choose an image file up to 50 MB.');
      return;
    }
    if (this.saving) return;
    const localUrl = URL.createObjectURL(file);
    this.saving = true;
    readDimensions(localUrl).then(([width, height]) => {
      URL.revokeObjectURL(localUrl);
      this.runSave(
        this.api.update(image, this.editValue(image), { file, title: image.title, width, height }),
        (updated) => {
          this.replaceImage(updated);
          this.openPreview(updated);
          this.showToast(`${updated.title} replaced.`);
        },
        (message) => this.showToast(message),
      );
    });
  }

  // ===== Edit details =====

  openEdit(image: AssetImage): void {
    this.closeMenus();
    this.editError = '';
    this.edit = this.editFormOf(image);
    if (!image.apiId) return;
    // The form opens with the listed values, then takes the stored image (GET /api/asset-images/{id})
    this.api.get(image.apiId, image.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (fresh) => {
        if (this.edit?.id !== image.id) return; // closed or another image opened meanwhile
        // Keep the history already loaded from the event log when it is fuller than the record's own
        this.replaceImage({ ...fresh, history: image.history.length > fresh.history.length ? image.history : fresh.history });
        this.edit = this.editFormOf(fresh);
      },
      error: (err) => (this.editError = apiErrorMessage(err, 'Could not load the latest image details.')),
    });
  }

  private editFormOf(image: AssetImage): EditForm {
    return {
      id: image.id, title: image.title, description: image.description, type: image.type,
      tags: image.tags.join(', '), location: image.location, remarks: image.remarks,
    };
  }

  saveEdit(): void {
    const e = this.edit;
    if (!e) return;
    if (!e.title.trim() || !e.type) {
      this.editError = 'Enter the image name and type.';
      return;
    }
    const image = this.images.find((i) => i.id === e.id);
    if (!image || this.saving) return;
    const value = { title: e.title, type: e.type, tags: splitTags(e.tags), location: e.location, description: e.description, remarks: e.remarks };
    this.runSave(
      this.api.update(image, value),
      (updated) => {
        this.replaceImage(updated);
        this.edit = null;
        this.showToast('Image details saved.');
      },
      (message) => (this.editError = message),
    );
  }

  // ===== History =====

  openHistory(image: AssetImage): void {
    this.closeMenus();
    this.historyId = image.id;
    // The event log holds the full history; keep the summary from the record if it has none
    this.api.history(image).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (events) => {
        if (events.length) image.history = events;
      },
      error: () => undefined,
    });
  }

  get historyImage(): AssetImage | undefined {
    return this.images.find((i) => i.id === this.historyId);
  }

  get historyEvents(): ImageEvent[] {
    return [...(this.historyImage?.history ?? [])].reverse();
  }

  // ===== Delete =====

  askDelete(ids: number[]): void {
    this.closeMenus();
    if (!ids.length) {
      this.showToast('Select images first (switch to the list view to tick them).');
      return;
    }
    this.deleteIds = ids;
  }

  get deleteLabel(): string {
    const ids = this.deleteIds ?? [];
    return ids.length === 1 ? this.images.find((i) => i.id === ids[0])?.title ?? '' : `${ids.length} images`;
  }

  confirmDelete(): void {
    if (this.saving) return;
    const ids = new Set(this.deleteIds ?? []);
    const apiIds = this.images.filter((i) => ids.has(i.id)).map((i) => i.apiId);
    if (!apiIds.length) {
      this.deleteIds = null;
      return;
    }
    const request: Observable<unknown> = apiIds.length === 1 ? this.api.delete(apiIds[0]) : this.api.deleteMany(apiIds);
    this.runSave(
      request,
      () => {
        if (this.gallery) {
          this.gallery = this.gallery.filter((i) => !ids.has(i.id));
          if (!this.gallery.length) this.gallery = null;
          else this.galleryIndex = Math.min(this.galleryIndex, this.gallery.length - 1);
        }
        this.images = this.images.filter((i) => !ids.has(i.id));
        this.refreshFilterOptions();
        // An asset whose photo was deleted falls back to its default picture
        for (const [tag, apiId] of ASSET_PHOTO) if (apiIds.includes(apiId)) ASSET_PHOTO.delete(tag);
        ids.forEach((id) => this.checked.delete(id));
        if (ids.has(this.headerImageId)) this.headerImageId = 0;
        if (this.previewId !== null && ids.has(this.previewId)) {
          this.previewId = this.filtered[0]?.id ?? null;
          this.lightboxOpen = false;
        }
        this.showToast(ids.size === 1 ? 'Image deleted.' : `${ids.size} images deleted.`);
        this.deleteIds = null;
      },
      (message) => {
        this.deleteIds = null;
        this.showToast(message);
      },
    );
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}

// ===== Helpers =====

function pad(n: number): string {
  return String(n).padStart(2, '0');
}

function toIsoDate(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** Header shown until the asset is loaded. */
const EMPTY_HEADER: AssetHeader = {
  tag: '', name: '', category: '-', model: '-', location: '-', status: 'Active', condition: 'Good', criticality: 'Medium',
  image: null, icon: 'transformer',
};

function splitTags(text: string): string[] {
  return [...new Set(text.split(',').map((t) => t.trim()).filter(Boolean))];
}

/** "engine_bay-01.jpg" -> "Engine bay 01". */
function titleFromFileName(name: string): string {
  const base = name.replace(/\.[^.]+$/, '').replace(/[_-]+/g, ' ').trim();
  return base ? base.charAt(0).toUpperCase() + base.slice(1) : name;
}

/** Natural pixel size of an image URL; [0, 0] if it can't be read. */
function readDimensions(url: string): Promise<[number, number]> {
  return new Promise((resolve) => {
    const img = new Image();
    img.onload = () => resolve([img.naturalWidth, img.naturalHeight]);
    img.onerror = () => resolve([0, 0]);
    img.src = url;
  });
}

function saveUrl(url: string, name: string): void {
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
}
