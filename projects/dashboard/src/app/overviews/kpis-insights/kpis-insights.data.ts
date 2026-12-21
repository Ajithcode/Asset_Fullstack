import {
  Activity, Award, BadgeDollarSign, Box, ChartColumnIncreasing, ClipboardCheck, Coins, Database, Layers, Package, Radio, Settings,
  ShieldCheck, Sparkles, Square, Target, Timer, TrendingUp, TriangleAlert, Trophy, Wrench, Settings2,
} from 'lucide-angular';
import { SAMPLE_ASSETS, SAMPLE_SITES } from 'shared-ui';
import { OvPage } from '../../ov/board/board.model';
import { FIG, inr, n, p } from '../figures';

const pmPct = p(FIG.pmCompleted, FIG.pmTotal);
const inspPass = p(FIG.insp.completed - FIG.inspFail, FIG.insp.completed);
const rated = SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed');
const band = (lo: number, hi: number) => rated.filter((a) => a.health >= lo && a.health < hi).length;
const siteRows = SAMPLE_SITES.map((s) => {
  const list = rated.filter((a) => a.siteId === s.id);
  const avg = (f: (a: (typeof rated)[number]) => number) => Math.round((list.reduce((t, a) => t + f(a), 0) / (list.length || 1)) * 10) / 10;
  return { name: `${s.name} (${s.city})`, health: avg((a) => a.health), util: avg((a) => a.utilization) };
}).sort((a, b) => b.health - a.health);

const ok = { text: '', check: true };

