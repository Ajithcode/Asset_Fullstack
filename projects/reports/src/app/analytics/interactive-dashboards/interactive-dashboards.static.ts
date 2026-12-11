import { CURRENT_USER } from '../shared/analytics-common';
import { SAMPLE_ASSETS, SAMPLE_COUNTS, SAMPLE_WORK_ORDERS, finLedger, mockOnly, sampleDay, siteIdOf } from 'shared-ui';
import { DEMO_ASSETS, DEMO_CATEGORIES } from '../shared/analytics-demo';
import { DashFilters, Dashboard, DashboardRole, Sharing, WidgetConfig, WidgetSpan, WidgetType } from './interactive-dashboards.data';

// STATIC DEMO: the metric catalog, filter values, seed dashboards and widget figures that the Report Analytics API
// (/api/interactive-dashboards) would serve. DashboardStore keeps everything in memory and maps these API-shaped
// payloads ({ shape, data }) onto the widget view models exactly as it did for the API. Figures are deterministic.

/** The signed-in user (the admin directory is not wired in the demo). */
export const DEMO_USER = CURRENT_USER.name || 'Demo User';

export type DataShape = 'kpi' | 'category' | 'series' | 'table' | 'map' | 'matrix';

export interface StaticMetric {
  key: string;
  label: string;
  description: string;
  types: WidgetType[];
  shape: DataShape;
}

const metric = (key: string, label: string, description: string, shape: DataShape, types: WidgetType[]): StaticMetric => ({
  key, label, description, shape, types
});

/** GET /options metrics */
export const STATIC_METRICS: StaticMetric[] = [
  metric('total_assets', 'Total Assets', 'Assets in the register for the selected scope', 'kpi', ['kpi']),
  metric('active_work_orders', 'Active Work Orders', 'Work orders open right now', 'kpi', ['kpi']),
  metric('overdue_work_orders', 'Overdue Work Orders', 'Open work orders past their due date', 'kpi', ['kpi']),
  metric('preventive_compliance', 'PM Compliance', 'Preventive maintenance completed on time', 'kpi', ['kpi']),
  metric('maintenance_cost', 'Maintenance Cost', 'Maintenance spend for the period (INR)', 'kpi', ['kpi']),
  metric('inventory_value', 'Inventory Value', 'Value of spare parts and stock on hand (INR)', 'kpi', ['kpi']),
  metric('average_health_score', 'Average Health Score', 'Average asset health score (0-100)', 'kpi', ['kpi']),
  metric('asset_availability', 'Asset Availability', 'Share of time assets were available for use', 'kpi', ['kpi']),
  metric('mttr_hours', 'Mean Time to Repair (h)', 'Average hours from breakdown to repair', 'kpi', ['kpi']),
  metric('low_stock_items', 'Low Stock Items', 'Parts at or below their reorder point', 'kpi', ['kpi']),
  metric('asset_health_trend', 'Asset Health Trend', 'Healthy, at-risk and critical assets over time', 'series', ['line', 'bar', 'table']),
  metric('work_orders_created_vs_completed', 'Work Orders Created vs Completed', 'Work order flow over time', 'series', ['line', 'bar', 'table']),
  metric('maintenance_cost_trend', 'Maintenance Cost Trend', 'Preventive and corrective spend over time (INR)', 'series', ['line', 'bar', 'table']),
  metric('stock_movements', 'Stock Movements', 'Parts received and issued over time', 'series', ['line', 'bar', 'table']),
  metric('maintenance_cost_by_category', 'Maintenance Cost by Category', 'Maintenance spend split by asset category', 'category', ['bar', 'donut', 'table']),
  metric('inventory_value_by_category', 'Inventory Value by Category', 'Stock value per asset category', 'category', ['bar', 'donut', 'table']),
  metric('asset_status_distribution', 'Asset Status Distribution', 'Assets by status: active, under maintenance, in repair, checked out, in storage and disposed', 'category', ['donut', 'bar', 'table']),
  metric('open_work_orders_by_priority', 'Open Work Orders by Priority', 'Open work orders by priority', 'category', ['bar', 'donut', 'table']),
  metric('work_orders_by_type', 'Work Orders by Type', 'Preventive, corrective and predictive work', 'category', ['donut', 'bar', 'table']),
  metric('assets_by_site', 'Assets by Site', 'Registered assets per site', 'category', ['bar', 'donut', 'table']),
  metric('assets_requiring_attention', 'Assets Requiring Attention', 'Lowest health scores with their open issues', 'table', ['table']),
  metric('upcoming_preventive_maintenance', 'Upcoming Preventive Maintenance', 'Preventive work due in the next 14 days', 'table', ['table']),
  metric('low_stock_parts', 'Low Stock Parts', 'Spare parts at or below their reorder point', 'table', ['table']),
  metric('asset_locations', 'Asset Locations', 'Assets per site with the site condition', 'map', ['map', 'table']),
  metric('utilization_by_site_month', 'Utilization by Site', 'Average asset utilization (%) per site over time', 'matrix', ['heatmap', 'table']),
  metric('work_orders_by_site_priority', 'Open Work Orders by Site and Priority', 'Open work orders per site and priority', 'matrix', ['heatmap', 'table'])
];

