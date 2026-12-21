/**
 * STATIC DEMO: the Dashboard service's responses, derived from the shared sample dataset (shared-ui sample-data.ts):
 * 3 sites, 60 assets (25 with an IoT tag), gateways, zones. Every response is computed from those assets so the KPIs,
 * donuts, maps and drill-downs agree with the Asset List, Maintenance, Inspection and Disposal pages.
 * Everything is read through mockOnly(): in dataMode 'api' the register is empty and every widget shows its empty state.
 * Times are relative to when the page loads, so "last seen", alerts and location updates always look current.
 */
import type {
  AllSitesAssets,
  AssetAging,
  AssetDashboardCategories,
  AssetDashboardKpis,
  AssetDashboardLocations,
  AssetPerformanceSummary,
  AssetStatusCounts,
  AssetTypeOption,
  ConnectedAssetDetail,
  DashboardAlert,
  DashboardFilters,
  DeviceConnectivity,
  EventsTimeline,
  EventsTimelinePoint,
  FirmwareStatus,
  HealthScores,
  InsightAsset,
  InsightAssetList,
  InsightEndpoint,
  KpiMetric,
  LocationUpdates,
  MaintenanceDue,
  SensorsAttention,
  SiteDetail,
  SiteOption,
  TopSite,
  UtilizationByType,
} from './dashboard';
import { SAMPLE_ASSETS, SAMPLE_SITES, SAMPLE_WORK_ORDERS, SampleAsset, SampleSite, mockOnly } from 'shared-ui';
import type { AssetRegistrationDetail, AssetRegistrationList, AssetRegistrationListItem } from '../../shared/asset-quick-view/quick-view';

export type NetworkStatus = 'Online' | 'Idle' | 'Offline' | 'Unknown';

/** A site of the sample dataset (name, code, city, map colour, gateways, repeaters, zones). */
export type DemoSite = SampleSite;

/** An asset of the sample dataset; `device` is the IoT tag, null when the asset has no tracker. */
export type DemoAsset = SampleAsset;

const NOW = new Date();
const DAY = 86_400_000;
const pad = (n: number) => String(n).padStart(2, '0');
const isoDay = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
/** ISO date-time `minutes` before now. */
const ago = (minutes: number) => new Date(NOW.getTime() - minutes * 60_000).toISOString();
const round1 = (v: number) => Math.round(v * 10) / 10;
const pct = (n: number, total: number) => (total ? round1((n / total) * 100) : 0);

export const LATEST_FIRMWARE_VERSION = 'v4.2.1';

export const DEMO_SITES: DemoSite[] = mockOnly(() => [...SAMPLE_SITES], []);

export const DEMO_ASSETS: DemoAsset[] = mockOnly(() => [...SAMPLE_ASSETS], []);

/** Types of asset that move around the site (the IoT overview's movement, geofence and dwell alerts). */
const MOBILE_TYPES = ['Trolley', 'Forklift', 'Pallet Jack'];

function round6(v: number): number {
  return Math.round(v * 1e6) / 1e6;
}

export const siteOf = (a: DemoAsset): DemoSite => DEMO_SITES.find((s) => s.id === a.siteId)!;
export const locationPath = (a: DemoAsset) => [siteOf(a).name, a.building, a.floor, a.zone, a.room].filter(Boolean).join(' / ');
export const networkOf = (a: DemoAsset): NetworkStatus => a.device?.network ?? 'Unknown';

/** Minutes since the asset's tag last reported: online tags report every few minutes, offline ones went quiet days ago. */
function minutesSinceSeen(a: DemoAsset, i: number): number {
  switch (a.device?.network) {
    case 'Online': return 1 + ((i * 7) % 9);
    case 'Idle': return 45 + i * 11;
    case 'Offline': return 2 * 1440 + i * 97;
    default: return 0;
  }
}

/** Deterministic pseudo-random 0..1 for a pair of integers. */
function noise(a: number, b: number): number {
  let s = (a * 374761393 + b * 668265263) >>> 0;
  s = Math.imul(s ^ (s >>> 13), 1274126177) >>> 0;
  return ((s ^ (s >>> 16)) >>> 0) / 4294967296;
}

// ===== Responses of the Dashboard service =====

function connectedDetail(a: DemoAsset, i: number, days: number): ConnectedAssetDetail {
  return {
    assetRegistrationId: a.registrationId,
    assetTag: a.tag,
    assetName: a.name,
    assetType: a.type,
    siteName: siteOf(a).name,
    assetStatus: a.status,
    networkStatus: networkOf(a),
    gatewayId: a.device!.gateway,
    firstSeenAt: `${a.purchaseDate}T10:00:00Z`,
    lastSeenAt: ago(minutesSinceSeen(a, i)),
    readingCount: Math.round((a.device!.network === 'Offline' ? 180 : a.device!.network === 'Idle' ? 640 : 1440) * days * (0.8 + noise(i, days) * 0.4)),
  };
}

