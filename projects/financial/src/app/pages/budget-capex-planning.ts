import { ChartColumn, ChartPie, ChartSpline, ClipboardList, Coins, FileText, FolderOpen, Gauge, Layers, List, Scale, Settings, TriangleAlert, Users } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { FinLedger, finFy } from 'shared-ui';
import { inr, toNumber } from '../shared/fin-format';
import { C, LILAC, MONTHS_FY, bars, reportsTab } from './common';

const STATUS_OPTIONS = ['Approved', 'In Planning', 'Draft', 'Rejected'];

const fy = (label: string) => [
  { label: 'CAPEX (INR)', type: 'money' as const, group: `${label} (Plan)` },
  { label: 'OPEX (INR)', type: 'money' as const, group: `${label} (Plan)` },
  { label: 'Total (INR)', type: 'money' as const, group: `${label} (Plan)`, bold: true }
];

export const BUDGET_CAPEX_PLANNING = (l: FinLedger): FinPageConfig => {
  const fys = [finFy(1), finFy(2), finFy(3)];
  const GROWTH = 1.05;
  const reps = l.replacement;
  const catOf = (c: string) => c;
  const cats = [...new Set(l.assets.map((a) => catOf(a.category)))].sort();
  const opexOf = (c: string) => l.tco.filter((r) => r.category === c).reduce((a, r) => a + r.maintenance + r.parts + r.labor, 0);
  const capexOf = (c: string, fy: string) => reps.filter((r) => r.category === c && r.year === fy).reduce((a, r) => a + r.estCost, 0);
  const round = (v: number) => Math.round(v / 1000) * 1000;
  const ANNUAL: (string | number | null)[][] = cats.map((c) => {
    const row: (string | number | null)[] = [c];
    fys.forEach((fy, i) => {
      const cap = capexOf(c, fy);
      const op = round(opexOf(c) * Math.pow(GROWTH, i + 1));
      row.push(cap || null, op, (cap || 0) + op);
    });
    return row;
  });
  const colSum = (i: number) => ANNUAL.reduce((a, r) => a + (Number(r[i]) || 0), 0);
  const first = { capex: colSum(1), opex: colSum(2), total: colSum(3) };
  // CAPEX plan: the replacements of the next financial year, largest first, then the year after
  const quarterOf = (fy: string, i: number) => (fy === fys[0] ? `Q${(i % 4) + 1} ${fy.slice(3)}` : fy === fys[1] ? `Q${(i % 4) + 1} ${fy.slice(3)}` : fy);
  const plan = [...reps].filter((r) => r.priority !== 'Low' || r.year === fys[0]).sort((a, b) => a.year.localeCompare(b.year) || b.estCost - a.estCost).slice(0, 14);
  const planRows = plan.map((r, i) => ({
    project: `Replace ${r.name} (${r.tag})`, category: r.category, plannedDate: quarterOf(r.year, i), budget: r.estCost,
    status: r.priority === 'High' ? 'Approved' : r.priority === 'Medium' ? 'In Planning' : 'Draft'
  }));
  const committed = planRows.filter((r) => r.status === 'Approved' && r.plannedDate.endsWith(fys[0].slice(3))).reduce((a, r) => a + r.budget, 0);
    const budgetTotal = first.total;
  const mo = l.monthly;
  const actualMonthly = MONTHS_FY.map((_, i) => (i < mo.maintenance.length ? mo.maintenance[i] + mo.parts[i] + mo.labor[i] : 0));
  const monthlyBudget = Math.round(l.totals.opex ? ((mo.maintenance.reduce((a, v) => a + v, 0) + mo.parts.reduce((a, v) => a + v, 0) + mo.labor.reduce((a, v) => a + v, 0)) / mo.maintenance.length) * 1.08 : 0);
  const budgetMonthly = MONTHS_FY.map(() => monthlyBudget);
  const hbar = cats.map((c) => {
    const b = capexOf(c, fys[0]);
    const done = planRows.filter((r) => r.category === c && r.status === 'Approved' && r.plannedDate.endsWith(fys[0].slice(3))).reduce((a, r) => a + r.budget, 0);
    return { label: c, pct: b ? Math.round((done / b) * 100) : 0 };
  });
  const slice = (name: string, value: number, color: string) => ({ name, value, color });
  const high = reps.filter((r) => r.priority === 'High' && r.year === fys[0]).reduce((a, r) => a + r.estCost, 0);
  const med = reps.filter((r) => r.priority !== 'High' && r.year === fys[0]).reduce((a, r) => a + r.estCost, 0);
  const later = reps.filter((r) => r.year !== fys[0]).reduce((a, r) => a + r.estCost, 0);
  const energyBudget = round(l.totals.energy * GROWTH);
  return {
  slug: 'budget-capex-planning',
  title: 'Budget / CAPEX Planning',
  subtitle: 'Plan, allocate and track asset acquisition (CAPEX) and major lifecycle budgets across periods.',
  icon: Coins,
  period: { options: fys.map((x) => `${x} (Jan – Dec)`) },
  addLabel: 'Create Plan',
  actions: ['import', 'export'],
  kpis: [
    { label: `Total Budget (${fys[0]})`, value: inr(budgetTotal), icon: Coins, tone: 'purple' },
    { label: 'CAPEX Budget', value: inr(first.capex), icon: FolderOpen, tone: 'purple' },
    { label: 'OPEX Budget', value: inr(first.opex), icon: Settings, tone: 'purple' },
    { label: 'Committed (Approved CAPEX)', value: inr(committed), icon: ChartColumn, tone: 'purple' },
    { label: 'Utilization', value: `${budgetTotal ? ((committed / budgetTotal) * 100).toFixed(1) : '0.0'}%`, icon: Gauge, tone: 'grey', valueTone: 'good' },
    { label: 'Remaining Budget', value: inr(Math.max(0, budgetTotal - committed)), icon: Scale, tone: 'purple' }
  ],
  tabs: [
    { label: 'Plan Overview', icon: List, view: { kind: 'main' } },
    { label: 'CAPEX Plan', icon: ClipboardList, view: { kind: 'layout', rows: [{ cols: '1fr', cells: [[{ type: 'register' }]] }] } },
    { label: 'Budget by Category', icon: Layers, view: { kind: 'widgets', ids: ['utilization', 'allocation', 'annual'] } },
    { label: 'Budget by Project', icon: Users, view: { kind: 'group', by: 'status' } },
    { label: 'Variance Analysis', icon: ChartSpline, view: { kind: 'widgets', ids: ['budgetActual', 'utilization'] } },
    { label: 'Forecast', icon: ChartColumn, view: { kind: 'widgets', ids: ['annual'] } },
    reportsTab()
  ],
  register: {
    title: 'CAPEX Plan – Investments',
    columns: [
      { key: 'project', label: 'Investment / Project', link: true },
      { key: 'category', label: 'Asset Category', required: true },
      { key: 'plannedDate', label: 'Planned Date', options: [1, 2, 3, 4].map((q) => `Q${q} ${fys[0].slice(3)}`).concat([1, 2, 3, 4].map((q) => `Q${q} ${fys[1].slice(3)}`), [fys[2]]) },
      { key: 'budget', label: 'Budget (INR)', type: 'money', bold: true, required: true },
      { key: 'status', label: 'Status', status: true, options: STATUS_OPTIONS }
    ],
    rows: planRows,
    idKey: 'project',
    searchKeys: ['project', 'category'],
    searchPlaceholder: 'Search by project, category...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'status', label: 'Status' }],
    editable: true,
    noGrid: true,
    defaults: () => ({ plannedDate: `Q1 ${fys[0].slice(3)}`, status: 'Draft' })
  },
  layout: [
    {
      cols: 'minmax(0, 1.15fr) minmax(0, 1fr)',
      cells: [
        [{
          id: 'budgetActual', type: 'combo', title: 'Budget vs. Actual (YTD)', icon: ChartColumn, labels: MONTHS_FY, showValues: false,
          series: [
            bars('Budget (INR)', budgetMonthly),
            bars('Actual (INR)', actualMonthly, LILAC)
          ]
        }],
        [{
          id: 'allocation', type: 'donut', title: 'Budget Allocation', icon: ChartPie, center: inr(high + med + later + first.opex + energyBudget),
          slices: [
            slice('Replacement – High Priority', high, C.purple), slice('Replacement – Other Priorities', med, C.blue), slice('Replacement – Later Years', later, C.green),
            slice('Maintenance & Labor (OPEX)', first.opex, C.pink), slice('Energy (OPEX)', energyBudget, C.orange)
          ]
        }]
      ]
    },
    {
      cols: 'minmax(0, 1.5fr) minmax(0, 1fr)',
      cells: [
        [(_, rows) => ({
          id: 'plan', type: 'table', title: 'CAPEX Plan – Key Investments', icon: ClipboardList, numbered: true, action: { label: 'View plan', tab: 1 },
          columns: [{ label: 'Investment / Project' }, { label: 'Asset Category' }, { label: 'Planned Date' }, { label: 'Budget (INR)', type: 'money' }, { label: 'Status', status: true }],
          rows: rows.slice(0, 5).map((r) => [r['project'], r['category'], r['plannedDate'], toNumber(r['budget']), r['status']])
        })],
        [{
          id: 'utilization', type: 'hbars', title: 'Budget Utilization by Category', icon: TriangleAlert,
          rows: hbar
        }]
      ]
    },
    {
      cols: '1fr',
      cells: [[{
        id: 'annual', type: 'table', title: 'Annual Budget Planning (3-Year View)', icon: FileText,
        columns: [{ label: 'Asset Category' }, ...fys.flatMap((x) => fy(x))],
        rows: ANNUAL,
        total: ['Total', ...Array.from({ length: 9 }, (_, i) => colSum(i + 1))]
      }]]
    }
  ]
};
};
