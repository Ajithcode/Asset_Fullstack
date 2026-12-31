export interface FinancialModule {
  label: string;
  slug: string;
}

export const FINANCIAL_BASE_PATH = '/financial';

// Sub modules of Financial, in sidebar order. Each opens /financial/<slug>.
// The financial remote builds its routes from this list, so the sidebar and the pages stay in step.
export const FINANCIAL_MENU: FinancialModule[] = [
  { label: 'Accumulated Depreciation', slug: 'accumulated-depreciation' },
  { label: 'Acquisition Cost', slug: 'acquisition-cost' },
  { label: 'Budget / CAPEX Planning', slug: 'budget-capex-planning' },
  { label: 'OPEX Budgets', slug: 'opex-budgets' },
  { label: 'Installation Cost', slug: 'installation-cost' },
  { label: 'Capitalization', slug: 'capitalization' },
  { label: 'Net Book Value', slug: 'net-book-value' },
  { label: 'Maintenance Cost', slug: 'maintenance-cost' },
  { label: 'Spare Parts Costs', slug: 'spare-parts-costs' },
  { label: 'Spare Parts Consumption', slug: 'part-consumptions' },
  { label: 'Labor Cost', slug: 'labor-cost' },
  { label: 'Energy Cost', slug: 'energy-cost' },
  { label: 'Energy Readings', slug: 'energy-readings' },
  { label: 'Downtime Cost', slug: 'downtime-cost' },
  { label: 'Revaluation', slug: 'revaluation' },
  { label: 'Impairment', slug: 'impairment' },
  { label: 'Disposal (Gain/Loss)', slug: 'disposal-gain-loss' },
  { label: 'Disposal Value', slug: 'disposal-value' },
  { label: 'Total Cost of Ownership (TCO)', slug: 'total-cost-of-ownership' },
  { label: 'Depreciation Method', slug: 'depreciation-method' },
  { label: 'Replacement Planning', slug: 'replacement-planning' },
  { label: 'Financial Reports', slug: 'financial-reports' },
  { label: 'Financial Settings', slug: 'settings' }
];
