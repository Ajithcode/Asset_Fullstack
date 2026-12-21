import type { AnalyticsQuery, CountBreakdownDto, InsightAssetDto, SeriesDto } from '../shared/analytics-api.service';
import type { AnalyticsStaticSource } from '../shared/analytics-static';
import type { DemoAsset, DemoMonth } from '../shared/analytics-demo';
import type { MaBacklogDto, MaCompareDto, MaFiltersDto, MaInsightDto, MaOverviewDto, MaTechnicianDto } from './maintenance-analytics.data';
import {
  DEMO_ASSETS, DEMO_ASSET_TYPES, DEMO_CATEGORIES, DEMO_ORGANIZATIONS, DEMO_SITES, DEMO_TECHNICIANS, clamp, isoDay, kpi, mean, monthlySeries, monthsAgo,
  options, paged, pickOf, queryText, resolvePeriod, rnd, round1, scopeAssets, sum
} from '../shared/analytics-demo';

// STATIC DEMO: GET api/maintenance-analytics/{filters | overview | compare-periods | backlog}.
// A work order history (36 months up to today) is generated deterministically from the DEMO_ASSETS register:
// preventive and inspection orders on a schedule per category, corrective and emergency orders from each asset's
// failure rate. Every figure (cost, status, backlog, compliance, reliability, technicians) is counted from it.
// The maintenance type filter narrows cost, work order counts, status, backlog, technicians and the overdue /
// emergency / parts insights; PM compliance, MTTR / MTBF and downtime describe the assets and ignore it.

const DAY = 86_400_000;
const HISTORY_MONTHS = 36;
const DEFAULT_COMPLIANCE_TARGET = 90;
const DEFAULT_FAILURE_HEALTH = 40;
const DEFAULT_BACKLOG_SIZE = 10;
const DEFAULT_TECHNICIAN_LIMIT = 10;
/** Maintenance budget per asset per year (INR) */
const BUDGET_PER_ASSET_YEAR = 34_000;
/** Default emergency cost target: share of the budget */
const EMERGENCY_SHARE_TARGET = 0.2;

type WoType = 'Preventive' | 'Corrective' | 'Emergency' | 'Inspection';
const WO_TYPES: WoType[] = ['Preventive', 'Corrective', 'Emergency', 'Inspection'];
const STATUSES = ['Open', 'In Progress', 'On Hold', 'Overdue', 'Completed', 'Cancelled'];
const PRIORITY_RANK: Record<string, number> = { Critical: 4, High: 3, Medium: 2, Low: 1 };
const CAUSES = ['Mechanical Failure', 'Electrical Fault', 'Wear & Tear', 'Operator Error', 'Waiting for Parts'];
const MONTH_NAMES = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** Preventive interval in months, cost factor and parts that run short, per category. */
const CATEGORY_PROFILE: Record<string, { pm: number; inspection: number; cost: number; electrical: boolean; parts: string[] }> = {
  'HVAC': { pm: 1, inspection: 6, cost: 1.1, electrical: false, parts: ['Compressor contactor', 'Fan belt set', 'Filter element'] },
  'Electrical': { pm: 3, inspection: 6, cost: 1.3, electrical: true, parts: ['Contactor 40A', 'Fuse 32A', 'MCCB 400A'] },
  'Power Generation': { pm: 3, inspection: 6, cost: 1.5, electrical: true, parts: ['AVR module', 'Fuel injector', 'Battery 12V 100Ah'] },
  'Renewable Energy': { pm: 6, inspection: 6, cost: 0.9, electrical: true, parts: ['Inverter fan', 'DC isolator', 'String fuse'] },
  'Material Handling': { pm: 3, inspection: 6, cost: 0.8, electrical: false, parts: ['Hydraulic hose', 'Mast chain', 'Battery 12V 100Ah'] },
  'IT Equipment': { pm: 6, inspection: 6, cost: 0.7, electrical: true, parts: ['PSU module', 'SFP transceiver', 'Cooling fan'] },
  'Security': { pm: 6, inspection: 6, cost: 0.6, electrical: true, parts: ['Camera lens', 'Power adapter', 'Mounting bracket'] },
  'Safety & Security': { pm: 3, inspection: 3, cost: 0.5, electrical: false, parts: ['Sensor cell', 'Pump seal kit', 'Valve kit'] }
};
const DEFAULT_PROFILE = { pm: 3, inspection: 6, cost: 1, electrical: false, parts: ['Spare part'] };

interface Range {
  from: Date;
  /** Inclusive */
  to: Date;
  months: DemoMonth[];
}

