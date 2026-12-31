import { HttpClient, HttpErrorResponse, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment, finDate, finDateTime, isMockMode } from 'shared-ui';
import { formatCell, inr } from './fin-format';
import { CellValue, Column, Kpi, Row } from './fin.models';

/** Api builds: every Financial screen reads the Financial service (no sample ledger). Mock builds keep the sample data. */
export const FIN_LIVE = !isMockMode();

/** Menu slug of the Financial settings screen (api builds; FINANCIAL_MENU in shared-ui) */
export const FIN_SETTINGS_SLUG = 'settings';

/** GET / PUT /api/financial/settings: the reporting currency and the rates no other module keeps (keys of the rate maps as stored) */
export interface ApiFinSettings {
  currency: string;
  exchangeRates: Record<string, number>;
  energyRates: Record<string, number>;
  emissionFactors: Record<string, number>;
  downtimeCostPerHour: Record<string, number>;
  opexGrowthPercent: number;
  replacementUpliftPercent: number;
  updatedAt: string | null;
  updatedBy: string | null;
}

/** PUT body: null keeps a setting as it is, an empty map clears it */
export interface FinSettingsBody {
  currency?: string | null;
  exchangeRates?: Record<string, number> | null;
  energyRates?: Record<string, number> | null;
  emissionFactors?: Record<string, number> | null;
  downtimeCostPerHour?: Record<string, number> | null;
  opexGrowthPercent?: number | null;
  replacementUpliftPercent?: number | null;
}

type Query = Record<string, string | number | boolean | null | undefined | string[]>;

export interface ApiField {
  key: string;
  label: string;
  type: string;
  required: boolean;
  options: string[] | null;
  default: unknown;
  readOnly: boolean;
}

/** GET /api/financial/{slug} */
export interface ApiScreen {
  slug: string;
  title: string;
  currency: string;
  period: { from: string | null; to: string | null; label: string };
  total: number;
  page: number;
  pageSize: number;
  rows: Record<string, unknown>[];
  filters: Record<string, string[]> | null;
  fields: ApiField[];
  /** Why rows can't be added / changed / deleted here (null = they can) */
  refusals: { add: string | null; edit: string | null; remove: string | null };
  summary: Record<string, unknown>;
  unconverted: unknown;
}

/** GET /api/financial/{slug}/groups?by= */
export interface ApiGroups {
  by: string;
  label: string;
  currency: string;
  records: number;
  totals: Record<string, number | null>;
  groups: { name: string; records: number; totals: Record<string, number | null> }[];
}

/** GET /api/financial/{slug}/history */
export interface ApiHistory {
  key: string;
  currency: string;
  at: string;
  by: string | null;
  action: string;
  reason: string | null;
  from: Record<string, unknown> | null;
  to: Record<string, unknown> | null;
}

export interface ApiImportResult {
  added: number;
  updated: number;
  unchanged: number;
  errors: { row: number; key: string | null; messages: string[] }[];
}

/** GET /api/financial/depreciation-method/schedule */
export interface ApiDepreciationSchedule {
  assetId: string;
  assetName: string | null;
  cost: number;
  currency: string;
  method: string;
  usefulLife: number | null;
  residualPercent: number;
  ratePercent: number | null;
  problem: string | null;
  years: { year: number; opening: number; depreciation: number; accumulated: number; closing: number }[];
}

export interface ApiReportRun {
  id: string;
  name: string;
  slug: string;
  period: string;
  format: 'PDF' | 'XLSX' | 'CSV';
  generatedOn: string;
  generatedBy: string | null;
  recordCount: number;
  status: string | null;
  error: string | null;
  fileName: string | null;
  recipients: string[];
  scheduled: boolean;
}

export interface ApiReportSchedule {
  id: string;
  name: string;
  slug: string;
  frequency: string;
  recipients: string[];
  format: 'PDF' | 'XLSX' | 'CSV';
  start: string;
  nextRun: string;
  site: string | null;
  createdBy: string | null;
}

export interface RunReportBody {
  name: string;
  slug?: string;
  format?: string;
  site?: string;
  from?: string;
  to?: string;
  period?: string;
  columns?: string[];
  keys?: string[];
  groupBy?: string;
}

