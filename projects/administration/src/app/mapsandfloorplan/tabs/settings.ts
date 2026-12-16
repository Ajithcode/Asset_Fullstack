import { Component, DestroyRef, EventEmitter, Output, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ADMINISTRATION_BASE_PATH } from 'shared-ui';
import {
  Bell,
  Check,
  ChevronDown,
  ChevronRight,
  CircleHelp,
  Crosshair,
  FileStack,
  Layers,
  Link,
  Lock,
  LucideAngularModule,
  Map,
  MapPin,
  Monitor,
  Settings,
  Shield,
  SlidersHorizontal,
  UsersRound
} from 'lucide-angular';
import { MapCanvas } from '../map-canvas/map-canvas';
import { MapsApiService, SettingsDto } from '../maps-api.service';
import { MapsStore } from '../maps.store';

const DEFAULTS = {
  defaultView: 'Fit to Floor Plan',
  defaultZoom: 100,
  unit: 'Metric (m, m²)',
  fileTypes: { PNG: true, JPG: true, PDF: true, SVG: true, DWG: false, DXF: false } as Record<string, boolean>,
  maxFileMb: 50,
  coordinateSystem: 'Floor Plan (Local XY)',
  plotted: { Assets: true, Devices: true, Zones: true, Annotations: false } as Record<string, boolean>,
  assetLabel: 'Asset ID + Name',
  labelPosition: 'Bottom Center',
  statusIcon: true,
  snap: true,
  gridSize: 1,
  zoneType: 'Operational',
  dwellMinutes: 30,
  zoneColor: '#7c3aed',
  zoneOverlap: false,
  geofenceLogging: true,
  versioning: 'Semantic (v1.0, v1.1, v2.0)',
  approval: true,
  keepVersions: 10,
  autoArchive: true,
  archiveAfter: 180,
  mapAccess: 'View Only',
  allowDownload: true,
  watermark: false,
  notifyPublish: true,
  notifyGeofence: true,
  notifyVersion: false,
  calibrationPoints: 3,
  calibrationTolerance: 0.5,
  originX: 0,
  originY: 0,
  rotation: 0,
  integrations: { 'BMS / BACnet': false, 'RTLS (BLE)': true, 'CAFM / IWMS': false, 'Autodesk (DWG import)': true } as Record<string, boolean>,
  tileCache: true,
  cacheHours: 24,
  auditEdits: true,
  language: 'English',
  enableSearch: true,
  showScaleBar: true,
  showNorth: true,
  iconStyle: 'Modern (Color)',
  labelDisplay: 'Name + Code',
  markerStyle: 'Pin with Icon',
  clusterDevices: true,
  statusColor: true,
  zoneBoundaries: true,
  geofenceBoundaries: true,
  transparency: 60,
  mapScale: 10,
  newPlanStatus: 'Draft',
  geofenceType: 'Monitoring',
  autoLocation: true,
  inheritPermissions: true,
  allowCreate: true,
  allowZoneEdit: true,
  allowPlotting: true,
  allowPublishing: true,
  locationSync: true,
  externalBaseMap: false,
  tileUrl: '',
  cacheDays: 30
};

export type MapSettings = typeof DEFAULTS;

/** The Settings tab defaults (also the shape PUT api/administration/maps/settings receives). */
export const MAP_SETTINGS_DEFAULTS: Readonly<MapSettings> = DEFAULTS;

export function cloneSettings(s: MapSettings): MapSettings {
  return JSON.parse(JSON.stringify(s)) as MapSettings;
}

const clone = cloneSettings;

/**
 * GET settings merged over the defaults: every DEFAULTS key is taken from the response (or its `extra` bag) when the
 * stored value has the same type; maps (fileTypes, plotted, integrations) are merged key by key.
 */
