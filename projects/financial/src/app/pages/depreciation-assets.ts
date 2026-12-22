import { CellValue, Row } from '../shared/fin.models';
import { toNumber } from '../shared/fin-format';
import { FIN_YEAR, SAMPLE_NOW, SampleAsset, sampleDay } from 'shared-ui';

/** Straight-line depreciation over 8 years down to a 10% residual value (same rule as the Dashboard's book value). */
const YEAR_MS = 365.25 * 86_400_000;
const depreciationAt = (cost: number, purchaseDate: string, at: Date): number => {
  const age = Math.max(0, (at.getTime() - new Date(purchaseDate).getTime()) / YEAR_MS);
  return Math.round(cost * Math.min(0.9, (age / 8) * 0.9));
};

/** Fills Net Book Value and the two percentages from cost and accumulated depreciation */
export function computeBookValue(row: Row): Row {
  const cost = toNumber(row['capitalizedCost']);
  const accum = toNumber(row['accumDep']);
  const pct = (v: number): CellValue => (cost ? Math.round((v / cost) * 1000) / 10 : 0);
  return { ...row, nbv: cost - accum, pctDep: pct(accum), nbvPct: pct(cost - accum) };
}

const fmt = (n: number) => `INR ${Math.round(n).toLocaleString('en-US')}`;

export interface YearBook {
  label: string;
  /** Total accumulated depreciation at the end of the year (today for the current year) */
  accum: number;
  nbv: number;
  cost: number;
}

export interface BookModel {
  rows: Row[];
  /** [category, cost, accumulated depreciation, net book value] */
  categories: [string, number, number, number][];
  totals: { cost: number; accum: number; nbv: number };
  kpi: { count: string; cost: string; accum: string; nbv: string; nbvPct: string; depPct: number; nbvPctNum: number; thisYear: number };
  /** The last five year-ends */
  years: YearBook[];
}

/** Book values of the given assets (the shared register, or the sites in scope): shared by the depreciation, net book value and report pages. */
export function bookModel(assets: SampleAsset[]): BookModel {
  const today = new Date(sampleDay(0) + 'T00:00:00');
  const rows = assets.map((a) =>
    computeBookValue({
      assetId: a.tag, assetName: a.name, category: a.category, location: `${a.siteName} – ${a.zone}`, department: a.department, capitalizedCost: a.cost,
      accumDep: a.status === 'Disposed' ? Math.round(a.cost * 0.9) : depreciationAt(a.cost, a.purchaseDate, SAMPLE_NOW),
      status: a.status === 'Disposed' ? 'Disposed' : a.status === 'Active' || a.status === 'Checked Out' || a.status === 'In Storage' ? 'In Use' : 'Under Maint.'
    })
  );
  const sum = (list: Row[], key: string) => list.reduce((t, r) => t + toNumber(r[key]), 0);
  const categories = [...new Set(rows.map((r) => String(r['category'])))].map((cat): [string, number, number, number] => {
    const list = rows.filter((r) => r['category'] === cat);
    const cost = sum(list, 'capitalizedCost');
    const accum = sum(list, 'accumDep');
    return [cat, cost, accum, cost - accum];
  });
  const totals = { cost: sum(rows, 'capitalizedCost'), accum: sum(rows, 'accumDep'), nbv: sum(rows, 'nbv') };
  const years: YearBook[] = [];
  for (let y = FIN_YEAR - 4; y <= FIN_YEAR; y++) {
    const at = y === FIN_YEAR ? today : new Date(y, 11, 31);
    const held = assets.filter((a) => new Date(a.purchaseDate + 'T00:00:00') <= at && !(a.status === 'Disposed' && y === FIN_YEAR));
    const cost = held.reduce((t, a) => t + a.cost, 0);
    const accum = held.reduce((t, a) => t + depreciationAt(a.cost, a.purchaseDate, at), 0);
    years.push({ label: y === FIN_YEAR ? `${y} (YTD)` : String(y), accum, nbv: cost - accum, cost });
  }
  const prevAccum = years[years.length - 2]?.accum ?? 0;
  return {
    rows, categories, totals, years,
    kpi: {
      count: rows.length.toLocaleString('en-US'), cost: fmt(totals.cost), accum: fmt(totals.accum), nbv: fmt(totals.nbv),
      nbvPct: `${(totals.cost ? (totals.nbv / totals.cost) * 100 : 0).toFixed(1)}%`,
      depPct: totals.cost ? Math.round((totals.accum / totals.cost) * 1000) / 10 : 0,
      nbvPctNum: totals.cost ? Math.round((totals.nbv / totals.cost) * 1000) / 10 : 0,
      thisYear: Math.max(0, (years[years.length - 1]?.accum ?? 0) - prevAccum)
    }
  };
}
