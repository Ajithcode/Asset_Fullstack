import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { ConsumptionRecord, ConsumptionStatus, IssueType } from './material.model';

/** Material Consumption API of the WIP service (port 5440): /api/material-consumptions. */

export interface LineDto {
  materialId: string | null;
  materialCode: string | null;
  materialName: string | null;
  quantity: number | null;
  uom: string | null;
  unitCost: number | null;
  batchNo: string | null;
  plannedQuantity: number | null;
  remarks: string | null;
  inventoryAfter: number | null;
}

/** MaterialConsumptionResponse (camelCase JSON) */
interface ConsumptionDto {
  id: string;
  consumptionRef: string | null;
  jobOrderId: string | null;
  jobOrderNo: string | null;
  jobOrderName: string | null;
  processName: string | null;
  stageName: string | null;
  locationName: string | null;
  assetId: string | null;
  assetName: string | null;
  consumedByName: string | null;
  issueType: string;
  consumedOn: string | null;
  remarks: string | null;
  lines: LineDto[] | null;
  status: string | null;
  workflow: { step: string; done: boolean; at: string | null; by: string | null }[] | null;
  productName: string | null;
  plannedOutputQty: number | null;
  plannedOutputUom: string | null;
  plannedCost: number | null;
}

export interface ConsumptionJob {
  id: string;
  jobOrderNo: string;
  jobName: string | null;
  locationName: string | null;
}

/** GET /filter-options */
export interface ConsumptionOptions {
  jobOrders: ConsumptionJob[];
  processes: string[];
  locations: string[];
  consumers: string[];
  issueTypes: string[];
}

export interface ConsumptionSummary {
  consumptions: number;
  posted: number;
  pending: number;
  rejected: number;
  postedCost: number;
}

/** Record Consumption dialog values. */
export interface ConsumptionInput {
  jobOrderId: string;
  process: string;
  stage: string;
  location: string;
  by: string;
  issueType: IssueType;
  material: string;
  uom: string;
  qty: number;
  unitCost: number;
  remarks: string;
}

