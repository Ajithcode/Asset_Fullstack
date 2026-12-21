import { AfterViewInit, Component, ElementRef, HostListener, NgZone, OnDestroy, ViewChild, effect, inject, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import * as XLSX from 'xlsx';
import {
  LucideAngularModule, Activity, Battery, BatteryLow, Bell, Box, Building2, Calendar, Clock, Cpu, Download, Filter, Heart,
  History, Layers, Link, MapPin, RadioTower, Search, Signal, TriangleAlert, Wifi, WifiOff, X,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, isLiveData } from 'shared-ui';
import type * as Leaflet from 'leaflet';
import { MapDrawTools } from '../shared/map-draw-tools/map-draw-tools';
import { MapLayers, MapPosition, TtMap } from './tt-map';
import {
  ASSETS, AlertItem, BUILDINGS, CAMPUS_GEO, CAMPUS_NAME, EVENTS, KPIS, MarkerIcon, Metric, RANGE_SPEC, Range, SITE_OPTIONS, Series, Severity, Status,
  TelemetryEvent, TrackedAsset, buildingName, kpiSpark, seriesFor, sparkSeed, spikeMinsAgo,
} from './telemetry-data';

type Tab = 'live' | 'location' | 'device' | 'alerts' | 'history';
type LiveKey = 'temp' | 'vib' | 'battery' | 'rssi';
interface Tick { x: number; label: string }
interface Band {
  metric: Metric;
  label: string;
  unit: string;
  color: string;
  top: number;
  h: number;
  ticks: { y: number; label: string }[];
  path: string;
  dots: { x: number; y: number }[];
  threshold: { y: number; label: string } | null;
  alert: { x: number; y: number; value: string; time: string } | null;
}
interface ConfigForm { assetId: string; metric: Metric; value: number; email: boolean; sms: boolean; error: string }

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const METRIC_META: Record<Metric, { label: string; short: string; unit: string; color: string; thrLabel: string }> = {
  temp: { label: 'Temperature (°C)', short: 'Temperature', unit: '°C', color: '#7c3aed', thrLabel: 'High temperature threshold' },
  vib: { label: 'Vibration (mm/s)', short: 'Vibration', unit: 'mm/s', color: '#0891b2', thrLabel: 'High vibration threshold' },
  battery: { label: 'Battery (%)', short: 'Battery', unit: '%', color: '#16a34a', thrLabel: 'Low battery threshold' },
};
const ICONS_BY_MARKER: Record<MarkerIcon, typeof Box> = { forklift: Forklift, pump: Droplets, cold: Snowflake, generator: Zap, sensor: Thermometer };
const CHART_PAD = { l: 50, r: 18, t: 14, gap: 26, axis: 22 };

/** Live data refresh (the readings arrive every few seconds). */
const POLL_MS = 15000;
const RANGES: { key: RangeKey; label: string }[] = [{ key: '1h', label: 'Last 1 hour' }, { key: '24h', label: 'Last 24 hours' }, { key: '7d', label: 'Last 7 days' }];
const METRIC_COLORS: Record<string, string> = { rssi: '#0d9488', battery: '#16a34a', temperature: '#7c3aed', vibration: '#0891b2' };
const CHART = { l: 56, r: 18, band: 118, gap: 26, axis: 24 };

/** Ray-casting point-in-polygon on [lng, lat] rings. */
function inside(lng: number, lat: number, ring: [number, number][]): boolean {
  let hit = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const [xi, yi] = ring[i];
    const [xj, yj] = ring[j];
    if (yi > lat !== yj > lat && lng < ((xj - xi) * (lat - yi)) / (yj - yi) + xi) hit = !hit;
  }
  return hit;
}

function metres(a: [number, number], b: [number, number]): number {
  const R = 6371000;
  const toRad = (d: number) => (d * Math.PI) / 180;
  const dLat = toRad(b[1] - a[1]);
  const dLng = toRad(b[0] - a[0]);
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(toRad(a[1])) * Math.cos(toRad(b[1])) * Math.sin(dLng / 2) ** 2;
  return 2 * R * Math.asin(Math.sqrt(h));
}

