import { Component, DestroyRef, HostListener, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  ChevronDown,
  Circle,
  Download,
  Ellipsis,
  EllipsisVertical,
  Hexagon,
  ListFilter,
  LucideAngularModule,
  MousePointer2,
  Pencil,
  PenTool,
  Plus,
  Radio,
  Search,
  ShieldCheck,
  Square,
  SquareDashed,
  Trash2
} from 'lucide-angular';
import { MapCanvas } from '../map-canvas/map-canvas';
import { MapViewer } from '../map-viewer/map-viewer';
import { MapZone, SiteNode, ZoneGeometry, ZoneType } from '../maps.data';
import { MapsStore } from '../maps.store';
import { ZoneForm } from '../zone-form/zone-form';

type Shape = MapZone['shape'];

/**
 * Zones & Geofences: location pickers, zone and geofence lists (left), the map with zone / geofence drawing and a
 * zone / geofence table under it (centre), and the selected zone's details and geofence rules (right).
 * A geofence is a zone with geofence alerts switched on (entry / exit / dwell).
 */
@Component({
  standalone: true,
  selector: 'app-maps-zones',
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule, MapViewer, MapCanvas, ZoneForm],
  templateUrl: './zones.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './zones.css']
})
export class ZonesTab {
  readonly store = inject(MapsStore);
  readonly icons = {
    ChevronDown, Download, Ellipsis, EllipsisVertical, Hexagon, ListFilter, MousePointer2, Pencil, Plus, Radio, Search, ShieldCheck,
    SquareDashed, Trash2
  };
  readonly shapes: { shape: Shape; label: string; icon: typeof Square }[] = [
    { shape: 'Polygon', label: 'Polygon', icon: Hexagon },
    { shape: 'Rectangle', label: 'Rectangle', icon: Square },
    { shape: 'Circle', label: 'Circle', icon: Circle },
    { shape: 'Custom', label: 'Custom Shape', icon: PenTool }
  ];

  search = '';
  typeFilter: '' | ZoneType = '';
  showFilters = false;
  panel: 'details' | 'rules' = 'details';
  listTab: 'zones' | 'geofences' = 'zones';
  labels = true;
  showDevices = true;
  showAssets = true;
  /** Open menu: 'draw' / 'geo' (toolbar shape menus), 'pick-zone' / 'pick-geo' (which Master Data zone to draw), or a row id. */
  menu: string | null = null;
  /** Zone shape being drawn on the map, or null. */
  drawing: Shape | null = null;
  /** The zone being drawn becomes a geofence (alerts on) once saved. */
  private asGeofence = false;
  private nextShape: Shape = 'Rectangle';

  constructor() {
    // Page header buttons (Create Zone / Create Geofence)
    this.store.zoneRequest.pipe(takeUntilDestroyed(inject(DestroyRef))).subscribe((kind) => this.create(kind === 'geofence'));
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menu = null;
  }

  toggleMenu(event: MouseEvent, id: string): void {
    event.stopPropagation();
    this.menu = this.menu === id ? null : id;
  }

  /* ===== Location pickers: site / building, then floor ===== */

  get parents() {
    return this.store.floors.filter((f) => f.kind !== 'floor');
  }

  /** The site / building of the picked location. */
  get parentId(): string {
    return this.store.parentIdOf();
  }

  get floorsHere() {
    return this.store.floorsUnder(this.parentId);
  }

  parentLabel(label: string): string {
    return label.replace(/\s*>\s*/g, ' – ');
  }

  floorLabel(id: string): string {
    return (this.store.locationNode(id)?.label ?? id).replace(/\s*\(.*\)$/, '');
  }

  pickParent(id: string): void {
    const first = this.store.floorsUnder(id)[0];
    this.store.selectFloor(first?.id ?? id);
    this.drawing = null;
  }

  pickFloor(id: string): void {
    this.store.selectFloor(id);
    this.drawing = null;
  }

  /* ===== Lists ===== */

  get rows(): MapZone[] {
    const q = this.search.trim().toLowerCase();
    return this.store.zones.filter(
      (z) => (!q || `${z.name} ${z.code}`.toLowerCase().includes(q)) && (!this.typeFilter || z.type === this.typeFilter)
    );
  }

  get geofences(): MapZone[] {
    return this.rows.filter((z) => z.geofence);
  }

  get types() {
    return this.store.zoneTypes.filter((t) => this.store.zoneCountOf(t.type));
  }

