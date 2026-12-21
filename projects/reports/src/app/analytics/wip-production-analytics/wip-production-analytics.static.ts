import type { AnalyticsQuery, CountBreakdownDto, SeriesDto } from '../shared/analytics-api.service';
import type { AnalyticsStaticSource } from '../shared/analytics-static';
import type { DemoMonth, DemoSite } from '../shared/analytics-demo';
import type { PaFiltersDto, PaInsightDto, PaOrderDto, PaOverviewDto } from './wip-production-analytics.data';
import {
  DEMO_ASSETS, DEMO_SITES, clamp, inSiteScope, dayFromToday, kpi, monthlySeries, options, paged, pickOf, queryText, resolvePeriod, rnd, rndInt, round1
} from '../shared/analytics-demo';

// STATIC DEMO: GET api/production-analytics/{filters, overview, orders}, built from a deterministic production order
// history: six production lines of the plant release orders every few days; each order queues, runs through the
// line's work centers and completes (some late, a few held for quality or material). Output, WIP, on-time completion,
// work order status, active orders and bottlenecks are all read from that one history at the end of the period.

const DAY = 86_400_000;
const HISTORY_DAYS = 1500;
const UTILIZATION_TARGET = 85;
const AT_RISK_GAP = 10;
const UNIT = 'units';

// Kept identical to WIP_STAGES / WORK_ORDER_STATUSES / DOWNTIME_CAUSES in wip-production-analytics.data.ts
// (not imported at runtime to avoid a cycle through the page module).
const STAGES = ['Raw Material', 'In Process', 'Quality Inspection', 'Ready for Dispatch'];
const STAGE_VALUE = [0.45, 0.7, 0.9, 1];
const ORDER_STATUSES = ['Not Started', 'In Progress', 'On Hold', 'Completed'];
const CAUSES = ['Mechanical', 'Material Shortage', 'Changeover', 'Quality Hold', 'Unplanned'];
const CAUSE_HOURS = [14, 9, 11, 6, 7];

interface Line {
  idx: number;
  name: string;
  plant: DemoSite;
  workCenters: string[];
  /** Typical equipment utilization % */
  baseUtil: number;
  /** Units a full month */
  monthlyTarget: number;
  /** Machinery assets of the plant the work centers run on */
  assets: string[];
}

const LINE_DEFS: { name: string; plant: string; workCenters: string[]; baseUtil: number; monthlyTarget: number }[] = [
  { name: 'Line A', plant: 'Riverside Plant', workCenters: ['CUT-A1', 'MCH-A2', 'WLD-A3', 'ASM-A4', 'QCI-A5'], baseUtil: 89, monthlyTarget: 6200 },
  { name: 'Line B', plant: 'Riverside Plant', workCenters: ['CUT-B1', 'PRS-B2', 'ASM-B3', 'PNT-B4', 'QCI-B5'], baseUtil: 84, monthlyTarget: 5400 },
  { name: 'Line C', plant: 'Riverside Plant', workCenters: ['MCH-C1', 'MCH-C2', 'ASM-C3', 'QCI-C4'], baseUtil: 72, monthlyTarget: 4300 },
  { name: 'Line D', plant: 'Riverside Plant', workCenters: ['CUT-D1', 'WLD-D2', 'PNT-D3', 'PKG-D4'], baseUtil: 91, monthlyTarget: 5600 },
  { name: 'Line E', plant: 'Riverside Plant', workCenters: ['MLD-E1', 'ASM-E2', 'QCI-E3', 'PKG-E4'], baseUtil: 79, monthlyTarget: 3900 },
  { name: 'Line F', plant: 'Riverside Plant', workCenters: ['CUT-F1', 'MCH-F2', 'ASM-F3', 'PKG-F4'], baseUtil: 86, monthlyTarget: 4700 }
];

const LINES: Line[] = LINE_DEFS.map((d, idx) => {
  const plant = DEMO_SITES.find((s) => s.name === d.plant) ?? DEMO_SITES[0];
  const machines = DEMO_ASSETS.filter((a) => a.site.name === plant.name && (a.category === 'Material Handling' || a.category === 'Power Generation' || a.category === 'Electrical')).map((a) => a.assetId);
  return { idx, name: d.name, plant, workCenters: d.workCenters, baseUtil: d.baseUtil, monthlyTarget: d.monthlyTarget, assets: machines };
});

