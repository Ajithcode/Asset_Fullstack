/**
 * STATIC DEMO: data behind the module tabs of the widgets page (/dashboard/widgets) and the main dashboard's
 * tracking widgets, shaped like the Tracking, Maintenance, Report Analytics, Dashboard and Inspection API responses.
 * Work orders, PM schedules and inspections are the Maintenance and Inspection modules' own seed data, and the
 * zones / real-time positions come from the dashboard's demo register, so every screen of the demo agrees.
 */
import { PREVENTIVE_SEED, WORK_ORDER_SEED } from '../../../../../maintenance/src/app/shared/maintenance-seed.data';
// Inspection stays on Asset_Fullstack's own inspection remote in this repo (no seed data file): the sample list is empty here.
// eslint-disable-next-line @typescript-eslint/no-explicit-any
const INSPECTIONS: any[] = [];
import { DEMO_ALERTS, DEMO_ASSETS, DEMO_SITES, DemoAsset, demoLastSeenIso, locationPath, networkOf, siteOf } from './dashboard.data';
import { SAMPLE_PEOPLE, SAMPLE_ASSETS, mockOnly } from 'shared-ui';
import type { ReportKpi } from './dashboard';
import type {
  AnalyticsSection,
  CountBreakdown,
  GeofenceAlertsSummary,
  InspectionRecord,
  MaintenanceWorkOrder,
  MobileCostSummary,
  MobileMyTasks,
  PerformanceSeries,
  PreventiveCompliance,
  PreventiveSchedule,
  ProductionInsight,
  ProductionOrder,
  ProductionOrders,
  ProductionSummary,
  RealTimeOverview,
  TechnicianPerformance,
} from './module-widgets';

const NOW = new Date();
const DAY = 86_400_000;
const pad = (n: number) => String(n).padStart(2, '0');
const isoDay = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const round1 = (v: number) => Math.round(v * 10) / 10;
const pct = (n: number, total: number) => (total ? round1((n / total) * 100) : 0);
const YEAR_START = `${NOW.getFullYear()}-01-01`;
const TODAY = isoDay(NOW);
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** 'YYYY-MM-DD' `offset` days from today. */
const on = (offset: number) => isoDay(new Date(NOW.getTime() + offset * DAY));

function section<T>(data: T, preset = 'This Year', from = YEAR_START): AnalyticsSection<T> {
  return { generatedAt: NOW.toISOString(), period: { preset, from, to: TODAY }, data };
}

function kpi(value: number, previousValue: number, format: string, comparisonLabel: string): ReportKpi {
  const change = previousValue ? round1(((value - previousValue) / previousValue) * 100) : null;
  return { value, format, previousValue, change, changeUnit: 'percent', trend: change === null ? 'flat' : change > 0 ? 'up' : change < 0 ? 'down' : 'flat', comparisonLabel };
}

// ===== Tracking: zones and real-time positions =====

/** Zones with tracked assets, plus each site's perimeter geofence. */
export function demoGeofenceSummary(): GeofenceAlertsSummary {
  const tracked = DEMO_ASSETS.filter((a) => !!a.device);
  const openAlerts = (list: DemoAsset[]) => {
    const tags = new Set(list.map((a) => a.tag));
    return DEMO_ALERTS.filter((x) => tags.has(x.tag) && x.status !== 'Resolved').length;
  };
  const inside = (list: DemoAsset[]) => list.filter((a) => networkOf(a) !== 'Offline').length;
  const perimeters = DEMO_SITES.map((s) => {
    const list = tracked.filter((a) => a.siteId === s.id);
    return { id: `gf-${s.code.toLowerCase()}`, kind: 'Geofence', name: `${s.name} Perimeter`, siteName: s.name, status: 'Active', insideNow: inside(list), activeAlerts: openAlerts(list) };
  });
  const zoneKeys = [...new Set(tracked.map((a) => `${a.siteId}|${a.zone}`))];
  const zones = zoneKeys.map((key, i) => {
    const [siteId, zone] = key.split('|');
    const list = tracked.filter((a) => a.siteId === siteId && a.zone === zone);
    const site = DEMO_SITES.find((s) => s.id === siteId)!;
    return { id: `zone-${pad(i + 1)}`, kind: 'Zone', name: `${zone} (${site.code})`, siteName: site.name, status: 'Active', insideNow: inside(list), activeAlerts: openAlerts(list) };
  });
  return { generatedAt: NOW.toISOString(), targets: [...perimeters, ...zones] };
}

