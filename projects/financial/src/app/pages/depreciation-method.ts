import { FIN_YEAR, FinLedger } from 'shared-ui';
import { bookModel } from './depreciation-assets';
import { AS_OF } from './common';
import { Calculator, CalendarDays, ChartColumn, Coins, Database, FileText, Layers, Link, List, Settings, TrendingDown, Box } from 'lucide-angular';
import { FinPageConfig, Row, Tone } from '../shared/fin.models';
import { toNumber } from '../shared/fin-format';
import { C, LILAC, bars } from './common';

const TYPE_TONES: Record<string, Tone> = { 'Straight Line': 'purple', 'Reducing Balance': 'blue', Accelerated: 'amber', 'Usage Based': 'green' };

interface Preview { id: string; name: string; cost: number; life: number; startYear: number }

interface Year {
  year: number;
  opening: number;
  dep: number;
  accum: number;
  closing: number;
}

/** Yearly schedule for the preview asset under the selected method */
function schedule(method: Row | null, PREVIEW: Preview): Year[] {
  const name = String(method?.['name'] ?? '');
  const type = String(method?.['type'] ?? 'Straight Line');
  const residualPct = toNumber(method?.['residual'] ?? 10) / 100;
  const { cost, life } = PREVIEW;
  const residual = Math.round(cost * residualPct);
  const base = cost - residual;
  const code = /\((\w+)\)/.exec(name)?.[1] ?? (type === 'Reducing Balance' ? 'WDV' : type === 'Accelerated' ? 'DDB' : 'SL');
  const syd = (life * (life + 1)) / 2;
  const out: Year[] = [];
  let bv = cost;
  let accum = 0;
  for (let i = 0; i < life; i++) {
    let dep: number;
    switch (code) {
      case 'DDB': dep = bv * (2 / life); break;
      case 'DB': dep = bv * (1.5 / life); break;
      case 'WDV': dep = bv * (1 - Math.pow(residual / cost || 0.1, 1 / life)); break;
      case 'SYD': dep = (base * (life - i)) / syd; break;
      default: dep = base / life;
    }
    // Never below the residual value; the last year books whatever is left
    dep = Math.round(i === life - 1 ? bv - residual : Math.min(dep, bv - residual));
    accum += dep;
    out.push({ year: PREVIEW.startYear + i, opening: bv, dep, accum, closing: bv - dep });
    bv -= dep;
  }
  return out;
}