/** Calls of the Financial service (gateway route /api/financial/{**}) */
@Injectable({ providedIn: 'root' })
export class FinApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.financialApiUrl}api/financial`;

  screen(slug: string, q: Query): Observable<ApiScreen> {
    return this.http.get<ApiScreen>(`${this.base}/${slug}`, { params: params(q) });
  }

  groups(slug: string, by: string, q: Query): Observable<ApiGroups> {
    return this.http.get<ApiGroups>(`${this.base}/${slug}/groups`, { params: params({ ...q, by }) });
  }

  export(slug: string, q: Query): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/${slug}/export`, { params: params(q), observe: 'response', responseType: 'blob' });
  }

  history(slug: string, key: string, limit = 50): Observable<ApiHistory[]> {
    return this.http.get<ApiHistory[]>(`${this.base}/${slug}/history`, { params: params({ key, limit }) });
  }

  importRows(slug: string, rows: Record<string, unknown>[]): Observable<ApiImportResult> {
    return this.http.post<ApiImportResult>(`${this.base}/${slug}/import`, { rows });
  }

  addRow(slug: string, values: Record<string, unknown>): Observable<Record<string, unknown>> {
    return this.http.post<Record<string, unknown>>(`${this.base}/${slug}/rows`, values);
  }

  editRow(slug: string, key: string, values: Record<string, unknown>): Observable<Record<string, unknown>> {
    return this.http.put<Record<string, unknown>>(`${this.base}/${slug}/rows/${encodeURIComponent(key)}`, values);
  }

  removeRow(slug: string, key: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${slug}/rows/${encodeURIComponent(key)}`);
  }

  restoreRow(slug: string, key: string): Observable<Record<string, unknown>> {
    return this.http.put<Record<string, unknown>>(`${this.base}/${slug}/restore/${encodeURIComponent(key)}`, {});
  }

  depreciationSchedule(q: { method?: string; assetId?: string; site?: string }): Observable<ApiDepreciationSchedule> {
    return this.http.get<ApiDepreciationSchedule>(`${this.base}/depreciation-method/schedule`, { params: params(q) });
  }

  reportRuns(limit = 200): Observable<ApiReportRun[]> {
    return this.http.get<ApiReportRun[]>(`${this.base}/reports/runs`, { params: params({ limit }) });
  }

  runReport(body: RunReportBody): Observable<ApiReportRun> {
    return this.http.post<ApiReportRun>(`${this.base}/reports/runs`, body);
  }

  reportFile(id: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/reports/runs/${encodeURIComponent(id)}/file`, { observe: 'response', responseType: 'blob' });
  }

  reportPreview(id: string): Observable<{ columns: string[]; rows: string[][]; recordCount: number }> {
    return this.http.get<{ columns: string[]; rows: string[][]; recordCount: number }>(`${this.base}/reports/runs/${encodeURIComponent(id)}/preview`);
  }

  schedules(): Observable<ApiReportSchedule[]> {
    return this.http.get<ApiReportSchedule[]>(`${this.base}/reports/schedules`);
  }

  addSchedule(body: { name: string; slug?: string; format: string; frequency: string; recipients: string[]; start: string; site?: string }): Observable<ApiReportSchedule> {
    return this.http.post<ApiReportSchedule>(`${this.base}/reports/schedules`, body);
  }

  removeSchedule(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/reports/schedules/${encodeURIComponent(id)}`);
  }

  settings(): Observable<ApiFinSettings> {
    return this.http.get<ApiFinSettings>(`${this.base}/settings`);
  }

  saveSettings(body: FinSettingsBody): Observable<ApiFinSettings> {
    return this.http.put<ApiFinSettings>(`${this.base}/settings`, body);
  }
}

function params(q: Query): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(q)) {
    if (v === null || v === undefined || v === '') continue;
    if (Array.isArray(v)) v.forEach((x) => (p = p.append(k, x)));
    else p = p.set(k, String(v));
  }
  return p;
}

// ===== Errors and files =====

/** The message to show for a failed call: validation problems, 403 / 404 / 409 messages, 503 when access can't be checked */
export function finApiError(err: unknown, fallback = 'Something went wrong.'): string {
  if (!(err instanceof HttpErrorResponse)) return fallback;
  if (err.status === 0) return 'The Financial service could not be reached.';
  const body = err.error as { message?: string; title?: string; detail?: string; errors?: Record<string, string[]> } | string | null;
  if (body && typeof body === 'object') {
    if (body.errors && Object.keys(body.errors).length) return Object.values(body.errors).flat().join(' ');
    if (body.message) return body.message;
    if (body.detail) return body.detail;
    if (err.status === 403) return "You don't have permission to do this.";
    if (body.title) return body.title;
  }
  if (typeof body === 'string' && body.trim() && body.length < 300) return body;
  if (err.status === 403) return "You don't have permission to do this.";
  if (err.status === 401) return 'Your session has expired. Sign in again.';
  return fallback;
}

/** Blob calls fail with a Blob body: read it as JSON first */
export async function finBlobError(err: unknown, fallback = 'The file could not be downloaded.'): Promise<string> {
  if (err instanceof HttpErrorResponse && err.error instanceof Blob) {
    try {
      const parsed = JSON.parse(await err.error.text());
      return finApiError(new HttpErrorResponse({ error: parsed, status: err.status }), fallback);
    } catch {
      return finApiError(new HttpErrorResponse({ status: err.status }), fallback);
    }
  }
  return finApiError(err, fallback);
}

/** Saves a file response under the name of its Content-Disposition header */
export function saveBlob(res: HttpResponse<Blob>, fallbackName: string): void {
  const cd = res.headers.get('Content-Disposition') ?? '';
  const star = /filename\*=(?:UTF-8'')?([^;]+)/i.exec(cd);
  const plain = /filename="?([^";]+)"?/i.exec(cd);
  const name = star ? decodeURIComponent(star[1].trim().replace(/^"|"$/g, '')) : plain ? plain[1].trim() : fallbackName;
  const url = URL.createObjectURL(res.body ?? new Blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

// ===== Rows =====

/** A backend row as the register shows it: dates as "10 Nov 2026", times as "10 Nov 2026 08:30" (local) */
export function displayRow(raw: Record<string, unknown>, columns: Column[]): Row {
  const row: Row = {};
  for (const [k, v] of Object.entries(raw)) row[k] = v === null || v === undefined ? null : typeof v === 'number' || typeof v === 'string' ? v : (v as unknown as CellValue);
  for (const c of columns) {
    const v = raw[c.key];
    if (typeof v !== 'string' || !v) continue;
    if (c.type === 'date') row[c.key] = finDate(v.slice(0, 10));
    else if (c.type === 'datetime') {
      const t = Date.parse(v);
      if (!Number.isNaN(t)) row[c.key] = finDateTime(new Date(t));
    }
  }
  return row;
}

/** "10 Nov 2026" → "2026-11-10" (the format the backend takes everywhere) */
export function isoDay(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** "2026-12-31T06:00:00Z" → "31 Dec 2026 11:30" */
export function stampOf(iso: string | null | undefined): string {
  if (!iso) return '';
  const t = Date.parse(iso);
  return Number.isNaN(t) ? String(iso) : finDateTime(new Date(t));
}

// ===== Key figures =====

type Sum = Record<string, unknown>;
const num = (s: Sum, k: string): number | null => (typeof s[k] === 'number' ? (s[k] as number) : null);

/**
 * Writes the figures of the screen's summary into the page's key figure cards (same order as each page's `kpis`).
 * `undefined` keeps a card as the page drew it.
 */
export function liveKpis(slug: string, summary: Sum | null | undefined, currency: string, kpis: Kpi[]): Kpi[] {
  const s = summary ?? {};
  const cur = currency || 'INR';
  const money = (v: number | null) => (v === null ? '-' : cur === 'INR' ? inr(Math.round(v)) : `${cur} ${formatCell(Math.round(v), 'money')}`);
  const count = (v: number | null) => (v === null ? '0' : formatCell(Math.round(v), 'int'));
  const pct = (v: number | null) => (v === null ? '-' : `${v.toFixed(1)}%`);
  const signed = (v: number | null) => (v === null ? '-' : `${v > 0 ? '+' : ''}${v.toFixed(1)}%`);
  /** A money amount with its sign: '+INR 1,200' / '-INR 300' */
  const signedMoney = (v: number) => `${v > 0 ? '+' : v < 0 ? '-' : ''}${money(Math.abs(v))}`;
  const day = (v: unknown) => (typeof v === 'string' && v ? finDate(v.slice(0, 10)) : undefined);
  const m = (k: string) => money(num(s, k));
  const c = (k: string) => count(num(s, k));
  const p = (k: string) => pct(num(s, k));
  const totals = (s['totals'] ?? {}) as Sum;

  let values: (string | undefined)[] = [];
  const patch: Partial<Kpi>[] = [];
  switch (slug) {
    case 'accumulated-depreciation':
      values = [c('assets'), m('cost'), m('accumulatedDepreciation'), p('percentDepreciated'), m('netBookValue'), day(s['asOf'])];
      break;
    case 'net-book-value':
      values = [c('assets'), m('cost'), m('accumulatedDepreciation'), m('netBookValue'), p('netBookValuePercent'), day(s['asOf'])];
      break;
    case 'depreciation-method':
      values = [c('assets'), m('cost'), m('accumulatedDepreciation'), m('netBookValue'), m('depreciationThisYear'), undefined];
      break;
    case 'acquisition-cost':
      values = [c('assets'), m('totalCost'), m('last24Months'), m('averageCost'), m('capexLast24Months'), m('nonCapexLast24Months')];
      break;
    case 'installation-cost':
      values = [c('installations'), m('totalCost'), m('last24Months'), m('averageCost'), c('completed'), c('inProgress'), c('delayed')];
      break;
    case 'capitalization': {
      const change = num(s, 'changePercent');
      values = [c('capitalized'), m('totalValue'), m('last24Months'), m('averageValue'), signed(change), c('notCapitalized')];
      if (change !== null) patch[4] = { valueTone: change >= 0 ? 'good' : 'bad' };
      break;
    }
    case 'maintenance-cost':
      values = [m('totalCost'), m('preventive'), m('corrective'), m('conditionBased'), m('averagePerAsset'), p('percentOfAssetValue')];
      break;
    case 'spare-parts-costs':
      values = [m('totalCost'), m('consumed'), m('inStock'), c('transactions'), m('averagePerWorkOrder'), c('atOrBelowReorderLevel')];
      break;
    case 'labor-cost': {
      const rate = num(s, 'averageRate');
      values = [m('totalCost'), m('internal'), m('external'), `${count(num(s, 'hours'))} hrs`, rate === null ? '-' : `${cur} ${rate.toFixed(1)} /hr`, p('percentOfOpex')];
      break;
    }
    case 'energy-cost': {
      const unit = num(s, 'averageUnitCost');
      const vs = num(s, 'vsLastYearPercent');
      values = [
        m('totalCost'), `${c('consumption')} kWh`, unit === null ? '-' : `${cur} ${unit.toFixed(2)} /kWh`, `${c('emissionsTonnes')} tCO₂e`, p('percentOfOpex'), signed(vs)
      ];
      if (vs !== null) patch[5] = { tone: vs <= 0 ? 'green' : 'red', valueTone: vs <= 0 ? 'good' : 'bad' };
      break;
    }
    case 'downtime-cost': {
      const hours = num(s, 'hours');
      const per = num(s, 'averageHoursPerEvent');
      values = [
        m('totalCost'), hours === null ? '-' : `${formatCell(hours, 'dec1')} hrs`, c('events'), `${m('averageCostPerHour')} /hr`, p('availabilityPercent'),
        per === null ? '-' : `${formatCell(per, 'dec1')} hrs`
      ];
      break;
    }
    case 'disposal-value':
      values = [m('totalValue'), m('totalBookValue'), m('gain'), m('loss'), c('assetsDisposed'), p('percentOfAssets')];
      break;
    case 'total-cost-of-ownership':
      values = [money(num(totals, 'tco')), c('assets'), m('averagePerAsset'), pct(num(totals, 'opexPercent')), money(num(totals, 'opex')), money(num(totals, 'capex'))];
      break;
    case 'financial-reports':
      values = [m('assetValue'), money(num(totals, 'opex')), m('capexLast24Months'), money(num(totals, 'maintenance')), money(num(totals, 'tco')), pct(num(totals, 'opexPercent'))];
      break;
    case 'replacement-planning': {
      const years = (Array.isArray(s['years']) ? s['years'] : []) as { year: string; assets: number; cost: number | null }[];
      const age = num(s, 'averageAge');
      values = [c('assets'), m('estimatedCost'), ...[0, 1, 2].map((i) => (years[i] ? `${years[i].assets} Assets` : undefined)), age === null ? '-' : `${age.toFixed(1)} yrs`, p('percentOfFleet')];
      [0, 1, 2].forEach((i) => {
        const y = years[i];
        if (y) patch[2 + i] = { sub: money(y.cost ?? null), label: i === 0 ? `Next Year (${y.year})` : i === 2 ? `${y.year} and Beyond` : y.year };
      });
      break;
    }
    case 'budget-capex-planning': {
      const year = typeof s['year'] === 'string' ? (s['year'] as string) : '';
      values = [m('totalBudget'), m('capex'), m('opex'), m('committed'), p('utilizationPercent'), m('remaining')];
      if (year) patch[0] = { label: `Total Budget (${year})` };
      break;
    }
    case 'opex-budgets': {
      const year = typeof s['year'] === 'string' ? (s['year'] as string) : '';
      values = [m('opex'), m('capex'), m('totalBudget'), m('committed'), p('utilizationPercent'), m('remaining')];
      if (year) patch[0] = { label: `OPEX Budget (${year})` };
      break;
    }
    // Revaluation / impairment: only approved records are in the amounts
    case 'revaluation': {
      const net = num(s, 'netChange');
      const change = num(s, 'changePercent');
      values = [c('revaluations'), c('assetsRevalued'), m('carryingAmount'), m('fairValue'), net === null ? '-' : signedMoney(net), m('reserveEffect')];
      patch[0] = { sub: `${count(num(s, 'approved'))} approved · ${count(num(s, 'waiting'))} waiting · ${count(num(s, 'rejected'))} rejected` };
      if (net !== null) patch[4] = change === null ? { valueTone: net >= 0 ? 'good' : 'bad' } : { valueTone: net >= 0 ? 'good' : 'bad', suffix: `(${signed(change)})` };
      break;
    }
    case 'impairment':
      values = [c('tests'), c('assetsImpaired'), m('carryingAmount'), m('recoverableAmount'), m('impairmentLoss'), p('lossPercent')];
      patch[0] = { sub: `${count(num(s, 'approved'))} approved · ${count(num(s, 'waiting'))} waiting · ${count(num(s, 'rejected'))} rejected` };
      break;
    case 'disposal-gain-loss': {
      const net = num(s, 'netGainLoss');
      values = [c('assetsDisposed'), m('bookValue'), m('disposalValue'), m('gain'), m('loss'), net === null ? '-' : signedMoney(net)];
      patch[0] = { sub: `${count(num(s, 'inProgress'))} in progress` };
      patch[3] = { sub: `${count(num(s, 'assetsWithGain'))} assets` };
      patch[4] = { sub: `${count(num(s, 'assetsWithLoss'))} assets` };
      if (net !== null) patch[5] = { valueTone: net >= 0 ? 'good' : 'bad' };
      break;
    }
    case 'part-consumptions':
      values = [m('consumed'), c('transactions'), m('averagePerWorkOrder'), m('inStock'), m('totalCost'), c('atOrBelowReorderLevel')];
      break;
    case 'energy-readings': {
      const unit = num(s, 'averageUnitCost');
      const co2 = num(s, 'emissionsTonnes');
      values = [
        m('totalCost'), `${c('consumption')} kWh`, `${c('fuelLitres')} L`, unit === null ? '-' : `${cur} ${unit.toFixed(2)} /kWh`,
        co2 === null ? '-' : `${formatCell(co2, 'decimal')} tCO₂e`, p('percentOfOpex')
      ];
      break;
    }
  }
  return kpis.map((k, i) => ({ ...k, ...(values[i] !== undefined ? { value: values[i] as string } : {}), ...(patch[i] ?? {}) }));
}