@Component({
  selector: 'app-tracking-telemetry',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule, TtMap, MapDrawTools],
  templateUrl: './tracking-telemetry.html',
  styleUrls: ['./tracking-telemetry.css', './tracking-telemetry-panels.css'],
})
export class TrackingTelemetry implements AfterViewInit, OnDestroy {
  readonly icons = { Activity, ArrowUp, Battery, BatteryLow, Bell, Box, Building2, Calendar, Check, Clock, Cpu, Download, Heart, History, Info, Link, Locate, MapPin, Minus, Plus, RadioTower, Signal, Thermometer, TriangleAlert, Wifi, X };
  readonly assets = ASSETS;
  readonly buildings = BUILDINGS;
  readonly sites = SITE_OPTIONS;
  readonly campus = CAMPUS_NAME;
  /** Site chosen in the header: every tracked asset here is on the campus, so another site shows none of them. */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: the events table, its export and an asset's history list only events in it. */
  private readonly dateScope = inject(DateScopeService);

  get siteInScope(): boolean {
    return this.siteScope.matches(CAMPUS_NAME);
  }

  private readonly emptyKpis = KPIS.map((k) => ({ ...k, value: '0', note: '', delta: '0' }));

  /** Campus KPIs; zero when the campus is outside the header's site. */
  get kpis(): readonly { key: string; label: string; value: string; note: string; delta: string; good: boolean; color: string }[] {
    return this.siteInScope ? KPIS : this.emptyKpis;
  }
  readonly ranges = Object.entries(RANGE_SPEC).map(([key, v]) => ({ key: key as Range, label: v.label }));
  readonly metricMeta = METRIC_META;
  readonly metrics: Metric[] = ['temp', 'vib', 'battery'];

  @ViewChild(TtMap) private mapCmp?: TtMap;
  @ViewChild('chartBox') private chartBox?: ElementRef<HTMLDivElement>;
  private readonly zone = inject(NgZone);

  site = '';
  range: Range = '24h';
  mapSite = CAMPUS_NAME;
  building = '';
  layers: MapLayers = { assets: true, devices: true, gateways: true, geofences: true };
  satellite = true;
  drawMap: Leaflet.Map | null = null;
  selectedId = 'AST-0012';
  tab: Tab = 'live';
  trend: AssetTrend | null = null;
  trendLoading = false;
  show: Record<string, boolean> = { rssi: true, battery: true, temperature: true, vibration: true };
  agg: Agg = 'avg';
  hoverIdx: number | null = null;
  chartW = 1000;

  // ---- floor plan map
  floors: FloorOption[] = [];
  private plans = new Map<string, FloorPlanRef>();
  mapFloorId = '';
  planZones: PlanZone[] = [];
  planPlots: PlanPlot[] = [];
  feed: Record<string, GatewayFeed> = {};
  showAssetsLayer = true;
  showDevicesLayer = true;
  showLabels = true;

  // ---- events table (paged by the backend)
  evPage = 1;
  evPageSize = 10;
  readonly evPageSizes = [10, 25, 50];
  evCategory = '';
  readonly evCategories = ['Location', 'Telemetry', 'Connectivity', 'Device'];
  evData: EventPage | null = null;
  evLoading = false;
  private evSub?: Subscription;

  toast = '';

  clock = '';
  /** Page time origin for the events table and "x sec ago" labels. */
  readonly t0 = new Date();
  now = new Date();
  /** Seconds since each asset last reported (reset on every live tick). */
  ago: Record<string, number> = {};
  /** Recent live values for the tile sparklines. */
  spark: Record<string, Record<LiveKey, number[]>> = {};
  positions: Record<string, [number, number]> = {};

  readonly statuses: Record<string, Status> = Object.fromEntries(ASSETS.map((a) => [a.id, a.status]));
  readonly kpiSparks = Object.fromEntries(KPIS.map((k) => [k.key, kpiSpark(k.key, k.up)]));

  private timers: ReturnType<typeof setInterval>[] = [];
  private loadSub?: Subscription;
  private trendSub?: Subscription;
  private planSub?: Subscription;
  private resize?: ResizeObserver;
  private trendCache: { key: string; bands: Band[]; mins: number[]; xTicks: Tick[]; height: number; series: Series[] } | null = null;
  private version = 0;

