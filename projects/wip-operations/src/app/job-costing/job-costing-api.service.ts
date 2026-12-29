import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { Band, Calc, COST_ELEMENTS, CostElement, CostStatus, JobCalc, JobCost, LabourLine, MachineLine, MaterialLine } from './job-costing.data';

/** Row of GET /api/job-costing (page.items) and `job` of the detail */
interface JobCostRowDto {
  jobOrderId: string;
  jobOrderNo: string;
  jobName: string | null;
  templateCode: string | null;
  templateName: string | null;
  product: string | null;
  workCenterId: string | null;
  jobStatus: string | null;
  externalRef: string | null;
  plannedQuantity: number;
  completedQuantity: number | null;
  uom: string | null;
  percentComplete: number;
  equivalentUnits: number;
  estimated: number;
  standardForWorkDone: number;
  actualToDate: number;
  committed: number;
  remaining: number;
  eac: number;
  variance: number;
  variancePercent: number;
  band: string;
  costPerUnit: number | null;
  standardCostPerUnit: number;
  costOfPoorQuality: number;
  period: string | null;
  status: string;
  lastCalculatedAt: string | null;
  erpDocument: string | null;
  currency: string | null;
}

export interface JobCostKpis {
  jobs: number;
  actualToDate: number;
  estimated: number;
  eac: number;
  variance: number;
  variancePercent: number;
  averageCostPerUnit: number;
  averageStandardCostPerUnit: number;
  overBudget: number;
  costOfPoorQuality: number;
  rework: number;
  scrap: number;
  committed: number;
  open: number;
  locked: number;
  posted: number;
  lastCalculatedAt: string | null;
}

/** GET /api/job-costing/summary */
export interface JobCostSummary {
  kpis: JobCostKpis;
  byElement: { element: string; estimate: number; actual: number; eac: number }[];
  byBand: Record<string, number>;
}

/** Body of PUT /api/job-costing/{jobId} (SaveJobCostRequest) – null fields are kept. */
export interface SaveJobCostRequest {
  period: string | null;
  percentComplete: number | null;
  completedQuantity: number | null;
  qualityAllowance: number | null;
  committed: number | null;
  overheadBasis: string | null;
  overheadStandardRate: number | null;
  overheadActualRate: number | null;
  overheadPool: string | null;
  currency: string | null;
}

/** Body of PUT /api/job-costing/{jobId}/lines/{lineId} (SaveCostLineRequest). */
export interface SaveCostLineRequest {
  element: string;
  reference: string;
  description: string | null;
  uomOrRole: string | null;
  stage: string | null;
  perUnit: number | null;
  standardPrice: number | null;
  actualQuantity: number | null;
  actualPrice: number | null;
}

/** Body of POST / PUT /api/job-costing/{jobId}/losses (SaveCostLossRequest). */
export interface SaveCostLossRequest {
  kind: string;
  reference: string | null;
  stage: string | null;
  quantity: number | null;
  cost: number | null;
  reason: string | null;
}

/** Editable values of a cost sheet as the API stores them (kept beside the screen model). */
export interface CostSheetEdit {
  currency: string;
  lines: (SaveCostLineRequest & { lineId: string; source: string | null })[];
  losses: (SaveCostLossRequest & { lossId: string; source: string | null })[];
}

/** Filters GET /api/job-costing/export understands. */
export interface JobCostExportFilter {
  band?: string;
  workCenter?: string;
  search?: string;
}

interface LineDto {
  lineId: string;
  element: string;
  source: string | null;
  reference: string | null;
  description: string | null;
  uomOrRole: string | null;
  stage: string | null;
  perUnit: number;
  standardPrice: number;
  actualQuantity: number;
  actualPrice: number;
  cost: number;
  standard: number;
  priceVariance: number;
  usageVariance: number;
  remaining: number;
  standardQuantity: number;
}

interface DetailDto {
  job: JobCostRowDto;
  elements: { element: string; estimate: number; standard: number; actual: number; variance: number; eac: number; priceVariance: number; usageVariance: number }[];
  stages: { stage: string; standard: number; actual: number }[];
  overhead: { basis: string; pool: string | null; standardRate: number; actualRate: number; baseHours: number; standardBaseHours: number };
  materials: LineDto[];
  labour: LineDto[];
  machines: LineDto[];
  losses: { lossId: string; kind: string; reference: string | null; stage: string | null; quantity: number; cost: number; reason: string | null; source: string | null }[];
  qualityAllowance: number;
  trend: { date: string; actual: number; budget: number }[];
}

export interface JobCostOptions {
  workCenters: { id: string; code: string; name: string }[];
  statuses: string[];
}

/** Job cost row as the screen shows it, plus the job order id the API addresses it by. */
export type ApiJobCalc = JobCalc & { jobOrderId: string; edit?: CostSheetEdit };

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

