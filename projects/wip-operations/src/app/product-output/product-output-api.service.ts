import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { Production, ProductionStatus } from './production.model';

/**
 * Production Output API (WIP service, /api/production-records): production runs per job order, output
 * recording, rejects, status changes and the run detail (trend, materials, resources, cost, history).
 */

interface ProductionDto {
  id: string;
  productionNo: string;
  jobOrderNo: string | null;
  product: string;
  process: string | null;
  line: string | null;
  plannedQty: number;
  goodQty: number;
  rejectQty: number;
  unit: string;
  availability: number | null;
  performance: number | null;
  quality: number | null;
  plannedStart: string | null;
  plannedEnd: string | null;
  startedAt: string | null;
  endedAt: string | null;
  status: string;
  owner: string | null;
  createdAt: string | null;
  createdBy: string | null;
}

interface DetailDto {
  record: ProductionDto;
  trend: { day: string; planned: number; actual: number | null }[];
  materials: { material: string; planned: number; used: number; uom: string | null }[];
  resources: { resource: string; planned: number; actual: number }[];
  cost: { material: number; labour: number; machine: number; overhead: number; reworkScrap: number };
  rejects: { at: string; reason: string; qty: number; by: string | null }[];
  attachments: { fileName: string }[];
  history: { at: string; by: string | null; text: string }[];
}

/** GET /api/production-records/summary */
export interface ProductionSummary {
  plannedOutput: number;
  goodOutput: number;
  yield: number | null;
  rejectRate: number | null;
  oee: number | null;
}

/** GET /api/production-records/filter-options */
export interface ProductionOptions {
  processes: string[];
  lines: string[];
  statuses: string[];
  rejectReasons: string[];
}

/** New run (POST) or planned-quantity change (PUT) */
export interface SaveProduction {
  jobOrderNo?: string;
  product?: string;
  process?: string;
  line?: string;
  plannedQty?: number;
  unit?: string;
  owner?: string;
}

export type ProductionRow = Production & { uid: string };

function toProduction(d: ProductionDto): ProductionRow {
  const start = localIso(d.startedAt ?? d.plannedStart ?? d.createdAt);
  return {
    uid: d.id,
    id: d.productionNo,
    job: d.jobOrderNo ?? '',
    product: d.product,
    process: d.process ?? '',
    line: d.line ?? '',
    planned: d.plannedQty,
    actual: d.goodQty,
    rejects: d.rejectQty,
    status: d.status as ProductionStatus,
    start,
    end: localIso(d.endedAt),
    expectedEnd: localIso(d.plannedEnd),
    owner: d.owner ?? '',
    unit: d.unit,
    trend: [],
    resources: [],
    materials: [],
    rejectLog: [],
    oee: { availability: d.availability ?? 0, performance: d.performance ?? 0, quality: d.quality ?? 0 },
    cost: { material: 0, labor: 0, overhead: 0 },
    attachments: [],
    history: [],
  };
}

@Injectable({ providedIn: 'root' })
export class ProductOutputApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/production-records`;

  list(): Observable<ProductionRow[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'startedAt').set('sortDir', 'desc');
    return this.http.get<{ items: ProductionDto[] }>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toProduction)));
  }

  summary(): Observable<ProductionSummary> {
    return this.http.get<ProductionSummary>(`${this.base}/summary`);
  }

  options(): Observable<ProductionOptions> {
    return this.http.get<ProductionOptions>(`${this.base}/filter-options`);
  }

  /** Run with its trend, materials, resources, cost, rejects, attachments and history (GET /{id}/detail). */
  detail(uid: string): Observable<ProductionRow> {
    return this.http.get<DetailDto>(`${this.base}/${encodeURIComponent(uid)}/detail`).pipe(
      map((d) => ({
        ...toProduction(d.record),
        trend: (d.trend ?? []).map((t) => ({ day: t.day.slice(5), planned: t.planned, actual: t.actual ?? 0 })),
        materials: (d.materials ?? []).map((m) => ({ material: m.material, planned: m.planned, used: m.used, uom: m.uom ?? '' })),
        resources: (d.resources ?? []).map((x) => ({ resource: x.resource, planned: x.planned, actual: x.actual })),
        cost: {
          material: d.cost?.material ?? 0,
          labor: d.cost?.labour ?? 0,
          overhead: (d.cost?.overhead ?? 0) + (d.cost?.machine ?? 0) + (d.cost?.reworkScrap ?? 0),
        },
        rejectLog: (d.rejects ?? []).map((x) => ({ at: localIso(x.at), reason: x.reason, qty: x.qty, by: x.by ?? '' })),
        attachments: (d.attachments ?? []).map((a) => a.fileName),
        history: (d.history ?? []).map((h) => ({ at: localIso(h.at), by: h.by ?? '', text: h.text })),
      })),
    );
  }

  create(body: SaveProduction): Observable<{ id: string; productionNo: string }> {
    return this.http.post<{ id: string; productionNo: string }>(this.base, body);
  }

  update(uid: string, body: SaveProduction): Observable<unknown> {
    return this.http.put(`${this.base}/${encodeURIComponent(uid)}`, body);
  }

  /** Adds produced units: total produced = good + rejected. */
  recordOutput(uid: string, good: number, reject: number): Observable<unknown> {
    return this.http.patch(`${this.base}/${encodeURIComponent(uid)}/output`, { addActualQty: good + reject, addRejectQty: reject });
  }

  /** Moves good units to rejected with a reason. */
  logRejects(uid: string, qty: number, reason: string): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/rejects`, { qty, reason, fromGood: true });
  }

  setStatus(uid: string, status: string): Observable<unknown> {
    return this.http.patch(`${this.base}/${encodeURIComponent(uid)}/status`, { status });
  }
}
