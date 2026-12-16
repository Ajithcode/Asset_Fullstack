import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowUpDown,
  Check,
  ChevronDown,
  ChevronRight,
  Download,
  Eye,
  EyeOff,
  GripVertical,
  Lock,
  LucideAngularModule,
  Pencil,
  Plus,
  Power,
  RotateCcw,
  Trash2,
  X
} from 'lucide-angular';
import { MapCanvas } from '../map-canvas/map-canvas';
import { MapViewer } from '../map-viewer/map-viewer';
import { LAYERS, MapLayer, PlotItem, PlotKind, TONE_HEX, Tone } from '../maps.data';
import { MapsStore } from '../maps.store';

const CATEGORIES = ['HVAC', 'Electrical', 'Mechanical', 'Plumbing', 'Fire Safety', 'IT'];
const LAYER_TYPES = ['Zone (Area)', 'Geofence (Alerting)', 'Asset (Plotted / Tracked)', 'Device (IoT)', 'Annotation (Text)', 'Room (Space)', 'Heatmap', 'Base Map'];

interface SubType {
  key: string;
  type: string;
  icon: PlotItem['icon'];
  tone: Tone;
  count: number;
}

/**
 * Layers: layer control (left), the map and the layer list / display order (centre), and the selected layer's
 * details and display settings (right). Per floor plan, GET / PUT layers; saved layer sets via layer-sets.
 * The API has a fixed set of eight layers: name, type and description are read only, layers can't be added or
 * removed, and the drag order is kept on this page only.
 */
@Component({
  standalone: true,
  selector: 'app-maps-layers',
  imports: [FormsModule, LucideAngularModule, MapViewer, MapCanvas],
  templateUrl: './layers.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './layers.css']
})
export class LayersTab {
  readonly store = inject(MapsStore);
  readonly icons = {
    ArrowUpDown, Check, ChevronDown, ChevronRight, Download, Eye, EyeOff, GripVertical, Lock, Pencil, Plus, Power, RotateCcw, Trash2, X
  };
  readonly categories = CATEGORIES;
  readonly layerTypes = LAYER_TYPES;
  readonly labelPositions = ['Bottom Center', 'Top Center', 'Right', 'Left', 'Hidden'];
  readonly statuses = ['All Statuses', 'Active', 'Inactive', 'Under Maintenance'];

  rightTab: 'details' | 'display' = 'details';
  listTab: 'list' | 'order' = 'list';
  selectedId = 'devices';
  /** Layers whose device types / asset categories are listed under them in Layer Control. */
  expanded: Record<string, boolean> = { devices: true, assets: false };
  /** Hidden device types / asset categories on the map ("device:Access Point"). */
  hidden = new Set<string>();
  dragId: string | null = null;
  overId: string | null = null;
  /** Id of the layer set being renamed. */
  renaming: string | null = null;
  renameText = '';

  private draft: MapLayer | null = null;
  /** Store layer the draft was copied from; a new object (load, save, toggle) refreshes the draft. */
  private draftSource: MapLayer | undefined;

  /* ===== Location pickers ===== */

  get parentId(): string {
    return this.store.parentIdOf();
  }

  get parents() {
    return this.store.floors.filter((f) => f.kind !== 'floor');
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
    this.store.selectFloor(this.store.floorsUnder(id)[0]?.id ?? id);
  }

  pickFloor(id: string): void {
    this.store.selectFloor(id);
  }

  /* ===== Layer control ===== */

  /** Items on the current floor plan for a layer, or null when the layer has nothing to count. */
  count(id: string): number | null {
    switch (id) {
      case 'zones':
        return this.store.zones.length;
      case 'geofences':
        return this.store.zones.filter((z) => z.geofence).length;
      case 'devices':
        return this.store.plotted.filter((i) => i.kind === 'device').length;
      case 'assets':
        return this.store.plotted.filter((i) => i.kind === 'asset').length;
      case 'base':
        return this.store.currentPlan ? 1 : 0;
      default:
        return null;
    }
  }

  kindOf(id: string): PlotKind | null {
    return id === 'devices' ? 'device' : id === 'assets' ? 'asset' : null;
  }

  subTypes(id: string): SubType[] {
    const kind = this.kindOf(id);
    if (!kind) return [];
    const map = new Map<string, SubType>();
    for (const i of this.store.plotted) {
      if (i.kind !== kind) continue;
      const key = `${kind}:${i.type}`;
      const g = map.get(key) ?? { key, type: i.type || 'Other', icon: i.icon, tone: i.tone, count: 0 };
      g.count++;
      map.set(key, g);
    }
    return [...map.values()].sort((a, b) => b.count - a.count || a.type.localeCompare(b.type));
  }

  isTypeShown(key: string): boolean {
    return !this.hidden.has(key);
  }

  toggleType(key: string): void {
    const next = new Set(this.hidden);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    this.hidden = next;
  }

  hex(t: Tone): string {
    return TONE_HEX[t];
  }

  setEnabled(l: MapLayer, on: boolean): void {
    if (l.locked || this.store.working) return;
    this.store.setLayerEnabled(l.id, on);
  }

