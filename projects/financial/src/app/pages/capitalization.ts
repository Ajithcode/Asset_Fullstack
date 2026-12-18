import { ArrowLeftRight, Calculator, ChartColumn, ChartPie, Coins, Database, FileText, Layers, List, ScrollText, ShieldCheck, Snowflake, TrendingUp } from 'lucide-angular';
import { FinLedger, sampleDay } from 'shared-ui';
import { FinPageConfig, Row } from '../shared/fin.models';
import { inr, toNumber } from '../shared/fin-format';
import { CATEGORIES } from './common';

const ASSET_CLASS: Record<string, string> = {
  HVAC: 'Mechanical Equipment', Mechanical: 'Mechanical Equipment', Electrical: 'Electrical Equipment', ELV: 'Building Systems',
  Security: 'Security Systems', 'Access Control': 'Security Systems', 'Fire & Safety': 'Life Safety Systems', IT: 'IT Equipment',
  'Power Generation': 'Electrical Equipment', 'Material Handling': 'Mechanical Equipment', 'IT Equipment': 'IT Equipment', 'Safety & Security': 'Life Safety Systems', 'Renewable Energy': 'Electrical Equipment'
};

function compute(row: Row): Row {
  const capitalized = toNumber(row['acquisition']) + toNumber(row['installation']) + toNumber(row['other']);
  return { ...row, capitalized, period: String(row['capDate'] ?? '').slice(-4) || '-' };
}