export const DATE_PRESETS = ['Today', 'Last 7 days', 'Last 30 days', 'This month', 'Last month', 'This quarter', 'This year'];
export const DEFAULT_DATE_PRESET = 'This month';

export interface FilterOption {
  value: string;
  label: string;
}

interface SiteInfo {
  code: string;
  assets: number;
  lat: number;
  lng: number;
  /** Site condition shown on the map */
  state: 'Active' | 'Maintenance' | 'Inspection' | 'Critical';
}

const SITE_INFO: Record<string, SiteInfo> = {
  'Riverside Plant': { code: 'S01', assets: SAMPLE_COUNTS.bySite['site-01'], lat: 18.5204, lng: 73.8567, state: 'Active' },
  'Central Warehouse': { code: 'S02', assets: SAMPLE_COUNTS.bySite['site-02'], lat: 19.2813, lng: 73.0483, state: 'Maintenance' },
  'Tech Park Office': { code: 'S03', assets: SAMPLE_COUNTS.bySite['site-03'], lat: 12.9716, lng: 77.5946, state: 'Active' }
};

export const SITES = Object.keys(SITE_INFO);
const TOTAL_ASSETS = SITES.reduce((a, s) => a + SITE_INFO[s].assets, 0);

export const ORGANIZATION_SITES: Record<string, string[]> = {
  'Demo Manufacturing Co.': ['Riverside Plant', 'Central Warehouse', 'Tech Park Office']
};

/** Share of the asset register per category (sums to 1), from the shared sample assets. */
const CATEGORY_SHARE: Record<string, number> = Object.fromEntries(
  DEMO_CATEGORIES.map((c) => [c, SAMPLE_ASSETS.filter((a) => a.category === c).length / Math.max(1, SAMPLE_ASSETS.length)])
);
export const CATEGORIES = Object.keys(CATEGORY_SHARE);

const LEDGER = finLedger('all');
/** Months of this year so far (the ledger's maintenance and parts figures cover them) */
const LEDGER_MONTHS = Math.max(1, LEDGER.monthly.maintenance.length);

/** Monthly maintenance spend for the whole group by asset category, INR (the finance ledger's year-to-date work order cost) */
const MAINTENANCE_COST: Record<string, number> = Object.fromEntries(
  CATEGORIES.map((c) => [c, Math.round(LEDGER.maintenance.filter((m) => m.category === c).reduce((t, m) => t + m.cost, 0) / LEDGER_MONTHS)])
);
/** Stock value on hand for the whole group, INR: the ledger's spare-part stock split by each category's share of the asset cost */
const COST_SHARE = (c: string) => SAMPLE_ASSETS.filter((a) => a.category === c).reduce((t, a) => t + a.cost, 0) / Math.max(1, SAMPLE_ASSETS.reduce((t, a) => t + a.cost, 0));
const INVENTORY_VALUE: Record<string, number> = Object.fromEntries(CATEGORIES.map((c) => [c, Math.round(LEDGER.totals.partsInStock * COST_SHARE(c))]));

const options = (values: string[]): FilterOption[] => values.map((v) => ({ value: v, label: v }));
export const ORGANIZATION_OPTIONS = options(Object.keys(ORGANIZATION_SITES));
export const LOCATION_OPTIONS = options(SITES);
export const CATEGORY_OPTIONS = options(CATEGORIES);

// ===== Numbers =====

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DAY = 86_400_000;

/** Deterministic 0..1 from a string. */
function hash(text: string): number {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return ((h >>> 0) % 10_000) / 10_000;
}

/** Smooth deterministic wobble in about [-0.55, 0.55]. */
function wave(key: string, i: number): number {
  return Math.sin(i * 1.1 + hash(key) * 6) * 0.4 + (hash(`${key}:${i}`) - 0.5) * 0.3;
}

