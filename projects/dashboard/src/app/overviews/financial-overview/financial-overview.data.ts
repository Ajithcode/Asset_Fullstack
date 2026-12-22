import {
  BadgeDollarSign, Bell, Building2, CalendarDays, ChartColumn, ChartColumnIncreasing, ChartLine, CircleAlert, CircleCheck, Coins,
  Database, Info, Layers, Leaf, MapPin, Monitor, Settings, Target, Timer, TriangleAlert, Trophy, Truck, Wrench,
} from 'lucide-angular';
import { SAMPLE_ASSETS, SAMPLE_SITES } from 'shared-ui';
import { OvPage } from '../../ov/board/board.model';
import { FIG, assetLabel, inr, lastMonths, n, p } from '../figures';

const MONTHS = lastMonths(12);

// Maintenance cost is the sum of the sample work orders; the other cost lines are illustrative, sized from it with fixed shares.
const maint = FIG.woCost();
const total = Math.round(maint / 0.39);
const share = (v: number) => Math.round(total * v);
const budget = Math.round(total / 0.928);
const M = (v: number) => Math.round((v / 1e6) * 100) / 100;
const live = SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed');
const valueBySite = SAMPLE_SITES.map((s) => ({ name: `${s.name} (${s.city})`, value: live.filter((a) => a.siteId === s.id).reduce((t, a) => t + a.cost, 0) })).sort((a, b) => b.value - a.value);
const valueByCat = FIG.byCategory.map((c) => ({ name: c.name, value: live.filter((a) => a.category === c.name).reduce((t, a) => t + a.cost, 0) })).sort((a, b) => b.value - a.value);
const eol = live.filter((a) => Date.now() - Date.parse(a.purchaseDate) > 7 * 365.25 * 86_400_000).length;
const topCost = FIG.topCostAssets[0]?.cost || 1;
const dep = Math.round(FIG.assetValue / 8);
const scale = (arr: number[]) => arr.map((v) => M((v / 31.8) * total));

