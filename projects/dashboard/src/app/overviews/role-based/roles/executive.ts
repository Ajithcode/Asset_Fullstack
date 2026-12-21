import {
  Bell, Box, CalendarDays, ChartColumn, CircleAlert, CircleCheck, CircleDollarSign, ClipboardList, Clock, Database, Gauge, Info, Leaf,
  MapPin, Target, TriangleAlert,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { SAMPLE_ASSETS, SAMPLE_SITES } from 'shared-ui';
import { ALL_SITES, DAYS, FIG, bannerFilters, inr, n, p, siteStats } from './shared';

/** Asset value (purchase cost) per category, highest first. */
const cats = FIG.byCategory
  .map((c) => ({ name: c.name, value: SAMPLE_ASSETS.filter((a) => a.category === c.name && a.status !== 'Disposed').reduce((t, a) => t + a.cost, 0) }))
  .sort((a, b) => b.value - a.value);

export const EXECUTIVE_ROLE: RoleBoard = {
  key: 'executive',
  label: 'Executive',
  icon: ChartColumn,
  heading: 'Executive',
  subtitle: 'Enterprise view of assets, operations, performance, risk and business impact.',
  boardTitle: 'Executive Dashboard',
  boardSubtitle: 'Enterprise performance, asset health, operational efficiency and strategic insights.',
  boardImage: true,
  filters: bannerFilters('pin', ALL_SITES),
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
      title: 'Enterprise Overview (by Site)', icon: MapPin, span: 4, ratio: [1, 1.3],
      widgets: [
        { kind: 'map', pins: [{ x: 38, y: 62 }, { x: 36, y: 50 }, { x: 52, y: 82 }].slice(0, SAMPLE_SITES.length) },
        { kind: 'table', columns: [{ label: 'Site' }, { label: 'Assets', align: 'right' }, { label: 'Utilization', align: 'center' }], rows: SAMPLE_SITES.map((s) => { const x = siteStats(s.id); return [s.name, n(x.assets), { text: `${x.util}%`, status: (x.util >= 70 ? 'green' : 'amber') as 'green' | 'amber' }]; }) },
      ],
    },
    {
      title: 'Work Order Performance', icon: Target, span: 4,
      widgets: [{
        kind: 'donut', center: n(FIG.wo.completed), centerLabel: 'Completed WOs',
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
      title: 'Operations by Category (Asset Value)', icon: Target, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: cats.map((c) => ({ label: c.name, value: `${inr(c.value)} (${p(c.value, FIG.assetValue)})`, pct: Math.round((c.value / (cats[0]?.value || 1)) * 100) })) }],
    },
    {
      title: 'Business Impact (KPIs)', icon: CalendarDays, span: 4,
      widgets: [{ kind: 'tiles', cols: 2, inline: true, items: [
        { icon: CircleDollarSign, label: 'Operational Cost', value: inr(FIG.woCost()), delta: '-5.7%' },
        { icon: ChartColumn, label: 'Asset ROI', value: '18.6%', delta: '+2.4%' },
        { icon: Clock, label: 'Site Uptime', value: p(SAMPLE_ASSETS.filter((a) => a.device && a.device.network !== 'Offline').length, FIG.tracked), delta: '+0.3%' },
        { icon: Leaf, label: 'Sustainability', value: 'CO₂', delta: '-8.2%', note: 'vs. previous period', tone: 'green' },
      ] }],
    },
    {
      title: 'Strategic Alerts & Actions', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(FIG.withIssues), text: 'operational issues require executive attention' },
        { icon: CircleAlert, tone: 'amber', strong: n(FIG.inRepair), text: 'assets under extended downtime' },
        { icon: Info, tone: 'blue', strong: n(FIG.critical), text: 'critical assets in the register' },
        { icon: CalendarDays, tone: 'blue', strong: n(FIG.pmTotal - FIG.pmCompleted), text: 'PM tasks not yet completed' },
        { icon: Target, tone: 'purple', strong: n(SAMPLE_SITES.filter((s) => siteStats(s.id).util < 75).length), text: 'sites below target utilization (< 75%)' },
      ] }],
    },
  ],
};
