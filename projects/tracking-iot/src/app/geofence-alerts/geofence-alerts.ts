import { Component, HostListener, OnDestroy, ViewChild, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import * as XLSX from 'xlsx';
import {
  LucideAngularModule,
  LucideIconData,
  ArrowDown,
  ArrowUp,
  Bell,
  Box,
  Boxes,
  Building2,
  CalendarClock,
  Check,
  ChevronLeft,
  ChevronRight,
  Circle,
  Copy,
  Download,
  Ellipsis,
  Forklift,
  History,
  Layers,
  Locate,
  LogIn,
  LogOut,
  MapPin,
  Minus,
  Pencil,
  Pentagon,
  Plus,
  Power,
  Search,
  Settings,
  Shapes,
  ShieldAlert,
  ShoppingCart,
  Timer,
  Trash2,
  TriangleAlert,
  Truck,
  Wifi,
  Wrench,
  X,
} from 'lucide-angular';
import {
  ASSETS, ASSET_GROUPS, AlertEvent, AssetKind, BUILDINGS, CONDITIONS, EVENTS, EventStatus, EventType, GATEWAYS, MAP_H, MAP_W, PREV_MONITORED, PREV_OPEN,
  Pt, RULES, Rule, SCHEDULES, SEVERITIES, SITES, SITE_SLOTS, Severity, Slot, TEAMS, TREES, TRIGGERS, Trigger, UNITS_PER_100M, WORKFLOWS, ZONES, ZONE_COLORS,
  Zone, ZoneShape, ZoneType, assetGroup, startOfToday,
} from './geofence-data';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import type * as Leaflet from 'leaflet';
import { MapDrawTools } from '../shared/map-draw-tools/map-draw-tools';
import { GeofenceMap, MapAlert, MapMode } from './geofence-map';
import { LL, applySeedOutlines, areaM2, siteArea } from './geofence-geo';

type Tab = 'geofences' | 'rules' | 'alerts' | 'history';
type RuleForm = Omit<Rule, 'id' | 'name' | 'zoneId' | 'enabled'>;
interface RuleDialog extends RuleForm { id: string; name: string; zoneId: string; enabled: boolean }
interface ZoneForm { id: string; name: string; type: ZoneType; site: string; color: string; groups: string[]; schedule: string; monitorEntry: boolean; monitorExit: boolean; dwellMin: number; shape: ZoneShape; points: number; drawn?: LL[] }
interface Geo { z: Zone; circle: boolean; cx: number; cy: number; r: number; pts: string; verts: Pt[]; lx: number; ly: number; lw: number }
interface Marker { key: string; x: number; y: number; d: string; title: string; sub: string }
interface Tip { x: number; y: number; title: string; sub: string }
interface Confirm { title: string; message: string; label: string; run: () => void }

/** Converts lucide icon nodes into one SVG path so markers can be drawn inside the map SVG. */
function iconPath(data: LucideIconData): string {
  const n = (v: string | number | undefined) => Number(v ?? 0);
  return data
    .map(([tag, a]) => {
      if (tag === 'path') return String(a['d']);
      if (tag === 'circle' || tag === 'ellipse') {
        const rx = n(a['r'] ?? a['rx']);
        const ry = n(a['r'] ?? a['ry']);
        const cx = n(a['cx']);
        const cy = n(a['cy']);
        return `M${cx - rx} ${cy}a${rx} ${ry} 0 1 0 ${2 * rx} 0a${rx} ${ry} 0 1 0 ${-2 * rx} 0`;
      }
      if (tag === 'rect') return `M${n(a['x'])} ${n(a['y'])}h${n(a['width'])}v${n(a['height'])}h${-n(a['width'])}Z`;
      if (tag === 'line') return `M${n(a['x1'])} ${n(a['y1'])}L${n(a['x2'])} ${n(a['y2'])}`;
      if (tag === 'polyline' || tag === 'polygon') return `M${String(a['points'])}${tag === 'polygon' ? 'Z' : ''}`;
      return '';
    })
    .join(' ');
}

const KIND_PATH: Record<AssetKind, string> = {
  Forklift: iconPath(Forklift),
  'Pallet Jack': iconPath(Forklift),
  Truck: iconPath(Truck),
  'Tool Cart': iconPath(ShoppingCart),
  'Mobile Tool': iconPath(Wrench),
};

const DEFAULT_RULE: RuleForm = {
  trigger: 'enter-exit', dwellMin: 5, severity: 'High', group: 'Forklifts', condition: 'During all hours',
  createAlert: true, notify: true, team: 'Security Team', workflow: true, workflowName: 'Restricted Zone Incident',
  inApp: true, email: true, push: false,
};

const LIST_PAGE = 6;
const HIST_PAGE = 10;

@Component({
  selector: 'app-geofence-alerts',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, LucideAngularModule, MapOpacity, GeofenceMap, MapDrawTools, FloorPlanMap, ExportMenu, MapControls],
  templateUrl: './geofence-alerts.html',
  styleUrls: ['./geofence-alerts.css', './geofence-alerts-sections.css'],
})
export class GeofenceAlerts implements OnDestroy {
  readonly icons = { ArrowDown, ArrowUp, Bell, Box, Boxes, Building2, CalendarClock, Check, ChevronLeft, ChevronRight, Circle, Copy, Download, Ellipsis, History, Layers, Locate, LogIn, LogOut, MapPin, Minus, Pencil, Pentagon, Plus, Power, Search, Settings, Shapes, ShieldAlert, Timer, Trash2, TriangleAlert, Wifi, X };
  readonly sites = SITES;
  readonly groups = ASSET_GROUPS;
  readonly schedules = SCHEDULES;
  readonly teams = TEAMS;
  readonly workflows = WORKFLOWS;
  readonly conditions = CONDITIONS;
  readonly customSchedule = CUSTOM_SCHEDULE;
  readonly weekdays = WEEKDAYS;
  readonly severities = SEVERITIES;
  readonly ruleStatuses = RULE_STATUSES;
  readonly triggers = TRIGGERS;
  readonly colors = ZONE_COLORS;
  readonly zoneTypes: ZoneType[] = ['Allowed', 'Warning', 'Restricted'];
  readonly eventTypes: EventType[] = ['Entered', 'Exited', 'Dwell Exceeded'];
  readonly eventStatuses: EventStatus[] = ['Unacknowledged', 'Acknowledged', 'Assigned', 'Resolved'];
  readonly kindPaths = KIND_PATH;

