import type { AnalyticsQuery, InsightAssetDto, SeriesDto } from '../shared/analytics-api.service';
import type { AnalyticsStaticSource } from '../shared/analytics-static';
import type { DemoAsset, DemoMonth } from '../shared/analytics-demo';
import type { ApAssetDto, ApFiltersDto, ApInsightDto, ApLocationDto, ApOverviewDto } from './asset-performance.data';
import {
  DEMO_ASSETS, DEMO_ASSET_TYPES, DEMO_CATEGORIES, DEMO_ORGANIZATIONS, DEMO_SITES, clamp, kpi, mean, monthlySeries, monthsAgo, options, paged, queryText,
  inSiteScope, resolvePeriod, rnd, round1, scopeAssets, sum
} from '../shared/analytics-demo';

// STATIC DEMO: GET api/asset-performance/{filters | overview | assets}, built from the DEMO_ASSETS register.
// Per-asset monthly figures drift slowly from the register's current values (latest month = register value), so a
// previous period differs a little from the current one. The asset helpers below are mirrored in
// maintenance-analytics.static.ts (health / in-service rules) so both pages agree on the same assets.

const DAY = 86_400_000;
const DEFAULT_HEALTH_THRESHOLD = 60;
const DEFAULT_UTILIZATION_TARGET = 60;
/** Assets needing a maintenance intervention: health below this and MTTR at or above INTERVENTION_MTTR. */
const INTERVENTION_HEALTH = 65;
const INTERVENTION_MTTR = 5;
const TOP_BOTTOM = 5;

const BANDS: { band: string; min: number; max: number }[] = [
  { band: 'Excellent', min: 80, max: 100 },
  { band: 'Good', min: 60, max: 79 },
  { band: 'Watch', min: 40, max: 59 },
  { band: 'Critical', min: 0, max: 39 }
];

interface Range {
  from: Date;
  /** Inclusive */
  to: Date;
  months: DemoMonth[];
}

// ----- Asset history (keep in step with maintenance-analytics.static.ts) -----

const ASSET_INDEX = new Map<string, number>(DEMO_ASSETS.map((a, i): [string, number] => [a.id, i]));

function assetIndex(a: DemoAsset): number {
  return ASSET_INDEX.get(a.id) ?? 0;
}

/** Months the asset has been in service (a few were added during the last 16 months). */
function inServiceMonths(a: DemoAsset): number {
  const i = assetIndex(a);
  return i % 9 === 4 ? Math.floor(rnd(i, 21) * 16) : 999;
}

function inService(a: DemoAsset, m: DemoMonth): boolean {
  return monthsAgo(m) <= inServiceMonths(a);
}

/** Monthly noise in [-1, 1]; 0 for the current month so it shows the register value. */
function noise(a: DemoAsset, m: DemoMonth, salt: number): number {
  return monthsAgo(m) ? (rnd(assetIndex(a) * 97 + m.index, salt) - 0.5) * 2 : 0;
}

function healthAt(a: DemoAsset, m: DemoMonth): number {
  return Math.round(clamp(a.health - monthsAgo(m) * 0.35 + noise(a, m, 11) * 2, 5, 99));
}

function utilizationAt(a: DemoAsset, m: DemoMonth): number {
  return clamp(a.utilization - monthsAgo(m) * 0.25 + noise(a, m, 12) * 5, 3, 98);
}

function availabilityAt(a: DemoAsset, m: DemoMonth): number {
  return clamp(a.availability - monthsAgo(m) * 0.06 + noise(a, m, 13) * 0.8, 75, 99.9);
}

function mtbfAt(a: DemoAsset, m: DemoMonth): number {
  return Math.max(200, a.mtbfHours - monthsAgo(m) * 10 + noise(a, m, 14) * 60);
}

function mttrAt(a: DemoAsset, m: DemoMonth): number {
  return Math.max(0.5, a.mttrHours + monthsAgo(m) * 0.04 + noise(a, m, 15) * 0.4);
}

function daysInMonth(m: DemoMonth): number {
  return new Date(Date.UTC(m.year, m.month + 1, 0)).getUTCDate();
}