  toggleEye(event: MouseEvent, l: MapLayer): void {
    event.stopPropagation();
    if (l.locked || this.store.working) return;
    this.store.saveLayer({ ...l, visible: !l.visible }, { quiet: true });
  }

  get allEnabled(): boolean {
    return this.store.layers.every((l) => l.enabled);
  }

  setAll(on: boolean): void {
    for (const l of this.store.layers) if (!l.locked && l.enabled !== on) this.store.setLayerEnabled(l.id, on);
  }

  /** Back to the default layers: on / off and visible as shipped, every device type and asset category shown. */
  resetControl(): void {
    this.hidden = new Set();
    for (const l of this.store.layers) {
      const def = LAYERS.find((x) => x.id === l.id);
      if (!def || l.locked || (l.enabled === def.enabled && l.visible === def.visible)) continue;
      this.store.saveLayer({ ...l, enabled: def.enabled, visible: def.visible }, { quiet: true });
    }
  }

  pick(id: string): void {
    this.selectedId = id;
    this.draftSource = undefined;
  }

  /* ===== Drag to reorder (this page only - the API keeps a fixed order) ===== */

  dragStart(id: string): void {
    this.dragId = id;
  }

  dragOver(event: DragEvent, id: string): void {
    event.preventDefault();
    this.overId = id;
  }

  drop(id: string): void {
    const from = this.store.layers.findIndex((l) => l.id === this.dragId);
    const to = this.store.layers.findIndex((l) => l.id === id);
    if (from >= 0 && to >= 0 && from !== to) {
      const list = [...this.store.layers];
      const [moved] = list.splice(from, 1);
      list.splice(to, 0, moved);
      this.store.layers = list;
    }
    this.dragId = null;
    this.overId = null;
  }

  move(l: MapLayer, by: -1 | 1): void {
    const list = [...this.store.layers];
    const from = list.indexOf(l);
    const to = from + by;
    if (from < 0 || to < 0 || to >= list.length) return;
    [list[from], list[to]] = [list[to], list[from]];
    this.store.layers = list;
  }

  /* ===== Layer sets ===== */

  applySet(id: string): void {
    this.store.applyLayerSet(id);
  }

  addSet(): void {
    const names = new Set(this.store.layerSets.map((s) => s.name));
    let n = this.store.layerSets.length + 1;
    while (names.has(`Custom View ${n}`)) n++;
    this.store.addLayerSet(`Custom View ${n}`, (s) => this.startRename(s.id, s.name));
  }

  startRename(id: string, name: string): void {
    this.renaming = id;
    this.renameText = name;
  }

  commitRename(): void {
    const id = this.renaming;
    const to = this.renameText.trim();
    this.renaming = null;
    const set = this.store.layerSets.find((s) => s.id === id);
    if (!id || !set || !to || to === set.name) return;
    if (this.store.layerSets.some((s) => s.name === to)) {
      this.store.notify(`A layer set named ${to} already exists`, 'error');
      return;
    }
    this.store.renameLayerSet(id, to);
  }

  removeSet(id: string): void {
    const set = this.store.layerSets.find((s) => s.id === id);
    if (!set || !confirm(`Delete layer set ${set.name}?`)) return;
    this.store.removeLayerSet(id);
  }

  /* ===== Edit layer ===== */

  /** Editable copy of the selected layer. */
  get d(): MapLayer | null {
    const l = this.store.layer(this.selectedId);
    if (l !== this.draftSource) {
      this.draftSource = l;
      this.draft = l ? { ...l, categories: [...l.categories] } : null;
    }
    return this.draft;
  }

  addCategory(c: string): void {
    const d = this.d;
    if (d && c && !d.categories.includes(c)) d.categories = [...d.categories, c];
  }

  removeCategory(c: string): void {
    const d = this.d;
    if (d) d.categories = d.categories.filter((x) => x !== c);
  }

  reset(): void {
    this.draftSource = undefined;
  }

  save(): void {
    const d = this.d;
    if (!d || this.store.working || !d.name.trim()) return;
    this.store.saveLayer({ ...d, name: d.name.trim(), categories: [...d.categories] }, { success: `Layer ${d.name.trim()} saved` });
  }

  /* ===== Export ===== */

  exportCsv(): void {
    const esc = (v: unknown) => {
      const t = String(v ?? '');
      return /[",\n]/.test(t) ? `"${t.replace(/"/g, '""')}"` : t;
    };
    const lines = [['Order', 'Layer Name', 'Type', 'Items', 'Visible', 'Color', 'Opacity (%)', 'Status']];
    this.store.layers.forEach((l, n) =>
      lines.push([String(n + 1), l.name, l.type, String(this.count(l.id) ?? ''), l.visible ? 'Yes' : 'No', l.color, String(l.opacity), l.enabled ? 'Active' : 'Inactive'])
    );
    const url = URL.createObjectURL(new Blob(['﻿' + lines.map((l) => l.map(esc).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `layers-${this.store.floorTitle().replace(/[^\w]+/g, '-')}.csv`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
  }
}