/** Tracked assets with their freshness, movement and last known zone. */
export function demoRealTimeOverview(): RealTimeOverview {
  const assets = DEMO_ASSETS.filter((a) => !!a.device).map((a) => {
    const n = networkOf(a);
    const seen = demoLastSeenIso(a);
    const mobile = a.category === 'Material Handling' || a.type === 'Laptop';
    return {
      assetId: a.registrationId,
      assetTag: a.tag,
      name: a.name,
      assetType: a.type,
      freshness: n === 'Online' ? 'Live' : n === 'Idle' ? 'Stale' : n === 'Offline' ? 'Offline' : 'Unknown',
      movement: n === 'Offline' ? 'Unknown' : mobile && n === 'Online' ? 'Moving' : 'Stationary',
      location: { zoneName: a.zone, floorName: a.floor, buildingName: a.building, siteName: siteOf(a).name, locationPath: locationPath(a), at: seen },
      lastValidLocationAt: seen,
      lastZoneChangeAt: mobile && seen ? new Date(Date.parse(seen) - 35 * 60_000).toISOString() : null,
    };
  });
  return { generatedAt: NOW.toISOString(), assets };
}

// ===== Maintenance: work orders, PM schedules, compliance, technicians, cost =====

export function demoWorkOrders(): MaintenanceWorkOrder[] {
  return mockOnly(() => WORK_ORDER_SEED, []).map((w) => ({
    id: w.id,
    workOrderId: w.workOrderId,
    assetId: w.assetId,
    assetName: w.assetName,
    workType: w.workType,
    title: w.title,
    priority: w.priority,
    assignedTechnician: w.assignedTechnician,
    dueDate: w.dueDate,
    actualEndDate: w.actualEndDate,
    createdAt: w.createdAt ?? null,
    totalCost: w.totalCost,
    status: w.status ?? 'Open',
    isDeleted: !!w.isDeleted,
  }));
}

export function demoPreventiveSchedules(): PreventiveSchedule[] {
  return mockOnly(() => PREVENTIVE_SEED, []).map((p) => ({
    id: p.id,
    pmScheduleId: p.pmScheduleId,
    scheduleName: p.scheduleName ?? p.pmScheduleId,
    assetId: p.assetId,
    assetName: p.assetName,
    nextDueDate: p.nextDueDate,
    priority: p.priority,
    status: p.status ?? 'Active',
    isDeleted: !!p.isDeleted,
  }));
}

const thisYear = (iso: string | null | undefined) => !!iso && iso.slice(0, 10) >= YEAR_START;

/** Preventive work orders due so far this year that were completed. */
export function demoPreventiveCompliance(): AnalyticsSection<PreventiveCompliance> {
  const due = mockOnly(() => WORK_ORDER_SEED, []).filter((w) => w.workType === 'Preventive' && thisYear(w.dueDate) && (w.dueDate ?? '') <= TODAY && w.status !== 'Cancelled');
  const completed = due.filter((w) => w.status === 'Completed').length;
  const value = due.length ? round1((completed / due.length) * 100) : null;
  return section({ value, target: 90, meetsTarget: value === null ? null : value >= 90, completed, due: due.length });
}