/** Days of month `m` inside the range. */
function overlapDays(m: DemoMonth, r: Range): number {
  const start = Math.max(r.from.getTime(), Date.UTC(m.year, m.month, 1));
  const end = Math.min(r.to.getTime(), Date.UTC(m.year, m.month + 1, 0));
  return end < start ? 0 : Math.round((end - start) / DAY) + 1;
}

// ----- Per-asset figures for a period -----

interface AssetFigures {
  asset: DemoAsset;
  /** At the end of the period */
  health: number;
  utilization: number;
  availability: number;
  mtbf: number;
  mttr: number;
  planned: number;
  unplanned: number;
  failures: number;
  score: number;
  /** Downtime per month of the period */
  monthly: { planned: number; unplanned: number }[];
}

function figures(a: DemoAsset, r: Range, target: number): AssetFigures | null {
  const last = r.months[r.months.length - 1];
  if (!last || !inService(a, last)) return null;
  const live = r.months.filter((m) => inService(a, m));
  const i = assetIndex(a);
  let failures = 0;
  const monthly = r.months.map((m) => {
    if (!inService(a, m)) return { planned: 0, unplanned: 0 };
    const share = overlapDays(m, r) / daysInMonth(m);
    const k = i * 53 + m.index;
    const f = (a.failuresYear / 12) * share * (0.6 + rnd(k, 32) * 0.8) * (1 + monthsAgo(m) * 0.02);
    failures += f;
    return { planned: (a.plannedHoursYear / 12) * share * (0.7 + rnd(k, 31) * 0.6), unplanned: f * mttrAt(a, m) };
  });
  const health = healthAt(a, last);
  const utilization = round1(mean(live.map((m) => utilizationAt(a, m))));
  const availability = round1(mean(live.map((m) => availabilityAt(a, m))));
  const availabilityScore = clamp(((availability - 85) / 15) * 100, 0, 100);
  return {
    asset: a,
    health,
    utilization,
    availability,
    mtbf: Math.round(mean(live.map((m) => mtbfAt(a, m)))),
    mttr: round1(mean(live.map((m) => mttrAt(a, m)))),
    planned: sum(monthly.map((x) => x.planned)),
    unplanned: sum(monthly.map((x) => x.unplanned)),
    failures: Math.round(failures),
    score: Math.round(health * 0.6 + availabilityScore * 0.25 + Math.min(100, (utilization / target) * 100) * 0.15),
    monthly
  };
}

function allFigures(assets: DemoAsset[], r: Range, target: number): AssetFigures[] {
  const out: AssetFigures[] = [];
  for (const a of assets) {
    const f = figures(a, r, target);
    if (f) out.push(f);
  }
  return out;
}

function healthStatus(h: number): string {
  return h >= 60 ? 'Healthy' : h >= 40 ? 'At Risk' : 'Critical';
}

function bandOf(score: number): string {
  return (BANDS.find((b) => score >= b.min) ?? BANDS[BANDS.length - 1]).band;
}

function needsIntervention(f: AssetFigures): boolean {
  return f.health < INTERVENTION_HEALTH && f.mttr >= INTERVENTION_MTTR;
}

function row(f: AssetFigures): ApAssetDto {
  const a = f.asset;
  return {
    id: a.id,
    assetId: a.assetId,
    assetName: a.assetName,
    category: a.category,
    assetType: a.assetType,
    location: a.site.name,
    healthScore: f.health,
    healthStatus: healthStatus(f.health),
    utilization: f.utilization,
    availability: f.availability,
    mtbfHours: f.mtbf,
    mttrHours: f.mttr,
    downtimeHours: round1(f.planned + f.unplanned),
    plannedDowntimeHours: round1(f.planned),
    unplannedDowntimeHours: round1(f.unplanned),
    failures: f.failures,
    performanceScore: f.score,
    performanceBand: bandOf(f.score),
    status: f.health < 40 ? 'Under Maintenance' : f.utilization < 15 ? 'Idle' : 'Active'
  };
}

function insightAsset(f: AssetFigures, reasons: string[]): InsightAssetDto {
  return { id: f.asset.id, assetId: f.asset.assetId, assetName: f.asset.assetName, location: f.asset.site.name, healthScore: f.health, reasons };
}

// ----- Query helpers -----

