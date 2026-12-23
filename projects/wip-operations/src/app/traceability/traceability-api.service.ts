import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { QualityCheck, Trace, TraceLink, TraceStatus, TraceType } from './trace.model';

/**
 * Traceability API (WIP service, /api/trace-records): trace records with their inputs (BOM), events, quality checks,
 * documents and coverage, the header counts, the forward / backward genealogy and the create / duplicate / status commands.
 */

interface ApiTrace {
  id: string;
  traceId: string;
  traceType: string;
  batchNo: string;
  product: string;
  jobOrderNo?: string | null;
  process?: string | null;
  quantity: number;
  unit: string;
  equipment?: string | null;
  producedAt?: string | null;
  inputs: { materialName: string; lotNo?: string | null; quantity: number; uom?: string | null }[];
  serialNumbers: string[];
  events: { step: string; at: string; by?: string | null }[];
  traceabilityStatus: string;
  createdBy?: string | null;
  createdAt?: string | null;
  qualityChecks?: { name: string; result: string; at: string; by?: string | null }[] | null;
  documents?: { name: string }[] | null;
  coverage?: { materials: boolean; process: boolean; quality: boolean; output: boolean; documents: boolean } | null;
}

interface ApiNode {
  lotNo: string;
  product?: string | null;
  detail?: string | null;
  children: ApiNode[];
}

export interface TraceSummary {
  batches: number;
  traceable: number;
  traceablePercent?: number | null;
  partial: number;
  exceptions: number;
  lineageCapture?: number | null;
}

export interface TraceOptions {
  traceTypes: TraceType[];
  processes: string[];
  statuses: TraceStatus[];
}

export type TraceRow = Trace & { uid: string };

const link = (n: ApiNode): TraceLink => ({ ref: n.lotNo, name: n.product ?? '', detail: n.detail ?? '' });

function toTrace(t: ApiTrace): TraceRow {
  const c = t.coverage ?? { materials: false, process: false, quality: false, output: false, documents: false };
  return {
    uid: t.id,
    id: t.traceId,
    type: t.traceType as TraceType,
    batch: t.batchNo,
    product: t.product,
    job: t.jobOrderNo ?? '',
    process: t.process ?? '',
    qty: t.quantity ?? 0,
    unit: t.unit ?? '',
    status: t.traceabilityStatus as TraceStatus,
    createdOn: localIso(t.createdAt),
    productionDate: localIso(t.producedAt ?? t.createdAt).slice(0, 10),
    serial: t.serialNumbers?.length ? t.serialNumbers.join(', ') : '–',
    createdBy: t.createdBy ?? '',
    flow: [
      { label: 'Raw Material', sub: '(Intake)', done: c.materials },
      { label: 'Processing', sub: t.process ? `(${t.process})` : '', done: c.process },
      { label: 'Production', sub: t.equipment ? `(${t.equipment})` : '', done: (t.events ?? []).length > 0 },
      { label: 'Quality Inspection', sub: '', done: c.quality },
      { label: 'Final Output', sub: `(${t.batchNo})`, done: c.output },
    ],
    bom: (t.inputs ?? []).map((i) => ({ material: i.materialName, lot: i.lotNo ?? '–', qty: i.quantity, uom: i.uom ?? t.unit })),
    events: (t.events ?? []).map((e) => ({ stage: e.step, at: localIso(e.at), by: e.by ?? '' })),
    docs: (t.documents ?? []).map((d) => ({ name: d.name })),
    forward: [],
    backward: [],
    quality: (t.qualityChecks ?? []).map((q) => ({ name: q.name, result: q.result as QualityCheck['result'], at: localIso(q.at), by: q.by ?? '' })),
    coverage: c,
  };
}

@Injectable({ providedIn: 'root' })
export class TraceabilityApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/trace-records`;

  /** GET /api/trace-records (max page size 200), newest first. */
  list(): Observable<TraceRow[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'createdAt').set('sortDir', 'desc');
    return this.http.get<{ items: ApiTrace[] }>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toTrace)));
  }

  summary(): Observable<TraceSummary> {
    return this.http.get<TraceSummary>(`${this.base}/summary`);
  }

  options(): Observable<TraceOptions> {
    return this.http.get<TraceOptions>(`${this.base}/filter-options`);
  }

  /** GET /{id}/lineage: the trace with its backward (inputs) and forward (used in / dispatched) links. */
  lineage(uid: string): Observable<TraceRow> {
    return this.http
      .get<{ trace: ApiTrace; backward: ApiNode; forward: ApiNode }>(`${this.base}/${encodeURIComponent(uid)}/lineage`)
      .pipe(map((r) => ({ ...toTrace(r.trace), backward: (r.backward?.children ?? []).map(link), forward: (r.forward?.children ?? []).map(link) })));
  }

  /** POST /api/trace-records (job order by number or id). */
  create(body: { traceType: string; batchNo: string; product: string; jobOrderNo: string; process?: string; quantity: number }): Observable<unknown> {
    return this.http.post(this.base, body);
  }

  /** POST /{id}/duplicate: the copy gets the next free batch suffix. */
  duplicate(uid: string): Observable<{ traceId?: string }> {
    return this.http.post<{ traceId?: string }>(`${this.base}/${encodeURIComponent(uid)}/duplicate`, {});
  }

  /** PATCH /{id}/status: override (Exception needs a reason). */
  setStatus(uid: string, status: TraceStatus, reason?: string): Observable<unknown> {
    return this.http.patch(`${this.base}/${encodeURIComponent(uid)}/status`, { status, reason: reason ?? null });
  }
}
