import { FinLedger, finLedger } from 'shared-ui';
import { FIN_LIVE } from '../shared/fin-api';
import { FinPageConfig } from '../shared/fin.models';
import { ACCUMULATED_DEPRECIATION } from './accumulated-depreciation';
import { ACQUISITION_COST } from './acquisition-cost';
import { BUDGET_CAPEX_PLANNING } from './budget-capex-planning';
import { CAPITALIZATION } from './capitalization';
import { DEPRECIATION_METHOD } from './depreciation-method';
import { DISPOSAL_GAIN_LOSS } from './disposal-gain-loss';
import { DISPOSAL_VALUE } from './disposal-value';
import { DOWNTIME_COST } from './downtime-cost';
import { ENERGY_COST } from './energy-cost';
import { ENERGY_READINGS } from './energy-readings';
import { FINANCIAL_REPORTS } from './financial-reports';
import { IMPAIRMENT } from './impairment';
import { INSTALLATION_COST } from './installation-cost';
import { LABOR_COST } from './labor-cost';
import { MAINTENANCE_COST } from './maintenance-cost';
import { NET_BOOK_VALUE } from './net-book-value';
import { OPEX_BUDGETS } from './opex-budgets';
import { PART_CONSUMPTIONS } from './part-consumptions';
import { REPLACEMENT_PLANNING } from './replacement-planning';
import { REVALUATION } from './revaluation';
import { SPARE_PARTS_COSTS } from './spare-parts-costs';
import { TOTAL_COST_OF_OWNERSHIP } from './total-cost-of-ownership';

/** Api builds only: registers of the Financial service that have no sample data (mock builds keep the contact-the-admin page for them) */
const LIVE_ONLY: [string, (l: FinLedger) => FinPageConfig][] = [
  ['revaluation', REVALUATION], ['impairment', IMPAIRMENT], ['disposal-gain-loss', DISPOSAL_GAIN_LOSS],
  ['part-consumptions', PART_CONSUMPTIONS], ['energy-readings', ENERGY_READINGS], ['opex-budgets', OPEX_BUDGETS]
];

const BUILDERS: Record<string, (l: FinLedger) => FinPageConfig> = Object.fromEntries(
  [
    ['accumulated-depreciation', ACCUMULATED_DEPRECIATION], ['acquisition-cost', ACQUISITION_COST], ['budget-capex-planning', BUDGET_CAPEX_PLANNING],
    ['installation-cost', INSTALLATION_COST], ['capitalization', CAPITALIZATION], ['net-book-value', NET_BOOK_VALUE], ['maintenance-cost', MAINTENANCE_COST],
    ['spare-parts-costs', SPARE_PARTS_COSTS], ['labor-cost', LABOR_COST], ['energy-cost', ENERGY_COST], ['downtime-cost', DOWNTIME_COST],
    ['disposal-value', DISPOSAL_VALUE], ['total-cost-of-ownership', TOTAL_COST_OF_OWNERSHIP], ['depreciation-method', DEPRECIATION_METHOD],
    ['replacement-planning', REPLACEMENT_PLANNING], ['financial-reports', FINANCIAL_REPORTS],
    ...(FIN_LIVE ? LIVE_ONLY : [])
  ] as [string, (l: FinLedger) => FinPageConfig][]
);

const cache = new Map<string, FinPageConfig>();

/** The page of a Financial sub module for the chosen site ('all' = every site), built from the shared sample ledger. Cached per slug and site. */
export function finPage(slug: string, siteId = 'all'): FinPageConfig | undefined {
  const key = `${slug}|${siteId}`;
  let page = cache.get(key);
  if (!page && BUILDERS[slug]) {
    page = BUILDERS[slug](finLedger(siteId));
    cache.set(key, page);
  }
  return page;
}

/** Every Financial sub module that has a page, by slug (see FINANCIAL_MENU in shared-ui), for all sites */
export const FIN_PAGES: Record<string, FinPageConfig> = Object.fromEntries(Object.keys(BUILDERS).map((slug) => [slug, finPage(slug)!]));
