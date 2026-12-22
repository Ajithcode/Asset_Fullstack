import { MapOpacity } from '../map-view-prefs';
import { Component, DestroyRef, HostListener, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import {
  ChevronDown,
  ChevronRight,
  Cpu,
  Download,
  ListFilter,
  LucideAngularModule,
  MapPin,
  MousePointer2,
  Move,
  Package,
  Pencil,
  RotateCw,
  Search,
  Trash2
} from 'lucide-angular';
import { AssetLivePopup } from '../asset-live-popup/asset-live-popup';
import { LiveMap } from '../live-map';
import { MapCanvas } from '../map-canvas/map-canvas';
import { MapViewer } from '../map-viewer/map-viewer';
import { PlotItem, PlotKind, TONE_HEX, Tone, fmtDate, fmtTime } from '../maps.data';
import { MapsStore } from '../maps.store';

interface TypeGroup {
  key: string;
  type: string;
  icon: PlotItem['icon'];
  tone: Tone;
  count: number;
}

/**
 * Device & Asset Plotting: location pickers and device-type / asset-category filters (left), the map with plotting
 * tools and the placed / unplotted list under it (centre), and the selected item's details with its position (right).
 * Names, types, models and serials come from the device / asset registers; this page edits where items sit on the plan.
 */
@Component({
  standalone: true,
  selector: 'app-maps-plotting',
  imports: [MapOpacity, FormsModule, LucideAngularModule, MapViewer, MapCanvas, AssetLivePopup],
  templateUrl: './plotting.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './plotting.css']
})
export class PlottingTab {
  readonly store = inject(MapsStore);
  readonly icons = { ChevronDown, ChevronRight, Cpu, Download, ListFilter, MapPin, MousePointer2, Move, Package, Pencil, RotateCw, Search, Trash2 };

  readonly kinds: { kind: PlotKind; title: string }[] = [{ kind: 'device', title: 'Device Types' }, { kind: 'asset', title: 'Asset Categories' }];

  search = '';
  activeOnly = false;
  showOptions = false;
  /** Right panel tab: which kind the details form shows. */
  kindTab: PlotKind = 'device';
  listTab: 'placed' | 'unplotted' = 'placed';
  /** Device type / asset category picked in the left dropdowns ("" = all). */
  pick: Record<PlotKind, string> = { device: '', asset: '' };
  /** Hidden device types / asset categories ("device:Access Point"). */
  hidden = new Set<string>();
  show = { zones: true, labels: true };
  settings = { snap: true, grid: 1, labelMode: 'ID' };
  /** Item waiting for a click on the plan (plot or move). */
  placingId: string | null = null;
  /** Open menu: 'device' / 'asset' (toolbar), or a row id. */
  menu: string | null = null;
  /** Position form for the selected item (metres / degrees). */
  form: { id: string; x: number | null; y: number | null; orientation: number } | null = null;

  date = fmtDate;
  time = fmtTime;

  /** Live gateway counts on the zones and the asset / device popup over the map. */
  readonly live = new LiveMap();

  constructor() {
    // Page header: Auto Plot (Bulk), or plot one item picked from the header menu
    this.store.plotRequest.pipe(takeUntilDestroyed(inject(DestroyRef))).subscribe((req) => {
      if (req === 'auto') return this.autoPlot();
      const item = this.store.items.find((i) => i.id === req);
      if (item) this.startPlacing(item);
    });
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menu = null;
  }

  toggleMenu(event: MouseEvent, id: string): void {
    event.stopPropagation();
    this.menu = this.menu === id ? null : id;
  }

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
    this.placingId = null;
  }

  pickFloor(id: string): void {
    this.store.selectFloor(id);
    this.placingId = null;
  }

  /* ===== Type filters ===== */

  groups(kind: PlotKind): TypeGroup[] {
    const map = new Map<string, TypeGroup>();
    for (const i of this.store.items) {
      if (i.kind !== kind) continue;
      const key = `${kind}:${i.type}`;
      const g = map.get(key) ?? { key, type: i.type || 'Other', icon: i.icon, tone: i.tone, count: 0 };
      g.count++;
      map.set(key, g);
    }
    return [...map.values()].sort((a, b) => b.count - a.count || a.type.localeCompare(b.type));
  }

  count(kind: PlotKind): number {
    return this.store.items.filter((i) => i.kind === kind).length;
  }

  isShown(key: string): boolean {
    return !this.hidden.has(key);
  }

  toggleType(key: string): void {
    const next = new Set(this.hidden);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    this.hidden = next;
    this.syncPick(key.split(':')[0] as PlotKind);
  }

  /** Dropdown: show one device type / asset category on the map and in the list, or all of them. */
  pickType(kind: PlotKind, key: string): void {
    const next = new Set([...this.hidden].filter((k) => !k.startsWith(kind + ':')));
    if (key) this.groups(kind).forEach((g) => g.key !== key && next.add(g.key));
    this.hidden = next;
    this.pick[kind] = key;
  }

  /** Keep the dropdown in step with the legend checkboxes under the map. */
  private syncPick(kind: PlotKind): void {
    const shown = this.groups(kind).filter((g) => !this.hidden.has(g.key));
    this.pick[kind] = shown.length === 1 && this.groups(kind).length > 1 ? shown[0].key : '';
  }

  /** "Show" toggle for a whole group: all on, or all off. */
  toggleGroup(kind: PlotKind): void {
    const keys = this.groups(kind).map((g) => g.key);
    const allOn = keys.every((k) => !this.hidden.has(k));
    const next = new Set(this.hidden);
    keys.forEach((k) => (allOn ? next.add(k) : next.delete(k)));
    this.hidden = next;
    this.syncPick(kind);
  }

  groupState(kind: PlotKind): boolean {
    return this.groups(kind).every((g) => !this.hidden.has(g.key));
  }

  /** Colours offered for a plotted item (the picker in the details form). */
  readonly tones: Tone[] = ['purple', 'blue', 'green', 'orange', 'red', 'pink'];
  setTone(i: PlotItem, t: Tone): void { this.store.setTone(i, t); }

  hex(t: Tone): string {
    return TONE_HEX[t];
  }

  /* ===== Lists ===== */

  private matches(i: PlotItem): boolean {
    const q = this.search.trim().toLowerCase();
    return (
      !this.hidden.has(`${i.kind}:${i.type}`) &&
      (!q || `${i.name} ${i.code} ${i.type}`.toLowerCase().includes(q)) &&
      (!this.activeOnly || i.status === 'Active')
    );
  }

  get placed(): PlotItem[] {
    return this.store.plotted.filter((i) => this.matches(i));
  }

  get unplotted(): PlotItem[] {
    return this.store.unplotted.filter((i) => this.matches(i));
  }

  unplottedOf(kind: PlotKind): PlotItem[] {
    return this.store.unplotted.filter((i) => i.kind === kind);
  }

  zoneName(i: PlotItem): string {
    return this.store.zones.find((z) => z.id === i.zoneId)?.name ?? '—';
  }

  /* ===== Selection + position form ===== */

  get selected(): PlotItem | undefined {
    const i = this.store.selectedItem;
    return i?.kind === this.kindTab ? i : undefined;
  }

  /** Plan size in metres (60 m × 32 m when the plan has no dimensions). */
  get planSize(): { w: number; h: number } {
    const p = this.store.currentPlan;
    return { w: p?.widthMeters || 60, h: p?.heightMeters || 32 };
  }

  metres(i: PlotItem): { x: string; y: string } {
    if (i.x === null || i.y === null) return { x: '—', y: '—' };
    const { w, h } = this.planSize;
    return { x: ((i.x / 100) * w).toFixed(2), y: ((i.y / 100) * h).toFixed(2) };
  }

  select(i: PlotItem): void {
    this.store.selectedItemId = i.id;
    this.kindTab = i.kind;
    this.resetForm(i);
    this.live.open(i);
  }

  resetForm(i = this.store.selectedItem): void {
    if (!i) {
      this.form = null;
      return;
    }
    const m = this.metres(i);
    this.form = { id: i.id, x: i.x === null ? null : Number(m.x), y: i.y === null ? null : Number(m.y), orientation: i.orientation };
  }

  /** The form follows the selected item (picked on the map, in a list, or plotted just now). */
  get formFor(): PlotItem | undefined {
    const i = this.selected;
    if (i && (!this.form || this.form.id !== i.id)) this.resetForm(i);
    return i;
  }

  /** Save: move the item to the typed coordinates (plots it when unplotted) and apply the orientation. */
  save(next = false): void {
    const i = this.selected;
    const f = this.form;
    if (!i || !f || this.store.working) return;
    if (!this.store.editing) {
      this.store.notify('Switch to Edit to change plots');
      return;
    }
    const { w, h } = this.planSize;
    if (f.x !== null && f.y !== null) {
      const x = Math.min(100, Math.max(0, (f.x / w) * 100));
      const y = Math.min(100, Math.max(0, (f.y / h) * 100));
      const m = this.metres(i);
      if (i.x === null || Number(m.x) !== f.x || Number(m.y) !== f.y) this.store.plot(i.id, x, y, `${i.name} (${i.code}) saved`);
    }
    if (i.x !== null && f.orientation !== i.orientation) this.store.rotate(i, f.orientation);
    if (next) {
      const n = this.store.unplotted.find((u) => u.kind === i.kind && u.id !== i.id);
      if (n) this.startPlacing(n);
      else this.store.notify(`Every ${i.kind} is plotted`);
    }
  }

  /* ===== Tools ===== */

  /** Arm placement for an item; the next plan click drops it there. */
  startPlacing(i: PlotItem): void {
    this.menu = null;
    if (!this.store.editing) {
      this.store.notify('Switch to Edit to plot items');
      return;
    }
    if (!this.store.currentPlan) {
      this.store.ensurePlan(() => this.startPlacing(this.store.items.find((x) => x.id === i.id) ?? i));
      return;
    }
    this.select(i);
    this.live.close();
    this.placingId = i.id;
  }

  place(pos: { x: number; y: number }): void {
    const id = this.placingId;
    this.placingId = null;
    if (!id) return;
    let { x, y } = pos;
    if (this.settings.snap) {
      const { w, h } = this.planSize;
      const gx = (this.settings.grid / w) * 100;
      const gy = (this.settings.grid / h) * 100;
      x = Math.round(x / gx) * gx;
      y = Math.round(y / gy) * gy;
    }
    const item = this.store.items.find((i) => i.id === id);
    if (!item) return;
    this.store.selectedItemId = id;
    const zone = this.store.zoneAt(x, y);
    this.store.plot(id, x, y, `${item.name} (${item.code}) plotted${zone ? ` in ${zone.name} (${zone.code})` : ''}`);
    this.form = null;
  }

  moveSelected(): void {
    const i = this.store.selectedItem;
    if (!i) return this.store.notify('Select a device or asset first', 'error');
    this.startPlacing(i);
  }

  rotateSelected(): void {
    const i = this.store.selectedItem;
    if (!i || i.x === null) return this.store.notify('Select a plotted device or asset first', 'error');
    if (!this.store.editing) return this.store.notify('Switch to Edit to change plots');
    this.store.rotate(i, i.orientation + 45);
    this.form = null;
  }

  remove(i = this.store.selectedItem): void {
    this.menu = null;
    if (!i || i.x === null) return this.store.notify('Select a plotted device or asset first', 'error');
    if (!this.store.editing) return this.store.notify('Switch to Edit to change plots');
    this.store.unplot(i.id, `${i.name} (${i.code}) removed from the map`);
    this.form = null;
  }

  /** Auto Plot (Bulk): drop every unplotted item inside a zone, or on a free spot (one PUT per item). */
  autoPlot(): void {
    if (!this.store.currentPlan) {
      this.store.ensurePlan(() => this.autoPlot());
      return;
    }
    const pending = this.store.unplotted;
    if (!pending.length) {
      this.store.notify('Nothing left to plot');
      return;
    }
    const zone = this.store.zones.find((z) => z.type === 'Production') ?? this.store.zones[0];
    const moves = pending.map((item, n) => ({
      id: item.id,
      x: zone ? zone.x + zone.w * (0.25 + 0.2 * (n % 3)) : 20 + 15 * (n % 5),
      y: zone ? zone.y + zone.h * (0.75 - 0.15 * Math.floor(n / 3)) : 20 + 15 * Math.floor(n / 5)
    }));
    const n = moves.length;
    this.store.plotMany(moves, `${n} item${n === 1 ? '' : 's'} plotted automatically - review their positions`);
  }

  exportCsv(): void {
    const list = this.listTab === 'placed' ? this.placed : this.unplotted;
    const esc = (v: unknown) => {
      const t = String(v ?? '');
      return /[",\n]/.test(t) ? `"${t.replace(/"/g, '""')}"` : t;
    };
    const lines = [['Name', 'ID', 'Kind', 'Type', 'Zone', 'X (m)', 'Y (m)', 'Status']];
    for (const i of list) {
      const m = this.metres(i);
      lines.push([i.name, i.code, i.kind === 'device' ? 'Device' : 'Asset', i.type, this.zoneName(i), m.x, m.y, i.status]);
    }
    const url = URL.createObjectURL(new Blob(['﻿' + lines.map((l) => l.map(esc).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `${this.listTab}-items-${this.store.floorTitle().replace(/[^\w]+/g, '-')}.csv`;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
  }
}
