import { Box, ChartColumn, ChartPie, ChartSpline, Coins, FileText, List, Recycle, Tag, TrendingDown, TrendingUp } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { signTone } from '../shared/fin-format';
import { DISPOSAL_TONES, bars, line, reportsTab } from './common';

/**
 * Disposal (Gain/Loss) (api builds only): the gain or loss of each disposal against the asset's books, GET /api/financial/disposal-gain-loss.
 * Every figure is worked out by the Financial service from the disposal (RegisterCatalog.DisposalGainLoss), so the register is read-only here:
 * disposals are entered and changed on Disposal Value.
 */
export const DISPOSAL_GAIN_LOSS = (): FinPageConfig => ({
  slug: 'disposal-gain-loss',
  title: 'Disposal (Gain/Loss)',
  subtitle: 'Gain or loss of each asset disposal against its book value, including revaluation, impairment and the cost of disposal.',
  icon: Recycle,
  actions: ['export'],
  kpis: [
    { label: 'Assets Disposed', value: '-', icon: Recycle, tone: 'purple' },
    { label: 'Book Value (Disposed Assets)', value: '-', icon: Tag, tone: 'purple' },
    { label: 'Disposal Value', value: '-', icon: Coins, tone: 'purple' },
    { label: 'Gain on Disposal', value: '-', icon: TrendingUp, tone: 'green', valueTone: 'good' },
    { label: 'Loss on Disposal', value: '-', icon: TrendingDown, tone: 'red', valueTone: 'bad' },
    { label: 'Net Gain / (Loss)', value: '-', icon: ChartColumn, tone: 'purple' }
  ],
  tabs: [
    { label: 'Gain / Loss Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'By Disposal Type', icon: Recycle, view: { kind: 'group', by: 'disposalType' } },
    { label: 'Gain / Loss Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'byType', 'byCategory'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', computed: true },
      { key: 'category', label: 'Category', computed: true },
      { key: 'disposalType', label: 'Disposal Type', pill: DISPOSAL_TONES, computed: true },
      { key: 'disposalDate', label: 'Disposal Date', type: 'date', computed: true },
      { key: 'bookValue', label: 'Book Value', type: 'money', computed: true },
      { key: 'disposalValue', label: 'Disposal Value', type: 'money', computed: true },
      { key: 'disposalCost', label: 'Cost of Disposal', type: 'money', computed: true },
      { key: 'netGainLoss', label: 'Net Gain / (Loss)', type: 'gainloss', bold: true, computed: true },
      { key: 'result', label: 'Result', pill: { Gain: 'green', Loss: 'red', 'Break-even': 'grey' }, computed: true },
      { key: 'status', label: 'Status', status: true, computed: true },
      { key: 'originalCost', label: 'Original Cost', type: 'money', hidden: true, computed: true },
      { key: 'accumDep', label: 'Accum. Depreciation', type: 'money', hidden: true, computed: true },
      { key: 'revaluation', label: 'Revaluation', type: 'gainloss', hidden: true, computed: true },
      { key: 'impairment', label: 'Impairment Loss', type: 'money', hidden: true, computed: true },
      { key: 'gainLoss', label: 'Gain / (Loss) before Costs', type: 'gainloss', hidden: true, computed: true },
      { key: 'reserve', label: 'Revaluation Reserve Released', type: 'money', hidden: true, computed: true },
      { key: 'requestNo', label: 'Disposal Request', hidden: true, computed: true }
    ],
    rows: [],
    idKey: 'assetId',
    dateKey: 'disposalDate',
    searchKeys: ['assetId', 'assetName', 'requestNo'],
    searchPlaceholder: 'Search by asset ID, asset name, disposal request...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'disposalType', label: 'Disposal Type' }, { key: 'result', label: 'Result' }, { key: 'status', label: 'Status' }],
    readOnly: true,
    card: { title: 'assetId', subtitle: 'assetName', figure: 'netGainLoss', figureLabel: 'Net Gain / (Loss)' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'trend', type: 'combo', title: 'Net Gain / (Loss) Trend', icon: ChartColumn, labels: [], yTitle: 'Amount',
            series: [bars('Net Gain / (Loss)', []), line('Assets Disposed', [])], rightMax: 5
          },
          { id: 'byResult', type: 'donut', title: 'Disposals by Result', icon: ChartPie, center: '-', centerLabel: 'Completed', slices: [] }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1.2fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          id: 'details', type: 'kv', title: `Gain / Loss Details – ${r['assetId']} (${r['assetName'] ?? '-'})`, icon: FileText, badge: String(r['status'] ?? ''),
          fields: [
            { label: 'Disposal Request', value: r['requestNo'] }, { label: 'Disposal Type', value: r['disposalType'] },
            { label: 'Disposal Date', value: r['disposalDate'] }, { label: 'Category', value: r['category'] },
            { label: 'Original Cost', value: r['originalCost'], type: 'money' }, { label: 'Accum. Depreciation', value: r['accumDep'], type: 'money' },
            { label: 'Revaluation', value: r['revaluation'], type: 'gainloss' }, { label: 'Impairment Loss', value: r['impairment'], type: 'money' },
            { label: 'Book Value', value: r['bookValue'], type: 'money' }, { label: 'Disposal Value', value: r['disposalValue'], type: 'money' },
            { label: 'Gain / (Loss) before Costs', value: r['gainLoss'], type: 'gainloss' }, { label: 'Cost of Disposal', value: r['disposalCost'], type: 'money' },
            { label: 'Net Gain / (Loss)', value: r['netGainLoss'], type: 'gainloss', highlight: true, tone: signTone(r['netGainLoss'], 'gainloss') ?? undefined },
            { label: 'Revaluation Reserve Released', value: r['reserve'], type: 'money' }
          ],
          button: { label: 'Open Disposal Value', to: 'disposal-value' }
        }],
        [
          { id: 'byType', type: 'table', title: 'Net Gain / (Loss) by Disposal Type', icon: Recycle, columns: [{ label: 'Disposal Type' }, { label: 'Assets', type: 'int' }, { label: 'Net Gain / (Loss)', type: 'gainloss' }], rows: [] },
          { id: 'byCategory', type: 'table', title: 'Net Gain / (Loss) by Asset Category', icon: Box, columns: [{ label: 'Category' }, { label: 'Assets', type: 'int' }, { label: 'Net Gain / (Loss)', type: 'gainloss' }], rows: [] }
        ]
      ]
    }
  ]
});