export const CAPITALIZATION = (l: FinLedger): FinPageConfig => {
  const rows = l.capitalization;
  const value = (c: (typeof rows)[number]) => c.acquisition + c.installation + c.other;
  const done = rows.filter((c) => c.status === 'Capitalized');
  const total = done.reduce((t, c) => t + value(c), 0);
  const thisYear = done.filter((c) => c.iso >= sampleDay(-730)).reduce((t, c) => t + value(c), 0);
  const lastYear = done.filter((c) => c.iso < sampleDay(-730) && c.iso >= sampleDay(-1460)).reduce((t, c) => t + value(c), 0);
  const change = lastYear ? ((thisYear - lastYear) / lastYear) * 100 : 0;
  return {
  slug: 'capitalization',
  title: 'Capitalized Cost',
  subtitle: "Manage asset capitalization by combining acquisition, installation and related costs, and maintain the asset's capital value.",
  icon: Layers,
  addLabel: 'Capitalize Asset',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Capitalized Assets', value: String(done.length), icon: Database, tone: 'purple' },
    { label: 'Total Capitalized Value', value: inr(total), icon: Coins, tone: 'green' },
    { label: 'Capitalized (Last 24 Months)', value: inr(thisYear), icon: ChartColumn, tone: 'amber' },
    { label: 'Avg. Capitalized Value', value: inr(done.length ? Math.round(total / done.length) : 0), icon: Calculator, tone: 'purple' },
    { label: 'Vs. Previous 24 Months', value: `${change > 0 ? '+' : ''}${change.toFixed(1)}%`, icon: TrendingUp, tone: change >= 0 ? 'green' : 'red', valueTone: change >= 0 ? 'good' : 'bad' },
    { label: 'Not Yet Capitalized', value: String(rows.length - done.length), icon: ChartPie, tone: 'purple' }
  ],
  tabs: [
    { label: 'Capitalization Register', icon: List, view: { kind: 'main' } },
    { label: 'Cost Aggregation', icon: Layers, view: { kind: 'group', by: 'category' } },
    { label: 'Capitalization Rules', icon: ScrollText, view: { kind: 'widgets', ids: ['accounting', 'link'] } },
    { label: 'Capitalized Assets', icon: Database, view: { kind: 'group', by: 'status' } },
    { label: 'Adjustment & Transfer', icon: ArrowLeftRight, view: { kind: 'group', by: 'location' } },
    {
      label: 'Audit Trail',
      icon: ShieldCheck,
      view: {
        kind: 'layout',
        rows: [{
          cols: '1fr',
          cells: [[(_, rows) => ({
            type: 'table', title: 'Capitalization Audit Trail', icon: ShieldCheck,
            columns: [{ label: 'Date', type: 'date' }, { label: 'Asset ID' }, { label: 'Asset Name' }, { label: 'Action' }, { label: 'Capitalized Cost (INR)', type: 'money' }, { label: 'Status', status: true }],
            rows: rows.map((r) => [r['capDate'], r['assetId'], r['assetName'], r['status'] === 'Capitalized' ? 'Asset capitalized' : 'Capitalization requested', toNumber(r['capitalized']), r['status']])
          })]]
        }]
      }
    }
  ],
  register: {
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'acquisition', label: 'Acquisition Cost (INR)', type: 'money', required: true },
      { key: 'installation', label: 'Installation Cost (INR)', type: 'money' },
      { key: 'other', label: 'Other Cost (INR)', type: 'money' },
      { key: 'capitalized', label: 'Capitalized Cost (INR)', type: 'money', highlight: true, computed: true },
      { key: 'capDate', label: 'Capitalization Date', type: 'date', required: true },
      { key: 'status', label: 'Status', status: true, options: ['Capitalized', 'Pending'] },
      { key: 'location', label: 'Asset Location', hidden: true },
      { key: 'poNo', label: 'PO No.', hidden: true },
      { key: 'insNo', label: 'Installation ID', hidden: true },
      { key: 'usefulLife', label: 'Useful Life (Years)', type: 'int', hidden: true },
      { key: 'period', label: 'Period', hidden: true, computed: true }
    ],
    rows: rows.map((c) =>
      compute({
        assetId: c.tag, assetName: c.name, category: c.category, acquisition: c.acquisition, installation: c.installation, other: c.other, capDate: c.date,
        status: c.status, location: c.location, poNo: c.poNo, insNo: c.insNo, usefulLife: c.usefulLife
      })),
    idKey: 'assetId',
    dateKey: 'capDate',
    searchKeys: ['assetId', 'assetName', 'poNo', 'insNo', 'location'],
    searchPlaceholder: 'Search by asset, tag, PO, project...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'status', label: 'Status' }, { key: 'period', label: 'Period' }],
    editable: true,
    compute,
    defaults: () => ({ category: 'HVAC', status: 'Pending', usefulLife: 8, installation: 0, other: 0 }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'capitalized', figureLabel: 'Capitalized Cost' }
  },
  layout: [{
    cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
    cells: [
      [{ type: 'register' }],
      [
        (r) => r && {
          type: 'kv', title: 'Capitalization Details', icon: FileText, badge: String(r['status']), image: Snowflake,
          fields: [
            { label: 'Asset', value: `${r['assetId']} – ${r['assetName']}` }, { label: 'Capitalization Date', value: r['capDate'] },
            { label: 'Asset Category', value: r['category'] }, { label: 'Capitalized Cost', value: inr(r['capitalized']) },
            { label: 'Asset Location', value: r['location'] }, { label: 'Status', value: r['status'] },
            { label: 'Useful Life', value: `${r['usefulLife'] ?? 8} Years` }
          ]
        },
        (r) => r && {
          type: 'table', title: 'Costing Breakdown', icon: Layers,
          columns: [{ label: 'Cost Component' }, { label: 'Amount (INR)', type: 'money' }],
          rows: [
            [`Acquisition Cost (${r['poNo'] ?? '-'})`, toNumber(r['acquisition'])],
            [`Installation & Commissioning (${r['insNo'] ?? '-'})`, toNumber(r['installation'])],
            ['Other Direct Cost (Testing, Freight, etc.)', toNumber(r['other'])]
          ],
          total: ['Total Capitalized Cost', toNumber(r['capitalized'])]
        },
        (r) => r && {
          id: 'accounting', type: 'kv', title: 'Accounting / Financial', icon: Calculator, cols: 1,
          fields: [
            { label: 'GL Account', value: '1005 – Fixed Assets (Plant & Equipment)' },
            { label: 'Capitalization Method', value: 'Direct Capitalization' },
            { label: 'Asset Class', value: ASSET_CLASS[String(r['category'])] ?? 'Other Fixed Assets' },
            { label: 'Book Value (as of today)', value: inr(r['capitalized']) }
          ]
        },
        (r) => r && {
          id: 'link', type: 'kv', title: 'Depreciation Link', icon: TrendingUp, cols: 1,
          fields: [{
            label: 'Depreciation Profile',
            value: `Straight Line – ${r['usefulLife'] ?? 8} Years (${inr(Math.round(toNumber(r['capitalized']) / Math.max(1, toNumber(r['usefulLife'] ?? 8))))} / Year)`
          }],
          button: { label: 'View Depreciation', to: 'depreciation-method' }
        }
      ]
    ]
  }]
};
};
