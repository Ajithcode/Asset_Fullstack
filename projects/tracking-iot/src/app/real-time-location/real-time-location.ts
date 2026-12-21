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

/**
 * Real-Time Location: where tracked assets are now (on the floor plan), whether they are moving, how fresh and how
 * reliable the location is, their recent zone trail and location events. Same location engine as Tracking &
 * Telemetry (GET /api/real-time-location). Geofence rules live in Geofence & Alerts; floor plans in
 * Administration › Maps & Floor Plans; custody changes in Movement & Custody (a location change is not a transfer).
 */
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

  readonly icons = { ArrowLeft, Bell, Box, Building2, Clock, Crosshair, Download, Eye, History, Lightbulb, LocateFixed, MapPin, Pause, Play, Power, Radio, Route, Search, Send, Settings, ShieldAlert, Square, TriangleAlert, Volume2, Wifi, X, HelpCircle };
  /** LED colours the tags support (MBT02 has a red LED only: colour 3). */
  readonly ledColours = [{ value: 3, label: 'Red' }];
  readonly patterns = [
    { label: 'Fast blink', onMs: 200, offMs: 200, cycles: 25 },
    { label: 'Slow blink', onMs: 1000, offMs: 1000, cycles: 15 },
    { label: 'Steady on 5 min', onMs: 60000, offMs: 1, cycles: 5 },
  ];
  readonly trailRanges: { key: TrailRange; label: string }[] = [{ key: '30m', label: 'Last 30 minutes' }, { key: '1h', label: 'Last 1 hour' }, { key: '24h', label: 'Last 24 hours' }, { key: '7d', label: 'Last 7 days' }];

  private readonly api = inject(RtlApi);
  private readonly floorApi = inject(FloorMapApiService);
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
  moveFilter: MoveFilter = '';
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

  get mapFallback(): string | null {
    return this.floors.find((f) => f.id === this.mapFloorId)?.image ?? null;
  }

  get kpi() {
    let moving = 0, stationary = 0, alerts = 0;
    for (const a of this.scoped) {
      if (a.state === 'moving') moving++;
      else if (a.state === 'stationary') stationary++;
      if (isAlert(a)) alerts++;
    }
    return { total: this.scoped.length, moving, stationary, alerts };
  }

  private highlightKey = '';
  private highlightList: string[] = [];

  // Keyed lists: a refresh updates the rows in place instead of rebuilding them
  readonly byKey = (_: number, k: { key: string }) => k.key;
  readonly byAsset = (_: number, a: RtlAsset) => a.assetId;
  readonly byEvent = (_: number, e: { eventId: string }) => e.eventId;
  readonly byFloor = (_: number, f: FloorOption) => f.id;
  readonly bySegment = (_: number, s: TrailSegment) => `${s.gatewayId}|${s.from}`;

  /** Zone of the selected asset (or the picked trail segment) shown alone on the map. */
  get mapZone(): string | undefined {
    if (this.pickedSegment) return this.planZones.find((z) => z.name === this.pickedSegment!.zoneName)?.id ?? undefined;
    return undefined;
  }

  get updatedSec(): number {
    return this.tick % this.refresh;
  }

  // ================================================================= list / filters / KPIs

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

  get filtered(): RtlAsset[] {
    const q = this.query.trim().toLowerCase();
    return this.assets.filter(
      (a) =>
        (!this.typeFilter || a.assetType === this.typeFilter) &&
        (!this.zoneFilter || a.location?.zoneName === this.zoneFilter) &&
        (!this.moveFilter || (this.moveFilter === 'alerts' ? a.activeLocationAlerts > 0 : a.movement === this.moveFilter)) &&
        (!q || this.searchText(a).includes(q))
    );
  }

  private searchText(a: RtlAsset): string {
    return `${a.assetId} ${a.assetTag ?? ''} ${a.name} ${a.assetType ?? ''} ${a.tags.join(' ')} ${a.location?.gatewayId ?? ''} ${a.location?.zoneName ?? ''}`.toLowerCase();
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
    this.query = this.typeFilter = this.zoneFilter = '';
    this.moveFilter = '';
  }

  get kpis(): { key: MoveFilter | 'all'; label: string; value: number | string; note: string; icon: typeof Box; cls: string }[] {
    const k = this.data?.kpis;
    const v = (n: number | undefined) => (k ? n ?? 0 : '—');
    return [
      { key: 'all', label: 'Assets in View', value: v(k?.assetsInView), note: this.mapFloorId ? this.floors.find((f) => f.id === this.mapFloorId)?.label.split(' > ').pop() ?? '' : 'all floors', icon: Box, cls: 'violet' },
      { key: 'Moving', label: 'Moving', value: v(k?.moving), note: 'zone changed in 5 min', icon: Play, cls: 'green' },
      { key: 'Stationary', label: 'Stationary', value: v(k?.stationary), note: 'same zone 5 min+', icon: Pause, cls: 'blue' },
      { key: 'Unknown', label: 'Unknown / Stale', value: v(k?.unknown), note: 'no live location', icon: HelpCircle, cls: 'grey' },
      { key: 'alerts', label: 'Location Alerts', value: v(k?.locationAlerts), note: 'open', icon: ShieldAlert, cls: 'red' },
    ];
  }

  // ================================================================= selection

  get selected(): RtlAsset | null {
    return this.assets.find((a) => a.assetId === this.selectedId) ?? null;
  }

  select(id: string): void {
    const changed = id !== this.selectedId;
    // selecting another asset ends the blinking locate of the previous one
    if (this.assetFocus?.locate && !(this.assetFocus.ids.length === 1 && this.assetFocus.ids[0] === id)) this.assetFocus = null;
    this.selectedId = id;
    this.pickedSegment = null;
    const floor = this.floorOfPlan(this.selected?.location?.floorPlanId);
    if (floor && floor !== this.mapFloorId) this.setFloor(floor);
    if (changed) {
      this.trail = null;
      this.loadTrail(true);
      if (this.evOnlySelected) this.setEvPage(1);
    }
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

  // ---- locate asset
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
    if (this.assetFocus && !this.locateOpen) this.assetFocus = null;
  }

  /**
   * The one way the map goes to an asset: switch to its floor plan, then zoom and centre on the asset's own marker (its spot in
   * the zone grid, the same spot as the red locate marker) with the zone filling ~2/3 of the view, ripple + steady highlight.
   * Used by the Locate icon, Locate selected, Send to tag / Turn off, live follow and a click on an asset row.
   * The gateway position is only the fallback for an asset that is not drawn in a zone.
   */
  focusAsset(assetId: string): void {
    this.focusAssets([assetId]);
  }

  focusAssets(ids: string[]): void {
    const all = [...(this.locateAll ?? []), ...this.assets];
    const picked = ids.map((id) => all.find((a) => a.assetId === id)).filter((a): a is RtlAsset => !!a);
    if (!picked.length) return;
    const withZone = picked.filter((a) => !!a.location?.zoneId && !!a.location?.floorPlanId);
    const first = (withZone[0] ?? picked[0]).location;
    const floor = this.floorOfPlan(first?.floorPlanId);
    if (floor && floor !== this.mapFloorId) this.setFloor(floor);
    if (withZone.length) {
      const onFloor = withZone.filter((a) => this.floorOfPlan(a.location!.floorPlanId) === (floor ?? ''));
      this.mapFocus = null;
      // a new key restarts the zoom + highlight even for the same assets; the map retries until the markers are drawn
      const shown = (onFloor.length ? onFloor : withZone).map((a) => a.assetId);
      // one asset (Locate icon, asset name, popup, deep link): whole plan + blinking asset; several: zoom to their zones
      this.assetFocus = { key: `${Date.now()}`, ids: shown, locate: shown.length === 1 };
      return;
    }
    // not in a zone: the gateway that hears it
    const gw = first?.gatewayId?.toLowerCase();
    const plot = gw ? this.planPlots.find((p) => p.kind === 'device' && p.itemId?.toLowerCase() === gw) : undefined;
    if (plot) this.mapFocus = { key: `${picked[0].assetId}:gw:${Date.now()}`, x: plot.x, y: plot.y };
  }

  /** Map popup buttons: Locate / LED & Buzzer for the asset marker that was clicked. */
  mapAssetLocate(id: string): void {
    const a = this.assets.find((x) => x.assetId === id);
    if (a) this.locate(a);
  }

  mapAssetSignal(id: string): void {
    const a = this.assets.find((x) => x.assetId === id);
    if (!a) return;
    // the LED / buzzer form lives in the Locate asset dialog
    this.locateOpen = true;
    this.openSignal(a);
  }

  /** Locate: go to the asset's floor (all floors first, so it is in view), highlight it, open its details. */
  locate(a: RtlAsset): void {
    this.locateMany([a]);
  }

  // ---- LED / buzzer

  /** Bulb button: the LED / buzzer form for this asset's tag, over a Locating socket. */
  openSignal(a: RtlAsset): void {
    const tag = (a.tags[0] ?? a.tracker ?? '').trim();
    if (!tag) {
      this.showToast(`${a.name} has no tag linked (Tag Management).`);
      return;
    }
    this.ctl = {
      asset: a, tagId: tag, mode: 'led', gatewayId: '', rssi: null,
      led: { onMs: 300, offMs: 300, cycles: 10, color: 3, brightness: 100 },
      buzzer: { beepMs: 300, pauseMs: 300, cycles: 10 },
      errors: {}, status: 'Finding the gateway that hears this tag…', statusKind: 'wait', busy: false,
    };
    this.ensureCtlSocket();
    this.ctlSock!.send({ type: 'subscribe', tagid: tag });
  }

  /** Back to the asset list (the socket stays open while a tag is signalling, so Turn off still works). */
  backToLocateList(): void {
    this.ctl = null;
    if (!this.signalling) this.closeCtlSocket();
  }

  closeLocate(): void {
    this.locateOpen = false;
    this.backToLocateList();
  }

  setSignalMode(m: 'led' | 'buzzer' | 'both'): void {
    if (this.ctl) this.ctl.mode = m;
  }

  applyPattern(p: { onMs: number; offMs: number; cycles: number }): void {
    const c = this.ctl;
    if (!c) return;
    c.led.onMs = p.onMs;
    c.led.offMs = p.offMs;
    c.led.cycles = p.cycles;
    if (c.mode === 'buzzer') c.mode = 'led';
    c.errors = {};
  }

  /** How long the LED / buzzer will run with these settings. */
  get signalRunText(): string {
    const c = this.ctl;
    if (!c) return '';
    const parts: string[] = [];
    if (c.mode !== 'buzzer') parts.push(`LED runs ${this.runText(this.ledMs(c))}`);
    if (c.mode !== 'led') parts.push(`buzzer runs ${this.runText(this.buzzerMs(c))}`);
    return parts.join(' · ');
  }

  private ledMs(c: SignalForm): number {
    return (Number(c.led.cycles) || 0) * ((Number(c.led.onMs) || 0) + (Number(c.led.offMs) || 0));
  }

  private buzzerMs(c: SignalForm): number {
    return (Number(c.buzzer.cycles) || 0) * ((Number(c.buzzer.beepMs) || 0) + (Number(c.buzzer.pauseMs) || 0));
  }

  private runText(ms: number): string {
    const s = ms / 1000;
    return s >= 3600 ? `${(s / 3600).toFixed(1)} h` : s >= 60 ? `${(s / 60).toFixed(1)} min` : `${s.toFixed(1)} s`;
  }

  /** Same limits as the backend (LocateCommands.cs). */
  private validateSignal(c: SignalForm): boolean {
    const e: Record<string, string> = {};
    const check = (key: string, v: number, min: number, max: number) => {
      if (v === null || v === undefined || (v as unknown) === '' || !Number.isInteger(Number(v)) || v < min || v > max) e[key] = `Enter a whole number from ${min} to ${max}`;
    };
    if (c.mode !== 'buzzer') {
      check('onMs', c.led.onMs, 1, 65535);
      check('offMs', c.led.offMs, 1, 65535);
      check('ledCycles', c.led.cycles, 1, 65535);
      check('brightness', c.led.brightness, 1, 100);
    }
    if (c.mode !== 'led') {
      check('beepMs', c.buzzer.beepMs, 20, 65535);
      check('pauseMs', c.buzzer.pauseMs, 20, 65535);
      check('buzzerCycles', c.buzzer.cycles, 1, 65535);
    }
    c.errors = e;
    return !Object.keys(e).length;
  }

  /** Send to tag: {"type":"led"|"buzzer"|"both","tagid",led:{...},buzzer:{...}} on /ws/locate. */
  sendSignal(): void {
    const c = this.ctl;
    if (!c || c.busy) return;
    if (!this.validateSignal(c)) {
      c.status = 'Fix the highlighted fields first.';
      c.statusKind = 'bad';
      return;
    }
    const led = { color: Number(c.led.color), onMs: Number(c.led.onMs), offMs: Number(c.led.offMs), cycles: Number(c.led.cycles), brightness: Number(c.led.brightness) };
    const buzzer = { beepMs: Number(c.buzzer.beepMs), pauseMs: Number(c.buzzer.pauseMs), cycles: Number(c.buzzer.cycles), level: 0 };
    this.ensureCtlSocket();
    this.ctlSock!.send({ type: c.mode, tagid: c.tagId, ...(c.mode !== 'buzzer' ? { led } : {}), ...(c.mode !== 'led' ? { buzzer } : {}) });
    this.focusAsset(c.asset.assetId);
    c.busy = true;
    c.status = 'Sending to the gateway…';
    c.statusKind = 'wait';
    const runMs = c.mode === 'led' ? this.ledMs(c) : c.mode === 'buzzer' ? this.buzzerMs(c) : Math.max(this.ledMs(c), this.buzzerMs(c));
    this.startSignal(c.asset, c.tagId, c.mode, runMs);
  }

  /** Turn off: {"type":"off","tagid"} (LED colour 0 and buzzer cycles 0 in one gateway message). */
  turnOffSignal(): void {
    const tag = this.ctl?.tagId ?? this.signalling?.tagId;
    if (!tag) return;
    const offAsset = this.ctl?.asset.assetId ?? this.signalling?.assetId;
    if (offAsset) this.focusAsset(offAsset);
    this.ensureCtlSocket();
    this.ctlSock!.send({ type: 'off', tagid: tag });
    if (this.ctl) {
      this.ctl.busy = true;
      this.ctl.status = 'Turning the LED and buzzer off…';
      this.ctl.statusKind = 'wait';
    }
    this.signalMsg = 'Turning off…';
  }

  /** Puts the amber marker on the map at the gateway hearing the tag and zooms to it. */
  private startSignal(a: RtlAsset, tagId: string, command: string, runMs: number): void {
    clearTimeout(this.signalTimer);
    this.signalling = { assetId: a.assetId, name: a.name, tagId, command, state: 'sent', until: Date.now() + runMs, gatewayId: this.ctl?.gatewayId || a.location?.gatewayId || '' };
    this.signalMsg = 'Sent. Waiting for the tag…';
    this.placeSignal();
  }

  private placeSignal(): void {
    const s = this.signalling;
    if (!s) {
      this.signalPoint = null;
      return;
    }
    this.loadGatewaySpots().subscribe(() => {
      const spot = this.gatewaySpots.get(s.gatewayId.toLowerCase());
      if (!spot || this.signalling !== s) return;
      const floor = this.floorOfPlan(spot.floorPlanId);
      if (floor && floor !== this.mapFloorId) this.setFloor(floor);
      const what = s.command === 'buzzer' ? 'beeping' : s.command === 'both' ? 'blinking + beeping' : 'blinking';
      this.signalPoint = { x: spot.x, y: spot.y, label: s.state === 'on' ? `${s.name} · ${what}` : `${s.name} · sending…`, state: s.state === 'on' ? 'Live' : 'Waiting', assetId: s.assetId };
      if (!this.followId && this.signalFocused !== s) {
        this.signalFocused = s;
        this.focusAsset(s.assetId);
      }
    });
  }

  private endSignal(message = ''): void {
    clearTimeout(this.signalTimer);
    this.signalling = null;
    this.signalPoint = null;
    this.signalMsg = '';
    if (message) this.showToast(message);
    this.signalFocused = null;
    if (!this.ctl) this.closeCtlSocket();
  }

  private ensureCtlSocket(): void {
    if (this.ctlSock) return;
    const sock = this.api.locateSocket();
    this.ctlSock = sock;
    this.ctlSub = sock.messages.subscribe((m) => this.onCtlMessage(m));
  }

  private closeCtlSocket(): void {
    this.ctlSub?.unsubscribe();
    this.ctlSub = undefined;
    this.ctlSock?.close();
    this.ctlSock = undefined;
  }

  private onCtlMessage(m: LocateMessage): void {
    const c = this.ctl;
    switch (m.type) {
      case 'subscribed':
        if (c && m.tagid?.toLowerCase() === c.tagId.toLowerCase()) {
          c.gatewayId = m.gatewayid ?? '';
          c.rssi = m.rssi ?? null;
          if (!c.busy) {
            c.status = '';
            c.statusKind = '';
          }
        }
        if (this.signalling && m.gatewayid) this.signalling.gatewayId = m.gatewayid;
        break;
      case 'commandSent':
        // The backend answers within Locating:CommandTimeoutSeconds (90 s) with completed / failed / timeout;
        // if even that never arrives (connection dropped), stop waiting here so Send works again
        clearTimeout(this.ctlWaitTimer);
        this.ctlWaitTimer = setTimeout(() => this.onCtlMessage({ type: 'commandStatus', command: m.command, status: 'timeout', message: 'No answer from the gateway in time. Check that the tag is near the gateway and try again.' }), 100_000);
        if (m.command === 'off') break;
        if (c) {
          c.status = `Sent to gateway ${m.gatewayid}. Waiting for the tag`;
          c.statusKind = 'wait';
        }
        if (this.signalling) {
          this.signalling.gatewayId = m.gatewayid ?? this.signalling.gatewayId;
          this.placeSignal();
        }
        break;
      case 'commandStatus': {
        const done = m.status !== 'accepted';
        if (done) clearTimeout(this.ctlWaitTimer);
        if (c) {
          if (done) c.busy = false;
          const txt = m.message ?? m.status ?? '';
          // sent -> acknowledged -> failed, spelled out
          c.status = m.status === 'accepted' ? `Acknowledged by the gateway. ${txt}`.trim() : m.status === 'completed' ? `Acknowledged by the tag. ${txt}`.trim() : `Failed: ${txt}`;
          c.statusKind = m.status === 'completed' ? 'ok' : m.status === 'accepted' ? 'wait' : 'bad';
        }
        if (m.command === 'off') {
          if (m.status === 'completed') this.endSignal(`${this.signalling?.name ?? 'Tag'}: LED and buzzer turned off.`);
          else if (done) this.signalMsg = m.message ?? 'Turn off failed.';
          break;
        }
        const s = this.signalling;
        if (!s) break;
        if (m.status === 'accepted') this.signalMsg = 'Gateway accepted. Waiting for the tag…';
        else if (m.status === 'completed') {
          s.state = 'on';
          this.signalMsg = m.message ?? 'Tag is signalling.';
          this.placeSignal();
          // Clear the marker when the pattern has run out
          this.signalTimer = setTimeout(() => this.endSignal(), Math.max(1000, s.until - Date.now()));
        } else this.endSignal(`${s.name}: ${m.message ?? 'the tag did not respond.'}`);
        break;
      }
      case 'error':
        if (c) {
          c.busy = false;
          c.status = m.message ?? 'Something went wrong.';
          c.statusKind = 'bad';
        }
        if (this.signalling?.state === 'sent') this.endSignal(m.message ?? 'The command could not be sent.');
        break;
      case 'closed':
        this.ctlSub?.unsubscribe();
        this.ctlSub = undefined;
        this.ctlSock = undefined;
        if (c?.busy) {
          c.busy = false;
          c.status = 'The connection closed. Try again.';
          c.statusKind = 'bad';
        }
        break;
    }
  }

  // ---- live follow

  /**
   * Location button in Locate asset: go to the asset's floor, select it and zoom in on it, then follow it live over the
   * Locating socket (/ws/locate): every reply gives the gateway now hearing its tag, and the red marker moves to that
   * gateway on the floor plan (and to its floor). Stop unsubscribes and closes the socket.
   */
  startLive(a: RtlAsset): void {
    this.locateOpen = false;
    this.stopLive();
    this.clearFilters();
    const floor = this.floorOfPlan(a.location?.floorPlanId);
    if (floor && floor !== this.mapFloorId) this.setFloor(floor);
    this.select(a.assetId);
    this.followId = a.assetId;
    this.followName = a.name;
    this.followState = 'connecting';
    this.followError = '';
    // Zoom in straight away on the asset's own marker; live replies then move it
    this.liveFocusKey = '';
    this.focusAsset(a.assetId);
    const tag = (a.tags[0] ?? a.tracker ?? '').trim();
    if (!tag) {
      this.followState = 'error';
      this.followError = `${a.name} has no tag linked (Tag Management), so it cannot be followed live.`;
      return;
    }
    const assetId = a.assetId;
    this.liveSub = this.loadGatewaySpots().subscribe(() => {
      if (this.followId !== assetId) return;
      this.liveSub = this.api.locate(tag).subscribe((m) => this.onLive(m, a, tag));
    });
  }

  /** Gateways plotted on every floor plan (loaded once). */
  private loadGatewaySpots(): Observable<void> {
    if (this.gatewaySpots.size) return of(undefined);
    const plans = [...this.plans.entries()];
    if (!plans.length) return of(undefined);
    return forkJoin(
      plans.map(([floorId, plan]) =>
        forkJoin({
          plots: this.floorApi.plots(plan.id).pipe(catchError(() => of([] as PlanPlot[]))),
          zones: this.floorApi.zones(plan.id).pipe(catchError(() => of([] as PlanZone[]))),
        }).pipe(map(({ plots, zones }) => ({ floorId, planId: plan.id, plots, zones })))
      )
    ).pipe(
      map((all) => {
        for (const { floorId, planId, plots, zones } of all) {
          const floorName = this.floors.find((f) => f.id === floorId)?.label.split(' > ').pop() ?? null;
          for (const p of plots) {
            if (p.kind !== 'device' || !p.itemId) continue;
            const zoneName = zones.find((z) => z.id === p.zoneId)?.name ?? null;
            this.gatewaySpots.set(p.itemId.toLowerCase(), { floorPlanId: planId, x: p.x, y: p.y, zoneName, floorName });
            if (p.code) this.gatewaySpots.set(p.code.toLowerCase(), { floorPlanId: planId, x: p.x, y: p.y, zoneName, floorName });
          }
        }
      })
    );
  }

  private onLive(m: LiveMessage, a: RtlAsset, tag: string): void {
    if (this.followId !== a.assetId) return;
    this.followState = m.state;
    if (m.state === 'error') {
      this.followError = m.message ?? 'Live location failed.';
      return;
    }
    const r: LocateReply | undefined = m.data;
    if (!r) return;
    this.followError = '';
    const spot = this.gatewaySpots.get(r.gatewayid?.toLowerCase() ?? '');
    const fresh = !!r.lastSeen && Date.now() - new Date(r.lastSeen).getTime() <= 60_000;
    const d: LiveSnapshot = {
      assetId: a.assetId,
      name: a.name,
      tagId: r.tagid || tag,
      state: fresh ? 'Live' : 'Stale',
      gatewayId: r.gatewayid,
      rssi: r.rssi,
      lastSeenAt: r.lastSeen,
      floorPlanId: spot?.floorPlanId ?? null,
      zoneName: spot?.zoneName ?? null,
      floorName: spot?.floorName ?? null,
      x: spot?.x ?? null,
      y: spot?.y ?? null,
      note: spot
        ? `Tag ${r.tagid} was last heard by gateway ${r.gatewayid} (BLE proximity: shown at that gateway).`
        : `Tag ${r.tagid} was last heard by gateway ${r.gatewayid}, which is not plotted on a floor plan (Maps & Floor Plans).`,
    };
    this.live = d;
    // The asset went to another floor: show that floor
    const floor = this.floorOfPlan(d.floorPlanId);
    if (floor && floor !== this.mapFloorId) {
      this.setFloor(floor);
      this.liveTrail = [];
    }
    if (d.x === null || d.y === null) {
      // Heard by a gateway that is not on a floor plan: keep the last known point, greyed out, instead of dropping it
      if (this.livePoint) this.livePoint = { ...this.livePoint, state: 'Last known' };
      return;
    }
    this.livePoint = { x: d.x, y: d.y, label: d.name, state: d.state, assetId: a.assetId };
    const last = this.liveTrail[this.liveTrail.length - 1];
    if (!last || Math.hypot(last.x - d.x, last.y - d.y) > 0.3) this.liveTrail = [...this.liveTrail, { x: d.x, y: d.y }].slice(-60);
    // Zoom to the asset's marker once per asset, floor and zone (it glides to the new zone when it moves)
    const key = `${d.assetId}:${d.floorPlanId ?? ''}:${d.zoneName ?? ''}`;
    if (this.liveFocusKey !== key) {
      const first = !this.liveFocusKey;
      this.liveFocusKey = key;
      if (!first) setTimeout(() => this.focusAsset(d.assetId), 400);
    }
  }

  /** Stop: closes the socket (the server stops streaming) and removes the live marker. */
  /** The map reports the live marker under the mouse (viewport px), or null when it leaves. */
  onLiveHover(p: { x: number; y: number } | null, card: HTMLElement): void {
    if (!p) {
      this.hideLivePanelSoon();
      return;
    }
    clearTimeout(this.liveHideTimer);
    const r = card.getBoundingClientRect();
    // keep the 380px-wide panel inside the card; it needs ~240px above the marker, else it opens below
    const half = Math.min(190, r.width / 2 - 8);
    const left = Math.min(Math.max(p.x - r.left, half + 8), r.width - half - 8);
    const top = p.y - r.top;
    this.liveAt = { left, top, below: top < 250 };
  }

  onLivePanelHover(on: boolean): void {
    this.livePanelHovered = on;
    if (on) clearTimeout(this.liveHideTimer);
    else this.hideLivePanelSoon();
  }

  /** A short delay, so the mouse can move from the marker into the panel (e.g. to press Stop). */
  private hideLivePanelSoon(): void {
    clearTimeout(this.liveHideTimer);
    this.liveHideTimer = setTimeout(() => {
      if (!this.livePanelHovered) this.liveAt = null;
    }, 250);
  }

  stopLive(): void {
    clearTimeout(this.liveHideTimer);
    this.liveAt = null;
    this.livePanelHovered = false;
    this.liveSub?.unsubscribe();
    this.liveSub = undefined;
    this.followId = this.followName = this.followError = '';
    this.followState = '';
    this.live = null;
    this.livePoint = null;
    this.liveTrail = [];
    this.mapFocus = null;
    this.liveFocusKey = '';
  }

  get liveAgo(): string {
    return this.live?.lastSeenAt ? this.agoText(this.live.lastSeenAt) : '—';
  }

  // ---- trail
  loadTrail(reset: boolean): void {
    const id = this.selectedId;
    if (!id) return;
    if (reset) this.trailLoading = true;
    this.trailSub?.unsubscribe();
    this.trailSub = this.api.trail(id, this.trailRange).subscribe({
      next: (t) => {
        if (id !== this.selectedId) return;
        this.trail = t;
        this.trailLoading = false;
      },
      error: () => (this.trailLoading = false),
    });
  }

  setTrailRange(r: TrailRange): void {
    this.trailRange = r;
    this.pickedSegment = null;
    this.loadTrail(true);
  }

  pickSegment(s: TrailSegment): void {
    this.pickedSegment = this.pickedSegment === s ? null : s;
  }

  /** Newest first for the timeline. */
  get trailSegments(): TrailSegment[] {
    return [...(this.trail?.segments ?? [])].reverse();
  }

  // ---- actions
  viewAsset(a: RtlAsset): void {
    void this.router.navigate(['/assets/overview'], { queryParams: { id: a.assetId, tag: a.assetTag ?? undefined } });
  }

  trackHistory(): void {
    this.setTrailRange('24h');
    document.querySelector('.trail-card')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  /** Opens Geofence & Alerts with a new rule for this asset's current zone. */
  createAlert(a: RtlAsset): void {
    const zone = a.location?.zoneId ? `zone:${a.location.zoneId}` : '';
    void this.router.navigate(['/tracking-iot/geofence-alerts'], { queryParams: { newRule: 1, zone: zone || undefined, asset: a.name } });
  }

  // ================================================================= events

  loadEvents(): void {
    const assetId = this.evOnlySelected ? this.selectedId : '';
    this.evLoading = !this.ev;
    this.evSub?.unsubscribe();
    this.evSub = this.api.events(this.evRange, this.site, this.evPage, this.evPageSize, assetId, this.evType).subscribe({
      next: (p) => {
        this.ev = p;
        this.evPage = p.page;
        this.evLoading = false;
      },
      error: () => (this.evLoading = false),
    });
  }

  setEvPage(p: number): void {
    const last = this.ev?.totalPages ?? 1;
    this.evPage = Math.min(Math.max(1, p), Math.max(1, last));
    this.loadEvents();
  }

  setEvFilter(): void {
    this.evPage = 1;
    this.loadEvents();
  }

  get pageNumbers(): (number | '…')[] {
    const total = this.ev?.totalPages ?? 1;
    const out: (number | '…')[] = [];
    for (let i = 1; i <= total; i++) {
      if (i === 1 || i === total || Math.abs(i - this.evPage) <= 1) out.push(i);
      else if (out[out.length - 1] !== '…') out.push('…');
    }
    return out;
  }

  get evRangeText(): string {
    const p = this.ev;
    if (!p || !p.total) return '0 events';
    return `${(p.page - 1) * p.pageSize + 1}–${Math.min(p.total, p.page * p.pageSize)} of ${p.total.toLocaleString()} events`;
  }

  /** Exports the Assets table of the page (current site / filters). */
  exportRequest = (): ExportRequest => ({
    title: 'Real-Time Location', fileBase: 'real-time-location',
    columns: [
      { label: 'Asset ID', key: 'assetId' }, { label: 'Asset', key: 'name' }, { label: 'Type', value: (a: any) => a.assetType ?? '' },
      { label: 'Zone', value: (a: any) => a.location?.zoneName ?? '' }, { label: 'Floor', value: (a: any) => a.location?.floorName ?? '' }, { label: 'Gateway', value: (a: any) => a.location?.gatewayId ?? '' },
      { label: 'Movement', key: 'movement' }, { label: 'Freshness', key: 'freshness' }, { label: 'Last valid location', value: (a: any) => this.stamp(a.lastValidLocationAt) },
      { label: 'Source', key: 'locationSource' }, { label: 'Accuracy', key: 'accuracy' }, { label: 'Confidence', key: 'confidence' }, { label: 'Tracker', value: (a: any) => a.tags.join(', ') },
      { label: 'Registered location', value: (a: any) => a.expected?.zoneName ?? a.expected?.floorName ?? '' }, { label: 'Comparison', key: 'comparisonStatus' },
    ],
    filters: { Site: this.sites?.find((s: any) => s.id === this.site)?.name || this.site },
    rows: () => this.filtered,
  });

  // ================================================================= formatting

  stamp(iso: string | null | undefined): string {
    if (!iso) return '—';
    const d = new Date(iso);
    return `${d.toLocaleDateString([], { day: '2-digit', month: 'short' })} ${d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' })}`;
  }

  hm(iso: string): string {
    return new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  }

  agoText(v: string | null | undefined): string {
    if (!v) return 'never';
    const s = Math.max(0, Math.round((this.now.getTime() - new Date(v).getTime()) / 1000));
    return s < 60 ? `${s}s ago` : s < 3600 ? `${Math.floor(s / 60)} min ago` : s < 86400 ? `${Math.floor(s / 3600)} h ago` : `${Math.floor(s / 86400)} d ago`;
  }

  duration(min: number): string {
    return min < 1 ? '<1 min' : min < 60 ? `${Math.round(min)} min` : `${Math.floor(min / 60)} h ${Math.round(min % 60)} min`;
  }

  moveClass(m: string): string {
    return m === 'Moving' ? 'mv--moving' : m === 'Stationary' ? 'mv--still' : 'mv--unknown';
  }

  freshClass(f: string): string {
    return f === 'Live' ? 'st--online' : f === 'Stale' ? 'st--warning' : 'st--offline';
  }

  confClass(c: string): string {
    return c === 'High' ? 'cf--high' : c === 'Medium' ? 'cf--med' : c === 'Low' ? 'cf--low' : 'cf--unk';
  }

  sevClass(s: string): string {
    return s === 'Critical' ? 'sev--critical' : s === 'Warning' ? 'sev--warning' : 'sev--info';
  }

  showToast(msg: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(msg);
  }
}

/** Locate asset › LED / buzzer form (limits as in the backend's LocateCommands.cs). */
interface SignalForm {
  asset: RtlAsset;
  tagId: string;
  mode: 'led' | 'buzzer' | 'both';
  gatewayId: string;
  rssi: number | null;
  led: { onMs: number; offMs: number; cycles: number; color: number; brightness: number };
  buzzer: { beepMs: number; pauseMs: number; cycles: number };
  errors: Record<string, string>;
  status: string;
  statusKind: 'ok' | 'bad' | 'wait' | '';
  busy: boolean;
}