const metric = (value: number, percent: number | null, changePercent: number | null, note: string): KpiMetric => ({ value, percent, changePercent, note });

export function demoKpis(days: number, filters: DashboardFilters = {}): AssetDashboardKpis {
  const connected = DEMO_ASSETS.map((a, i) => ({ a, i })).filter(({ a }) => !!a.device && inSites(a, filters));
  const total = DEMO_ASSETS.filter((a) => inSites(a, filters)).length;
  const online = connected.filter(({ a }) => a.device!.network === 'Online').length;
  const reporting = connected.filter(({ a }) => a.device!.network !== 'Offline');
  const located = reporting.length;
  const fresh = reporting.filter(({ a, i }) => minutesSinceSeen(a, i) <= 60).length;
  const alerts = demoAlertsSince(days).filter((x) => inSites(DEMO_ASSETS.find((y) => y.tag === x.tag), filters) && inDates(x.at, filters)).length;
  const scale = days <= 7 ? 1 : days <= 30 ? 2.4 : 5.1;
  return {
    days,
    from: new Date(NOW.getTime() - days * DAY).toISOString(),
    to: NOW.toISOString(),
    totalAssets: total,
    connectedAssets: metric(connected.length, pct(connected.length, total), round1(6.7 * scale / 2), `${connected.length} of ${total} assets have a tracker`),
    onlineNow: metric(online, pct(online, connected.length), round1(2.1 * scale / 2), 'Reported in the last 10 minutes'),
    alerts: metric(alerts, null, round1(-8.3 * scale / 2), `Alerts raised in the last ${days} days`),
    coverage: metric(located, pct(located, connected.length), round1(1.4 * scale / 2), 'Connected assets with a known position'),
    dataFreshness: metric(fresh, pct(fresh, reporting.length), round1(-0.9 * scale / 2), 'Reporting assets updated within the last hour'),
    connectedAssetDetails: connected.map(({ a, i }) => connectedDetail(a, i, days)),
  };
}

export function demoPerformanceSummary(datePreset: string, filters: DashboardFilters = {}): AssetPerformanceSummary {
  const live = DEMO_ASSETS.filter((a) => a.status !== 'Disposed' && inSites(a, filters));
  const avg = (vals: number[]) => round1(vals.reduce((s, v) => s + v, 0) / (vals.length || 1));
  const health = avg(live.map((a) => a.health));
  const prevHealth = avg(live.map((a) => a.prevHealth));
  const running = live.filter((a) => a.status === 'Active' || a.status === 'Checked Out');
  // book value: straight-line depreciation over 8 years down to a 10% floor; the previous value adds back one month of it
  const ageYears = (a: DemoAsset) => (NOW.getTime() - new Date(a.purchaseDate).getTime()) / (365.25 * DAY);
  const bookValue = live.reduce((s, a) => s + a.cost * Math.max(0.1, 1 - ageYears(a) / 8), 0);
  const monthlyDep = live.reduce((s, a) => s + (ageYears(a) < 7.2 ? a.cost / 96 : 0), 0);
  const label = `vs previous ${datePreset.replace(/^Last\s+/i, '')}`;
  const kpi = (value: number, previousValue: number, format: string, changeUnit: 'percent' | 'points') => {
    const change = changeUnit === 'points' ? round1(value - previousValue) : (previousValue ? round1(((value - previousValue) / previousValue) * 100) : 0);
    return { value, format, previousValue, change, changeUnit, trend: change > 0 ? 'up' : change < 0 ? 'down' : 'flat', comparisonLabel: label };
  };
  return {
    generatedAt: NOW.toISOString(),
    data: {
      totalAssets: kpi(live.length, Math.max(0, live.length - 1), 'number', 'percent'),
      averageHealthScore: kpi(health, prevHealth, 'score', 'points'),
      utilizationRate: kpi(avg(running.map((a) => a.utilization)), 61.2, 'percent', 'points'),
      availability: kpi(pct(running.length, live.length), 82.4, 'percent', 'points'),
      mtbf: kpi(1462, 1388, 'hours', 'percent'),
      mttr: kpi(6.4, 7.1, 'hours', 'percent'),
      lifecycleValue: kpi(Math.round(bookValue), Math.round(bookValue + monthlyDep), 'currency', 'percent'),
    },
  };
}

function insightAsset(a: DemoAsset): InsightAsset {
  return {
    assetRegistrationId: a.registrationId,
    assetTag: a.tag,
    assetName: a.name,
    category: a.category,
    subCategory: a.subCategory,
    assetType: a.type,
    criticality: a.criticality,
    assetStatus: a.status,
    siteId: a.siteId,
    siteName: siteOf(a).name,
    locationPath: locationPath(a),
    custodianName: a.custodian || null,
    custodianDepartment: a.department || null,
    documentCount: a.documents.length,
  };
}

