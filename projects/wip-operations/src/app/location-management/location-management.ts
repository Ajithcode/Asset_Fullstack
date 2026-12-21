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
import { SiteScopeService, siteIdOf } from 'shared-ui';
import { Criticality, LocationLevel, LocationRecord } from './location.model';
import { mockOnly } from 'shared-ui';

type DetailTab = 'details' | 'hierarchy' | 'geofence' | 'assets' | 'sla' | 'capacity' | 'documents' | 'activity';

const rec = (r: Partial<LocationRecord> & Pick<LocationRecord, 'code' | 'name' | 'level' | 'parent' | 'type' | 'totalAssets' | 'openJobs'>): LocationRecord => ({
  site: 'Riverside Plant', department: 'Production', status: 'Active', description: '', area: 0, capacity: 0, layout: 'Production Line', environment: 'Indoor',
  criticality: 'Medium', operationHours: '24 x 7', allowJobExecution: true, trackMaterial: true, applicableInspection: true, restricted: false,
  activeJobs: 0, resources: 0, utilization: 0, ...r,
});

/** Static demo data until the location API is wired up. */
const LOCATIONS: LocationRecord[] = mockOnly(() => [
  rec({ code: 'LOC-S01', name: 'Riverside Plant', level: 'Site', parent: '', type: 'Plant / Facility', totalAssets: 38, openJobs: 86, area: 48000, capacity: 640, activeJobs: 86, resources: 212, utilization: 74, description: 'Primary manufacturing site.' }),
  rec({ code: 'B01', name: 'Production Block A', level: 'Building', parent: 'LOC-S01', type: 'Production', totalAssets: 24, openJobs: 42, area: 12400, capacity: 240, activeJobs: 42, resources: 96, utilization: 71, description: 'Main production building.' }),
  rec({ code: 'F01', name: 'Floor 1', level: 'Floor', parent: 'B01', type: 'Production Floor', totalAssets: 14, openJobs: 18, area: 6200, capacity: 120, activeJobs: 18, resources: 48, utilization: 69, description: 'Ground floor production area.' }),
  rec({
    code: 'Z-ASM-01', name: 'Assembly Zone – Line 1', level: 'Zone', parent: 'F01', type: 'Work Zone', totalAssets: 9, openJobs: 6, area: 1250, capacity: 60, activeJobs: 6, resources: 14, utilization: 78,
    description: 'Primary assembly line area for product assembly and sub-assembly operations.',
  }),
  rec({
    code: 'Z-QC-01', name: 'QC & Inspection Area', level: 'Zone', parent: 'F01', type: 'QC / Inspection', department: 'Quality', totalAssets: 4, openJobs: 4, area: 480, capacity: 18, activeJobs: 4, resources: 8, utilization: 62,
    layout: 'Open Floor', criticality: 'High', operationHours: '16 x 6', description: 'Final inspection and quality checks.',
  }),
  rec({ code: 'Z-MS-01', name: 'Material Store', level: 'Zone', parent: 'F01', type: 'Storage', department: 'Logistics', totalAssets: 6, openJobs: 3, area: 640, capacity: 12, activeJobs: 3, resources: 6, utilization: 55, layout: 'Racking', allowJobExecution: false, description: 'Raw material storage.' }),
  rec({ code: 'LOC-S02', name: 'Central Warehouse', level: 'Site', parent: '', type: 'Plant / Facility', totalAssets: 22, openJobs: 12, area: 8200, capacity: 80, description: 'Distribution warehouse.' }),
  rec({ code: 'B02', name: 'Warehouse B', level: 'Building', parent: 'LOC-S02', type: 'Warehouse', department: 'Logistics', totalAssets: 18, openJobs: 12, status: 'Inactive', area: 8200, capacity: 80, description: 'Under refurbishment.' }),
], []);