interface Product {
  name: string;
  /** INR per finished unit */
  cost: number;
  min: number;
  max: number;
  lines: string[];
}

const PRODUCTS: Product[] = [
  { name: 'Steel Enclosure SE-200', cost: 420, min: 150, max: 600, lines: ['Line A', 'Line D'] },
  { name: 'Control Panel CP-48', cost: 1850, min: 40, max: 180, lines: ['Line B', 'Line F'] },
  { name: 'HVAC Duct Assembly', cost: 260, min: 200, max: 900, lines: ['Line A', 'Line E'] },
  { name: 'Pump Housing PH-75', cost: 640, min: 100, max: 450, lines: ['Line C'] },
  { name: 'Cable Tray CT-300', cost: 95, min: 400, max: 1500, lines: ['Line D', 'Line B'] },
  { name: 'Switchgear Cabinet SG-12', cost: 2400, min: 30, max: 120, lines: ['Line B'] },
  { name: 'Valve Body VB-50', cost: 310, min: 200, max: 800, lines: ['Line C', 'Line F'] },
  { name: 'Conveyor Roller CR-89', cost: 140, min: 300, max: 1200, lines: ['Line E', 'Line A'] },
  { name: 'Mounting Bracket MB-10', cost: 38, min: 800, max: 2500, lines: ['Line D', 'Line F'] },
  { name: 'Filter Housing FH-30', cost: 220, min: 200, max: 700, lines: ['Line E', 'Line C'] }
];

type Hold = '' | 'quality' | 'material';

interface Order {
  id: string;
  orderNo: string;
  product: Product;
  line: Line;
  planned: number;
  release: number;
  start: number;
  finish: number;
  due: number;
  hold: Hold;
  priority: string;
  seed: number;
}

interface History {
  key: string;
  today: number;
  orders: Order[];
}

let cache: History | null = null;

function todayMs(): number {
  return Date.parse(dayFromToday(0));
}

function monthsBack(ms: number, today: number): number {
  const a = new Date(ms);
  const t = new Date(today);
  return Math.max(0, t.getUTCFullYear() * 12 + t.getUTCMonth() - (a.getUTCFullYear() * 12 + a.getUTCMonth()));
}

/** The deterministic order history (orders released up to today; rebuilt when the day changes). */
function history(): History {
  const today = todayMs();
  const key = String(today);
  if (cache && cache.key === key) return cache;
  const orders: Order[] = [];
  // Release days walk from a fixed anchor so an order keeps its dates from one day to the next
  const epochDay = Math.floor(today / DAY);
  const firstDay = epochDay - HISTORY_DAYS;
  const anchorDay = Math.floor(Date.UTC(2020, 0, 1) / DAY);
  for (const line of LINES) {
    const products = PRODUCTS.filter((p) => p.lines.includes(line.name));
    let day = anchorDay + line.idx;
    while (day <= epochDay) {
      const seed = day * 10 + line.idx;
      if (day < firstDay) {
        day += rndInt(seed, 10, 2, 4);
        continue;
      }
      const product = pickOf(products, seed, 1);
      const planned = Math.round(rndInt(seed, 2, product.min, product.max) / 10) * 10;
      const release = day * DAY;
      const queueDays = rndInt(seed, 3, 0, 3);
      const procDays = rndInt(seed, 4, 3, 10);
      const ago = monthsBack(release, today);
      const pDelay = clamp(0.1 + ago * 0.006, 0, 0.3);
      const holdR = rnd(seed, 5);
      const hold: Hold = holdR < 0.035 ? 'quality' : holdR < 0.07 ? 'material' : '';
      const late = rnd(seed, 6) < pDelay || hold !== '';
      const factor = late ? 1.25 + rnd(seed, 7) * 0.6 : 0.85 + rnd(seed, 7) * 0.25;
      const start = release + queueDays * DAY;
      const finish = start + Math.max(1, Math.ceil(procDays * factor)) * DAY;
      const due = release + (2 + procDays + rndInt(seed, 8, 1, 3)) * DAY;
      orders.push({
        id: '',
        orderNo: '',
        product,
        line,
        planned,
        release,
        start,
        finish,
        due,
        hold,
        priority: due - release <= 7 * DAY ? 'High' : pickOf(['High', 'Medium', 'Medium', 'Low'], seed, 9),
        seed
      });
      day += rndInt(seed, 10, 2, 4);
    }
  }
  orders.sort((a, b) => a.release - b.release || a.line.idx - b.line.idx);
  const perYear = new Map<number, number>();
  for (const o of orders) {
    const year = new Date(o.release).getUTCFullYear();
    const n = (perYear.get(year) ?? 0) + 1;
    perYear.set(year, n);
    o.orderNo = `PO-${year}-${String(n).padStart(4, '0')}`;
    o.id = `po-${year}-${n}`;
  }
  cache = { key, today, orders };
  return cache;
}