/** Work orders assigned and completed per technician this year. */
export function demoTechnicianPerformance(): AnalyticsSection<TechnicianPerformance[]> {
  const list = mockOnly(() => WORK_ORDER_SEED, []).filter((w) => !!w.assignedTechnician && thisYear(w.createdAt ?? w.dueDate) && w.status !== 'Cancelled');
  const names = [...new Set(list.map((w) => w.assignedTechnician!))];
  const rows = names
    .map((technician) => {
      const mine = list.filter((w) => w.assignedTechnician === technician);
      return { technician, assigned: mine.length, completed: mine.filter((w) => w.status === 'Completed').length };
    })
    .sort((a, b) => b.assigned - a.assigned || a.technician.localeCompare(b.technician));
  return section(rows);
}

/** Year-to-date maintenance cost (completed work orders) with the monthly trend. */
export function demoCostSummary(): MobileCostSummary {
  const year = NOW.getFullYear();
  const done = mockOnly(() => WORK_ORDER_SEED, []).filter((w) => w.status === 'Completed' && thisYear(w.actualEndDate));
  const monthlyTrend = MONTHS.slice(0, NOW.getMonth() + 1).map((label, m) => {
    const month = `${year}-${pad(m + 1)}`;
    const total = Math.round(done.filter((w) => w.actualEndDate!.slice(0, 7) === month).reduce((s, w) => s + w.totalCost, 0));
    return { month, label, total };
  });
  const totalCost = monthlyTrend.reduce((s, m) => s + m.total, 0);
  // same period last year (before the demo's work order history)
  const previousPeriodCost = Math.round(totalCost * 1.118);
  return {
    currency: 'INR',
    period: { label: `Jan - ${MONTHS[NOW.getMonth()]} ${year}` },
    totalCost,
    previousPeriodCost,
    changePercent: previousPeriodCost ? round1(((totalCost - previousPeriodCost) / previousPeriodCost) * 100) : null,
    monthlyTrend,
  };
}

// ===== Report Analytics: production (WIP jobs) =====

type OrderSeed = [no: number, product: string, workCenter: string, assetId: string, progress: number, due: number, status: string, schedule: string];

/** Work-centre assets of the sample plant (Riverside Plant) the production jobs run on. */
const PLANT = SAMPLE_ASSETS.filter((x) => x.siteId === 'site-01' && x.status === 'Active').map((x) => x.tag);
const plantAsset = (i: number) => PLANT[i % (PLANT.length || 1)] ?? '';

