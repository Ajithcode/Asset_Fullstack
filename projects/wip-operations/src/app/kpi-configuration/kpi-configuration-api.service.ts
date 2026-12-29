import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { Kpi, KpiHealth, KpiStatus } from './kpi.model';

/**
 * KPI Configuration API of the WIP service (port 5440): /api/kpi-masters. Maps KpiResponse rows onto Kpi.
 */

/** KpiResponse (camelCase) */
interface KpiDto {
  id: string;
  kpiCode: string;
  kpiName: string;
  category: string;
  metric: string | null;
  calculation: string | null;
  unit: string | null;
  direction: string;
  target: number | null;
  amberFrom: number | null;
  assignedTo: string;
  status: string;
  description: string | null;
  frequency: string;
  lastValue: number | null;
  lastValueText: string | null;
  performance: string;
  performanceLabel: string;
  score: number | null;
  usedByTemplates: number;
  dataSource: string | null;
}

/** GET /api/kpi-masters/summary */
export interface KpiSummary {
  total: number;
  active: number;
  paused: number;
  inactive: number;
  overallPerformance: number | null;
  previousPerformance: number | null;
  changeVsPrevious: number | null;
  overview: { performance: string; label: string; count: number; percent: number }[];
  trend: { date: string; label: string; score: number | null; readings: number }[];
  byCategory: { category: string; count: number; active: number; averageScore: number | null }[];
}

/** GET /api/kpi-masters/filter-options (the lists the screen uses) */
export interface KpiOptions {
  categories: string[];
  statuses: string[];
  assignedTo: string[];
  defaultTarget: number | null;
  defaultAmberFrom: number | null;
}

/** POST /api/kpi-masters/import */
export interface KpiImportResult {
  created: number;
  updated: number;
  skipped: number;
  failed: number;
  rows: { row: number; kpiCode: string | null; kpiName: string | null; outcome: string; message: string | null }[];
}

/** A KPI with its API id and reading info. */
export type ApiKpi = Kpi & { uid?: string; unit?: string; lastValueText?: string; usedByTemplates?: number; dataSource?: string };

/** The fields the add / edit dialog sends. */
export interface KpiForm {
  name: string;
  category: string;
  metric: string;
  target: number;
  amberFrom: number;
  assignedTo: string;
  status: KpiStatus;
  description: string;
}

const HEALTH: Record<string, KpiHealth> = { Green: 'on-track', Amber: 'within', Red: 'below' };

function toKpi(d: KpiDto): ApiKpi {
  return {
    uid: d.id,
    code: d.kpiCode,
    name: d.kpiName,
    category: d.category,
    metric: d.metric ?? d.calculation ?? '',
    target: d.target ?? 0,
    amberFrom: d.amberFrom ?? 0,
    assignedTo: d.assignedTo,
    status: d.status as KpiStatus,
    health: HEALTH[d.performance] ?? 'no-data',
    description: d.description ?? '',
    unit: d.unit ?? '',
    lastValueText: d.lastValueText ?? '',
    usedByTemplates: d.usedByTemplates,
    dataSource: d.dataSource ?? 'Manual',
  };
}

function toBody(f: KpiForm): Record<string, unknown> {
  return {
    kpiName: f.name.trim(),
    category: f.category,
    metric: f.metric.trim(),
    target: Number(f.target),
    amberFrom: Number(f.amberFrom),
    assignedTo: f.assignedTo,
    status: f.status,
    description: f.description.trim(),
  };
}

