import { Box, CalendarDays, ChartColumn, ChartPie, ChartSpline, Coins, FileText, Layers, List, Network, RefreshCw, Settings, Tag, TrendingDown, ChartNoAxesColumn } from 'lucide-angular';
import { FIN_YTD_LABEL, FinLedger } from 'shared-ui';
import { FinPageConfig } from '../shared/fin.models';
import { inr, toNumber } from '../shared/fin-format';
import { C, CATEGORIES, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

export const TOTAL_COST_OF_OWNERSHIP = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const mo = l.monthly;
  const MONTHLY = mo.maintenance.map((_, i) => mo.maintenance[i] + mo.parts[i] + mo.labor[i] + mo.energy[i] + mo.downtime[i] + mo.capex[i]);
  const CUMULATIVE = MONTHLY.map((_, i) => MONTHLY.slice(0, i + 1).reduce((a, b) => a + b, 0));
  const byCat = new Map<string, number>();
  for (const r of l.tco) byCat.set(r.category, (byCat.get(r.category) ?? 0) + r.total);
  const catRows = [...byCat.entries()].sort((a, b) => b[1] - a[1]);
  const catTotal = catRows.reduce((a, [, v]) => a + v, 0);
  return {
  slug: 'total-cost-of-ownership',
  title: 'Total Cost of Ownership (TCO)',
  subtitle: 'Complete lifecycle cost of assets including acquisition, operation, maintenance and disposal.',
  icon: Coins,
  period: PERIOD_YTD,
  addLabel: 'Add TCO',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total TCO', value: inr(t.tco), icon: Coins, tone: 'purple' },
    { label: 'Total Assets', value: String(t.assets), icon: Tag, tone: 'purple' },
    { label: 'Avg. TCO per Asset', value: inr(t.assets ? Math.round(t.tco / t.assets) : 0), icon: CalendarDays, tone: 'purple' },
    { label: 'Opex as % of TCO', value: `${t.tco ? ((t.opex / t.tco) * 100).toFixed(1) : '0.0'}%`, icon: TrendingDown, tone: 'green', valueTone: 'good' },
    { label: 'Total Opex (YTD)', value: inr(t.opex), icon: RefreshCw, tone: 'purple' },
    { label: 'Total Capex', value: inr(t.capex), icon: Settings, tone: 'purple' }
  ],
  tabs: [
    { label: 'TCO Overview', icon: List, view: { kind: 'main' } },
    { label: 'Cost Breakdown', icon: ChartPie, view: { kind: 'widgets', ids: ['breakdown', 'summary'] } },
    { label: 'TCO by Category', icon: Box, view: { kind: 'widgets', ids: ['byCategory'] } },
    { label: 'TCO by Asset', icon: Network, view: { kind: 'layout', rows: [{ cols: '1fr', cells: [[{ type: 'register' }]] }] } },
    { label: 'Lifecycle Analysis', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'breakdown'] } },
    { label: 'TCO Projection', icon: ChartNoAxesColumn, view: { kind: 'widgets', ids: ['trend', 'summary'] } },
    reportsTab()
  ],
  register: {
    title: 'TCO by Asset',
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'tco', label: 'TCO (INR)', type: 'money', highlight: true, required: true }
    ],
    rows: l.tco.map((r) => ({ assetId: r.tag, assetName: r.name, category: r.category, tco: r.total })),
    idKey: 'assetId',
    searchKeys: ['assetId', 'assetName', 'category'],
    searchPlaceholder: 'Search by asset ID, name...',
    filters: [{ key: 'category', label: 'Asset Category' }],
    editable: true,
    noGrid: true,
    defaults: () => ({ category: 'HVAC' })
  },
  layout: [
    {
      cols: 'minmax(0, 1fr) minmax(0, 1.15fr)',
      cells: [
        [{
          id: 'breakdown', type: 'donut', title: 'TCO Cost Breakdown (INR)', icon: ChartPie, center: inr(t.tco), centerLabel: 'TCO',
          slices: [
            { name: 'Acquisition (Capex)', value: t.capex, color: C.purple }, { name: 'Maintenance Cost', value: t.maintenance, color: C.blue },
            { name: 'Energy Cost', value: t.energy, color: C.green }, { name: 'Labor Cost', value: t.labor, color: '#f5b700' },
            { name: 'Spare Parts', value: t.parts, color: C.orange }, { name: 'Downtime Cost', value: t.downtime, color: C.pink }
          ]
        }],
        [{
          id: 'trend', type: 'combo', title: 'TCO Trend (Opex + New Assets)', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Monthly Cost (INR)',
          series: [bars('Total Cost (INR)', MONTHLY), line('Cumulative TCO (INR)', CUMULATIVE)]
        }]
      ]
    },
    {
      cols: 'minmax(0, 1fr) minmax(0, 1fr) minmax(0, 1fr)',
      cells: [
        [(_, rows) => ({
          type: 'table', title: 'Asset-wise TCO (Top 5)', icon: Layers, numbered: true, action: { label: 'All assets', tab: 3 },
          columns: [{ label: 'Asset ID', link: true }, { label: 'Asset Name' }, { label: 'Category' }, { label: 'TCO (INR)', type: 'money', bold: true }],
          rows: [...rows].sort((a, b) => toNumber(b['tco']) - toNumber(a['tco'])).slice(0, 5).map((r) => [r['assetId'], r['assetName'], r['category'], toNumber(r['tco'])])
        })],
        [{
          id: 'byCategory', type: 'table', title: 'TCO by Asset Category', icon: ChartColumn,
          columns: [{ label: 'Asset Category' }, { label: 'TCO (INR)', type: 'money', bar: true }, { label: '% of Total', type: 'percent' }],
          rows: catRows.map(([name, v]) => [name, v, catTotal ? Math.round((v / catTotal) * 1000) / 10 : 0])
        }],
        [{
          id: 'summary', type: 'kv', title: `TCO Summary (${FIN_YTD_LABEL})`, icon: FileText, cols: 1,
          fields: [
            { label: 'Acquisition / Capital Cost (Capex)', value: inr(t.capex) },
            { label: 'Operational Cost (Opex)', value: inr(t.opex) },
            { label: '• Maintenance', value: inr(t.maintenance) },
            { label: '• Energy', value: inr(t.energy) },
            { label: '• Labor', value: inr(t.labor) },
            { label: '• Spare Parts', value: inr(t.parts) },
            { label: '• Downtime', value: inr(t.downtime) }
          ],
          footer: { label: 'Total Cost of Ownership (TCO)', value: inr(t.tco) }
        }]
      ]
    }
  ]
};
};
