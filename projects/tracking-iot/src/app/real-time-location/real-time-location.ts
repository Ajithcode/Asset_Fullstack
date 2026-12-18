import { Component, HostListener, OnDestroy, ViewChild, computed, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  LucideAngularModule,
  Bell,
  BellRing,
  Box,
  Building2,
  ChevronDown,
  Clock,
  Crosshair,
  Eye,
  Forklift,
  Info,
  Layers,
  LocateFixed,
  MapPin,
  Minus,
  Package,
  Pause,
  Play,
  Plus,
  Route,
  Search,
  Settings,
  ShieldAlert,
  Signal,
  Tag,
  TriangleAlert,
  Wifi,
  X,
  ZoomIn,
} from 'lucide-angular';
import {
  ASSETS, AssetState, LEVELS, LocEvent, SITE, TrackedAsset, ZONES, buildEvents, distanceM, isAlert, isLowConfidence, placeOf, trailFL008,
} from './location-data';
import { DateScopeService, SiteScopeService, isLiveData } from 'shared-ui';
import type * as Leaflet from 'leaflet';
import { MapDrawTools } from '../shared/map-draw-tools/map-draw-tools';
import { LivePosition, MapLayers, RlMap, stateColor } from './rl-map';

type StatusFilter = '' | AssetState | 'alerts';
/** Locate actions: zoom in on the asset, or blink its tag's LED and sound its buzzer. */
type LocateAction = 'zoom' | 'signal';
interface AlertForm { assetId: string; rule: 'enter' | 'exit' | 'dwell' | 'boundary'; zone: string; minutes: number; notify: string }

const SITES = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office'];
const RULE_LABEL: Record<AlertForm['rule'], string> = { enter: 'Enters zone', exit: 'Leaves zone', dwell: 'Dwells longer than', boundary: 'Comes within 3 m of boundary' };

@Component({
  selector: 'app-real-time-location',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule, RlMap, MapDrawTools],
  templateUrl: './real-time-location.html',
  styleUrls: ['./real-time-location.css', './real-time-location-panels.css'],
})
export class RealTimeLocation implements OnDestroy {
  readonly icons = { Bell, BellRing, ZoomIn, Box, Building2, ChevronDown, Clock, Crosshair, Eye, Forklift, Info, Layers, LocateFixed, MapPin, Minus, Package, Pause, Play, Plus, Route, Search, Settings, ShieldAlert, Signal, Tag, TriangleAlert, Wifi, X };
  readonly levels = LEVELS;
  readonly sites = SITES;
  readonly zones = ZONES;
  readonly ruleLabel = RULE_LABEL;
  readonly types = [...new Set(ASSETS.map((a) => a.type))].sort();

  @ViewChild(RlMap) private mapRef?: RlMap;
  private readonly router = inject(Router);

  /** Site chosen in the header: the tracked assets here are all at SITE, so another site shows none of them. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: only the location events list is limited to it (live positions are not). */
  private readonly dateScope = inject(DateScopeService);
  /** Asset asked for in the link (?asset=…): found and shown whatever the header's site. */
  private linkedId = '';

  private inScope(a: TrackedAsset): boolean {
    return a.id === this.linkedId || this.siteScope.matches(SITE);
  }

  /** The tracked assets in the header's site scope. */
  private get scoped(): TrackedAsset[] {
    return this.siteScope.matches(SITE) ? ASSETS : ASSETS.filter((a) => this.inScope(a));
  }

  /** Map markers to show (null: all). */
  readonly visibleIds = computed<ReadonlySet<string> | null>(() => (this.siteScope.matches(SITE) ? null : new Set(this.linkedId ? [this.linkedId] : [])));

  site = SITE;
  level = LEVELS[0].id;
  /** Seconds since the page opened; drives "updated N sec ago" and last-seen ages. */
  tick = 0;
  /** Location engine refresh cycle, seconds. */
  readonly refresh = 10;
  layers: MapLayers = { zones: true, labels: true, gateways: true, trails: true, assets: true };
  imagery = false;
  drawMap: Leaflet.Map | null = null;
  layersOpen = false;

  search = '';
  typeFilter = '';
  statusFilter: StatusFilter = '';
  zoneFilter = '';

  selectedId = 'AST-0012';
  flPos: LivePosition | null = null;
  replaying = false;
  eventsAll = false;
  locateOpen = false;
  locateQuery = '';
  alertForm: AlertForm | null = null;
  formError = '';
  toast = '';

