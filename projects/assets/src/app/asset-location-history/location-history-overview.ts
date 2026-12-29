import { Component, DestroyRef, HostListener, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  ArrowDown,
  ArrowLeftRight,
  ArrowUp,
  ArrowUpDown,
  Box,
  Boxes,
  CalendarDays,
  Check,
  Clock,
  Download,
  EllipsisVertical,
  GitCompareArrows,
  Info,
  List,
  Map as MapIcon,
  MapPin,
  Plus,
  Radio,
  Search,
  ShieldCheck,
  Table,
  Tags,
  TriangleAlert,
  X,
} from 'lucide-angular';
import { ASSET_TYPE_ICONS, DateScopeService, SiteScopeService, pushToast } from 'shared-ui';
import { LocationHistory } from './location-history';
import { LocationEventDto, LocationHistoryService, MovementType, localStamp } from './location-history.service';
import { SITE_POINTS, ZONE_POINTS } from './location-overview.data';
import { LocationOverviewMap, MapZone } from './location-overview-map';
import { AssetListItemDto, toAssetRecord } from '../asset-maintenance/asset-lookup.service';

/** How a location change was captured, with its short name for tables and charts. */
export const LOCATION_SOURCES: { value: string; short: string }[] = [
  { value: 'GPS Tag', short: 'GPS' },
  { value: 'BLE Tag', short: 'BLE' },
  { value: 'BLE AoA', short: 'BLE AoA' },
  { value: 'UWB Tag', short: 'UWB' },
  { value: 'RFID Gate', short: 'RFID' },
  { value: 'Wi-Fi Positioning', short: 'Wi-Fi' },
  { value: 'QR Scan', short: 'Barcode/QR' },
  { value: 'Manual Update', short: 'Manual Entry' },
  { value: 'ERP/MES Sync', short: 'ERP/MES' },
];

export function sourceShort(source: string): string {
  return LOCATION_SOURCES.find((s) => s.value === source)?.short ?? source;
}

/** Device sources (a tag or reader reported the location). */
const DEVICE_SOURCES = new Set(['GPS Tag', 'BLE Tag', 'BLE AoA', 'UWB Tag', 'RFID Gate', 'Wi-Fi Positioning']);

/** A tracker that has not reported for this long is offline: its asset shows a Last Known Location. */
const OFFLINE_AFTER_HOURS = 24;

type Verification = 'Verified' | 'Pending Review' | 'Unverified';

/** A place as the page shows it: the zone name, its site and (when known) building / floor text. */
interface Place {
  name: string;
  site: string;
  zone: string;
}

/** The asset of a location event: the registered asset (Asset API), or only the id the event carries. */
interface OvAsset {
  tag: string;
  name: string;
  type: string;
  category: string;
  status: string;
  icon: string;
  image: string;
  manufacturer: string;
  custodian: string;
  dto: AssetListItemDto | null;
}

interface OvMovement {
  /** Local time, "YYYY-MM-DDTHH:mm". */
  at: string;
  location: string;
  movement: MovementType;
  source: string;
  remarks: string;
  by: string;
}

/** One location change: an asset arriving at a place. */
interface LocationEvent {
  key: string;
  asset: OvAsset;
  m: OvMovement;
  place: Place;
  /** Where the asset was before; empty for its first recorded location. */
  from: string;
  /** Minutes it stayed; null while it is still there. */
  dwell: number | null;
  /** Tag seen (zone-visit events only). */
  tagId: string;
  /** The zone visit is still open (the resolver still sees the tag there). */
  open: boolean;
}

/** An asset with its latest and previous location. */
interface SummaryRow {
  asset: OvAsset;
  current: LocationEvent;
  previous: string;
  changes: number;
  verify: { status: Verification; rule: string };
  /** False when the tracker has not reported for OFFLINE_AFTER_HOURS: the location shown is the Last Known Location. */
  online: boolean;
  /** Last event of the asset ("YYYY-MM-DDTHH:mm"). */
  lastDetected: string;
}

/** Registered location (Asset API) compared with the observed one (Tracking service). */
interface ReconRow {
  row: SummaryRow;
  assigned: Place;
  /** match: same place; expected: away for maintenance; discrepancy: needs a decision. */
  state: 'match' | 'expected' | 'discrepancy';
  resolution: string;
}

/** A tag seen for the asset in the loaded zone visits. */
interface TagLink {
  tagId: string;
  tech: string;
  from: string;
  to: string;
  note: string;
}

interface LocationDetail {
  row: SummaryRow;
  building: string;
  floor: string;
  dwellNow: number;
  assigned: Place | null;
  links: TagLink[];
}

interface TrendPoint {
  day: string;
  count: number;
  x: number;
  y: number;
}

interface DonutSlice {
  short: string;
  value: string;
  color: string;
  count: number;
  pct: number;
  dash: string;
  offset: number;
}

interface MovementForm {
  tag: string;
  location: string;
  movement: MovementType;
  at: string;
  source: string;
  remarks: string;
}

type SortKey = 'tag' | 'last';
type Tab = 'summary' | 'events';

const DAY = 86_400_000;
const pad = (n: number) => String(n).padStart(2, '0');
const stamp = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
const isoDay = (d: Date) => stamp(d).slice(0, 10);
const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate());
/** "YYYY-MM-DD" or "YYYY-MM-DDTHH:mm" as a local date. */
const parseLocal = (s: string) => new Date(+s.slice(0, 4), +s.slice(5, 7) - 1, +s.slice(8, 10), +(s.slice(11, 13) || 0), +(s.slice(14, 16) || 0));
/** Colour per source, in LOCATION_SOURCES order. */
const SOURCE_COLORS = ['#d4900f', '#7c4dff', '#0e9aa7', '#c2410c', '#e0489a', '#64748b', '#1f9d55', '#1e88e5', '#8b5e3c'];