  zones: Zone[] = ZONES;
  rules: Rule[] = RULES;
  events: AlertEvent[] = EVENTS;

  tab: Tab = 'geofences';
  selectedId = ZONES[0].id;
  menuOpen = '';
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;
  private seq = 100;

  // map
  satellite = false;
  drawMap: Leaflet.Map | null = null;
  showAssets = true;
  showGateways = true;
  showLabels = true;
  /** Full screen: the legend strip becomes a collapsed "Legend" button so it does not cover the plan. */
  fullscreen = false;
  legendOpen = false;
  @HostListener('document:fullscreenchange')
  onFullscreenChange(): void {
    this.fullscreen = !!document.fullscreenElement;
    if (!this.fullscreen) this.legendOpen = false;
  }
  layersOpen = false;
  @ViewChild(GeofenceMap) gmap?: GeofenceMap;
  mapMode: MapMode = 'view';
  editId = '';
  drawCount = 0;
  zoomInfo = { zoom: 16, min: 13, max: 20 };
  /** Site shown while drawing a zone for another site. */
  private drawSite = '';
  /** Zone form waiting for a shape drawn on the map. */
  private pendingForm: ZoneForm | null = null;
  private editDraft: LL[] | null = null;

  // list / filters
  listSearch = '';
  listSite = '';
  listKind: '' | 'Indoor' | 'Outdoor' = '';
  listPage = 0;
  ruleZone = '';
  ruleSearch = '';
  hDate: 'today' | 'yesterday' | '7d' | 'all' = 'all';
  hZone = '';
  hType = '';
  hStatus = '';
  hSeverity = '';
  hSearch = '';
  hPage = 1;
  hRows: AlertEvent[] = [];
  hTotal = 0;
  hPages = 1;
  hTypes: string[] = [];
  hLoading = false;
  private hSub?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;
  // zone movement events (location events, not alerts)
  mRange: '24h' | '7d' = '24h';
  mType = '';
  mPage = 1;
  mRows: RtlEvent[] = [];
  mTotal = 0;
  mPages = 1;
  mTypes: string[] = [];

  // forms & dialogs
  builder: RuleForm & { name: string } = { ...DEFAULT_RULE, name: '' };
  zoneForm: ZoneForm | null = null;
  ruleDialog: RuleDialog | null = null;
  assignOf: { ev: AlertEvent; owner: string } | null = null;
  confirmBox: Confirm | null = null;
  statusDialog: StatusDialog | null = null;
  detail: AlertEvent | null = null;
  formError = '';

  /** Site chosen in the header: geofences, their rules and alert events, KPIs, map and export show only that site. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: alert events (KPIs, map alerts, recent list, history, export) are limited to it. */
  private readonly dateScope = inject(DateScopeService);

  get scopedZones(): Zone[] {
    return this.siteScope.filter(this.zones, (z) => z.site);
  }

  /** A zone in the header's site; events / rules of a deleted zone (no site known) stay visible. */
  private zoneInScope(id: string): boolean {
    const z = this.zoneById(id);
    return !z || this.siteScope.matches(z.site);
  }

  get scopedRules(): Rule[] {
    return this.siteScope.isAll() ? this.rules : this.rules.filter((r) => this.zoneInScope(r.zoneId));
  }

  private get siteEvents(): AlertEvent[] {
    return this.siteScope.isAll() ? this.events : this.events.filter((e) => this.zoneInScope(e.zoneId));
  }

  /** Events at the header's site that happened in the header's date range. */
  private get scopedEvents(): AlertEvent[] {
    return this.dateScope.isAll() ? this.siteEvents : this.siteEvents.filter((e) => this.dateScope.matches(e.ts));
  }