const pad = (n: number) => String(n).padStart(2, '0');
const round1 = (v: number) => Math.round(v * 10) / 10;

function dayText(d: Date): string {
  return `${pad(d.getDate())} ${MONTHS[d.getMonth()]} ${d.getFullYear()}`;
}

// ===== Filter scope =====

export interface Scope {
  preset: string;
  sites: string[];
  categories: string[];
  /** Share of the asset register covered by the sites */
  share: number;
  /** Share of the register covered by the categories */
  catShare: number;
  /** Months the period covers (amounts accumulate) */
  months: number;
  /** Points added to rates for a narrowed scope */
  offset: number;
}

function periodMonths(preset: string): number {
  switch (preset) {
    case 'Today':
      return 1 / 30;
    case 'Last 7 days':
      return 7 / 30;
    case 'This quarter':
      return 3;
    case 'This year':
      return new Date().getMonth() + 1;
    default:
      return 1;
  }
}

/** Filter bar values; empty values fall back to the dashboard's default filters (as the API does). headerSite: the site chosen in the app header (its id; '' / 'all' = All Sites). */
export function scopeOf(f: DashFilters, defaults: Record<string, unknown> | null, headerSite = ''): Scope {
  const def = (key: string): string => {
    const v = defaults ? defaults[key] : undefined;
    return typeof v === 'string' ? v : '';
  };
  const preset = f.period || def('datePreset') || DEFAULT_DATE_PRESET;
  const org = f.organization || def('organization');
  const location = f.location || def('location');
  const category = f.category || def('assetCategory');
  let sites = headerSite && headerSite !== 'all' ? SITES.filter((s) => siteIdOf(s) === headerSite) : SITES;
  if (org && ORGANIZATION_SITES[org]) sites = sites.filter((s) => ORGANIZATION_SITES[org].includes(s));
  if (location) sites = sites.filter((s) => s === location);
  const categories = category ? CATEGORIES.filter((c) => c === category) : CATEGORIES;
  return {
    preset,
    sites,
    categories,
    share: sites.reduce((a, s) => a + SITE_INFO[s].assets, 0) / TOTAL_ASSETS,
    catShare: categories.reduce((a, c) => a + CATEGORY_SHARE[c], 0),
    months: periodMonths(preset),
    offset: org || location || category ? (hash(`${org}|${location}|${category}`) - 0.5) * 6 : 0
  };
}

interface Buckets {
  labels: string[];
  short: string[];
  /** Fraction of a month per bucket */
  scale: number;
}

function buckets(preset: string): Buckets {
  const now = new Date();
  if (preset === 'Today' || preset === 'Last 7 days') {
    const labels = Array.from({ length: 7 }, (_, i) => {
      const d = new Date(now.getTime() - (6 - i) * DAY);
      return `${pad(d.getDate())} ${MONTHS[d.getMonth()]}`;
    });
    return { labels, short: labels, scale: 1 / 30 };
  }
  if (preset === 'Last 30 days' || preset === 'This month' || preset === 'Last month') {
    const labels = ['Week 1', 'Week 2', 'Week 3', 'Week 4', 'Week 5'];
    return { labels, short: ['W1', 'W2', 'W3', 'W4', 'W5'], scale: 6 / 30 };
  }
  const count = preset === 'This quarter' ? 3 : preset === 'This year' ? Math.max(2, now.getMonth() + 1) : 6;
  const dates = Array.from({ length: count }, (_, i) => new Date(now.getFullYear(), now.getMonth() - (count - 1 - i), 1));
  return { labels: dates.map((d) => `${MONTHS[d.getMonth()]} ${d.getFullYear()}`), short: dates.map((d) => MONTHS[d.getMonth()]), scale: 1 };
}

// ===== API-shaped widget data =====

export interface StaticWidgetPayload {
  shape: DataShape;
  data: unknown;
  error: string | null;
}

function kpi(value: number, previous: number, format: string, points = false) {
  const change = points ? round1(value - previous) : previous ? round1(((value - previous) / previous) * 100) : 0;
  return { value, format, previousValue: previous, change, trend: change > 0 ? 'up' : change < 0 ? 'down' : 'flat' };
}

function category(format: string, items: [string, number][]) {
  const kept = items.filter(([, v]) => v > 0);
  const total = kept.reduce((a, [, v]) => a + v, 0);
  return {
    total,
    format,
    items: kept.map(([label, value]) => ({ label, value, percentage: total ? round1((value / total) * 100) : 0 }))
  };
}