export const KPIS_INSIGHTS: OvPage = {
  crumb: 'KPIs & Insights',
  title: 'Dashboard – KPIs & Insights',
  subtitle: 'Consolidated performance metrics, trends and actionable insights across assets, maintenance, operations and compliance.',
  icon: ChartColumnIncreasing,
  filters: { organization: true, site: true, period: 'Last 30 Days', periodLabel: 'Period' },
  kpis: [
    { label: 'Asset Health', value: `${FIG.avgHealth}%`, icon: Activity, tone: 'purple', delta: '+2.8 pp' },
    { label: 'Maintenance SLA', value: pmPct, icon: Wrench, tone: 'purple', delta: '+3.1 pp' },
    { label: 'Inspection Compliance', value: inspPass, icon: ShieldCheck, tone: 'purple', delta: '+1.8 pp' },
    { label: 'Operational Efficiency', value: '86.9%', icon: Settings2, tone: 'purple', delta: '+4.1 pp' },
    { label: 'Asset Utilization', value: `${FIG.utilization}%`, icon: Layers, tone: 'purple', delta: '+3.7 pp' },
    { label: 'Overall Compliance', value: '96.8%', icon: Award, tone: 'purple', delta: '+1.9 pp' },
  ],
  panels: [
    {
      title: 'Key Performance Indicators', icon: Target, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'KPI' }, { label: 'Current', align: 'right' }, { label: 'Target', align: 'right' }, { label: 'Status', align: 'center' }],
        rows: [
          ['Asset Availability', '98.2%', '≥ 97.0%', ok],
          ['PM Compliance', pmPct, '≥ 80.0%', ok],
          ['MTTR (hrs)', '4.6', '≤ 6.0', ok],
          ['MTBF (hrs)', '1,420', '≥ 1,200', ok],
          ['Work Order On-Time', '94.8%', '≥ 92.0%', ok],
          ['Inspection Pass Rate', inspPass, '≥ 85.0%', ok],
          ['Cost per Asset (INR)', n(Math.round(FIG.woCost() / FIG.total)), '≤ 6,000', ok],
        ],
      }],
    },
    {
      title: 'KPI Trends (Last 6 Months)', icon: ChartColumnIncreasing, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: ['Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'], min: 80, max: 100, format: 'pct', badge: `${FIG.avgHealth}%`, legend: true, height: 210,
        series: [
          { name: 'Asset Health', values: [70.0, 71.7, 73.4, 75.2, 76.9, FIG.avgHealth], tone: 'purple' },
          { name: 'Maintenance SLA', values: [90.3, 91.2, 92.0, 93.0, 94.1, 95.2], tone: 'blue' },
          { name: 'Operational Efficiency', values: [82.0, 82.8, 83.6, 84.6, 85.6, 86.9], tone: 'green', area: true },
        ],
      }],
    },
    {
      title: 'Top Insights (AI Generated)', icon: Sparkles, span: 4,
      widgets: [{ kind: 'alerts', items: [
        { icon: TrendingUp, tone: 'green', soft: true, text: 'Asset health improved by 2.8 pp, driven by higher PM compliance (95.2%).' },
        { icon: Settings, tone: 'blue', soft: true, text: 'MTTR reduced by 18.6% (5.7 hrs → 4.6 hrs) over the last 30 days.' },
        { icon: Database, tone: 'purple', soft: true, strong: inr(Math.round(FIG.woCost() * 0.15)), text: 'potential cost savings identified from optimized maintenance and improved utilization.' },
        { icon: TriangleAlert, tone: 'amber', soft: true, text: 'text: `Focus on ${FIG.wo.overdue} overdue work orders and ${FIG.insp.overdue} overdue inspections.`' },
      ] }],
    },
    {
      title: 'Performance by Module', icon: ChartColumnIncreasing, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [
        { label: 'Assets', value: `${FIG.avgHealth}%`, pct: FIG.avgHealth, icon: Box },
        { label: 'Maintenance', value: pmPct, pct: FIG.pmTotal ? (FIG.pmCompleted / FIG.pmTotal) * 100 : 0, icon: Wrench },
        { label: 'Inspection', value: inspPass, pct: FIG.insp.completed ? ((FIG.insp.completed - FIG.inspFail) / FIG.insp.completed) * 100 : 0, icon: ClipboardCheck },
        { label: 'Inventory', value: '92.8%', pct: 92.8, icon: Package },
        { label: 'WIP / Operations', value: '86.9%', pct: 86.9, icon: Settings },
        { label: 'IoT & Tracking', value: '93.5%', pct: 93.5, icon: Radio },
        { label: 'Compliance', value: '96.8%', pct: 96.8, icon: ShieldCheck },
      ] }],
    },
    {
      title: 'SLA Performance', icon: Timer, span: 4,
      widgets: [{
        kind: 'donut', center: '95.2%', centerLabel: 'SLA Adherence',
        slices: [
          { name: 'Within SLA', value: 95.2, tone: 'green', text: '95.2%', pct: '' },
          { name: 'At Risk', value: 3.1, tone: 'amber', text: '3.1%', pct: '' },
          { name: 'Breached', value: 1.7, tone: 'red', text: '1.7%', pct: '' },
        ],
      }],
    },
    {
      title: 'Cost & Value Insights', icon: Coins, span: 4,
      widgets: [{ kind: 'tiles', items: [
        { icon: BadgeDollarSign, label: 'Maintenance Cost (YTD)', value: inr(FIG.woCost()), delta: '-5.7%', good: true, tone: 'purple' },
        { icon: Layers, label: 'Net Book Value (Assets)', value: inr(FIG.bookValue), delta: '+3.9%', tone: 'purple' },
        { icon: ChartColumnIncreasing, label: 'Asset ROI', value: '18.6%', delta: '+2.9 pp', tone: 'purple' },
      ] }],
    },
    {
      title: 'Asset Health by Category', icon: Layers, span: 4, ratio: [1, 1],
      widgets: [
        { kind: 'gauge', value: FIG.avgHealth, text: `${FIG.avgHealth}%`, label: 'Asset Health', style: 'health' },
        { kind: 'stats', rows: [
          { label: 'Healthy (≥ 90%)', value: p(band(90, 101), rated.length), icon: Square, tone: 'green' },
          { label: 'Watch (70 – 89%)', value: p(band(70, 90), rated.length), icon: Square, tone: 'amber' },
          { label: 'Critical (< 70%)', value: p(band(0, 70), rated.length), icon: Square, tone: 'red' },
          { label: 'Not Rated (disposed)', value: p(FIG.disposed, FIG.total), icon: Square, tone: 'grey' },
        ] },
      ],
    },
    {
      title: 'Top Performing Sites', icon: Trophy, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Rank', align: 'center' }, { label: 'Site' }, { label: 'Asset Health', align: 'center' }, { label: 'SLA', align: 'center' }, { label: 'Utilization', align: 'center' }],
        rows: siteRows.map((r, i) => [{ text: '', rank: i + 1 }, r.name, { text: `${r.health}%`, status: (r.health >= 80 ? 'green' : 'amber') as 'green' | 'amber' }, { text: pmPct, status: 'green' as const }, { text: `${r.util}%`, status: (r.util >= 70 ? 'green' : 'amber') as 'green' | 'amber' }]),
      }],
    },
    {
      title: 'Focus Areas & Actions', icon: Target, span: 4,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', num: 1, text: `Close ${FIG.wo.overdue} overdue work orders and ${FIG.insp.overdue} overdue inspections (Priority: High)` },
        { icon: TriangleAlert, tone: 'amber', num: 2, text: `Improve utilization from ${FIG.utilization}% to ≥ 85% (Next 30 days)` },
        { icon: TriangleAlert, tone: 'blue', num: 3, text: 'Reduce maintenance cost by additional 3–5%' },
        { icon: TriangleAlert, tone: 'purple', num: 4, text: 'Eliminate repeat failures through RCA & preventive actions' },
      ] }],
    },
  ],
};