const STATUS_ORDER: DemoAsset['status'][] = ['Active', 'Under Maintenance', 'In Repair', 'Checked Out', 'In Storage', 'Disposed'];

export function demoStatusCounts(status?: string, includeAssets = true, filters: DashboardFilters = {}): AssetStatusCounts {
  const scoped = DEMO_ASSETS.filter((a) => inSites(a, filters));
  const total = scoped.length;
  const statuses = STATUS_ORDER.map((s) => {
    const list = scoped.filter((a) => a.status === s);
    return { status: s as string, count: list.length, percent: pct(list.length, total), assets: includeAssets ? list.map(insightAsset) : [] };
  }).filter((s) => s.count > 0 && (!status || s.status.toLowerCase() === status.toLowerCase()));
  return { totalAssets: total, totalStatuses: statuses.length, statuses };
}

export function demoAssetTypes(): AssetTypeOption[] {
  const seen = new Map<string, AssetTypeOption>();
  for (const a of DEMO_ASSETS) {
    if (seen.has(a.type)) continue;
    const n = seen.size + 1;
    seen.set(a.type, {
      id: `type-${String(n).padStart(3, '0')}`,
      assetTypeName: a.type,
      code: `AT-${String(n).padStart(3, '0')}`,
      category: { id: `cat-${a.category.toLowerCase().replace(/[^a-z]+/g, '-')}`, name: a.category },
      status: 'Active',
      isDeleted: false,
    });
  }
  return [...seen.values()];
}

export function demoSites(): SiteOption[] {
  return DEMO_SITES.map((s) => ({
    id: s.id, siteName: s.name, code: s.code, siteType: s.type, city: s.city, country: s.country,
    latitude: s.lat, longitude: s.lng, status: 'Active', isDeleted: false,
  }));
}

function topSite(s: DemoSite): TopSite {
  const list = DEMO_ASSETS.filter((a) => a.siteId === s.id);
  const count = (n: NetworkStatus) => list.filter((a) => networkOf(a) === n).length;
  return {
    siteId: s.id, siteName: s.name, siteCode: s.code, totalAssets: list.length,
    onlinePercent: pct(count('Online'), list.length),
    online: count('Online'), idle: count('Idle'), offline: count('Offline'), unknown: count('Unknown'),
  };
}

export function demoLocations(top?: number, filters: DashboardFilters = {}): AssetDashboardLocations {
  const sites = DEMO_SITES.filter((s) => !filters.siteIds || filters.siteIds.includes(s.id)).map(topSite).sort((a, b) => b.totalAssets - a.totalAssets);
  const legend: Record<string, number> = { Online: 0, Idle: 0, Offline: 0, Unknown: 0 };
  for (const a of DEMO_ASSETS.filter((x) => inSites(x, filters))) legend[networkOf(a)]++;
  return { pins: [], legend, assetsWithoutCoordinates: 0, topSites: top ? sites.slice(0, top) : sites, totalSites: sites.length };
}

/** The asset is at one of the sites in scope (the site chosen in the app header); every asset when none is set. */
export function inSites(a: DemoAsset | undefined, f: DashboardFilters = {}): boolean {
  return !f.siteIds || (!!a && f.siteIds.includes(a.siteId));
}

/** The date (ms, ISO or local "yyyy-MM-ddTHH:mm") is in the header's date range; always true without one. */
export function inDates(date: string | number | null | undefined, f: DashboardFilters = {}): boolean {
  if (!f.dateRange || date === null || date === undefined) return true;
  const t = typeof date === 'number' ? date : new Date(date).getTime();
  return isNaN(t) || (t >= f.dateRange[0] && t < f.dateRange[1]);
}

/** The asset matches the dashboard's Site / Asset Type / network Status filters. */
export function inFilters(a: DemoAsset, f: DashboardFilters = {}): boolean {
  return inSites(a, f) && (!f.siteId || a.siteId === f.siteId) && (!f.assetType || a.type === f.assetType) && (!f.status || networkOf(a).toLowerCase() === f.status.toLowerCase());
}

export function demoSiteDetail(siteId: string, filters: DashboardFilters = {}): SiteDetail | null {
  const s = DEMO_SITES.find((x) => x.id === siteId);
  if (!s) return null;
  const t = topSite(s);
  const list = DEMO_ASSETS.map((a, i) => ({ a, i })).filter(({ a }) => a.siteId === siteId && inFilters(a, filters));
  const statuses = (['Online', 'Idle', 'Offline', 'Unknown'] as NetworkStatus[])
    .map((n) => {
      const rows = list.filter(({ a }) => networkOf(a) === n);
      return {
        status: n as string,
        count: rows.length,
        assets: rows.map(({ a, i }) => ({
          assetRegistrationId: a.registrationId, assetTag: a.tag, assetName: a.name, assetType: a.type, assetStatus: a.status,
          buildingName: a.building, floorName: a.floor, zoneName: a.zone, locationPath: locationPath(a),
          latitude: a.lat, longitude: a.lng, networkStatus: n, gatewayId: a.device?.gateway ?? null,
          lastSeenAt: a.device ? ago(minutesSinceSeen(a, i)) : null,
        })),
      };
    })
    .filter((x) => x.count > 0);
  return {
    siteId: s.id, siteName: s.name, siteCode: s.code, siteType: s.type, city: s.city, country: s.country,
    totalAssets: filtered(filters) ? list.length : t.totalAssets, onlinePercent: t.onlinePercent, statuses,
  };
}

