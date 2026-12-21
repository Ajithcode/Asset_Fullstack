import {
  ArrowLeftRight, Bell, Box, CalendarCheck, CalendarDays, ChartColumn, CircleAlert, CircleCheck, Gauge, Info, Target, TriangleAlert,
  UserRound, Wrench,
} from 'lucide-angular';
import { DonutSlice, RoleBoard } from '../../../ov/board/board.model';
import { SAMPLE_ASSETS, sampleDay } from 'shared-ui';
import { DAYS, bannerFilters, fmtDate, n, p } from './shared';

const LIMIT = sampleDay(30);
const IN_SERVICE = { text: 'In Service', status: 'green' } as const;

/** "My assets": the assets of the custodian who looks after the most of them. */
const OWNER = [...new Set(SAMPLE_ASSETS.map((a) => a.custodian).filter(Boolean))]
  .map((c) => ({ c, k: SAMPLE_ASSETS.filter((a) => a.custodian === c).length })).sort((a, b) => b.k - a.k)[0]?.c ?? '';
const MY = SAMPLE_ASSETS.filter((a) => a.custodian === OWNER);
const my = (st: string) => MY.filter((a) => a.status === st).length;
const inService = my('Active') + my('Checked Out');
const issues = my('In Repair');
const healthy = MY.filter((a) => a.health >= 70).length;
const attention = MY.filter((a) => a.health >= 40 && a.health < 70).length;
const critical = MY.filter((a) => a.health < 40).length;
const avgHealth = Math.round((MY.reduce((t, a) => t + a.health, 0) / (MY.length || 1)) * 10) / 10;
const upcoming = MY.filter((a) => a.nextService).sort((a, b) => a.nextService.localeCompare(b.nextService)).slice(0, 5);
const topAssets = [...MY].sort((a, b) => b.cost - a.cost).slice(0, 5);
const utilMy = Math.round((MY.filter((a) => a.status === 'Active').reduce((t, a) => t + a.utilization, 0) / (my('Active') || 1)) * 10) / 10;
const stText = (st: string) => (st === 'Active' || st === 'Checked Out' ? IN_SERVICE : { text: st === 'Under Maintenance' ? 'Under Maint.' : st, status: (st === 'In Repair' ? 'red' : 'blue') as 'red' | 'blue' });

export const ASSET_OWNER: RoleBoard = {
  key: 'asset-owner',
  label: 'Asset Owner',
  icon: UserRound,
  heading: 'Asset Owner',
  subtitle: 'My assets, health, maintenance, utilization and pending actions.',
  boardTitle: 'Asset Owner Dashboard',
  boardSubtitle: 'Asset portfolio, service status, upcoming maintenance and key actions for my assets.',
  filters: bannerFilters('user', ['My Assets', 'My Team Assets', 'All Assets']),
  kpis: [
    { label: 'My Assets', value: n(MY.length), icon: Box, tone: 'blue' },
    { label: 'In Service', value: n(inService), icon: CircleCheck, tone: 'green', suffix: `(${p(inService, MY.length)})` },
    { label: 'Under Maintenance', value: n(my('Under Maintenance')), icon: Wrench, tone: 'purple', suffix: `(${p(my('Under Maintenance'), MY.length)})`, suffixTone: 'blue' },
    { label: 'With Issues', value: n(issues), icon: TriangleAlert, tone: 'red', suffix: `(${p(issues, MY.length)})` },
    { label: 'Upcoming Maintenance', value: n(MY.filter((a) => a.nextService && a.nextService <= LIMIT).length), icon: CalendarCheck, tone: 'blue' },
    { label: 'Asset Utilization', value: `${utilMy}%`, icon: Gauge, tone: 'purple', delta: '+6.3%' },
  ],
  panels: [
    {
      title: 'My Assets by Status', icon: Box, span: 4,
      widgets: [{
        kind: 'donut', center: n(MY.length), centerLabel: 'Total Assets',
        slices: ([
          { name: 'In Service', value: inService, tone: 'green', pct: `(${p(inService, MY.length)})` },
          { name: 'Under Maintenance', value: my('Under Maintenance'), tone: 'blue', pct: `(${p(my('Under Maintenance'), MY.length)})` },
          { name: 'In Repair', value: issues, tone: 'red', pct: `(${p(issues, MY.length)})` },
          { name: 'In Storage / Disposed', value: my('In Storage') + my('Disposed'), tone: 'grey', pct: `(${p(my('In Storage') + my('Disposed'), MY.length)})` },
        ] as DonutSlice[]).filter((x) => x.value > 0),
      }],
    },
    {
      title: 'Asset Health Overview', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'gauge', value: avgHealth, text: `${avgHealth}%`, label: 'Health Score', style: 'health',
        stats: [
          { label: 'Healthy', value: `${healthy} (${p(healthy, MY.length)})`, icon: CircleCheck, tone: 'green' },
          { label: 'Attention', value: `${attention} (${p(attention, MY.length)})`, icon: CircleAlert, tone: 'amber' },
          { label: 'Critical', value: `${critical} (${p(critical, MY.length)})`, icon: TriangleAlert, tone: 'red' },
        ],
      }],
    },
    {
      title: 'Maintenance Trend', icon: ChartColumn, span: 4, delta: '+12.5%', deltaNote: 'vs. previous 30 days',
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: Math.max(10, MY.length), badge: String(MY.filter((a) => a.nextService && a.nextService <= LIMIT).length), legend: false, height: 190,
        series: [{ name: 'Maintenance Tasks', values: [2, 2, 3, 3, 2, 3, 3, 3, 4, MY.filter((a) => a.nextService && a.nextService <= LIMIT).length], area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'My Top Assets (by Value / Criticality)', icon: Target, span: 4,
      widgets: [{ kind: 'table', columns: [{ label: 'Asset ID' }, { label: 'Asset Name' }, { label: 'Category' }, { label: 'Health' }, { label: 'Status', align: 'center' }], rows: topAssets.map((a) => [a.tag, a.name, a.category, { text: `${a.health}%`, health: a.health, healthTone: (a.health >= 90 ? 'green' : 'amber') as 'green' | 'amber' }, stText(a.status)]) }],
    },
    {
      title: 'Upcoming Maintenance (Next 30 Days)', icon: CalendarDays, span: 4,
      widgets: [{ kind: 'table', columns: [{ label: 'Asset ID' }, { label: 'Asset Name' }, { label: 'Type' }, { label: 'Due Date' }], rows: upcoming.map((a) => [a.tag, a.name, 'Preventive', fmtDate(a.nextService)]) }],
    },
    {
      title: 'My Actions & Notifications', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(issues + my('Under Maintenance')), text: 'assets require attention (issues/alerts)' },
        { icon: CircleAlert, tone: 'amber', strong: n(MY.filter((a) => a.nextService && a.nextService <= LIMIT).length), text: 'maintenance tasks due in next 30 days' },
        { icon: Info, tone: 'blue', strong: n(MY.filter((a) => a.criticality === 'Critical').length), text: 'critical assets in my portfolio' },
        { icon: ArrowLeftRight, tone: 'blue', strong: n(my('Checked Out')), text: 'assets checked out' },
      ] }],
    },
  ],
};