  constructor() {
    // the forklift's temperature alert sits on the chart at the most recent 02:14; keep the alert and history in step
    const spike = spikeMinsAgo(new Date());
    const fl = ASSETS.find((a) => a.id === 'AST-0012');
    if (fl) {
      fl.alerts.forEach((x) => (x.minsAgo = spike));
      fl.history.forEach((h) => h.text.startsWith('High temperature') && (h.minsAgo = spike));
    }
    for (const a of ASSETS) {
      this.ago[a.id] = a.silentMins ? a.silentMins * 60 : a.id === 'AST-0012' ? 10 : 5 + (a.id.length * 7) % 40;
      this.spark[a.id] = {
        temp: a.live.temp === null ? [] : sparkSeed(a.id, 'temp', a.live.temp),
        vib: a.live.vib === null ? [] : sparkSeed(a.id, 'vib', a.live.vib),
        battery: a.live.battery === null ? [] : sparkSeed(a.id, 'battery', a.live.battery),
        rssi: a.live.rssi === null ? [] : sparkSeed(a.id, 'rssi', a.live.rssi),
      };
      const f = CAMPUS_GEO.features.find((x) => x.properties.id === a.id);
      if (f) this.positions[a.id] = f.geometry.coordinates as [number, number];
    }
    this.tickClock();
    // readings and clocks update only while the header Live switch is on
    this.timers.push(setInterval(() => isLiveData() && this.tickClock(), 1000));
    this.timers.push(setInterval(() => isLiveData() && this.liveTick(), 3000));
    // Header site changed: drop the chart hover and close the alert dialog when the campus is outside the site
    effect(() => {
      this.siteScope.selected();
      untracked(() => {
        this.hoverIdx = null;
        if (!this.siteInScope) this.config = null;
      });
    });
  }

  ngAfterViewInit(): void {
    const el = this.chartBox?.nativeElement;
    if (!el) return;
    this.resize = new ResizeObserver(() => {
      const w = Math.round(el.clientWidth);
      if (w > 0 && Math.abs(w - this.chartW) > 2) this.zone.run(() => (this.chartW = w));
    });
    this.resize.observe(el);
  }

  ngOnDestroy(): void {
    this.timers.forEach((t) => clearInterval(t));
    clearTimeout(this.toastTimer);
    this.resize?.disconnect();
  }

  // ===== live =====

  private tickClock(): void {
    this.now = new Date();
    // local time, like every other timestamp on the page, with the real UTC offset
    const n = this.now;
    const off = -n.getTimezoneOffset();
    const zone = `UTC${off >= 0 ? '+' : '-'}${Math.floor(Math.abs(off) / 60)}${Math.abs(off) % 60 ? ':' + pad(Math.abs(off) % 60) : ''}`;
    this.clock = `${pad(n.getHours())}:${pad(n.getMinutes())}:${pad(n.getSeconds())} (${zone})`;
    for (const a of ASSETS) this.ago[a.id] = (this.ago[a.id] ?? 0) + 1;
  }

  /** New readings every few seconds for every reporting device (random walk around the current value). */
  private liveTick(): void {
    const step = (v: number, amp: number, lo: number, hi: number) => Math.round(Math.min(hi, Math.max(lo, v + (Math.random() - 0.5) * amp)) * 10) / 10;
    for (const a of ASSETS) {
      if (a.status === 'offline') continue;
      // not every device reports on every tick
      if (Math.random() < 0.35 && a.id !== this.selectedId) continue;
      const l = a.live;
      if (l.temp !== null) l.temp = step(l.temp, Math.max(0.3, Math.abs(l.temp) * 0.015), -30, 120);
      if (l.vib !== null) l.vib = step(l.vib, Math.max(0.05, l.vib * 0.08), 0, 30);
      if (l.battery !== null && Math.random() < 0.06) l.battery = Math.max(0, l.battery - 1);
      if (l.rssi !== null) l.rssi = Math.round(step(l.rssi, 3, -110, -40));
      const s = this.spark[a.id];
      for (const k of ['temp', 'vib', 'battery', 'rssi'] as LiveKey[]) {
        const v = l[k];
        if (v === null) continue;
        s[k] = [...s[k].slice(-23), v];
      }
      this.ago[a.id] = 0;
    }
    this.version++;
  }

  get technologies(): string[] {
    return [...new Set(this.assets.flatMap((a) => a.tags.map((t) => t.technology)).filter((x): x is string => !!x))].sort();
  }

  get filtered(): TrackedAsset[] {
    const q = this.query.trim().toLowerCase();
    return this.assets.filter(
      (a) =>
        (!this.typeFilter || a.assetType === this.typeFilter) &&
        (!this.techFilter || a.tags.some((t) => t.technology === this.techFilter)) &&
        (!this.statusFilter || a.connectivity === this.statusFilter) &&
        (!q || `${a.name} ${a.assetId} ${a.assetTag ?? ''} ${a.tags.map((t) => t.tagId).join(' ')} ${a.location?.zoneName ?? ''}`.toLowerCase().includes(q))
    );
  }