const filtered = (f: DashboardFilters) => !!(f.siteId || f.assetType || f.status);

export function demoInsightAssets(endpoint: InsightEndpoint, filters: DashboardFilters = {}): InsightAssetList {
  const pick: Record<InsightEndpoint, (a: DemoAsset) => boolean> = {
    'critical-assets': (a) => a.criticality === 'Critical',
    'assets-without-custodian': (a) => !a.custodian,
    'assets-without-documents': (a) => !a.documents.length,
  };
  const scoped = DEMO_ASSETS.filter((a) => inSites(a, filters));
  const assets = scoped.filter(pick[endpoint]).map(insightAsset);
  return { count: assets.length, totalAssets: scoped.length, assets };
}

export function demoCategories(filters: DashboardFilters = {}): AssetDashboardCategories {
  const scoped = DEMO_ASSETS.filter((a) => inSites(a, filters));
  const total = scoped.length;
  const names = [...new Set(scoped.map((a) => a.category))];
  const categories = names
    .map((category) => {
      const list = scoped.filter((a) => a.category === category);
      const subs = [...new Set(list.map((a) => a.subCategory))].map((subCategory) => ({ subCategory, count: list.filter((a) => a.subCategory === subCategory).length }));
      return { category, count: list.length, percent: pct(list.length, total), subCategories: subs.sort((a, b) => b.count - a.count) };
    })
    .sort((a, b) => b.count - a.count || a.category.localeCompare(b.category));
  return { totalAssets: total, categories };
}

export function demoDeviceConnectivity(days: number, filters: DashboardFilters = {}): DeviceConnectivity {
  const devices = DEMO_ASSETS.filter((a) => !!a.device && inSites(a, filters));
  const total = devices.length;
  const bands = (['Online', 'Idle', 'Offline', 'Unknown'] as NetworkStatus[]).map((name) => {
    const count = devices.filter((a) => a.device!.network === name).length;
    return { name: name as string, count, percent: pct(count, total) };
  });
  void days; // the fleet's current state; the period only changes the KPIs' comparisons
  return { total, centrePercent: bands[0].percent, bands };
}

// ===== Location updates (tag moves between gateways) =====

/** Moves of one asset's tag on the day `dayAgo` days back (0 = today); vehicles move all day, fixed assets rarely. */
function movesOn(a: DemoAsset, index: number, dayAgo: number): number {
  if (!a.device) return 0;
  const r = noise(index + 11, dayAgo + 3);
  if (a.device.network === 'Offline') return dayAgo < 2 ? 0 : r < 0.15 ? 1 : 0;
  if (MOBILE_TYPES.includes(a.type)) return a.device.network === 'Idle' ? Math.floor(r * 3) : 9 + Math.floor(r * 16);
  return r < 0.22 ? 1 + Math.floor(r * 6) : 0;
}

export function demoLocationUpdates(days: number, filters: DashboardFilters = {}): LocationUpdates {
  const today = new Date(NOW.getFullYear(), NOW.getMonth(), NOW.getDate());
  const from = new Date(today.getTime() - (days - 1) * DAY);
  const to = new Date(today.getTime() + DAY);
  const tags = DEMO_ASSETS.map((a, i) => ({ a, i }))
    .filter(({ a }) => !!a.device)
    .filter(({ a }) => inFilters(a, filters))
    .map(({ a, i }) => {
      let count = 0;
      let lastDay = -1;
      for (let d = days - 1; d >= 0; d--) {
        // days outside the header's date range have no moves
        const n = inDates(today.getTime() - d * DAY, filters) ? movesOn(a, i, d) : 0;
        count += n;
        if (n) lastDay = d;
      }
      const site = siteOf(a);
      const gws = [...site.gateways, ...site.repeaters];
      const other = gws.length > 1 ? gws[(gws.indexOf(a.device!.gateway) + 1) % gws.length] : a.device!.gateway;
      const at = lastDay < 0 ? null : new Date(today.getTime() - lastDay * DAY + (7 + Math.floor(noise(i, lastDay) * 10)) * 3_600_000);
      const capped = at && at > NOW ? new Date(NOW.getTime() - 20 * 60_000) : at;
      const near = (v: number, k: number) => round6(v + (noise(i, k) - 0.5) * 0.0016);
      return {
        tagId: a.tag,
        count,
        lastChangedAt: capped ? capped.toISOString() : null,
        lastFromGatewayId: count ? other : null,
        lastToGatewayId: count ? a.device!.gateway : null,
        lastFromLatitude: count ? near(site.lat, 1) : null,
        lastFromLongitude: count ? near(site.lng, 2) : null,
        lastToLatitude: count ? a.lat : null,
        lastToLongitude: count ? a.lng : null,
      };
    })
    .filter((t) => t.count > 0)
    .sort((x, y) => y.count - x.count);
  return {
    days,
    // local midnights, so from.slice(0, 10) is the local day the window starts on
    from: `${isoDay(from)}T00:00:00`,
    to: `${isoDay(to)}T00:00:00`,
    totalCount: tags.reduce((s, t) => s + t.count, 0),
    tagCount: tags.length,
    tags,
  };
}

