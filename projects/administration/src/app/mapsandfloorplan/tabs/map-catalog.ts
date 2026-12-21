import { Component, EventEmitter, HostListener, Output, inject } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Archive,
  CalendarDays,
  ChevronDown,
  ChevronRight,
  Download,
  Ellipsis,
  EllipsisVertical,
  Eye,
  FileImage,
  FileText,
  HardDrive,
  History,
  ImageOff,
  Layers,
  LayoutGrid,
  List,
  LucideAngularModule,
  MapPin,
  Maximize2,
  Move,
  Pencil,
  Plus,
  Ruler,
  Search,
  Star,
  UserRound,
  X
} from 'lucide-angular';
import { FILE_FORMATS, FloorPlan, IMAGE_FORMATS, KIND_ICONS, SiteNode } from '../maps.data';
import { MapsStore } from '../maps.store';

type SortKey = 'updated-desc' | 'updated-asc' | 'name' | 'size';
const STAR_KEY = 'a360.maps.starred';

/**
 * Map Library catalogue: location folders (left), the maps in the picked folder and below it as cards or a list with
 * filters (centre), and the selected map's details (right). "View" opens the live map of that plan.
 */
@Component({
  standalone: true,
  selector: 'app-map-catalog',
  imports: [FormsModule, NgTemplateOutlet, LucideAngularModule],
  templateUrl: './map-catalog.html',
  styleUrls: ['../../shared/admin-workspace.css', '../maps.css', './map-catalog.css']
})
export class MapCatalog {
  readonly store = inject(MapsStore);
  readonly icons = {
    Archive, CalendarDays, ChevronDown, ChevronRight, Download, Ellipsis, EllipsisVertical, Eye, FileImage, FileText, HardDrive,
    History, ImageOff, Layers, LayoutGrid, List, MapPin, Maximize2, Move, Pencil, Plus, Ruler, Search, Star, UserRound, X
  };
  readonly fileFormats = FILE_FORMATS;

  @Output() view = new EventEmitter<FloorPlan>();
  @Output() edit = new EventEmitter<FloorPlan>();
  @Output() upload = new EventEmitter<void>();

  /** Folder picked in the tree ('' = the whole organization). */
  folderId = '';
  folderQuery = '';
  private closed = new Set<string>();

  query = '';
  typeF = '';
  statusF = '';
  fileF = '';
  sort: SortKey = 'updated-desc';
  layout: 'grid' | 'list' = 'grid';
  detailsOpen = true;
  /** Row / card "⋯" menu open for this plan id ('details' = the details panel menu, 'folders' = the tree menu). */
  menuFor: string | null = null;
  starred = new Set<string>(readStars());

  @HostListener('document:click')
  closeMenus(): void {
    this.menuFor = null;
  }

  toggleMenu(event: MouseEvent, id: string): void {
    event.stopPropagation();
    this.menuFor = this.menuFor === id ? null : id;
  }

  /* ===== Folders ===== */

  /** Tree without the Master Data zones (maps hang on sites, buildings and floors). */
  children(node: SiteNode): SiteNode[] {
    return (node.children ?? []).filter((c) => c.kind !== 'zone');
  }

  kindIcon(node: SiteNode) {
    return KIND_ICONS[node.kind];
  }

  isOpen(node: SiteNode): boolean {
    return !!this.folderQuery.trim() || !this.closed.has(node.id);
  }

  toggle(event: MouseEvent, node: SiteNode): void {
    event.stopPropagation();
    if (this.closed.has(node.id)) this.closed.delete(node.id);
    else this.closed.add(node.id);
  }

  setAll(open: boolean): void {
    this.menuFor = null;
    this.closed.clear();
    if (!open && this.store.tree) {
      const walk = (n: SiteNode) => {
        if (this.children(n).length && n.kind !== 'org') this.closed.add(n.id);
        this.children(n).forEach(walk);
      };
      walk(this.store.tree);
    }
  }

  /** Folder search: a node shows when it or something below it matches. */
  matches(node: SiteNode): boolean {
    const q = this.folderQuery.trim().toLowerCase();
    if (!q || node.kind === 'org') return true;
    return node.label.toLowerCase().includes(q) || this.children(node).some((c) => this.matches(c));
  }

  pickFolder(node: SiteNode): void {
    this.folderId = node.kind === 'org' ? '' : node.id;
    this.closed.delete(node.id);
  }

  isFolder(node: SiteNode): boolean {
    return node.kind === 'org' ? !this.folderId : node.id === this.folderId;
  }

  /** Location ids in a folder and everything below it. */
  private idsUnder(node: SiteNode | undefined, out = new Set<string>()): Set<string> {
    if (!node) return out;
    out.add(node.id);
    (node.children ?? []).forEach((c) => this.idsUnder(c, out));
    return out;
  }

  private countCache: { plans: FloorPlan[]; tree: SiteNode | null; map: Map<string, number> } | null = null;

  /** Maps in a folder, including its sub folders. */
  count(node: SiteNode): number {
    if (node.kind === 'org') return this.store.floorPlans.length;
    const c = this.countCache;
    if (!c || c.plans !== this.store.floorPlans || c.tree !== this.store.tree) {
      const map = new Map<string, number>();
      const walk = (n: SiteNode): number => {
        const total = this.store.countOf(n.id) + (n.children ?? []).reduce((s, ch) => s + walk(ch), 0);
        map.set(n.id, total);
        return total;
      };
      if (this.store.tree) walk(this.store.tree);
      this.countCache = { plans: this.store.floorPlans, tree: this.store.tree, map };
    }
    return this.countCache!.map.get(node.id) ?? 0;
  }

