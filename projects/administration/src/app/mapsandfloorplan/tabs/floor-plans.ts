import { Component, DoCheck, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowLeft,
  ArrowLeftRight,
  Building,
  ChevronDown,
  Circle,
  Cpu,
  FileText,
  HardDrive,
  Hexagon,
  History,
  Info,
  Layers,
  LucideAngularModule,
  MousePointer2,
  Move,
  Package,
  PenTool,
  RefreshCw,
  Ruler,
  Settings,
  Square,
  Upload,
  CloudUpload
} from 'lucide-angular';
import { AssetLivePopup } from '../asset-live-popup/asset-live-popup';
import { MapCanvas } from '../map-canvas/map-canvas';
import { MapViewer } from '../map-viewer/map-viewer';
import { FloorPlan, MapZone } from '../maps.data';
import { SiteTree } from '../site-tree/site-tree';
import { UploadDialog } from '../upload-dialog/upload-dialog';
import { MapLibraryTab } from './map-library';

/**
 * Floor Plans: location tree (left), the PUBLISHED floor plan of the picked floor on the map with the drawing / plotting
 * tools (centre), and its details and map settings (right). Drafts and archived plans are not shown here - they are
 * managed in Map Library and Versions & Publishing.
 * The map tools (draw zone, plot device / asset, live popups) are the Map Library map view's, inherited from MapLibraryTab.
 */
@Component({
  standalone: true,
  selector: 'app-maps-floor-plans',
  imports: [FormsModule, LucideAngularModule, SiteTree, MapViewer, MapCanvas, UploadDialog, AssetLivePopup],
  templateUrl: './floor-plans.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './floor-plans.css']
})
export class FloorPlansTab extends MapLibraryTab implements OnInit, DoCheck {
  override readonly icons = {
    ...this.baseIcons(),
    ArrowLeftRight, Building, CloudUpload, FileText, HardDrive, History, Info, Layers, Move, RefreshCw, Ruler, Settings
  };

  panel: 'details' | 'settings' = 'details';
  /** Replace File: uploads a new version of the shown plan. */
  replaceOpen = false;
  /** Editable copy of the shown plan (name, scale, description). */
  draft: FloorPlan | null = null;
  tried = false;

  ngOnInit(): void {
    this.showPublished();
  }

  /** Keeps the form in step with the shown plan (another floor picked, plan saved elsewhere). */
  ngDoCheck(): void {
    const p = this.plan;
    if (!p) this.draft = null;
    else if (this.draft?.id !== p.id) {
      this.draft = { ...p };
      this.tried = false;
    }
  }

  /** The plan on the map: the selected one only when it is published. */
  get plan(): FloorPlan | undefined {
    const p = this.store.currentPlan;
    return p?.status === 'Published' && p.locationId === this.store.selectedFloorId ? p : undefined;
  }

  /** Published plans on the picked location. */
  get published(): FloorPlan[] {
    return this.store.plansOf(this.store.selectedFloorId).filter((p) => p.status === 'Published');
  }

  /** Tree click (or opening the tab): show the location's published plan, or none. */
  showPublished(): void {
    this.placing = null;
    this.drawing = null;
    const current = this.store.currentPlan;
    if (current?.status === 'Published' && current.locationId === this.store.selectedFloorId) return;
    this.store.selectPlan(this.published[0]?.id ?? '');
  }

  get emptyText(): string {
    if (this.store.plansLoading || this.store.treeLoading) return 'Loading floor plans…';
    if (this.store.plansError) return this.store.plansError;
    if (!this.store.selectedFloorId) return 'Select a floor in the location tree.';
    const others = this.store.plansOf(this.store.selectedFloorId).length;
    return others
      ? `${this.store.floorTitle()} has no published floor plan yet. Publish it in Versions & Publishing to show it here.`
      : `${this.store.floorTitle()} has no floor plan yet. Use Create Floor Plan to upload one.`;
  }

  get publishedTotal(): number {
    return this.store.floorPlans.filter((p) => p.status === 'Published').length;
  }

  get publishedPct(): number {
    const all = this.store.floorPlans.length;
    return all ? Math.round((this.publishedTotal / all) * 100) : 0;
  }

  /** "Tech Park Office › Building A" (the floor itself is its own row). */
  location(p: FloorPlan): string {
    const path = this.store.pathOf(p.locationId).map((n) => n.label.replace(/\s*\(.*\)$/, ''));
    if (!path.length) return p.locationPath?.replace(/\s*>\s*/g, ' › ') || '—';
    return (path.length > 1 && this.store.pathOf(p.locationId).at(-1)?.kind === 'floor' ? path.slice(0, -1) : path).join(' › ');
  }

  floor(p: FloorPlan): string {
    const last = this.store.pathOf(p.locationId).at(-1);
    return last?.kind === 'floor' ? last.label.replace(/\s*\(.*\)$/, '') : '—';
  }

  size(p: FloorPlan): string {
    return p.sizeMb ? `${p.sizeMb} MB` : '—';
  }

  get changed(): boolean {
    const p = this.plan;
    const d = this.draft;
    return !!p && !!d && (d.name !== p.name || d.scale !== p.scale || d.subtitle !== p.subtitle);
  }

  update(): void {
    this.tried = true;
    const d = this.draft;
    if (!d || !d.name.trim() || this.store.working) return;
    this.store.updatePlan({ ...d, name: d.name.trim() });
  }

  /** Zone clicked on the map: select it (its details are in Zones & Geofences). */
  override selectZone(z: MapZone): void {
    this.store.selectedZoneId = z.id;
  }

  override zoneDrawn(geometry: Parameters<MapLibraryTab['zoneDrawn']>[0]): void {
    const shape = this.drawing;
    this.drawing = null;
    if (shape) this.store.addZone(shape, undefined, geometry);
  }

  replaced(version: string): void {
    this.replaceOpen = false;
    this.store.notify(`${version} uploaded as a draft - publish it in Versions & Publishing to show it here`);
  }

  private baseIcons() {
    return { ArrowLeft, ChevronDown, Circle, Cpu, Hexagon, MousePointer2, Package, PenTool, Square, Upload };
  }
}