function numParam(q: AnalyticsQuery, key: string, fallback: number): number {
  const v = Number(q[key]);
  return q[key] !== null && q[key] !== undefined && q[key] !== '' && isFinite(v) && v > 0 ? v : fallback;
}

function flag(q: AnalyticsQuery, key: string): boolean {
  const v = q[key];
  return v === true || String(v ?? '').toLowerCase() === 'true';
}

function sortRows<T>(rows: T[], value: (r: T) => string | number | null, dir: 1 | -1): T[] {
  return [...rows].sort((a, b) => {
    const x = value(a);
    const y = value(b);
    if (x === null || y === null) return x === y ? 0 : x === null ? 1 : -1;
    return (typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y), 'en', { numeric: true })) * dir;
  });
}

function ranges(query: AnalyticsQuery) {
  const p = resolvePeriod(query);
  const current: Range = { from: p.from, to: p.to, months: p.months };
  return { p, current, previous: p.previous as Range };
}

const avg = (list: AssetFigures[], pick: (f: AssetFigures) => number): number | null => (list.length ? mean(list.map(pick)) : null);
const r1 = (v: number | null): number | null => (v === null ? null : round1(v));
const r0 = (v: number | null): number | null => (v === null ? null : Math.round(v));

// ----- Overview -----

