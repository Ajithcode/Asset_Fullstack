import {
  Bell, CalendarCheck, CalendarDays, ChartColumn, CircleCheck, CircleAlert, CirclePause, CircleCheckBig, ClipboardList, Clock, Database,
  Hourglass, Info, Settings, TriangleAlert, Wrench,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { FIG, assetLabel, fmtDate, inr, n, p, lastDays } from '../figures';

const DAYS = lastDays(10, 3);

const W = FIG.wo;
const kinds = ['Preventive', 'Corrective', 'Predictive'] as const;
const kindCount = (k: string) => FIG.woCountByKind(k);
const costTotal = FIG.woCost();
const costMax = Math.max(1, ...kinds.map((k) => FIG.woCostByKind(k)));
const topMax = FIG.topCostAssets[0]?.cost || 1;
const pmPending = FIG.pmTotal - FIG.pmCompleted - FIG.pmOverdue;
const critInWork = 0;

export const MAINTENANCE_OVERVIEW: OvPage = {
  crumb: 'Maintenance Overview',
  title: 'Dashboard – Maintenance Overview',
  subtitle: 'Complete view of maintenance operations, performance, compliance and cost.',
  icon: Wrench,
  filters: { organization: true, site: true, period: 'Last 30 Days' },
  kpis: [
    { label: 'Total Work Orders', value: n(W.total), icon: ClipboardList, tone: 'purple' },
    { label: 'Completed', value: n(W.completed), icon: CircleCheck, tone: 'green', suffix: `(${p(W.completed, W.total)})` },
    { label: 'In Progress', value: n(W.inProgress), icon: Hourglass, tone: 'purple', suffix: `(${p(W.inProgress, W.total)})`, suffixTone: 'blue' },
    { label: 'On Hold', value: n(W.onHold), icon: CirclePause, tone: 'amber', suffix: `(${p(W.onHold, W.total)})` },
    { label: 'Overdue', value: n(W.overdue), icon: TriangleAlert, tone: 'red', suffix: `(${p(W.overdue, W.total)})` },
    { label: 'MTTR (Avg.)', value: '0 hrs', icon: Wrench, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Work Orders by Type', icon: Settings, span: 4,
      widgets: [{
        kind: 'donut', center: n(W.total), centerLabel: 'Work Orders',
        slices: [
          { name: 'Preventive (PM)', value: kindCount('Preventive'), tone: 'green', pct: `(${p(kindCount('Preventive'), W.total)})` },
          { name: 'Corrective (CM)', value: kindCount('Corrective'), tone: 'blue', pct: `(${p(kindCount('Corrective'), W.total)})` },
          { name: 'Predictive', value: kindCount('Predictive'), tone: 'violet', pct: `(${p(kindCount('Predictive'), W.total)})` },
        ],
      }],
    },
    {
      title: 'Maintenance Compliance (PM)', icon: CalendarCheck, span: 4, ratio: [1, 1],
      widgets: [
        { kind: 'gauge', value: FIG.pmTotal ? Math.round((FIG.pmCompleted / FIG.pmTotal) * 1000) / 10 : 0, text: p(FIG.pmCompleted, FIG.pmTotal), label: 'PM Compliance' },
        { kind: 'stats', rows: [
          { label: 'Scheduled PM', value: n(FIG.pmTotal), icon: CircleCheck, tone: 'green' },
          { label: 'Completed PM', value: n(FIG.pmCompleted), icon: CircleCheck, tone: 'green' },
          { label: 'Pending PM', value: n(pmPending), icon: CircleAlert, tone: 'amber' },
          { label: 'Overdue PM', value: n(FIG.pmOverdue), icon: TriangleAlert, tone: 'red' },
        ] },
      ],
    },
    {
      title: 'MTTR & MTBF Trend', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: 10, rightMin: 0, rightMax: 400, yTitle: 'MTTR (hrs)',
        legend: true, height: 200,
        series: [
          { name: 'MTTR (hrs)', values: DAYS.map(() => 0), area: true, tone: 'violet' },
          { name: 'MTBF (hrs)', values: DAYS.map(() => 0), tone: 'blue', axis: 'right' },
        ],
      }],
    },
    {
      title: 'Work Order Status', icon: CircleCheckBig, span: 4,
      widgets: [{
        kind: 'donut', center: n(W.total), centerLabel: 'Work Orders',
        slices: [
          { name: 'Completed', value: W.completed, tone: 'green', pct: `(${p(W.completed, W.total)})` },
          { name: 'In Progress', value: W.inProgress, tone: 'blue', pct: `(${p(W.inProgress, W.total)})` },
          { name: 'On Hold', value: W.onHold, tone: 'amber', pct: `(${p(W.onHold, W.total)})` },
          { name: 'Open', value: W.open, tone: 'violet', pct: `(${p(W.open, W.total)})` },
        ],
      }],
    },
    {
      title: 'Maintenance Cost', icon: Database, span: 4, ratio: [2, 3],
      widgets: [
        { kind: 'lead', value: inr(costTotal), icon: Database, tone: 'purple' },
        { kind: 'hbars', ramp: true, rows: kinds.map((k) => ({ label: k === 'Preventive' ? 'Preventive (PM)' : k === 'Corrective' ? 'Corrective (CM)' : k, value: `${inr(FIG.woCostByKind(k))} (${p(FIG.woCostByKind(k), costTotal)})`, pct: Math.round((FIG.woCostByKind(k) / costMax) * 100) })) },
      ],
    },
    {
      title: 'Asset Downtime', icon: Clock, span: 4, ratio: [2, 3],
      widgets: [
        { kind: 'lead', value: '0 hrs', icon: Clock, tone: 'purple' },
        { kind: 'stats', rows: [
          { label: 'Unplanned Downtime', value: '0 hrs', icon: TriangleAlert, tone: 'red' },
          { label: 'Planned Downtime', value: '0 hrs', icon: CalendarDays, tone: 'purple' },
        ] },
      ],
    },
    {
      title: 'Upcoming Maintenance', icon: CalendarDays, span: 4, viewAll: true,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'WO No.' }, { label: 'Asset Name' }, { label: 'Type' }, { label: 'Due Date' }],
        rows: FIG.upcomingWo.map((w) => [w.code, assetLabel(w.assetTag), w.kind, fmtDate(w.due)]),
      }],
    },
    {
      title: 'Top Assets by Maintenance Cost', icon: ChartColumn, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: FIG.topCostAssets.map((a) => ({ label: assetLabel(a.tag), value: inr(a.cost), pct: Math.round((a.cost / topMax) * 100) })) }],
    },
    {
      title: 'Maintenance Alerts & Actions', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(W.overdue), text: 'overdue work orders require immediate action' },
        { icon: CircleAlert, tone: 'amber', strong: n(FIG.pmOverdue), text: 'PM tasks not completed as per schedule' },
        { icon: Info, tone: 'blue', strong: n(FIG.inRepair), text: 'assets in repair' },
        { icon: CalendarDays, tone: 'purple', strong: n(pmPending), text: 'PM tasks pending' },
        { icon: Wrench, tone: 'purple', strong: n(critInWork), text: 'high-criticality assets under maintenance' },
      ] }],
    },
  ],
};