  constructor() {
    applySeedOutlines(this.zones);
    // Header site or date range changed: first page, drop geofence filters and a selection outside the site
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.listPage = this.hPage = 0;
        if (this.ruleZone && !this.zoneInScope(this.ruleZone)) this.ruleZone = '';
        if (this.hZone && !this.zoneInScope(this.hZone)) this.hZone = '';
        if (this.mapMode === 'view' && !this.scopedZones.some((z) => z.id === this.selectedId)) this.selectedId = this.scopedZones[0]?.id ?? '';
      });
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== KPIs =====
  get kpi() {
    const active = this.scopedZones.filter((z) => z.status === 'Active');
    const activePrev = active.filter((z) => z.createdDaysAgo >= 30).length;
    const monitored = new Set(active.flatMap((z) => z.assetIds)).size;
    const t0 = startOfToday().getTime();
    const y0 = t0 - 86400000;
    const events = this.scopedEvents;
    const today = events.filter((e) => e.ts.getTime() >= t0).length;
    // yesterday is only the baseline of the change, so it ignores the header date range
    const yesterday = this.siteEvents.filter((e) => e.ts.getTime() >= y0 && e.ts.getTime() < t0).length;
    const open = events.filter((e) => e.status === 'Unacknowledged').length;
    return {
      active: active.length,
      activeDelta: active.length - activePrev,
      monitored,
      monitoredDelta: monitored - PREV_MONITORED,
      today,
      todayPct: yesterday ? Math.round(((today - yesterday) / yesterday) * 100) : 0,
      open,
      openDelta: open - PREV_OPEN,
    };
  }

  signed(n: number, suffix = ''): string {
    return `${n > 0 ? '+' : n < 0 ? '−' : '±'}${Math.abs(n)}${suffix}`;
  }

  // ===== selection =====
  targetById(id: string): GeofenceTarget | undefined {
    return this.targets.find((t) => t.id === id);
  }

  /** The selected list row (indoor zone or outdoor geofence). */
  get selectedTarget(): GeofenceTarget | undefined {
    return this.targetById(this.selectedId);
  }

  /** The selected outdoor geofence (null when an indoor zone is selected). */
  get selected(): Zone | null {
    return this.zones.find((z) => z.id === this.selectedId) ?? this.scopedZones[0] ?? null;
  }

  get selectedName(): string {
    return this.selected?.name ?? this.selectedTarget?.name ?? '';
  }

  selectZone(z: Zone, recenter = false): void {
    if (this.mapMode !== 'view') return;
    this.selectedId = z.id;
    if (recenter) setTimeout(() => this.locate(), 50);
  }

  selectZoneById(id: string): void {
    const z = this.zoneById(id);
    if (z) this.selectZone(z);
  }

  /** List row → the zone on its map: an outdoor geofence on the site map, an indoor zone on its floor plan. */
  selectTarget(t: GeofenceTarget, show = false): void {
    if (this.mapMode !== 'view') return;
    if (t.kind === 'Outdoor') {
      const z = this.zoneById(t.id);
      if (z) this.selectZone(z, show);
      return;
    }
    this.selectedId = t.id;
    if (!show && !this.floorId) return;
    const floor = [...this.floorPlans.entries()].find(([, p]) => p.id === t.floorPlanId)?.[0];
    if (!floor) { if (show) this.showToast('This zone\'s floor plan is not available.'); return; }
    const code = (t.code ?? '').trim().toUpperCase();
    if (floor !== this.floorId) {
      this.pendingZoneCode = code;
      this.selectFloor(floor);
    } else {
      this.pendingZoneCode = code;
      this.applyPendingZone();
    }
  }

  zoneById(id: string): Zone | undefined {
    return this.zones.find((z) => z.id === id);
  }

  zoneColor(id: string): string {
    return this.zoneById(id)?.color ?? (id.startsWith(MAP_ZONE_PREFIX) ? '#7c3aed' : '#9ca3af');
  }

  ruleCount(id: string): number {
    return this.rules.filter((r) => r.zoneId === id).length;
  }

  /** Dwell thresholds come from the zone's rules (different groups can have different limits). */
  dwellRules(id: string): Rule[] {
    return this.rules.filter((r) => r.zoneId === id && r.trigger === 'dwell');
  }

  shapeLabel(z: Zone): string {
    return z.shape === 'Circle' ? 'Circle' : `Polygon (${z.points} points)`;
  }

  lastEvent(z: Zone): Date | null {
    const e = this.events.find((x) => x.zoneId === z.id);
    return e ? e.ts : null;
  }

  targetArea(t: GeofenceTarget): string {
    const z = t.kind === 'Outdoor' ? this.zoneById(t.id) : undefined;
    if (z) return this.zoneArea(z);
    return t.areaM2 ? this.fmtArea(t.areaM2) : '';
  }

  /** Building · floor for indoor zones, the site for outdoor geofences. */
  targetPlace(t: GeofenceTarget): string {
    return t.kind === 'Indoor' ? [t.buildingName, t.floorName].filter(Boolean).join(' · ') || t.locationPath || '—' : '—';
  }

  shortId(id: string): string {
    return id.startsWith(MAP_ZONE_PREFIX) ? 'Z-' + id.slice(MAP_ZONE_PREFIX.length, MAP_ZONE_PREFIX.length + 6).toUpperCase() : 'G-' + id.slice(-6).toUpperCase();
  }

  fmtWhen(d: Date | string | null | undefined): string {
    if (!d) return '—';
    const t = typeof d === 'string' ? new Date(d) : d;
    const t0 = startOfToday().getTime();
    const hm = `${String(t.getHours()).padStart(2, '0')}:${String(t.getMinutes()).padStart(2, '0')}`;
    if (t.getTime() >= t0) return hm;
    if (t.getTime() >= t0 - 86400000) return `Yesterday ${hm}`;
    return `${t.getDate()} ${t.toLocaleString('en-US', { month: 'short' })} ${hm}`;
  }

  fmtStamp(d: Date | string): string {
    const t = typeof d === 'string' ? new Date(d) : d;
    return `${t.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })} ${String(t.getHours()).padStart(2, '0')}:${String(t.getMinutes()).padStart(2, '0')}:${String(t.getSeconds()).padStart(2, '0')}`;
  }

  fmtDuration(sec: number | null | undefined): string {
    if (sec === null || sec === undefined) return '—';
    if (sec < 60) return `${sec}s`;
    const m = Math.round(sec / 60);
    return m < 60 ? `${m} min` : `${Math.floor(m / 60)} h ${m % 60} min`;
  }

  typeClass(t: string | null): string {
    return 'zt--' + (t ?? 'none').toLowerCase().replace(/[^a-z]+/g, '-');
  }

  evClass(t: EventType): string {
    return t === 'Entered' ? 'ev--in' : t === 'Exited' ? 'ev--out' : 'ev--dwell';
  }

  stClass(s: EventStatus): string {
    return 'est--' + s.toLowerCase();
  }

  sevClass(s: string): string {
    return 'sev--' + (s || 'none').toLowerCase();
  }

  ruleStClass(s: RuleStatus): string {
    return 'rst--' + s.toLowerCase();
  }

  triggerLabel(t: Trigger, dwell = 0): string {
    if (t === 'dwell') return `Dwells longer than ${dwell} min`;
    return (TRIGGERS.find((x) => x.value === t)?.label ?? '').replace('When asset ', '').replace(/^./, (c) => c.toUpperCase());
  }

  actionsSummary(r: RuleForm): string {
    const out: string[] = [];
    if (r.createAlert) out.push('Create alert');
    if (r.notify) out.push(`Notify ${r.team}`);
    if (r.workflow) out.push(`Workflow: ${r.workflowName}`);
    return out.join(' · ') || 'No actions';
  }

  channels(r: RuleForm): string {
    return [r.inApp ? 'In-app' : '', r.email ? 'Email' : '', r.push ? 'Push' : ''].filter(Boolean).join(', ') || '—';
  }

  // ===== map =====
  get mapSite(): string {
    return this.drawSite || (this.selected ? this.selected.site : SITES[0]);
  }

  set mapSite(site: string) {
    const first = this.scopedZones.find((z) => z.site === site);
    if (first) this.selectZone(first);
  }

  get mapArea(): string {
    return siteArea(this.mapSite);
  }

  /** Signature of everything the map draws; the map only redraws when it changes. */
  get mapRev(): string {
    const zs = this.scopedZones.filter((z) => z.site === this.mapSite).map((z) => [z.id, z.name, z.type, z.color, z.status, z.shape, z.points, z.geoRev ?? 0, z.assetIds.length].join(':'));
    return zs.join('|') + '#' + this.mapAlerts.map((a) => a.key).join(',');
  }

  private alertCache: { sig: string; list: MapAlert[] } = { sig: '', list: [] };

  /** Newest new (unacknowledged) alert per outdoor geofence. */
  get mapAlerts(): MapAlert[] {
    const open = this.scopedEvents.filter((e) => e.status === 'Unacknowledged');
    const sig = open.map((e) => e.id).join(',');
    if (sig !== this.alertCache.sig) {
      const seen = new Set<string>();
      const list: MapAlert[] = [];
      for (const e of [...open].sort((a, b) => b.ts.getTime() - a.ts.getTime())) {
        if (seen.has(e.zoneId)) continue;
        seen.add(e.zoneId);
        list.push({ key: e.id, zoneId: e.zoneId, assetCode: e.assetCode, title: `${e.type}: ${e.assetCode}`, sub: `${e.zoneName} · ${this.fmtWhen(e.ts)} · Unacknowledged` });
      }
      this.alertCache = { sig, list };
    }
    return this.alertCache.list;
  }

  zoomIn(): void {
    this.gmap?.zoomIn();
  }

  zoomOut(): void {
    this.gmap?.zoomOut();
  }

  locate(): void {
    this.gmap?.locate();
  }

  resetView(): void {
    this.gmap?.resetView();
  }

  onAlertClick(): void {
    this.openHistory('7d', 'Open');
  }

  // ----- draw a new / replacement outline -----
  startDraw(): void {
    const f = this.zoneForm;
    if (!f) return;
    this.pendingForm = f;
    this.zoneForm = null;
    this.drawSite = f.site;
    this.drawCount = 0;
    if (this.floorId) this.selectFloor('');
    this.mapMode = 'draw';
    this.tab = 'geofences';
  }

  onDrawDone(pts: LL[]): void {
    const f = this.pendingForm;
    this.mapMode = 'view';
    this.drawSite = '';
    this.pendingForm = null;
    if (!f) return;
    f.drawn = pts;
    f.shape = 'Polygon';
    f.points = pts.length;
    this.zoneForm = f;
    this.showToast(`Outline drawn: ${pts.length} points, about ${this.fmtArea(areaM2(pts))}.`);
  }

  finishDraw(): void {
    this.gmap?.finishDraw();
  }

  undoPoint(): void {
    this.gmap?.undoPoint();
  }

  cancelDraw(): void {
    this.mapMode = 'view';
    this.drawSite = '';
    this.zoneForm = this.pendingForm;
    this.pendingForm = null;
  }

  // ----- drag the corners of an existing zone -----
  canEditShape(z: Zone | null): boolean {
    return !!z && z.shape === 'Polygon';
  }

  startEditShape(z: Zone): void {
    this.menuOpen = '';
    if (!this.canEditShape(z)) return;
    if (this.floorId) this.selectFloor('');
    this.selectedId = z.id;
    this.editId = z.id;
    this.editDraft = null;
    this.mapMode = 'edit';
    setTimeout(() => this.locate(), 80);
  }

  onEditChange(pts: LL[]): void {
    this.editDraft = pts;
  }

  saveShape(): void {
    const z = this.zoneById(this.editId);
    const pts = this.editDraft;
    this.mapMode = 'view';
    this.editId = '';
    this.editDraft = null;
    if (!z || !pts) return;
    z.latlngs = pts;
    z.points = pts.length;
    z.poly = undefined;
    z.slot = undefined;
    z.geoRev = (z.geoRev ?? 0) + 1;
    this.showToast(`“${z.name}” outline saved: ${pts.length} points, about ${this.fmtArea(areaM2(pts))}.`);
  }

  cancelShape(): void {
    this.mapMode = 'view';
    this.editId = '';
    this.editDraft = null;
  }

  /** m² below one hectare, hectares above (computed from the saved geometry, never typed in). */
  fmtArea(m2: number): string {
    return m2 >= 10000 ? `${(m2 / 10000).toFixed(2)} ha` : `${Math.round(m2).toLocaleString()} m²`;
  }

  drawnArea(f: ZoneForm): number {
    return f.drawn ? areaM2(f.drawn) : 0;
  }

  zoneArea(z: Zone): string {
    return z.latlngs?.length ? this.fmtArea(areaM2(z.latlngs)) : '';
  }

  // ===== geofence list (indoor + outdoor) =====
  get listFiltered(): GeofenceTarget[] {
    const q = this.listSearch.trim().toLowerCase();
    return this.scopedZones.filter((z) => (!this.listSite || z.site === this.listSite) && (!q || `${z.name} ${z.type} ${z.site}`.toLowerCase().includes(q)));
  }

  get listPages(): number {
    return Math.max(1, Math.ceil(this.listFiltered.length / LIST_PAGE));
  }

  get listPageNo(): number {
    return Math.min(this.listPage, this.listPages - 1);
  }

  get listRows(): GeofenceTarget[] {
    const p = this.listPageNo;
    return this.listFiltered.slice(p * LIST_PAGE, p * LIST_PAGE + LIST_PAGE);
  }

  get listRange(): string {
    const n = this.listFiltered.length;
    if (!n) return '0 of 0';
    const p = this.listPageNo;
    return `${p * LIST_PAGE + 1}–${Math.min(n, p * LIST_PAGE + LIST_PAGE)} of ${n}`;
  }

  pageList(d: number): void {
    this.listPage = Math.min(Math.max(this.listPageNo + d, 0), this.listPages - 1);
  }

  showRules(id: string): void {
    this.ruleZone = id;
    this.ruleSearch = '';
    this.tab = 'rules';
  }

  showAlerts(id: string): void {
    this.hZone = id;
    this.openHistory('30d', 'Unresolved', true);
  }

  // ===== zone actions =====
  openZone(z?: Zone): void {
    this.menuOpen = '';
    this.formError = '';
    this.zoneForm = z
      ? { id: z.id, name: z.name, type: z.type, site: z.site, color: z.color, groups: [...z.groups], schedule: z.schedule, monitorEntry: z.monitorEntry, monitorExit: z.monitorExit, dwellMin: z.dwellMin, shape: z.shape, points: z.points }
      : { id: '', name: '', type: 'Allowed', site: this.mapSite, color: ZONE_COLORS[0], groups: ['Forklifts'], schedule: SCHEDULES[0], monitorEntry: true, monitorExit: true, dwellMin: 10, shape: 'Polygon', points: 4 };
  }

  get editingDrawn(): boolean {
    const f = this.zoneForm;
    if (!f || !f.id) return false;
    const z = this.zoneById(f.id);
    return !!z && (!!z.poly || !!z.latlngs) && f.shape === 'Polygon' && f.site === z.site;
  }

  toggleFormGroup(g: string): void {
    const f = this.zoneForm;
    if (!f) return;
    f.groups = f.groups.includes(g) ? f.groups.filter((x) => x !== g) : [...f.groups, g];
  }

  setFormType(t: ZoneType): void {
    if (!this.zoneForm) return;
    this.zoneForm.type = t;
    if (!this.zoneForm.id) this.zoneForm.color = t === 'Restricted' ? '#dc2626' : t === 'Warning' ? '#eab308' : '#2563eb';
  }

  private fleetFor(site: string, groups: string[]): string[] {
    return ASSETS.filter((a) => a.site === site && (groups.includes('All assets') || groups.includes(assetGroup(a.kind)))).map((a) => a.id);
  }

  get formAssetCount(): number {
    const f = this.zoneForm;
    return f ? this.fleetFor(f.site, f.groups).length : 0;
  }

  private freeSlot(site: string, exceptId = ''): Slot {
    const used = this.zones.filter((z) => z.site === site && z.id !== exceptId && z.slot).map((z) => z.slot);
    const free = (SITE_SLOTS[site] ?? []).find((s) => !used.includes(s));
    if (free) return free;
    const k = used.length % 6;
    return { x: 300 + k * 26, y: 250 + k * 18, w: 150, h: 96 };
  }

  saveZone(): void {
    const f = this.zoneForm;
    if (!f) return;
    const name = f.name.trim();
    if (!name) { this.formError = 'Enter a zone name.'; return; }
    if (this.zones.some((z) => z.id !== f.id && z.site === f.site && z.name.toLowerCase() === name.toLowerCase())) { this.formError = `“${name}” already exists at ${f.site}.`; return; }
    if (!f.groups.length) { this.formError = 'Select at least one asset group.'; return; }
    const points = Math.min(12, Math.max(3, Math.round(f.points || 4)));
    const dwell = Math.max(1, Math.round(f.dwellMin || 1));
    const existing = f.id ? this.zoneById(f.id) : undefined;
    if (existing) {
      const groupsChanged = existing.site !== f.site || existing.groups.join() !== f.groups.join();
      const keepPoly = (!!existing.poly || !!existing.latlngs) && f.shape === 'Polygon' && f.site === existing.site;
      Object.assign(existing, { name, type: f.type, color: f.color, groups: f.groups, schedule: f.schedule, monitorEntry: f.monitorEntry, monitorExit: f.monitorExit, dwellMin: dwell, shape: f.shape });
      if (f.drawn) {
        existing.latlngs = f.drawn;
        existing.poly = undefined;
        existing.slot = undefined;
        existing.points = f.drawn.length;
      } else if (!keepPoly) {
        if (existing.poly || existing.latlngs || existing.site !== f.site) existing.slot = this.freeSlot(f.site, existing.id);
        existing.poly = undefined;
        existing.latlngs = undefined;
        existing.center = undefined;
        existing.radiusM = undefined;
        existing.points = points;
      }
      existing.geoRev = (existing.geoRev ?? 0) + 1;
      existing.site = f.site;
      if (groupsChanged) existing.assetIds = this.fleetFor(f.site, f.groups);
      this.showToast(`Geofence “${name}” updated.`);
    } else {
      const z: Zone = {
        id: `gz-${++this.seq}`, name, type: f.type, site: f.site, status: 'Active', shape: f.shape, points, color: f.color, groups: f.groups,
        schedule: f.schedule, monitorEntry: f.monitorEntry, monitorExit: f.monitorExit, dwellMin: dwell, assetIds: this.fleetFor(f.site, f.groups),
        createdDaysAgo: 0, slot: f.drawn ? undefined : this.freeSlot(f.site), latlngs: f.drawn,
      };
      if (f.drawn) z.points = f.drawn.length;
      this.zones.push(z);
      this.selectZone(z);
      this.listSite = '';
      this.listSearch = '';
      this.listPage = this.listPages - 1;
      this.showToast(`Geofence “${name}” created at ${f.site} with ${z.assetIds.length} monitored assets.`);
    }
    this.zoneForm = null;
  }

  /** Copies the zone (disabled) and its rules (as drafts), then opens the copy to rename and review before enabling. */
  duplicateZone(z: Zone): void {
    this.menuOpen = '';
    const copy: Zone = { ...z, id: `gz-${++this.seq}`, name: `${z.name} (copy)`, groups: [...z.groups], assetIds: [...z.assetIds], poly: undefined, latlngs: undefined, center: undefined, radiusM: undefined, slot: this.freeSlot(z.site), createdDaysAgo: 0, status: 'Active', geoRev: 0 };
    this.zones.push(copy);
    const copied = this.rules.filter((r) => r.zoneId === z.id).map((r) => ({ ...r, id: this.nextRuleId(), zoneId: copy.id }));
    this.rules.push(...copied);
    this.selectedId = copy.id;
    this.showToast(`Duplicated “${z.name}” with ${copied.length} rule${copied.length === 1 ? '' : 's'}.`);
  }

  /** Disabling asks why (recorded with who and when); history is kept, the zone's rules stop being evaluated. */
  toggleZone(z: Zone): void {
    this.menuOpen = '';
    z.status = z.status === 'Active' ? 'Disabled' : 'Active';
    this.showToast(`“${z.name}” ${z.status === 'Active' ? 'enabled — monitoring resumed' : 'disabled — no alerts will be raised'}.`);
  }

  deleteZone(z: Zone): void {
    this.menuOpen = '';
    const n = this.ruleCount(z);
    this.confirmBox = {
      title: 'Delete geofence',
      message: `Delete “${z.name}” (${z.site}) and its ${n} alert rule${n === 1 ? '' : 's'}? Past events are kept in the history.`,
      label: 'Delete',
      run: () => {
        this.zones = this.zones.filter((x) => x.id !== z.id);
        this.rules = this.rules.filter((r) => r.zoneId !== z.id);
        if (this.selectedId === z.id) this.selectedId = this.scopedZones[0] ? this.scopedZones[0].id : '';
        if (this.ruleZone === z.id) this.ruleZone = '';
        this.showToast(`Geofence “${z.name}” deleted.`);
      },
    };
  }

  toggleMonitor(z: Zone, which: 'entry' | 'exit'): void {
    if (which === 'entry') z.monitorEntry = !z.monitorEntry;
    else z.monitorExit = !z.monitorExit;
    const on = which === 'entry' ? z.monitorEntry : z.monitorExit;
    this.showToast(`Asset ${which} monitoring ${on ? 'enabled' : 'disabled'} for “${z.name}”.`);
  }

  // ===== rules =====
  private nextRuleId(): string {
    const max = this.rules.reduce((m, r) => Math.max(m, Number(r.id.slice(3)) || 0), 0);
    return `AR-${String(max + 1).padStart(3, '0')}`;
  }

  private autoName(f: RuleForm): string {
    if (f.trigger === 'dwell') return `${f.group} dwell over ${f.dwellMin} min`;
    const verb = f.trigger === 'enter' ? 'entry' : f.trigger === 'exit' ? 'exit' : 'entry / exit';
    return `${f.group} ${verb}${f.condition === 'During all hours' ? '' : ' — ' + f.condition.toLowerCase()}`;
  }

  saveBuilder(): void {
    const z = this.selected;
    if (!z) return;
    if (!this.builder.createAlert && !this.builder.notify && !this.builder.workflow) { this.showToast('Choose at least one action for the rule.'); return; }
    const rule: Rule = { ...this.builder, id: this.nextRuleId(), name: this.autoName(this.builder), zoneId: z.id, enabled: true };
    this.rules.push(rule);
    this.showToast(`Rule ${rule.id} “${rule.name}” saved to ${z.name} (${this.ruleCount(z)} rules).`);
  }

  resetBuilder(): void {
    this.builder = { ...DEFAULT_RULE, name: '', scheduleDays: [...DEFAULT_RULE.scheduleDays] };
  }

  get rulesFiltered(): Rule[] {
    const q = this.ruleSearch.trim().toLowerCase();
    return this.scopedRules.filter((r) => (!this.ruleZone || r.zoneId === this.ruleZone) && (!q || `${r.id} ${r.name} ${this.zoneName(r.zoneId)} ${r.group}`.toLowerCase().includes(q)));
  }

  get enabledRules(): number {
    return this.scopedRules.filter((r) => r.enabled).length;
  }

  zoneName(id: string): string {
    return this.zoneById(id)?.name ?? this.targetById(id)?.name ?? this.mapZoneRuleTargets.find((t) => t.id === id)?.label ?? this.rules.find((r) => r.zoneId === id)?.zoneLabel ?? '—';
  }

  /** Rule targets for the dropdowns: indoor zones and outdoor geofences. */
  get indoorTargets(): GeofenceTarget[] {
    return this.targets.filter((t) => t.kind === 'Indoor');
  }

  openRule(r?: Rule, zoneId?: string): void {
    this.configureMode = false;
    this.menuOpen = '';
    this.formError = '';
    const zoneId = r ? r.zoneId : this.ruleZone || this.selectedId;
    this.ruleDialog = r ? { ...r } : { ...DEFAULT_RULE, id: '', name: '', zoneId, enabled: true };
  }

  saveRuleDialog(): void {
    const d = this.ruleDialog;
    if (!d) return;
    if (!d.zoneId) { this.formError = 'Choose a geofence.'; return; }
    if (!d.createAlert && !d.notify && !d.workflow) { this.formError = 'Choose at least one action.'; return; }
    const name = d.name.trim() || this.autoName(d);
    if (d.id) {
      const r = this.rules.find((x) => x.id === d.id);
      if (r) Object.assign(r, { ...d, name });
      this.showToast(`Rule ${d.id} updated.`);
    } else {
      const r: Rule = { ...d, id: this.nextRuleId(), name };
      this.rules.push(r);
      this.showToast(`Rule ${r.id} “${name}” added to ${this.zoneName(r.zoneId)}.`);
    }
    this.ruleDialog = null;
  }

  toggleRule(r: Rule): void {
    r.enabled = !r.enabled;
    this.showToast(`Rule ${r.id} ${r.enabled ? 'enabled' : 'paused'}.`);
  }

  deleteRule(r: Rule): void {
    this.confirmBox = {
      title: 'Delete alert rule',
      message: `Delete rule ${r.id} “${r.name}” on ${this.zoneName(r.zoneId)}?`,
      label: 'Delete',
      run: () => {
        this.rules = this.rules.filter((x) => x.id !== r.id);
        this.showToast(`Rule ${r.id} deleted.`);
      },
    };
  }

  // ===== events =====
  get recentEvents(): AlertEvent[] {
    return this.scopedEvents.slice(0, 5);
  }

  /** "AST-1, AST-2" ↔ assetIds. */
  assetsText(f: RuleForm): string {
    return f.assetIds.join(', ');
  }

  setAssetsText(f: RuleForm, text: string): void {
    f.assetIds = text.split(/[,\n]/).map((s) => s.trim()).filter(Boolean);
  }

  // ===== event history (alerts, server paged) =====
  private historyQuery(page: number, pageSize: number): GeofenceEventQuery {
    const t0 = startOfToday().getTime();
    const from = this.hDate === 'today' ? t0 : this.hDate === 'yesterday' ? t0 - 86400000 : this.hDate === '7d' ? t0 - 6 * 86400000 : 0;
    const to = this.hDate === 'yesterday' ? t0 : Infinity;
    const q = this.hSearch.trim().toLowerCase();
    return this.scopedEvents.filter((e) => {
      const t = e.ts.getTime();
      return t >= from && t < to && (!this.hZone || e.zoneId === this.hZone) && (!this.hType || e.type === this.hType) && (!this.hStatus || e.status === this.hStatus) && (!q || `${e.id} ${e.assetCode} ${e.assetKind} ${e.zoneName} ${e.owner}`.toLowerCase().includes(q));
    });
  }

  /** Filter changed: back to page 1 (search waits for typing to pause). */
  hFilter(debounce = false): void {
    this.hPage = 1;
    clearTimeout(this.searchTimer);
    if (debounce) this.searchTimer = setTimeout(() => this.loadHistory(), 350);
    else this.loadHistory();
  }

  pageHist(d: number): void {
    const next = Math.min(Math.max(this.hPage + d, 1), this.hPages);
    if (next === this.hPage) return;
    this.hPage = next;
    this.loadHistory();
  }

  get hRange(): string {
    if (!this.hTotal) return '0 of 0';
    return `${(this.hPage - 1) * HIST_PAGE + 1}–${Math.min(this.hTotal, this.hPage * HIST_PAGE)} of ${this.hTotal}`;
  }

  get newInView(): AlertEvent[] {
    return this.hRows.filter((e) => e.status === 'New');
  }

  openHistory(date: 'today' | '7d' | '30d', status = '', keepZone = false): void {
    this.hDate = date;
    this.hStatus = status;
    if (!keepZone) this.hZone = '';
    this.hType = '';
    this.hSeverity = '';
    this.hSearch = '';
    this.histMode = 'alerts';
    this.tab = 'history';
    this.hFilter();
  }

  clearHistoryFilters(): void {
    this.openHistory('7d');
  }

  acknowledge(e: AlertEvent): void {
    this.menuOpen = '';
    e.status = 'Acknowledged';
    this.showToast(`${e.assetCode} alert at ${e.zoneName} acknowledged.`);
  }

  acknowledgeAll(): void {
    const open = this.historyRows.filter((e) => e.status === 'Unacknowledged');
    open.forEach((e) => (e.status = 'Acknowledged'));
    this.showToast(`${open.length} alert${open.length === 1 ? '' : 's'} acknowledged.`);
  }

  openAssign(e: AlertEvent): void {
    this.menuOpen = '';
    this.assignOf = { ev: e, owner: e.owner };
  }

  saveAssign(): void {
    const a = this.assignOf;
    if (!a) return;
    a.ev.owner = a.owner;
    a.ev.status = 'Assigned';
    this.showToast(`${a.ev.assetCode} alert assigned to ${a.owner}.`);
    this.assignOf = null;
  }

  resolve(e: AlertEvent): void {
    this.menuOpen = '';
    e.status = 'Resolved';
    this.showToast(`${e.assetCode} alert at ${e.zoneName} resolved.`);
  }

  reopen(e: AlertEvent): void {
    this.menuOpen = '';
    e.status = 'Unacknowledged';
    this.showToast(`${e.assetCode} alert reopened.`);
  }

  viewZone(e: AlertEvent): void {
    this.menuOpen = '';
    const z = this.zoneById(e.zoneId);
    if (!z) { this.showToast(`“${e.zoneName}” no longer exists.`); return; }
    this.tab = 'geofences';
    this.selectTarget(t, true);
  }

  exportHistory(): void {
    const rows = this.historyRows.map((e) => ({
      'Event ID': e.id, Timestamp: e.ts.toLocaleString('en-GB'), Asset: e.assetCode, 'Asset Type': e.assetKind, Geofence: e.zoneName,
      Site: this.zoneById(e.zoneId)?.site ?? '', Event: e.type, 'Duration (min)': e.durationMin ?? '', Owner: e.owner, Status: e.status,
    }));
    const book = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(rows), 'Events');
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(this.scopedZones.map((z) => ({ Geofence: z.name, Type: z.type, Site: z.site, Status: z.status, 'Monitored Assets': z.assetIds.length, Rules: this.ruleCount(z) }))), 'Geofences');
    XLSX.writeFile(book, `Geofence_Events_${new Date().toISOString().slice(0, 10)}.xlsx`);
    this.showToast(`Exported ${rows.length} events to Excel.`);
  }

  isOpen(e: AlertEvent): boolean {
    return OPEN_STATUSES.includes(e.status);
  }

  /** Every page of the current event-history filter. */
  exportRequest = (): ExportRequest => ({
    title: 'Geofence Alert Events', fileBase: 'geofence-alert-events',
    columns: [
      { label: 'Alert ID', key: 'id' }, { label: 'Timestamp', value: (e: any) => e.ts.toLocaleString('en-GB') }, { label: 'Asset', key: 'assetCode' }, { label: 'Asset Name', key: 'assetSub' },
      { label: 'Geofence', key: 'zoneName' }, { label: 'Rule', value: (e: any) => e.ruleName ?? '' }, { label: 'Event', key: 'type' }, { label: 'Severity', key: 'severity' },
      { label: 'Duration', value: (e: any) => this.fmtDuration(e.durationSec) }, { label: 'Description', key: 'message' }, { label: 'Owner', key: 'owner' }, { label: 'Status', key: 'status' },
      { label: 'Escalated', value: (e: any) => e.escalatedTo ?? '' },
      { label: 'History', value: (e: any) => (e.history ?? []).map((h: any) => `${this.fmtStamp(h.at)} ${h.action} (${h.by})${h.note ? ': ' + h.note : ''}`).join(' | ') },
    ],
    filters: { Date: this.hDate, Geofence: this.targets.find((t) => t.id === this.hZone)?.name || this.hZone, Type: this.hType, Status: this.hStatus, Severity: this.hSeverity, Search: this.hSearch.trim() },
    rows: () => this.exporter.allPages<any>((page, size) => this.summaryApi.events(this.historyQuery(page, size)), 200),
  });

  // ===== shared =====
  runConfirm(): void {
    const c = this.confirmBox;
    if (!c) return;
    if (c.reason?.required && !c.reason.value.trim()) { this.formError = `Enter the ${c.reason.label.toLowerCase()}.`; return; }
    this.confirmBox = null;
    this.formError = '';
    c.run(c.reason?.value.trim() ?? '');
  }

  toggleMenu(name: string, e: Event): void {
    e.stopPropagation();
    this.layersOpen = false;
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuOpen = '';
    this.layersOpen = false;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.mapMode === 'draw') { this.cancelDraw(); return; }
    if (this.mapMode === 'edit') { this.cancelShape(); return; }
    this.menuOpen = '';
    this.layersOpen = false;
    this.zoneForm = null;
    this.ruleDialog = null;
    this.assignOf = null;
    this.confirmBox = null;
    this.statusDialog = null;
    this.detail = null;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