function overview(query: AnalyticsQuery): ApOverviewDto {
  const threshold = numParam(query, 'healthThreshold', DEFAULT_HEALTH_THRESHOLD);
  const target = numParam(query, 'utilizationTarget', DEFAULT_UTILIZATION_TARGET);
  const { p, current, previous } = ranges(query);
  const scoped = scopeAssets(query);
  const now = allFigures(scoped, current, target);
  const before = allFigures(scoped, previous, target);
  const months = current.months;

  // Health trend: share of in-service assets per health band, month by month
  const shares = months.map((m) => {
    const hs = scoped.filter((a) => inService(a, m)).map((a) => healthAt(a, m));
    if (!hs.length) return null;
    const healthy = round1((hs.filter((h) => h >= 60).length / hs.length) * 100);
    const atRisk = round1((hs.filter((h) => h >= 40 && h < 60).length / hs.length) * 100);
    return { healthy, atRisk, critical: round1(Math.max(0, 100 - healthy - atRisk)) };
  });
  const healthTrend = monthlySeries(months, [
    { name: 'Healthy', value: (_m, i) => shares[i]?.healthy ?? null },
    { name: 'At Risk', value: (_m, i) => shares[i]?.atRisk ?? null },
    { name: 'Critical', value: (_m, i) => shares[i]?.critical ?? null }
  ]);

  const utilizationByCategory = DEMO_CATEGORIES.map((category) => {
    const list = now.filter((f) => f.asset.category === category);
    const active = round1(mean(list.map((f) => f.utilization)));
    const maintenance = round1(mean(list.map((f) => 100 - f.availability)));
    return { category, assetCount: list.length, active, idle: round1(Math.max(0, 100 - active - maintenance)), maintenance, utilization: active };
  }).filter((c) => c.assetCount > 0);

  const bands = BANDS.map((b) => {
    const count = now.filter((f) => bandOf(f.score) === b.band).length;
    return { ...b, count, percentage: now.length ? round1((count / now.length) * 100) : 0 };
  });

  // Reliability: fleet averages per month
  const monthAssets = months.map((m) => scoped.filter((a) => inService(a, m)));
  const reliabilityTrend = monthlySeries(months, [
    { name: 'MTBF (hrs)', value: (m, i) => (monthAssets[i].length ? Math.round(mean(monthAssets[i].map((a) => mtbfAt(a, m)))) : null) },
    { name: 'MTTR (hrs)', value: (m, i) => (monthAssets[i].length ? round1(mean(monthAssets[i].map((a) => mttrAt(a, m)))) : null) }
  ]);

  // Downtime: per-month sums; the totals are the sums of the trend
  const plannedByMonth = months.map((_m, i) => round1(sum(now.map((f) => f.monthly[i]?.planned ?? 0))));
  const unplannedByMonth = months.map((_m, i) => round1(sum(now.map((f) => f.monthly[i]?.unplanned ?? 0))));
  const plannedHours = round1(sum(plannedByMonth));
  const unplannedHours = round1(sum(unplannedByMonth));
  const downtimeTrend: SeriesDto = monthlySeries(months, [
    { name: 'Planned', value: (_m, i) => plannedByMonth[i] },
    { name: 'Unplanned', value: (_m, i) => unplannedByMonth[i] }
  ]);

  const ranked = sortRows(now, (f) => f.score, -1);
  const top = ranked.slice(0, TOP_BOTTOM);
  const topIds = new Set(top.map((f) => f.asset.id));
  const bottom = [...ranked].reverse().filter((f) => !topIds.has(f.asset.id)).slice(0, TOP_BOTTOM);

  const locations: ApLocationDto[] = DEMO_SITES.filter((s) => inSiteScope(query, s.name)).map((s) => {
    const list = now.filter((f) => f.asset.site.name === s.name);
    const health = avg(list, (f) => f.health);
    const utilization = avg(list, (f) => f.utilization);
    const score = avg(list, (f) => f.score);
    return {
      location: s.name,
      assetCount: list.length,
      averageHealthScore: r1(health),
      utilization: r1(utilization),
      availability: r1(avg(list, (f) => f.availability)),
      performanceScore: r0(score),
      status: (health ?? 0) < 60 ? 'At Risk' : (utilization ?? 0) < target ? 'Below Target' : 'On Track'
    };
  }).filter((l) => l.assetCount > 0);

  return {
    generatedAt: new Date().toISOString(),
    filters: { viewId: queryText(query, 'viewId') || null, healthThreshold: threshold, utilizationTarget: target },
    period: p.period,
    summary: {
      totalAssets: kpi(now.length, before.length, 'number'),
      averageHealthScore: kpi(r1(avg(now, (f) => f.health)), r1(avg(before, (f) => f.health)), 'number', 'points'),
      utilizationRate: kpi(r1(avg(now, (f) => f.utilization)), r1(avg(before, (f) => f.utilization)), 'percent', 'points'),
      availability: kpi(r1(avg(now, (f) => f.availability)), r1(avg(before, (f) => f.availability)), 'percent', 'points'),
      mtbf: kpi(r0(avg(now, (f) => f.mtbf)), r0(avg(before, (f) => f.mtbf)), 'hours'),
      mttr: kpi(r1(avg(now, (f) => f.mttr)), r1(avg(before, (f) => f.mttr)), 'hours')
    },
    healthTrend,
    utilizationByCategory,
    insights: insights(now, locations, threshold, target),
    scoreDistribution: { bands, ratedAssets: now.length, notRated: 0 },
    reliability: {
      mtbf: kpi(r0(avg(now, (f) => f.mtbf)), r0(avg(before, (f) => f.mtbf)), 'hours'),
      mttr: kpi(r1(avg(now, (f) => f.mttr)), r1(avg(before, (f) => f.mttr)), 'hours'),
      trend: reliabilityTrend
    },
    downtime: {
      plannedHours,
      unplannedHours,
      totalHours: round1(plannedHours + unplannedHours),
      events: sum(now.map((f) => f.failures)) + Math.round(plannedHours / 6),
      trend: downtimeTrend
    },
    topBottom: { top: top.map(row), bottom: bottom.map(row) },
    locations
  };
}