export const DEPRECIATION_METHOD = (l: FinLedger): FinPageConfig => {
  const b = bookModel(l.assets);
  const BOOK_KPI = b.kpi;
  /** Asset used for the preview: the most valuable asset of the register, over 8 years from its purchase year */
  const top = [...l.assets].sort((x, y) => y.cost - x.cost)[0];
  const PREVIEW: Preview = top ? { id: top.tag, name: top.name, cost: top.cost, life: 8, startYear: Number(top.purchaseDate.slice(0, 4)) } : { id: '-', name: '-', cost: 0, life: 8, startYear: FIN_YEAR };
  return {
  slug: 'depreciation-method',
  title: 'Depreciation Method',
  subtitle: 'Define and manage depreciation methods and rules for calculating asset value over its useful life.',
  icon: Calculator,
  addLabel: 'Add Method',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Assets (Depreciable)', value: BOOK_KPI.count, icon: Layers, tone: 'purple' },
    { label: 'Total Asset Value', value: BOOK_KPI.cost, icon: Coins, tone: 'green' },
    { label: 'Accumulated Depreciation', value: BOOK_KPI.accum, icon: TrendingDown, tone: 'red' },
    { label: 'Net Book Value', value: BOOK_KPI.nbv, icon: Database, tone: 'purple' },
    { label: 'Depreciation (This Year)', value: `INR ${Math.round(BOOK_KPI.thisYear).toLocaleString('en-US')}`, icon: ChartColumn, tone: 'purple' },
    { label: 'Depreciation Run', value: 'Completed', icon: CalendarDays, tone: 'purple', valueTone: 'good', sub: `(${AS_OF.options[0].slice(3)})` }
  ],
  tabs: [
    { label: 'Depreciation Methods', icon: List, view: { kind: 'main' } },
    { label: 'Depreciation Calculation', icon: Calculator, view: { kind: 'widgets', ids: ['preview', 'schedule'] } },
    { label: 'Asset Depreciation', icon: Box, view: { kind: 'widgets', ids: ['schedule', 'details'] } },
    { label: 'Depreciation Journal', icon: FileText, view: { kind: 'widgets', ids: ['schedule'] } },
    { label: 'Method Assignment', icon: Link, view: { kind: 'group', by: 'type' } },
    { label: 'Settings', icon: Settings, view: { kind: 'widgets', ids: ['details'] } }
  ],
  register: {
    columns: [
      { key: 'name', label: 'Method Name', link: true },
      { key: 'type', label: 'Method Type', pill: TYPE_TONES },
      { key: 'description', label: 'Description', required: true },
      { key: 'status', label: 'Status', status: true, options: ['Active', 'Inactive'] },
      { key: 'basis', label: 'Calculation Basis', hidden: true },
      { key: 'applicability', label: 'Applicability', hidden: true },
      { key: 'defaultLife', label: 'Default Useful Life', hidden: true },
      { key: 'residual', label: 'Residual Value (%)', type: 'decimal', hidden: true },
      { key: 'proration', label: 'Proration', hidden: true, options: ['Yes (by days)', 'Yes (by months)', 'No'] }
    ],
    rows: [
      ['Straight Line (SL)', 'Straight Line', 'Equal depreciation over useful life.', '(Cost – Residual Value) ÷ Useful Life'],
      ['Written Down Value (WDV)', 'Reducing Balance', 'Higher depreciation in early years.', 'Book Value × WDV Rate'],
      ['Double Declining Balance (DDB)', 'Accelerated', 'Accelerated method (2 × SL rate).', 'Book Value × (2 ÷ Useful Life)'],
      ["Sum of Years' Digits (SYD)", 'Accelerated', 'Depreciation based on SYD formula.', '(Cost – Residual Value) × Remaining Life ÷ SYD'],
      ['Units of Production (UOP)', 'Usage Based', 'Based on actual usage/output.', '(Cost – Residual Value) × Units Used ÷ Total Units'],
      ['Declining Balance (DB)', 'Reducing Balance', 'Fixed % on reducing book value.', 'Book Value × Fixed Rate']
    ].map(([name, type, description, basis]) => ({
      name, type, description, status: 'Active', basis, applicability: 'All Depreciable Assets', defaultLife: 'As per Asset Category', residual: 10, proration: 'Yes (by days)'
    })),
    idKey: 'name',
    searchKeys: ['name', 'type', 'description'],
    searchPlaceholder: 'Search method by name, type...',
    filters: [{ key: 'type', label: 'Method Type' }, { key: 'status', label: 'Status' }],
    editable: true,
    noGrid: true,
    defaults: () => ({ type: 'Straight Line', status: 'Active', applicability: 'All Depreciable Assets', defaultLife: 'As per Asset Category', residual: 10, proration: 'Yes (by days)' })
  },
  layout: [
    {
      cols: 'minmax(0, 1.45fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [(r) => r && {
          id: 'details', type: 'kv', title: 'Method Details', icon: FileText, badge: String(r['status']), cols: 1,
          fields: [
            { label: 'Method Name', value: r['name'] },
            { label: 'Method Type', value: r['type'] },
            { label: 'Calculation Basis', value: r['basis'] },
            { label: 'Applicability', value: r['applicability'] },
            { label: 'Default Useful Life', value: r['defaultLife'] },
            { label: 'Residual Value (%)', value: `${toNumber(r['residual']).toFixed(2)} %` },
            { label: 'Proration', value: r['proration'] }
          ]
        }]
      ]
    },
    {
      cols: 'minmax(0, 1fr) minmax(0, 1fr)',
      cells: [
        [(r) => {
          const s = schedule(r, PREVIEW);
          return {
            id: 'preview', type: 'combo', title: `Depreciation Preview – ${PREVIEW.id} (${PREVIEW.name})`, icon: ChartColumn, yTitle: 'Amount (INR)',
            labels: s.map((y) => String(y.year)), showValues: false, stacked: true, height: 250,
            series: [bars('Depreciation', s.map((y) => y.dep), C.purple), bars('Book Value', s.map((y) => y.closing), LILAC)]
          };
        }],
        [(r) => {
          const s = schedule(r, PREVIEW);
          const last = s[s.length - 1];
          return {
            id: 'schedule', type: 'table', title: `Depreciation Schedule – ${PREVIEW.id} (${String(r?.['name'] ?? 'Straight Line (SL)')})`, icon: CalendarDays,
            columns: [
              { label: 'Year' }, { label: 'Opening Book Value (INR)', type: 'money' }, { label: 'Depreciation (INR)', type: 'money' },
              { label: 'Accum. Depreciation (INR)', type: 'money' }, { label: 'Closing Book Value (INR)', type: 'money' }
            ],
            rows: s.map((y) => [String(y.year), y.opening, y.dep, y.accum, y.closing]),
            total: [`Total (${s.length} Years)`, null, last.accum, last.accum, last.closing]
          };
        }]
      ]
    }
  ]
};
};