  get selected(): TrackedAsset {
    return ASSETS.find((a) => a.id === this.selectedId) ?? ASSETS[0];
  }

  select(id: string, resetTab = true): void {
    if (!id) {
      this.selectedId = '';
      this.trend = null;
      return;
    }
    const changed = id !== this.selectedId;
    this.selectedId = id;
    if (tab) this.tab = tab;
    else if (this.tab === 'alerts' && !this.openAlerts(this.selected).length) this.tab = 'live';
    this.hoverIdx = null;
  }

  clearFilters(): void {
    this.typeFilter = this.techFilter = this.statusFilter = this.query = '';
    this.onFilters();
  }

  // ================================================================= KPIs

  get kpis(): { key: string; label: string; value: string; note: string; sub: string }[] {
    const k = this.data?.kpis;
    if (!k) return ['tracked', 'online', 'alerts', 'points'].map((key) => ({ key, label: '', value: '—', note: '', sub: '' })).map((x, i) => ({ ...x, label: ['Tracked Assets', 'Devices Online', 'Active Alerts', 'Telemetry Points'][i] }));
    const change = k.telemetry.changePercent;
    const rangeLabel = this.data!.range.label.toLowerCase();
    return [
      { key: 'tracked', label: 'Tracked Assets', value: k.trackedAssets.toLocaleString(), note: 'unique assets with a linked tag', sub: '' },
      {
        key: 'online',
        label: 'Devices Online',
        value: `${k.devices.online.toLocaleString()} / ${k.devices.registered.toLocaleString()}`,
        note: k.devices.registered ? `${Math.round((k.devices.online / k.devices.registered) * 100)}% of devices` : 'no devices',
        sub: `Gateways ${k.devices.gatewaysOnline}/${k.devices.gateways} · Tags ${k.devices.tagsOnline}/${k.devices.tags}`,
      },
      {
        key: 'alerts',
        label: 'Active Alerts',
        value: k.alerts.active.toLocaleString(),
        note: 'unacknowledged',
        sub: `${k.alerts.critical} critical · ${k.alerts.warning} warning · ${k.alerts.info} info`,
      },
      {
        key: 'points',
        label: 'Telemetry Points',
        value: this.compact(k.telemetry.points),
        note: change === null ? rangeLabel : `${change >= 0 ? '↑' : '↓'} ${Math.abs(change)}% vs previous ${rangeLabel.replace('last ', '')}`,
        sub: `${this.compact(k.telemetry.messages)} messages · ${rangeLabel}`,
      },
    ];
  }

  agoLabel(id: string): string {
    const s = this.ago[id] ?? 0;
    if (s < 60) return `${s} sec ago`;
    if (s < 3600) return `${Math.floor(s / 60)} min ago`;
    return `${Math.floor(s / 3600)} h ago`;
  }

  openAlerts(a: TrackedAsset): AlertItem[] {
    return a.alerts.filter((x) => !x.acknowledged);
  }

  // ===== map controls =====

  zoomIn(): void {
    this.mapCmp?.zoomIn();
  }

  zoomOut(): void {
    this.mapCmp?.zoomOut();
  }

  locate(): void {
    this.mapCmp?.locate();
  }

  onBuilding(): void {
    this.mapCmp?.showBuilding(this.building);
  }

  toggleLayer(k: keyof MapLayers): void {
    this.layers = { ...this.layers, [k]: !this.layers[k] };
  }

  centerSelected(): void {
    this.mapCmp?.locate();
  }

  // ===== live tiles =====

  tileValue(a: TrackedAsset, k: LiveKey): string {
    const v = a.live[k];
    if (v === null) return '—';
    return k === 'temp' ? v.toFixed(1) : k === 'vib' ? v.toFixed(1) : String(v);
  }

  sparkPath(values: number[], w = 120, h = 30): string {
    if (values.length < 2) return '';
    const lo = Math.min(...values);
    const hi = Math.max(...values);
    const span = hi - lo || 1;
    return values.map((v, i) => `${i ? 'L' : 'M'}${((i / (values.length - 1)) * w).toFixed(1)},${(h - 2 - ((v - lo) / span) * (h - 4)).toFixed(1)}`).join('');
  }

  // ===== location tab =====

  get position(): [number, number] | null {
    return this.positions[this.selectedId] ?? null;
  }