export function mergeSettings(dto: SettingsDto | null | undefined): MapSettings {
  const out = clone(DEFAULTS) as unknown as Record<string, unknown>;
  const src: Record<string, unknown> = { ...(dto?.extra ?? {}), ...(dto ?? {}) };
  for (const key of Object.keys(out)) {
    const value = src[key];
    const def = out[key];
    if (value === null || value === undefined) continue;
    if (def && typeof def === 'object') {
      if (typeof value === 'object' && !Array.isArray(value)) out[key] = { ...(def as object), ...(value as object) };
    } else if (typeof value === typeof def) {
      out[key] = value;
    }
  }
  return out as unknown as MapSettings;
}

/**
 * Settings: global defaults for maps, display, coordinates, behaviour, access and integrations, with a live preview
 * of the selected floor plan. Save Changes / Reset to Default sit in the page header (MapsStore.settingsRequest).
 */
@Component({
  standalone: true,
  selector: 'app-maps-settings',
  imports: [FormsModule, RouterLink, LucideAngularModule, MapCanvas],
  templateUrl: './settings.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './settings.css']
})
export class SettingsTab {
  readonly store = inject(MapsStore);
  private readonly api = inject(MapsApiService);
  readonly icons = {
    Bell, Check, ChevronDown, ChevronRight, CircleHelp, Crosshair, FileStack, Layers, Link, Lock, Map, MapPin, Monitor, Settings, Shield,
    SlidersHorizontal, UsersRound
  };
  readonly zoneColors = ['#7c3aed', '#2563eb', '#10b981', '#f59e0b', '#f97316', '#ec4899'];
  readonly zoomLevels = [50, 75, 100, 125, 150, 200];
  readonly gridSizes = [0.5, 1, 2, 5, 10];
  readonly objectKeys = Object.keys;
  readonly rolesPath = `${ADMINISTRATION_BASE_PATH}/role-access-control`;

  s: MapSettings = clone(DEFAULTS);
  private saved: MapSettings = clone(DEFAULTS);
  loading = true;
  loadError: string | null = null;

  /** Navigates to another Maps tab (the Layers link in Map Display). */
  @Output() goTo = new EventEmitter<string>();

  constructor() {
    this.load();
    this.store.settingsRequest.pipe(takeUntilDestroyed(inject(DestroyRef))).subscribe((req) => (req === 'save' ? this.save() : this.reset()));
  }

  /** GET settings (the API answers with defaults when none are saved). */
  load(): void {
    this.loading = true;
    this.loadError = null;
    this.api.getSettings().subscribe({
      next: (dto) => {
        this.s = mergeSettings(dto);
        this.saved = clone(this.s);
        this.loading = false;
      },
      error: (err) => {
        this.loading = false;
        this.loadError = `Could not load map settings: ${this.store.errorText(err)}`;
        this.store.notify(this.loadError, 'error');
      }
    });
  }

  get dirty(): boolean {
    return JSON.stringify(this.s) !== JSON.stringify(this.saved);
  }

  /* ===== Preview: floors that have a floor plan ===== */

  get previewFloors() {
    return this.store.floors.filter((f) => this.store.plansOf(f.id).length > 0 || f.id === this.store.selectedFloorId);
  }

  floorLabel(id: string): string {
    return (this.store.locationNode(id)?.label ?? id).replace(/s*>s*/g, ' – ');
  }

  reset(): void {
    this.s = clone(DEFAULTS);
    this.store.notify('Settings reset to defaults - save to apply');
  }

  save(): void {
    if (this.store.working || this.loading) return;
    if (!this.dirty) {
      this.store.notify('No changes to save');
      return;
    }
    if (this.s.maxFileMb < 1 || this.s.keepVersions < 1 || this.s.gridSize <= 0 || this.s.mapScale <= 0 || this.s.cacheDays < 0) {
      this.store.notify('Check the values: file size, versions kept, grid size and map scale must be above zero', 'error');
      return;
    }
    const sent = clone(this.s);
    this.store.run(this.api.saveSettings(sent), { pending: 'Saving…', success: 'Map settings saved', error: 'Could not save map settings' }, (dto) => {
      this.s = dto && typeof dto === 'object' ? mergeSettings(dto) : sent;
      this.saved = clone(this.s);
    });
  }
}