const LEVEL_PREFIX: Record<LocationLevel, string> = { Site: 'LOC-S', Building: 'B', Floor: 'F', Zone: 'Z-NEW-' };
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

  locations: LocationRecord[] = LOCATIONS;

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
    this.syncDraft();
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
  countLevel(level: LocationLevel): number { return this.siteLocations.filter((l) => l.level === level).length; }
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
    const rows = this.siteLocations.filter((l) =>
      (!q || `${l.code} ${l.name} ${l.site} ${l.type}`.toLowerCase().includes(q)) && (!this.fLevel || l.level === this.fLevel) && (!this.fSite || l.site === this.fSite) && (!this.fStatus || l.status === this.fStatus));
    return [...rows].sort((a, b) => (this.sortAsc ? 1 : -1) * a.code.localeCompare(b.code));
  }

  resetFilters(): void { this.search = this.fLevel = this.fSite = this.fStatus = ''; }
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
    if (!o || !d) return;
    if (!d.name.trim()) return this.showToast('Enter a location name.', true);
    Object.assign(o, d, { name: d.name.trim() });
    this.readOnly = true;
    this.showToast(`${o.name} saved.`);
  }

  clone(l: LocationRecord): void {
    const copy: LocationRecord = { ...l, code: this.nextCode(l.level), name: `${l.name} (Copy)`, totalAssets: 0, openJobs: 0, activeJobs: 0, utilization: 0 };
    this.locations = [...this.locations, copy];
    this.view_(copy);
    this.showToast(`Cloned as ${copy.code}.`);
  }

  remove(l: LocationRecord): void {
    if (this.locations.some((x) => x.parent === l.code)) return this.showToast(`Remove the locations under ${l.name} first.`, true);
    this.locations = this.locations.filter((x) => x.code !== l.code);
    this.selected.delete(l.code);
    if (this.openCode === l.code) this.closeDetail();
    this.showToast(`${l.name} deleted.`);
  }

  private nextCode(level: LocationLevel): string {
    const prefix = LEVEL_PREFIX[level];
    const n = Math.max(0, ...this.locations.filter((l) => l.code.startsWith(prefix)).map((l) => Number(l.code.slice(prefix.length)) || 0)) + 1;
    return `${prefix}${String(n).padStart(2, '0')}`;
  }

  // ===== Add location =====
  createOpen = false;
  addDraft: LocationRecord = blankDraft();
  showErrors = false;

  openAdd(level: LocationLevel): void {
    this.addMenu = false;
    this.addDraft = { ...blankDraft(), level, type: level === 'Site' ? 'Plant / Facility' : level === 'Building' ? 'Production' : level === 'Floor' ? 'Production Floor' : 'Work Zone' };
    this.addDraft.parent = this.parentOptions(level)[0]?.code ?? '';
    this.showErrors = false;
    this.createOpen = true;
  }

  createLocation(): void {
    const d = this.addDraft;
    this.showErrors = true;
    if (!d.name.trim() || (PARENT_LEVEL[d.level] && !d.parent)) return;
    const parent = this.locations.find((l) => l.code === d.parent);
    const created: LocationRecord = { ...d, name: d.name.trim(), code: this.nextCode(d.level), site: parent?.site ?? (d.name.trim()) };
    this.locations = [...this.locations, created];
    this.createOpen = false;
    this.view_(created);
    this.showToast(`${created.name} added as ${created.code}.`);
  }

  // ===== Export =====
  exportCsv(): void {
    const head = ['Code', 'Name', 'Level', 'Parent', 'Site', 'Type', 'Total Assets', 'Open Jobs', 'Status'];
    const q = (v: string | number) => `"${String(v).replace(/"/g, '""')}"`;
    const lines = this.filtered.map((l) => [l.code, l.name, l.level, this.parentName(l), l.site, l.type, l.totalAssets, l.openJobs, l.status].map(q).join(','));
    const url = URL.createObjectURL(new Blob([[head.map(q).join(','), ...lines].join('\n')], { type: 'text/csv' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = 'locations.csv';
    a.click();
    URL.revokeObjectURL(url);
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