// ----- Asset history (keep in step with asset-performance.static.ts) -----

const ASSET_INDEX = new Map<string, number>(DEMO_ASSETS.map((a, i): [string, number] => [a.id, i]));

function assetIndex(a: DemoAsset): number {
  return ASSET_INDEX.get(a.id) ?? 0;
}

function inServiceMonths(a: DemoAsset): number {
  const i = assetIndex(a);
  return i % 9 === 4 ? Math.floor(rnd(i, 21) * 16) : 999;
}

function inService(a: DemoAsset, m: DemoMonth): boolean {
  return monthsAgo(m) <= inServiceMonths(a);
}

function noise(a: DemoAsset, m: DemoMonth, salt: number): number {
  return monthsAgo(m) ? (rnd(assetIndex(a) * 97 + m.index, salt) - 0.5) * 2 : 0;
}

function healthAt(a: DemoAsset, m: DemoMonth): number {
  return Math.round(clamp(a.health - monthsAgo(m) * 0.35 + noise(a, m, 11) * 2, 5, 99));
}

function mttrAt(a: DemoAsset, m: DemoMonth): number {
  return Math.max(0.5, a.mttrHours + monthsAgo(m) * 0.04 + noise(a, m, 15) * 0.4);
}

function demoMonth(index: number): DemoMonth {
  const year = Math.floor(index / 12);
  const month = index - year * 12;
  return { year, month, index, label: `${MONTH_NAMES[month]} ${year}` };
}

function monthOf(t: number): DemoMonth {
  const d = new Date(t);
  return demoMonth(d.getUTCFullYear() * 12 + d.getUTCMonth());
}

function daysInMonth(m: DemoMonth): number {
  return new Date(Date.UTC(m.year, m.month + 1, 0)).getUTCDate();
}

function overlapDays(m: DemoMonth, r: Range): number {
  const start = Math.max(r.from.getTime(), Date.UTC(m.year, m.month, 1));
  const end = Math.min(r.to.getTime(), Date.UTC(m.year, m.month + 1, 0));
  return end < start ? 0 : Math.round((end - start) / DAY) + 1;
}

function todayUtc(): number {
  const d = new Date();
  return Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());
}

// ----- Work order history -----

interface DemoWorkOrder {
  id: string;
  workOrderId: string;
  type: WoType;
  priority: string;
  asset: DemoAsset;
  /** UTC midnight timestamps */
  created: number;
  due: number;
  /** When the work is (or will be) completed; after "as of" it is still open */
  done: number;
  cancelled: boolean;
  technician: string | null;
  cost: number;
  labor: number;
  responseHours: number;
  repairHours: number;
  firstTimeFix: boolean;
  partsShortage: boolean;
  part: string | null;
  cause: string | null;
  downtimeHours: number;
}

const SKILL = DEMO_TECHNICIANS.map((_t, i) => (rnd(i, 61) - 0.5) * 0.16);

const COST_RANGE: Record<WoType, [number, number]> = { Preventive: [600, 2400], Inspection: [250, 950], Corrective: [1800, 8200], Emergency: [3500, 12000] };
const RESPONSE_RANGE: Record<WoType, [number, number]> = { Preventive: [4, 30], Inspection: [4, 24], Corrective: [2, 14], Emergency: [0.5, 3] };
const SLA_DAYS: Record<string, number> = { Critical: 2, High: 3, Medium: 7, Low: 14 };