// ===== Asset registrations (Quick View) =====

export function demoRegistrations(pageSize: number, search?: string, filters: DashboardFilters = {}): AssetRegistrationList {
  const term = (search ?? '').trim().toLowerCase();
  const items: AssetRegistrationListItem[] = DEMO_ASSETS.filter((a) => inSites(a, filters))
    .sort((a, b) => b.createdAt.localeCompare(a.createdAt))
    .filter((a) => !term || [a.tag, a.name, a.type, a.category, siteOf(a).name].some((v) => v.toLowerCase().includes(term)))
    .map((a) => ({
      id: a.registrationId, assetRegistrationId: a.registrationId, assetName: a.name, assetTag: a.tag, imageUrl: a.image,
      category: a.category, assetType: a.type, siteName: siteOf(a).name, status: a.status, criticality: a.criticality, createdAt: a.createdAt,
    }));
  return { items: items.slice(0, pageSize), totalCount: items.length, page: 1, pageSize };
}

export function demoRegistration(assetRegistrationId: string): AssetRegistrationDetail | null {
  const a = DEMO_ASSETS.find((x) => x.registrationId === assetRegistrationId);
  if (!a) return null;
  const docs = a.documents.map((name) => ({ fileName: name, url: `/assets/documents?tag=${encodeURIComponent(a.tag)}` }));
  return {
    id: a.registrationId,
    assetRegistrationId: a.registrationId,
    basicInformation: {
      assetName: a.name, assetTag: a.tag, model: a.model, manufacturer: a.manufacturer, serialNumber: a.serial,
      status: a.status, condition: a.condition, criticality: a.criticality, images: [a.image],
    },
    classification: {
      category: a.category, subCategory: a.subCategory, assetType: a.type, assetSubType: null, criticality: a.criticality,
      department: a.department, lifecycleStage: a.status === 'Disposed' ? 'Disposed' : 'In Operation',
      maintenanceFrequency: a.every[0], maintenanceFrequencyUnit: a.every[1],
      lastMaintenanceDate: a.lastService || null, nextMaintenanceDate: a.nextService || null,
    },
    locationAssignment: {
      location: { siteName: siteOf(a).name, buildingName: a.building, floorName: a.floor, zoneName: a.zone, roomName: a.room, locationPath: locationPath(a) },
      assignment: { custodianDepartment: a.department, assignedToName: a.custodian || null, responsibleTeam: `${a.department} Team`, costCenter: `CC-${a.department.slice(0, 3).toUpperCase()}-01` },
    },
    purchaseWarranty: {
      purchase: { manufacturer: a.manufacturer, supplierVendor: a.vendor, purchaseDate: a.purchaseDate, purchaseCost: a.cost, totalCost: Math.round(a.cost * 1.05), currency: 'INR' },
      documents: docs.slice(0, 3),
      warranty: { warrantyEndDate: a.warrantyEnd, serviceProvider: a.vendor },
    },
    additionalInformation: {
      operational: { lastMaintenanceDate: a.lastService || null, nextMaintenanceDate: a.nextService || null, maintenanceFrequency: a.every[0], maintenanceFrequencyUnit: a.every[1] },
      attachments: docs.slice(3),
    },
    createdAt: a.createdAt,
    updatedAt: `${a.lastService || a.purchaseDate}T14:30:00Z`,
  };
}

// ===== IoT alerts (shared by the KPIs and the IoT overview) =====

export type DemoAlertSeverity = 'Critical' | 'Warning' | 'Info';
export type DemoAlertStatus = 'Open' | 'Acknowledged' | 'In Progress' | 'Resolved';
export interface DemoAlert {
  id: string;
  /** yyyy-MM-ddTHH:mm, local time */
  at: string;
  tag: string;
  event: string;
  severity: DemoAlertSeverity;
  status: DemoAlertStatus;
}

const EVENTS: { event: string; severity: DemoAlertSeverity; types?: string[] }[] = [
  { event: 'Vibration High', severity: 'Critical', types: MOBILE_TYPES },
  { event: 'Temperature High', severity: 'Warning' },
  { event: 'Geofence Breach', severity: 'Critical', types: MOBILE_TYPES },
  { event: 'Sensor Offline', severity: 'Warning' },
  { event: 'Zone Dwell Exceeded', severity: 'Warning', types: MOBILE_TYPES },
  { event: 'Battery Low', severity: 'Info' },
  { event: 'Unauthorized Movement', severity: 'Critical', types: MOBILE_TYPES },
  { event: 'Signal Lost', severity: 'Warning' },
];