const fromIso = (iso: string): string => dayText(new Date(`${iso}T00:00:00`));
const today = (): string => sampleDay(0);
const daysFromToday = (iso: string): number => Math.round((new Date(`${iso}T00:00:00`).getTime() - new Date(`${today()}T00:00:00`).getTime()) / DAY);

type AttentionSeed = [string, string, string, string, number, string, string, number];
/** The 14 lowest health scores of the shared register, with their open work orders */
const ATTENTION: AttentionSeed[] = mockOnly(
  () =>
    [...SAMPLE_ASSETS]
      .filter((a) => a.status !== 'Disposed')
      .sort((x, y) => x.health - y.health || x.id - y.id)
      .slice(0, 14)
      .map((a): AttentionSeed => {
        const open = SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === a.tag && w.status !== 'Completed');
        const late = open.find((w) => w.overdue);
        const issue = late
          ? `Overdue work order ${late.code}`
          : a.status === 'In Repair'
            ? 'In repair, waiting for spare parts'
            : a.status === 'Under Maintenance'
              ? 'Under maintenance, work in progress'
              : a.condition === 'Poor'
                ? 'Condition rated Poor at the last inspection'
                : `Health score down ${Math.max(0, a.prevHealth - a.health)} points this month`;
        return [a.tag, a.name, a.category, a.siteName, a.health, issue, fromIso(a.lastService), open.length];
      }),
  []
);

type PmSeed = [string, string, string, string, string, number, number];
/** The next preventive work orders still to do */
const UPCOMING_PM: PmSeed[] = mockOnly(
  () =>
    SAMPLE_WORK_ORDERS.filter((w) => w.kind === 'Preventive' && w.status !== 'Completed' && w.due >= today())
      .sort((x, y) => x.due.localeCompare(y.due))
      .slice(0, 11)
      .map((w, i): PmSeed => {
        const a = SAMPLE_ASSETS.find((x) => x.tag === w.assetTag)!;
        return [w.title, a.name, a.category, a.siteName, w.assignee, 1 + ((a.id * 7 + i * 3) % 8) / 2, daysFromToday(w.due)];
      }),
  []
);

type PartSeed = [string, string, string, string, number, number, number];
const PART_CATEGORY: Record<string, string> = {
  HVAC: 'HVAC', Electrical: 'Electrical', Mechanical: 'Material Handling', IT: 'IT Equipment', Security: 'Security', 'Fire & Safety': 'Safety & Security'
};
/** Spare parts closest to (or below) their reorder point, from the finance ledger's part register */
const LOW_STOCK: PartSeed[] = mockOnly(
  () =>
    [...LEDGER.parts]
      .sort((x, y) => x.onHand / x.reorderLevel - y.onHand / y.reorderLevel)
      .slice(0, 10)
      .map((p, i): PartSeed => [p.partNo, p.name, PART_CATEGORY[p.assetCategory] ?? 'Electrical', i % 3 === 2 ? 'Riverside Plant' : 'Central Warehouse', p.onHand, p.reorderLevel, p.unitCost]),
  []
);

function inScope(s: Scope, site: string, cat: string): boolean {
  return s.sites.includes(site) && s.categories.includes(cat);
}

const assetsIn = (s: Scope) => SAMPLE_ASSETS.filter((a) => inScope(s, a.siteName, a.category));
const demoAssetsIn = (s: Scope) => DEMO_ASSETS.filter((a) => inScope(s, a.site.name, a.category));
const workOrdersIn = (s: Scope) => {
  const tags = new Set(assetsIn(s).map((a) => a.tag));
  return SAMPLE_WORK_ORDERS.filter((w) => tags.has(w.assetTag));
};
const avg = (list: number[]) => (list.length ? list.reduce((t, v) => t + v, 0) / list.length : 0);
const daysAgoIso = (n: number) => sampleDay(-n);

/** One metric's payload for the filter scope, in the API's shapes. */
export function metricPayload(metricKey: string, s: Scope): StaticWidgetPayload {
  const def = STATIC_METRICS.find((m) => m.key === metricKey);
  if (!def) return { shape: 'table', data: null, error: 'This metric is not available.' };
  if (!s.sites.length || !s.categories.length) return { shape: def.shape, data: null, error: 'No data for the current filters.' };
  return { shape: def.shape, data: metricData(metricKey, s), error: null };
}

