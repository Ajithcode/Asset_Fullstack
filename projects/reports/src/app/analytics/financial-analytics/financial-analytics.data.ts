import { FIN_MONTHS, SAMPLE_ASSETS, finDepreciation, sampleDay, SAMPLE_DISPOSALS, SAMPLE_NOW, SAMPLE_SITES, finLedger, finFy, mockOnly, sampleAssetByTag } from 'shared-ui';
import { RA_CATEGORIES, money } from '../shared/analytics-common';
import { RA_COLORS } from '../shared/charts/chart-utils';
import { PeriodWindow, flowSeries, periodWindow, siteInScope, sumOf } from '../inventory-analytics/parts/ra-parts';

// Financial analytics: site cost splits, monthly TCO series, cost centers, asset costs, CAPEX requests and disposal
// candidates come from the finance system. No data source is wired yet, so everything starts empty.
// Amounts are held in INR and converted for display.

export type Currency = 'INR' | 'USD' | 'EUR';
export const CURRENCIES: Currency[] = ['INR', 'USD', 'EUR'];
/** Fixed demo rates: INR per one unit of the currency */
const INR_PER: Record<Currency, number> = { INR: 1, USD: 83, EUR: 90 };

export function toCurrency(inr: number, cur: Currency): number {
  return inr / INR_PER[cur];
}

/** 1860000 INR → "USD 506.5K" */
export function moneyIn(inr: number, cur: Currency, digits = 2): string {
  return money(toCurrency(inr, cur), digits).replace('INR', cur);
}

interface SiteCost {
  site: string;
  /** Share of group asset base and spend */
  share: number;
  /** Maintenance mix: labour, parts, contractor */
  mix: [number, number, number];
}

const LEDGER_ALL = finLedger('all');
/** One entry per sample site: share of the group's asset value, and the labour / parts / contractor mix of its maintenance work */
const SITES: SiteCost[] = mockOnly(
  () =>
    SAMPLE_SITES.map((site) => {
      const l = finLedger(site.id);
      const mix: [number, number, number] = [l.totals.laborInternal, l.totals.parts, l.totals.laborExternal];
      const sum = mix.reduce((a, v) => a + v, 0) || 1;
      return { site: site.name, share: l.totals.assetValue / Math.max(1, LEDGER_ALL.totals.assetValue), mix: mix.map((v) => v / sum) as [number, number, number] };
    }),
  [] as SiteCost[]
);

export const CATEGORY_COLORS = [RA_COLORS.blue, RA_COLORS.green, RA_COLORS.orange, RA_COLORS.violet, RA_COLORS.pink, RA_COLORS.teal, RA_COLORS.grey];

export const TCO_COMPONENTS = ['Acquisition', 'Maintenance', 'Operating & Energy', 'Depreciation', 'Downtime', 'Disposal'];
export const TCO_COLORS = [RA_COLORS.blue, RA_COLORS.green, RA_COLORS.orange, RA_COLORS.violet, RA_COLORS.pink, RA_COLORS.teal];

// ===== Cost centers =====

export interface CostCenter {
  code: string;
  name: string;
  /** Budget and actual for the period, INR */
  budget: number;
  actual: number;
  /** TCO component the actual follows month by month (-1 = flat) */
  driver: number;
}

/** Cost centers = the sample departments' maintenance budgets: budget is the year-to-date actual plus a margin that differs per department. */
export const COST_CENTERS: CostCenter[] = mockOnly(() => {
  const depts = [...new Set(SAMPLE_ASSETS.map((a) => a.department))].sort();
  return depts.map((name, i): CostCenter => {
    const tags = new Set(SAMPLE_ASSETS.filter((a) => a.department === name).map((a) => a.tag));
    const actual = LEDGER_ALL.tco.filter((t) => tags.has(t.tag)).reduce((a, t) => a + t.maintenance + t.parts + t.labor + t.energy, 0);
    const factor = [1.12, 0.98, 1.06, 1.2, 0.94, 1.1, 1.03][i % 7];
    return { code: `CC-${String(100 + (i + 1) * 10)}`, name, budget: Math.round((actual * factor) / 1000) * 1000, actual, driver: -1 };
  });
}, [] as CostCenter[]);
export const BUDGET_TARGET = 90;

