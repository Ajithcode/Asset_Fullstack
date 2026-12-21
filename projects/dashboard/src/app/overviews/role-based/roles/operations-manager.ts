import {
  Bell, Box, CalendarCheck, ChartColumn, CircleAlert, CircleCheck, ClipboardList, Database, Gauge, HardHat, Info, MapPin, Target,
  TriangleAlert, Users, Wrench,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { SAMPLE_PEOPLE, SAMPLE_SITES } from 'shared-ui';
import { ALL_SITES, DAYS, FIG, bannerFilters, inr, n, p, siteStats } from './shared';

export const OPERATIONS_MANAGER: RoleBoard = {
  key: 'operations-manager',
  label: 'Operations Manager',
  icon: HardHat,
  heading: 'Operations Manager',
  subtitle: 'Operational visibility of assets, work orders, resources and site performance across operations.',
  boardTitle: 'Operations Manager Dashboard',
  boardSubtitle: 'Asset operations, utilization, service readiness and site performance.',
  filters: bannerFilters('user', ALL_SITES),
  kpis: [
    { label: 'Total Assets', value: n(FIG.total), icon: Box, tone: 'blue', delta: '+4.8%' },
    { label: 'Open Work Orders', value: n(FIG.woOpen), icon: ClipboardList, tone: 'purple', delta: '+12.1%', good: false },
    { label: 'Completed Work Orders', value: n(FIG.wo.completed), icon: CircleCheck, tone: 'green', delta: '+8.9%' },
    { label: 'Asset Utilization', value: `${FIG.utilization}%`, icon: Gauge, tone: 'purple', delta: '+6.3%' },
    { label: 'Operational Issues', value: n(FIG.withIssues), icon: TriangleAlert, tone: 'red', delta: '-10.3%', good: false },
    { label: 'Operational Cost', value: inr(FIG.woCost()), icon: Database, tone: 'blue', delta: '-5.7%' },
  ],
  panels: [
    {
      title: 'Site Operations Performance', icon: MapPin, span: 4,
      widgets: [{ kind: 'table', columns: [{ label: 'Site' }, { label: 'Assets', align: 'center' }, { label: 'Open WOs', align: 'center' }, { label: 'PM Due', align: 'center' }, { label: 'Utilization', align: 'center' }], rows: SAMPLE_SITES.map((s) => { const x = siteStats(s.id); return [s.name, n(x.assets), n(x.open), n(x.pmDue), { text: `${x.util}%`, status: (x.util >= 70 ? 'green' : 'amber') as 'green' | 'amber' }]; }) }],
    },
    {
      title: 'Work Order Status', icon: Target, span: 4,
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
      title: 'Asset Utilization Trend', icon: ChartColumn, span: 4, delta: '+6.3%', deltaNote: 'vs. previous 30 days',
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 50, max: 100, format: 'pct', badge: `${FIG.utilization}%`, legend: false, height: 190,
        series: [{ name: 'Utilization', values: [...[71.5, 71, 72.8, 73.4, 74.5, 74.2, 76, 76.8, 77.6].map((v) => Math.round((v - 78.6 + FIG.utilization) * 10) / 10), FIG.utilization], area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'Operations by Category', icon: Target, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: FIG.byCategory.map((c) => ({ label: c.name, value: `${n(c.count)} (${p(c.count, FIG.total)})`, pct: Math.round((c.count / (FIG.byCategory[0]?.count || 1)) * 100) })) }],
    },
    {
      title: 'Resource & Workforce Utilization', icon: Users, span: 4,
      widgets: [{ kind: 'tiles', items: [
        { icon: Users, label: 'Team Members', value: String(SAMPLE_PEOPLE.length), delta: '94.4%', note: 'Utilization' },
        { icon: Wrench, label: 'Workload', value: `${FIG.woOpen} WOs`, delta: '+12.1%', note: 'vs. previous period' },
        { icon: CalendarCheck, label: 'Avg. Completion Time', value: '6.4 hrs', delta: '-18.5%' },
      ] }],
    },
    {
      title: 'Alerts & Action Items', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(FIG.withIssues), text: 'operational issues require attention', chevron: true },
        { icon: CircleAlert, tone: 'amber', strong: n(FIG.inRepair), text: 'assets under extended downtime', chevron: true },
        { icon: Info, tone: 'blue', strong: n(FIG.wo.overdue), text: 'work orders overdue', chevron: true },
        { icon: Wrench, tone: 'purple', strong: n(FIG.pmTotal - FIG.pmCompleted), text: 'PM tasks not yet completed', chevron: true },
      ] }],
    },
  ],
};
