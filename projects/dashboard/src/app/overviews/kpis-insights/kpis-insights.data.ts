import {
  Activity, Award, BadgeDollarSign, Box, ChartColumnIncreasing, ClipboardCheck, Coins, Layers, Package, Radio, Settings,
  ShieldCheck, Sparkles, Square, Target, Timer, TriangleAlert, Trophy, Wrench, Settings2,
} from 'lucide-angular';
import type { SampleAsset, SampleSite } from 'shared-ui';
import { OvPage } from '../../ov/board/board.model';
import { FIG, inr, lastMonths, n, p } from '../figures';

const pmPct = p(FIG.pmCompleted, FIG.pmTotal);
const inspPass = p(FIG.insp.completed - FIG.inspFail, FIG.insp.completed);
/** Sources for the health and site panels. Empty until the dashboard APIs are connected (no sample data). */
const ASSETS: SampleAsset[] = [];
const SITES: SampleSite[] = [];
const rated = ASSETS.filter((a) => a.status !== 'Disposed');
const band = (lo: number, hi: number) => rated.filter((a) => a.health >= lo && a.health < hi).length;
const siteRows = SITES.map((s) => {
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
    { label: 'Asset Health', value: `${FIG.avgHealth}%`, icon: Activity, tone: 'purple' },
    { label: 'Maintenance SLA', value: pmPct, icon: Wrench, tone: 'purple' },
    { label: 'Inspection Compliance', value: inspPass, icon: ShieldCheck, tone: 'purple' },
    { label: 'Operational Efficiency', value: '0%', icon: Settings2, tone: 'purple' },
    { label: 'Asset Utilization', value: `${FIG.utilization}%`, icon: Layers, tone: 'purple' },
    { label: 'Overall Compliance', value: '0%', icon: Award, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Key Performance Indicators', icon: Target, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'KPI' }, { label: 'Current', align: 'right' }, { label: 'Target', align: 'right' }, { label: 'Status', align: 'center' }],
        rows: [
          ['PM Compliance', pmPct, '≥ 80.0%', ok],
          ['Inspection Pass Rate', inspPass, '≥ 85.0%', ok],
          ['Cost per Asset (INR)', n(FIG.total ? Math.round(FIG.woCost() / FIG.total) : 0), '≤ 6,000', ok],
        ],
      }],
    },
    {
      title: 'KPI Trends (Last 6 Months)', icon: ChartColumnIncreasing, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: lastMonths(6), min: 0, max: 100, format: 'pct', badge: `${FIG.avgHealth}%`, legend: true, height: 210,
        series: [
          { name: 'Asset Health', values: [0, 0, 0, 0, 0, FIG.avgHealth], tone: 'purple' },
          { name: 'Maintenance SLA', values: [0, 0, 0, 0, 0, 0], tone: 'blue' },
          { name: 'Operational Efficiency', values: [0, 0, 0, 0, 0, 0], tone: 'green', area: true },
        ],
      }],
    },
    {
      title: 'Top Insights (AI Generated)', icon: Sparkles, span: 4,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'amber', soft: true, text: `Focus on ${FIG.wo.overdue} overdue work orders and ${FIG.insp.overdue} overdue inspections.` },
      ] }],
    },
    {
      title: 'Performance by Module', icon: ChartColumnIncreasing, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [
        { label: 'Assets', value: `${FIG.avgHealth}%`, pct: FIG.avgHealth, icon: Box },
        { label: 'Maintenance', value: pmPct, pct: FIG.pmTotal ? (FIG.pmCompleted / FIG.pmTotal) * 100 : 0, icon: Wrench },
        { label: 'Inspection', value: inspPass, pct: FIG.insp.completed ? ((FIG.insp.completed - FIG.inspFail) / FIG.insp.completed) * 100 : 0, icon: ClipboardCheck },
        { label: 'Inventory', value: '0%', pct: 0, icon: Package },
        { label: 'WIP / Operations', value: '0%', pct: 0, icon: Settings },
        { label: 'IoT & Tracking', value: '0%', pct: 0, icon: Radio },
        { label: 'Compliance', value: '0%', pct: 0, icon: ShieldCheck },
      ] }],
    },
    {
      title: 'SLA Performance', icon: Timer, span: 4,
      widgets: [{
        kind: 'donut', center: '0%', centerLabel: 'SLA Adherence',
        slices: [
          { name: 'Within SLA', value: 0, tone: 'green', text: '0%', pct: '' },
          { name: 'At Risk', value: 0, tone: 'amber', text: '0%', pct: '' },
          { name: 'Breached', value: 0, tone: 'red', text: '0%', pct: '' },
        ],
      }],
    },
    {
      title: 'Cost & Value Insights', icon: Coins, span: 4,
      widgets: [{ kind: 'tiles', items: [
        { icon: BadgeDollarSign, label: 'Maintenance Cost (YTD)', value: inr(FIG.woCost()), tone: 'purple' },
        { icon: Layers, label: 'Net Book Value (Assets)', value: inr(FIG.bookValue), tone: 'purple' },
        { icon: ChartColumnIncreasing, label: 'Asset ROI', value: '0%', tone: 'purple' },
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
      ] }],
    },
  ],
};
