import {
  Bell, CalendarCheck, CalendarDays, ChartColumn, CircleCheck, CircleAlert, CirclePause, CircleCheckBig, ClipboardList, Clock, Database,
  Hourglass, Settings, TriangleAlert, Wrench,
} from 'lucide-angular';
import { Cell, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { alertItem, assetText, bar, change, day, goodChange, hrs, kpiDelta, money, num, pct, sevTone, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/maintenance-overview (MaintenanceOverviewResponse) =====
interface Kpi { value: number | null; unit: string; percent?: number | null; change?: number | null; higherIsBetter?: boolean }
interface Slice { key: string; name: string; count: number; percent: number }
interface Donut { total: number; items: Slice[] }
interface Alert { key: string; severity: string; count: number; message: string }
/** Also the rows of /work-orders (MaintenanceWorkOrderRow) */
interface WorkOrderRow {
  id: string; workOrderId: string | null; title: string | null; assetId: string | null; assetTag: string | null; assetName: string | null; type: string;
  priority: string | null; status: string; isOverdue: boolean; site: string | null; technician: string | null; scheduledDate: string | null; dueDate: string | null; cost: number;
}
/** Rows of /assets (MaintenanceAssetRow) */
interface AssetRow { id: string; assetRegistrationId: string | null; assetTag: string | null; assetName: string | null; category: string | null; criticality: string | null; status: string | null; site: string | null }
export interface MaintenanceOverviewDto {
  cards: { totalWorkOrders: Kpi; completed: Kpi; inProgress: Kpi; onHold: Kpi; overdue: Kpi; mttr: Kpi };
  workOrdersByType: Donut;
  compliance: { compliance: number | null; changePoints: number | null; scheduled: number; completed: number; pending: number; overdue: number };
  reliability: { mttr: number | null; mttrChange: number | null; mtbf: number | null; mtbfChange: number | null; points: { label: string; mttr: number | null; mtbf: number | null }[] };
  workOrderStatus: Donut;
  cost: { currency: string | null; total: number; change: number | null; byType: { key: string; name: string; amount: number; percent: number }[] };
  downtime: { totalHours: number; change: number | null; unplannedHours: number; unplannedPercent: number; plannedHours: number; plannedPercent: number };
  upcoming: WorkOrderRow[];
  topAssetsByCost: { assetId: string | null; assetTag: string | null; assetName: string; amount: number }[];
  alerts: Alert[];
}

const TYPE_TONES: Record<string, Tone> = { preventive: 'green', corrective: 'blue', predictive: 'violet', inspection: 'amber', service: 'sky', other: 'grey' };
const STATUS_TONES: Record<string, Tone> = { completed: 'green', 'in-progress': 'blue', 'on-hold': 'amber', open: 'violet' };
const WO_VIEWS = new Set(['overdue', 'pm-overdue', 'pm-pending', 'upcoming', 'all']);
const WO_TITLES: Record<string, string> = {
  all: 'Work Orders', upcoming: 'Upcoming Maintenance', overdue: 'Overdue Work Orders', 'pm-overdue': 'Overdue PM Tasks', 'pm-pending': 'Pending PM Tasks',
  'in-repair': 'Assets in Repair', 'high-criticality': 'High-criticality Assets under Maintenance',
};

const woRow = (w: WorkOrderRow, currency: string | null): Cell[] => [
  w.workOrderId ?? w.id, assetText(w.assetName, w.assetTag), w.type, w.priority ? { text: w.priority, pill: sevTone(w.priority) } : '–',
  { text: w.status, status: (w.isOverdue ? 'red' : w.status === 'Completed' ? 'green' : w.status === 'On Hold' ? 'amber' : 'blue') as Tone },
  day(w.dueDate), w.technician ?? '–', money(w.cost, currency),
];

export function buildMaintenanceOverview(d: MaintenanceOverviewDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const total = d?.workOrdersByType.total ?? 0;
  const cur = d?.cost.currency ?? null;
  const cost = d?.cost;
  const costMax = Math.max(0, ...(cost?.byType ?? []).map((t) => t.amount));
  const top = d?.topAssetsByCost ?? [];
  const topMax = Math.max(0, ...top.map((a) => a.amount));
  const pts = d?.reliability.points ?? [];
  const mttrMax = Math.max(10, ...pts.map((p) => p.mttr ?? 0));
  const mtbfMax = Math.max(100, ...pts.map((p) => p.mtbf ?? 0));
  const pm = d?.compliance;
  const dt = d?.downtime;

  const open = (view: string) =>
    WO_VIEWS.has(view)
      ? ctx.list({
          title: WO_TITLES[view] ?? 'Work Orders', path: 'work-orders', params: { view },
          columns: [{ label: 'WO No.' }, { label: 'Asset' }, { label: 'Type' }, { label: 'Priority', align: 'center' }, { label: 'Status', align: 'center' }, { label: 'Due Date' }, { label: 'Technician' }, { label: 'Cost', align: 'right' }],
          row: (w: WorkOrderRow) => woRow(w, cur),
        })
      : ctx.list({
          title: WO_TITLES[view] ?? 'Assets', path: 'assets', params: { view },
          columns: [{ label: 'Asset ID' }, { label: 'Asset' }, { label: 'Category' }, { label: 'Criticality', align: 'center' }, { label: 'Status' }, { label: 'Site' }],
          row: (a: AssetRow) => [a.assetRegistrationId ?? a.id, assetText(a.assetName, a.assetTag), a.category ?? '–',
            a.criticality ? { text: a.criticality, pill: sevTone(a.criticality) } : '–', a.status ?? '–', a.site ?? '–'],
        });

  return {
    crumb: 'Maintenance Overview',
    title: 'Dashboard – Maintenance Overview',
    subtitle: 'Complete view of maintenance operations, performance, compliance and cost.',
    icon: Wrench,
    filters: { organization: true, site: true, period: ctx.periodLabel || 'Last 30 Days' },
    kpis: [
      { label: 'Total Work Orders', value: num(c?.totalWorkOrders.value ?? 0), icon: ClipboardList, tone: 'purple', ...kpiDelta(c?.totalWorkOrders) },
      { label: 'Completed', value: num(c?.completed.value ?? 0), icon: CircleCheck, tone: 'green', suffix: share(c?.completed.percent ?? 0) },
      { label: 'In Progress', value: num(c?.inProgress.value ?? 0), icon: Hourglass, tone: 'purple', suffix: share(c?.inProgress.percent ?? 0), suffixTone: 'blue' },
      { label: 'On Hold', value: num(c?.onHold.value ?? 0), icon: CirclePause, tone: 'amber', suffix: share(c?.onHold.percent ?? 0) },
      { label: 'Overdue', value: num(c?.overdue.value ?? 0), icon: TriangleAlert, tone: 'red', suffix: share(c?.overdue.percent ?? 0) },
      { label: 'MTTR (Avg.)', value: hrs(c?.mttr.value), icon: Wrench, tone: 'purple', ...kpiDelta(c?.mttr) },
    ],
    panels: [
      {
        title: 'Work Orders by Type', icon: Settings, span: 4,
        widgets: [{
          kind: 'donut', center: num(total), centerLabel: 'Work Orders',
          slices: (d?.workOrdersByType.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: TYPE_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Maintenance Compliance (PM)', icon: CalendarCheck, span: 4, ratio: [1, 1],
        delta: change(pm?.changePoints, 'pts'), good: goodChange(pm?.changePoints), deltaNote: pm?.changePoints != null ? 'vs. previous period' : undefined,
        widgets: [
          { kind: 'gauge', value: pm?.compliance ?? 0, text: pct(pm?.compliance), label: 'PM Compliance' },
          { kind: 'stats', rows: [
            { label: 'Scheduled PM', value: num(pm?.scheduled ?? 0), icon: CircleCheck, tone: 'green' },
            { label: 'Completed PM', value: num(pm?.completed ?? 0), icon: CircleCheck, tone: 'green' },
            { label: 'Pending PM', value: num(pm?.pending ?? 0), icon: CircleAlert, tone: 'amber' },
            { label: 'Overdue PM', value: num(pm?.overdue ?? 0), icon: TriangleAlert, tone: 'red' },
          ] },
        ],
      },
      {
        title: 'MTTR & MTBF Trend', icon: ChartColumn, span: 4,
        widgets: [{
          kind: 'chart', mark: 'line', labels: pts.map((p) => p.label), min: 0, max: Math.ceil(mttrMax * 1.2), rightMin: 0, rightMax: Math.ceil(mtbfMax * 1.2), yTitle: 'MTTR (hrs)',
          legend: true, height: 200,
          series: [
            { name: 'MTTR (hrs)', values: pts.map((p) => p.mttr ?? 0), area: true, tone: 'violet' },
            { name: 'MTBF (hrs)', values: pts.map((p) => p.mtbf ?? 0), tone: 'blue', axis: 'right' },
          ],
        }],
      },
      {
        title: 'Work Order Status', icon: CircleCheckBig, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.workOrderStatus.total ?? 0), centerLabel: 'Work Orders',
          slices: (d?.workOrderStatus.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: STATUS_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Maintenance Cost', icon: Database, span: 4, ratio: [2, 3],
        widgets: [
          { kind: 'lead', value: money(cost?.total ?? 0, cur), icon: Database, tone: 'purple', ...kpiDelta({ change: cost?.change, higherIsBetter: false }) },
          { kind: 'hbars', ramp: true, rows: (cost?.byType ?? []).map((t) => ({ label: t.name, value: `${money(t.amount, cur)} ${share(t.percent)}`, pct: bar(t.amount, costMax) })) },
        ],
      },
      {
        title: 'Asset Downtime', icon: Clock, span: 4, ratio: [2, 3],
        widgets: [
          { kind: 'lead', value: hrs(dt?.totalHours ?? 0), icon: Clock, tone: 'purple', ...kpiDelta({ change: dt?.change, higherIsBetter: false }) },
          { kind: 'stats', rows: [
            { label: 'Unplanned Downtime', value: `${hrs(dt?.unplannedHours ?? 0)} ${share(dt?.unplannedPercent ?? 0)}`, icon: TriangleAlert, tone: 'red' },
            { label: 'Planned Downtime', value: `${hrs(dt?.plannedHours ?? 0)} ${share(dt?.plannedPercent ?? 0)}`, icon: CalendarDays, tone: 'purple' },
          ] },
        ],
      },
      {
        title: 'Upcoming Maintenance', icon: CalendarDays, span: 4, viewAll: true, onViewAll: () => open('upcoming'),
        widgets: [{
          kind: 'table',
          columns: [{ label: 'WO No.' }, { label: 'Asset Name' }, { label: 'Type' }, { label: 'Due Date' }],
          rows: (d?.upcoming ?? []).map((w) => [w.workOrderId ?? w.id, assetText(w.assetName, w.assetTag), w.type, day(w.dueDate)]),
        }],
      },
      {
        title: 'Top Assets by Maintenance Cost', icon: ChartColumn, span: 4,
        widgets: [{ kind: 'hbars', ramp: true, rows: top.map((a) => ({ label: assetText(a.assetName, a.assetTag), value: money(a.amount, cur), pct: bar(a.amount, topMax) })) }],
      },
      {
        title: 'Maintenance Alerts & Actions', icon: Bell, span: 4, viewAll: true, onViewAll: () => open('all'),
        widgets: [{ kind: 'alerts', items: (d?.alerts ?? []).map((a) => alertItem(a, () => open(a.key))) }],
      },
    ],
  };
}
