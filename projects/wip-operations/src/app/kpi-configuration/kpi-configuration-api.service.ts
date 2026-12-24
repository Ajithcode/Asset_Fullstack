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
export type ApiKpi = Kpi & { uid?: string; unit?: string; lastValueText?: string; usedByTemplates?: number };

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
}