  get geofencesHere(): string[] {
    const p = this.position;
    if (!p) return [];
    return CAMPUS_GEO.features
      .filter((f) => f.properties.kind === 'geofence' && inside(p[0], p[1], (f.geometry.coordinates as [number, number][][])[0]))
      .map((f) => String(f.properties.name));
  }

  get nearestGateway(): { id: string; m: number } | null {
    const p = this.position;
    if (!p) return null;
    let best: { id: string; m: number } | null = null;
    for (const f of CAMPUS_GEO.features.filter((x) => x.properties.kind === 'gateway')) {
      const m = Math.round(metres(p, f.geometry.coordinates as [number, number]));
      if (!best || m < best.m) best = { id: f.properties.id, m };
    }
    return best;
  }

  get enteredAt(): string {
    const e = EVENTS.find((x) => x.assetId === this.selectedId && x.event === 'Entered geofence');
    return e ? this.eventTime(e) : '';
  }

  buildingName(id: string): string {
    return buildingName(id);
  }

  fmtCoord(v: number): string {
    return v.toFixed(6);
  }

  /** History entries are stored as minutes before page load; new ones are negative (after load). */
  private nowMins(): number {
    return -(Date.now() - this.t0.getTime()) / 60000;
  }

  // ===== history tab =====

  /** The asset's history entries in the header's date range. */
  historyOf(a: TrackedAsset): TrackedAsset['history'] {
    return a.history.filter((h) => this.dateScope.matches(this.t0.getTime() - h.minsAgo * 60000));
  }

  historyTime(minsAgo: number): string {
    return this.fmtStamp(new Date(this.t0.getTime() - minsAgo * 60000), false);
  }

  // ===== trend chart =====

  get trend() {
    const a = this.selected;
    const key = [a.id, this.range, this.chartW, this.show.temp, this.show.vib, this.show.battery, a.thresholds.temp, a.thresholds.vib, a.thresholds.battery, Math.floor(this.version / 10)].join('|');
    if (this.trendCache?.key === key) return this.trendCache;
    const on = this.metrics.filter((m) => this.show[m]);
    const series = on.map((m) => seriesFor(a, m, this.range, this.now));
    const spec = RANGE_SPEC[this.range];
    const w = this.chartW;
    const plotW = Math.max(200, w - CHART_PAD.l - CHART_PAD.r);
    const x = (mins: number) => CHART_PAD.l + (1 - mins / spec.mins) * plotW;
    const bandH = on.length <= 1 ? 160 : on.length === 2 ? 118 : 96;
    const bands: Band[] = series.map((s, bi) => {
      const meta = METRIC_META[s.metric];
      const top = CHART_PAD.t + bi * (bandH + CHART_PAD.gap);
      const vals = s.values.filter((v): v is number => v !== null);
      const thr = a.thresholds[s.metric];
      let max: number;
      if (s.metric === 'battery') max = 100;
      else {
        // four equal, round steps: 0 / 10 / 20 / 30 / 40, 0 / 0.5 / 1 / 1.5 / 2, ...
        const raw = Math.max(...vals, thr * 1.1, s.metric === 'temp' ? 10 : 1);
        const step = [0.25, 0.5, 1, 2, 2.5, 5, 10, 20, 25, 50].find((x) => x * 4 >= raw) ?? 50;
        max = step * 4;
      }
      const y = (v: number) => top + bandH - (v / max) * bandH;
      const ticks = [0, 1, 2, 3, 4].map((i) => ({ y: y((max * i) / 4), label: String(Math.round((max * i) / 4 * 10) / 10) }));
      let path = '';
      let pen = false;
      const dots: { x: number; y: number }[] = [];
      s.values.forEach((v, i) => {
        if (v === null) {
          pen = false;
          return;
        }
        path += `${pen ? 'L' : 'M'}${x(s.mins[i]).toFixed(1)},${y(v).toFixed(1)}`;
        pen = true;
      });
      const breachIdx = s.values.findIndex((v) => v !== null && (s.metric === 'battery' ? v < thr : v > thr));
      let alert: Band['alert'] = null;
      if (breachIdx >= 0 && breachIdx < s.values.length - 1) {
        const peak = s.values.reduce<number>((bi2, v, i) => (v !== null && (s.metric === 'battery' ? v < (s.values[bi2] ?? 999) : v > (s.values[bi2] ?? -999)) ? i : bi2), breachIdx);
        const v = s.values[peak] as number;
        alert = { x: x(s.mins[peak]), y: y(v), value: `${v} ${meta.unit}`, time: this.clockAt(s.mins[peak]) };
      }
      return {
        metric: s.metric, label: meta.label, unit: meta.unit, color: meta.color, top, h: bandH, ticks, path, dots,
        threshold: thr <= max ? { y: y(thr), label: `${meta.thrLabel} (${thr} ${meta.unit})` } : null,
        alert,
      };
    });
    const height = 12 + shown.length * (CHART.band + CHART.gap) + CHART.axis - CHART.gap;
    const xTicks = [0, 0.25, 0.5, 0.75, 1].map((f) => { const ms = from + (to - from) * f; return { x: x(ms), label: this.range === '7d' ? this.day(ms) : this.time(new Date(ms)) }; });
    const times = [...new Set(shown.flatMap((m) => m.points.map((p) => Date.parse(p.at))))].sort((a, b) => a - b);
    return { bands, height, xTicks, times };
  }

