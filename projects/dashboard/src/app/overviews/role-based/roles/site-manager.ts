import {
  Bell, Box, Building2, CalendarCheck, CalendarDays, ChartColumn, CircleAlert, CircleCheck, ClipboardCheck, ClipboardList, Gauge, Info,
  Radio, Settings, TriangleAlert, Users, Wrench,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { DAYS, SITES, n, p, siteStats } from './shared';

const SITE = SITES[0];
const X = siteStats(SITE?.id ?? '');
const wos = (st: string) => X.wos.filter((w) => w.status === st).length;
const cats = [...new Set(X.live.map((a) => a.category))].map((c) => ({ name: c, count: X.live.filter((a) => a.category === c).length })).sort((a, b) => b.count - a.count);
const band = (lo: number, hi: number) => X.live.filter((a) => a.health >= lo && a.health < hi).length;
const pmSite = X.wos.filter((w) => w.kind === 'Preventive');

export const SITE_MANAGER: RoleBoard = {
  key: 'site-manager',
  label: 'Site Manager',
  icon: Building2,
  heading: 'Site Manager',
  subtitle: 'Site level view of assets, maintenance, operations, compliance and resource utilization.',
  boardTitle: 'Site Manager Dashboard',
  boardSubtitle: 'Assets, work orders, compliance, inventory and team performance for the selected site.',
  boardImage: true,
  filters: {
    period: 'Last 30 Days', siteIcon: 'pin', siteLabel: 'Site', siteValue: SITE?.name ?? '', refresh: true,
    siteOptions: SITES.map((s) => s.name),
  },
  kpis: [
    { label: 'Total Assets', value: n(X.assets), icon: Box, tone: 'blue' },
    { label: 'Open Work Orders', value: n(X.open), icon: ClipboardList, tone: 'purple' },
    { label: 'PM Compliance', value: p(pmSite.filter((w) => w.status === 'Completed').length, pmSite.length), icon: CalendarCheck, tone: 'blue' },
    { label: 'Site Utilization', value: `${X.util}%`, icon: Gauge, tone: 'purple' },
    { label: 'Operational Issues', value: n(X.issues), icon: TriangleAlert, tone: 'red' },
    { label: 'Site Uptime', value: '0%', icon: Radio, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Work Order Status (Site)', icon: ClipboardList, span: 4,
      widgets: [{
        kind: 'donut', center: n(X.wos.length), centerLabel: 'Work Orders',
        slices: [
          { name: 'Completed', value: wos('Completed'), tone: 'green', pct: `(${p(wos('Completed'), X.wos.length)})` },
          { name: 'In Progress', value: wos('In Progress'), tone: 'blue', pct: `(${p(wos('In Progress'), X.wos.length)})` },
          { name: 'On Hold', value: wos('On Hold'), tone: 'amber', pct: `(${p(wos('On Hold'), X.wos.length)})` },
          { name: 'Open', value: wos('Open'), tone: 'violet', pct: `(${p(wos('Open'), X.wos.length)})` },
        ],
      }],
    },
    {
      title: 'Site – Asset Health', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'gauge', value: X.health, text: `${X.health}%`, label: 'Health Score', style: 'health',
        stats: [
          { label: 'Healthy', value: `${band(70, 101)} (${p(band(70, 101), X.live.length)})`, icon: CircleCheck, tone: 'green' },
          { label: 'Attention', value: `${band(40, 70)} (${p(band(40, 70), X.live.length)})`, icon: CircleAlert, tone: 'amber' },
          { label: 'Critical', value: `${band(0, 40)} (${p(band(0, 40), X.live.length)})`, icon: TriangleAlert, tone: 'red' },
        ],
      }],
    },
    {
      title: 'Maintenance Trend (Site)', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: Math.max(10, X.wos.length), badge: String(X.open), legend: false, height: 190,
        series: [{ name: 'Maintenance Tasks', values: [...DAYS.slice(1).map(() => 0), X.open], area: true, tone: 'purple' }],
      }],
    },
    {
      title: 'Assets by Category (Site)', icon: Settings, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: cats.map((c) => ({ label: c.name, value: `${n(c.count)} (${p(c.count, X.live.length)})`, pct: Math.round((c.count / (cats[0]?.count || 1)) * 100) })) }],
    },
    {
      title: 'Site Team & Task Performance', icon: Users, span: 4,
      widgets: [{ kind: 'tiles', items: [
        { icon: Users, label: 'Site Team', value: String(new Set(X.live.map((a) => a.custodian).filter(Boolean)).size) },
        { icon: ClipboardCheck, label: 'Assigned Tasks', value: n(X.wos.length) },
        { icon: CircleCheck, label: 'On-time Completion', value: p(X.wos.length - X.overdue, X.wos.length) },
      ] }],
    },
    {
      title: 'Site Alerts & Action Items', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(X.overdue), text: 'overdue work orders at this site', chevron: true },
        { icon: CircleAlert, tone: 'amber', strong: n(X.live.filter((a) => a.criticality === 'Critical' && a.status !== 'Active').length), text: 'critical assets require attention', chevron: true },
        { icon: CalendarDays, tone: 'blue', strong: n(X.pmDue), text: 'PM tasks open for this site', chevron: true },
        { icon: Wrench, tone: 'blue', strong: n(X.issues), text: 'assets under maintenance or in repair', chevron: true },
      ] }],
    },
  ],
};