const ORDER_SEEDS: OrderSeed[] = [
  [148, 'Control Panel CP-200', 'Assembly Line A', '#1', 64, 2, 'In Progress', 'On Track'],
  [149, 'Pump Skid PS-75', 'Fabrication Bay 2', '#4', 41, -1, 'In Progress', 'Delayed'],
  [150, 'Switchgear Enclosure SE-40', 'Fabrication Bay 1', '#7', 78, 1, 'In Progress', 'On Track'],
  [151, 'Cable Harness CH-12', 'Wiring Station 3', '#10', 35, 3, 'In Progress', 'At Risk'],
  [152, 'Valve Assembly VA-8', 'Assembly Line B', '#13', 52, 4, 'In Progress', 'On Track'],
  [153, 'Chiller Coil CC-3', 'Brazing Cell 1', '#16', 22, -2, 'In Progress', 'Delayed'],
  [154, 'Control Panel CP-200', 'Testing Bay', '#19', 88, 0, 'In Progress', 'On Track'],
  [155, 'Distribution Board DB-24', 'Assembly Line A', '#1', 12, 6, 'In Progress', 'On Track'],
  [156, 'Pump Skid PS-75', 'Paint Shop', '#22', 0, 5, 'On Hold', 'At Risk'],
  [157, 'Cable Harness CH-12', 'Wiring Station 1', '#25', 18, -3, 'On Hold', 'Delayed'],
  [158, 'Switchgear Enclosure SE-40', 'Fabrication Bay 1', '#7', 0, 8, 'Not Started', 'On Track'],
  [159, 'Valve Assembly VA-8', 'Assembly Line B', '#13', 0, 9, 'Not Started', 'On Track'],
  [160, 'Distribution Board DB-24', 'Assembly Line A', '#1', 0, 11, 'Not Started', 'On Track'],
  [161, 'Chiller Coil CC-3', 'Brazing Cell 1', '#16', 0, 12, 'Not Started', 'On Track'],
  [138, 'Control Panel CP-200', 'Assembly Line A', '#1', 100, -4, 'Completed', 'On Track'],
  [139, 'Pump Skid PS-75', 'Fabrication Bay 2', '#4', 100, -6, 'Completed', 'On Track'],
  [140, 'Cable Harness CH-12', 'Wiring Station 3', '#10', 100, -3, 'Completed', 'On Track'],
  [141, 'Switchgear Enclosure SE-40', 'Fabrication Bay 1', '#7', 100, -2, 'Completed', 'On Track'],
  [142, 'Valve Assembly VA-8', 'Assembly Line B', '#13', 100, -1, 'Completed', 'On Track'],
  [143, 'Distribution Board DB-24', 'Testing Bay', '#19', 100, 0, 'Completed', 'On Track'],
  [144, 'Chiller Coil CC-3', 'Brazing Cell 1', '#16', 100, -9, 'Completed', 'On Track'],
  [145, 'Control Panel CP-200', 'Testing Bay', '#19', 100, 0, 'Completed', 'On Track'],
  [146, 'Pump Skid PS-75', 'Paint Shop', '#22', 100, -5, 'Completed', 'On Track'],
  [147, 'Cable Harness CH-12', 'Wiring Station 1', '#25', 100, -8, 'Completed', 'On Track'],
  [137, 'Valve Assembly VA-8', 'Assembly Line B', '#13', 30, -12, 'Cancelled', 'On Track'],
];

export const PRODUCTION_ORDERS: ProductionOrder[] = mockOnly(() => ORDER_SEEDS.map(([no, product, workCenter, assetRef, progress, due, status, schedule]) => ({
  id: `po-${no}`,
  orderNo: `JO-${NOW.getFullYear()}-${String(no).padStart(4, '0')}`,
  product,
  workCenter,
  assetId: plantAsset(Number(assetRef.slice(1))),
  progress,
  dueDate: on(due),
  status,
  schedule,
})), []);

const STATUS_ORDER = ['Not Started', 'In Progress', 'On Hold', 'Completed', 'Cancelled'];

export function demoProductionStatus(): AnalyticsSection<CountBreakdown> {
  const total = PRODUCTION_ORDERS.length;
  const items = STATUS_ORDER.map((label) => {
    const count = PRODUCTION_ORDERS.filter((o) => o.status === label).length;
    return { label, count, percentage: pct(count, total) };
  });
  return section({ total, items });
}

/** Output in units for the preset: Today compares with yesterday, longer presets with the previous period. */
export function demoProductionSummary(datePreset: string): AnalyticsSection<ProductionSummary> {
  const p = datePreset.toLowerCase();
  const [value, previous, label, from]: [number, number, string, string] = !PRODUCTION_ORDERS.length ? [0, 0, '', TODAY]
    : p === 'today' ? [46, 41, 'vs yesterday', TODAY]
    : p.includes('7') || p.includes('week') ? [298, 276, 'vs previous 7 days', on(-6)]
    : p.includes('30') || p.includes('month') ? [1184, 1122, 'vs previous 30 days', on(-29)]
    : [11920, 10870, 'vs same period last year', YEAR_START];
  return section({ productionOutput: kpi(value, previous, 'number', label), outputUnit: 'units' }, datePreset, from);
}