// ===== Asset-level rows =====

export interface CostAsset {
  id: string;
  name: string;
  category: string;
  site: string;
  acquisition: number;
  maintenance: number;
  depreciation: number;
  tco: number;
  hours: number;
  costPerHour: number;
  /** Expected lifecycle cost to date */
  plannedTco: number;
  lifecyclePct: number;
}

export const COST_ASSETS: CostAsset[] = mockOnly(
  () =>
    LEDGER_ALL.tco
      .map((t): CostAsset => {
        const a = sampleAssetByTag(t.tag)!;
        const ageYears = Math.max(0.1, (SAMPLE_NOW.getTime() - new Date(a.purchaseDate).getTime()) / (365.25 * 86_400_000));
        const depreciation = Math.round(a.cost * Math.min(0.9, (ageYears / 8) * 0.9));
        const hours = Math.round(ageYears * 8760 * Math.max(0.2, a.utilization / 100));
        const tco = t.total;
        const plannedTco = Math.round(a.cost * (1 + 0.15 * ageYears));
        return {
          id: a.tag, name: a.name, category: a.category, site: a.siteName, acquisition: a.cost, maintenance: t.maintenance + t.parts + t.labor, depreciation, tco,
          hours, costPerHour: hours ? Math.round(tco / hours) : 0, plannedTco, lifecyclePct: plannedTco ? Math.round((tco / plannedTco) * 100) : 0
        };
      })
      .filter((c) => c.tco > 0)
  ,
  [] as CostAsset[]
);
export const LIFECYCLE_LIMIT = 120;

export interface CapexRequest {
  ref: string;
  title: string;
  site: string;
  category: string;
  amount: number;
  requestedBy: string;
  submitted: string;
}

/** Pending capital requests = the replacement plan of the next financial year (finance ledger) */
export const CAPEX_REQUESTS: CapexRequest[] = mockOnly(
  () =>
    LEDGER_ALL.replacement
      .filter((r) => r.year === finFy(1))
      .slice(0, 8)
      .map((r, i): CapexRequest => {
        const a = sampleAssetByTag(r.tag)!;
        return {
          ref: `CAP-${SAMPLE_NOW.getFullYear()}-${String(i + 1).padStart(3, '0')}`, title: `Replace ${r.name} (${r.tag})`, site: a.siteName, category: r.category,
          amount: r.estCost, requestedBy: ['Isha Verma', 'Kabir Shah', 'Aarav Mehta'][i % 3], submitted: new Date(SAMPLE_NOW.getTime() - (3 + i * 4) * 86_400_000).toISOString().slice(0, 10)
        };
      }),
  [] as CapexRequest[]
);

export interface DisposalCandidate {
  id: string;
  name: string;
  category: string;
  site: string;
  utilization: number;
  recoverable: number;
}

/** Disposal candidates = assets with a pending or approved disposal request in the shared register */
export const DISPOSAL_CANDIDATES: DisposalCandidate[] = mockOnly(
  () =>
    SAMPLE_DISPOSALS.filter((d) => d.status === 'Pending' || d.status === 'Approved' || d.status === 'Draft').map((d): DisposalCandidate => {
      const a = sampleAssetByTag(d.assetTag)!;
      return { id: a.tag, name: a.name, category: a.category, site: a.siteName, utilization: Math.round(a.utilization), recoverable: d.value };
    }),
  [] as DisposalCandidate[]
);

// ===== View for the current filters =====

export const ALL_CATEGORIES = 'All categories';
export const ALL_COST_CENTERS = 'All cost centers';

export interface FinancialFilters {
  period: string;
  organization: string;
  location: string;
  /** Site chosen in the header (its id) */
  siteScope?: string;
  category: string;
  costCenter: string;
}

export interface SiteMaintenance {
  site: string;
  labour: number;
  parts: number;
  contractor: number;
  total: number;
}

