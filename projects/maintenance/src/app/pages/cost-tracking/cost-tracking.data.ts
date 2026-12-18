import { SAMPLE_AMCS, SAMPLE_AMC_ANNUAL, SAMPLE_SITES, SAMPLE_WORK_ORDERS, mockOnly, sampleAsset, sampleNoise } from 'shared-ui';
import { RA_COLORS } from '../../kit';

export type CostCategoryKey = 'corrective' | 'preventive' | 'amc' | 'other';

export interface CostCategory {
  key: CostCategoryKey;
  /** Short name used in the trend legend and KPI strip */
  short: string;
  /** Long name used in the category table */
  name: string;
  color: string;
}

export interface CostPeriod {
  key: string;
  name: string;
  /** Month indexes (0 = Jan) included, inclusive */
  from: number;
  to: number;
}

export interface CostSettings {
  decimals: 0 | 2;
  amcBudget: number;
  showTotalLine: boolean;
}

export const COST_YEAR = new Date().getFullYear();
export const COST_MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'];

export const COST_CATEGORIES: CostCategory[] = [
  { key: 'preventive', short: 'Preventive', name: 'Preventive Maintenance', color: RA_COLORS.lavender },
  { key: 'corrective', short: 'Corrective', name: 'Corrective Maintenance', color: RA_COLORS.violet },
  { key: 'amc', short: 'AMC/Vendor', name: 'AMC / Vendor', color: '#facc15' },
  { key: 'other', short: 'Other', name: 'Other (Labor, Travel, etc.)', color: RA_COLORS.grey }
];

export type CostMonthly = Record<CostCategoryKey, number[]>;

export interface CostScope {
  monthly: CostMonthly;
  /** Same months of the previous year, used for the "vs. previous period" deltas */
  prev: CostMonthly;
  byType: { name: string; icon: 'hvac' | 'chiller' | 'elevator' | 'generator' | 'pump' | 'others'; cost: number }[];
  byLocation: { name: string; cost: number }[];
}

const KEYS: CostCategoryKey[] = ['corrective', 'preventive', 'amc', 'other'];
const sumOf = (xs: number[]) => xs.reduce((s, v) => s + v, 0);

/** Spreads `total` over the 11 months with a repeatable wobble; the parts add up to `total` exactly. */
function spread(total: number, seed: number, wobble = 0.35): number[] {
  const w = COST_MONTHS.map((_, m) => 1 + (sampleNoise(m + 1, seed) - 0.5) * wobble * 2);
  const ws = sumOf(w);
  const out = w.map((x) => Math.round((total * x) / ws / 50) * 50);
  out[out.length - 1] += total - sumOf(out);
  return out;
}

const ICONS: Record<string, CostScope['byType'][number]['icon']> = { HVAC: 'hvac', 'Power Generation': 'generator', Electrical: 'others' };