  /** Devices and assets plotted inside the zone. */
  monitored(z: MapZone): number {
    return this.store.items.filter((i) => i.zoneId === z.id && i.x !== null).length;
  }

  alerts(z: MapZone): string {
    if (!z.geofence) return '-';
    const on = [z.entryAlert && 'Entry', z.exitAlert && 'Exit', z.dwellAlert && `Dwell ${z.dwellMinutes} min`].filter(Boolean);
    return on.length ? on.join(', ') : 'On';
  }

  hex(z: MapZone): string {
    return this.store.zoneHex(z);
  }

  area(z: MapZone): string {
    return `${z.areaM2.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} m²`;
  }

  select(z: MapZone, panel?: 'details' | 'rules'): void {
    this.menu = null;
    this.store.selectedZoneId = z.id;
    if (panel) this.panel = panel;
  }

  edit(z?: MapZone): void {
    this.menu = null;
    const zone = z ?? this.store.selectedZone;
    if (!zone) {
      this.store.notify('Select a zone on the map or in the list first', 'error');
      return;
    }
    this.store.editing = true;
    this.select(zone, 'details');
  }

  remove(z?: MapZone): void {
    this.menu = null;
    const zone = z ?? this.store.selectedZone;
    if (!zone || this.store.working) return;
    if (!confirm(`Delete zone ${zone.name} (${zone.code})? Plots inside it are kept but lose their zone.`)) return;
    this.store.removeZone(zone.id);
  }

  /* ===== Create / draw ===== */

  /** Master Data zones on this location that have no outline yet. */
  get undrawn(): SiteNode[] {
    return this.store.mdmZonesOf().filter((z) => !this.store.drawnZoneOf(z));
  }

  /** Create Zone / Create Geofence (header, "+" buttons, toolbar): draw the outline of a Master Data zone. */
  create(geofence: boolean, shape: Shape = 'Rectangle'): void {
    this.asGeofence = geofence;
    this.nextShape = shape;
    const mdm = this.store.mdmZone;
    if (mdm && !this.store.drawnZoneOf(mdm)) return this.draw(shape);
    const list = this.undrawn;
    if (list.length === 1) return this.pick(list[0]);
    if (list.length > 1) {
      setTimeout(() => (this.menu = geofence ? 'pick-geo' : 'pick-zone'));
      return;
    }
    // None left: let the store say why (no zones in Master Data, or all drawn)
    this.store.canDrawMdmZone();
  }

  pick(mdm: SiteNode): void {
    this.menu = null;
    this.store.selectMdmZone(mdm.id);
    this.draw(this.nextShape);
  }

  private draw(shape: Shape): void {
    this.menu = null;
    if (!this.store.canDrawMdmZone()) return;
    this.store.editing = true;
    this.store.ensurePlan(() => (this.drawing = shape));
  }

  /** The outline is finished: save the zone (as a geofence when asked) and open its details. */
  zoneDrawn(geometry: ZoneGeometry): void {
    const shape = this.drawing;
    this.drawing = null;
    if (!shape) return;
    const geofence = this.asGeofence;
    this.asGeofence = false;
    this.typeFilter = '';
    this.store.addZone(
      shape,
      (z) => {
        this.panel = geofence ? 'rules' : 'details';
        if (geofence) this.store.saveZone({ ...z, geofence: true, entryAlert: true, exitAlert: true });
      },
      geometry
    );
  }

  /* ===== Export ===== */

  exportCsv(): void {
    const list = this.listTab === 'zones' ? this.rows : this.geofences;
    const esc = (v: unknown) => {
      const t = String(v ?? '');
      return /[",\n]/.test(t) ? `"${t.replace(/"/g, '""')}"` : t;
    };
    const lines = [['Zone Code', 'Zone Name', 'Type', 'Area (m²)', 'Geofence Alerts', 'Monitored Assets', 'Status']];
    for (const z of list) lines.push([z.code, z.name, z.type, String(z.areaM2), this.alerts(z), String(this.monitored(z)), z.active ? 'Active' : 'Inactive']);
    const url = URL.createObjectURL(new Blob(['﻿' + lines.map((l) => l.map(esc).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `${this.listTab === 'zones' ? 'zones' : 'geofences'}-${this.store.floorTitle().replace(/[^\w]+/g, '-')}.csv`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
  }

  get emptyText(): string {
    if (this.store.zonesLoading) return 'Loading zones…';
    if (!this.store.currentPlan) return 'No floor plan for this location - upload one to draw zones.';
    return this.store.zones.length ? 'No zones match.' : 'No zones yet - use Create Zone.';
  }
}
