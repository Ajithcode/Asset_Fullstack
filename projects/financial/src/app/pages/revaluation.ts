import { BadgeDollarSign, Box, ChartColumn, ChartPie, ChartSpline, Coins, FileText, Layers, List, Scale, Tag, TrendingUp } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { signTone } from '../shared/fin-format';
import { C, bars, line, reportsTab } from './common';

/**
 * Revaluation (api builds only): revaluations of assets to fair value, GET /api/financial/revaluation.
 * Columns as the Financial service's register (RegisterCatalog.Revaluation); the key figures and charts come from the screen's summary.
 * Only approved revaluations are in the books, so only they are in the amounts.
 */
export const REVALUATION = (): FinPageConfig => ({
  slug: 'revaluation',
  title: 'Revaluation',
  subtitle: 'Record revaluations of assets to fair value and track the surplus or deficit, the revaluation reserve and the profit or loss effect.',
  icon: Scale,
  addLabel: 'Add Revaluation',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Revaluations', value: '-', icon: List, tone: 'purple' },
    { label: 'Assets Revalued', value: '-', icon: Tag, tone: 'purple' },
    { label: 'Carrying Amount', value: '-', icon: Coins, tone: 'purple' },
    { label: 'Fair Value', value: '-', icon: BadgeDollarSign, tone: 'green' },
    { label: 'Net Surplus / (Deficit)', value: '-', icon: TrendingUp, tone: 'purple' },
    { label: 'Revaluation Reserve', value: '-', icon: Layers, tone: 'purple' }
  ],
  tabs: [
    { label: 'Revaluation Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'By Valuation Method', icon: Scale, view: { kind: 'group', by: 'valuationMethod' } },
    { label: 'Revaluation Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'byStatus', 'byCategory', 'byMethod'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'revaluationId', label: 'Revaluation ID', link: true, noForm: true },
      { key: 'assetId', label: 'Asset ID', required: true },
      { key: 'assetName', label: 'Asset Name', computed: true },
      { key: 'category', label: 'Category', computed: true },
      { key: 'date', label: 'Valuation Date', type: 'date', required: true },
      { key: 'carryingAmount', label: 'Carrying Amount', type: 'money', computed: true },
      { key: 'fairValue', label: 'Fair Value', type: 'money', required: true, bold: true },
      { key: 'surplus', label: 'Surplus / (Deficit)', type: 'gainloss', computed: true },
      { key: 'changePct', label: 'Change %', type: 'change', computed: true },
      { key: 'status', label: 'Status', status: true, options: ['Draft', 'In Review', 'Approved', 'Rejected'] },
      { key: 'valuationMethod', label: 'Valuation Method', hidden: true, options: ['Market Value', 'Income Approach', 'Depreciated Replacement Cost'] },
      { key: 'valuer', label: 'Valuer', hidden: true, required: true },
      { key: 'remainingLife', label: 'Remaining Useful Life (Years)', type: 'decimal', hidden: true },
      { key: 'reason', label: 'Reason', hidden: true },
      { key: 'location', label: 'Location', hidden: true, computed: true },
      { key: 'reserveEffect', label: 'Revaluation Reserve', type: 'gainloss', hidden: true, computed: true },
      { key: 'profitLoss', label: 'Profit / (Loss)', type: 'gainloss', hidden: true, computed: true },
      { key: 'decidedBy', label: 'Decided By', hidden: true, computed: true },
      { key: 'decidedOn', label: 'Decided On', type: 'date', hidden: true, computed: true }
    ],
    rows: [],
    idKey: 'revaluationId',
    dateKey: 'date',
    searchKeys: ['revaluationId', 'assetId', 'assetName', 'valuer'],
    searchPlaceholder: 'Search by revaluation ID, asset ID, asset name...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'valuationMethod', label: 'Valuation Method' }, { key: 'status', label: 'Status' }],
    editable: true,
    defaults: () => ({ valuationMethod: 'Market Value', status: 'Draft' }),
    card: { title: 'revaluationId', subtitle: 'assetName', figure: 'fairValue', figureLabel: 'Fair Value' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'trend', type: 'combo', title: 'Revaluation Surplus / (Deficit) Trend', icon: ChartColumn, labels: [], yTitle: 'Amount',
            series: [bars('Surplus / (Deficit)', []), line('Revaluations', [])], rightMax: 5
          },
          { id: 'byStatus', type: 'donut', title: 'Revaluations by Status', icon: ChartPie, center: '-', centerLabel: 'Revaluations', slices: [
            { name: 'Approved', value: 0, color: C.green }, { name: 'Waiting', value: 0, color: C.orange }, { name: 'Rejected', value: 0, color: C.red }
          ] }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1.2fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          id: 'details', type: 'kv', title: `Revaluation Details – ${r['revaluationId']}`, icon: FileText, badge: String(r['status'] ?? ''),
          fields: [
            { label: 'Asset ID', value: r['assetId'] }, { label: 'Asset Name', value: r['assetName'] },
            { label: 'Category', value: r['category'] }, { label: 'Location', value: r['location'] },
            { label: 'Valuation Date', value: r['date'] }, { label: 'Valuation Method', value: r['valuationMethod'] },
            { label: 'Valuer', value: r['valuer'] }, { label: 'Remaining Useful Life (Years)', value: r['remainingLife'], type: 'decimal' },
            { label: 'Carrying Amount', value: r['carryingAmount'], type: 'money' }, { label: 'Fair Value', value: r['fairValue'], type: 'money', highlight: true },
            { label: 'Surplus / (Deficit)', value: r['surplus'], type: 'gainloss', tone: signTone(r['surplus'], 'gainloss') ?? undefined },
            { label: 'Change %', value: r['changePct'], type: 'change' },
            { label: 'Revaluation Reserve', value: r['reserveEffect'], type: 'gainloss' }, { label: 'Profit / (Loss)', value: r['profitLoss'], type: 'gainloss' },
            { label: 'Reason', value: r['reason'] }, { label: 'Decided By', value: r['decidedBy'] }, { label: 'Decided On', value: r['decidedOn'] }
          ]
        }],
        [
          { id: 'byCategory', type: 'table', title: 'Approved Revaluations by Asset Category', icon: Box, columns: [{ label: 'Category' }, { label: 'Revaluations', type: 'int' }, { label: 'Surplus / (Deficit)', type: 'gainloss' }], rows: [] },
          { id: 'byMethod', type: 'table', title: 'Approved Revaluations by Valuation Method', icon: Scale, columns: [{ label: 'Valuation Method' }, { label: 'Revaluations', type: 'int' }, { label: 'Surplus / (Deficit)', type: 'gainloss' }], rows: [] }
        ]
      ]
    }
  ]
});
