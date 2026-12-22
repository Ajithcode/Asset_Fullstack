import { Box, Calculator, ChartColumn, Coins, FileText, Layers, List, Paperclip, Percent, ShoppingCart, Tag, TrendingUp, Snowflake } from 'lucide-angular';
import { FinPageConfig, Row } from '../shared/fin.models';
import { inr, toNumber } from '../shared/fin-format';
import { FinLedger, sampleDay } from 'shared-ui';
import { CATEGORIES } from './common';

function compute(row: Row): Row {
  const year = String(row['acquisitionDate'] ?? '').slice(-4);
  return { ...row, period: year || '-' };
}

/** Splits the total of a purchase order (base 93.75%, delivery 2.5%, installation 2.08%, other the rest) */
function breakdown(total: number): [string, number][] {
  const base = Math.round(total * (450 / 480));
  const delivery = Math.round(total * (12 / 480));
  const install = Math.round(total * (10 / 480));
  return [
    ['Base Purchase Price', base],
    ['Delivery & Transportation', delivery],
    ['Installation & Commissioning', install],
    ['Other Charges (Testing, Training)', total - base - delivery - install]
  ];
}

export const ACQUISITION_COST = (l: FinLedger): FinPageConfig => {
  const total = l.acquisition.reduce((t, r) => t + r.cost, 0);
  const thisYear = l.acquisition.filter((r) => r.iso >= sampleDay(-730));
  const ytd = thisYear.reduce((t, r) => t + r.cost, 0);
  const ytdCapex = thisYear.filter((r) => r.status === 'Capitalized').reduce((t, r) => t + r.cost, 0);
  return {
  slug: 'acquisition-cost',
  title: 'Acquisition Cost',
  subtitle: 'Record and manage the purchase and acquisition cost of assets, including related expenses and capitalization.',
  icon: Coins,
  addLabel: 'Add Acquisition',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Assets (Capital)', value: String(l.acquisition.length), icon: Box, tone: 'purple' },
    { label: 'Total Acquisition Cost', value: inr(total), icon: Coins, tone: 'green' },
    { label: 'Last 24 Months', value: inr(ytd), icon: ShoppingCart, tone: 'amber' },
    { label: 'Avg. Cost per Asset', value: inr(l.acquisition.length ? Math.round(total / l.acquisition.length) : 0), icon: Percent, tone: 'pink' },
    { label: 'Capex (Last 24 Months)', value: inr(ytdCapex), icon: TrendingUp, tone: 'purple' },
    { label: 'Non-Capex (Last 24 Months)', value: inr(ytd - ytdCapex), icon: Calculator, tone: 'purple' }
  ],
  tabs: [
    { label: 'Acquisition Register', icon: List, view: { kind: 'main' } },
    { label: 'Purchase Orders', icon: ShoppingCart, view: { kind: 'group', by: 'poNo' } },
    { label: 'Invoices', icon: FileText, view: { kind: 'group', by: 'invoiceNo' } },
    { label: 'Capitalization', icon: Layers, view: { kind: 'group', by: 'status' } },
    { label: 'Cost Components', icon: Tag, view: { kind: 'widgets', ids: ['breakdown', 'details'] } },
    { label: 'Funding & Budget', icon: ChartColumn, view: { kind: 'group', by: 'category' } }
  ],
  register: {
    columns: [
      { key: 'assetId', label: 'Asset ID' },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'poNo', label: 'PO No.', required: true },
      { key: 'acquisitionDate', label: 'Acquisition Date', type: 'date', required: true },
      { key: 'cost', label: 'Acquisition Cost (INR)', type: 'money', bold: true, required: true },
      { key: 'status', label: 'Status', status: true, options: ['Capitalized', 'In Review', 'Pending'] },
      { key: 'vendor', label: 'Vendor', hidden: true },
      { key: 'invoiceNo', label: 'Invoice No.', hidden: true },
      { key: 'period', label: 'Period', hidden: true, computed: true }
    ],
    rows: l.acquisition.map((a) =>
      compute({ assetId: a.tag, assetName: a.name, category: a.category, poNo: a.poNo, acquisitionDate: a.date, cost: a.cost, status: a.status, vendor: a.vendor, invoiceNo: a.invoice })),
    idKey: 'assetId',
    searchKeys: ['assetId', 'assetName', 'poNo', 'invoiceNo', 'vendor'],
    searchPlaceholder: 'Search by asset, PO, invoice, vendor...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'status', label: 'Status' }, { key: 'period', label: 'Period' }],
    editable: true,
    compute,
    defaults: () => ({ category: 'HVAC', status: 'In Review' }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'cost', figureLabel: 'Acquisition Cost' }
  },
  layout: [{
    cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
    cells: [
      [{ type: 'register' }],
      [
        (r) => r && {
          id: 'details', type: 'kv', title: `${r['assetId']} – ${r['assetName']}`, icon: FileText, badge: String(r['status']), image: Snowflake,
          fields: [
            { label: 'Asset Category', value: r['category'] }, { label: 'Acquisition Date', value: r['acquisitionDate'] },
            { label: 'Vendor', value: r['vendor'] }, { label: 'Currency', value: 'INR' },
            { label: 'PO No.', value: r['poNo'] }, { label: 'Exchange Rate', value: '1.0000' },
            { label: 'Invoice No.', value: r['invoiceNo'] }, { label: 'Total Cost', value: inr(r['cost']) }
          ]
        },
        (r) => r && {
          id: 'breakdown', type: 'table', title: 'Cost Breakdown (INR)', icon: FileText,
          columns: [{ label: 'Item' }, { label: 'Amount', type: 'money' }],
          rows: breakdown(toNumber(r['cost'])),
          total: ['Total Acquisition Cost', toNumber(r['cost'])]
        },
        (r) => r && {
          type: 'pair', cols: '1fr 1fr', items: [
            {
              type: 'kv', title: 'Capitalization', icon: Layers, cols: 1,
              fields: [
                { label: 'Capitalized', value: r['status'] === 'Capitalized' ? 'Yes' : 'No' },
                { label: 'Asset Life', value: '8 Years' },
                { label: 'Depreciation Method', value: 'Straight Line' },
                { label: 'Residual Value', value: `${inr(Math.round(toNumber(r['cost']) * 0.1))} (10%)` }
              ]
            },
            {
              type: 'list', title: 'Attached Documents (3)', icon: Paperclip, style: 'docs',
              items: [{ title: `${r['poNo']}.pdf` }, { title: `Invoice-${r['invoiceNo']}.pdf` }, { title: 'Commissioning_Report.pdf' }]
            }
          ]
        }
      ]
    ]
  }]
};
};
