import { TriangleAlert, BadgeDollarSign, Box, ChartColumn, ChartPie, ChartSpline, Coins, FileText, List, Percent, ShieldAlert, Tag, TrendingDown } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { bars, line, reportsTab } from './common';

/**
 * Impairment (api builds only): impairment tests of assets, GET /api/financial/impairment.
 * Columns as the Financial service's register (RegisterCatalog.Impairment); the key figures and charts come from the screen's summary.
 * Only approved tests are in the books, so only they are in the amounts.
 */
export const IMPAIRMENT = (): FinPageConfig => ({
  slug: 'impairment',
  title: 'Impairment',
  subtitle: 'Record impairment tests of assets, compare the carrying amount with the recoverable amount and track impairment losses.',
  icon: ShieldAlert,
  addLabel: 'Add Impairment Test',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Impairment Tests', value: '-', icon: List, tone: 'purple' },
    { label: 'Assets Impaired', value: '-', icon: Tag, tone: 'red' },
    { label: 'Carrying Amount', value: '-', icon: Coins, tone: 'purple' },
    { label: 'Recoverable Amount', value: '-', icon: BadgeDollarSign, tone: 'green' },
    { label: 'Impairment Loss', value: '-', icon: TrendingDown, tone: 'red', valueTone: 'bad' },
    { label: 'Loss % of Carrying Amount', value: '-', icon: Percent, tone: 'purple' }
  ],
  tabs: [
    { label: 'Impairment Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'By Indicator', icon: TriangleAlert, view: { kind: 'group', by: 'indicator' } },
    { label: 'Impairment Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'byIndicator', 'byCategory'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'impairmentId', label: 'Impairment ID', link: true, noForm: true },
      { key: 'assetId', label: 'Asset ID', required: true },
      { key: 'assetName', label: 'Asset Name', computed: true },
      { key: 'category', label: 'Category', computed: true },
      { key: 'date', label: 'Test Date', type: 'date', required: true },
      {
        key: 'indicator', label: 'Indicator', required: true,
        options: ['Physical Damage', 'Obsolescence', 'Market Decline', 'Underperformance', 'Change in Use', 'Legal / Regulatory', 'Annual Test', 'Other']
      },
      { key: 'carryingAmount', label: 'Carrying Amount', type: 'money', computed: true },
      { key: 'recoverableAmount', label: 'Recoverable Amount', type: 'money', computed: true },
      { key: 'loss', label: 'Impairment Loss', type: 'money', computed: true, bold: true },
      { key: 'status', label: 'Status', status: true, options: ['Draft', 'In Review', 'Approved', 'Rejected'] },
      { key: 'fairValueLessCosts', label: 'Fair Value less Costs of Disposal', type: 'money', hidden: true },
      { key: 'valueInUse', label: 'Value in Use', type: 'money', hidden: true },
      { key: 'remainingLife', label: 'Remaining Useful Life (Years)', type: 'decimal', hidden: true },
      { key: 'reason', label: 'Reason', hidden: true },
      { key: 'location', label: 'Location', hidden: true, computed: true },
      { key: 'reserveEffect', label: 'Revaluation Reserve', type: 'gainloss', hidden: true, computed: true },
      { key: 'profitLoss', label: 'Profit / (Loss)', type: 'gainloss', hidden: true, computed: true },
      { key: 'decidedBy', label: 'Decided By', hidden: true, computed: true },
      { key: 'decidedOn', label: 'Decided On', type: 'date', hidden: true, computed: true }
    ],
    rows: [],
    idKey: 'impairmentId',
    dateKey: 'date',
    searchKeys: ['impairmentId', 'assetId', 'assetName', 'indicator'],
    searchPlaceholder: 'Search by impairment ID, asset ID, asset name...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'indicator', label: 'Indicator' }, { key: 'status', label: 'Status' }],
    editable: true,
    defaults: () => ({ status: 'Draft' }),
    card: { title: 'impairmentId', subtitle: 'assetName', figure: 'loss', figureLabel: 'Impairment Loss' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'trend', type: 'combo', title: 'Impairment Loss Trend', icon: ChartColumn, labels: [], yTitle: 'Loss',
            series: [bars('Impairment Loss', []), line('Assets Impaired', [])], rightMax: 5
          },
          { id: 'byIndicator', type: 'donut', title: 'Impairment Loss by Indicator', icon: ChartPie, center: '-', slices: [] }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1.2fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          id: 'details', type: 'kv', title: `Impairment Details – ${r['impairmentId']}`, icon: FileText, badge: String(r['status'] ?? ''),
          fields: [
            { label: 'Asset ID', value: r['assetId'] }, { label: 'Asset Name', value: r['assetName'] },
            { label: 'Category', value: r['category'] }, { label: 'Location', value: r['location'] },
            { label: 'Test Date', value: r['date'] }, { label: 'Indicator', value: r['indicator'] },
            { label: 'Carrying Amount', value: r['carryingAmount'], type: 'money' },
            { label: 'Fair Value less Costs of Disposal', value: r['fairValueLessCosts'], type: 'money' },
            { label: 'Value in Use', value: r['valueInUse'], type: 'money' }, { label: 'Recoverable Amount', value: r['recoverableAmount'], type: 'money' },
            { label: 'Impairment Loss', value: r['loss'], type: 'money', highlight: true },
            { label: 'Revaluation Reserve', value: r['reserveEffect'], type: 'gainloss' }, { label: 'Profit / (Loss)', value: r['profitLoss'], type: 'gainloss' },
            { label: 'Remaining Useful Life (Years)', value: r['remainingLife'], type: 'decimal' },
            { label: 'Reason', value: r['reason'] }, { label: 'Decided By', value: r['decidedBy'] }, { label: 'Decided On', value: r['decidedOn'] }
          ]
        }],
        [{ id: 'byCategory', type: 'table', title: 'Impairment Loss by Asset Category', icon: Box, columns: [{ label: 'Category' }, { label: 'Tests', type: 'int' }, { label: 'Impairment Loss', type: 'money', bar: true }], rows: [] }]
      ]
    }
  ]
});
