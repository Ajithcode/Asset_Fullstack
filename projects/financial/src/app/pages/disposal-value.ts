import { ChartColumn, ChartPie, ChartSpline, Coins, FileText, Gauge, List, Box, Recycle, Snowflake, Tag, TrendingDown } from 'lucide-angular';
import { FinLedger, SAMPLE_DISPOSALS, SAMPLE_NOW, mockOnly, sampleAssetByTag } from 'shared-ui';
import { FinPageConfig, Row } from '../shared/fin.models';
import { inr, signTone, toNumber } from '../shared/fin-format';
import { C, CATEGORIES, DISPOSAL_TONES, MONTHS_YTD, PERIOD_YTD, bars, line, reportsTab } from './common';

const TYPE_OF: Record<string, string> = { Sell: 'Sale', Auction: 'Sale', Scrap: 'Scrap', Recycle: 'Scrap', Donate: 'Scrap', 'Return to Vendor': 'Trade-in' };
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const dateOf = (daysAgo: number) => new Date(SAMPLE_NOW.getTime() - daysAgo * 86_400_000);
const fmtDate = (daysAgo: number) => {
  const d = dateOf(daysAgo);
  return `${String(d.getDate()).padStart(2, '0')} ${MON[d.getMonth()]} ${d.getFullYear()}`;
};
const YEAR_MS = 365.25 * 86_400_000;

type Raw = [tag: string, name: string, category: string, type: string, date: string, book: number, value: number, status: string, month: number];

function compute(row: Row): Row {
  return { ...row, gainLoss: toNumber(row['disposalValue']) - toNumber(row['bookValue']) };
}

