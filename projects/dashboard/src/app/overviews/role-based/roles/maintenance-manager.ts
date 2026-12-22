import {
  Bell, CalendarCheck, ChartColumn, CircleAlert, ClipboardList, Info, Settings, Target, Timer, TriangleAlert, Users, Wrench,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { SAMPLE_ASSETS } from 'shared-ui';
import { ALL_SITES, DAYS, FIG, bannerFilters, initialsOf, n, p, pct1, technicianRows } from './shared';

/** Assets under maintenance or in repair, with downtime estimated from their health score. */
const DOWN = SAMPLE_ASSETS.filter((a) => a.status === 'Under Maintenance' || a.status === 'In Repair')
  .sort((a, b) => a.health - b.health).slice(0, 5)
  .map((a) => ({ tag: a.tag, category: a.category, status: a.status, hrs: Math.round((100 - a.health) * 0.9) }));

export const MAINTENANCE_MANAGER: RoleBoard = {
  key: 'maintenance-manager',
  label: 'Maintenance Manager',
  icon: Wrench,
  heading: '',
  subtitle: 'Personalized views and KPIs based on user role,  focused on relevant assets, operations and responsibilities.',
  boardTitle: 'Maintenance Manager Dashboard',
  boardSubtitle: 'Work orders, maintenance performance, asset health and team productivity.',
  filters: bannerFilters('user', ALL_SITES),
  kpis: [
    { label: 'Open Work Orders', value: n(FIG.woOpen), icon: ClipboardList, tone: 'purple', delta: '+12.1%', good: false },
    { label: 'Overdue Work Orders', value: n(FIG.wo.overdue), icon: TriangleAlert, tone: 'red', valueTone: 'red' },
    { label: 'PM Compliance', value: p(FIG.pmCompleted, FIG.pmTotal), icon: CalendarCheck, tone: 'blue', delta: '+1.9%' },
    { label: 'Mean Time to Repair (MTTR)', value: '6.4 hrs', icon: Timer, tone: 'purple', delta: '-18.5%' },
    { label: 'Asset Downtime', value: `${DOWN.reduce((t, a) => t + a.hrs, 0)} hrs`, icon: Wrench, tone: 'purple', delta: '-22.8%' },
  ],
  panels: [
    {
      title: 'Work Order Status', icon: ClipboardList, span: 4,
      widgets: [{
        kind: 'donut', center: n(FIG.wo.total), centerLabel: 'Work Orders',
        slices: [
          { name: 'Completed', value: FIG.wo.completed, tone: 'green', pct: `(${p(FIG.wo.completed, FIG.wo.total)})` },
          { name: 'In Progress', value: FIG.wo.inProgress, tone: 'blue', pct: `(${p(FIG.wo.inProgress, FIG.wo.total)})` },
          { name: 'On Hold', value: FIG.wo.onHold, tone: 'amber', pct: `(${p(FIG.wo.onHold, FIG.wo.total)})` },
          { name: 'Open', value: FIG.wo.open, tone: 'violet', pct: `(${p(FIG.wo.open, FIG.wo.total)})` },
        ],
      }],
    },
    {
      title: 'Maintenance Type', icon: Target, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: (['Preventive', 'Corrective', 'Predictive'] as const).map((k) => ({ label: k === 'Preventive' ? 'Preventive (PM)' : k === 'Corrective' ? 'Corrective (CM)' : k, value: n(FIG.woCountByKind(k)), pct: Math.round((FIG.woCountByKind(k) / (FIG.woCountByKind('Preventive') || 1)) * 100) })) }],
    },
    {
      title: 'PM Compliance Trend', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: 100, format: 'pct', badge: p(FIG.pmCompleted, FIG.pmTotal), legend: false, height: 190,
        series: [{ name: 'PM Compliance', values: [60, 62, 64, 66, 67, 69, 71, 73, 75, pct1(FIG.pmCompleted, FIG.pmTotal)], area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'Top Assets – By Downtime', icon: Settings, span: 4,
      widgets: [{ kind: 'table', columns: [{ label: 'Asset' }, { label: 'Category' }, { label: 'Downtime' }, { label: 'Status', align: 'center' }], rows: DOWN.map((a) => [a.tag, a.category, `${a.hrs} hrs`, { text: a.status, status: (a.status === 'In Repair' ? 'red' : 'blue') as 'red' | 'blue' }]) }],
    },
    {
      title: 'Maintenance Team Performance', icon: Users, span: 4,
      widgets: [{ kind: 'table', columns: [{ label: 'Technician' }, { label: 'Work Orders', align: 'center' }, { label: 'Completed', align: 'center' }, { label: 'Completion Rate', align: 'center' }], rows: technicianRows().map((t) => [{ text: t.name, avatar: initialsOf(t.name) }, String(t.assigned), String(t.completed), { text: p(t.completed, t.assigned), status: (t.completed / t.assigned >= 0.3 ? 'green' : 'amber') as 'green' | 'amber' }]) }],
    },
    {
      title: 'Alerts & Action Items', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(FIG.wo.overdue), text: 'overdue work orders require action', chevron: true },
        { icon: CircleAlert, tone: 'amber', strong: n(FIG.inRepair), text: 'assets in repair (extended downtime)', chevron: true },
        { icon: Info, tone: 'blue', strong: n(FIG.pmTotal - FIG.pmCompleted), text: 'PM tasks not yet completed', chevron: true },
        { icon: Wrench, tone: 'purple', strong: n(FIG.wo.onHold), text: 'work orders on hold', chevron: true },
      ] }],
    },
  ],
};