export interface CostCenterRow {
  code: string;
  name: string;
  budget: number;
  actual: number;
  variance: number;
  utilization: number;
  status: 'Over Budget' | 'At Risk' | 'On Track';
}

export interface CategoryCost {
  name: string;
  value: number;
  color: string;
}

/** All amounts in INR; the page converts for display */
export interface FinancialView {
  window: PeriodWindow;
  hasScope: boolean;
  totalAssetValue: number;
  maintenance: number;
  capex: number;
  opex: number;
  netBookValue: number;
  tco: number[][];
  tcoCumulative: number[];
  tcoTotal: number;
  categoryCosts: CategoryCost[];
  depreciation: number[];
  accumulated: number[];
  costCenters: CostCenterRow[];
  budget: number;
  spend: number;
  siteMaintenance: SiteMaintenance[];
  assets: CostAsset[];
  capexRequests: CapexRequest[];
  disposals: DisposalCandidate[];
}

const SITE_ID_OF = Object.fromEntries(SAMPLE_SITES.map((x) => [x.name, x.id]));
const addArrays = (lists: number[][]): number[] => (lists[0] ?? []).map((_, i) => lists.reduce((t, l) => t + (l[i] ?? 0), 0));
/** Months (indexes into the year's Jan..current ledger arrays) shown for a period filter value; a single month is shown by week. */
function windowFor(period: string): PeriodWindow {
  const n = FIN_MONTHS.length;
  const all = FIN_MONTHS.map((_, i) => i);
  const base = periodWindow(period);
  if (base.weekly) return { ...base, labels: ['Week 1', 'Week 2', 'Week 3', 'Week 4'], months: [n - 1], monthCount: 1 };
  const months = base.monthCount === 3 ? all.slice(-3) : all;
  return { ...base, labels: months.map((m) => FIN_MONTHS[m]), months, monthCount: months.length };
}