function metricData(metricKey: string, s: Scope): unknown {
  const scale = s.share * s.catShare;
  const n = (v: number) => Math.max(0, Math.round(v * scale));
  const rate = (v: number) => round1(Math.max(0, Math.min(99.9, v + s.offset)));
  const b = buckets(s.preset);
  const sum = (table: Record<string, number>) => s.categories.reduce((a, c) => a + table[c], 0);

  switch (metricKey) {
    case 'total_assets': {
      const list = assetsIn(s);
      const added = list.filter((x) => x.createdAt.slice(0, 10) >= daysAgoIso(30)).length;
      return kpi(list.length, list.length - added, 'number');
    }
    case 'active_work_orders': {
      const wos = workOrdersIn(s);
      const active = wos.filter((w) => w.status !== 'Completed');
      const monthAgo = daysAgoIso(30);
      const was = wos.filter((w) => w.created <= monthAgo && (w.completed === null || w.completed > monthAgo));
      return kpi(active.length, was.length, 'number');
    }
    case 'overdue_work_orders': {
      const wos = workOrdersIn(s);
      const monthAgo = daysAgoIso(30);
      const was = wos.filter((w) => w.due < monthAgo && (w.completed === null || w.completed > monthAgo));
      return kpi(wos.filter((w) => w.overdue).length, was.length, 'number');
    }
    case 'preventive_compliance': {
      const pm = workOrdersIn(s).filter((w) => w.kind === 'Preventive');
      const due = pm.filter((w) => w.status === 'Completed' || w.overdue);
      const onTime = due.filter((w) => w.status === 'Completed' && (w.completed ?? '') <= w.due).length;
      const value = due.length ? round1((onTime / due.length) * 100) : 100;
      return kpi(value, round1(Math.max(0, value - 1.6)), 'percent', true);
    }
    case 'maintenance_cost': {
      const v = Math.round(sum(MAINTENANCE_COST) * s.share * s.months);
      return kpi(v, Math.round(v * 0.927), 'currency');
    }
    case 'inventory_value': {
      const v = Math.round(sum(INVENTORY_VALUE) * s.share);
      return kpi(v, Math.round(v * 0.974), 'currency');
    }
    case 'average_health_score': {
      const list = assetsIn(s).filter((x) => x.status !== 'Disposed');
      return kpi(round1(avg(list.map((x) => x.health))), round1(avg(list.map((x) => x.prevHealth))), 'number', true);
    }
    case 'asset_availability': {
      const v = round1(avg(demoAssetsIn(s).map((x) => x.availability)));
      return kpi(v, round1(Math.max(0, v - 0.8)), 'percent', true);
    }
    case 'mttr_hours': {
      const v = round1(avg(demoAssetsIn(s).map((x) => x.mttrHours)));
      return kpi(v, round1(v + 0.7), 'number');
    }
    case 'low_stock_items': {
      const list = LOW_STOCK.filter((p) => inScope(s, p[3], p[2]) && p[4] <= p[5]);
      return kpi(list.length, list.length + 1, 'number');
    }

    case 'asset_health_trend': {
      const live = assetsIn(s).filter((x) => x.status !== 'Disposed');
      const total = live.length;
      const critShare = total ? live.filter((x) => x.health < 40).length / total : 0;
      const riskShare = total ? live.filter((x) => x.health >= 40 && x.health < 60).length / total : 0;
      const last = b.labels.length - 1;
      const critical = b.labels.map((_, i) => Math.max(0, Math.round(total * (critShare + (last - i) * 0.004 + wave('crit', i) * 0.01))));
      const risk = b.labels.map((_, i) => Math.max(0, Math.round(total * (riskShare + (last - i) * 0.008 + wave('risk', i) * 0.02))));
      return {
        categories: b.labels,
        series: [
          { name: 'Healthy', values: b.labels.map((_, i) => total - critical[i] - risk[i]) },
          { name: 'At Risk', values: risk },
          { name: 'Critical', values: critical }
        ]
      };
    }
    case 'work_orders_created_vs_completed': {
      const perMonth = workOrdersIn(s).length / 6;
      const created = b.labels.map((_, i) => Math.max(0, Math.round(perMonth * (1 + wave('wo-c', i) * 0.4 + i * 0.02) * b.scale)));
      return {
        categories: b.labels,
        series: [
          { name: 'Created', values: created },
          { name: 'Completed', values: created.map((c, i) => Math.round(c * (0.93 + wave('wo-d', i) * 0.08))) }
        ]
      };
    }
    case 'maintenance_cost_trend': {
      const monthly = sum(MAINTENANCE_COST) * s.share * b.scale;
      return {
        categories: b.labels,
        series: [
          { name: 'Preventive', values: b.labels.map((_, i) => Math.round(monthly * (0.58 + wave('pm-cost', i) * 0.06))) },
          { name: 'Corrective', values: b.labels.map((_, i) => Math.round(monthly * (0.42 + wave('cm-cost', i) * 0.1))) }
        ]
      };
    }
    case 'stock_movements': {
      const base = (LEDGER.monthly.partsCount.reduce((t, v) => t + v, 0) / LEDGER_MONTHS) * s.share * b.scale;
      return {
        categories: b.labels,
        series: [
          { name: 'Received', values: b.labels.map((_, i) => Math.round(base * (1 + wave('rcv', i) * 0.5))) },
          { name: 'Issued', values: b.labels.map((_, i) => Math.round(base * (0.95 + wave('iss', i) * 0.35))) }
        ]
      };
    }

    case 'maintenance_cost_by_category':
      return category('currency', s.categories.map((c): [string, number] => [c, Math.round(MAINTENANCE_COST[c] * s.share * s.months)]));
    case 'inventory_value_by_category':
      return category('currency', s.categories.map((c): [string, number] => [c, Math.round(INVENTORY_VALUE[c] * s.share)]));
    case 'asset_status_distribution': {
      const list = assetsIn(s);
      const count = (...st: string[]) => list.filter((x) => st.includes(x.status)).length;
      return category('number', [
        ['Active', count('Active')], ['Under Maintenance', count('Under Maintenance')], ['In Repair', count('In Repair')],
        ['Checked Out', count('Checked Out')], ['In Storage', count('In Storage')], ['Disposed', count('Disposed')]
      ]);
    }
    case 'open_work_orders_by_priority': {
      const open = workOrdersIn(s).filter((w) => w.status !== 'Completed');
      return category('number', ['Critical', 'High', 'Medium', 'Low'].map((p): [string, number] => [p, open.filter((w) => w.priority === p).length]));
    }
    case 'work_orders_by_type': {
      const wos = workOrdersIn(s);
      return category('number', ['Preventive', 'Corrective', 'Predictive'].map((t): [string, number] => [t, wos.filter((w) => w.kind === t).length]));
    }
    case 'assets_by_site':
      return category('number', s.sites.map((site): [string, number] => [site, SAMPLE_ASSETS.filter((x) => x.siteName === site && s.categories.includes(x.category)).length]));

    case 'assets_requiring_attention':
      return {
        columns: [
          { key: 'asset_id', label: 'Asset ID' }, { key: 'asset_name', label: 'Asset Name' }, { key: 'location', label: 'Location' },
          { key: 'health_score', label: 'Health Score' }, { key: 'issue', label: 'Issue' }
        ],
        rows: ATTENTION.filter((a) => inScope(s, a[3], a[2])).slice(0, 8).map((a) => ({
          asset_id: a[0], asset_name: a[1], category: a[2], location: a[3], health_score: a[4], issue: a[5], last_inspection: a[6], open_work_orders: a[7]
        }))
      };
    case 'upcoming_preventive_maintenance':
      return {
        columns: [
          { key: 'due', label: 'Due' }, { key: 'task', label: 'Task' }, { key: 'asset', label: 'Asset' }, { key: 'location', label: 'Location' },
          { key: 'technician', label: 'Technician' }, { key: 'hours', label: 'Est. Hours' }
        ],
        rows: UPCOMING_PM.filter((t) => inScope(s, t[3], t[2])).map((t) => ({
          due: dayText(new Date(Date.now() + t[6] * DAY)), task: t[0], asset: t[1], location: t[3], technician: t[4], hours: t[5]
        }))
      };
    case 'low_stock_parts':
      return {
        columns: [
          { key: 'part_no', label: 'Part No.' }, { key: 'part', label: 'Part' }, { key: 'store', label: 'Store' },
          { key: 'on_hand', label: 'On Hand' }, { key: 'reorder_point', label: 'Reorder Point' }, { key: 'unit_cost', label: 'Unit Cost (INR)' }
        ],
        rows: LOW_STOCK.filter((p) => inScope(s, p[3], p[2])).map((p) => ({
          part_no: p[0], part: p[1], store: p[3], on_hand: p[4], reorder_point: p[5], unit_cost: p[6]
        }))
      };

    case 'asset_locations': {
      const byState: Record<string, number> = { Active: 0, Maintenance: 0, Inspection: 0, Critical: 0 };
      const soon = sampleDay(14);
      const locations = s.sites.map((site) => {
        const info = SITE_INFO[site];
        const list = SAMPLE_ASSETS.filter((x) => x.siteName === site && s.categories.includes(x.category) && x.status !== 'Disposed');
        const total = list.length;
        const critical = list.filter((x) => x.health < 40).length;
        const maintenance = list.filter((x) => x.status === 'Under Maintenance' || x.status === 'In Repair').length;
        const inspection = list.filter((x) => x.nextService !== '' && x.nextService <= soon && x.health >= 40 && x.status !== 'Under Maintenance' && x.status !== 'In Repair').length;
        byState['Critical'] += critical;
        byState['Maintenance'] += maintenance;
        byState['Inspection'] += inspection;
        byState['Active'] += Math.max(0, total - critical - maintenance - inspection);
        const state = total && critical / total > 0.08 ? 'Critical' : total && maintenance / total > 0.12 ? 'Maintenance' : total && inspection / total > 0.25 ? 'Inspection' : 'Active';
        return { location: site, latitude: info.lat, longitude: info.lng, state, totalAssets: total };
      });
      return { locations, legend: Object.entries(byState).map(([label, value]) => ({ label, value })) };
    }
    case 'utilization_by_site_month': {
      const values = s.sites.map((site) =>
        b.short.map((_, i) => Math.round(Math.max(20, Math.min(96, (avg(DEMO_ASSETS.filter((x) => x.site.name === site && s.categories.includes(x.category)).map((x) => x.utilization)) || 55) + wave(site, i) * 10 + s.offset))))
      );
      return { rows: s.sites, columns: b.short, values, max: 100 };
    }
    case 'work_orders_by_site_priority': {
      const cols = ['Critical', 'High', 'Medium', 'Low'];
      const values = s.sites.map((site) =>
        cols.map((p) => workOrdersIn(s).filter((w) => w.status !== 'Completed' && w.priority === p && SAMPLE_ASSETS.find((x) => x.tag === w.assetTag)?.siteName === site).length)
      );
      return { rows: s.sites, columns: cols, values, max: Math.max(1, ...values.flat()) };
    }
  }
  return null;
}