// ----- Order state at a moment -----

interface OrderState {
  order: Order;
  status: string;
  stage: string;
  stageIdx: number;
  progress: number;
  completed: number;
  wip: number;
  wipValue: number;
  schedule: string;
  workCenter: string;
}

/** Order as of `at` (exclusive end of a day); null before it was released. */
function stateAt(o: Order, at: number): OrderState | null {
  if (at <= o.release) return null;
  const wcs = o.line.workCenters;
  const lastDay = at - DAY;
  if (at > o.finish) {
    return {
      order: o, status: 'Completed', stage: STAGES[3], stageIdx: 3, progress: 100, completed: o.planned, wip: 0, wipValue: 0,
      schedule: o.finish <= o.due ? 'Completed On Time' : 'Completed Late', workCenter: wcs[wcs.length - 1]
    };
  }
  const started = at > o.start;
  const progress = started ? clamp((at - o.start) / (o.finish - o.start), 0, 0.98) : 0;
  const stageIdx = !started || progress < 0.15 ? 0 : progress < 0.7 ? 1 : progress < 0.9 ? 2 : 3;
  let status = started ? 'In Progress' : 'Not Started';
  if (o.hold === 'quality' && stageIdx === 2) status = 'On Hold';
  if (o.hold === 'material' && started && stageIdx === 0) status = 'On Hold';
  const completed = Math.round((o.planned * progress) / 10) * 10;
  const wip = o.planned - completed;
  const schedule = lastDay > o.due ? 'Delayed' : o.finish > o.due ? 'At Risk' : o.finish < o.due - 3 * DAY ? 'Ahead of Schedule' : 'On Track';
  return {
    order: o,
    status,
    stage: STAGES[stageIdx],
    stageIdx,
    progress: round1(progress * 100),
    completed,
    wip,
    wipValue: Math.round(wip * o.product.cost * STAGE_VALUE[stageIdx]),
    schedule,
    workCenter: wcs[Math.min(wcs.length - 1, Math.floor(progress * wcs.length))]
  };
}

function orderDto(s: OrderState): PaOrderDto {
  const o = s.order;
  const wcIdx = o.line.workCenters.indexOf(s.workCenter);
  return {
    id: o.id,
    orderNo: o.orderNo,
    product: o.product.name,
    plant: o.line.plant.name,
    line: o.line.name,
    workCenter: s.workCenter,
    assetId: o.line.assets.length ? o.line.assets[(o.line.idx + Math.max(0, wcIdx)) % o.line.assets.length] : null,
    plannedQty: o.planned,
    completedQty: s.completed,
    wipQty: s.wip,
    unit: UNIT,
    progress: s.progress,
    dueDate: new Date(o.due).toISOString(),
    status: s.status,
    stage: s.stage,
    schedule: s.schedule,
    wipValue: s.wipValue,
    priority: s.schedule === 'Delayed' && o.priority !== 'Low' ? 'Urgent' : o.priority
  };
}

// ----- Scope -----

interface Scope {
  lines: Line[];
  /** Work center filter ('' = all) */
  workCenter: string;
  orders: Order[];
}

