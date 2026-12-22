import {
  BadgeDollarSign, Bell, Building2, CalendarDays, ChartColumn, ChartColumnIncreasing, ChartLine, CircleAlert, CircleCheck, Coins,
  Database, Info, Layers, MapPin, Monitor, Settings, Target, Timer, TriangleAlert, Trophy, Truck, Wrench,
} from 'lucide-angular';
import { OvPage } from '../../ov/board/board.model';
import { FIG, assetLabel, inr, lastMonths, n, p } from '../figures';

const MONTHS = lastMonths(12);

// Costs come from the work orders behind FIG; the other cost lines, budget and per-site / per-category values stay empty
// until the finance APIs are connected to this board.
const maint = FIG.woCost();
const total = maint;
const budget = 0;
const M = (v: number) => Math.round((v / 1e6) * 100) / 100;
const valueBySite: { name: string; value: number }[] = [];
const valueByCat: { name: string; value: number }[] = [];
const eol = 0;
const topCost = FIG.topCostAssets[0]?.cost || 1;
const dep = 0;
const zeros = (len: number) => Array.from({ length: len }, () => 0);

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
    { label: 'Maintenance Cost (YTD)', value: inr(maint), icon: Wrench, tone: 'purple' },
    { label: 'Opex (YTD)', value: inr(0), icon: Database, tone: 'purple' },
    { label: 'Budget Utilization', value: p(total, budget), icon: Target, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Cost by Category (YTD)', icon: Database, span: 4,
      widgets: [{
        kind: 'donut', center: inr(total), centerLabel: 'Total Cost',
        slices: [
          { name: 'Maintenance', value: M(maint), tone: 'purple', text: inr(maint), pct: `(${p(maint, total)})` },
          { name: 'Operations', value: 0, tone: 'blue', text: inr(0), pct: '(0%)' },
          { name: 'Inventory / Spares', value: 0, tone: 'green', text: inr(0), pct: '(0%)' },
          { name: 'Compliance & Inspection', value: 0, tone: 'amber', text: inr(0), pct: '(0%)' },
          { name: 'Contracts / AMC', value: 0, tone: 'orange', text: inr(0), pct: '(0%)' },
          { name: 'Other', value: 0, tone: 'grey', text: inr(0), pct: '(0%)' },
        ],
      }],
    },
    {
      title: 'Monthly Cost Trend', icon: ChartLine, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: MONTHS, min: 0, max: Math.ceil((M(total) / 12) * 1.5 * 10) / 10 || 1, format: 'inrM', yTitle: 'INR (Millions)', legend: true, height: 200,
        series: [
          { name: 'Total Cost', values: zeros(MONTHS.length), tone: 'violet' },
          { name: 'Maintenance Cost', values: zeros(MONTHS.length), type: 'line', tone: 'blue' },
        ],
      }],
    },
    {
      title: 'Budget vs Actual (YTD)', icon: BadgeDollarSign, span: 4, ratio: [2, 1],
      widgets: [
        { kind: 'hbars', big: true, rows: [
          { label: 'Budget', value: inr(budget), pct: budget ? 100 : 0, tone: 'violet' },
          { label: 'Actual', value: inr(total), pct: budget ? Math.round((total / budget) * 100) : 0, tone: 'purple' },
        ] },
        { kind: 'badge', value: p(total, budget), label: 'Utilization', icon: CircleCheck, tone: 'green' },
      ],
    },
    {
      title: 'Asset Value & Depreciation', icon: ChartColumnIncreasing, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: Array.from({ length: 5 }, (_, i) => String(new Date().getFullYear() - 4 + i)), min: 0, max: Math.ceil(M(FIG.assetValue) / 10) * 10 || 10, yTitle: 'INR (Millions)', showValues: true, legend: true, height: 200,
        series: [
          { name: 'Asset Value (NBV)', values: zeros(5), tone: 'purple' },
          { name: 'Depreciation', values: zeros(5), tone: 'violet' },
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
        { icon: ChartColumnIncreasing, label: 'Asset ROI', value: '0%', tone: 'purple' },
        { icon: Settings, label: 'Asset Utilization', value: `${FIG.utilization}%`, tone: 'purple' },
        { icon: Timer, label: 'Cost per Asset', value: inr(FIG.total ? Math.round(total / FIG.total) : 0), tone: 'purple' },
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
        { icon: CalendarDays, tone: 'purple', strong: inr(0), text: 'of budget pending approval' },
              ] }],
    },
  ],
};
