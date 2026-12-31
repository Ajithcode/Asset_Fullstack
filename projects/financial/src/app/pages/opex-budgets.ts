import { Box, Calculator, ChartColumn, ChartSpline, CircleCheck, Coins, FileText, Gauge, List, Wallet } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { C, bars, line, reportsTab } from './common';

/**
 * OPEX Budgets (api builds only): the yearly OPEX budget of each asset category, GET /api/financial/opex-budgets (RegisterCatalog.OpexBudgets).
 * Budget / CAPEX Planning uses them for its OPEX figures (projected from last year where a year has no budget).
 * Key figures and charts come from the screen's summary (the same budget plan as Budget / CAPEX Planning).
 */
export const OPEX_BUDGETS = (): FinPageConfig => ({
  slug: 'opex-budgets',
  title: 'OPEX Budgets',
  subtitle: 'Set the yearly operating budget of each asset category; Budget / CAPEX Planning projects OPEX from last year for years without one.',
  icon: Wallet,
  addLabel: 'Add Budget',
  actions: ['import', 'export'],
  kpis: [
    { label: 'OPEX Budget', value: '-', icon: Wallet, tone: 'purple' },
    { label: 'CAPEX Plan', value: '-', icon: Calculator, tone: 'purple' },
    { label: 'Total Budget', value: '-', icon: Coins, tone: 'purple' },
    { label: 'Committed (Approved CAPEX)', value: '-', icon: CircleCheck, tone: 'green' },
    { label: 'Utilization', value: '-', icon: Gauge, tone: 'purple' },
    { label: 'Remaining', value: '-', icon: Coins, tone: 'green' }
  ],
  tabs: [
    { label: 'OPEX Budget Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset Category', icon: Box, view: { kind: 'group', by: 'category' } },
    { label: 'Budget vs. Actual', icon: ChartSpline, view: { kind: 'widgets', ids: ['monthly', 'annual'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'budgetId', label: 'Budget', link: true, noForm: true },
      { key: 'category', label: 'Asset Category', required: true },
      { key: 'year', label: 'Year', type: 'int', required: true },
      { key: 'amount', label: 'Amount', type: 'money', required: true, bold: true },
      { key: 'notes', label: 'Notes' }
    ],
    rows: [],
    idKey: 'budgetId',
    searchKeys: ['budgetId', 'category', 'notes'],
    searchPlaceholder: 'Search by budget, asset category...',
    filters: [{ key: 'category', label: 'Asset Category' }],
    editable: true,
    defaults: () => ({ year: new Date().getFullYear() + 1 }),
    card: { title: 'budgetId', subtitle: 'category', figure: 'amount', figureLabel: 'Amount' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.5fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'monthly', type: 'combo', title: 'OPEX Budget vs. Actual (This Year)', icon: ChartColumn, labels: [], yTitle: 'Amount',
            series: [bars('Budget', []), line('Actual', [], C.orange, 'left')]
          }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1.2fr) minmax(0, 1fr)',
      cells: [
        [{ id: 'annual', type: 'table', title: 'OPEX by Asset Category and Year', icon: Box, columns: [{ label: 'Category' }], rows: [] }],
        [(r) => r && {
          id: 'details', type: 'kv', title: `Budget Details – ${r['budgetId']}`, icon: FileText, cols: 1,
          fields: [
            { label: 'Asset Category', value: r['category'] }, { label: 'Year', value: r['year'] },
            { label: 'Amount', value: r['amount'], type: 'money', highlight: true }, { label: 'Notes', value: r['notes'] }
          ],
          button: { label: 'Open Budget / CAPEX Planning', to: 'budget-capex-planning' }
        }]
      ]
    }
  ]
});