function scopeOf(query: AnalyticsQuery): Scope {
  const org = queryText(query, 'organization');
  const plant = queryText(query, 'plant') || queryText(query, 'location');
  const line = queryText(query, 'productionLine');
  const workCenter = queryText(query, 'workCenter');
  const product = queryText(query, 'product');
  const prod = PRODUCTS.find((p) => p.name === product);
  const lines = LINES.filter(
    (l) =>
      inSiteScope(query, l.plant.name) &&
      (!org || l.plant.org === org) &&
      (!plant || l.plant.name === plant) &&
      (!line || l.name === line) &&
      (!workCenter || l.workCenters.includes(workCenter)) &&
      (!product || (prod ? prod.lines.includes(l.name) : false))
  );
  const names = new Set(lines.map((l) => l.name));
  const orders = history().orders.filter((o) => names.has(o.line.name) && (!product || o.product.name === product));
  return { lines, workCenter, orders };
}

const inRange = (ms: number, from: number, end: number) => ms >= from && ms < end;

function activeAt(s: Scope, at: number): OrderState[] {
  const out: OrderState[] = [];
  for (const o of s.orders) {
    if (o.release >= at || o.finish < at) continue;
    const st = stateAt(o, at);
    if (st && st.status !== 'Completed' && (!s.workCenter || st.workCenter === s.workCenter)) out.push(st);
  }
  return out.sort((a, b) => a.order.due - b.order.due || a.order.orderNo.localeCompare(b.order.orderNo));
}

// ----- Line figures (monthly, deterministic) -----

interface LineMonth {
  utilization: number;
  availability: number;
  performance: number;
  quality: number;
  downtime: number[];
}

function lineMonth(l: Line, m: DemoMonth, today: number): LineMonth {
  const ago = Math.max(0, new Date(today).getUTCFullYear() * 12 + new Date(today).getUTCMonth() - m.index);
  const k = m.index * 10 + l.idx;
  const utilization = clamp(l.baseUtil - ago * 0.25 + (rnd(k, 41) - 0.5) * 6, 45, 98);
  const availability = clamp(84 + (utilization - 70) * 0.3 - ago * 0.15 + (rnd(k, 42) - 0.5) * 4, 70, 98);
  const performance = clamp(83 + (l.baseUtil - 80) * 0.25 - ago * 0.12 + (rnd(k, 43) - 0.5) * 5, 68, 97);
  const quality = clamp(97.4 - ago * 0.04 + (rnd(k, 44) - 0.5) * 2, 92, 99.6);
  const lineFactor = 0.7 + (100 - l.baseUtil) / 40;
  const downtime = CAUSE_HOURS.map((h, c) => h * lineFactor * (0.7 + rnd(k * 7 + c, 45) * 0.6) * (1 + ago * 0.01));
  return { utilization, availability, performance, quality, downtime };
}

interface MonthSlice {
  month: DemoMonth;
  from: number;
  end: number;
  /** Share of the month inside the period */
  share: number;
}

function slices(months: DemoMonth[], from: number, end: number): MonthSlice[] {
  return months.map((m) => {
    const ms = Date.UTC(m.year, m.month, 1);
    const me = Date.UTC(m.year, m.month + 1, 1);
    const a = Math.max(from, ms);
    const b = Math.min(end, me);
    return { month: m, from: a, end: b, share: Math.max(0, b - a) / (me - ms) };
  });
}

interface PeriodFigures {
  output: number;
  onTime: number | null;
  wipValue: number;
  utilization: number | null;
  oee: number | null;
  perLine: { line: Line; utilization: number }[];
  monthly: { utilization: number; availability: number; performance: number; quality: number; oee: number; downtime: number[] }[];
}

function weighted(lines: Line[], value: (l: Line) => number): number {
  const w = lines.reduce((n, l) => n + l.workCenters.length, 0);
  return w ? lines.reduce((n, l) => n + value(l) * l.workCenters.length, 0) / w : 0;
}

