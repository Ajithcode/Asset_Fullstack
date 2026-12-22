import {
  Activity, Bell, CalendarClock, CalendarDays, ChartColumn, CircleAlert, CircleCheck, CircleX, ClipboardList, Cog, Factory, Hourglass,
  Info, Layers, Package, RefreshCw, Settings, ShieldCheck, Target, TriangleAlert, Users, Workflow, Wrench,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { PRODUCTION_ORDERS } from '../../services/dashboard/module-widgets.data';
import { fmtDate, n, p } from '../figures';

/** Production jobs are the same list as the WIP dashboard (module-widgets.data.ts), so both pages agree. */
const JOBS = PRODUCTION_ORDERS;
const J = JOBS.length;
const jobs = (st: string) => JOBS.filter((o) => o.status === st).length;
const activeJobs = JOBS.filter((o) => o.status === 'In Progress' || o.status === 'On Hold');
const delayed = JOBS.filter((o) => o.schedule === 'Delayed' && o.status !== 'Completed' && o.status !== 'Cancelled').length;
const atRisk = JOBS.filter((o) => o.schedule === 'At Risk' && o.status !== 'Completed' && o.status !== 'Cancelled').length;
const progressAvg = Math.round((activeJobs.reduce((t, o) => t + o.progress, 0) / (activeJobs.length || 1)) * 10) / 10;
const tone = (st: string) => (st === 'Completed' ? 'green' : st === 'On Hold' ? 'amber' : st === 'Not Started' ? 'grey' : 'blue') as 'green' | 'amber' | 'grey' | 'blue';
const dueSoon = JOBS.filter((o) => o.status !== 'Completed' && o.status !== 'Cancelled').sort((a, b) => (a.dueDate ?? '').localeCompare(b.dueDate ?? '')).slice(0, 5);

export const WIP_OPERATIONS_OVERVIEW: OvPage = {
  crumb: 'WIP / Operations Overview',
  title: 'Dashboard – WIP / Operations Overview',
  subtitle: 'Real-time view of work-in-progress, production, resources, compliance and operations performance.',
  icon: Factory,
  filters: { organization: true, site: true, period: 'Last 30 Days' },
  kpis: [
    { label: 'Total Jobs', value: n(J), icon: ClipboardList, tone: 'purple', delta: '+8.7%' },
    { label: 'Active Jobs (WIP)', value: n(activeJobs.length), icon: Layers, tone: 'purple', suffix: `(${p(activeJobs.length, J)})`, suffixTone: 'blue' },
    { label: 'Completed Jobs', value: n(jobs('Completed')), icon: CircleCheck, tone: 'green', suffix: `(${p(jobs('Completed'), J)})` },
    { label: 'Delayed Jobs', value: n(delayed), icon: Hourglass, tone: 'red', suffix: `(${p(delayed, J)})` },
    { label: 'Overall WIP Progress', value: `${progressAvg}%`, icon: Cog, tone: 'purple', delta: '+6.4%' },
    { label: 'On-Time Completion', value: '93.2%', icon: Target, tone: 'purple', delta: '+2.9%' },
  ],
  panels: [
    {
      title: 'WIP Status (Jobs)', icon: Activity, span: 4,
      widgets: [{
        kind: 'donut', center: n(J), centerLabel: 'Jobs',
        slices: ([['Completed', 'green'], ['In Progress', 'blue'], ['On Hold', 'amber'], ['Not Started', 'grey'], ['Cancelled', 'red']] as [string, 'green' | 'blue' | 'amber' | 'grey' | 'red'][]).map(([st, t]) => ({ name: st, value: jobs(st), tone: t, pct: `(${p(jobs(st), J)})` })),
      }],
    },
    {
      title: 'Production Output & Target', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: ['W1', 'W2', 'W3', 'W4', 'W5', 'W6'], min: 0, max: 10000, rightMin: 60, rightMax: 100,
        rightFormat: 'pct', legend: true, height: 200, badge: '94.5%',
        series: [
          { name: 'Actual Output', values: [4400, 4900, 5100, 5400, 5900, 6300], tone: 'purple' },
          { name: 'Target Output', values: [5000, 5500, 5700, 6000, 6500, 6900], tone: 'violet' },
          { name: 'Achievement', values: [84, 86, 89, 87.5, 91, 94.5], type: 'line', axis: 'right', tone: 'blue' },
        ],
      }],
    },
    {
      title: 'Resource Utilization', icon: Users, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [
        { label: 'Machines', value: '87.6%', pct: 87.6 },
        { label: 'Technicians', value: '82.1%', pct: 82.1 },
        { label: 'Workstations', value: '78.4%', pct: 78.4 },
        { label: 'Tools & Fixtures', value: '76.8%', pct: 76.8 },
      ] }],
    },
    {
      title: 'WIP by Process Stage', icon: Workflow, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: ([['Not Started', 0, 0], ['Setup / Preparation', 1, 24], ['In Production', 25, 59], ['Quality Check', 60, 84], ['Final Assembly', 85, 99]] as [string, number, number][]).map(([label, lo, hi]) => { const c = JOBS.filter((o) => o.status !== 'Completed' && o.status !== 'Cancelled' && o.progress >= lo && o.progress <= hi).length; return { label, value: String(c), pct: Math.round((c / (JOBS.filter((o) => o.status !== 'Completed' && o.status !== 'Cancelled').length || 1)) * 100) }; }) }],
    },
    {
      title: 'Job Progress by Product / Order', icon: Package, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Job / Order No.' }, { label: 'Product / Item' }, { label: 'Progress' }, { label: 'Status', align: 'center' }],
        rows: JOBS.filter((o) => o.status !== 'Cancelled').slice(0, 5).map((o) => [o.orderNo ?? '', o.product ?? '', { text: `${o.progress}%`, progress: o.progress, ...(o.progress === 100 ? { progressTone: 'green' as const } : {}) }, { text: o.schedule === 'Delayed' && o.status !== 'Completed' ? 'Delayed' : o.status, status: o.schedule === 'Delayed' && o.status !== 'Completed' ? 'red' as const : tone(o.status) }]),
      }],
    },
    {
      title: 'Quality & Compliance', icon: ShieldCheck, span: 4, ratio: [1, 1],
      widgets: [
        { kind: 'gauge', value: 98.2, text: '98.2%', label: 'Quality Score', style: 'health' },
        { kind: 'stats', rows: [
          { label: 'Passed', value: '7,462 (98.2%)', icon: CircleCheck, tone: 'green' },
          { label: 'Rework', value: '108 (1.4%)', icon: CircleAlert, tone: 'amber' },
          { label: 'Rejected', value: '30 (0.4%)', icon: CircleX, tone: 'red' },
        ] },
      ],
    },
    {
      title: 'Operational KPIs', icon: ChartColumn, span: 4,
      widgets: [{ kind: 'tiles', cols: 2, inline: true, items: [
        { icon: Factory, label: 'Throughput', value: '7,840 units', delta: '+7.1%' },
        { icon: RefreshCw, label: 'Cycle Time', value: '4.8 hrs', delta: '-6.3%', good: true },
        { icon: CalendarClock, label: 'WIP Aging (Avg)', value: '2.6 days', delta: '-18.8%', good: true },
        { icon: Settings, label: 'OEE', value: '86.9%', delta: '+4.2%' },
      ] }],
    },
    {
      title: 'Upcoming / At-Risk Jobs', icon: CalendarDays, span: 4, viewAll: true,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Job / Order No.' }, { label: 'Product / Item' }, { label: 'Due Date' }, { label: 'Priority', align: 'center' }],
        rows: dueSoon.map((o) => [o.orderNo ?? '', o.product ?? '', fmtDate(o.dueDate ?? ''), { text: o.schedule === 'Delayed' ? 'High' : o.schedule === 'At Risk' ? 'Medium' : 'Low', pill: (o.schedule === 'Delayed' ? 'red' : o.schedule === 'At Risk' ? 'amber' : 'green') as 'red' | 'amber' | 'green' }]),
      }],
    },
    {
      title: 'Alerts & Actions', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(delayed), text: `jobs are delayed (${p(delayed, J)} of total)` },
        { icon: CircleAlert, tone: 'amber', strong: n(jobs('On Hold')), text: 'jobs are on hold (requires action)' },
        { icon: Info, tone: 'blue', strong: n(atRisk), text: 'jobs at risk of missing target (next 7 days)' },
        { icon: Wrench, tone: 'purple', strong: '3', text: 'critical resources are over 90% utilization' },
        { icon: CalendarDays, tone: 'purple', strong: '5', text: 'jobs due for quality re-inspection' },
      ] }],
    },
  ],
};