/** Actual vs. planned output per month this year. */
export function demoProductionOutputTrend(): AnalyticsSection<PerformanceSeries> {
  if (!PRODUCTION_ORDERS.length) return section({ categories: [], series: [] });
  const months = MONTHS.slice(0, NOW.getMonth() + 1);
  const planned = months.map((_, i) => 1000 + ((i * 37) % 5) * 40 + (i % 3) * 25);
  const ratio = [0.93, 0.95, 0.91, 0.97, 0.94, 0.96, 0.92, 0.98, 0.95, 0.97, 0.93, 0.96];
  // the current month is still running: output so far against the full month's plan
  const share = NOW.getDate() / new Date(NOW.getFullYear(), NOW.getMonth() + 1, 0).getDate();
  const actual = planned.map((v, i) => Math.round(v * ratio[i] * (i === months.length - 1 ? share : 1)));
  return section({ categories: months, series: [{ name: 'Actual', values: actual }, { name: 'Planned', values: planned }] });
}

export function demoProductionInsights(): AnalyticsSection<ProductionInsight[]> {
  const active = PRODUCTION_ORDERS.filter((o) => o.status !== 'Completed' && o.status !== 'Cancelled');
  const delayed = active.filter((o) => o.schedule === 'Delayed');
  const atRisk = active.filter((o) => o.schedule === 'At Risk');
  const onHold = active.filter((o) => o.status === 'On Hold');
  const onTrack = active.filter((o) => o.schedule === 'On Track');
  const list = (rows: ProductionOrder[]) => rows.map((o) => o.orderNo).join(', ');
  return section([
    { key: 'delayed-orders', severity: 'danger', title: `${delayed.length} jobs past their due date`, message: `${list(delayed)} missed the SLA.`, count: delayed.length },
    { key: 'at-risk-orders', severity: 'warning', title: `${atRisk.length} jobs at risk`, message: `${list(atRisk)} may miss the due date at the current rate.`, count: atRisk.length },
    { key: 'on-hold-orders', severity: 'warning', title: `${onHold.length} jobs on hold`, message: 'Waiting for materials or a quality release.', count: onHold.length },
    { key: 'on-track-orders', severity: 'success', title: `${onTrack.length} jobs on track`, message: 'Progress is in line with the plan.', count: onTrack.length },
  ]);
}

/** Active production orders (WIP jobs), soonest due first; `schedule` narrows to On Track / At Risk / Delayed. */
export function demoProductionOrders(pageSize: number, schedule?: string): ProductionOrders {
  const rows = PRODUCTION_ORDERS.filter((o) => o.status !== 'Completed' && o.status !== 'Cancelled' && (!schedule || o.schedule === schedule)).sort((a, b) =>
    (a.dueDate ?? '').localeCompare(b.dueDate ?? ''),
  );
  return { items: rows.slice(0, pageSize > 0 ? pageSize : rows.length), totalCount: rows.length };
}

// ===== Inspection =====

export function demoInspections(): InspectionRecord[] {
  return mockOnly(() => INSPECTIONS, []).map((i) => ({
    id: i.id,
    inspectionCode: i.inspectionCode,
    title: i.title,
    assetCode: i.assetCode || null,
    assetName: i.assetName || null,
    assignedTo: i.assignedTo || null,
    dueDate: i.dueDate,
    startedAt: i.startedAt,
    completedAt: i.completedAt,
    findingsCount: i.findingsCount,
    responses: i.responses.map((r: { result?: string }) => ({ result: r.result || null })),
    signOff: i.signOff.map((s: { role: string; name?: string; state: string; signedAt?: string }) => ({ role: s.role, name: s.name || null, state: s.state, signedAt: s.signedAt })),
    status: i.status ?? 'Scheduled',
    createdAt: i.createdAt,
    updatedAt: i.updatedAt,
    isDeleted: false,
  }));
}

/** The demo user is the first inspector of the sample dataset. */
export function demoMyInspectionTasks(): MobileMyTasks {
  const name = SAMPLE_PEOPLE.find((x) => x.role === 'Quality Inspector')?.name ?? SAMPLE_PEOPLE[0].name;
  return mockOnly(() => ({ userName: name, matchedAssigneeNames: [name] }), { userName: '', matchedAssigneeNames: [] });
}