const pad = (n: number) => String(n).padStart(2, '0');
/** UTC ISO from the API → local yyyy-MM-ddTHH:mm as the screen keeps it. */
export function toLocalStamp(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '';
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

const STEPS = ['Requested', 'Approved', 'Issued', 'Posted'];

function toRecord(d: ConsumptionDto): ConsumptionRecord {
  const flow = d.workflow ?? [];
  const at = (step: string) => {
    const s = flow.find((w) => w.step === step);
    return s?.done ? toLocalStamp(s.at) || toLocalStamp(d.consumedOn) : '';
  };
  const status = (['Posted', 'Pending', 'Rejected'].includes(d.status ?? '') ? d.status : 'Pending') as ConsumptionStatus;
  return {
    id: d.id,
    jobId: d.jobOrderId ?? undefined,
    assetId: d.assetId ?? undefined,
    ref: d.consumptionRef ?? d.id,
    jobCode: d.jobOrderNo ?? '',
    jobName: d.jobOrderName ?? '',
    process: d.processName ?? '–',
    stage: d.stageName ?? '–',
    linkedAsset: d.assetName ?? d.assetId ?? '',
    location: d.locationName ?? '',
    consumedAt: toLocalStamp(d.consumedOn),
    consumedBy: d.consumedByName ?? '',
    issueType: d.issueType as IssueType,
    remarks: d.remarks ?? '',
    status,
    product: d.productName ?? '',
    plannedQty: d.plannedOutputQty != null ? `${d.plannedOutputQty} ${d.plannedOutputUom ?? ''}`.trim() : '–',
    plannedCost: d.plannedCost ?? 0,
    lines: (d.lines ?? []).map((l) => ({
      code: l.materialCode ?? l.materialId ?? '–',
      description: l.materialName ?? '',
      uom: l.uom ?? '',
      plannedQty: l.plannedQuantity ?? l.quantity ?? 0,
      consumedQty: l.quantity ?? 0,
      unitCost: l.unitCost ?? 0,
      batch: l.batchNo ?? '–',
      inventoryAfter: l.inventoryAfter ?? 0,
      remarks: l.remarks ?? '',
    })),
    workflow: STEPS.map(at) as [string, string, string, string],
  };
}

@Injectable({ providedIn: 'root' })
export class MaterialConsumptionApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/material-consumptions`;

  /** All records, newest first (the API's page limit is 200). */
  list(): Observable<ConsumptionRecord[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'consumptionRef').set('sortDir', 'desc');
    return this.http.get<{ items: ConsumptionDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(toRecord)));
  }

  summary(): Observable<ConsumptionSummary> {
    return this.http.get<ConsumptionSummary>(`${this.url}/summary`);
  }

  options(): Observable<ConsumptionOptions> {
    return this.http.get<Partial<ConsumptionOptions>>(`${this.url}/filter-options`).pipe(
      map((o) => ({
        jobOrders: o.jobOrders ?? [],
        processes: o.processes ?? [],
        locations: o.locations ?? [],
        consumers: o.consumers ?? [],
        issueTypes: o.issueTypes ?? [],
      })),
    );
  }

  /** Record Consumption: created Pending with the next MC- reference. */
  create(f: ConsumptionInput): Observable<ConsumptionRecord> {
    return this.http
      .post<ConsumptionDto>(this.url, {
        jobOrderId: f.jobOrderId,
        processName: f.process || null,
        stageName: f.stage.trim() || null,
        locationName: f.location || null,
        consumedByName: f.by,
        issueType: f.issueType,
        materialName: f.material.trim(),
        quantity: Number(f.qty),
        uom: f.uom || null,
        unitCost: Number(f.unitCost) || 0,
        remarks: f.remarks.trim() || null,
      })
      .pipe(map(toRecord));
  }

  /** Header edit (Issue Type, Remarks); lines are left as they are. */
  updateHeader(r: ConsumptionRecord): Observable<ConsumptionRecord> {
    return this.http.put<ConsumptionDto>(`${this.url}/${encodeURIComponent(r.id!)}`, { issueType: r.issueType, remarks: r.remarks ?? '' }).pipe(map(toRecord));
  }

  duplicate(r: ConsumptionRecord): Observable<ConsumptionRecord> {
    return this.http.post<ConsumptionDto>(`${this.url}/${encodeURIComponent(r.id!)}/duplicate`, {}).pipe(map(toRecord));
  }

  post(r: ConsumptionRecord): Observable<ConsumptionRecord> {
    return this.http.post<ConsumptionDto>(`${this.url}/${encodeURIComponent(r.id!)}/post`, {}).pipe(map(toRecord));
  }

  reject(r: ConsumptionRecord, reason: string): Observable<ConsumptionRecord> {
    return this.http.post<ConsumptionDto>(`${this.url}/${encodeURIComponent(r.id!)}/reject`, { reason }).pipe(map(toRecord));
  }

  /** Rejected → Pending. */
  reopen(r: ConsumptionRecord, reason: string): Observable<ConsumptionRecord> {
    return this.http.post<ConsumptionDto>(`${this.url}/${encodeURIComponent(r.id!)}/reopen`, { reason }).pipe(map(toRecord));
  }

  /** Reverse a posted record in full (all lines, full quantity). */
  reverse(r: ConsumptionRecord, reason: string): Observable<unknown> {
    return this.http.post(`${this.url}/${encodeURIComponent(r.id!)}/reverse`, { reason });
  }

  remove(r: ConsumptionRecord): Observable<unknown> {
    return this.http.delete(`${this.url}/${encodeURIComponent(r.id!)}`);
  }

  /** GET /next-ref: the reference the next record will get. */
  nextRef(): Observable<string> {
    return this.http.get<{ consumptionRef: string }>(`${this.url}/next-ref`).pipe(map((r) => r.consumptionRef));
  }

  /** GET /export: server CSV with the given filters. */
  exportCsv(f: ConsumptionExportFilter): Observable<Blob> {
    let params = new HttpParams().set('sortBy', 'consumptionRef').set('sortDir', 'desc');
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  /** GET /asset/{assetId}: every consumption against one asset. */
  byAsset(assetId: string): Observable<ConsumptionRecord[]> {
    return this.http.get<ConsumptionDto[]>(`${this.url}/asset/${encodeURIComponent(assetId)}`).pipe(map((r) => (r ?? []).map(toRecord)));
  }

  /** GET /{id}/history: audit trail, oldest first. */
  history(r: ConsumptionRecord): Observable<ConsumptionHistoryEntry[]> {
    return this.http.get<{ history: ConsumptionHistoryEntry[] | null }>(`${this.url}/${encodeURIComponent(r.id!)}/history`).pipe(map((h) => h.history ?? []));
  }
}

/** GET /api/material-consumptions/export query. */
export interface ConsumptionExportFilter {
  search?: string;
  jobOrderId?: string;
  process?: string;
  location?: string;
  from?: string;
  to?: string;
  status?: string;
}

export interface ConsumptionHistoryEntry {
  at: string | null;
  by: string | null;
  action: string | null;
  remarks: string | null;
}

/** MaterialConsumption entity as /api/wip-materials returns it (job-level actual use). */
export interface JobMaterialLine {
  id: string;
  consumptionRef: string | null;
  stageNo: number | null;
  stageName: string | null;
  lines: LineDto[] | null;
  totalQuantity: number;
  totalCost: number;
  quantityReturned: number | null;
  quantityScrap: number | null;
  stockDeductedAtIssue: boolean;
  inventoryPostingStatus: string | null;
  inventoryTransactionId: string | null;
  inventoryPostingMessage: string | null;
  consumedOn: string | null;
  createdAt?: string | null;
}

/** GET /api/wip-materials/jobs/{id}/reconciliation */
export interface MaterialReconciliation {
  jobOrderNo: string | null;
  inventoryConnected: boolean;
  totalCost: number;
  lines: {
    itemCode: string;
    itemName: string | null;
    unit: string | null;
    planned: number;
    consumed: number;
    returned: number;
    scrap: number;
    variance: number;
    variancePercent: number | null;
    cost: number;
    pendingPostings: number;
    batches: string[];
    isSubstitute: boolean;
  }[];
}

/** POST /api/wip-materials/jobs/{id}/reserve */
export interface MaterialReservation {
  inventoryConnected: boolean;
  lines: { materialCode: string | null; materialName: string | null; quantity: number; status: string | null; transactionId: string | null; message: string | null }[];
}

/** ConsumeMaterialCommand */
export interface ConsumeMaterialInput {
  itemCode: string | null;
  itemName: string | null;
  materialId: string | null;
  quantity: number;
  unit: string | null;
  stageNo: number | null;
  warehouseId: string | null;
  binId: string | null;
  batchNo: string | null;
  serialNo: string | null;
  unitCost: number | null;
  returnedQuantity: number | null;
  scrapQuantity: number | null;
  stockDeductedAtIssue: boolean;
  substitutionFor: string | null;
  substitutionReason: string | null;
  wipItemId: string | null;
  remarks: string | null;
}

/** Job-level material use: /api/wip-materials (WIP service). */
@Injectable({ providedIn: 'root' })
export class WipMaterialsApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/wip-materials`;

  /** GET /jobs/{id}/lines: actual-use records of a job, newest first. */
  lines(jobId: string): Observable<JobMaterialLine[]> {
    return this.http.get<JobMaterialLine[]>(`${this.url}/jobs/${encodeURIComponent(jobId)}/lines`).pipe(map((r) => r ?? []));
  }

  /** GET /jobs/{id}/reconciliation: planned vs consumed per material. */
  reconciliation(jobId: string): Observable<MaterialReconciliation> {
    return this.http.get<MaterialReconciliation>(`${this.url}/jobs/${encodeURIComponent(jobId)}/reconciliation`);
  }

  /** POST /jobs/{id}/reserve: reserve the job's BOM stock in Inventory. */
  reserve(jobId: string): Observable<MaterialReservation> {
    return this.http.post<MaterialReservation>(`${this.url}/jobs/${encodeURIComponent(jobId)}/reserve`, {});
  }

  /** POST /jobs/{id}/consume */
  consume(jobId: string, cmd: ConsumeMaterialInput): Observable<JobMaterialLine> {
    return this.http.post<JobMaterialLine>(`${this.url}/jobs/${encodeURIComponent(jobId)}/consume`, cmd);
  }

  /** PATCH /{lineId}/posting: Inventory posting status (Pending / Posted / Rejected / Reversed). */
  setPosting(lineId: string, status: string, message: string | null): Observable<JobMaterialLine> {
    return this.http.patch<JobMaterialLine>(`${this.url}/${encodeURIComponent(lineId)}/posting`, { status, message, transactionId: null });
  }
}
