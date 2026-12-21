import { Bell, Boxes, ChartColumn, ChartPie, ClipboardList, FileText, List, Package, RefreshCw, Settings, ShoppingCart, TrendingDown, Wrench, Box } from 'lucide-angular';
import { FinLedger } from 'shared-ui';
import { FinPageConfig, Row } from '../shared/fin.models';
import { formatCell, inr, toNumber } from '../shared/fin-format';
import { C, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

function compute(row: Row): Row {
  return { ...row, totalCost: Math.round(toNumber(row['unitCost']) * toNumber(row['qtyConsumed']) * 100) / 100 };
}

export const SPARE_PARTS_COSTS = (l: FinLedger): FinPageConfig => {
  const t = l.totals;
  const woCount = new Set(l.partUse.map((u) => u.workOrder)).size;
  const lowStock = l.parts.filter((p) => p.status !== 'In Stock').length;
  const byCategory = new Map<string, number>();
  for (const p of l.parts) byCategory.set(p.category, (byCategory.get(p.category) ?? 0) + p.qtyConsumed * p.unitCost);
  const palette = [C.purple, C.blue, C.green, C.orange, C.pink, '#d6b98c'];
  const slices = [...byCategory.entries()].sort((a, b) => b[1] - a[1]).map(([name, value], i) => ({ name, value: Math.round(value), color: palette[i % palette.length] }));
  const RECENT = {
    id: 'recent', type: 'table' as const, title: 'Recent Spare Parts Consumption', icon: ClipboardList,
    columns: [{ label: 'Date' }, { label: 'Work Order' }, { label: 'Asset' }, { label: 'Part Name' }, { label: 'Qty', type: 'int' as const }, { label: 'Cost (INR)', type: 'decimal' as const }],
    rows: l.partUse.slice(0, 12).map((u) => [u.date, u.workOrder, u.asset, u.part, u.qty, u.cost])
  };
  return {
  slug: 'spare-parts-costs',
  title: 'Spare Parts Costs',
  subtitle: 'Track the cost, consumption, and availability of spare parts used for asset maintenance and operations.',
  icon: Settings,
  period: PERIOD_YTD,
  addLabel: 'Add Consumption',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Spare Parts Cost', value: inr(t.parts + t.partsInStock), icon: Settings, tone: 'purple' },
    { label: 'Parts Consumed (Value)', value: inr(t.parts), icon: ShoppingCart, tone: 'green' },
    { label: 'Parts in Stock (Value)', value: inr(t.partsInStock), icon: Boxes, tone: 'amber' },
    { label: 'Total Transactions', value: String(t.partsTransactions), icon: RefreshCw, tone: 'purple' },
    { label: 'Avg. Cost per Work Order', value: inr(woCount ? Math.round(t.parts / woCount) : 0), icon: Wrench, tone: 'purple' },
    { label: 'Parts at / below Reorder Level', value: String(lowStock), icon: TrendingDown, tone: lowStock ? 'amber' : 'green', valueTone: lowStock ? 'bad' : 'good' }
  ],
  tabs: [
    { label: 'Spare Parts Register', icon: List, view: { kind: 'main' } },
    { label: 'Consumption by Asset', icon: Box, view: { kind: 'group', by: 'assetCategory' } },
    { label: 'Consumption by Work Order', icon: ClipboardList, view: { kind: 'widgets', ids: ['recent'] } },
    { label: 'Cost Analysis', icon: ChartColumn, view: { kind: 'group', by: 'category' } },
    { label: 'Reorder & Alerts', icon: Bell, view: { kind: 'group', by: 'status' } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'partNo', label: 'Part No.', link: true },
      { key: 'partName', label: 'Part Name', required: true },
      { key: 'category', label: 'Category', options: ['Electrical', 'Mechanical', 'HVAC', 'Plumbing', 'Instrumentation', 'Others'] },
      { key: 'unitCost', label: 'Unit Cost (INR)', type: 'decimal', required: true },
      { key: 'qtyConsumed', label: 'Qty Consumed', type: 'int', required: true },
      { key: 'totalCost', label: 'Total Cost (INR)', type: 'decimal', highlight: true, computed: true },
      { key: 'onHand', label: 'On Hand', type: 'int' },
      { key: 'reorderLevel', label: 'Reorder Level', type: 'int' },
      { key: 'status', label: 'Status', status: true, options: ['In Stock', 'Low Stock', 'Out of Stock'] },
      { key: 'assetCategory', label: 'Asset Category', hidden: true, options: ['HVAC', 'Electrical', 'Mechanical', 'Security', 'IT', 'Fire & Safety'] },
      { key: 'preferredVendor', label: 'Preferred Vendor', hidden: true },
      { key: 'leadTime', label: 'Lead Time', hidden: true }
    ],
    rows: l.parts.map((p) =>
      compute({
        partNo: p.partNo, partName: p.name, category: p.category, unitCost: p.unitCost, qtyConsumed: p.qtyConsumed, onHand: p.onHand, reorderLevel: p.reorderLevel,
        status: p.status, assetCategory: p.assetCategory, preferredVendor: p.vendor, leadTime: p.leadTime
      })),
    idKey: 'partNo',
    searchKeys: ['partNo', 'partName', 'category'],
    searchPlaceholder: 'Search by part no., part name...',
    filters: [{ key: 'category', label: 'Part Category' }, { key: 'assetCategory', label: 'Asset Category' }, { key: 'status', label: 'Status' }],
    compute,
    defaults: () => ({ category: 'Electrical', status: 'In Stock', assetCategory: 'Electrical', onHand: 0, reorderLevel: 0 }),
    card: { title: 'partNo', subtitle: 'partName', figure: 'totalCost', figureLabel: 'Total Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            type: 'combo', title: 'Spare Parts Cost Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Cost (INR)',
            series: [
              bars('Spare Parts Cost (INR)', l.monthly.parts),
              line('# of Parts Consumed', l.monthly.partsCount)
            ],
            rightMax: Math.max(10, Math.ceil(Math.max(...l.monthly.partsCount, 1) * 1.3))
          },
          {
            type: 'donut', title: 'Spare Parts Cost by Category', icon: ChartPie, center: inr(slices.reduce((a, x) => a + x.value, 0)),
            slices
          }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1.15fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          type: 'kv', title: `Part Details – ${r['partNo']} (${r['partName']})`, icon: FileText, image: Package,
          fields: [
            { label: 'Part No.', value: r['partNo'] }, { label: 'On Hand Qty', value: r['onHand'], type: 'int' },
            { label: 'Part Name', value: r['partName'] }, { label: 'Reorder Level', value: r['reorderLevel'], type: 'int' },
            { label: 'Category', value: r['category'] }, { label: 'Preferred Vendor', value: r['preferredVendor'] },
            { label: 'Unit Cost', value: `INR ${formatCell(r['unitCost'], 'decimal')}` }, { label: 'Lead Time', value: r['leadTime'] }
          ]
        }],
        [RECENT]
      ]
    }
  ]
};
};