  get folderLabel(): string {
    if (!this.folderId) return this.store.tree?.label ?? 'All Locations';
    return this.store.locationNode(this.folderId)?.label ?? 'All Locations';
  }

  get archivedCount(): number {
    return this.store.floorPlans.filter((p) => p.status === 'Archived').length;
  }

  showArchived(): void {
    this.folderId = '';
    this.statusF = 'Archived';
  }

  /* ===== Maps ===== */

  /** Maps in the picked folder (and below). */
  get scoped(): FloorPlan[] {
    if (!this.folderId) return this.store.floorPlans;
    const ids = this.idsUnder(this.store.locationNode(this.folderId));
    return this.store.floorPlans.filter((p) => ids.has(p.locationId));
  }

  get shown(): FloorPlan[] {
    const q = this.query.trim().toLowerCase();
    const list = this.scoped.filter(
      (p) =>
        (!this.typeF || p.type === this.typeF) &&
        (!this.statusF || p.status === this.statusF) &&
        (!this.fileF || p.format === this.fileF) &&
        (!q || `${p.name} ${p.fileName} ${p.locationPath}`.toLowerCase().includes(q))
    );
    const time = (p: FloorPlan) => Date.parse(p.updated) || 0;
    const by: Record<SortKey, (a: FloorPlan, b: FloorPlan) => number> = {
      'updated-desc': (a, b) => time(b) - time(a),
      'updated-asc': (a, b) => time(a) - time(b),
      name: (a, b) => a.name.localeCompare(b.name),
      size: (a, b) => (b.sizeBytes || 0) - (a.sizeBytes || 0)
    };
    return [...list].sort(by[this.sort]);
  }

  /** The map in the details panel: the selected one when it is in the list, else the first. */
  get selected(): FloorPlan | undefined {
    const list = this.shown;
    return list.find((p) => p.id === this.store.selectedPlanId) ?? list[0];
  }

  select(p: FloorPlan): void {
    this.store.selectPlan(p.id);
    this.detailsOpen = true;
  }

  /** Pictures that failed to load show the "no preview" tile instead of a broken image. */
  private broken = new Set<string>();

  hasImage(p: FloorPlan): boolean {
    return !!p.fileUrl && IMAGE_FORMATS.includes(p.format) && !this.broken.has(p.fileUrl);
  }

  imageFailed(p: FloorPlan): void {
    this.broken.add(p.fileUrl);
  }

  isStarred(p: FloorPlan): boolean {
    return this.starred.has(p.id);
  }

  star(event: MouseEvent, p: FloorPlan): void {
    event.stopPropagation();
    if (this.starred.has(p.id)) this.starred.delete(p.id);
    else this.starred.add(p.id);
    try {
      localStorage.setItem(STAR_KEY, JSON.stringify([...this.starred]));
    } catch {}
  }


  size(p: FloorPlan): string {
    return p.sizeMb ? `${p.sizeMb} MB` : '—';
  }

  /** "Oct 24, 2026" */
  day(iso: string | null | undefined): string {
    if (!iso || Number.isNaN(Date.parse(iso))) return '—';
    return new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
  }

  /** "Oct 24, 2026, 02:22 PM" */
  dayTime(iso: string | null | undefined): string {
    if (!iso || Number.isNaN(Date.parse(iso))) return '—';
    const d = new Date(iso);
    return `${this.day(iso)}, ${d.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' })}`;
  }

  /** "Tech Park Office › Building A" */
  location(p: FloorPlan): string {
    return this.store.planLocation(p).replace(/\s*>\s*/g, ' › ');
  }

  /** The floor the map is on ('—' for a site or building map). */
  floor(p: FloorPlan): string {
    const last = this.store.pathOf(p.locationId).at(-1);
    return last?.kind === 'floor' ? last.label.replace(/\s*\(.*\)$/, '') : '—';
  }

  /** Selects the plan and its location (the map and the Floor Plans tab show the plan's own floor). */
  private focus(p: FloorPlan): void {
    if (p.locationId && p.locationId !== this.store.selectedFloorId) this.store.selectFloor(p.locationId);
    this.store.selectPlan(p.id);
  }

  open(p: FloorPlan): void {
    this.menuFor = null;
    this.focus(p);
    this.view.emit(p);
  }

  editPlan(p: FloorPlan): void {
    this.menuFor = null;
    // Floor Plans shows published maps only
    if (p.status !== 'Published') {
      this.store.notify(`${p.name} is ${p.status.toLowerCase()} - publish it (⋯ › Publish) to edit it in Floor Plans`, 'error');
      return;
    }
    this.focus(p);
    this.edit.emit(p);
  }

  download(p: FloorPlan): void {
    this.menuFor = null;
    this.store.download(p.fileUrl, p.fileName);
  }

  publish(p: FloorPlan): void {
    this.menuFor = null;
    this.store.publishPlan(p);
  }

  archive(p: FloorPlan): void {
    this.menuFor = null;
    this.store.archivePlan(p);
  }

  remove(p: FloorPlan): void {
    this.menuFor = null;
    if (!confirm(`Delete ${p.name}? Its zones, plots and layers are deleted with it.`)) return;
    this.store.removePlans([p.id]);
  }

  resetFilters(): void {
    this.query = '';
    this.typeF = '';
    this.statusF = '';
    this.fileF = '';
  }
}

function readStars(): string[] {
  try {
    const v = JSON.parse(localStorage.getItem(STAR_KEY) || '[]');
    return Array.isArray(v) ? v : [];
  } catch {
    return [];
  }
}
