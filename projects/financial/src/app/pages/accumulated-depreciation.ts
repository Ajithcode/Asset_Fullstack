import { ArrowLeftRight, Box, CalendarDays, ChartColumn, ChartPie, Coins, Database, FileText, List, MapPin, Percent } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { FinLedger } from 'shared-ui';
import { ASSET_STATUS, AS_OF, CATEGORIES, bars, line, reportsTab } from './common';
import { bookModel, computeBookValue } from './depreciation-assets';

export const ACCUMULATED_DEPRECIATION = (l: FinLedger): FinPageConfig => {
  const b = bookModel(l.assets);
  const asOf = AS_OF.options[0];
  const YEARS = b.years.map((y) => y.label);
  const ACCUM_BY_YEAR = b.years.map((y) => y.accum);
  const pcts = b.years.map((y) => (y.cost ? Math.round((y.accum / y.cost) * 1000) / 10 : 0));
  return {
  slug: 'accumulated-depreciation',
  title: 'Accumulated Depreciation',
  subtitle: 'Track the total depreciation charged to date for each asset and across asset classes.',
  icon: Coins,
  period: AS_OF,
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Assets', value: b.kpi.count, icon: Box, tone: 'purple' },
    { label: 'Asset Cost (INR)', value: b.kpi.cost, icon: Coins, tone: 'green' },
    { label: 'Accumulated Depreciation', value: b.kpi.accum, icon: ChartColumn, tone: 'purple' },
    { label: '% of Depreciation', value: `${b.kpi.depPct}%`, icon: Percent, tone: 'pink' },
    { label: 'Net Book Value', value: b.kpi.nbv, icon: Database, tone: 'blue' },
    { label: 'As of Date', value: asOf, icon: CalendarDays, tone: 'purple' }
  ],
  tabs: [
    { label: 'Accumulated Depreciation Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: ChartPie, view: { kind: 'group', by: 'category' } },
    { label: 'By Location', icon: MapPin, view: { kind: 'group', by: 'location' } },
    {
      label: 'Movement (Rollforward)',
      icon: ArrowLeftRight,
      view: {
        kind: 'layout',
        rows: [{
          cols: 'minmax(0, 1.4fr) minmax(0, 1fr)',
          cells: [
            [{
              type: 'table', title: 'Accumulated Depreciation Rollforward (INR)', icon: ArrowLeftRight,
              columns: [{ label: 'Year' }, { label: 'Opening Balance', type: 'money' }, { label: 'Charge for the Year', type: 'money' }, { label: 'Closing Balance', type: 'money', bold: true }],
              rows: YEARS.map((y, i) => [y, i ? ACCUM_BY_YEAR[i - 1] : 0, ACCUM_BY_YEAR[i] - (i ? ACCUM_BY_YEAR[i - 1] : 0), ACCUM_BY_YEAR[i]])
            }],
            [{ id: 'trend', type: 'combo', title: 'Accumulated Depreciation Trend', icon: ChartColumn, labels: YEARS, series: [bars('Accumulated Depreciation', ACCUM_BY_YEAR)] }]
          ]
        }]
      }
    },
    { label: 'Depreciation Summary', icon: ChartColumn, view: { kind: 'widgets', ids: ['summary', 'trend'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'location', label: 'Location', hidden: true },
      { key: 'capitalizedCost', label: 'Capitalized Cost (INR)', type: 'money', required: true },
      { key: 'accumDep', label: 'Accum. Depreciation (INR)', type: 'money', highlight: true, required: true },
      { key: 'nbv', label: 'Net Book Value (INR)', type: 'money', computed: true },
      { key: 'pctDep', label: '% Depreciated', type: 'percent', computed: true },
      { key: 'status', label: 'Status', status: true, options: ASSET_STATUS }
    ],
    rows: b.rows,
    idKey: 'assetId',
    searchKeys: ['assetId', 'assetName', 'category', 'location'],
    searchPlaceholder: 'Search by Asset ID, name, category...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'location', label: 'Location' }, { key: 'status', label: 'Status' }],
    compute: computeBookValue,
    defaults: () => ({ category: 'HVAC', status: 'In Use' }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'accumDep', figureLabel: 'Accum. Depreciation' }
  },
  layout: [{
    cols: 'minmax(0, 1.9fr) minmax(0, 1fr)',
    cells: [
      [{ type: 'register' }],
      [
        {
          id: 'trend', type: 'combo', title: 'Accumulated Depreciation Trend', icon: ChartColumn, labels: YEARS, yTitle: 'Amount (INR)',
          series: [bars('Accumulated Depreciation', ACCUM_BY_YEAR), line('% of Depreciation', pcts)],
          rightPercent: true, rightMax: 100
        },
        {
          id: 'summary', type: 'table', title: 'Accumulated Depreciation Summary (INR)', icon: FileText,
          columns: [{ label: 'Asset Category' }, { label: 'Capitalized Cost', type: 'money' }, { label: 'Accum. Depreciation', type: 'money' }, { label: 'Net Book Value', type: 'money' }, { label: '% Depreciated', type: 'percent' }],
          rows: b.categories.map(([c, cost, acc, nbv]) => [c, cost, acc, nbv, Math.round((acc / cost) * 1000) / 10]),
          total: ['Total', b.totals.cost, b.totals.accum, b.totals.nbv, b.kpi.depPct]
        }
      ]
    ]
  }]
};
};