function figures(s: Scope, months: DemoMonth[], from: number, end: number, at: number, today: number): PeriodFigures {
  const done = s.orders.filter((o) => inRange(o.finish, from, end) && o.finish < at);
  const sl = slices(months, from, end);
  const byLine = new Map<number, LineMonth[]>(s.lines.map((l) => [l.idx, sl.map((x) => lineMonth(l, x.month, today))]));
  const monthly = sl.map((x, i) => {
    if (!s.lines.length) return { utilization: 0, availability: 0, performance: 0, quality: 0, oee: 0, downtime: CAUSES.map(() => 0) };
    const lm = (l: Line) => (byLine.get(l.idx) ?? [])[i];
    const availability = weighted(s.lines, (l) => lm(l).availability);
    const performance = weighted(s.lines, (l) => lm(l).performance);
    const quality = weighted(s.lines, (l) => lm(l).quality);
    return {
      utilization: weighted(s.lines, (l) => lm(l).utilization),
      availability,
      performance,
      quality,
      oee: (availability * performance * quality) / 10_000,
      downtime: CAUSES.map((_c, c) => s.lines.reduce((n, l) => n + lm(l).downtime[c] * x.share, 0))
    };
  });
  const shares = sl.map((x) => x.share);
  const totalShare = shares.reduce((a, b) => a + b, 0) || 1;
  const avg = (v: number[]) => v.reduce((n, x, i) => n + x * shares[i], 0) / totalShare;
  const perLine = s.lines.map((l) => ({ line: l, utilization: round1(avg((byLine.get(l.idx) ?? []).map((x) => x.utilization))) }));
  return {
    output: done.reduce((n, o) => n + o.planned, 0),
    onTime: done.length ? round1((done.filter((o) => o.finish <= o.due).length / done.length) * 100) : null,
    wipValue: activeAt(s, at).reduce((n, st) => n + st.wipValue, 0),
    utilization: s.lines.length ? round1(weighted(s.lines, (l) => perLine.find((p) => p.line === l)?.utilization ?? 0)) : null,
    oee: s.lines.length ? round1(avg(monthly.map((x) => x.oee))) : null,
    perLine,
    monthly
  };
}

function breakdown(entries: [string, number][]): CountBreakdownDto {
  const total = entries.reduce((n, [, c]) => n + c, 0);
  return { total, items: entries.map(([label, c]) => ({ label, count: c, percentage: total ? round1((c / total) * 100) : 0 })) };
}

function positiveInt(v: unknown, fallback: number): number {
  const n = Number(v);
  return Number.isFinite(n) && n > 0 ? Math.floor(n) : fallback;
}

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;

function insightOrders(list: OrderState[]): PaInsightDto['orders'] {
  return list.slice(0, 20).map((s) => ({
    id: s.order.id,
    orderNo: s.order.orderNo,
    product: s.order.product.name,
    line: s.order.line.name,
    dueDate: new Date(s.order.due).toISOString(),
    progress: s.progress,
    schedule: s.schedule
  }));
}

