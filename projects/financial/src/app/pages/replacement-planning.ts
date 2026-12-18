import { CalendarClock, CalendarDays, ChartColumn, ChartPie, ChartSpline, Coins, Gauge, Box, Lightbulb, List, TriangleAlert, Clock } from 'lucide-angular';
import { FinLedger, finFy } from 'shared-ui';
import { FinPageConfig } from '../shared/fin.models';
import { inr } from '../shared/fin-format';
import { C, CATEGORIES, bars, line, reportsTab } from './common';

export const REPLACEMENT_PLANNING = (l: FinLedger): FinPageConfig => {
  const rows = l.replacement;
  const fyList = [finFy(1), finFy(2), finFy(3)];
  const inFy = (fy: string) => rows.filter((r) => r.year === fy);
  const sumCost = (list: typeof rows) => list.reduce((a, r) => a + r.estCost, 0);
  const total = sumCost(rows);
  const fleet = l.assets.length;
  const avgAge = rows.length ? rows.reduce((a, r) => a + r.age, 0) / rows.length : 0;
  const byCategory = new Map<string, number>();
  for (const r of rows) byCategory.set(r.category, (byCategory.get(r.category) ?? 0) + r.estCost);
  const palette = [C.purple, C.blue, C.green, C.orange, C.pink, C.lavender];
  const sortedCats = [...byCategory.entries()].sort((a, b) => b[1] - a[1]);
  const slices = sortedCats.slice(0, 5).map(([name, value], i) => ({ name, value, color: palette[i] }));
  const rest = sortedCats.slice(5).reduce((a, [, v]) => a + v, 0);
  if (rest) slices.push({ name: 'Others', value: rest, color: palette[5] });
  const cond = (c: string) => (rows.length ? Math.round((rows.filter((r) => r.condition === c).length / rows.length) * 1000) / 10 : 0);
  const budget = (fy: string) => Math.round((sumCost(inFy(fy)) * 1.04) / 10_000) * 10_000;
  const top = sortedCats[0];
  return {
  slug: 'replacement-planning',
  title: 'Replacement Planning',
  subtitle: 'Identify, prioritize and plan asset replacement based on age, condition, cost and lifecycle.',
  icon: CalendarClock,
  period: { options: [`${finFy(1)} – ${finFy(3)}`, finFy(1), finFy(2), finFy(3)] },
  addLabel: 'Create Plan',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Assets Due for Replacement', value: String(rows.length), icon: Coins, tone: 'purple' },
    { label: 'Replacement Cost (Est.)', value: inr(total), icon: Coins, tone: 'purple' },
    { label: `Next Year (${fyList[0]})`, value: `${inFy(fyList[0]).length} Assets`, sub: inr(sumCost(inFy(fyList[0]))), icon: CalendarDays, tone: 'purple' },
    { label: fyList[1], value: `${inFy(fyList[1]).length} Assets`, sub: inr(sumCost(inFy(fyList[1]))), icon: CalendarDays, tone: 'purple' },
    { label: `${fyList[2]} and Beyond`, value: `${inFy(fyList[2]).length} Assets`, sub: inr(sumCost(inFy(fyList[2]))), icon: CalendarDays, tone: 'purple' },
    { label: 'Avg. Asset Age', value: `${avgAge.toFixed(1)} yrs`, icon: Clock, tone: 'purple', valueTone: 'good' },
    { label: '% of Asset Fleet', value: `${fleet ? ((rows.length / fleet) * 100).toFixed(1) : '0.0'}%`, icon: Gauge, tone: 'purple', valueTone: 'good' }
  ],
  tabs: [
    { label: 'Replacement Overview', icon: List, view: { kind: 'main' } },
    { label: 'Replacement Schedule', icon: CalendarDays, view: { kind: 'group', by: 'replacementYear' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'By Condition', icon: ChartColumn, view: { kind: 'group', by: 'condition' } },
    { label: 'By Risk / Criticality', icon: TriangleAlert, view: { kind: 'group', by: 'priority' } },
    { label: 'Lifecycle Analysis', icon: ChartSpline, view: { kind: 'widgets', ids: ['trend', 'condition', 'summary', 'insights'] } },
    reportsTab()
  ],
  register: {
    title: 'Assets Due for Replacement',
    columns: [
      { key: 'assetId', label: 'Asset ID', link: true },
      { key: 'assetName', label: 'Asset Name', required: true },
      { key: 'category', label: 'Category', options: CATEGORIES },
      { key: 'age', label: 'Age (Years)', type: 'int', required: true },
      { key: 'condition', label: 'Condition', pill: { Poor: 'red', Fair: 'amber', Good: 'green', Excellent: 'teal' } },
      { key: 'replacementYear', label: 'Replacement Year', options: [finFy(1), finFy(2), finFy(3), finFy(4)] },
      { key: 'estCost', label: 'Est. Cost (INR)', type: 'money', bold: true, required: true },
      { key: 'priority', label: 'Priority', pill: { High: 'red', Medium: 'amber', Low: 'green' } }
    ],
    rows: rows.map((r) => ({ assetId: r.tag, assetName: r.name, category: r.category, age: r.age, condition: r.condition, replacementYear: r.year, estCost: r.estCost, priority: r.priority })),
    idKey: 'assetId',
    searchKeys: ['assetId', 'assetName', 'category'],
    searchPlaceholder: 'Search by asset ID, name...',
    filters: [{ key: 'category', label: 'Category' }, { key: 'condition', label: 'Condition' }, { key: 'priority', label: 'Priority' }],
    defaults: () => ({ category: 'HVAC', condition: 'Fair', replacementYear: finFy(1), priority: 'Medium' }),
    card: { title: 'assetId', subtitle: 'assetName', figure: 'estCost', figureLabel: 'Est. Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1fr) minmax(0, 1fr) minmax(0, 0.9fr)',
      cells: [
        [{
          id: 'trend', type: 'combo', title: 'Replacement Cost Trend (INR)', icon: ChartColumn, labels: fyList,
          series: [bars('Replacement Cost (INR)', fyList.map((fy) => sumCost(inFy(fy)))), line('Assets (Count)', fyList.map((fy) => inFy(fy).length))], rightMax: Math.max(5, Math.ceil(rows.length * 1.1))
        }],
        [{
          type: 'donut', title: 'Replacement Cost by Asset Category', icon: ChartPie, center: inr(total),
          slices
        }],
        [{
          id: 'condition', type: 'hbars', title: 'Replacement by Condition', icon: Gauge,
          rows: [
            { label: 'Poor (Replace Now)', pct: cond('Poor'), color: C.red },
            { label: 'Fair (Plan Soon)', pct: cond('Fair'), color: '#f5b700' },
            { label: 'Good (2–3 Years)', pct: cond('Good'), color: C.green }
          ]
        }]
      ]
    },
    {
      cols: 'minmax(0, 1.6fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'summary', type: 'table', title: 'Replacement Plan Summary', icon: CalendarDays,
            columns: [{ label: 'Year' }, { label: 'No. of Assets', type: 'int' }, { label: 'Replacement Cost (INR)', type: 'money' }, { label: 'CAPEX Budget (INR)', type: 'money' }, { label: 'Variance (INR)', type: 'gainloss' }],
            rows: fyList.map((fy) => [fy, inFy(fy).length, sumCost(inFy(fy)), budget(fy), budget(fy) - sumCost(inFy(fy))]),
            total: ['Total', rows.length, total, fyList.reduce((a, fy) => a + budget(fy), 0), fyList.reduce((a, fy) => a + budget(fy) - sumCost(inFy(fy)), 0)]
          },
          {
            id: 'insights', type: 'list', title: 'Key Insights', icon: Lightbulb, style: 'check',
            items: [
              { title: `${rows.length} assets (${fleet ? ((rows.length / fleet) * 100).toFixed(1) : '0.0'}% of the fleet) are due for replacement.` },
              { title: `Total estimated replacement cost: ${inr(total)} (${fyList[0]} – ${fyList[2]}).` },
              { title: top ? `Highest replacement spend: ${top[0]} (${total ? ((top[1] / total) * 100).toFixed(1) : '0.0'}%).` : 'No replacement spend planned.' },
              { title: `${inFy(fyList[0]).length} assets (${inr(sumCost(inFy(fyList[0])))}) recommended for replacement in ${fyList[0]}.` }
            ]
          }
        ]
      ]
    }
  ]
};
};
