import { Component, HostListener, OnDestroy, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Box,
  Building2,
  ChartColumn,
  Check,
  ChevronDown,
  Copy,
  Download,
  Eye,
  Factory,
  Layers,
  LayoutGrid,
  List,
  Map as MapIcon,
  MapPin,
  Maximize,
  Pencil,
  Plus,
  RotateCcw,
  Search,
  Settings,
  ShieldCheck,
  Trash2,
  Users,
  X,
  ZoomIn,
  ZoomOut,
  ClipboardList,
  Flag,
  Waypoints,
} from 'lucide-angular';
import { ALL_SITES, AuthService, SiteScopeService, siteIdOf } from 'shared-ui';
import { forkJoin } from 'rxjs';
import { LocationManagementApiService, LocationParent, LocationSummary } from './location-management-api.service';
import { Criticality, LocationLevel, LocationRecord, LocationStatus } from './location.model';

type DetailTab = 'details' | 'hierarchy' | 'geofence' | 'assets' | 'sla' | 'capacity' | 'documents' | 'activity';

const rec = (r: Partial<LocationRecord> & Pick<LocationRecord, 'code' | 'name' | 'level' | 'parent' | 'type' | 'totalAssets' | 'openJobs'>): LocationRecord => ({
  site: '', department: 'Production', status: 'Active', description: '', area: 0, capacity: 0, layout: 'Production Line', environment: 'Indoor',
  criticality: 'Medium', operationHours: '24 x 7', allowJobExecution: true, trackMaterial: true, applicableInspection: true, restricted: false,
  activeJobs: 0, resources: 0, utilization: 0, ...r,
});

const PARENT_LEVEL: Record<LocationLevel, LocationLevel | null> = { Site: null, Building: 'Site', Floor: 'Building', Zone: 'Floor' };

function blankDraft(): LocationRecord {
  return rec({ code: '', name: '', level: 'Zone', parent: '', type: 'Work Zone', totalAssets: 0, openJobs: 0 });
}

@Component({
  selector: 'app-location-management',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './location-management.html',
  styleUrls: ['../job-templates/job-master.css', './location-management.css', '../shared/wip-purple-theme.css'],
})
export class LocationManagement implements OnDestroy {
  readonly icons = {
    Box, Building2, ChartColumn, Check, ChevronDown, ClipboardList, Copy, Download, Eye, Factory, Flag, Layers, LayoutGrid, List, MapIcon, MapPin, Maximize,
    Pencil, Plus, RotateCcw, Search, Settings, ShieldCheck, Trash2, Users, Waypoints, X, ZoomIn, ZoomOut,
  };
  readonly detailTabs: { key: DetailTab; label: string }[] = [
    { key: 'details', label: 'Details' }, { key: 'hierarchy', label: 'Hierarchy & Mapping' }, { key: 'geofence', label: 'Geofence / Zone' },
    { key: 'assets', label: 'Assets & Resources' }, { key: 'sla', label: 'SLA & Rules' }, { key: 'capacity', label: 'Capacity & Utilization' },
    { key: 'documents', label: 'Documents' }, { key: 'activity', label: 'Activity & History' },
  ];
  readonly levels: LocationLevel[] = ['Site', 'Building', 'Floor', 'Zone'];
  readonly types = ['Plant / Facility', 'Production', 'Production Floor', 'Work Zone', 'QC / Inspection', 'Storage', 'Warehouse'];
  readonly departments = ['Production', 'Quality', 'Logistics', 'Maintenance'];
  readonly layouts = ['Production Line', 'Open Floor', 'Racking', 'Cellular'];
  readonly environments = ['Indoor', 'Outdoor', 'Cleanroom'];
  readonly criticalities: Criticality[] = ['Low', 'Medium', 'High'];

  /** Locations from GET /api/location-masters */
  locations: LocationRecord[] = [];
  /** Cards from GET /api/location-masters/summary (null until loaded) */
  summary: LocationSummary | null = null;
  loading = true;
  error = '';
  busy = false;
  private readonly api = inject(LocationManagementApiService);
  private readonly auth = inject(AuthService);

  search = '';
  fLevel = '';
  fSite = '';
  fStatus = '';
  view: 'list' | 'grid' = 'list';
  sortAsc = true;
  selected = new Set<string>();
  addMenu = false;