function insights(f: PeriodFigures, active: OrderState[], target: number, downtimeByCause: number[]): PaInsightDto[] {
  const out: PaInsightDto[] = [];
  const below = f.perLine.filter((p) => p.utilization < target).sort((a, b) => a.utilization - b.utilization);
  if (below.length) {
    const worst = below[0];
    const lines = below.map((b) => b.line.name);
    out.push({
      key: 'line_utilization',
      severity: worst.utilization < target - AT_RISK_GAP ? 'critical' : 'warning',
      title: `${worst.line.name} below utilization target`,
      message: `${worst.line.name} (${worst.line.plant.name}) is running at ${Math.round(worst.utilization)}% utilization, ` +
        `${Math.round(target - worst.utilization)} points below the ${target}% target` +
        (below.length > 1 ? `; ${plural(below.length - 1, 'other line')} ${below.length === 2 ? 'is' : 'are'} also below target.` : '.'),
      count: below.length,
      value: worst.utilization,
      orders: insightOrders(active.filter((s) => lines.includes(s.order.line.name))),
      lines,
      actions: ['open_work_center', 'view_orders'],
      query: below.length === 1 ? `productionLine=${encodeURIComponent(worst.line.name)}` : ''
    });
  }

  const risk = active.filter((s) => s.schedule === 'At Risk' || s.schedule === 'Delayed');
  if (risk.length) {
    const delayed = risk.filter((s) => s.schedule === 'Delayed').length;
    out.push({
      key: 'orders_at_risk',
      severity: delayed ? 'critical' : 'warning',
      title: `${plural(risk.length, 'order')} at risk of missing due date`,
      message: `${plural(risk.length, 'active order')} will finish after the due date` +
        (delayed ? `; ${delayed} ${delayed === 1 ? 'is' : 'are'} already past due.` : '.') +
        ` WIP tied up: INR ${Math.round(risk.reduce((n, s) => n + s.wipValue, 0)).toLocaleString('en-US')}.`,
      count: risk.length,
      value: risk.reduce((n, s) => n + s.wipValue, 0),
      orders: insightOrders(risk),
      lines: [...new Set(risk.map((s) => s.order.line.name))],
      actions: ['view_orders', 'create_action_plan'],
      query: 'schedule=At%20Risk%2CDelayed'
    });
  }

  const quality = active.filter((s) => s.status === 'On Hold' && s.stage === 'Quality Inspection');
  if (quality.length) {
    out.push({
      key: 'quality_hold',
      severity: 'warning',
      title: `${plural(quality.length, 'order')} on quality hold`,
      message: `${plural(quality.length, 'order')} ${quality.length === 1 ? 'is' : 'are'} held at quality inspection with ` +
        `${quality.reduce((n, s) => n + s.wip, 0).toLocaleString('en-US')} ${UNIT} waiting for release.`,
      count: quality.length,
      value: quality.reduce((n, s) => n + s.wipValue, 0),
      orders: insightOrders(quality),
      lines: [...new Set(quality.map((s) => s.order.line.name))],
      actions: ['view_orders', 'create_action_plan'],
      query: 'status=On%20Hold&stage=Quality%20Inspection'
    });
  }

  const material = active.filter((s) => s.status === 'On Hold' && s.stage === 'Raw Material');
  if (material.length) {
    const hours = round1(downtimeByCause[CAUSES.indexOf('Material Shortage')] ?? 0);
    out.push({
      key: 'material_shortage',
      severity: 'warning',
      title: `Material shortage holding ${plural(material.length, 'order')}`,
      message: `${plural(material.length, 'order')} ${material.length === 1 ? 'is' : 'are'} waiting for material; ` +
        `material shortages caused ${hours.toLocaleString('en-US')} h of downtime this period.`,
      count: material.length,
      value: hours,
      orders: insightOrders(material),
      lines: [...new Set(material.map((s) => s.order.line.name))],
      actions: ['open_work_center', 'view_orders'],
      query: 'status=On%20Hold&stage=Raw%20Material&cause=Material%20Shortage'
    });
  }
  return out;
}

function periodBounds(query: AnalyticsQuery, today: number) {
  const p = resolvePeriod(query);
  const now = today + DAY;
  const from = p.from.getTime();
  const end = p.to.getTime() + DAY;
  const prevFrom = p.previous.from.getTime();
  return { p, now, from, end, at: Math.min(end, now), prevFrom, prevEnd: from, prevAt: Math.min(from, now) };
}