/** "dd-Mon-yyyy HH:mm" in local time, '—' when never calculated. */
export function costStamp(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  return isNaN(d.getTime()) ? '—' : `${pad(d.getDate())}-${MONTHS[d.getMonth()]}-${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

const lineCalc = (l: LineDto): Calc => ({
  budget: 0,
  std: l.standard,
  actual: l.cost,
  price: l.priceVariance,
  usage: l.usageVariance,
  remaining: l.remaining,
  stdQty: l.standardQuantity
});

/** WIP / Operations › Job Costing (/api/job-costing). */
@Injectable({ providedIn: 'root' })
export class JobCostingApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/job-costing`;

  list(): Observable<{ kpis: JobCostKpis; rows: ApiJobCalc[] }> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200);
    return this.http
      .get<{ kpis: JobCostKpis; page: { items: JobCostRowDto[] } }>(this.url, { params })
      .pipe(map((r) => ({ kpis: r.kpis, rows: (r.page?.items ?? []).map((x) => this.fromRow(x)) })));
  }

  summary(workCenter?: string): Observable<JobCostSummary> {
    let params = new HttpParams();
    if (workCenter) params = params.set('workCenter', workCenter);
    return this.http.get<JobCostSummary>(`${this.url}/summary`, { params });
  }

  /** CSV file built by the API (GET /export). */
  exportCsv(filter: JobCostExportFilter): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(filter)) if (v) params = params.set(k, v);
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  update(jobId: string, body: SaveJobCostRequest): Observable<ApiJobCalc> {
    return this.http.put<DetailDto>(`${this.url}/${encodeURIComponent(jobId)}`, body).pipe(map((d) => this.fromDetail(d)));
  }

  /** Line / loss edits answer with the detail without its trend, so callers re-read the detail. */
  updateLine(jobId: string, lineId: string, body: SaveCostLineRequest): Observable<unknown> {
    return this.http.put(`${this.url}/${encodeURIComponent(jobId)}/lines/${encodeURIComponent(lineId)}`, body);
  }

  addLoss(jobId: string, body: SaveCostLossRequest): Observable<unknown> {
    return this.http.post(`${this.url}/${encodeURIComponent(jobId)}/losses`, body);
  }

  updateLoss(jobId: string, lossId: string, body: SaveCostLossRequest): Observable<unknown> {
    return this.http.put(`${this.url}/${encodeURIComponent(jobId)}/losses/${encodeURIComponent(lossId)}`, body);
  }

  deleteLoss(jobId: string, lossId: string): Observable<unknown> {
    return this.http.delete(`${this.url}/${encodeURIComponent(jobId)}/losses/${encodeURIComponent(lossId)}`);
  }

  options(): Observable<JobCostOptions> {
    return this.http.get<JobCostOptions>(`${this.url}/form-options`);
  }

  get(jobId: string): Observable<ApiJobCalc> {
    return this.http.get<DetailDto>(`${this.url}/${encodeURIComponent(jobId)}`).pipe(map((d) => this.fromDetail(d)));
  }

  recalculateAll(): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.url}/recalculate`, {});
  }

  recalculate(jobId: string): Observable<ApiJobCalc> {
    return this.http.post<DetailDto>(`${this.url}/${encodeURIComponent(jobId)}/recalculate`, {}).pipe(map((d) => this.fromDetail(d)));
  }

  lock(jobId: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.url}/${encodeURIComponent(jobId)}/lock`, {});
  }

  unlock(jobId: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.url}/${encodeURIComponent(jobId)}/unlock`, {});
  }

  postErp(jobId: string): Observable<{ message: string; erpDocument: string }> {
    return this.http.post<{ message: string; erpDocument: string }>(`${this.url}/${encodeURIComponent(jobId)}/post-erp`, {});
  }

  private fromRow(x: JobCostRowDto): ApiJobCalc {
    const c: JobCost = {
      jobCode: x.jobOrderNo,
      period: x.period ?? '',
      completedQty: x.completedQuantity ?? 0,
      pctComplete: x.percentComplete,
      qualityAllowance: 0,
      committed: x.committed,
      start: '',
      plannedDays: 0,
      daily: [],
      status: x.status as CostStatus,
      lastCalc: costStamp(x.lastCalculatedAt),
      erpDoc: x.erpDocument ?? '',
      materials: [],
      labour: [],
      machines: [],
      losses: [],
      overhead: { basis: 'Labour hours', stdRate: 0, rate: 0, pool: '' }
    };
    return {
      jobOrderId: x.jobOrderId,
      c,
      code: x.jobOrderNo,
      name: x.jobName ?? x.jobOrderNo,
      templateCode: x.templateCode ?? '',
      templateName: x.templateName ?? '',
      product: x.product ?? '—',
      workCenter: x.workCenterId ?? '',
      jobStatus: x.jobStatus ?? '',
      plannedQty: x.plannedQuantity,
      uom: x.uom ?? '',
      ext: x.externalRef ?? '',
      eq: x.equivalentUnits,
      budget: x.estimated,
      std: x.standardForWorkDone,
      actual: x.actualToDate,
      remaining: x.remaining,
      eac: x.eac,
      variance: x.variance,
      variancePct: x.variancePercent,
      band: x.band as Band,
      cpu: x.costPerUnit,
      stdCpu: x.standardCostPerUnit,
      copq: x.costOfPoorQuality,
      elems: [],
      stages: [],
      mats: [],
      labs: [],
      macs: [],
      ohBase: 0,
      ohStdBase: 0
    };
  }

  private fromDetail(d: DetailDto): ApiJobCalc {
    const row = this.fromRow(d.job);
    const mats = (d.materials ?? []).map((l) => ({
      l: { item: l.reference ?? '', desc: l.description ?? '', uom: l.uomOrRole ?? '', stage: l.stage ?? '', perUnit: l.perUnit, stdPrice: l.standardPrice, actQty: l.actualQuantity, actPrice: l.actualPrice } as MaterialLine,
      r: lineCalc(l)
    }));
    const labs = (d.labour ?? []).map((l) => ({
      l: { operator: l.description ?? l.reference ?? '', role: l.uomOrRole ?? '', stage: l.stage ?? '', perUnit: l.perUnit, stdRate: l.standardPrice, hours: l.actualQuantity, rate: l.actualPrice } as LabourLine,
      r: lineCalc(l)
    }));
    const macs = (d.machines ?? []).map((l) => ({
      l: { assetId: l.reference ?? '', name: l.description ?? '', stage: l.stage ?? '', perUnit: l.perUnit, stdRate: l.standardPrice, hours: l.actualQuantity, rate: l.actualPrice } as MachineLine,
      r: lineCalc(l)
    }));
    const elems = COST_ELEMENTS.map((el) => {
      const e = (d.elements ?? []).find((x) => x.element === el);
      return {
        el: el as CostElement,
        budget: e?.estimate ?? 0,
        std: e?.standard ?? 0,
        actual: e?.actual ?? 0,
        price: e?.priceVariance ?? 0,
        usage: e?.usageVariance ?? 0,
        remaining: (e?.eac ?? 0) - (e?.actual ?? 0),
        stdQty: 0,
        eac: e?.eac ?? 0,
        variance: e?.variance ?? 0
      };
    });

    // Cost trend: per-day spend up to today (the screen scales it to actual-to-date) and the planned span.
    const trend = d.trend ?? [];
    const today = new Date().toISOString().slice(0, 10);
    const daily: number[] = [];
    let prev = 0;
    for (const p of trend) {
      if (p.date.slice(0, 10) > today) break;
      daily.push(Math.max(0, p.actual - prev));
      prev = p.actual;
    }
    const full = trend.findIndex((p) => p.budget >= row.budget - 0.005);
    const plannedDays = Math.max(1, full >= 0 ? full + 1 : trend.length);

    const editLine = (l: LineDto) => ({
      lineId: l.lineId, element: l.element, reference: l.reference ?? '', description: l.description, uomOrRole: l.uomOrRole, stage: l.stage,
      perUnit: l.perUnit, standardPrice: l.standardPrice, actualQuantity: l.actualQuantity, actualPrice: l.actualPrice, source: l.source
    });
    const edit: CostSheetEdit = {
      currency: d.job?.currency ?? '',
      lines: [...(d.materials ?? []), ...(d.labour ?? []), ...(d.machines ?? [])].map(editLine),
      losses: (d.losses ?? []).map((x) => ({ lossId: x.lossId, kind: x.kind, reference: x.reference, stage: x.stage, quantity: x.quantity, cost: x.cost, reason: x.reason, source: x.source }))
    };

    const oh = d.overhead;
    row.c = {
      ...row.c,
      qualityAllowance: d.qualityAllowance ?? 0,
      start: trend.length ? trend[0].date.slice(0, 10) : today,
      plannedDays,
      daily,
      losses: (d.losses ?? []).map((x) => ({ kind: x.kind === 'Scrap' ? 'Scrap' : 'Rework', ref: x.reference ?? '', stage: x.stage ?? '', qty: x.quantity, cost: x.cost, reason: x.reason ?? '' })),
      overhead: { basis: oh?.basis === 'Machine hours' ? 'Machine hours' : 'Labour hours', stdRate: oh?.standardRate ?? 0, rate: oh?.actualRate ?? 0, pool: oh?.pool ?? '' }
    };
    return {
      ...row,
      edit,
      elems,
      stages: (d.stages ?? []).map((s) => ({ stage: s.stage, std: s.standard, actual: s.actual })),
      mats,
      labs,
      macs,
      ohBase: oh?.baseHours ?? 0,
      ohStdBase: oh?.standardBaseHours ?? 0
    };
  }
}