/** Year-to-date costs of the work orders of one site (or all sites): corrective / preventive / predictive from the dataset, AMC = 11/12 of the contract values. */
function buildScope(siteName: string | null, seed: number): CostScope {
  const inSite = (tag: string) => !siteName || sampleAsset(tag)?.siteName === siteName;
  const wos = SAMPLE_WORK_ORDERS.filter((w) => inSite(w.assetTag));
  const kind = (k: string) => sumOf(wos.filter((w) => w.kind === k).map((w) => w.cost));
  const amcAnnual = sumOf(SAMPLE_AMCS.filter((c) => !siteName || c.siteName === siteName).map((c) => c.value));
  const totals: Record<CostCategoryKey, number> = {
    corrective: kind('Corrective'),
    preventive: kind('Preventive'),
    amc: Math.round((amcAnnual * 11) / 12 / 50) * 50,
    other: kind('Predictive') + Math.round((sumOf(wos.map((w) => w.cost)) * 0.06) / 50) * 50,
  };
  const monthly = {} as CostMonthly;
  const prev = {} as CostMonthly;
  KEYS.forEach((k, i) => {
    monthly[k] = spread(totals[k], seed + i);
    prev[k] = monthly[k].map((v, m) => Math.round((v * (0.9 + sampleNoise(m + 3, seed + 20 + i) * 0.22)) / 50) * 50);
  });
  const ytd = sumOf(KEYS.map((k) => totals[k]));
  // splits: work-order cost by asset category / site, scaled to the year-to-date total
  const scale = (rows: { name: string; cost: number }[]) => {
    const raw = sumOf(rows.map((r) => r.cost)) || 1;
    const out = rows.map((r) => ({ ...r, cost: Math.round((r.cost / raw) * ytd) }));
    if (out.length) out[0].cost += ytd - sumOf(out.map((r) => r.cost));
    return out;
  };
  const typeRows = new Map<string, number>();
  for (const w of wos) {
    const a = sampleAsset(w.assetTag);
    if (a) typeRows.set(a.category, (typeRows.get(a.category) ?? 0) + w.cost);
  }
  const byType = scale([...typeRows.entries()].sort((x, y) => y[1] - x[1]).map(([name, cost]) => ({ name, cost })))
    .map((r) => ({ ...r, icon: ICONS[r.name] ?? 'others' }));
  const siteRows = SAMPLE_SITES.filter((st) => !siteName || st.name === siteName).map((st) => ({
    name: st.name,
    cost: sumOf(SAMPLE_WORK_ORDERS.filter((w) => sampleAsset(w.assetTag)?.siteName === st.name).map((w) => w.cost))
      + sumOf(SAMPLE_AMCS.filter((c) => c.siteName === st.name).map((c) => c.value)) * (11 / 12),
  })).sort((x, y) => y.cost - x.cost);
  return { monthly, prev, byType, byLocation: scale(siteRows) };
}

const EMPTY: CostScope = {
  monthly: { corrective: [], preventive: [], amc: [], other: [] }, prev: { corrective: [], preventive: [], amc: [], other: [] }, byType: [], byLocation: [],
};

/** Cost scopes by header site id ('all' = every site), built from the shared work orders and AMC contracts (api mode: empty). */
export const COST_SCOPES: Record<string, CostScope> = mockOnly(() => {
  const out: Record<string, CostScope> = { all: buildScope(null, 100) };
  SAMPLE_SITES.forEach((st, i) => (out[st.id] = buildScope(st.name, 200 + i * 10)));
  return out;
}, { all: EMPTY } as Record<string, CostScope>);

/** Monthly cost (INR) per category, Jan–Nov, all sites. Totals = Σ work-order cost by kind + 11/12 of the AMC contract values. */
export const COST_MONTHLY: CostMonthly = COST_SCOPES['all'].monthly;
export const COST_MONTHLY_PREV: CostMonthly = COST_SCOPES['all'].prev;

export const COST_PERIODS: CostPeriod[] = [
  { key: 'ytd', name: 'Year to date', from: 0, to: 10 },
  { key: 'q1', name: `Q1 ${COST_YEAR}`, from: 0, to: 2 },
  { key: 'q2', name: `Q2 ${COST_YEAR}`, from: 3, to: 5 },
  { key: 'q3', name: `Q3 ${COST_YEAR}`, from: 6, to: 8 },
  { key: 'h1', name: 'First half', from: 0, to: 5 },
  { key: 'last3', name: 'Last 3 months', from: 8, to: 10 },
  { key: 'nov', name: 'November', from: 10, to: 10 }
];

export const COST_BY_ASSET_TYPE = COST_SCOPES['all'].byType;
export const COST_BY_LOCATION = COST_SCOPES['all'].byLocation;

export const COST_DEFAULT_SETTINGS: CostSettings = { decimals: 0, amcBudget: Math.round((SAMPLE_AMC_ANNUAL * 1.05) / 1000) * 1000, showTotalLine: true };