function overview(query: AnalyticsQuery): PaOverviewDto {
  const h = history();
  const today = h.today;
  const b = periodBounds(query, today);
  const p = b.p;
  const s = scopeOf(query);
  const target = positiveInt(query['utilizationTarget'], UTILIZATION_TARGET);
  const cur = figures(s, p.months, b.from, b.end, b.at, today);
  const prev = figures(s, p.previous.months, b.prevFrom, b.prevEnd, b.prevAt, today);
  const active = activeAt(s, b.at);
  const sl = slices(p.months, b.from, b.end);

  // Output trend
  const outputTarget = Math.round(s.lines.reduce((n, l) => n + l.monthlyTarget, 0) * sl.reduce((n, x) => n + x.share, 0));
  const outputTrend: SeriesDto = monthlySeries(p.months, [
    { name: 'Actual', value: (_m, i) => s.orders.filter((o) => inRange(o.finish, sl[i].from, sl[i].end) && o.finish < b.at).reduce((n, o) => n + o.planned, 0) },
    { name: 'Planned', value: (_m, i) => s.orders.filter((o) => inRange(o.due, sl[i].from, sl[i].end)).reduce((n, o) => n + o.planned, 0) },
    { name: 'Target', value: (_m, i) => Math.round(s.lines.reduce((n, l) => n + l.monthlyTarget, 0) * sl[i].share) }
  ]);

  // WIP by stage: now, and at the end of each month of the period
  const stageValues = (list: OrderState[]) => STAGES.map((_st, i) => list.filter((x) => x.stageIdx === i).reduce((n, x) => n + x.wipValue, 0));
  const currentStages = stageValues(active);
  const currentValue = currentStages.reduce((a, v) => a + v, 0);
  const monthEnds = sl.map((x) => stageValues(activeAt(s, Math.min(x.end, b.at))));
  const wipTrend: SeriesDto = monthlySeries(p.months, STAGES.map((st, si) => ({ name: st, value: (_m: DemoMonth, i: number) => monthEnds[i][si] })));

  // Work order status: every order open at some point in the period, as of its end
  const touched = s.orders
    .filter((o) => o.release < b.end && o.finish >= b.from)
    .map((o) => stateAt(o, b.at))
    .filter((x): x is OrderState => x !== null && (!s.workCenter || x.status === 'Completed' || x.workCenter === s.workCenter));
  const workOrderStatus = breakdown(ORDER_STATUSES.map((st): [string, number] => [st, touched.filter((x) => x.status === st).length]));

  // Downtime
  const downtimeTotals = CAUSES.map((_c, c) => cur.monthly.reduce((n, m) => n + m.downtime[c], 0));
  const totalHours = round1(downtimeTotals.reduce((a, v) => a + v, 0));
  const downtimeByCause = {
    totalHours,
    causes: CAUSES.map((cause, c) => ({ cause, hours: round1(downtimeTotals[c]), percentage: totalHours ? round1((downtimeTotals[c] / totalHours) * 100) : 0 }))
      .sort((a, b2) => b2.hours - a.hours),
    trend: monthlySeries(p.months, CAUSES.map((cause, c) => ({ name: cause, value: (_m: DemoMonth, i: number) => round1(cur.monthly[i].downtime[c]) })))
  };

  const efficiencyTrend: SeriesDto = monthlySeries(p.months, [
    { name: 'OEE', value: (_m, i) => (s.lines.length ? round1(cur.monthly[i].oee) : null) },
    { name: 'Availability', value: (_m, i) => (s.lines.length ? round1(cur.monthly[i].availability) : null) },
    { name: 'Performance', value: (_m, i) => (s.lines.length ? round1(cur.monthly[i].performance) : null) },
    { name: 'Quality', value: (_m, i) => (s.lines.length ? round1(cur.monthly[i].quality) : null) }
  ]);

  // Bottlenecks
  const atMonth = p.months.length ? p.months[p.months.length - 1].index : 0;
  const bottlenecks = s.lines
    .flatMap((l) =>
      l.workCenters
        .filter((wc) => !s.workCenter || wc === s.workCenter)
        .map((wc, wi) => {
          const here = active.filter((x) => x.workCenter === wc && x.order.line === l);
          const k = l.idx * 10 + l.workCenters.indexOf(wc);
          const queue = here.filter((x) => x.status !== 'In Progress').length + rndInt(k, atMonth, 0, 4);
          const inProgress = here.filter((x) => x.status === 'In Progress').length;
          const lineUtil = cur.perLine.find((x) => x.line === l)?.utilization ?? l.baseUtil;
          const utilization = round1(clamp(lineUtil + (rnd(k, 51) - 0.4) * 16 + (wi === 1 ? 4 : 0), 40, 99.5));
          const risk = utilization >= 92 || queue >= 7 ? 'High' : utilization >= 85 || queue >= 4 ? 'Medium' : 'Low';
          return { workCenter: wc, line: l.name, queue, inProgress, avgWaitDays: round1(0.2 + queue * 0.18 + rnd(k, 52 + atMonth) * 0.4), utilization, risk };
        })
    )
    .sort((a, b2) => riskRank(b2.risk) - riskRank(a.risk) || b2.queue - a.queue || b2.utilization - a.utilization)
    .slice(0, positiveInt(query['bottleneckLimit'], 10));

  const ordersSize = positiveInt(query['ordersSize'], 50);
  const ordersPage = positiveInt(query['ordersPage'], 1);
  return {
    generatedAt: new Date().toISOString(),
    filters: { utilizationTarget: target, outputTarget: s.lines.length ? outputTarget : null, atRiskGap: AT_RISK_GAP },
    period: p.period,
    summary: {
      productionOutput: kpi(cur.output, prev.output),
      outputUnit: UNIT,
      wipValue: kpi(cur.wipValue, prev.wipValue, 'currency'),
      onTimeCompletion: kpi(cur.onTime, prev.onTime, 'percent', 'points'),
      equipmentUtilization: kpi(cur.utilization, prev.utilization, 'percent', 'points'),
      oee: kpi(cur.oee, prev.oee, 'percent', 'points')
    },
    outputTrend,
    wipByStage: {
      currentValue,
      current: STAGES.map((label, i) => ({ label, value: currentStages[i], percentage: currentValue ? round1((currentStages[i] / currentValue) * 100) : 0 })),
      trend: wipTrend
    },
    workOrderStatus,
    utilizationByLine: cur.perLine.map((x) => ({
      line: x.line.name,
      workCenters: s.workCenter ? 1 : x.line.workCenters.length,
      utilization: x.utilization,
      target,
      meetsTarget: x.utilization >= target
    })),
    insights: insights(cur, active, target, downtimeTotals),
    downtimeByCause,
    efficiencyTrend,
    activeOrders: active.slice((ordersPage - 1) * ordersSize, ordersPage * ordersSize).map(orderDto),
    activeOrdersTotal: active.length,
    bottlenecks
  };
}