export const DISPOSAL_VALUE = (l: FinLedger): FinPageConfig => {
  const tags = new Set(l.assets.map((a) => a.tag));
  /** One row per disposal request of the shared dataset that is Approved or Completed (Pending / Draft / Rejected / Cancelled have no value yet). */
  const RAW: Raw[] = mockOnly(
    () =>
      SAMPLE_DISPOSALS.filter((d) => (d.status === 'Completed' || d.status === 'Approved') && tags.has(d.assetTag)).map((d) => {
        const a = sampleAssetByTag(d.assetTag)!;
        const age = Math.max(0, (SAMPLE_NOW.getTime() - new Date(a.purchaseDate).getTime()) / YEAR_MS);
        const book = Math.round(a.cost * Math.max(0.1, 1 - (age / 8) * 0.9));
        const when = dateOf(d.daysAgo);
        return [a.tag, a.name, a.category, TYPE_OF[d.method] ?? 'Scrap', fmtDate(d.daysAgo), book, d.value, d.status === 'Completed' ? 'Completed' : 'In Progress', when.getFullYear() === SAMPLE_NOW.getFullYear() ? when.getMonth() : -1] as Raw;
      }),
    []
  );
  const DONE = RAW.filter((r) => r[7] === 'Completed');
  const sumOf = (rows: Raw[], i: 5 | 6) => rows.reduce((t, r) => t + r[i], 0);
  const gains = DONE.reduce((t, r) => t + Math.max(0, r[6] - r[5]), 0);
  const losses = DONE.reduce((t, r) => t + Math.max(0, r[5] - r[6]), 0);
  const n = (v: number) => inr(v);
  const BY_TYPE = ['Sale', 'Trade-in', 'Scrap'].map((t) => {
    const rows = DONE.filter((r) => r[3] === t);
    return ['' + t, rows.length, sumOf(rows, 5), sumOf(rows, 6), sumOf(rows, 6) - sumOf(rows, 5)] as [string, number, number, number, number];
  });
  const monthValue = MONTHS_YTD.map((_, i) => DONE.filter((r) => r[8] === i).reduce((t, r) => t + r[6], 0));
  const monthCount = MONTHS_YTD.map((_, i) => DONE.filter((r) => r[8] === i).length);
  return {
  slug: 'disposal-value',
  title: 'Disposal Value',
  subtitle: 'Track asset disposal, sale, and salvage value with financial impact (gain or loss) and update asset lifecycle.',
  icon: Recycle,
  period: PERIOD_YTD,
  addLabel: 'Add Disposal',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Disposal Value', value: n(sumOf(DONE, 6)), icon: Coins, tone: 'purple' },
    { label: 'Total Book Value (Disposed Assets)', value: n(sumOf(DONE, 5)), icon: Tag, tone: 'purple' },
    { label: 'Gain on Disposal', value: n(gains), icon: ChartColumn, tone: 'purple', valueTone: 'good' },
    { label: 'Loss on Disposal', value: n(losses), icon: TrendingDown, tone: 'red', valueTone: 'bad' },
    { label: 'Assets Disposed', value: String(DONE.length), icon: Recycle, tone: 'purple' },
    { label: '% of Assets Disposed', value: `${((DONE.length / (l.assets.length || 1)) * 100).toFixed(1)}%`, icon: Gauge, tone: 'purple', valueTone: 'good' }
  ],
  tabs: [
    { label: 'Disposal Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'Gain / Loss Analysis', icon: ChartColumn, view: { kind: 'group', by: 'disposalType' } },
    { label: 'Disposal Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'byCategory', 'summary'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'disposalType', label: 'Disposal Type', pill: DISPOSAL_TONES },
      { key: 'disposalDate', label: 'Disposal Date', type: 'date', required: true },
      { key: 'bookValue', label: 'Book Value (INR)', type: 'money', required: true },
      { key: 'disposalValue', label: 'Disposal Value (INR)', type: 'money', required: true },
      { key: 'gainLoss', label: 'Gain / (Loss) (INR)', type: 'gainloss', computed: true },
      { key: 'status', label: 'Status', status: true, options: ['Completed', 'Pending', 'In Progress'] }
    ],
    rows: RAW.map(([assetId, assetName, category, disposalType, disposalDate, bookValue, disposalValue, status]) =>
      compute({ assetId, assetName, category, disposalType, disposalDate, bookValue, disposalValue, status })),
    idKey: 'assetId',
    dateKey: 'disposalDate',
    searchKeys: ['assetId', 'assetName', 'category'],
    searchPlaceholder: 'Search by asset ID, asset name...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'disposalType', label: 'Disposal Type' }, { key: 'status', label: 'Status' }],
    editable: true,
    compute,
    defaults: () => ({ category: 'HVAC', disposalType: 'Sale', status: 'Pending' }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'disposalValue', figureLabel: 'Disposal Value' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'trend', type: 'combo', title: 'Disposal Value Trend', icon: ChartColumn, labels: MONTHS_YTD, yTitle: 'Value (INR)',
            series: [bars('Disposal Value (INR)', monthValue), line('Assets Disposed', monthCount)],
            rightMax: Math.max(5, Math.max(...monthCount, 1) + 2)
          },
          {
            id: 'byCategory', type: 'donut', title: 'Disposal Value by Category', icon: ChartPie, center: n(sumOf(DONE, 6)),
            slices: [...new Set(DONE.map((r) => r[2]))].map((cat, i) => ({
              name: cat, value: sumOf(DONE.filter((r) => r[2] === cat), 6), color: [C.purple, C.blue, C.green, C.orange, C.pink, '#f5d48a'][i % 6]
            }))
          }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1fr) minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          type: 'kv', title: `Disposal Details – ${r['assetId']} (${r['assetName']})`, icon: FileText, image: Snowflake,
          fields: [
            { label: 'Asset ID', value: r['assetId'], link: true }, { label: 'Disposal Date', value: r['disposalDate'] },
            { label: 'Asset Name', value: r['assetName'] }, { label: 'Book Value', value: inr(r['bookValue']) },
            { label: 'Category', value: r['category'] }, { label: 'Disposal Value', value: inr(r['disposalValue']) },
            { label: 'Disposal Type', value: r['disposalType'] },
            { label: 'Gain / (Loss)', value: inr(r['gainLoss'], 'gainloss'), tone: signTone(r['gainLoss'], 'gainloss') ?? undefined, highlight: true }
          ]
        }],
        [{
          id: 'summary', type: 'table', title: 'Gain / Loss Summary', icon: FileText,
          columns: [{ label: 'Type' }, { label: 'No. of Assets', type: 'int' }, { label: 'Book Value (INR)', type: 'money' }, { label: 'Disposal Value (INR)', type: 'money' }, { label: 'Gain / (Loss) (INR)', type: 'gainloss' }],
          rows: BY_TYPE,
          total: ['Total', DONE.length, sumOf(DONE, 5), sumOf(DONE, 6), sumOf(DONE, 6) - sumOf(DONE, 5)]
        }]
      ]
    }
  ]
};
};