const localStamp = (d: Date) => `${isoDay(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}`;

function buildAlerts(): DemoAlert[] {
  const devices = DEMO_ASSETS.filter((a) => !!a.device);
  if (!devices.length) return [];
  // assets in poor health raise most of the alerts
  const weighted = devices.flatMap((a) => Array.from({ length: a.health < 50 ? 5 : a.health < 70 ? 3 : 1 }, () => a));
  const out: DemoAlert[] = [];
  for (let i = 0; i < 96; i++) {
    const a = weighted[Math.floor(noise(i, 1) * weighted.length)];
    const options = EVENTS.filter((e) => !e.types || e.types.includes(a.type));
    const e = options[Math.floor(noise(i, 2) * options.length)];
    const ageMin = i < 34 ? noise(i, 3) * 30 * 1440 : 30 * 1440 + noise(i, 3) * 60 * 1440;
    const at = new Date(NOW.getTime() - ageMin * 60_000);
    const r = noise(i, 4);
    const status: DemoAlertStatus = ageMin > 7 * 1440 ? (r < 0.85 ? 'Resolved' : 'Acknowledged') : r < 0.45 ? 'Open' : r < 0.75 ? 'Acknowledged' : 'In Progress';
    out.push({ id: `ALT-${9000 + i}`, at: localStamp(at), tag: a.tag, event: e.event, severity: e.severity, status });
  }
  return out.sort((x, y) => y.at.localeCompare(x.at));
}

export const DEMO_ALERTS: DemoAlert[] = buildAlerts();

export function demoAlertsSince(days: number): DemoAlert[] {
  const since = localStamp(new Date(NOW.getTime() - days * DAY));
  return DEMO_ALERTS.filter((a) => a.at >= since);
}

/** ISO date-time the asset's tag last reported; null when it has no tracker. */
export function demoLastSeenIso(a: DemoAsset): string | null {
  return a.device ? ago(minutesSinceSeen(a, DEMO_ASSETS.indexOf(a))) : null;
}

// ===== IoT & Tracking Overview / Asset Overview widgets =====

const TRACKED = DEMO_ASSETS.filter((a) => !!a.device);

/** Id of the tracker on the asset (DEV-00001...). */
export const deviceIdOf = (a: DemoAsset): string | null => (a.device ? `DEV-${String(TRACKED.indexOf(a) + 1).padStart(5, '0')}` : null);

/** Tracker hardware on the asset. */
function trackerModel(a: DemoAsset): string {
  // two tag models: Bluetooth (BLE) tags on the odd-numbered assets, ultra-wideband (UWB) tags on the even ones
  return a.id % 2 ? 'BLE Asset Tag BT-120' : 'UWB Asset Tag PT-300';
}

const healthBandOf = (h: number): string => (h >= 70 ? 'Healthy' : h >= 40 ? 'Warning' : 'Critical');

export function demoHealthScores(filters: DashboardFilters = {}): HealthScores {
  const list = DEMO_ASSETS.filter((a) => inFilters(a, filters));
  const total = list.length;
  const bands = ['Healthy', 'Warning', 'Critical', 'Unknown'].map((name) => {
    const count = list.filter((a) => healthBandOf(a.health) === name).length;
    return { name, count, percent: pct(count, total) };
  });
  return { total, centrePercent: bands[0].percent, bands };
}

export function demoFirmware(filters: DashboardFilters = {}): FirmwareStatus {
  const devices = TRACKED.filter((a) => inFilters(a, filters));
  const models = [...new Set(devices.map(trackerModel))]
    .map((deviceModel) => {
      const list = devices.filter((a) => trackerModel(a) === deviceModel);
      return { deviceModel, latestVersion: LATEST_FIRMWARE_VERSION, devices: list.length, onLatest: list.filter((a) => a.device!.firmware === LATEST_FIRMWARE_VERSION).length };
    })
    .sort((a, b) => b.devices - a.devices);
  const onLatest = models.reduce((s, m) => s + m.onLatest, 0);
  return { totalDevices: devices.length, onLatest, percent: pct(onLatest, devices.length), devicesWithoutFirmwareInfo: 0, models };
}

