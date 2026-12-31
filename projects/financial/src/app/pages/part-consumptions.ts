import { Box, ChartColumn, ChartPie, ChartSpline, Coins, FileText, List, Package, Receipt, TriangleAlert, Wallet, Wrench } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { C, bars, line, reportsTab } from './common';

/**
 * Spare Parts Consumption (api builds only): the single part consumptions that Spare Parts Costs adds up,
 * GET /api/financial/part-consumptions (RegisterCatalog.PartConsumptions). Key figures and charts from the screen's summary.
 */
export const PART_CONSUMPTIONS = (): FinPageConfig => ({
  slug: 'part-consumptions',
  title: 'Spare Parts Consumption',
  subtitle: 'Each spare part used on a work order or asset, with its quantity and cost; Spare Parts Costs adds these up.',
  icon: Package,
  addLabel: 'Add Consumption',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Consumption Cost', value: '-', icon: Coins, tone: 'purple' },
    { label: 'Transactions', value: '-', icon: Receipt, tone: 'purple' },
    { label: 'Avg. per Work Order', value: '-', icon: Wrench, tone: 'purple' },
    { label: 'Stock Value (On Hand)', value: '-', icon: Wallet, tone: 'green' },
    { label: 'Total Parts Cost', value: '-', icon: Package, tone: 'purple' },
    { label: 'Parts at / below Reorder Level', value: '-', icon: TriangleAlert, tone: 'red' }
  ],
  tabs: [
    { label: 'Consumption Register', icon: List, view: { kind: 'main' } },
    { label: 'By Part', icon: Package, view: { kind: 'group', by: 'partName' } },
    { label: 'By Part Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'By Work Order', icon: Wrench, view: { kind: 'group', by: 'workOrder' } },
    { label: 'Consumption Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['monthly', 'byCategory'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'consumptionId', label: 'Consumption', link: true, noForm: true },
      { key: 'date', label: 'Date', type: 'date', required: true },
      { key: 'partNo', label: 'Part No.', required: true },
      { key: 'partName', label: 'Part Name', required: true },
      { key: 'category', label: 'Category' },
      { key: 'workOrder', label: 'Work Order' },
      { key: 'assetId', label: 'Asset ID' },
      { key: 'qtyConsumed', label: 'Qty Consumed', type: 'decimal', required: true },
      { key: 'unitCost', label: 'Unit Cost', type: 'rate', required: true },
      { key: 'totalCost', label: 'Total Cost', type: 'money', bold: true, computed: true },
      { key: 'assetName', label: 'Asset Name', hidden: true },
      { key: 'assetCategory', label: 'Asset Category', hidden: true }
    ],
    rows: [],
    idKey: 'consumptionId',
    dateKey: 'date',
    searchKeys: ['consumptionId', 'partNo', 'partName', 'workOrder', 'assetId'],
    searchPlaceholder: 'Search by part, work order, asset ID...',
    filters: [{ key: 'category', label: 'Part Category' }, { key: 'assetCategory', label: 'Asset Category' }],
    editable: true,
    card: { title: 'consumptionId', subtitle: 'partName', figure: 'totalCost', figureLabel: 'Total Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'monthly', type: 'combo', title: 'Spare Parts Consumption Trend', icon: ChartColumn, labels: [], yTitle: 'Cost',
            series: [bars('Consumption Cost', []), line('Quantity', [], C.blue)], rightMax: 5
          },
          { id: 'byCategory', type: 'donut', title: 'Consumption Cost by Part Category', icon: ChartPie, center: '-', slices: [] }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          id: 'details', type: 'kv', title: `Consumption Details – ${r['consumptionId']}`, icon: FileText,
          fields: [
            { label: 'Date', value: r['date'] }, { label: 'Work Order', value: r['workOrder'] },
            { label: 'Part No.', value: r['partNo'] }, { label: 'Part Name', value: r['partName'] },
            { label: 'Category', value: r['category'] }, { label: 'Asset ID', value: r['assetId'] },
            { label: 'Asset Name', value: r['assetName'] }, { label: 'Asset Category', value: r['assetCategory'] },
            { label: 'Qty Consumed', value: r['qtyConsumed'], type: 'decimal' }, { label: 'Unit Cost', value: r['unitCost'], type: 'rate' },
            { label: 'Total Cost', value: r['totalCost'], type: 'money', highlight: true }
          ]
        }]
      ]
    }
  ]
});