function makeOrder(a: DemoAsset, type: WoType, m: DemoMonth, day: number, h: number, today: number): DemoWorkOrder {
  const i = assetIndex(a);
  const profile = CATEGORY_PROFILE[a.category] ?? DEFAULT_PROFILE;
  const health = healthAt(a, m);
  const ago = monthsAgo(m);
  const created = Date.UTC(m.year, m.month, day);

  const priority =
    type === 'Emergency' ? 'Critical'
      : type === 'Corrective' ? (health < 50 ? 'High' : pickOf(['High', 'Medium', 'Medium', 'Low'], h, 2))
        : type === 'Preventive' ? (rnd(h, 2) < 0.6 ? 'Medium' : 'Low')
          : rnd(h, 2) < 0.7 ? 'Low' : 'Medium';
  const sla = type === 'Emergency' ? 1 : type === 'Corrective' ? SLA_DAYS[priority] ?? 7 : type === 'Preventive' ? 7 : 10;

  const site = Math.max(0, DEMO_SITES.findIndex((s) => s.name === a.site.name));
  const tr = rnd(h, 9);
  const techIndex = tr < 0.8 ? (site * 2 + (tr < 0.4 ? 0 : 1)) % DEMO_TECHNICIANS.length : Math.floor(rnd(h, 10) * DEMO_TECHNICIANS.length);
  const skill = SKILL[techIndex] ?? 0;

  const failure = type === 'Corrective' || type === 'Emergency';
  const partsShortage = failure && rnd(h, 3) < 0.08;
  const onTimeChance = (type === 'Preventive' ? 0.93 : type === 'Emergency' ? 0.9 : 0.88) - ago * 0.004 - (health < 40 ? 0.06 : 0) + skill;
  let lag = rnd(h, 4) < onTimeChance ? Math.floor(rnd(h, 5) * (sla + 1)) : sla + 1 + Math.floor(rnd(h, 5) * 20);
  if (rnd(h, 6) < 0.025) lag = sla + 25 + Math.floor(rnd(h, 7) * 45);
  if (partsShortage) lag += 10 + Math.floor(rnd(h, 8) * 20);
  const done = created + lag * DAY;
  const cancelled = rnd(h, 11) < 0.02;

  const [cMin, cMax] = COST_RANGE[type];
  const cost = cancelled ? 0 : Math.round((cMin + rnd(h, 12) * (cMax - cMin)) * profile.cost * (health < 40 && failure ? 1.25 : 1) / 10) * 10;
  const [rMin, rMax] = RESPONSE_RANGE[type];
  const responseHours = round1((rMin + rnd(h, 13) * (rMax - rMin)) * (1 - skill * 2));
  const repairHours = failure ? round1(mttrAt(a, m) * (0.6 + rnd(h, 14) * 0.8) * (type === 'Emergency' ? 1.3 : 1)) : round1(1 + rnd(h, 14) * 3);

  let cause: string | null = null;
  if (failure) {
    const r = rnd(h, 15);
    cause = partsShortage ? 'Waiting for Parts'
      : r < 0.38 ? (profile.electrical ? 'Electrical Fault' : 'Mechanical Failure')
        : r < 0.58 ? (profile.electrical ? 'Mechanical Failure' : 'Electrical Fault')
          : r < 0.85 ? 'Wear & Tear' : 'Operator Error';
  }
  const waitHours = partsShortage ? 4 + Math.floor(rnd(h, 16) * 16) : 0;

  return {
    id: `wo-${i}-${m.index}-${h % 100_000}`,
    workOrderId: '',
    type,
    priority,
    asset: a,
    created,
    due: created + sla * DAY,
    done,
    cancelled,
    technician: done > today && rnd(h, 17) < 0.2 ? null : DEMO_TECHNICIANS[techIndex] ?? null,
    cost,
    labor: Math.round(cost * (0.4 + rnd(h, 18) * 0.25)),
    responseHours,
    repairHours,
    firstTimeFix: rnd(h, 19) < (failure ? 0.8 + skill : 0.96),
    partsShortage,
    part: partsShortage ? pickOf(profile.parts, h, 20) : null,
    cause,
    downtimeHours: failure ? round1(repairHours + waitHours + (type === 'Emergency' ? responseHours : 0)) : 0
  };
}

let cache: { key: number; list: DemoWorkOrder[] } | null = null;

/** Every work order of the last HISTORY_MONTHS months up to today, oldest first. */
function workOrders(): DemoWorkOrder[] {
  const today = todayUtc();
  if (cache && cache.key === today) return cache.list;
  const t = new Date(today);
  const currentIndex = t.getUTCFullYear() * 12 + t.getUTCMonth();
  const list: DemoWorkOrder[] = [];
  DEMO_ASSETS.forEach((a, i) => {
    const profile = CATEGORY_PROFILE[a.category] ?? DEFAULT_PROFILE;
    for (let k = HISTORY_MONTHS; k >= 0; k--) {
      const m = demoMonth(currentIndex - k);
      if (!inService(a, m)) continue;
      const days = daysInMonth(m);
      const seed = i * 7919 + m.index * 131;
      const add = (type: WoType, n: number) => {
        const h = seed + n * 17 + WO_TYPES.indexOf(type) * 3;
        const day = 1 + Math.floor(rnd(h, 1) * days);
        if (Date.UTC(m.year, m.month, day) <= today) list.push(makeOrder(a, type, m, day, h, today));
      };
      if ((m.index + i) % profile.pm === 0) add('Preventive', 0);
      if ((m.index + i * 2) % profile.inspection === 0) add('Inspection', 0);
      const rate = (a.failuresYear / 12) * (1 + monthsAgo(m) * 0.015);
      const corrective = Math.floor(rate * 0.78 + rnd(seed, 40));
      const emergency = Math.floor(rate * 0.22 * (a.health < 45 ? 1.8 : 1) + rnd(seed, 41));
      for (let n = 0; n < corrective; n++) add('Corrective', n);
      for (let n = 0; n < emergency; n++) add('Emergency', n + 10);
    }
  });
  list.sort((x, y) => x.created - y.created || x.id.localeCompare(y.id));
  const seq: Record<number, number> = {};
  for (const w of list) {
    const year = new Date(w.created).getUTCFullYear();
    seq[year] = (seq[year] ?? 1000) + 1;
    w.workOrderId = `WO-${year}-${seq[year]}`;
  }
  cache = { key: today, list };
  return list;
}

