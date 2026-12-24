import {
  Bell, Box, CalendarCheck, ChartColumn, CircleAlert, CircleCheck, ClipboardList, Clock, Gauge, Info, Layers, MapPin, Activity,
  TriangleAlert, Wrench, Target,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { FIG, n, p, lastDays } from '../figures';

const DAYS = lastDays(10, 3);

const slice = (c: number) => ({ value: c, pct: p(c, FIG.total) });
const maxCat = FIG.byCategory[0]?.count || 1;

export const EXECUTIVE: OvPage = {
  crumb: 'Executive Dashboard',
  title: 'Executive Dashboard',
  subtitle: 'Enterprise view of assets, operations, maintenance, inventory and utilization across all sites.',
  icon: ChartColumn,
  filters: { period: 'Last 30 Days', siteIcon: 'user', siteOptions: ['All Organizations', ...FIG.orgs], refresh: true },
  kpis: [
    { label: 'Total Assets', value: n(FIG.total), icon: Box, tone: 'blue' },
    { label: 'Assets in Service', value: n(FIG.inService), icon: Activity, tone: 'green', suffix: `(${p(FIG.inService, FIG.total)})` },
    { label: 'Assets with Issues', value: n(FIG.withIssues), icon: TriangleAlert, tone: 'red', suffix: `(${p(FIG.withIssues, FIG.total)})` },
    { label: 'Open Work Orders', value: n(FIG.woOpen), icon: Wrench, tone: 'purple' },
    { label: 'PM Compliance', value: p(FIG.pmCompleted, FIG.pmTotal), icon: CalendarCheck, tone: 'blue' },
    { label: 'Asset Utilization', value: `${FIG.utilization}%`, icon: Gauge, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Asset Status Overview', icon: Box, span: 4,
      widgets: [{
        kind: 'donut', center: n(FIG.total), centerLabel: 'Total Assets',
        slices: [
          { name: 'In Service', tone: 'green', ...slice(FIG.inService) },
          { name: 'Under Maintenance', tone: 'amber', ...slice(FIG.underMaintenance) },
          { name: 'Out of Service', tone: 'red', ...slice(FIG.inRepair) },
          { name: 'In Storage / Disposed', tone: 'grey', ...slice(FIG.inStorage + FIG.disposed) },
        ],
      }],
    },
    {
      title: 'Work Order Summary', icon: ClipboardList, span: 4, ratio: [2, 3],
      widgets: [
        { kind: 'lead', value: n(FIG.woOpen), label: 'Open Work Orders' },
        { kind: 'hbars', rows: [
          { label: 'Preventive (PM)', value: n(FIG.woOpenByKind('Preventive')), pct: 100 },
          { label: 'Corrective (CM)', value: n(FIG.woOpenByKind('Corrective')), pct: Math.round((FIG.woOpenByKind('Corrective') / (FIG.woOpenByKind('Preventive') || 1)) * 100), tone: 'violet' },
          { label: 'Predictive', value: n(FIG.woOpenByKind('Predictive')), pct: Math.round((FIG.woOpenByKind('Predictive') / (FIG.woOpenByKind('Preventive') || 1)) * 100), tone: 'violet' },
        ] },
      ],
    },
    {
      title: 'Maintenance Performance', icon: Target, span: 4, ratio: [1, 1],
      widgets: [
        { kind: 'gauge', value: (FIG.pmTotal ? Math.round((FIG.pmCompleted / FIG.pmTotal) * 1000) / 10 : 0), text: p(FIG.pmCompleted, FIG.pmTotal), label: 'PM Compliance' },
        { kind: 'stats', rows: [
          { label: 'PM Completed', value: n(FIG.pmCompleted) },
          { label: 'PM Scheduled', value: n(FIG.pmTotal) },
          { label: 'PM Overdue', value: n(FIG.pmOverdue), valueTone: 'red' },
        ] },
      ],
    },
    {
      title: 'Asset Utilization Trend', icon: ChartColumn, span: 6,
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: 100, format: 'pct', badge: `${FIG.utilization}%`, legend: false, height: 200,
        series: [{ name: 'Utilization', values: [...DAYS.slice(1).map(() => 0), FIG.utilization], area: true, tone: 'violet' }],
      }],
    },
    {
      title: 'Assets by Category', icon: Layers, span: 6,
      widgets: [{ kind: 'hbars', ramp: true, rows: FIG.byCategory.map((c) => ({ label: c.name, value: `${n(c.count)} (${p(c.count, FIG.total)})`, pct: Math.round((c.count / maxCat) * 100) })) }],
    },
    {
      title: 'Asset Location (Sites)', icon: MapPin, span: 5, ratio: [1, 1.3],
      widgets: [
        { kind: 'map', pins: [{ x: 38, y: 62 }, { x: 36, y: 50 }, { x: 52, y: 82 }].slice(0, FIG.bySite.length) },
        { kind: 'table', columns: [{ label: 'Site' }, { label: 'Total Assets', align: 'right' }, { label: 'With Issues', align: 'right' }], rows: FIG.bySite.map((s) => [`${s.name} (${s.city})`, n(s.total), { text: n(s.issues), tone: 'red' as const }]) },
      ],
    },
    {
      title: 'Alerts & Notifications', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(FIG.alerts.high), text: 'High Priority (e.g., asset down, critical fault)', chevron: true },
        { icon: CircleAlert, tone: 'amber', strong: n(FIG.alerts.medium), text: 'Medium Priority (e.g., service due, threshold)', chevron: true },
        { icon: Info, tone: 'blue', strong: n(FIG.alerts.low), text: 'Low Priority (e.g., info, reminders)', chevron: true },
      ] }],
    },
    {
      title: 'Key Insights', icon: ChartColumn, span: 3,
      widgets: [{ kind: 'alerts', items: [
        { icon: CircleCheck, tone: 'green', text: `PM compliance at ${p(FIG.pmCompleted, FIG.pmTotal)}` },
        { icon: Clock, tone: 'blue', text: `${n(FIG.woOpen)} open work orders` },
        { icon: Layers, tone: 'purple', text: `${n(FIG.withIssues)} assets need attention (${p(FIG.withIssues, FIG.total)} of total)` },
      ] }],
    },
  ],
};