export function demoUtilization(days: number, filters: DashboardFilters = {}): UtilizationByType {
  const devices = TRACKED.filter((a) => inFilters(a, filters));
  const hours = days * 24;
  // share of the period running / powered but idle; the rest of the time the asset was off
  const running = (a: DemoAsset, k: number) => {
    const n = a.device!.network;
    const u = n === 'Online' ? a.utilization : n === 'Idle' ? Math.min(a.utilization, 12) : 0;
    return Math.min(100, u * (0.94 + noise(k, days) * 0.12));
  };
  const idle = (a: DemoAsset, k: number) => {
    const n = a.device!.network;
    return n === 'Online' ? (100 - running(a, k)) * 0.45 : n === 'Idle' ? 70 : 0;
  };
  const items = [...new Set(devices.map((a) => a.type))]
    .map((assetType) => {
      const list = devices.filter((a) => a.type === assetType);
      const run = list.reduce((s, a) => s + (running(a, DEMO_ASSETS.indexOf(a)) / 100) * hours, 0);
      const idl = list.reduce((s, a) => s + (idle(a, DEMO_ASSETS.indexOf(a)) / 100) * hours, 0);
      const cap = list.length * hours;
      return { assetType, assetCount: list.length, runningHours: Math.round(run), idleHours: Math.round(idl), runningPercent: pct(run, cap), idlePercent: pct(idl, cap) };
    })
    .sort((a, b) => b.runningPercent - a.runningPercent);
  const cap = devices.length * hours;
  return {
    days,
    overallRunningPercent: pct(items.reduce((s, i) => s + i.runningHours, 0), cap),
    overallIdlePercent: pct(items.reduce((s, i) => s + i.idleHours, 0), cap),
    items,
  };
}

export function demoEventsTimeline(days: number, filters: DashboardFilters = {}): EventsTimeline {
  const today = new Date(NOW.getFullYear(), NOW.getMonth(), NOW.getDate());
  const scoped = TRACKED.filter((a) => inFilters(a, filters));
  const share = TRACKED.length ? scoped.length / TRACKED.length : 0;
  const tags = new Set(scoped.map((a) => a.tag));
  const alerts = DEMO_ALERTS.filter((x) => tags.has(x.tag));
  const points: EventsTimelinePoint[] = Array.from({ length: days }, (_, i) => {
    const dayAgo = days - 1 - i;
    const date = isoDay(new Date(today.getTime() - dayAgo * DAY));
    const dayAlerts = alerts.filter((x) => x.at.startsWith(date));
    return {
      date,
      telemetryData: Math.round((1300 + Math.sin(dayAgo / 3) * 90 + noise(dayAgo, 8) * 160) * share),
      locationUpdates: DEMO_ASSETS.reduce((s, a, k) => s + (tags.has(a.tag) ? movesOn(a, k, dayAgo) : 0), 0),
      geofenceEvents: dayAlerts.filter((x) => x.event === 'Geofence Breach').length + Math.floor(noise(dayAgo, 9) * 4 * share),
      alerts: dayAlerts.length,
    };
  }).filter((p) => inDates(p.date + 'T00:00', filters)); // only the days in the header's date range
  const sum = (k: keyof Omit<EventsTimelinePoint, 'date'>) => points.reduce((s, p) => s + p[k], 0);
  return {
    days,
    totals: { date: '', telemetryData: sum('telemetryData'), locationUpdates: sum('locationUpdates'), geofenceEvents: sum('geofenceEvents'), alerts: sum('alerts') },
    points,
  };
}

/** Temperature (degrees C) above which a reading needs attention, per asset type. */
const TEMP_LIMIT: Record<string, number> = { Trolley: 45, Forklift: 55, 'Pallet Jack': 50 };

export function demoSensorsAttention(filters: DashboardFilters = {}): SensorsAttention {
  const sensors = TRACKED.filter((a) => inFilters(a, filters)).flatMap((a) => {
    const d = a.device!;
    const deviceId = deviceIdOf(a);
    const row = (suffix: string, sensorType: string, measuredParameter: string, liveReading: number, unit: string) => ({
      sensorId: `${deviceId}-${suffix}`, name: `${a.name} ${sensorType}`, sensorType, measuredParameter, liveReading, unit, deviceId,
      assetRegistrationId: a.registrationId, assetName: a.name,
    });
    const out: SensorsAttention['sensors'] = [];
    if (d.vibration > 7) out.push(row('VIB', 'Vibration', 'Vibration velocity (RMS)', d.vibration, 'mm/s'));
    if (d.temperature > (TEMP_LIMIT[a.type] ?? 50)) out.push(row('TMP', 'Temperature', 'Surface temperature', d.temperature, '°C'));
    if (d.battery < 25) out.push(row('BAT', 'Battery', 'Tag battery level', d.battery, '%'));
    return out;
  });
  return { count: sensors.length, sensors };
}

const ALERT_MESSAGES: Record<string, string> = {
  'Vibration High': 'Wheel / bearing vibration above the 7 mm/s alarm limit',
  'Temperature High': 'Temperature above the configured threshold',
  'Geofence Breach': 'Asset left its assigned zone',
  'Sensor Offline': 'No sensor reading for more than 30 minutes',
  'Zone Dwell Exceeded': 'Asset parked in one zone for more than 4 hours',
  'Battery Low': 'Tag battery below 25%',
  'Unauthorized Movement': 'Movement detected outside working hours',
  'Signal Lost': 'Tag signal lost by every gateway and repeater',
};