/** Chart box (SVG user units). */
const TREND = { w: 340, h: 170, left: 34, right: 10, top: 10, bottom: 26 };

/** Source of an event: named in its details (Record Movement writes "remarks (source)"), else manual when a user recorded it, else the BLE tags. */
function sourceOf(e: LocationEventDto): string {
  const t = `${e.details ?? ''}`.toLowerCase();
  if (/\baoa\b/.test(t)) return 'BLE AoA';
  if (/\buwb\b/.test(t)) return 'UWB Tag';
  if (/\bble\b|bluetooth|beacon/.test(t)) return 'BLE Tag';
  if (/rfid/.test(t)) return 'RFID Gate';
  if (/wi-?fi/.test(t)) return 'Wi-Fi Positioning';
  if (/\bqr\b|barcode/.test(t)) return 'QR Scan';
  if (/\bgps\b/.test(t)) return 'GPS Tag';
  if (/\berp\b|\bmes\b/.test(t)) return 'ERP/MES Sync';
  if (/manual/.test(t)) return 'Manual Update';
  return e.createdBy && !/^system$/i.test(e.createdBy) ? 'Manual Update' : 'BLE Tag';
}

function movementOf(eventType: string): MovementType {
  return eventType === 'Entered Zone' ? 'In' : eventType === 'Departed Zone' ? 'Out' : 'Move';
}

/** Registered location of an asset (Asset API), or null when the registration has none. */
function registeredPlace(a: AssetListItemDto | null): Place | null {
  if (!a) return null;
  const name = a.zoneName || a.roomName || a.floorName || a.buildingName || a.locationPath;
  if (!name) return null;
  return { name, site: a.siteName || '—', zone: [a.buildingName, a.floorName].filter(Boolean).join(' - ') };
}

/**
 * Location History. Without ?tag= it lists every asset's latest location and every location change (Tracking service
 * zone visits and location events, assets from the Asset API), with trend and source charts. Opening a row (?tag=)
 * shows that asset's own history page.
 */
@Component({
  selector: 'app-location-history-overview',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, LocationHistory, LocationOverviewMap],
  templateUrl: './location-history-overview.html',
  styleUrls: ['./location-history-overview.css', './location-history-ext.css'],
})
export class LocationHistoryOverview {
  readonly icons = {
    ArrowDown, ArrowLeftRight, ArrowUp, ArrowUpDown, Box, Boxes, CalendarDays, Check, Clock, Download, EllipsisVertical, GitCompareArrows, Info, List, MapIcon, MapPin, Plus, Radio,
    Search, ShieldCheck, Table, Tags, TriangleAlert, X,
  };
  readonly offlineHours = OFFLINE_AFTER_HOURS;
  /** Which module answers which location question. */
  readonly responsibilities = [
    { name: 'Real-Time Location', q: 'Where is the asset now?', link: '/tracking-iot/real-time-location' },
    { name: 'Tracking & Telemetry', q: 'What does the device report?', link: '/tracking-iot/tracking-telemetry' },
    { name: 'Location History', q: 'Where was it previously?', link: '' },
    { name: 'Movement & Custody', q: 'Was the movement authorised and completed?', link: '/movement-custody/asset-movement' },
    { name: 'Geofence & Alerts', q: 'Did it enter or leave a restricted zone?', link: '/tracking-iot/geofence-alerts' },
    { name: 'Assignment', q: 'Where should it normally be?', link: '/movement-custody/assignment-ownership' },
  ];
  /** Verification rules, in the order they are applied (see verificationOf). */
  readonly verificationRules = [
    'Barcode/QR scan at the location → Verified',
    'ERP/MES transaction → Verified (system of record)',
    "Manual Entry by the asset's custodian, or to the asset's registered location → Verified; otherwise → Pending Review",
    'Device reading (GPS, BLE, BLE AoA, UWB, RFID, Wi-Fi) of a registered asset → Verified; of a tag not linked to a registered asset → Unverified',
  ];
  readonly typeIcons = ASSET_TYPE_ICONS as Record<string, typeof Box>;
  readonly sources = LOCATION_SOURCES;
  readonly pageSizes = [10, 25, 50];
  /** Days (-1 = custom). The zone-visit API serves at most 31 days, so longer presets are not offered. */
  readonly ranges = [
    { days: 1, label: 'Last 24 Hours' },
    { days: 7, label: 'Last 7 Days' },
    { days: 30, label: 'Last 30 Days' },
    { days: -1, label: 'Custom range' },
  ];
  readonly trendBox = TREND;
  readonly sourceShort = sourceShort;
  readonly mapSites = SITE_POINTS;

  /** Set from ?tag=: that asset's history page is shown instead of the overview. */
  tag = '';
  loading = false;
  saving = false;

  // Filters
  rangeDays = 7;
  /** Custom range (rangeDays = -1): yyyy-mm-dd, at most 31 days. */
  fromDate = isoDay(new Date(Date.now() - 6 * DAY));
  toDate = isoDay(new Date());
  siteFilter = '';
  categoryFilter = '';
  typeFilter = '';
  zoneFilter = '';
  sourceFilter = '';
  statusFilter = '';
  search = '';