@Injectable({ providedIn: 'root' })
export class KpiConfigurationApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/kpi-masters`;

  list(): Observable<ApiKpi[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200);
    return this.http.get<{ items: KpiDto[] }>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toKpi)));
  }

  summary(): Observable<KpiSummary> {
    return this.http.get<KpiSummary>(`${this.base}/summary`);
  }

  options(): Observable<KpiOptions> {
    return this.http.get<Partial<KpiOptions>>(`${this.base}/filter-options`).pipe(
      map((o) => ({
        categories: o.categories ?? [],
        statuses: o.statuses ?? [],
        assignedTo: o.assignedTo ?? [],
        defaultTarget: o.defaultTarget ?? null,
        defaultAmberFrom: o.defaultAmberFrom ?? null,
      })),
    );
  }

  create(f: KpiForm): Observable<ApiKpi> {
    return this.http.post<KpiDto>(this.base, toBody(f)).pipe(map(toKpi));
  }

  update(uid: string, f: KpiForm): Observable<ApiKpi> {
    return this.http.put<KpiDto>(`${this.base}/${encodeURIComponent(uid)}`, toBody(f)).pipe(map(toKpi));
  }

  setStatus(uid: string, status: KpiStatus): Observable<ApiKpi> {
    return this.http.patch<KpiDto>(`${this.base}/${encodeURIComponent(uid)}/status`, { status }).pipe(map(toKpi));
  }

  duplicate(uid: string): Observable<ApiKpi> {
    return this.http.post<KpiDto>(`${this.base}/${encodeURIComponent(uid)}/duplicate`, {}).pipe(map(toKpi));
  }

  remove(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}`);
  }

  /** CSV upload (multipart, field "file"); existing codes are skipped. */
  importCsv(file: File): Observable<KpiImportResult> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<KpiImportResult>(`${this.base}/import`, form);
  }

  /** Server CSV of the KPIs matching the filters (GET /export). */
  exportCsv(f: { search: string; category: string; status: string; assignedTo: string }): Observable<Blob> {
    return this.http.get(`${this.base}/export`, { params: params(f), responseType: 'blob' });
  }

  /** Empty CSV with the import columns (GET /import-template). */
  importTemplate(): Observable<Blob> {
    return this.http.get(`${this.base}/import-template`, { responseType: 'blob' });
  }

  /** CSV of recorded values (GET /readings/export); from / to are ISO timestamps. */
  exportReadings(f: { performance: string; from: string; to: string }): Observable<Blob> {
    return this.http.get(`${this.base}/readings/export`, { params: params(f), responseType: 'blob' });
  }

  /** Records an actual value for an Active KPI (POST /{id}/readings, RecordKpiReadingRequest). */
  recordReading(uid: string, body: { value: number; measuredAt: string | null; remarks: string | null }): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/readings`, { ...body, source: null, userName: null });
  }

  // ----- WIP KPI engine (/api/wip-kpis)

  private readonly engine = `${environment.wipApiUrl}api/wip-kpis`;

  /** Metrics the WIP engine can calculate. */
  library(): Observable<WipKpiMetric[]> {
    return this.http.get<WipKpiMetric[]>(`${this.engine}/library`);
  }

  /** Calculated value of every library metric over the period (default: last 30 days). */
  values(from: string, to: string): Observable<{ from: string; to: string; values: WipKpiValue[] }> {
    return this.http.get<{ from: string; to: string; values: WipKpiValue[] }>(`${this.engine}/values`, { params: params({ from, to }) });
  }

  /** Weighted composite score; with post the calculated values are recorded as System readings. */
  score(from: string, to: string, post: boolean): Observable<WipKpiScore> {
    return this.http.get<WipKpiScore>(`${this.engine}/score`, { params: params({ from, to }).set('post', post) });
  }

  /** Links a KPI to a WIP metric (empty key clears it), sets its weight and data source. */
  setDefinition(uid: string, body: { metricKey: string | null; weight: number | null; dataSource: string | null }): Observable<WipKpiDefinition> {
    return this.http.patch<WipKpiDefinition>(`${this.engine}/definitions/${encodeURIComponent(uid)}`, body);
  }
}

function params(f: Record<string, string>): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(f)) if (v) p = p.set(k, v);
  return p;
}

/** WipKpiDefinition (GET /api/wip-kpis/library). */
export interface WipKpiMetric {
  key: string;
  name: string;
  unit: string;
  higherIsBetter: boolean;
  dataSource: string;
  formula: string;
}

/** KpiValue (GET /api/wip-kpis/values). */
export interface WipKpiValue {
  key: string;
  name: string;
  value: number | null;
  unit: string;
  higherIsBetter: boolean;
  sampleSize: number;
  source: string;
}

/** GET /api/wip-kpis/score */
export interface WipKpiScore {
  from: string;
  to: string;
  overallScore: number | null;
  method: string;
  kpisScored: number;
  kpisWithoutMetricKey: number;
  kpis: {
    id: string;
    kpiId: string;
    kpiName: string;
    metricKey: string;
    value: number | null;
    target: number | null;
    weight: number;
    score: number | null;
    performance: string;
    sampleSize?: number;
    status: string;
  }[];
}

/** 200 of PATCH /api/wip-kpis/definitions/{id}. */
export interface WipKpiDefinition {
  id: string;
  kpiId: string;
  kpiName: string;
  metricKey: string | null;
  weight: number | null;
  dataSource: string | null;
  unit: string | null;
  target: number | null;
}