  openCode: string | null = null;
  tab: DetailTab = 'details';
  /** Working copy of the open location; written back on Save. */
  draft: LocationRecord | null = null;
  zoom = 1;
  /** Eye icon opens the details read-only; the pencil (or Edit) unlocks them. */
  readOnly = false;

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.load();
  }

  /** Loads the locations and the cards; keeps the open location open. */
  load(openCode: string | null = this.openCode): void {
    this.loading = true;
    this.error = '';
    forkJoin({ list: this.api.list(), summary: this.api.summary() }).subscribe({
      next: ({ list, summary }) => {
        this.locations = list;
        this.summary = summary;
        this.loading = false;
        this.openCode = openCode && list.some((l) => l.code === openCode) ? openCode : null;
        this.syncDraft();
      },
      error: (err) => {
        this.loading = false;
        this.error = this.auth.errorMessage(err, 'Could not load locations. Check that the WIP service is running.');
      },
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Lookups & counts =====
  /** Site chosen in the header; site names that match no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private get siteLocations(): LocationRecord[] {
    return this.locations.filter((l) => !siteIdOf(l.site) || this.siteScope.matches(l.site));
  }
  /** Close an open location that the new site no longer shows. */
  private readonly siteSync = effect(() => {
    this.siteScope.selected();
    untracked(() => { if (this.openCode && !this.siteLocations.some((l) => l.code === this.openCode)) this.closeDetail(); });
  });

  get sites(): string[] { return [...new Set(this.locations.map((l) => l.site))]; }
  countLevel(level: LocationLevel): number {
    const s = this.summary;
    if (s && this.siteScope.selected() === ALL_SITES) return { Site: s.sites, Building: s.buildings, Floor: s.floors, Zone: s.zones }[level];
    return this.siteLocations.filter((l) => l.level === level).length;
  }
  get activeCount(): number { return this.siteLocations.filter((l) => l.status === 'Active').length; }
  get open(): LocationRecord | undefined { return this.locations.find((l) => l.code === this.openCode); }
  parentName(l: LocationRecord): string { return this.locations.find((x) => x.code === l.parent)?.name ?? '—'; }
  parentOptions(level: LocationLevel, exclude = ''): LocationRecord[] {
    const pl = PARENT_LEVEL[level];
    return pl ? this.locations.filter((l) => l.level === pl && l.code !== exclude) : [];
  }

  // ===== Filtering =====
  get filtered(): LocationRecord[] {
    const q = this.search.trim().toLowerCase();
    const hits = this.assetHits;
    const rows = this.siteLocations.filter((l) =>
      (!q || `${l.code} ${l.name} ${l.site} ${l.type}`.toLowerCase().includes(q)) && (!this.fLevel || l.level === this.fLevel) && (!this.fSite || l.site === this.fSite) && (!this.fStatus || l.status === this.fStatus) &&
      (!hits || hits.includes(l.code)));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.code.localeCompare(b.code));
  }

  resetFilters(): void { this.search = this.fLevel = this.fSite = this.fStatus = this.assetQuery = ''; this.assetHits = null; }

  // ===== Find asset (GET /api/location-masters/asset/{assetId}) =====
  assetQuery = '';
  /** Codes of the locations holding the searched asset (null = no asset filter) */
  assetHits: string[] | null = null;

  onAssetQuery(value: string): void { if (!value?.trim()) this.assetHits = null; }

  findAsset(): void {
    const id = this.assetQuery.trim();
    if (!id) { this.assetHits = null; return; }
    if (this.busy) return;
    this.busy = true;
    this.api.byAsset(id).subscribe({
      next: (list) => {
        this.busy = false;
        this.assetHits = list.map((l) => l.code);
        this.showToast(list.length ? `${id} is placed at ${list.map((l) => `${l.code} – ${l.name}`).join(', ')}.` : `${id} is not placed at any location.`, !list.length);
      },
      error: (err) => this.fail(err, `Could not look up asset ${id}.`),
    });
  }
  levelClass(l: LocationLevel): string { return 'lvl--' + l.toLowerCase(); }
  levelIcon(l: LocationLevel) { return { Site: this.icons.Factory, Building: this.icons.Building2, Floor: this.icons.Layers, Zone: this.icons.Settings }[l]; }

  // ===== Selection =====
  get allSelected(): boolean { return this.filtered.length > 0 && this.filtered.every((l) => this.selected.has(l.code)); }
  toggleAll(on: boolean): void { this.filtered.forEach((l) => (on ? this.selected.add(l.code) : this.selected.delete(l.code))); }
  toggleRow(code: string, on: boolean): void { if (on) this.selected.add(code); else this.selected.delete(code); }

  // ===== Detail =====
  private syncDraft(): void { const o = this.open; this.draft = o ? { ...o } : null; }

  view_(l: LocationRecord, readOnly = false): void {
    this.readOnly = readOnly;
    this.openCode = l.code;
    this.tab = 'details';
    this.syncDraft();
    setTimeout(() => document.getElementById('lm-detail')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  closeDetail(): void { this.openCode = null; this.draft = null; }

  get descLength(): number { return this.draft?.description.length ?? 0; }

  save(): void {
    const o = this.open;
    const d = this.draft;
    if (!o || !d || this.busy) return;
    if (!d.name.trim()) return this.showToast('Enter a location name.', true);
    this.busy = true;
    this.api.update(d, this.parentId(d.parent)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.readOnly = true;
        this.showToast(`${saved.name} saved.`);
        this.load(saved.code);
      },
      error: (err) => this.fail(err, `Could not save ${d.name}.`),
    });
  }

  /** PATCH /api/location-masters/{id}/status */
  toggleStatus(o: LocationRecord): void {
    if (!o.id || this.busy) return;
    const next: LocationStatus = o.status === 'Active' ? 'Inactive' : 'Active';
    this.busy = true;
    this.api.setStatus(o, next).subscribe({
      next: (saved) => {
        this.busy = false;
        this.showToast(`${saved.name} is now ${saved.status}.`);
        this.load(saved.code);
      },
      error: (err) => this.fail(err, `Could not change the status of ${o.name}.`),
    });
  }

  clone(l: LocationRecord): void {
    if (this.busy) return;
    this.busy = true;
    this.api.duplicate(l).subscribe({
      next: (copy) => {
        this.busy = false;
        this.showToast(`Cloned as ${copy.code}.`);
        this.load(copy.code);
        this.readOnly = false;
        this.tab = 'details';
      },
      error: (err) => this.fail(err, `Could not clone ${l.name}.`),
    });
  }

  remove(l: LocationRecord): void {
    if (this.busy) return;
    if (this.locations.some((x) => x.parent === l.code)) return this.showToast(`Remove the locations under ${l.name} first.`, true);
    if (!confirm(`Delete ${l.code} – ${l.name}?`)) return;
    this.busy = true;
    this.api.remove(l).subscribe({
      next: () => {
        this.busy = false;
        this.selected.delete(l.code);
        if (this.openCode === l.code) this.closeDetail();
        this.showToast(`${l.name} deleted.`);
        this.load();
      },
      error: (err) => this.fail(err, `Could not delete ${l.name}.`),
    });
  }

  /** API id of a parent, from its location code. */
  private parentId(code: string): string | null {
    return code ? (this.locations.find((l) => l.code === code)?.id ?? null) : null;
  }

  private fail(err: unknown, fallback: string): void {
    this.busy = false;
    this.showToast(this.auth.errorMessage(err, fallback), true);
  }

  // ===== Add location =====
  createOpen = false;
  addDraft: LocationRecord = blankDraft();
  showErrors = false;
  /** Parent dropdown of the Add dialog, from GET /api/location-masters/parents?level= */
  addParents: LocationParent[] = [];
  parentsLoading = false;

  openAdd(level: LocationLevel): void {
    this.addMenu = false;
    this.addDraft = { ...blankDraft(), level, type: level === 'Site' ? 'Plant / Facility' : level === 'Building' ? 'Production' : level === 'Floor' ? 'Production Floor' : 'Work Zone' };
    this.addDraft.parent = '';
    this.addParents = [];
    this.showErrors = false;
    this.createOpen = true;
    if (!PARENT_LEVEL[level]) return;
    this.parentsLoading = true;
    this.api.parents(level).subscribe({
      next: (list) => {
        this.parentsLoading = false;
        this.addParents = list;
        if (this.addDraft.level === level) this.addDraft.parent = list[0]?.code ?? '';
      },
      error: (err) => {
        this.parentsLoading = false;
        this.showToast(this.auth.errorMessage(err, `Could not load the parents a ${level} can sit under.`), true);
      },
    });
  }

  createLocation(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (this.busy || !d.name.trim() || (PARENT_LEVEL[d.level] && !d.parent)) return;
    this.busy = true;
    const parentId = this.addParents.find((p) => p.code === d.parent)?.id ?? this.parentId(d.parent);
    this.api.create(d, parentId).subscribe({
      next: (created) => {
        this.busy = false;
        this.createOpen = false;
        this.showToast(`${created.name} added as ${created.code}.`);
        this.load(created.code);
      },
      error: (err) => this.fail(err, `Could not add ${d.name.trim()}.`),
    });
  }

  // ===== Export =====
  /** Server CSV (GET /api/location-masters/export) with the search, level, site and status filters. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    this.api.exportCsv({ search: this.search.trim(), level: this.fLevel, site: this.fSite, status: this.fStatus }).subscribe({
      next: (blob) => {
        this.busy = false;
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        const d = new Date();
        a.href = url;
        a.download = `locations-${d.getFullYear()}${String(d.getMonth() + 1).padStart(2, '0')}${String(d.getDate()).padStart(2, '0')}.csv`;
        a.click();
        URL.revokeObjectURL(url);
      },
      error: (err) => this.fail(err, 'Could not export the locations.'),
    });
  }

  // ===== Map =====
  zoomBy(step: number): void { this.zoom = Math.min(2, Math.max(0.6, +(this.zoom + step).toFixed(2))); }
  get utilOffset(): number { return 2 * Math.PI * 20 * (1 - (this.open?.utilization ?? 0) / 100); }

  stub(what: string): void { this.showToast(`${what} will be available once it is wired up.`); }

  @HostListener('document:click')
  onDocClick(): void { this.addMenu = false; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.createOpen = false; this.addMenu = false; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