export function demoDashboardAlerts(days: number, limit: number, filters: DashboardFilters = {}): DashboardAlert[] {
  const rows = demoAlertsSince(days)
    .map((x) => ({ x, a: DEMO_ASSETS.find((y) => y.tag === x.tag)! }))
    .filter(({ x, a }) => inFilters(a, filters) && inDates(x.at, filters))
    .map(({ x, a }) => ({
      alertId: x.id,
      raisedAt: new Date(x.at).toISOString(),
      assetRegistrationId: a.registrationId,
      assetName: a.name,
      siteName: siteOf(a).name,
      eventType: x.event,
      severity: x.severity,
      status: x.status,
      deviceId: deviceIdOf(a),
      message: `${ALERT_MESSAGES[x.event] ?? x.event} (${a.tag})`,
    }));
  return limit > 0 ? rows.slice(0, limit) : rows;
}

/** Sets an alert's status for the session; false when there is no such alert. */
export function demoSetAlertStatus(alertId: string, status: string): boolean {
  const alert = DEMO_ALERTS.find((a) => a.id === alertId);
  if (!alert) return false;
  alert.status = status as DemoAlertStatus;
  return true;
}

export function demoAllSiteAssets(filters: DashboardFilters = {}): AllSitesAssets {
  const sites = DEMO_SITES.filter((s) => (!filters.siteId || s.id === filters.siteId) && (!filters.siteIds || filters.siteIds.includes(s.id))).map((s) => demoSiteDetail(s.id, filters)!);
  return { totalSites: sites.length, totalAssets: sites.reduce((n, s) => n + s.statuses.reduce((m, g) => m + g.count, 0), 0), sites };
}

export function demoMaintenanceDue(days: number, filters: DashboardFilters = {}): MaintenanceDue {
  const dueBefore = isoDay(new Date(NOW.getTime() + days * DAY));
  const inWork = (a: DemoAsset) => a.status === 'Under Maintenance' || a.status === 'In Repair';
  const assets = DEMO_ASSETS.filter((a) => a.status !== 'Disposed' && !!a.nextService && a.nextService <= dueBefore)
    .sort((x, y) => x.nextService.localeCompare(y.nextService))
    .map((a) => ({
      assetRegistrationId: a.registrationId,
      assetTag: a.tag,
      assetName: a.name,
      category: a.category,
      subCategory: a.subCategory,
      assetType: a.type,
      criticality: a.criticality,
      assetStatus: a.status,
      siteName: siteOf(a).name,
      dueDate: a.nextService,
      dueSource: inWork(a) ? 'Work Order' : 'Maintenance Schedule',
      workOrderId: SAMPLE_WORK_ORDERS.find((w) => w.assetTag === a.tag && w.status !== 'Completed')?.code ?? null,
      openWorkOrders: SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === a.tag && w.status !== 'Completed').length,
    }))
    .filter((r) => inSites(DEMO_ASSETS.find((a) => a.registrationId === r.assetRegistrationId), filters));
  return { days, dueBefore, count: assets.length, totalAssets: DEMO_ASSETS.filter((a) => inSites(a, filters)).length, assets };
}

const AGE_BANDS: { band: string; label: string; minYears: number; maxYears: number | null }[] = [
  { band: 'New', label: '0-2 years', minYears: 0, maxYears: 3 },
  { band: 'Mature', label: '3-5 years', minYears: 3, maxYears: 6 },
  { band: 'Aging', label: '6-10 years', minYears: 6, maxYears: 11 },
  { band: 'End of Life', label: '10+ years', minYears: 11, maxYears: null },
];

export function demoAging(filters: DashboardFilters = {}): AssetAging {
  const total = DEMO_ASSETS.filter((a) => inSites(a, filters)).length;
  const ageOf = (purchaseDate: string) => round1((NOW.getTime() - new Date(purchaseDate).getTime()) / (365.25 * DAY));
  const dated = DEMO_ASSETS.filter((a) => !!a.purchaseDate && inSites(a, filters));
  const bands = AGE_BANDS.map((b) => {
    const assets = dated
      .filter((a) => {
        const years = Math.floor(ageOf(a.purchaseDate));
        return years >= b.minYears && (b.maxYears === null || years < b.maxYears);
      })
      .map((a) => ({
        assetRegistrationId: a.registrationId, assetTag: a.tag, assetName: a.name, category: a.category, siteName: siteOf(a).name,
        assetStatus: a.status, purchaseDate: a.purchaseDate, ageYears: ageOf(a.purchaseDate),
      }));
    return { ...b, count: assets.length, percent: pct(assets.length, dated.length), assets };
  });
  return { asOf: isoDay(NOW), totalAssets: total, dated: dated.length, withoutPurchaseDate: total - dated.length, bands };
}