  private readonly openedAt = Date.now();
  private readonly events: LocEvent[] = buildEvents(this.openedAt);
  readonly trail = trailFL008(this.openedAt);
  // "Last seen" clocks and refresh countdowns run only while the header Live switch is on
  private timer = setInterval(() => isLiveData() && this.tick++, 1000);
  private toastTimer?: ReturnType<typeof setTimeout>;
  /** Locate action asked for in the link (?asset=…&action=…), run once the map is ready. */
  private pending: { id: string; action: LocateAction } | null = null;

  constructor() {
    // Opened from Assets › Asset List (a sub asset): ?asset=ALT-00045&name=Alternator&tag=BLE-4500&parent=Diesel Generator&action=zoom|signal
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    const id = (q.get('asset') ?? '').trim();
    if (id) {
      const a = this.ensureTracked(id, q.get('name') ?? id, q.get('tag') ?? '', q.get('parent') ?? '');
      this.selectedId = a.id;
      this.linkedId = a.id;
      this.pending = { id: a.id, action: q.get('action') === 'signal' ? 'signal' : 'zoom' };
    }
    // Header site changed: close the selected asset's details when it is outside the site
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        const a = this.selected;
        if (a && !this.inScope(a)) this.selectedId = '';
      });
    });
  }

  ngOnDestroy(): void {
    clearInterval(this.timer);
    clearTimeout(this.toastTimer);
  }

  // ===== KPIs =====

  get kpi() {
    let moving = 0, stationary = 0, alerts = 0;
    for (const a of this.scoped) {
      if (a.state === 'moving') moving++;
      else if (a.state === 'stationary') stationary++;
      if (isAlert(a)) alerts++;
    }
    return { total: this.scoped.length, moving, stationary, alerts };
  }

  setStatus(s: StatusFilter): void {
    this.statusFilter = this.statusFilter === s ? '' : s;
  }

  get updatedSec(): number {
    return this.tick % this.refresh;
  }

  // ===== asset list =====

  /** Current position: live for AST-0012, otherwise the last fix. */
  posOf(a: TrackedAsset): { lng: number; lat: number } {
    return a.id === 'AST-0012' && this.flPos ? this.flPos : a;
  }

  zoneName(a: TrackedAsset): string {
    if (a.id === 'AST-0012' && this.flPos) return placeOf(this.flPos.lng, this.flPos.lat).split(' / ')[0];
    return placeOf(a.lng, a.lat).split(' / ')[0];
  }

  /** Seconds since the last fix right now (live assets keep reporting; stale / offline ones age). */
  seenSec(a: TrackedAsset): number {
    if (a.state === 'stale' || a.state === 'offline') return a.seenSec + this.tick;
    const cycle = a.state === 'moving' ? this.refresh : 30;
    return a.seenSec < cycle ? (a.seenSec + this.tick) % cycle : a.seenSec + (this.tick % cycle);
  }

  ago(sec: number): string {
    if (sec < 60) return `${sec} sec ago`;
    if (sec < 3600) return `${Math.floor(sec / 60)} min ago`;
    const h = Math.floor(sec / 3600);
    return `${h} hour${h === 1 ? '' : 's'} ago`;
  }

  dotColor(a: TrackedAsset): string {
    return stateColor(a);
  }

  stateLabel(a: TrackedAsset): string {
    if (a.state === 'breach') return 'Geofence breach';
    if (a.state === 'stationary' && isLowConfidence(a)) return 'Stationary (low confidence)';
    return a.state[0].toUpperCase() + a.state.slice(1);
  }

  get rows(): TrackedAsset[] {
    const q = this.search.trim().toLowerCase();
    return this.scoped.filter((a) =>
      (!this.typeFilter || a.type === this.typeFilter) &&
      (!this.statusFilter || (this.statusFilter === 'alerts' ? isAlert(a) : a.state === this.statusFilter)) &&
      (!this.zoneFilter || this.zoneName(a) === this.zoneFilter) &&
      (!q || `${a.id} ${a.name} ${a.device} ${a.type}`.toLowerCase().includes(q)));
  }

  get hasFilters(): boolean {
    return !!(this.search || this.typeFilter || this.statusFilter || this.zoneFilter);
  }

  clearFilters(): void {
    this.search = this.typeFilter = this.zoneFilter = '';
    this.statusFilter = '';
  }

  trackId(_: number, a: TrackedAsset): string {
    return a.id;
  }

  // ===== selection =====

  get selected(): TrackedAsset | null {
    return ASSETS.find((a) => a.id === this.selectedId) ?? null;
  }

  select(id: string): void {
    this.selectedId = id;
    this.locateOpen = false;
  }

  onLive(p: LivePosition): void {
    this.flPos = p;
  }

  place(a: TrackedAsset): string {
    const p = this.posOf(a);
    return placeOf(p.lng, p.lat);
  }

  confidence(a: TrackedAsset): string {
    return a.accuracy < 4 ? 'High' : a.accuracy < 8 ? 'Medium' : 'Low';
  }

  speedText(a: TrackedAsset): string {
    return a.state === 'moving' ? `${a.speed} m/s (${(a.speed * 3.6).toFixed(1)} km/h)` : '0 m/s (stationary)';
  }

  clock(ms: number, seconds = false): string {
    const d = new Date(ms);
    const p = (n: number) => String(n).padStart(2, '0');
    return `${p(d.getHours())}:${p(d.getMinutes())}${seconds ? ':' + p(d.getSeconds()) : ''}`;
  }

  fixTime(a: TrackedAsset): string {
    const d = new Date(Date.now() - this.seenSec(a) * 1000);
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    return `${d.getDate()} ${months[d.getMonth()]} ${d.getFullYear()} ${this.clock(d.getTime(), true)}`;
  }

  /** Device fix vs the asset's own registered fix (for AST-0012 both are live; others use their last checkpoint). */
  get comparison(): { dev: { lng: number; lat: number; acc: number; sec: number }; reg: { lng: number; lat: number; acc: number; sec: number }; dist: number } | null {
    const a = this.selected;
    if (!a) return null;
    const dev = { ...this.posOf(a), acc: a.accuracy, sec: this.seenSec(a) };
    const reg = a.id === 'AST-0012' && this.flPos
      ? { lng: this.flPos.regLng, lat: this.flPos.regLat, acc: 4.1, sec: this.seenSec(a) + 1 }
      : { lng: a.lng + 0.000012, lat: a.lat - 0.000009, acc: Math.round((a.accuracy + 0.9) * 10) / 10, sec: this.seenSec(a) + 7 };
    return { dev, reg, dist: Math.round(distanceM(dev, reg) * 10) / 10 };
  }

  coord(n: number): string {
    return n.toFixed(6);
  }

  /** Last 30 minutes: AST-0012's recorded run; other assets stayed where they are. */
  get trailPoints(): { at: number; place: string; moved: boolean }[] {
    const a = this.selected;
    if (!a) return [];
    if (a.id === 'AST-0012') return this.trail.map((p, i) => ({ at: p.at, place: p.place, moved: i > 0 && p.place !== this.trail[i - 1].place }));
    const place = placeOf(a.lng, a.lat);
    return this.trail.map((p) => ({ at: p.at, place, moved: false }));
  }

  // ===== actions =====

  setLayer(key: string, on: boolean): void {
    this.layers = { ...this.layers, [key as keyof MapLayers]: on };
  }

  zoomIn(): void {
    this.mapRef?.zoomIn();
  }

  zoomOut(): void {
    this.mapRef?.zoomOut();
  }

  locate(): void {
    this.mapRef?.locate();
  }

  onSite(s: string): void {
    if (s !== SITE) {
      this.showToast(`${s} has no indoor floor plan yet. Showing ${SITE}.`);
      setTimeout(() => (this.site = SITE));
    }
  }

  onLevel(id: string): void {
    const lv = LEVELS.find((l) => l.id === id);
    if (lv && !lv.mapped) {
      this.showToast(`${lv.name} is not mapped for location tracking yet.`);
      setTimeout(() => (this.level = LEVELS[0].id));
    }
  }

  get locateResults(): TrackedAsset[] {
    const q = this.locateQuery.trim().toLowerCase();
    const list = q ? this.scoped.filter((a) => `${a.id} ${a.name} ${a.device}`.toLowerCase().includes(q)) : this.scoped.filter((a) => a.featured);
    return list.slice(0, 8);
  }

  openLocate(): void {
    this.locateOpen = true;
    this.locateQuery = '';
  }

  /** Locate Asset › zoom icon: selects the asset and flies in close on it. */
  zoomToAsset(a: TrackedAsset): void {
    this.runLocate(a.id, 'zoom');
  }

  /** Locate Asset › bell icon: blinks the tag's LED and sounds its buzzer (static demo: shown flashing on the map). */
  signalAsset(a: TrackedAsset): void {
    this.runLocate(a.id, 'signal');
  }

  onMapReady(map: Leaflet.Map): void {
    this.drawMap = map;
    const p = this.pending;
    this.pending = null;
    if (p) setTimeout(() => this.runLocate(p.id, p.action), 400);
  }

  private runLocate(id: string, action: LocateAction): void {
    const a = ASSETS.find((x) => x.id === id);
    if (!a) return;
    this.select(id);
    // after the selection has re-centred the map
    setTimeout(() => {
      if (action === 'zoom') {
        this.mapRef?.zoomTo(id);
        this.showToast(`Zoomed in to ${a.id} · ${a.name} (${this.place(a)}).`);
      } else {
        // centre on it (the selection may not have changed) so the flashing is in view
        this.mapRef?.locate();
        this.mapRef?.signal(id);
        this.showToast(`LED blink and buzzer sent to ${a.id} · ${a.name} (tag ${a.device}).`);
      }
    });
  }

  /**
   * A sub asset opened from the Asset List is not one of the tracked assets on this demo floor yet: add it, fixed
   * near a stationary asset chosen from its ID, so it can be shown, zoomed and signalled like the others.
   */
  private ensureTracked(id: string, name: string, tag: string, parent: string): TrackedAsset {
    const found = ASSETS.find((x) => x.id.toUpperCase() === id.toUpperCase());
    if (found) return found;
    const spots = ASSETS.filter((x) => !x.featured && x.state === 'stationary' && !isAlert(x));
    let h = 0;
    for (const ch of id) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    const at = spots.length ? spots[h % spots.length] : ASSETS[0] ?? { lng: 0, lat: 0 };
    const a: TrackedAsset = {
      id, name, type: parent ? `Sub asset of ${parent}` : 'Sub asset', state: 'stationary',
      lng: at.lng + 0.000015, lat: at.lat + 0.00001, device: tag || 'BLE tag', source: 'BLE', accuracy: 2.4,
      seenSec: 6, speed: 0, featured: true, path: null,
    };
    ASSETS.push(a);
    return a;
  }

  configureGeofences(): void {
    this.router.navigate(['/tracking-iot/geofence-alerts']);
  }

  viewAsset(a: TrackedAsset): void {
    this.router.navigate(['/assets/status-condition'], { queryParams: { tag: a.id } });
  }

  trackHistory(a: TrackedAsset): void {
    if (a.id !== 'AST-0012') {
      this.showToast(`${a.id} has not moved in the last 30 minutes. Its trail is a single point.`);
      return;
    }
    this.replaying = true;
    this.mapRef?.replayHistory();
    this.showToast('Replaying AST-0012: Charging Zone → Main Corridor → Warehouse A / Aisle 04 (4× speed).');
  }

  onReplayDone(): void {
    this.replaying = false;
  }

  openAlert(a: TrackedAsset): void {
    this.formError = '';
    this.alertForm = { assetId: a.id, rule: 'boundary', zone: 'Restricted Zone', minutes: 15, notify: 'Operations team' };
  }

  saveAlert(): void {
    const f = this.alertForm;
    if (!f) return;
    if (f.rule === 'dwell' && !(f.minutes > 0)) return void (this.formError = 'Enter the dwell time in minutes.');
    const a = ASSETS.find((x) => x.id === f.assetId);
    this.events.unshift({
      at: Date.now(), assetId: f.assetId, assetName: a?.name ?? '', event: 'Geofence Alert', zone: f.zone,
      details: `Alert rule created: ${RULE_LABEL[f.rule].toLowerCase()}${f.rule === 'dwell' ? ' ' + f.minutes + ' min' : ''} · notify ${f.notify}`,
    });
    this.alertForm = null;
    this.showToast(`Alert created for ${f.assetId}: ${RULE_LABEL[f.rule].toLowerCase()} ${f.zone}.`);
  }

  // ===== events =====

  /** Events of the assets in the header's site scope, in the header's date range. */
  private get scopedEvents(): LocEvent[] {
    const events = this.siteScope.matches(SITE) ? this.events : this.events.filter((e) => e.assetId === this.linkedId);
    return this.dateScope.isAll() ? events : events.filter((e) => this.dateScope.matches(e.at)); // header date range
  }

  get shownEvents(): LocEvent[] {
    return this.eventsAll ? this.scopedEvents : this.scopedEvents.slice(0, 3);
  }

  get eventCount(): number {
    return this.scopedEvents.length;
  }

  eventIcon(e: LocEvent) {
    return e.event === 'Geofence Alert' ? TriangleAlert : e.event === 'Signal Lost' || e.event === 'Stale Location' ? Clock : e.event === 'Entered Zone' ? Play : Route;
  }

  eventClass(e: LocEvent): string {
    return e.event === 'Geofence Alert' || e.event === 'Signal Lost' ? 'ev--red' : e.event === 'Stale Location' ? 'ev--amber' : e.event === 'Entered Zone' ? 'ev--green' : 'ev--blue';
  }

  // ===== misc =====

  @HostListener('document:click')
  closeMenus(): void {
    this.layersOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.layersOpen = false;
    this.locateOpen = false;
    this.alertForm = null;
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