export const FINANCIAL_OVERVIEW: OvPage = {
  crumb: 'Financial Overview',
  title: 'Dashboard – Financial Overview',
  subtitle: 'Asset investment, cost, depreciation, budget and ROI across the asset lifecycle.',
  icon: Database,
  filters: { organization: true, site: true, period: 'Last 12 Months' },
  kpis: [
    { label: 'Total Asset Value', value: inr(FIG.assetValue), icon: Layers, tone: 'purple' },
    { label: 'Net Book Value', value: inr(FIG.bookValue), icon: ChartColumnIncreasing, tone: 'purple' },
    { label: 'Depreciation (YTD)', value: inr(dep), icon: ChartColumn, tone: 'purple' },
    { label: 'Maintenance Cost (YTD)', value: inr(maint), icon: Wrench, tone: 'purple', delta: '-5.7%', good: true },
    { label: 'Opex (YTD)', value: inr(share(0.5)), icon: Database, tone: 'purple', delta: '-4.9%', good: true },
    { label: 'Budget Utilization', value: '92.8%', icon: Target, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Cost by Category (YTD)', icon: Database, span: 4,
      widgets: [{
        kind: 'donut', center: inr(total), centerLabel: 'Total Cost',
        slices: [
          { name: 'Maintenance', value: M(maint), tone: 'purple', text: inr(maint), pct: '(39.0%)' },
          { name: 'Operations', value: M(share(0.239)), tone: 'blue', text: inr(share(0.239)), pct: '(23.9%)' },
          { name: 'Inventory / Spares', value: M(share(0.132)), tone: 'green', text: inr(share(0.132)), pct: '(13.2%)' },
          { name: 'Compliance & Inspection', value: M(share(0.097)), tone: 'amber', text: inr(share(0.097)), pct: '(9.7%)' },
          { name: 'Contracts / AMC', value: M(share(0.088)), tone: 'orange', text: inr(share(0.088)), pct: '(8.8%)' },
          { name: 'Other', value: M(share(0.054)), tone: 'grey', text: inr(share(0.054)), pct: '(5.4%)' },
        ],
      }],
    },
    {
      title: 'Monthly Cost Trend', icon: ChartLine, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: MONTHS, min: 0, max: Math.ceil((M(total) / 12) * 1.5 * 10) / 10, format: 'inrM', yTitle: 'INR (Millions)', badge: inr(Math.round((total / 12) * 1.25)), legend: true, height: 200,
        series: [
          { name: 'Total Cost', values: scale([2.4, 2.5, 2.5, 2.5, 2.6, 2.6, 2.6, 2.7, 2.8, 2.9, 3.0, 3.2]), tone: 'violet' },
          { name: 'Maintenance Cost', values: scale([0.9, 0.9, 0.9, 0.9, 1.0, 0.9, 0.9, 0.9, 1.0, 1.0, 1.0, 1.0]), type: 'line', tone: 'blue' },
        ],
      }],
    },
    {
      title: 'Budget vs Actual (YTD)', icon: BadgeDollarSign, span: 4, ratio: [2, 1],
      widgets: [
        { kind: 'hbars', big: true, rows: [
          { label: 'Budget', value: inr(budget), pct: 100, tone: 'violet' },
          { label: 'Actual', value: inr(total), pct: 93, tone: 'purple' },
        ] },
        { kind: 'badge', value: '92.8%', label: 'Utilization', icon: CircleCheck, tone: 'green' },
      ],
    },
    {
      title: 'Asset Value & Depreciation', icon: ChartColumnIncreasing, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: Array.from({ length: 5 }, (_, i) => String(new Date().getFullYear() - 4 + i)), min: 0, max: Math.ceil(M(FIG.assetValue) / 10) * 10, yTitle: 'INR (Millions)', showValues: true, legend: true, height: 200,
        series: [
          { name: 'Asset Value (NBV)', values: [0.71, 0.79, 0.87, 0.945, 1].map((f) => M(FIG.bookValue * f)), tone: 'purple' },
          { name: 'Depreciation', values: [0.75, 0.8, 0.87, 0.94, 1].map((f) => M(dep * f)), tone: 'violet' },
        ],
      }],
    },
    {
      title: 'Cost by Site', icon: MapPin, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: valueBySite.map((x) => ({ label: x.name, value: `${inr(Math.round(total * (x.value / (FIG.assetValue || 1))))} (${p(x.value, FIG.assetValue)})`, pct: Math.round((x.value / (valueBySite[0].value || 1)) * 100) })) }],
    },
    {
      title: 'Cost by Asset Category', icon: Coins, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: valueByCat.slice(0, 6).map((x, i) => ({ label: x.name, value: `${inr(Math.round(total * (x.value / (FIG.assetValue || 1))))} (${p(x.value, FIG.assetValue)})`, pct: Math.round((x.value / (valueByCat[0].value || 1)) * 100), icon: [Settings, Monitor, Building2, Truck, Wrench, Layers][i] })) }],
    },
    {
      title: 'ROI & Performance', icon: Target, span: 4,
      widgets: [{ kind: 'tiles', items: [
        { icon: ChartColumnIncreasing, label: 'Asset ROI', value: '18.6%', delta: '+2.9 pp', tone: 'purple' },
        { icon: Settings, label: 'Asset Utilization', value: `${FIG.utilization}%`, delta: '+4.1 pp', tone: 'purple' },
        { icon: Timer, label: 'Cost per Asset', value: inr(Math.round(total / FIG.total)), delta: '-6.3%', good: true, tone: 'purple' },
      ] }],
    },
    {
      title: 'Top Cost Drivers', icon: Trophy, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Rank', align: 'center' }, { label: 'Asset / Category' }, { label: 'Maintenance Cost (YTD)', align: 'right' }, { label: '% of Total', align: 'right' }],
        rows: FIG.topCostAssets.map((a, i) => [{ text: '', rank: i + 1 }, assetLabel(a.tag), inr(a.cost), p(a.cost, maint)]),
      }],
    },
    {
      title: 'Financial Alerts & Actions', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: n(FIG.topCostAssets.filter((a) => a.cost / topCost > 0.5).length), text: 'high-cost assets are above budget by > 10%' },
        { icon: CircleAlert, tone: 'amber', strong: n(eol), text: 'assets approaching end of useful life (older than 7 years)' },
        { icon: Info, tone: 'blue', strong: n(FIG.disp.pending + FIG.disp.approved), text: 'disposal requests awaiting approval or execution' },
        { icon: CalendarDays, tone: 'purple', strong: inr(Math.round(budget * 0.035)), text: 'of budget pending approval' },
        { icon: Leaf, tone: 'green', text: `Opportunities to reduce cost by ~${inr(Math.round(total * 0.062))} (6.2%)` },
      ] }],
    },
  ],
};