function riskRank(r: string): number {
  return r === 'High' ? 3 : r === 'Medium' ? 2 : 1;
}

function listParam(query: AnalyticsQuery, key: string): string[] {
  const v = query[key];
  return typeof v === 'string' && v.trim() ? v.split(',').map((x) => x.trim()).filter(Boolean) : [];
}

/** GET api/production-analytics/orders: active orders at the end of the period (plus completed ones when asked for). */
function orders(query: AnalyticsQuery): { items: PaOrderDto[]; totalCount: number; page: number; pageSize: number } {
  const h = history();
  const b = periodBounds(query, h.today);
  const s = scopeOf(query);
  const statuses = listParam(query, 'status');
  const schedules = listParam(query, 'schedule');
  const stages = listParam(query, 'stage');
  const priorities = listParam(query, 'priority');
  let list = activeAt(s, b.at);
  if (statuses.includes('Completed')) {
    const done = s.orders
      .filter((o) => inRange(o.finish, b.from, b.end) && o.finish < b.at)
      .map((o) => stateAt(o, b.at))
      .filter((x): x is OrderState => x !== null);
    list = [...list, ...done];
  }
  const search = queryText(query, 'search').toLowerCase();
  const items = list
    .filter(
      (x) =>
        (!statuses.length || statuses.includes(x.status)) &&
        (!schedules.length || schedules.includes(x.schedule)) &&
        (!stages.length || stages.includes(x.stage)) &&
        (!search || `${x.order.orderNo} ${x.order.product.name}`.toLowerCase().includes(search))
    )
    .map(orderDto)
    .filter((o) => !priorities.length || priorities.includes(o.priority ?? ''));
  return paged(items, query, 50);
}

function filters(): PaFiltersDto {
  return {
    organizations: options([...new Set(LINES.map((l) => l.plant.org))]),
    plants: [...new Set(LINES.map((l) => l.plant.name))],
    productionLines: LINES.map((l) => l.name),
    workCenters: LINES.flatMap((l) => l.workCenters),
    products: PRODUCTS.map((p) => p.name)
  };
}

export const PRODUCTION_ANALYTICS_STATIC: AnalyticsStaticSource = {
  filters,
  overview,
  get: (path: string, query: AnalyticsQuery): unknown => {
    switch (path) {
      case 'filters':
        return filters();
      case 'overview':
        return overview(query);
      case 'orders':
        return orders(query);
      default:
        return undefined;
    }
  }
};