  onChartMove(ev: MouseEvent): void {
    if (!this.siteInScope) return;
    const tr = this.trend;
    if (!tr.mins.length) return;
    const box = (ev.currentTarget as HTMLElement).getBoundingClientRect();
    const px = ev.clientX - box.left;
    const spec = RANGE_SPEC[this.range];
    const plotW = Math.max(200, this.chartW - CHART_PAD.l - CHART_PAD.r);
    const mins = (1 - (px - CHART_PAD.l) / plotW) * spec.mins;
    let best = 0;
    c.times.forEach((t, i) => { if (Math.abs(t - ms) < Math.abs(c.times[best] - ms)) best = i; });
    this.hoverIdx = c.times.length ? best : null;
  }

  get hover(): { x: number; time: string; rows: { label: string; value: string; color: string }[] } | null {
    const c = this.chart;
    if (this.hoverIdx === null || !c || !this.trend) return null;
    const at = c.times[this.hoverIdx];
    const from = Date.parse(this.trend.range.from);
    const to = Date.parse(this.trend.range.to);
    const x = CHART.l + ((at - from) / Math.max(1, to - from)) * (this.chartW - CHART.l - CHART.r);
    const rows = this.metrics.filter((m) => this.show[m.key] !== false).map((m) => {
      const p = m.points.find((q) => Date.parse(q.at) === at);
      return { label: m.label, value: p ? `${this.value(p)} ${m.unit} (min ${p.min} · max ${p.max} · ${p.count} readings)` : '—', color: this.color(m.key) };
    });
    return { x, time: this.range === '7d' ? `${this.day(at)} ${this.time(new Date(at))}` : this.time(new Date(at)), rows };
  }

  hoverX(): number {
    const tr = this.trend;
    if (this.hoverIdx === null) return 0;
    const spec = RANGE_SPEC[this.range];
    const plotW = Math.max(200, this.chartW - CHART_PAD.l - CHART_PAD.r);
    return CHART_PAD.l + (1 - tr.mins[this.hoverIdx] / spec.mins) * plotW;
  }

  hoverRows(): { label: string; color: string; value: string }[] {
    const i = this.hoverIdx;
    if (i === null) return [];
    return this.trend.series.map((s) => {
      const v = s.values[i];
      return { label: METRIC_META[s.metric].short, color: METRIC_META[s.metric].color, value: v === null ? 'No data' : `${v} ${METRIC_META[s.metric].unit}` };
    });
  }

  hoverTime(): string {
    return this.hoverIdx === null ? '' : this.clockAt(this.trend.mins[this.hoverIdx]);
  }

  setPageSize(size: number): void {
    this.evPageSize = Number(size);
    this.evPage = 1;
    this.loadEvents();
  }

  // ===== events table =====

  get events(): TelemetryEvent[] {
    if (!this.siteInScope) return [];
    return this.dateScope.isAll() ? EVENTS : EVENTS.filter((e) => this.dateScope.matches(this.t0.getTime() - e.secsAgo * 1000)); // header date range
  }

  eventTime(e: TelemetryEvent): string {
    return this.fmtStamp(new Date(this.t0.getTime() - e.secsAgo * 1000), true);
  }

  fmtStamp(d: Date, seconds: boolean): string {
    return `${pad(d.getDate())} ${MONTHS[d.getMonth()]} ${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}${seconds ? ':' + pad(d.getSeconds()) : ''}`;
  }

  assetOf(e: TelemetryEvent): TrackedAsset {
    return ASSETS.find((a) => a.id === e.assetId)!;
  }

  sevClass(s: Severity): string {
    return 'sev--' + s.toLowerCase();
  }

