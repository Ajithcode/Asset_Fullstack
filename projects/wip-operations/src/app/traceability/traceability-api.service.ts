import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, switchMap } from 'rxjs';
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
  documents?: { id: string; name: string; url?: string | null }[] | null;
  coverage?: { materials: boolean; process: boolean; quality: boolean; output: boolean; documents: boolean } | null;
  exceptions?: { sequence: number; description: string; raisedBy?: string | null; raisedAt: string; resolvedBy?: string | null; resolvedAt?: string | null; resolution?: string | null }[] | null;
  dispatches?: { sequence: number; ref: string; name?: string | null; qty: number; at: string; by?: string | null }[] | null;
}

/** One figure of GET /api/traceability/completeness */
export interface CompletenessFigure {
  numerator: number;
  denominator: number;
  percent: number;
  definition: string;
}

/** GET /api/traceability/completeness: data-completeness figures and the records that break them. */
export interface TraceCompleteness {
  lineageCapture: CompletenessFigure;
  itemTraceability: CompletenessFigure;
  stageCoverage: CompletenessFigure;
  exceptionCount: number;
  exceptions: { jobOrderId?: string; wipItemId?: string; serialNo?: string | null; reason: string }[];
}

/** Body of PUT /api/trace-records/{id} (fields left out are kept). */
export interface TraceUpdate {
  traceType?: string;
  batchNo?: string;
  product?: string;
  jobOrderNo?: string;
  process?: string;
  quantity?: number;
}

/** Body of POST /api/traceability/split */
export interface SplitBody {
  item: string;
  children: { serialNo?: string | null; batchNo?: string | null; quantity: number; barcode?: string | null }[];
  reason?: string | null;
}

/** Body of POST /api/traceability/merge */
export interface MergeBody {
  items: string[];
  serialNo?: string | null;
  batchNo?: string | null;
  barcode?: string | null;
  reason?: string | null;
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
    docs: (t.documents ?? []).map((d) => ({ id: d.id, name: d.name, url: d.url ?? null })),
    forward: [],
    backward: [],
    quality: (t.qualityChecks ?? []).map((q) => ({ name: q.name, result: q.result as QualityCheck['result'], at: localIso(q.at), by: q.by ?? '' })),
    coverage: c,
    exceptions: (t.exceptions ?? []).map((e) => ({
      sequence: e.sequence, description: e.description, raisedBy: e.raisedBy ?? '', raisedAt: localIso(e.raisedAt),
      resolvedBy: e.resolvedBy ?? '', resolvedAt: e.resolvedAt ? localIso(e.resolvedAt) : '', resolution: e.resolution ?? '',
    })),
    dispatches: (t.dispatches ?? []).map((d) => ({ ref: d.ref, name: d.name ?? '', qty: d.qty, at: localIso(d.at), by: d.by ?? '' })),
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

  /** GET /next-id: the trace id the next record will get. */
  nextId(): Observable<string> {
    return this.http.get<{ traceId: string }>(`${this.base}/next-id`).pipe(map((r) => r.traceId));
  }

  /** GET /export: the trace register as CSV (newest first). */
  exportCsv(): Observable<Blob> {
    const params = new HttpParams().set('sortBy', 'createdAt').set('sortDir', 'desc');
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  /** PUT /{id} (only the fields sent change). */
  update(uid: string, body: TraceUpdate): Observable<unknown> {
    return this.http.put(`${this.base}/${encodeURIComponent(uid)}`, body);
  }

  /** DELETE /{id} (409 when another trace uses it as an input). */
  remove(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}`);
  }

  /** POST /{id}/exceptions/{sequence}/resolve */
  resolveException(uid: string, sequence: number, resolution: string): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/exceptions/${sequence}/resolve`, { resolution });
  }

  /** POST /{id}/quality-checks (the same name again replaces its result). */
  addQualityCheck(uid: string, body: { name: string; result: QualityCheck['result']; remarks?: string | null }): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/quality-checks`, body);
  }

  /** Uploads the file to the Media service, then POST /{id}/documents with its URL. */
  addDocument(uid: string, file: File): Observable<unknown> {
    const form = new FormData();
    form.append('file', file);
    form.append('category', 'wip-trace-documents');
    return this.http.post<{ url: string }>(`${environment.mediaApiUrl}api/media/upload`, form).pipe(
      switchMap((saved) =>
        this.http.post(`${this.base}/${encodeURIComponent(uid)}/documents`, { name: file.name, fileName: file.name, url: saved.url, type: file.type || null, size: file.size }),
      ),
    );
  }

  /** DELETE /{id}/documents/{documentId} */
  deleteDocument(uid: string, documentId: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}/documents/${encodeURIComponent(documentId)}`);
  }

  /** POST /{id}/dispatches (qty defaults to the trace quantity; 409 when more than is left). */
  addDispatch(uid: string, body: { ref: string; name?: string | null; qty?: number | null }): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/dispatches`, body);
  }

  /** GET /api/traceability/completeness */
  completeness(): Observable<TraceCompleteness> {
    return this.http.get<TraceCompleteness>(`${environment.wipApiUrl}api/traceability/completeness`);
  }

  /** POST /api/traceability/split: one WIP item into two or more children. */
  split(body: SplitBody): Observable<unknown> {
    return this.http.post(`${environment.wipApiUrl}api/traceability/split`, body);
  }

  /** POST /api/traceability/merge: two or more WIP items of the same item code into one. */
  merge(body: MergeBody): Observable<unknown> {
    return this.http.post(`${environment.wipApiUrl}api/traceability/merge`, body);
  }
}