export function buildFinancialView(f: FinancialFilters): FinancialView {
  const w = windowFor(f.period);
  const sites = SITES.filter((s) => siteInScope(s.site, f.organization, f.location, f.siteScope));
  const siteShare = sumOf(sites.map((s) => s.share));
  const c = RA_CATEGORIES.indexOf(f.category);
  const inScope = (a: { siteName: string; category: string }) => sites.some((s) => s.site === a.siteName) && (c < 0 || a.category === f.category);
  const assets = SAMPLE_ASSETS.filter(inScope);
  const tags = new Set(assets.map((a) => a.tag));

  // The finance ledger of the sites in scope; a category is carved out by its share of the asset cost
  const ledgers = sites.length === SAMPLE_SITES.length ? [finLedger('all')] : sites.map((s) => finLedger(SITE_ID_OF[s.site]));
  const siteAssets = SAMPLE_ASSETS.filter((a) => sites.some((s) => s.site === a.siteName));
  const siteCost = sumOf(siteAssets.map((a) => a.cost));
  const catFactor = siteCost ? sumOf(assets.map((a) => a.cost)) / siteCost : 0;
  const m = (pick: (l: ReturnType<typeof finLedger>) => number[]) => addArrays(ledgers.map(pick)).map((v) => v * catFactor);

  const monthlyDep = sumOf(assets.filter((a) => a.status !== 'Disposed' && (new Date(sampleDay(0)).getTime() - new Date(a.purchaseDate).getTime()) / (365.25 * 86_400_000) < 8).map((a) => (a.cost * 0.9) / 8 / 12));
  const n = FIN_MONTHS.length;
  const disposalByMonth = FIN_MONTHS.map((_, i) =>
    sumOf(SAMPLE_DISPOSALS.filter((d) => d.status === 'Completed' && tags.has(d.assetTag)).filter((d) => {
      const when = new Date(SAMPLE_NOW.getTime() - d.daysAgo * 86_400_000);
      return when.getFullYear() === SAMPLE_NOW.getFullYear() && when.getMonth() === i;
    }).map((d) => d.value))
  );
  const base = [
    m((l) => l.monthly.capex),
    addArrays([m((l) => l.monthly.maintenance), m((l) => l.monthly.parts), m((l) => l.monthly.labor)]),
    m((l) => l.monthly.energy),
    FIN_MONTHS.map(() => monthlyDep),
    m((l) => l.monthly.downtime),
    disposalByMonth
  ];
  const tco: number[][] = base.map((series) => flowSeries(series, w));
  const stepTotals = (tco[0] ?? []).map((_, i) => tco.reduce((t, s) => t + (s[i] ?? 0), 0));
  const tcoCumulative = stepTotals.map((_, i) => sumOf(stepTotals.slice(0, i + 1)));
  const tcoTotal = sumOf(stepTotals);

  const tcoRows = LEDGER_ALL.tco.filter((t) => tags.has(t.tag));
  const categoryCosts: CategoryCost[] = [...new Set(tcoRows.map((t) => t.category))]
    .map((name, i) => ({ name, value: sumOf(tcoRows.filter((t) => t.category === name).map((t) => t.total)), color: CATEGORY_COLORS[i % CATEGORY_COLORS.length] }))
    .sort((a, b) => b.value - a.value);

  const accumNow = sumOf(assets.map((a) => (a.status === 'Disposed' ? Math.round(a.cost * 0.9) : finDepreciation(a))));
  const acc = (w.weekly ? [0, 1, 2, 3].map((k) => accumNow - (3 - k) * (monthlyDep / 4)) : w.months.map((mo) => accumNow - (n - 1 - mo) * monthlyDep));
  const totalAssetValue = sumOf(assets.map((a) => a.cost));

  const costCenters: CostCenterRow[] = COST_CENTERS.filter((cc) => f.costCenter === ALL_COST_CENTERS || f.costCenter === `${cc.code} ${cc.name}`)
    .map((cc) => {
      const own = SAMPLE_ASSETS.filter((a) => a.department === cc.name);
      const ownTags = new Set(own.map((a) => a.tag));
      const full = sumOf(LEDGER_ALL.tco.filter((t) => ownTags.has(t.tag)).map((t) => t.maintenance + t.parts + t.labor + t.energy));
      const scoped = sumOf(LEDGER_ALL.tco.filter((t) => ownTags.has(t.tag) && tags.has(t.tag)).map((t) => t.maintenance + t.parts + t.labor + t.energy));
      const ratio = full ? scoped / full : 0;
      return { cc, budget: Math.round(cc.budget * ratio), actual: Math.round(scoped) };
    })
    .filter((x) => x.budget > 0 || x.actual > 0)
    .map(({ cc, budget, actual }) => {
      const utilization = budget ? (actual / budget) * 100 : 0;
      return {
        code: cc.code, name: cc.name, budget, actual, variance: actual - budget, utilization,
        status: (utilization > 105 ? 'Over Budget' : utilization > 100 ? 'At Risk' : 'On Track') as CostCenterRow['status']
      };
    });

  const maintenanceTotal = sumOf(tco[1]);
  const siteMaintenance = sites.map((s) => {
    const total = siteShare ? (maintenanceTotal * s.share) / siteShare : 0;
    return { site: s.site, labour: total * s.mix[0], parts: total * s.mix[1], contractor: total * s.mix[2], total };
  });

  const assetInScope = (a: { site: string; category: string }) => sites.some((s) => s.site === a.site) && (c < 0 || a.category === f.category);

  return {
    window: w,
    hasScope: sites.length > 0,
    totalAssetValue,
    maintenance: maintenanceTotal,
    capex: sumOf(tco[0]),
    opex: maintenanceTotal + sumOf(tco[2]) + sumOf(tco[4]),
    netBookValue: Math.max(0, totalAssetValue - accumNow),
    tco,
    tcoCumulative,
    tcoTotal,
    categoryCosts,
    depreciation: tco[3],
    accumulated: acc,
    costCenters,
    budget: sumOf(costCenters.map((x) => x.budget)),
    spend: sumOf(costCenters.map((x) => x.actual)),
    siteMaintenance,
    assets: COST_ASSETS.filter(assetInScope),
    capexRequests: CAPEX_REQUESTS.filter(assetInScope),
    disposals: DISPOSAL_CANDIDATES.filter(assetInScope)
  };
}