// ----- Work order state as of a date -----

function isOpenAt(w: DemoWorkOrder, asOf: number): boolean {
  return !w.cancelled && w.created <= asOf && w.done > asOf;
}

function isOverdueAt(w: DemoWorkOrder, asOf: number): boolean {
  return isOpenAt(w, asOf) && w.due < asOf;
}

function statusAt(w: DemoWorkOrder, asOf: number): string {
  if (w.cancelled) return 'Cancelled';
  if (w.done <= asOf) return 'Completed';
  if (w.partsShortage) return 'On Hold';
  if (w.due < asOf) return 'Overdue';
  return w.created + w.responseHours * 3_600_000 <= asOf ? 'In Progress' : 'Open';
}

function inRange(t: number, r: Range): boolean {
  return t >= r.from.getTime() && t <= r.to.getTime();
}

function backlogRow(w: DemoWorkOrder, asOf: number): MaBacklogDto {
  return {
    id: w.id,
    workOrderId: w.workOrderId,
    workType: w.type,
    priority: w.priority,
    assetRecordId: w.asset.id,
    assetId: w.asset.assetId,
    assetName: w.asset.assetName,
    location: w.asset.site.name,
    ageDays: Math.max(0, Math.round((asOf - w.created) / DAY)),
    assignedTo: w.technician,
    status: statusAt(w, asOf),
    dueDate: new Date(w.due).toISOString(),
    isOverdue: isOverdueAt(w, asOf),
    partsShortage: w.partsShortage
  };
}

