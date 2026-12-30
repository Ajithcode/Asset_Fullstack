import {
  BadgeDollarSign, Bell, ChartColumn, ChartColumnIncreasing, ChartLine, CircleCheck, Coins,
  Database, Layers, MapPin, Settings, Target, Timer, Trophy, Wrench,
} from 'lucide-angular';
import { ChartWidget, OvKpi, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { DASH, alertItem, assetText, bar, day, kpiDelta, money, num, pct, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/financial-overview (FinancialOverviewResponse) =====
interface Kpi { value: number | null; unit: string; change?: number | null; changeUnit?: string | null; higherIsBetter?: boolean }
interface Amount { key: string; name: string; amount: number; percent: number }
/** Rows of /assets (FinancialAssetRow) */
interface AssetRow {
  assetId: string | null; assetTag: string | null; assetName: string | null; category: string | null; site: string | null; budget: number | null; actual: number | null;
  overBudgetPercent: number | null; purchaseDate: string | null; lifeYears: number | null; endOfLife: string | null; netBookValue: number | null;
}
/** Rows of /costs (FinancialCostRow) */
interface CostRow {
  category: string; id: string; reference: string | null; title: string | null; date: string; amount: number; assetId: string | null; assetTag: string | null;
  assetName: string | null; site: string | null;
}
/** Rows of /disposals (FinancialDisposalRow) */
interface DisposalRow {
  id: string; requestNumber: string | null; title: string | null; status: string; requestedAt: string | null; expectedAt: string | null; assets: number;
  cost: number | null; bookValue: number | null; currency: string | null;
}
export interface FinancialOverviewDto {
  currency: string | null;
  cards: { totalAssetValue: Kpi; netBookValue: Kpi; depreciation: Kpi; maintenanceCost: Kpi; opex: Kpi; budgetUtilization: Kpi };
  costByCategory: { total: number; items: Amount[] };
  monthlyTrend: { month: string; label: string; totalCost: number; maintenanceCost: number }[];
  budget: { budget: number; actual: number; utilization: number | null };
  assetValueByYear: { year: number; netBookValue: number; depreciation: number }[];
  costBySite: Amount[];
  costByAssetCategory: Amount[];
  performance: { assetRoi: Kpi; assetUtilization: Kpi; costPerAsset: Kpi };
  topCostDrivers: { rank: number; assetId: string | null; assetTag: string | null; assetName: string | null; category: string | null; maintenanceCost: number; percent: number }[];
  alerts: { key: string; severity: string; count: number | null; amount: number | null; message: string }[];
  assetsNotDepreciated: number;
  assetsWithoutCost: number;
  otherCurrencies: { currency: string; assets: number; assetValue: number; cost: number }[];
}

const CATEGORY_TONES: Record<string, Tone> = { maintenance: 'purple', operations: 'blue', inventory: 'green', compliance: 'amber', contracts: 'orange', other: 'grey' };
const CATEGORY_ICONS = [Settings, Wrench, Layers, Database, Coins, ChartColumn];

/** Amount axis: millions when the largest figure reaches a million, else plain amounts */
function scale(max: number, currency: string | null): Pick<ChartWidget, 'format' | 'yTitle'> & { div: number } {
  const unit = currency ? `${currency} ` : '';
  return max >= 1e6 ? { div: 1e6, format: 'inrM', yTitle: `${unit}(Millions)` } : { div: 1, format: 'k', yTitle: unit.trim() };
}

export function buildFinancialOverview(d: FinancialOverviewDto | null, ctx: OvCtx): OvPage {
  const cur = d?.currency ?? null;
  const c = d?.cards;
  const card = (k: Kpi | undefined): Pick<OvKpi, 'value' | 'delta' | 'good'> => ({
    value: k?.unit === '%' ? pct(k?.value) : money(k?.value ?? (k ? null : 0), cur), ...kpiDelta(k),
  });
  const cats = d?.costByCategory;
  const months = d?.monthlyTrend ?? [];
  const mScale = scale(Math.max(0, ...months.map((m) => m.totalCost)), cur);
  const years = d?.assetValueByYear ?? [];
  const yScale = scale(Math.max(0, ...years.map((y) => Math.max(y.netBookValue, y.depreciation))), cur);
  const b = d?.budget;
  const budgetMax = Math.max(b?.budget ?? 0, b?.actual ?? 0);
  const sites = d?.costBySite ?? [];
  const siteMax = Math.max(0, ...sites.map((s) => s.amount));
  const assetCats = d?.costByAssetCategory ?? [];
  const assetCatMax = Math.max(0, ...assetCats.map((s) => s.amount));
  const perf = d?.performance;
  const period = ctx.periodLabel || 'Last 12 Months';

  const openAssets = (view: 'over-budget' | 'end-of-life') =>
    ctx.list({
      title: view === 'over-budget' ? 'Assets over Budget' : 'Assets Approaching End of Life', path: 'assets', params: { view },
      columns: view === 'over-budget'
        ? [{ label: 'Asset' }, { label: 'Category' }, { label: 'Site' }, { label: 'Budget', align: 'right' }, { label: 'Actual', align: 'right' }, { label: 'Over Budget', align: 'right' }]
        : [{ label: 'Asset' }, { label: 'Category' }, { label: 'Site' }, { label: 'Purchased' }, { label: 'Useful Life', align: 'right' }, { label: 'End of Life' }, { label: 'Net Book Value', align: 'right' }],
      row: (a: AssetRow) => view === 'over-budget'
        ? [assetText(a.assetName, a.assetTag), a.category ?? DASH, a.site ?? DASH, money(a.budget, cur), money(a.actual, cur), { text: pct(a.overBudgetPercent), tone: 'red' as const }]
        : [assetText(a.assetName, a.assetTag), a.category ?? DASH, a.site ?? DASH, day(a.purchaseDate), a.lifeYears != null ? `${num(a.lifeYears)} yrs` : DASH, day(a.endOfLife), money(a.netBookValue, cur)],
    });
  const openDisposals = () =>
    ctx.list({
      title: 'Disposal Requests', path: 'disposals',
      columns: [{ label: 'Request No.' }, { label: 'Title' }, { label: 'Status', align: 'center' }, { label: 'Requested' }, { label: 'Expected' }, { label: 'Assets', align: 'right' }, { label: 'Book Value', align: 'right' }],
      row: (r: DisposalRow) => [r.requestNumber ?? r.id, r.title ?? DASH, { text: r.status, status: 'amber' as const }, day(r.requestedAt), day(r.expectedAt), num(r.assets), money(r.bookValue, r.currency ?? cur)],
    });
  /** The cost records behind the figures: /costs?view=all (or one category key) */
  const openCosts = (view = 'all', name = 'All Categories') =>
    ctx.list({
      title: `Costs – ${name}`, path: 'costs', params: { view },
      columns: [{ label: 'Date' }, { label: 'Category' }, { label: 'Reference' }, { label: 'Title' }, { label: 'Asset' }, { label: 'Site' }, { label: 'Amount', align: 'right' }],
      row: (r: CostRow) => [day(r.date), r.category ?? DASH, r.reference ?? r.id, r.title ?? DASH, assetText(r.assetName, r.assetTag), r.site ?? DASH, money(r.amount, cur)],
    });
  /** Alert key → its list: over-budget (and savings, its money) and end-of-life open /assets, disposals opens /disposals */
  const openAlert = (key: string): (() => void) | undefined =>
    key === 'over-budget' || key === 'savings' ? () => openAssets('over-budget')
    : key === 'end-of-life' ? () => openAssets('end-of-life')
    : key === 'disposals' ? () => openDisposals()
    : undefined;

  return {
    crumb: 'Financial Overview',
    title: 'Dashboard – Financial Overview',
    subtitle: 'Asset investment, cost, depreciation, budget and ROI across the asset lifecycle.',
    icon: Database,
    filters: { organization: true, site: true, period },
    kpis: [
      { label: 'Total Asset Value', icon: Layers, tone: 'purple', ...card(c?.totalAssetValue) },
      { label: 'Net Book Value', icon: ChartColumnIncreasing, tone: 'purple', ...card(c?.netBookValue) },
      { label: 'Depreciation', icon: ChartColumn, tone: 'purple', ...card(c?.depreciation) },
      { label: 'Maintenance Cost', icon: Wrench, tone: 'purple', ...card(c?.maintenanceCost) },
      { label: 'Opex', icon: Database, tone: 'purple', ...card(c?.opex) },
      { label: 'Budget Utilization', icon: Target, tone: 'purple', ...card(c?.budgetUtilization) },
    ],
    panels: [
      {
        title: `Cost by Category (${period})`, icon: Database, span: 4, viewAll: true, onViewAll: () => openCosts(),
        widgets: [{
          kind: 'donut', center: money(cats?.total ?? 0, cur), centerLabel: 'Total Cost',
          slices: (cats?.items ?? []).map((s) => ({ name: s.name, value: s.amount, tone: CATEGORY_TONES[s.key] ?? 'grey', text: money(s.amount, cur), pct: share(s.percent) })),
        }],
      },
      {
        title: 'Monthly Cost Trend', icon: ChartLine, span: 4,
        widgets: [{
          kind: 'chart', mark: 'bar', labels: months.map((m) => m.label), min: 0, format: mScale.format, yTitle: mScale.yTitle, legend: true, height: 200,
          series: [
            { name: 'Total Cost', values: months.map((m) => m.totalCost / mScale.div), tone: 'violet' },
            { name: 'Maintenance Cost', values: months.map((m) => m.maintenanceCost / mScale.div), type: 'line', tone: 'blue' },
          ],
        }],
      },
      {
        title: 'Budget vs Actual', icon: BadgeDollarSign, span: 4, ratio: [2, 1],
        widgets: [
          { kind: 'hbars', big: true, rows: [
            { label: 'Budget', value: money(b?.budget ?? 0, cur), pct: bar(b?.budget ?? 0, budgetMax), tone: 'violet' },
            { label: 'Actual', value: money(b?.actual ?? 0, cur), pct: bar(b?.actual ?? 0, budgetMax), tone: 'purple' },
          ] },
          { kind: 'badge', value: pct(b?.utilization), label: 'Utilization', icon: CircleCheck, tone: (b?.utilization ?? 0) > 100 ? 'red' : 'green' },
        ],
      },
      {
        title: 'Asset Value & Depreciation', icon: ChartColumnIncreasing, span: 4,
        widgets: [{
          kind: 'chart', mark: 'bar', labels: years.map((y) => String(y.year)), min: 0, format: yScale.format, yTitle: yScale.yTitle, showValues: true, legend: true, height: 200,
          series: [
            { name: 'Asset Value (NBV)', values: years.map((y) => y.netBookValue / yScale.div), tone: 'purple' },
            { name: 'Depreciation', values: years.map((y) => y.depreciation / yScale.div), tone: 'violet' },
          ],
        }],
      },
      {
        title: 'Cost by Site', icon: MapPin, span: 4,
        widgets: [{ kind: 'hbars', ramp: true, rows: sites.map((s) => ({ label: s.name, value: `${money(s.amount, cur)} ${share(s.percent)}`, pct: bar(s.amount, siteMax) })) }],
      },
      {
        title: 'Cost by Asset Category', icon: Coins, span: 4,
        widgets: [{ kind: 'hbars', ramp: true, rows: assetCats.slice(0, 6).map((s, i) => ({ label: s.name, value: `${money(s.amount, cur)} ${share(s.percent)}`, pct: bar(s.amount, assetCatMax), icon: CATEGORY_ICONS[i] })) }],
      },
      {
        title: 'ROI & Performance', icon: Target, span: 4,
        widgets: [{ kind: 'tiles', items: [
          { icon: ChartColumnIncreasing, label: 'Asset ROI', value: pct(perf?.assetRoi.value), tone: 'purple' },
          { icon: Settings, label: 'Asset Utilization', value: pct(perf?.assetUtilization.value), tone: 'purple', ...kpiDelta(perf?.assetUtilization) },
          { icon: Timer, label: 'Cost per Asset', value: money(perf?.costPerAsset.value, cur), tone: 'purple', ...kpiDelta(perf?.costPerAsset) },
        ] }],
      },
      {
        title: 'Top Cost Drivers', icon: Trophy, span: 4,
        widgets: [{
          kind: 'table',
          columns: [{ label: 'Rank', align: 'center' }, { label: 'Asset / Category' }, { label: 'Maintenance Cost', align: 'right' }, { label: '% of Total', align: 'right' }],
          rows: (d?.topCostDrivers ?? []).map((a) => [{ text: '', rank: a.rank }, assetText(a.assetName, a.assetTag) + (a.category ? ` · ${a.category}` : ''), money(a.maintenanceCost, cur), pct(a.percent)]),
        }],
      },
      {
        title: 'Financial Alerts & Actions', icon: Bell, span: 4, viewAll: true, onViewAll: () => openAssets('over-budget'),
        widgets: [{ kind: 'alerts', items: (d?.alerts ?? []).map((a) => alertItem(a, openAlert(a.key))) }],
      },
    ],
  };
}