  eventIcon(e: TelemetryEvent) {
    return e.icon === 'pin' ? MapPin : e.icon === 'warn' ? TriangleAlert : e.icon === 'temp' ? Thermometer : BatteryLow;
  }

  viewAsset(id: string): void {
    this.selectAsset(id, 'live');
    this.mapCmp?.locate();
    document.querySelector('.tt-grid')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  viewHistory(id: string): void {
    this.selectAsset(id, 'history');
    document.querySelector('.tt-grid')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  // ===== alerts =====

  acknowledge(a: TrackedAsset, al: AlertItem): void {
    al.acknowledged = true;
    a.history.unshift({ minsAgo: this.nowMins(), text: `Alert acknowledged: ${al.title}`, by: 'Jordan Davis' });
    this.showToast(`${al.title} on ${a.name} acknowledged.`);
  }

  openConfig(e: TelemetryEvent | null, a: TrackedAsset = this.selected): void {
    const asset = e ? this.assetOf(e) : a;
    const metric: Metric = e?.icon === 'battery' ? 'battery' : e?.icon === 'warn' ? 'vib' : 'temp';
    this.config = { assetId: asset.id, metric, value: asset.thresholds[metric], email: true, sms: metric !== 'temp', error: '' };
  }

  configAsset(): TrackedAsset | undefined {
    return ASSETS.find((a) => a.id === this.config?.assetId);
  }

  onConfigMetric(): void {
    const c = this.config;
    const a = this.configAsset();
    if (c && a) c.value = a.thresholds[c.metric];
  }

  saveConfig(): void {
    const c = this.config;
    const a = this.configAsset();
    if (!c || !a) return;
    const v = Number(c.value);
    if (!Number.isFinite(v) || v <= 0) return void (c.error = 'Enter a threshold above 0.');
    if (c.metric === 'battery' && v > 100) return void (c.error = 'Battery threshold must be 100% or less.');
    const meta = METRIC_META[c.metric];
    a.thresholds[c.metric] = v;
    a.history.unshift({ minsAgo: this.nowMins(), text: `${meta.thrLabel} set to ${v} ${meta.unit}${c.email || c.sms ? ' (notify ' + [c.email ? 'email' : '', c.sms ? 'SMS' : ''].filter(Boolean).join(' + ') + ')' : ''}`, by: 'Jordan Davis' });
    this.config = null;
    this.showToast(`${meta.short} alert for ${a.name} now triggers at ${v} ${meta.unit}.`);
  }

  // ===== export =====

  exportData(): void {
    if (!this.siteInScope) return this.showToast('Nothing to export: the campus is not in the site chosen in the header.');
    const book = XLSX.utils.book_new();
    const assets = ASSETS.map((a) => ({
      Asset: a.name, 'Asset ID': a.id, Type: a.type, Status: this.statusLabel(a.status), Health: a.health, Building: buildingName(a.building),
      Device: a.device.id, 'Device Type': a.device.type, 'Temperature (°C)': a.live.temp ?? '', 'Vibration (mm/s)': a.live.vib ?? '', 'Battery (%)': a.live.battery ?? '', 'RSSI (dBm)': a.live.rssi ?? '',
    }));
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(assets), 'Assets');
    const ev = this.events.map((e) => ({ Timestamp: this.eventTime(e), Asset: this.assetOf(e).name, Device: e.deviceId, Event: e.event, 'Reading / Location': e.reading, Severity: e.severity }));
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(ev), 'Events');
    const a = this.selected;
    const series = this.metrics.map((m) => seriesFor(a, m, this.range, this.now));
    const rows = series[0].mins.map((m, i) => ({
      Time: this.fmtStamp(new Date(this.now.getTime() - m * 60000), false),
      'Temperature (°C)': series[0].values[i] ?? '', 'Vibration (mm/s)': series[1].values[i] ?? '', 'Battery (%)': series[2].values[i] ?? '',
    }));
    XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(rows), `${a.id} ${this.range}`);
    XLSX.writeFile(book, `Tracking_Telemetry_${this.range}.xlsx`);
    this.showToast(`Exported ${ASSETS.length} assets, ${ev.length} events and ${a.id} telemetry (${RANGE_SPEC[this.range].label.toLowerCase()}).`);
  }

  get alertMinutes(): number {
    return spikeMinsAgo(this.now);
  }

  get evRangeText(): string {
    const p = this.evData;
    if (!p || !p.total) return '0 events';
    const from = (p.page - 1) * p.pageSize + 1;
    return `${from}–${Math.min(p.total, p.page * p.pageSize)} of ${p.total.toLocaleString()} events`;
  }

  eventsOf(a: TrackedAsset): TelemetryEvent[] {
    return (this.data?.events ?? []).filter((e) => e.assetId === a.assetId);
  }

  alertsOf(a: TrackedAsset): TelemetryEvent[] {
    return this.eventsOf(a).filter((e) => e.status !== 'Recorded');
  }

  locationChangesOf(a: TrackedAsset): TelemetryEvent[] {
    return this.eventsOf(a).filter((e) => e.category === 'Location').slice(0, 8);
  }

  viewAsset(id: string | null, tab: Tab = 'live'): void {
    if (!id) return;
    this.select(id);
    this.tab = tab;
    document.querySelector('.sel-card')?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }

  // ================================================================= export

  /** Exports the Assets table of the page (current site / time range / filters). */
  exportRequest = (): ExportRequest => ({
    title: 'Tracking & Telemetry', fileBase: 'tracking-telemetry',
    columns: [
      { label: 'Asset ID', key: 'assetId' }, { label: 'Asset Tag', value: (a: any) => a.assetTag ?? '' }, { label: 'Asset', key: 'name' }, { label: 'Type', value: (a: any) => a.assetType ?? '' },
      { label: 'Operational Status', value: (a: any) => a.operationalStatus ?? '' }, { label: 'Connectivity', key: 'connectivity' },
      { label: 'Zone', value: (a: any) => a.location?.zoneName ?? '' }, { label: 'Floor', value: (a: any) => a.location?.floorName ?? '' }, { label: 'Gateway', value: (a: any) => a.location?.gatewayId ?? '' },
      { label: 'Location Method', value: (a: any) => (a.location ? `${a.location.method} (${a.location.accuracy})` : '') },
      { label: 'Last Location Update', value: (a: any) => this.stamp(a.lastLocationAt) }, { label: 'Last Telemetry Update', value: (a: any) => this.stamp(a.lastTelemetryAt) },
      { label: 'Battery %', value: (a: any) => a.battery ?? '' }, { label: 'RSSI dBm', value: (a: any) => a.rssi ?? '' }, { label: 'Active Alerts', key: 'activeAlerts' },
      { label: 'Asset Health', value: (a: any) => a.assetHealth ?? '' }, { label: 'Device Health', key: 'deviceHealth' }, { label: 'Tags', value: (a: any) => a.tags.map((t: any) => t.tagId).join(', ') },
    ],
    filters: { Site: this.sites?.find((s: any) => s.id === this.site)?.name || this.site, Range: this.range },
    rows: () => this.filtered,
  });

  // ================================================================= formatting

  compact(n: number): string {
    return n >= 1e6 ? `${(n / 1e6).toFixed(1)}M` : n >= 1e4 ? `${(n / 1e3).toFixed(1)}K` : n.toLocaleString();
  }

  time(d: Date): string {
    return d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  }

  day(ms: number): string {
    return new Date(ms).toLocaleDateString([], { day: '2-digit', month: 'short' });
  }

  stamp(iso: string | null | undefined): string {
    if (!iso) return '—';
    const d = new Date(iso);
    return `${d.toLocaleDateString([], { day: '2-digit', month: 'short' })} ${d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' })}`;
  }

  agoText(v: string | Date | null | undefined): string {
    if (!v) return 'never';
    const s = Math.max(0, Math.round((this.now.getTime() - new Date(v).getTime()) / 1000));
    return s < 60 ? `${s}s ago` : s < 3600 ? `${Math.floor(s / 60)} min ago` : s < 86400 ? `${Math.floor(s / 3600)} h ago` : `${Math.floor(s / 86400)} d ago`;
  }

  connClass(c: string | null | undefined): string {
    return c === 'Online' ? 'st--online' : c === 'Idle' ? 'st--warning' : 'st--offline';
  }

  sevClass(s: string): string {
    return s === 'Critical' ? 'sev--critical' : s === 'Warning' ? 'sev--warning' : 'sev--info';
  }

  metricStatusClass(s: string): string {
    return s === 'Normal' ? 'ms--ok' : s === 'Warning' ? 'ms--warn' : 'ms--stale';
  }

  healthClass(h: string | null | undefined): string {
    return /critical|poor|bad/i.test(h ?? '') ? 'hl--critical' : /attention|fair|warn/i.test(h ?? '') ? 'hl--attention' : 'hl--healthy';
  }

  showToast(msg: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(msg);
  }
}