/** Highest priority first, then oldest. */
function byPriority(a: MaBacklogDto, b: MaBacklogDto): number {
  return (PRIORITY_RANK[b.priority] ?? 0) - (PRIORITY_RANK[a.priority] ?? 0) || (b.ageDays ?? 0) - (a.ageDays ?? 0);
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

const money = (v: number) => `INR ${Math.round(v).toLocaleString('en-US')}`;
const pct = (part: number, whole: number) => (whole ? round1((part / whole) * 100) : 0);

/** Scope of a query: assets in the filter, their work orders, and the period. */
function scope(query: AnalyticsQuery) {
  const p = resolvePeriod(query);
  const assets = scopeAssets(query);
  const ids = new Set(assets.map((a) => a.id));
  const type = queryText(query, 'maintenanceType');
  const all = workOrders().filter((w) => ids.has(w.asset.id));
  const orders = type ? all.filter((w) => w.type === type) : all;
  const current: Range = { from: p.from, to: p.to, months: p.months };
  const previous: Range = p.previous;
  return { p, assets, all, orders, current, previous };
}

function breakdown(labels: string[], count: (label: string) => number): CountBreakdownDto {
  const items = labels.map((label) => ({ label, count: count(label) })).filter((i) => i.count > 0);
  const total = sum(items.map((i) => i.count));
  return { total, items: items.map((i) => ({ ...i, percentage: pct(i.count, total) })) };
}

// ----- Figures -----

const PLANNED: WoType[] = ['Preventive', 'Inspection'];

function costTrend(orders: DemoWorkOrder[], months: DemoMonth[]): SeriesDto {
  const byMonth = months.map((m) => orders.filter((w) => monthOf(w.created).index === m.index));
  const cost = (i: number, types: WoType[]) => sum(byMonth[i].filter((w) => types.includes(w.type)).map((w) => w.cost));
  return monthlySeries(months, [
    { name: 'Planned', value: (_m, i) => cost(i, PLANNED) },
    { name: 'Corrective', value: (_m, i) => cost(i, ['Corrective']) },
    { name: 'Emergency', value: (_m, i) => cost(i, ['Emergency']) },
    { name: 'Total Cost', value: (_m, i) => sum(byMonth[i].map((w) => w.cost)) }
  ]);
}

function compliance(all: DemoWorkOrder[], r: Range): { completed: number; due: number; value: number | null } {
  const due = all.filter((w) => w.type === 'Preventive' && !w.cancelled && inRange(w.due, r));
  const completed = due.filter((w) => w.done <= w.due).length;
  return { completed, due: due.length, value: due.length ? pct(completed, due.length) : null };
}

const isFailure = (w: DemoWorkOrder) => !w.cancelled && (w.type === 'Corrective' || w.type === 'Emergency');

function mttr(failures: DemoWorkOrder[], asOf: number): number | null {
  const done = failures.filter((w) => w.done <= asOf);
  return done.length ? round1(mean(done.map((w) => w.repairHours))) : null;
}

/** Operating hours of the in-service assets in the range per failure. */
function mtbf(assets: DemoAsset[], failures: number, r: Range): number | null {
  if (!failures) return null;
  const hours = sum(r.months.map((m) => assets.filter((a) => inService(a, m)).length * overlapDays(m, r) * 24));
  return Math.round(hours / failures);
}

function technicians(orders: DemoWorkOrder[], asOf: number, limit: number): MaTechnicianDto[] {
  const rows: MaTechnicianDto[] = [];
  DEMO_TECHNICIANS.forEach((name, i) => {
    const mine = orders.filter((w) => w.technician === name && !w.cancelled);
    if (!mine.length) return;
    const completed = mine.filter((w) => w.done <= asOf);
    const responded = mine.filter((w) => w.created + w.responseHours * 3_600_000 <= asOf);
    rows.push({
      technician: name,
      technicianId: `tech-${String(i + 1).padStart(3, '0')}`,
      assigned: mine.length,
      completed: completed.length,
      firstTimeFixRate: completed.length ? pct(completed.filter((w) => w.firstTimeFix).length, completed.length) : null,
      avgResponseHours: responded.length ? round1(mean(responded.map((w) => w.responseHours))) : null,
      slaCompliance: completed.length ? pct(completed.filter((w) => w.done <= w.due).length, completed.length) : null
    });
  });
  return rows.sort((a, b) => b.completed - a.completed).slice(0, limit);
}

// ----- Overview -----

function overview(query: AnalyticsQuery): MaOverviewDto {
  const { p, assets, all, orders, current, previous } = scope(query);
  const complianceTarget = numParam(query, 'complianceTarget', DEFAULT_COMPLIANCE_TARGET);
  const failureHealth = numParam(query, 'failureHealthThreshold', DEFAULT_FAILURE_HEALTH);
  const backlogSize = numParam(query, 'backlogSize', DEFAULT_BACKLOG_SIZE);
  const technicianLimit = numParam(query, 'technicianLimit', DEFAULT_TECHNICIAN_LIMIT);
  const asOf = current.to.getTime();
  const prevAsOf = previous.to.getTime();
  const months = current.months;
  const last = months[months.length - 1];

  const inPeriod = orders.filter((w) => inRange(w.created, current));
  const inPrevious = orders.filter((w) => inRange(w.created, previous));
  const totalCost = sum(inPeriod.map((w) => w.cost));
  const typeCost = (types: WoType[]) => sum(inPeriod.filter((w) => types.includes(w.type)).map((w) => w.cost));
  const liveAssets = assets.filter((a) => last && inService(a, last));
  const budget = liveAssets.length ? Math.round((liveAssets.length * BUDGET_PER_ASSET_YEAR * p.days) / 365 / 1000) * 1000 : null;
  const emergencyTarget = numParam(query, 'emergencyCostTarget', 0) || (budget === null ? null : Math.round((budget * EMERGENCY_SHARE_TARGET) / 1000) * 1000);

  // Backlog as of the end of the period
  const backlog = orders.filter((w) => isOpenAt(w, asOf)).map((w) => backlogRow(w, asOf)).sort(byPriority);
  const openBefore = orders.filter((w) => isOpenAt(w, prevAsOf)).length;

  // PM compliance (all preventive orders of the scoped assets)
  const pmNow = compliance(all, current);
  const pmBefore = compliance(all, previous);
  const pmByMonth = months.map((m) => compliance(all, { from: new Date(Math.max(current.from.getTime(), Date.UTC(m.year, m.month, 1))), to: new Date(Math.min(asOf, Date.UTC(m.year, m.month + 1, 0))), months: [m] }));

  // Reliability (failure orders of the scoped assets)
  const failuresNow = all.filter((w) => isFailure(w) && inRange(w.created, current));
  const failuresBefore = all.filter((w) => isFailure(w) && inRange(w.created, previous));
  const failuresByMonth = months.map((m) => failuresNow.filter((w) => monthOf(w.created).index === m.index));
  const mtbfNow = mtbf(assets, failuresNow.length, current);
  const mtbfBefore = mtbf(assets, failuresBefore.length, previous);
  const mttrNow = mttr(failuresNow, asOf);
  const mttrBefore = mttr(failuresBefore, prevAsOf);

  // Downtime by cause
  const causeHours = CAUSES.map((cause) => ({ cause, hours: round1(sum(failuresNow.filter((w) => w.cause === cause).map((w) => w.downtimeHours))) }))
    .filter((c) => c.hours > 0)
    .sort((a, b) => b.hours - a.hours);
  const downtimeTotal = round1(sum(causeHours.map((c) => c.hours)));

  return {
    generatedAt: new Date().toISOString(),
    filters: { complianceTarget, emergencyCostTarget: emergencyTarget, failureHealthThreshold: failureHealth },
    period: p.period,
    summary: {
      maintenanceCost: kpi(totalCost, sum(inPrevious.map((w) => w.cost)), 'currency'),
      openWorkOrders: kpi(backlog.length, openBefore, 'number'),
      preventiveCompliance: kpi(pmNow.value, pmBefore.value, 'percent', 'points'),
      mttr: kpi(mttrNow, mttrBefore, 'hours'),
      mtbf: kpi(mtbfNow, mtbfBefore, 'hours')
    },
    costTrend: {
      trend: costTrend(inPeriod, months),
      totals: {
        planned: typeCost(PLANNED),
        corrective: typeCost(['Corrective']),
        emergency: typeCost(['Emergency']),
        unassigned: 0,
        total: totalCost,
        laborCost: sum(inPeriod.map((w) => w.labor)),
        sparePartsCost: totalCost - sum(inPeriod.map((w) => w.labor)),
        budget
      }
    },
    workOrdersByType: breakdown(WO_TYPES, (t) => inPeriod.filter((w) => w.type === t).length),
    workOrderStatus: breakdown(STATUSES, (s) => inPeriod.filter((w) => statusAt(w, asOf) === s).length),
    insights: insights(assets, orders, inPeriod, inPrevious, backlog, current, asOf, failureHealth, emergencyTarget),
    preventiveCompliance: {
      value: pmNow.value,
      target: complianceTarget,
      meetsTarget: pmNow.value === null ? null : pmNow.value >= complianceTarget,
      previousValue: pmBefore.value,
      change: pmNow.value === null || pmBefore.value === null ? null : round1(pmNow.value - pmBefore.value),
      completed: pmNow.completed,
      due: pmNow.due,
      trend: monthlySeries(months, [
        { name: 'Compliance (%)', value: (_m, i) => pmByMonth[i].value },
        { name: 'Target (%)', value: () => complianceTarget }
      ])
    },
    reliability: {
      mtbf: kpi(mtbfNow, mtbfBefore, 'hours'),
      mttr: kpi(mttrNow, mttrBefore, 'hours'),
      trend: monthlySeries(months, [
        { name: 'MTTR (hrs)', value: (_m, i) => mttr(failuresByMonth[i], asOf) },
        { name: 'MTBF (hrs)', value: (m, i) => mtbf(assets, failuresByMonth[i].length, { from: current.from, to: current.to, months: [m] }) }
      ])
    },
    downtimeByCause: {
      totalHours: downtimeTotal,
      causes: causeHours.map((c) => ({ ...c, percentage: pct(c.hours, downtimeTotal) })),
      trend: monthlySeries(
        months,
        causeHours.map((c) => ({
          name: c.cause,
          value: (_m: DemoMonth, i: number) => round1(sum(failuresByMonth[i].filter((w) => w.cause === c.cause).map((w) => w.downtimeHours)))
        }))
      )
    },
    backlog: backlog.slice(0, backlogSize),
    backlogTotal: backlog.length,
    technicians: technicians(inPeriod, asOf, technicianLimit)
  };
}

function insights(
  assets: DemoAsset[], orders: DemoWorkOrder[], inPeriod: DemoWorkOrder[], inPrevious: DemoWorkOrder[], backlog: MaBacklogDto[],
  current: Range, asOf: number, failureHealth: number, emergencyTarget: number | null
): MaInsightDto[] {
  const byId = new Map(orders.map((w): [string, DemoWorkOrder] => [w.id, w]));

  // Overdue work orders
  const overdue = backlog.filter((b) => b.isOverdue).sort((a, b) => (b.ageDays ?? 0) - (a.ageDays ?? 0));
  const urgent = overdue.filter((b) => b.priority === 'Critical' || b.priority === 'High').length;
  const overdueInsight: MaInsightDto = {
    key: 'overdue_work_orders',
    severity: overdue.length >= 10 ? 'critical' : overdue.length ? 'warning' : 'success',
    title: overdue.length ? `${overdue.length} overdue work orders` : 'No overdue work orders',
    message: overdue.length
      ? `${overdue.length} open work orders are past their due date${urgent ? `, ${urgent} of them Critical or High priority` : ''}. The oldest has been open ${overdue[0].ageDays} days.`
      : 'Every open work order is within its due date.',
    count: overdue.length,
    workOrders: overdue.slice(0, 20).map((b) => {
      const w = byId.get(b.id);
      const late = w ? Math.max(1, Math.round((asOf - w.due) / DAY)) : 0;
      return { id: b.id, workOrderId: b.workOrderId, assetId: b.assetId, assetName: b.assetName, priority: b.priority, status: b.status, reasons: [`${late} days past due`] };
    }),
    assets: [],
    parts: [],
    actions: overdue.length ? ['view_work_orders', 'create_action_plan'] : ['view_work_orders'],
    query: 'status=Overdue'
  };

  // Emergency cost against target
  const emergencyOrders = inPeriod.filter((w) => w.type === 'Emergency' && !w.cancelled);
  const emergency = sum(emergencyOrders.map((w) => w.cost));
  const emergencyBefore = sum(inPrevious.filter((w) => w.type === 'Emergency').map((w) => w.cost));
  const total = sum(inPeriod.map((w) => w.cost));
  const over = emergencyTarget !== null && emergency > emergencyTarget;
  const change = emergencyBefore ? round1(((emergency - emergencyBefore) / emergencyBefore) * 100) : 0;
  const emergencyInsight: MaInsightDto = {
    key: 'emergency_cost',
    severity: over ? 'warning' : 'success',
    title: over ? 'Emergency maintenance cost above target' : 'Emergency maintenance cost within target',
    message: `${emergencyOrders.length} emergency work orders cost ${money(emergency)} (${pct(emergency, total)}% of maintenance spend)` +
      (emergencyTarget === null ? '.' : ` against a target of ${money(emergencyTarget)}.`) +
      (emergencyBefore ? ` ${change >= 0 ? 'Up' : 'Down'} ${Math.abs(change)}% on the previous period.` : ''),
    count: emergencyOrders.length,
    workOrders: [],
    assets: [],
    parts: [],
    actions: ['view_details', 'create_action_plan'],
    query: 'maintenanceType=Emergency'
  };

  // Assets approaching failure (health at the end of the period)
  const last = current.months[current.months.length - 1];
  const failing = assets
    .filter((a) => last && inService(a, last))
    .map((a) => ({ a, health: last ? healthAt(a, last) : a.health }))
    .filter((x) => x.health < failureHealth)
    .sort((x, y) => x.health - y.health);
  const failingAssets: InsightAssetDto[] = failing.map(({ a, health }) => {
    const failures = inPeriod.filter((w) => w.asset.id === a.id && isFailure(w)).length;
    const open = backlog.filter((b) => b.assetRecordId === a.id).length;
    const reasons = [`Health score ${health}`];
    if (failures) reasons.push(`${failures} breakdowns in the period`);
    if (open) reasons.push(`${open} open work orders`);
    reasons.push(`MTTR ${round1(a.mttrHours)} hrs`);
    return { id: a.id, assetId: a.assetId, assetName: a.assetName, location: a.site.name, healthScore: health, reasons };
  });
  const failureInsight: MaInsightDto = {
    key: 'assets_approaching_failure',
    severity: failing.length ? 'critical' : 'success',
    title: failing.length ? `${failing.length} assets approaching failure threshold` : 'No assets near the failure threshold',
    message: failing.length
      ? `${failing.length} assets have a health score below ${failureHealth}. Plan corrective work before they break down.`
      : `Every asset in this view has a health score of ${failureHealth} or more.`,
    count: failing.length,
    workOrders: [],
    assets: failingAssets,
    parts: [],
    actions: failing.length ? ['view_assets', 'create_action_plan'] : ['view_assets'],
    query: `healthBelow=${failureHealth}`
  };

  // Spare parts shortage
  const waiting = backlog.filter((b) => b.partsShortage);
  const parts = [...new Set(waiting.map((b) => byId.get(b.id)?.part).filter((x): x is string => !!x))];
  const partsInsight: MaInsightDto = {
    key: 'spare_parts_shortage',
    severity: waiting.length ? 'warning' : 'success',
    title: waiting.length ? `${waiting.length} work orders waiting for spare parts` : 'No spare parts shortages',
    message: waiting.length
      ? `${waiting.length} work orders are on hold until parts arrive: ${parts.slice(0, 3).join(', ')}${parts.length > 3 ? ` and ${parts.length - 3} more` : ''}.`
      : 'No open work order is waiting for spare parts.',
    count: waiting.length,
    workOrders: waiting.slice(0, 20).map((b) => ({
      id: b.id, workOrderId: b.workOrderId, assetId: b.assetId, assetName: b.assetName, priority: b.priority, status: b.status,
      reasons: [`Waiting for ${byId.get(b.id)?.part ?? 'parts'}`]
    })),
    assets: [],
    parts,
    actions: waiting.length ? ['view_work_orders', 'create_action_plan', 'open_inventory'] : ['open_inventory'],
    query: 'partsShortage=true'
  };

  return [overdueInsight, emergencyInsight, failureInsight, partsInsight];
}

// ----- GET /compare-periods -----

function comparePeriods(query: AnalyticsQuery): MaCompareDto {
  const { current, previous, orders } = scope(query);
  const trend = costTrend(orders.filter((w) => inRange(w.created, previous)), previous.months);
  // Align with the current period's months (last N months of the previous period, padded at the start)
  const n = current.months.length;
  const align = <T>(list: T[], pad: T): T[] => (list.length >= n ? list.slice(list.length - n) : [...Array<T>(n - list.length).fill(pad), ...list]);
  return {
    compareCostTrend: {
      categories: align(trend.categories, ''),
      series: trend.series.map((s) => ({ name: s.name, values: align<number | null>(s.values, null) }))
    }
  };
}

// ----- GET /backlog -----

function backlogList(query: AnalyticsQuery) {
  const { orders, current } = scope(query);
  const asOf = current.to.getTime();
  let rows = orders.filter((w) => isOpenAt(w, asOf)).map((w) => backlogRow(w, asOf));
  const status = queryText(query, 'status');
  if (status) rows = rows.filter((r) => (status === 'Overdue' ? r.isOverdue : r.status === status));
  if (flag(query, 'partsShortage')) rows = rows.filter((r) => r.partsShortage);
  if (flag(query, 'overdueOnly')) rows = rows.filter((r) => r.isOverdue);
  const priority = queryText(query, 'priority');
  if (priority) rows = rows.filter((r) => r.priority === priority);
  const workType = queryText(query, 'workType');
  if (workType) rows = rows.filter((r) => r.workType === workType);
  const technician = queryText(query, 'assignedTo') || queryText(query, 'technician');
  if (technician) rows = rows.filter((r) => (r.assignedTo ?? 'Unassigned') === technician);
  const search = queryText(query, 'search').toLowerCase();
  if (search) rows = rows.filter((r) => `${r.workOrderId} ${r.assetId} ${r.assetName}`.toLowerCase().includes(search));

  const key = queryText(query, 'sortBy');
  const dir = String(query['sortDirection'] ?? '').toLowerCase() === 'asc' ? 1 : -1;
  if (!key || key === 'priority') rows.sort((a, b) => byPriority(a, b) * -dir);
  else {
    const value = (r: MaBacklogDto): string | number =>
      key === 'ageDays' ? r.ageDays ?? 0 : key === 'dueDate' ? r.dueDate ?? '' : key === 'assetName' ? r.assetName ?? '' : key === 'location' ? r.location ?? ''
        : key === 'assignedTo' ? r.assignedTo ?? '' : key === 'status' ? r.status : r.workOrderId ?? r.id;
    rows.sort((a, b) => {
      const x = value(a);
      const y = value(b);
      return (typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y), 'en', { numeric: true })) * dir;
    });
  }
  return { ...paged(rows, query, 50), asOf: isoDay(current.to) };
}

// ----- Source -----

export const MAINTENANCE_ANALYTICS_STATIC: AnalyticsStaticSource = {
  filters(): MaFiltersDto {
    return {
      organizations: options(DEMO_ORGANIZATIONS),
      locations: options(DEMO_SITES.map((s) => s.name)),
      assetCategories: options(DEMO_CATEGORIES),
      assetTypes: options(DEMO_ASSET_TYPES)
    };
  },
  overview(query: AnalyticsQuery): MaOverviewDto {
    return overview(query);
  },
  get(path: string, query: AnalyticsQuery): unknown {
    switch (path) {
      case 'compare-periods':
        return comparePeriods(query);
      case 'backlog':
        return backlogList(query);
      default:
        return undefined;
    }
  }
};