// ===== Seed dashboards =====

let widgetSeq = 1;

/** A new widget id (W-0001, ...). */
export function nextWidgetId(): string {
  return `W-${String(widgetSeq++).padStart(4, '0')}`;
}

type WidgetSeed = [WidgetType, string, string, WidgetSpan];

interface DashboardSeed {
  id: string;
  name: string;
  description: string;
  owner: string;
  role: DashboardRole;
  sharing: Sharing;
  people: string[];
  groups: string[];
  favorite: boolean;
  updated: string;
  defaultFilters: Record<string, unknown> | null;
  widgets: WidgetSeed[];
}

/** ISO timestamp `daysAgo` days before today */
const iso = (daysAgo: number, time: string): string => `${sampleDay(-daysAgo)}T${time}`;

const SEEDS: DashboardSeed[] = [
  {
    id: 'DSH-0001', name: 'Operations Overview', description: 'Group-wide picture of assets, work orders, cost and assets needing attention.',
    owner: DEMO_USER, role: 'Owner', sharing: 'organization', people: [], groups: [], favorite: true, updated: iso(1, '16:40:00'),
    defaultFilters: { datePreset: 'This month' },
    widgets: [
      ['kpi', 'total_assets', 'Total Assets', 3], ['kpi', 'active_work_orders', 'Active Work Orders', 3],
      ['kpi', 'preventive_compliance', 'PM Compliance', 3], ['kpi', 'maintenance_cost', 'Maintenance Cost', 3],
      ['line', 'asset_health_trend', 'Asset Health Trend', 8], ['donut', 'asset_status_distribution', 'Asset Status', 4],
      ['map', 'asset_locations', 'Asset Locations', 4], ['bar', 'open_work_orders_by_priority', 'Open Work Orders by Priority', 4],
      ['bar', 'maintenance_cost_by_category', 'Maintenance Cost by Category', 4],
      ['table', 'assets_requiring_attention', 'Assets Requiring Attention', 12]
    ]
  },
  {
    id: 'DSH-0002', name: 'Maintenance Performance', description: 'Work order flow, backlog by site and upcoming preventive maintenance for supervisors.',
    owner: DEMO_USER, role: 'Owner', sharing: 'people', people: ['Isha Verma', 'Rohan Desai'], groups: ['Maintenance Team'], favorite: false,
    updated: iso(2, '09:15:00'), defaultFilters: null,
    widgets: [
      ['kpi', 'active_work_orders', 'Active Work Orders', 3], ['kpi', 'overdue_work_orders', 'Overdue Work Orders', 3],
      ['kpi', 'mttr_hours', 'Mean Time to Repair (h)', 3], ['kpi', 'preventive_compliance', 'PM Compliance', 3],
      ['bar', 'work_orders_created_vs_completed', 'Work Orders Created vs Completed', 8], ['donut', 'work_orders_by_type', 'Work Orders by Type', 4],
      ['line', 'maintenance_cost_trend', 'Maintenance Cost Trend', 7], ['bar', 'open_work_orders_by_priority', 'Open Work Orders by Priority', 5],
      ['heatmap', 'work_orders_by_site_priority', 'Open Work Orders by Site and Priority', 12],
      ['table', 'upcoming_preventive_maintenance', 'Upcoming Preventive Maintenance', 12]
    ]
  },
  {
    id: 'DSH-0003', name: 'Asset Health & Utilization', description: 'Health scores, availability and utilization across the sites.',
    owner: 'Neha Kulkarni', role: 'Editor', sharing: 'people', people: [DEMO_USER, 'Aarav Mehta'], groups: ['Operations Managers'], favorite: true,
    updated: iso(3, '13:05:00'), defaultFilters: null,
    widgets: [
      ['kpi', 'average_health_score', 'Average Health Score', 4], ['kpi', 'asset_availability', 'Asset Availability', 4],
      ['kpi', 'total_assets', 'Total Assets', 4], ['line', 'asset_health_trend', 'Asset Health Trend', 6], ['bar', 'assets_by_site', 'Assets by Site', 6],
      ['heatmap', 'utilization_by_site_month', 'Utilization by Site (%)', 8], ['map', 'asset_locations', 'Site Conditions', 4],
      ['table', 'assets_requiring_attention', 'Assets Requiring Attention', 12]
    ]
  },
  {
    id: 'DSH-0004', name: 'Inventory & Stores', description: 'Stock value, movements and parts below their reorder point.',
    owner: DEMO_USER, role: 'Owner', sharing: 'private', people: [], groups: [], favorite: false, updated: iso(5, '11:30:00'), defaultFilters: null,
    widgets: [
      ['kpi', 'inventory_value', 'Inventory Value', 4], ['kpi', 'low_stock_items', 'Low Stock Items', 4], ['kpi', 'maintenance_cost', 'Maintenance Cost', 4],
      ['donut', 'inventory_value_by_category', 'Inventory Value by Category', 4], ['bar', 'stock_movements', 'Stock Movements', 8],
      ['table', 'low_stock_parts', 'Low Stock Parts', 12]
    ]
  },
  {
    id: 'DSH-0005', name: 'Executive Board Pack', description: 'Monthly headline figures for the executive committee.',
    owner: 'Sanjay Patil', role: 'Viewer', sharing: 'organization', people: [], groups: [], favorite: false, updated: iso(10, '08:00:00'),
    defaultFilters: null,
    widgets: [
      ['kpi', 'total_assets', 'Total Assets', 3], ['kpi', 'maintenance_cost', 'Maintenance Cost', 3], ['kpi', 'asset_availability', 'Asset Availability', 3],
      ['kpi', 'inventory_value', 'Inventory Value', 3], ['line', 'work_orders_created_vs_completed', 'Work Orders Created vs Completed', 6],
      ['donut', 'maintenance_cost_by_category', 'Maintenance Cost Split', 6], ['table', 'maintenance_cost_by_category', 'Maintenance Cost by Category', 12]
    ]
  }
];

/** The seed dashboards (full records with widgets); updatedAt is formatted by the store. */
export function seedDashboards(format: (iso: string) => string): Dashboard[] {
  return SEEDS.map((s) => {
    const widgets: WidgetConfig[] = s.widgets.map(([type, metricKey, title, span]) => ({ id: nextWidgetId(), type, metric: metricKey, title, span }));
    return {
      id: s.id, name: s.name, description: s.description, owner: s.owner, sharing: s.sharing, sharedWith: [...s.people], groups: [...s.groups],
      role: s.role, favorite: s.favorite, updatedAt: format(s.updated), widgets, widgetCount: widgets.length, canShare: s.role === 'Owner',
      defaultFilters: s.defaultFilters ? { ...s.defaultFilters } : null
    };
  });
}