  tab: Tab = 'summary';
  view: 'table' | 'map' = 'table';
  sortKey: SortKey = 'last';
  sortAsc = false;
  pageSize = 10;
  page = 0;
  selected = new Set<string>();
  menuOpen = '';

  hoverDay: TrendPoint | null = null;
  hoverSlice: DonutSlice | null = null;

  /** Asset whose location details drawer is open. */
  detailTag = '';
  /** Location Reconciliation: show every discrepancy, not only the first five. */
  reconAll = false;
  /** Decision taken per asset in Location Reconciliation (this session). */
  private readonly resolutions = new Map<string, string>();

  form: MovementForm | null = null;
  formError = '';

  /** Registered assets (Asset API) and location events (Tracking service). */
  private assetList: AssetListItemDto[] = [];
  private raw: LocationEventDto[] = [];
  /** Every location change of every asset, newest first (rebuilt when the data changes). */
  private allEvents: LocationEvent[] = [];
  private byTag = new Map<string, OvAsset>();

  private readonly router = inject(Router);
  private readonly api = inject(LocationHistoryService);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header: only location changes made in it are shown. */
  private readonly dateScope = inject(DateScopeService);

  constructor() {
    inject(ActivatedRoute)
      .queryParamMap.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe((p) => (this.tag = p.get('tag') ?? ''));
    // New header site or date range: back to the first page
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => (this.page = 0));
    });
    this.reload();
  }

  // ===== Data =====

  /** The chosen custom period in ms (From 00:00 to To 24:00, local time, not in the future), or null when invalid. */
  private customPeriod(): { from: number; until: number } | null {
    const ok = (v: string) => /^\d{4}-\d{2}-\d{2}$/.test(v);
    if (!ok(this.fromDate) || !ok(this.toDate)) return null;
    const from = parseLocal(this.fromDate).getTime();
    const to = parseLocal(this.toDate).getTime();
    if (to < from || to - from >= 31 * DAY) return null;
    return { from, until: Math.min(to + DAY, Date.now()) };
  }

  /** The period shown: [from, until) in ms, and its length in days. */
  private get period(): { from: number; until: number; days: number } {
    const now = Date.now();
    const c = this.rangeDays === -1 ? this.customPeriod() : null;
    if (c) return { ...c, days: Math.max(1, Math.round((c.until - c.from) / DAY)) };
    const days = Math.max(1, this.rangeDays);
    return { from: days === 1 ? now - DAY : startOfDay(new Date(now - (days - 1) * DAY)).getTime(), until: now + 60_000, days };
  }

  /** What to load: the period and, before it, an equally long one for the +/- % deltas (the API allows 31 days in all). */
  private loadWindow(): { from: Date; to: Date } {
    const p = this.period;
    const to = Math.min(p.until, Date.now());
    const from = Math.max(p.from - (p.until - p.from), to - 31 * DAY + 60_000);
    return { from: new Date(from), to: new Date(to) };
  }

  reload(): void {
    this.loading = true;
    this.api.overview(this.loadWindow()).subscribe({
      next: ({ assets, events }) => {
        this.assetList = assets;
        this.raw = events;
        this.loading = false;
        this.rebuild();
      },
      error: () => {
        this.loading = false;
        this.raw = [];
        this.rebuild();
        this.showToast('Could not load the location events.');
      },
    });
  }

  private toAsset(dto: AssetListItemDto | null, id: string, name: string): OvAsset {
    const rec = dto ? toAssetRecord(dto) : null;
    return {
      tag: dto?.assetTag || id,
      name: dto?.assetName || name || id,
      type: dto?.assetType || '—',
      category: dto?.category || '—',
      status: dto?.status || '—',
      icon: rec?.icon ?? 'transformer',
      image: dto?.imageUrl || '',
      manufacturer: dto?.manufacturer || '',
      custodian: dto?.custodianName || '',
      dto,
    };
  }

  /** Builds the location changes (oldest → newest per asset, then newest first overall). */
  private rebuild(): void {
    const regByTag = new Map(this.assetList.filter((a) => a.assetTag).map((a) => [a.assetTag!.toUpperCase(), a]));
    this.byTag = new Map();
    const perAsset = new Map<string, LocationEventDto[]>();
    for (const e of this.raw) {
      if (!e.assetId) continue;
      const key = e.assetId.toUpperCase();
      perAsset.set(key, [...(perAsset.get(key) ?? []), e]);
    }
    const events: LocationEvent[] = [];
    for (const [key, list] of perAsset) {
      const asset = this.toAsset(regByTag.get(key) ?? null, list[0].assetId, list[0].assetName);
      this.byTag.set(asset.tag.toUpperCase(), asset);
      const sorted = [...list].sort((a, b) => a.eventTime.localeCompare(b.eventTime));
      sorted.forEach((e, i) => {
        const next = sorted[i + 1];
        const at = localStamp(e.eventTime);
        const zone = e.zoneName || '—';
        events.push({
          key: `${asset.tag}-${e.eventId || e.id}`,
          asset,
          m: { at, location: zone, movement: movementOf(e.eventType), source: sourceOf(e), remarks: e.details || e.eventType, by: e.createdBy || 'System' },
          place: { name: zone, site: asset.dto?.siteName || '—', zone: '' },
          from: sorted[i - 1]?.zoneName ?? '',
          dwell: next ? Math.max(0, Math.round((new Date(next.eventTime).getTime() - new Date(e.eventTime).getTime()) / 60_000)) : null,
          tagId: e.tagId ?? '',
          open: !!e.isCurrent,
        });
      });
    }
    // registered assets without events can still be picked in the movement form
    for (const a of this.assetList) if (a.assetTag && !this.byTag.has(a.assetTag.toUpperCase())) this.byTag.set(a.assetTag.toUpperCase(), this.toAsset(a, a.assetTag, a.assetName ?? ''));
    events.sort((a, b) => b.m.at.localeCompare(a.m.at));
    this.allEvents = events;
  }

  private assetByTag(tag: string | null | undefined): OvAsset | null {
    return tag ? (this.byTag.get(tag.toUpperCase()) ?? null) : null;
  }

  /** Every asset that can be picked in the movement form. */
  get assets(): OvAsset[] {
    return [...this.byTag.values()].sort((a, b) => a.tag.localeCompare(b.tag));
  }

  private assetMatches(a: OvAsset): boolean {
    const q = this.search.trim().toLowerCase();
    return (
      (!this.categoryFilter || a.category === this.categoryFilter) &&
      (!this.typeFilter || a.type === this.typeFilter) &&
      (!this.statusFilter || a.status === this.statusFilter) &&
      (!q || `${a.tag} ${a.name}`.toLowerCase().includes(q))
    );
  }

  private placeMatches(e: LocationEvent): boolean {
    return (
      (e.place.site === '—' || this.siteScope.matches(e.place.site)) &&
      (!this.siteFilter || e.place.site === this.siteFilter) &&
      (!this.zoneFilter || e.place.name === this.zoneFilter) &&
      (!this.sourceFilter || e.m.source === this.sourceFilter)
    );
  }

  private inPeriod(at: string, from: number, until: number): boolean {
    const t = parseLocal(at).getTime();
    return t >= from && t < until && this.dateScope.matches(parseLocal(at));
  }

  /** Changes matching every filter except the date range. */
  private get matching(): LocationEvent[] {
    return this.allEvents.filter((e) => this.assetMatches(e.asset) && this.placeMatches(e));
  }

  /** Location changes in the chosen range that match the filters. */
  get events(): LocationEvent[] {
    const p = this.period;
    return this.matching.filter((e) => this.inPeriod(e.m.at, p.from, p.until));
  }

  private get previousEvents(): LocationEvent[] {
    const p = this.period;
    const span = p.until - p.from;
    return this.matching.filter((e) => {
      const t = parseLocal(e.m.at).getTime();
      return t >= p.from - span && t < p.from;
    });
  }

  /** Each asset's latest location, for assets whose latest move is in range and matches the filters. */
  get summary(): SummaryRow[] {
    const p = this.period;
    const rows: SummaryRow[] = [];
    for (const own of this.eventsByAsset().values()) {
      const current = own[0];
      if (!this.assetMatches(current.asset) || !this.placeMatches(current) || !this.inPeriod(current.m.at, p.from, p.until)) continue;
      rows.push(this.makeRow(own));
    }
    const dir = this.sortAsc ? 1 : -1;
    return rows.sort((a, b) => dir * (this.sortKey === 'tag' ? a.asset.tag.localeCompare(b.asset.tag) : a.current.m.at.localeCompare(b.current.m.at)));
  }

  /** Every asset's changes, newest first. */
  private eventsByAsset(): Map<string, LocationEvent[]> {
    const map = new Map<string, LocationEvent[]>();
    for (const e of this.allEvents) map.set(e.asset.tag, [...(map.get(e.asset.tag) ?? []), e]);
    return map;
  }

  /** Summary row of one asset, whatever the filters. */
  private rowOf(tag: string): SummaryRow | null {
    const own = this.allEvents.filter((e) => e.asset.tag === tag);
    return own.length ? this.makeRow(own) : null;
  }

  private makeRow(own: LocationEvent[]): SummaryRow {
    const current = own[0];
    const hoursSince = (Date.now() - parseLocal(current.m.at).getTime()) / 3_600_000;
    return {
      asset: current.asset,
      current,
      previous: current.from,
      changes: own.length,
      verify: this.verificationOf(current),
      online: own.some((e) => e.open) || hoursSince < OFFLINE_AFTER_HOURS,
      lastDetected: current.m.at,
    };
  }

  get sortedEvents(): LocationEvent[] {
    const dir = this.sortAsc ? 1 : -1;
    return [...this.events].sort((a, b) => dir * (this.sortKey === 'tag' ? a.asset.tag.localeCompare(b.asset.tag) || b.m.at.localeCompare(a.m.at) : a.m.at.localeCompare(b.m.at)));
  }

  // ===== Verification =====

  /** True when the observed zone is (part of) the asset's registered location. */
  private atRegistered(e: LocationEvent): boolean {
    const a = e.asset.dto;
    if (!a) return false;
    const registered = [a.zoneName, a.roomName, a.floorName, a.buildingName, a.locationPath].filter(Boolean).map((v) => v!.toLowerCase());
    const cur = e.place.name.toLowerCase();
    return registered.some((r) => r.includes(cur) || cur.includes(r));
  }

  /** The rules listed in verificationRules, applied to one change. */
  verificationOf(e: LocationEvent): { status: Verification; rule: string } {
    const s = e.m.source;
    if (s === 'QR Scan') return { status: 'Verified', rule: 'Physical scan at the location' };
    if (s === 'ERP/MES Sync') return { status: 'Verified', rule: 'ERP/MES transaction (system of record)' };
    if (s === 'Manual Update') {
      if (e.asset.custodian && e.m.by.toLowerCase() === e.asset.custodian.toLowerCase()) return { status: 'Verified', rule: `Manual entry by the custodian (${e.m.by})` };
      if (this.atRegistered(e)) return { status: 'Verified', rule: "Manual entry to the asset's registered location" };
      return { status: 'Pending Review', rule: `Manual entry by ${e.m.by}: awaiting supervisor approval` };
    }
    if (DEVICE_SOURCES.has(s)) {
      return e.asset.dto
        ? { status: 'Verified', rule: `${sourceShort(s)} reading of a registered asset, resolved to a zone` }
        : { status: 'Unverified', rule: 'Tag or id not linked to a registered asset' };
    }
    return { status: 'Unverified', rule: 'Unknown source' };
  }

  verifyClass(v: Verification): string {
    return v === 'Verified' ? 'ver-ok' : v === 'Pending Review' ? 'ver-pending' : 'ver-no';
  }

  // ===== KPIs =====

  get assetsWithHistory(): number {
    return new Set(this.events.map((e) => e.asset.tag)).size;
  }

  get assetsDelta(): number | null {
    return this.delta(this.assetsWithHistory, new Set(this.previousEvents.map((e) => e.asset.tag)).size);
  }

  get changesDelta(): number | null {
    return this.delta(this.events.length, this.previousEvents.length);
  }

  get movedToday(): number {
    const today = isoDay(new Date());
    return this.matching.filter((e) => e.m.at.startsWith(today)).length;
  }

  get movedTodayDelta(): number | null {
    const yesterday = isoDay(new Date(Date.now() - DAY));
    const before = this.matching.filter((e) => e.m.at.startsWith(yesterday)).length;
    return before ? Math.round(((this.movedToday - before) / before) * 1000) / 10 : null;
  }

  get avgDwell(): string {
    const d = this.events.filter((e) => e.dwell !== null).map((e) => e.dwell as number);
    return d.length ? this.fmtDwell(Math.round(d.reduce((s, v) => s + v, 0) / d.length)) : '—';
  }

  /** Assets whose current location is not Verified under the rules. */
  get unverified(): number {
    return this.summary.filter((r) => r.verify.status !== 'Verified').length;
  }

  get pendingReview(): number {
    return this.summary.filter((r) => r.verify.status === 'Pending Review').length;
  }

  get offlineCount(): number {
    return this.summary.filter((r) => !r.online).length;
  }

  private delta(now: number, before: number): number | null {
    // Too little in the earlier period for a meaningful percentage
    if (before < 5) return null;
    return Math.round(((now - before) / before) * 1000) / 10;
  }

  get periodLabel(): string {
    const d = this.period.days;
    return d === 1 ? 'vs. previous 24 hours' : `vs. previous ${d} days`;
  }

  // ===== Location Reconciliation (registered vs observed) =====

  /** Every asset matching the asset filters and header site, with a registered location: registered vs observed. */
  get recon(): ReconRow[] {
    const out: ReconRow[] = [];
    for (const own of this.eventsByAsset().values()) {
      const row = this.makeRow(own);
      if (!this.assetMatches(row.asset) || !(row.current.place.site === '—' || this.siteScope.matches(row.current.place.site))) continue;
      const assigned = registeredPlace(row.asset.dto);
      if (!assigned) continue;
      const state = this.atRegistered(row.current) ? 'match' : /maint|repair|service/i.test(row.asset.status) ? 'expected' : 'discrepancy';
      out.push({ row, assigned, state, resolution: this.resolutions.get(row.asset.tag) ?? '' });
    }
    return out;
  }

  /** Discrepancies, open ones first; decisions taken stay listed with their outcome. */
  get reconIssues(): ReconRow[] {
    return this.recon
      .filter((r) => r.state === 'discrepancy' || r.resolution)
      .sort((a, b) => Number(!!a.resolution) - Number(!!b.resolution) || b.row.current.m.at.localeCompare(a.row.current.m.at));
  }

  reconCount(state: ReconRow['state']): number {
    return this.recon.filter((r) => r.state === state && !r.resolution).length;
  }

  get reconResolved(): number {
    return this.recon.filter((r) => r.resolution).length;
  }

  get reconShown(): ReconRow[] {
    const list = this.reconIssues;
    return this.reconAll ? list : list.slice(0, 5);
  }

  /** The registered location is kept in the asset record: open it there to change it to the observed one. */
  acceptObserved(r: ReconRow): void {
    const tag = r.row.asset.tag;
    this.resolutions.set(tag, `Accepted observed: update the registered location to ${r.row.current.place.name} in the asset record`);
    this.router.navigate(['/assets/overview'], { queryParams: { tag } });
  }

  keepAssigned(r: ReconRow): void {
    const tag = r.row.asset.tag;
    this.resolutions.set(tag, `Kept assigned: return to ${r.assigned.name} requested; observed location flagged`);
    this.showToast(`${tag}: kept at ${r.assigned.name}; the custodian is asked to return it.`);
  }

  /** Opens a movement request in Movement & Custody for the move back to the registered location. */
  raiseMovement(r: ReconRow): void {
    const tag = r.row.asset.tag;
    this.resolutions.set(tag, 'Movement request opened in Movement & Custody');
    this.router.navigate(['/movement-custody/asset-movement/movement-request'], { queryParams: { tag, from: r.row.current.place.name, to: r.assigned.name } });
  }

  // ===== Location details drawer =====

  openDetail(tag: string): void {
    this.menuOpen = '';
    this.detailTag = tag;
  }

  get detail(): LocationDetail | null {
    const row = this.detailTag ? this.rowOf(this.detailTag) : null;
    if (!row) return null;
    const dto = row.asset.dto;
    return {
      row,
      building: dto?.buildingName || '—',
      floor: dto?.floorName || '—',
      dwellNow: Math.max(0, Math.round((Date.now() - parseLocal(row.current.m.at).getTime()) / 60_000)),
      assigned: registeredPlace(dto),
      links: this.tagLinksOf(row.asset.tag),
    };
  }

  /** Tags seen for the asset in the loaded zone visits: first and last time, open while a visit is still open. */
  private tagLinksOf(tag: string): TagLink[] {
    const map = new Map<string, LocationEvent[]>();
    for (const e of this.allEvents) if (e.asset.tag === tag && e.tagId) map.set(e.tagId, [...(map.get(e.tagId) ?? []), e]);
    return [...map].map(([tagId, list]) => ({
      tagId,
      tech: list[0].m.source,
      from: list[list.length - 1].m.at,
      to: list.some((e) => e.open) ? '' : list[0].m.at,
      note: `${list.length} zone event${list.length === 1 ? '' : 's'} in the loaded period`,
    }));
  }

  modelOf(a: OvAsset): string {
    return a.manufacturer || '—';
  }

  // ===== Charts =====

  /** Location changes per day across the range. */
  get trend(): { points: TrendPoint[]; line: string; area: string; yTicks: { y: number; label: number }[]; xTicks: TrendPoint[]; max: number } {
    const events = this.events;
    const p = this.period;
    const last = startOfDay(new Date(Math.min(p.until - 1, Date.now())));
    const days: string[] = [];
    for (let t = startOfDay(new Date(p.from)); t <= last; t = new Date(t.getFullYear(), t.getMonth(), t.getDate() + 1)) days.push(isoDay(t));
    const counts = new Map<string, number>();
    for (const e of events) counts.set(e.m.at.slice(0, 10), (counts.get(e.m.at.slice(0, 10)) ?? 0) + 1);
    const peak = Math.max(1, ...days.map((d) => counts.get(d) ?? 0));
    const step = peak <= 4 ? 1 : peak <= 10 ? 2 : peak <= 25 ? 5 : peak <= 50 ? 10 : Math.ceil(peak / 50) * 10;
    const max = Math.ceil(peak / step) * step;
    const { w, h, left, right, top, bottom } = TREND;
    const iw = w - left - right;
    const ih = h - top - bottom;
    const points = days.map((day, i) => ({
      day,
      count: counts.get(day) ?? 0,
      x: Math.round((left + (days.length > 1 ? (i / (days.length - 1)) * iw : iw / 2)) * 10) / 10,
      y: Math.round((top + ih - ((counts.get(day) ?? 0) / max) * ih) * 10) / 10,
    }));
    const line = points.map((pt) => `${pt.x},${pt.y}`).join(' ');
    const area = points.length ? `M${points[0].x},${top + ih} L${line.replace(/ /g, ' L')} L${points[points.length - 1].x},${top + ih} Z` : '';
    const yTicks = Array.from({ length: max / step + 1 }, (_, i) => ({ label: i * step, y: top + ih - ((i * step) / max) * ih }));
    const every = Math.max(1, Math.ceil(days.length / 7));
    const xTicks = points.filter((_, i) => (days.length - 1 - i) % every === 0);
    return { points, line, area, yTicks, xTicks, max };
  }

  /** Point under the pointer: the nearest day. */
  trendMove(event: PointerEvent, svg: Element): void {
    const box = svg.getBoundingClientRect();
    const x = ((event.clientX - box.left) / box.width) * TREND.w;
    const pts = this.trend.points;
    this.hoverDay = pts.reduce((best, pt) => (Math.abs(pt.x - x) < Math.abs(best.x - x) ? pt : best), pts[0]) ?? null;
  }

  get slices(): DonutSlice[] {
    const events = this.events;
    const total = events.length;
    const circ = 2 * Math.PI * 70;
    const gap = total ? 2 : 0;
    let offset = 0;
    return this.sources.map((s, i) => {
      const count = events.filter((e) => e.m.source === s.value).length;
      const len = total ? (count / total) * circ : 0;
      const slice = {
        short: s.short, value: s.value, color: SOURCE_COLORS[i], count, pct: total ? Math.round((count / total) * 1000) / 10 : 0,
        dash: `${Math.max(0, len - gap)} ${circ}`, offset: -offset,
      };
      offset += len;
      return slice;
    });
  }

  // ===== Map =====

  /** Map view: assets grouped by current location, placed at the location's map position (unknown locations: beside their site). */
  get mapZones(): MapZone[] {
    const key = this.summary.map((r) => `${r.asset.tag}@${r.current.place.name}`).join('|');
    if (this.mapCache?.key === key) return this.mapCache.zones;
    const groups = new Map<string, SummaryRow[]>();
    for (const r of this.summary) groups.set(r.current.place.name, [...(groups.get(r.current.place.name) ?? []), r]);
    let extra = 0;
    const zones = [...groups].map(([zone, rows]) => {
      const known = ZONE_POINTS.find((pt) => pt.zone.toLowerCase() === zone.toLowerCase());
      const site = known?.site ?? rows[0].asset.dto?.siteName ?? '';
      const centre = SITE_POINTS.find((pt) => pt.site === site) ?? SITE_POINTS[0];
      const n = extra++;
      return {
        zone,
        site: site || '—',
        lat: known?.lat ?? centre.lat - 0.0003 + (n % 3) * 0.0003,
        lng: known?.lng ?? centre.lng - 0.0003 + Math.floor(n / 3) * 0.0003,
        assets: rows.map((r) => ({
          tag: r.asset.tag,
          name: r.asset.name,
          since: r.current.m.at.replace('T', ' '),
          source: sourceShort(r.current.m.source),
          unverified: r.verify.status !== 'Verified',
        })),
      } as MapZone;
    });
    this.mapCache = { key, zones };
    return zones;
  }
  private mapCache: { key: string; zones: MapZone[] } | null = null;

  // ===== Filters & options =====

  private uniq(values: (string | null | undefined)[]): string[] {
    return [...new Set(values.filter((v): v is string => !!v && v !== '—'))].sort((a, b) => a.localeCompare(b));
  }

  get siteOptions(): string[] {
    return this.uniq(this.allEvents.map((e) => e.place.site));
  }

  get zoneOptions(): string[] {
    return this.uniq(this.allEvents.filter((e) => !this.siteFilter || e.place.site === this.siteFilter).map((e) => e.place.name));
  }

  get categoryOptions(): string[] {
    return this.uniq(this.assets.map((a) => a.category));
  }

  get typeOptions(): string[] {
    return this.uniq(this.assets.filter((a) => !this.categoryFilter || a.category === this.categoryFilter).map((a) => a.type));
  }

  get statusOptions(): string[] {
    return this.uniq(this.assets.map((a) => a.status));
  }

  get filtersActive(): boolean {
    return !!(this.rangeDays !== 7 || this.siteFilter || this.categoryFilter || this.typeFilter || this.zoneFilter || this.sourceFilter || this.statusFilter || this.search);
  }

  onFilter(): void {
    this.page = 0;
    this.selected.clear();
  }

  /** New date range: reloads (custom dates only when valid: To ≥ From, at most 31 days). */
  onRange(): void {
    if (this.rangeDays === -1 && !this.customPeriod()) {
      this.showToast('Pick a From and To date, at most 31 days apart.');
      return;
    }
    this.onFilter();
    this.reload();
  }

  onSite(): void {
    if (this.zoneFilter && !this.zoneOptions.includes(this.zoneFilter)) this.zoneFilter = '';
    this.onFilter();
  }

  onCategory(): void {
    if (this.typeFilter && !this.typeOptions.includes(this.typeFilter)) this.typeFilter = '';
    this.onFilter();
  }

  resetFilters(): void {
    const reload = this.rangeDays !== 7;
    this.rangeDays = 7;
    this.siteFilter = this.categoryFilter = this.typeFilter = this.zoneFilter = this.sourceFilter = this.statusFilter = this.search = '';
    this.onFilter();
    if (reload) this.reload();
  }

  setTab(t: Tab): void {
    this.tab = t;
    this.sortKey = 'last';
    this.sortAsc = false;
    this.onFilter();
  }

  sortBy(key: SortKey): void {
    this.sortAsc = this.sortKey === key ? !this.sortAsc : key === 'tag';
    this.sortKey = key;
    this.page = 0;
  }

  // ===== Paging & selection =====

  get total(): number {
    return this.tab === 'summary' ? this.summary.length : this.events.length;
  }

  get pageSummary(): SummaryRow[] {
    return this.summary.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageEvents(): LocationEvent[] {
    return this.sortedEvents.slice(this.page * this.pageSize, (this.page + 1) * this.pageSize);
  }

  get pageCount(): number {
    return Math.max(1, Math.ceil(this.total / this.pageSize));
  }

  /** Page numbers with gaps (-1) for long lists: 1 2 3 … 125. */
  get pageList(): number[] {
    const n = this.pageCount;
    if (n <= 7) return Array.from({ length: n }, (_, i) => i);
    const set = new Set([0, n - 1, this.page - 1, this.page, this.page + 1].filter((pg) => pg >= 0 && pg < n));
    if (this.page < 3) [1, 2].forEach((pg) => set.add(pg));
    const sorted = [...set].sort((a, b) => a - b);
    return sorted.flatMap((pg, i) => (i && pg - sorted[i - 1] > 1 ? [-1, pg] : [pg]));
  }

  get showingLabel(): string {
    const n = this.total;
    const noun = this.tab === 'summary' ? 'assets' : 'changes';
    if (this.loading && !n) return 'Loading…';
    return n ? `Showing ${this.page * this.pageSize + 1} – ${Math.min(n, (this.page + 1) * this.pageSize)} of ${n} ${noun}` : `No ${noun} match the filters`;
  }

  goPage(pg: number): void {
    this.page = Math.min(this.pageCount - 1, Math.max(0, pg));
  }

  private get pageKeys(): string[] {
    return this.tab === 'summary' ? this.pageSummary.map((r) => r.asset.tag) : this.pageEvents.map((e) => e.key);
  }

  get allOnPageSelected(): boolean {
    const keys = this.pageKeys;
    return keys.length > 0 && keys.every((k) => this.selected.has(k));
  }

  toggleAll(): void {
    const on = !this.allOnPageSelected;
    for (const k of this.pageKeys) on ? this.selected.add(k) : this.selected.delete(k);
  }

  toggle(key: string): void {
    this.selected.has(key) ? this.selected.delete(key) : this.selected.add(key);
  }

  // ===== trackBy =====

  byAsset = (_: number, r: SummaryRow) => r.asset.tag;
  byKey = (_: number, e: LocationEvent) => e.key;
  bySlice = (_: number, s: DonutSlice) => s.short;
  byDay = (_: number, pt: TrendPoint) => pt.day;

  // ===== Display helpers =====

  fmtDwell(min: number | null): string {
    if (min === null) return '—';
    const d = Math.floor(min / 1440);
    const h = Math.floor((min % 1440) / 60);
    const m = min % 60;
    return d ? `${d}d ${h}h` : h ? `${h}h ${m}m` : `${m}m`;
  }

  fmtStamp(at: string): string {
    return `${this.fmtDate(at)} ${at.slice(11)}`;
  }

  fmtDate(at: string): string {
    return parseLocal(at).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  fmtShort(day: string): string {
    return parseLocal(day).toLocaleDateString('en-GB', { day: '2-digit', month: 'short' });
  }

  statusClass(s: string): string {
    const v = s.toLowerCase();
    return v === 'active' ? 'st-green' : /dispos|retir|lost|stolen/.test(v) ? 'st-red' : /storage|checked out/.test(v) ? 'st-gray' : 'st-amber';
  }

  sourceClass(source: string): string {
    return 'src-' + sourceShort(source).toLowerCase().replace(/\W/g, '');
  }

  icon(key: string): typeof Box {
    return this.typeIcons[key] ?? Box;
  }

  // ===== Actions =====

  open(tag: string): void {
    this.menuOpen = '';
    this.router.navigate([], { queryParams: { tag } });
  }

  openDetails(tag: string): void {
    this.router.navigate(['/assets/overview'], { queryParams: { tag } });
  }

  toggleMenu(name: string, event: Event): void {
    event.stopPropagation();
    this.menuOpen = this.menuOpen === name ? '' : name;
  }

  openForm(tag = ''): void {
    this.menuOpen = '';
    this.formError = '';
    this.form = { tag, location: '', movement: 'In', at: stamp(new Date()), source: 'Manual Update', remarks: '' };
  }

  get formCurrent(): string {
    const tag = this.form?.tag;
    if (!tag) return '';
    const cur = this.allEvents.find((e) => e.asset.tag === tag);
    return cur ? `${cur.place.name} since ${cur.m.at.replace('T', ' ')}` : 'No location recorded yet';
  }

  /** Records the movement as a location event (Tracking service). */
  saveForm(): void {
    const f = this.form;
    if (!f) return;
    const asset = this.assetByTag(f.tag);
    if (!asset) return void (this.formError = 'Choose the asset.');
    const location = f.location.trim();
    if (!location || !f.at) return void (this.formError = 'Choose the new location and the date and time.');
    this.saving = true;
    this.formError = '';
    this.api
      .record({ tag: asset.tag, name: asset.name }, { at: f.at, location, movement: f.movement, source: f.source, remarks: f.remarks.trim() || 'Location updated' })
      .subscribe({
        next: (created) => {
          this.saving = false;
          this.raw = [...this.raw, created];
          this.form = null;
          this.rebuild();
          this.showToast(`${asset.tag} moved to ${location}.`);
        },
        error: (err) => {
          this.saving = false;
          this.formError = err?.error?.detail || err?.error?.title || err?.error?.message || 'Could not save the movement.';
        },
      });
  }

  async export(): Promise<void> {
    const XLSX = await import('xlsx');
    this.menuOpen = '';
    const book = XLSX.utils.book_new();
    if (this.tab === 'summary') {
      const rows = this.summary.filter((r) => !this.selected.size || this.selected.has(r.asset.tag));
      const data = rows.map((r) => ({
        'Asset ID': r.asset.tag, 'Asset Name': r.asset.name, 'Asset Type': r.asset.type, Category: r.asset.category, Site: r.current.place.site,
        'Current Location': r.current.place.name, 'Previous Location': r.previous || '—', 'Last Movement': r.current.m.at.replace('T', ' '),
        Source: sourceShort(r.current.m.source), 'Last Detected': r.lastDetected.replace('T', ' '), Tracker: r.online ? 'Online' : 'Offline (last known location)',
        Verification: r.verify.status, 'Verification Rule': r.verify.rule, Status: r.asset.status, 'Location Changes': r.changes,
      }));
      XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(data), 'Asset Summary');
    } else {
      const rows = this.sortedEvents.filter((e) => !this.selected.size || this.selected.has(e.key));
      const data = rows.map((e) => ({
        'Date & Time': e.m.at.replace('T', ' '), 'Asset ID': e.asset.tag, 'Asset Name': e.asset.name, From: e.from || '—', To: e.place.name, Site: e.place.site,
        'Movement Type': e.m.movement, Source: sourceShort(e.m.source), Verification: this.verificationOf(e).status, Remarks: e.m.remarks, 'Dwell Time': this.fmtDwell(e.dwell), 'Recorded By': e.m.by,
      }));
      XLSX.utils.book_append_sheet(book, XLSX.utils.json_to_sheet(data), 'Location Changes');
    }
    XLSX.writeFile(book, `Location_History_${this.tab === 'summary' ? 'Assets' : 'Changes'}_${isoDay(new Date())}.xlsx`);
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.menuOpen = '';
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.menuOpen = '';
    this.form = null;
    this.detailTag = '';
  }

  private showToast(message: string): void {
    pushToast(message);
  }
}