function insights(now: AssetFigures[], locations: ApLocationDto[], threshold: number, target: number): ApInsightDto[] {
  const below = sortRows(now.filter((f) => f.health < threshold), (f) => f.health, 1);
  const severe = below.filter((f) => f.health < 40).length;
  const critical: ApInsightDto = {
    key: 'below_health_threshold',
    severity: severe ? 'critical' : 'warning',
    title: below.length ? `${below.length} assets below health threshold` : 'All assets above health threshold',
    message: below.length
      ? `${below.length} of ${now.length} assets have a health score below ${threshold}${severe ? `, ${severe} of them below 40` : ''}. Schedule a condition assessment before they fail.`
      : `Every asset in this view has a health score of ${threshold} or more.`,
    count: below.length,
    assets: below.slice(0, 20).map((f) =>
      insightAsset(f, [`Health score ${f.health}`, `Availability ${f.availability}%`, ...(f.failures ? [`${f.failures} failures in the period`] : [])])
    ),
    locations: [...new Set(below.map((f) => f.asset.site.name))],
    actions: ['view_assets', 'create_work_order'],
    query: `healthBelow=${threshold}`
  };

  const due = sortRows(now.filter(needsIntervention), (f) => f.health, 1);
  const intervention: ApInsightDto = {
    key: 'maintenance_intervention',
    severity: due.length ? 'warning' : 'success',
    title: due.length ? `${due.length} assets need maintenance intervention` : 'No assets need intervention',
    message: due.length
      ? `${due.length} assets have health below ${INTERVENTION_HEALTH} and repair times of ${INTERVENTION_MTTR} hrs or more. Preventive service now avoids unplanned downtime.`
      : `No asset combines health below ${INTERVENTION_HEALTH} with long repair times.`,
    count: due.length,
    assets: due.slice(0, 20).map((f) => insightAsset(f, [`Health score ${f.health}`, `MTTR ${f.mttr} hrs`, `Unplanned downtime ${round1(f.unplanned)} hrs`])),
    locations: [...new Set(due.map((f) => f.asset.site.name))],
    actions: ['view_assets', 'create_work_order'],
    query: 'interventionOnly=true'
  };

  const low = sortRows(locations.filter((l) => (l.utilization ?? 0) < target), (l) => l.utilization, 1);
  const utilization: ApInsightDto = {
    key: 'utilization_below_target',
    severity: low.length > 1 ? 'warning' : low.length ? 'info' : 'success',
    title: low.length ? `${low.length} locations below utilization target` : 'Utilization on target',
    message: low.length
      ? `${low.length} of ${locations.length} locations run below the ${target}% utilization target; ${low[0].location} is lowest at ${low[0].utilization}%.`
      : `Every location meets the ${target}% utilization target.`,
    count: low.length,
    assets: [],
    locations: low.map((l) => l.location),
    actions: ['view_locations'],
    query: `utilizationBelow=${target}`
  };
  return [critical, intervention, utilization];
}

// ----- GET /assets -----

function assets(query: AnalyticsQuery) {
  const target = numParam(query, 'utilizationTarget', DEFAULT_UTILIZATION_TARGET);
  const { current } = ranges(query);
  let list = allFigures(scopeAssets(query), current, target);
  const healthBelow = numParam(query, 'healthBelow', 0);
  if (healthBelow) list = list.filter((f) => f.health < healthBelow);
  const healthAbove = numParam(query, 'healthAbove', 0);
  if (healthAbove) list = list.filter((f) => f.health >= healthAbove);
  const utilizationBelow = numParam(query, 'utilizationBelow', 0);
  if (utilizationBelow) list = list.filter((f) => f.utilization < utilizationBelow);
  if (flag(query, 'interventionOnly')) list = list.filter(needsIntervention);
  const band = queryText(query, 'performanceBand');
  if (band) list = list.filter((f) => bandOf(f.score) === band);
  const status = queryText(query, 'healthStatus');
  if (status) list = list.filter((f) => healthStatus(f.health) === status);
  const search = queryText(query, 'search').toLowerCase();
  if (search) list = list.filter((f) => `${f.asset.assetId} ${f.asset.assetName}`.toLowerCase().includes(search));

  const key = queryText(query, 'sortBy') || 'healthScore';
  const dir: 1 | -1 = String(query['sortDirection'] ?? '').toLowerCase() === 'desc' ? -1 : 1;
  const rows = sortRows(list.map(row), (r) => {
    const v = (r as unknown as Record<string, unknown>)[key];
    return typeof v === 'number' || typeof v === 'string' ? v : null;
  }, dir);
  return paged(rows, query, 50);
}

// ----- Source -----

export const ASSET_PERFORMANCE_STATIC: AnalyticsStaticSource = {
  filters(): ApFiltersDto {
    return {
      organizations: options(DEMO_ORGANIZATIONS),
      locations: options(DEMO_SITES.map((s) => s.name)),
      assetCategories: options(DEMO_CATEGORIES),
      assetTypes: options(DEMO_ASSET_TYPES)
    };
  },
  overview(query: AnalyticsQuery): ApOverviewDto {
    return overview(query);
  },
  get(path: string, query: AnalyticsQuery): unknown {
    switch (path) {
      case 'assets':
        return assets(query);
      case 'locations':
        return { items: overview(query).locations };
      default:
        return undefined;
    }
  }
};
