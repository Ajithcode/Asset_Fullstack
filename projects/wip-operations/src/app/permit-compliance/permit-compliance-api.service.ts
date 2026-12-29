import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { Permit, PermitStatus } from './permit.model';

/**
 * Permit / Compliance API of the WIP service (port 5440): /api/permit-masters.
 * Maps PermitResponse rows onto the screen's Permit shape.
 */

interface PermitCheckDto { sequence: number; item: string; isDone: boolean; doneBy: string | null; doneAt: string | null }
interface PermitApprovalDto { step: string; by: string | null; at: string | null; done: boolean }
interface PermitDocumentDto { id: string; name: string; size: string | null }
interface PermitAssetDto { assetId: string | null; code: string | null; name: string | null }
interface PermitHistoryDto { action: string; status: string | null; by: string | null; at: string; notes: string | null }

/** PermitResponse (camelCase) */
interface PermitDto {
  id: string;
  permitNo: string;
  permitTitle: string | null;
  permitType: string | null;
  complianceCategory: string | null;
  jobId: string | null;
  jobOrderNo: string | null;
  jobName: string | null;
  locationId: string | null;
  locationName: string | null;
  validFrom: string | null;
  validTo: string | null;
  isExpiring: boolean;
  permitOwnerId: string | null;
  permitOwnerName: string | null;
  description: string | null;
  checklist: PermitCheckDto[] | null;
  compliancePercent: number;
  status: string;
  allowedActions: string[] | null;
  history: PermitHistoryDto[] | null;
  assets: PermitAssetDto[] | null;
  approvals: PermitApprovalDto[] | null;
  documents: PermitDocumentDto[] | null;
  maxWorkDuration: string | null;
  areaZone: string | null;
  specialConditions: string[] | null;
}

/** GET /api/permit-masters/summary */
export interface PermitSummary {
  total: number;
  active: number;
  expiring: number;
  expired: number;
  pending: number;
  inProgress: number;
  closed: number;
  compliance: number | null;
}

export interface PermitOption { id: string; name: string }
export interface PermitJobOption { id: string; jobOrderNo: string; label: string }

/** GET /api/permit-masters/filter-options */
export interface PermitOptions {
  permitTypes: string[];
  categories: string[];
  defaultCategories: Record<string, string>;
  locations: PermitOption[];
  locationNames: string[];
  owners: PermitOption[];
  jobOrders: PermitJobOption[];
  statusFilters: string[];
}

/** Body of POST / PUT /api/permit-masters */
export interface SavePermitBody {
  permitTitle: string;
  permitType: string;
  complianceCategory: string;
  relatedJob?: string | null;
  locationId?: string | null;
  locationName?: string | null;
  validFrom: string | null;
  validTo: string | null;
  permitOwnerId?: string | null;
  permitOwnerName?: string | null;
  description?: string | null;
  maxWorkDuration?: string | null;
  areaZone?: string | null;
  specialConditions?: string[];
}

/** GET /api/wip-permits/summary */
export interface WipPermitSummary {
  total: number;
  active: number;
  expiring: number;
  expired: number;
  suspended: number;
  closed: number;
  runningJobsNeedingPermits: number;
  runningJobsCompliant: number;
  compliancePercent: number | null;
  asOf: string;
}

/** Row of GET /api/wip-permits/expiring */
export interface ExpiringPermit {
  id: string;
  permitId: string;
  permitTitle: string | null;
  permitType: string | null;
  jobId: string | null;
  validTo: string | null;
  expired: boolean;
  problem: string | null;
}

export interface PermitCheckLine { requirement: string; satisfied: boolean; permitId: string | null; detail: string }

/** GET /api/wip-permits/jobs/{id}/check */
export interface JobPermitCheck {
  jobOrderNo: string;
  canStart: boolean;
  summary: string;
  lines: PermitCheckLine[];
  stages: { stageNo: number; stageName: string; passed: boolean; summary: string; lines: PermitCheckLine[] }[];
}

/** GET /api/permit-masters/default-checklist */
export interface PermitDefaults { permitType: string; category: string; checklist: string[] }

/** Filters of GET /api/permit-masters/export */
export interface PermitExportFilter { search?: string; permitType?: string; category?: string; location?: string; status?: string }

/** Local "yyyy-MM-ddTHH:mm" from the form as an ISO timestamp for the API. */
export function toApiDate(local: string): string | null {
  if (!local) return null;
  const d = new Date(local);
  return Number.isNaN(d.getTime()) ? null : d.toISOString();
}

function toPermit(d: PermitDto): Permit {
  const status = (d.isExpiring ? 'Expiring Soon' : d.status) as PermitStatus;
  return {
    uid: d.id,
    id: d.permitNo,
    title: d.permitTitle ?? '',
    type: d.permitType ?? '',
    category: d.complianceCategory ?? '',
    job: d.jobOrderNo ?? '',
    jobId: d.jobId ?? undefined,
    jobTitle: d.jobName ?? '',
    location: d.locationName ?? '',
    validFrom: localIso(d.validFrom),
    validTo: localIso(d.validTo),
    status,
    owner: d.permitOwnerName ?? '',
    description: d.description ?? '',
    maxDuration: d.maxWorkDuration ?? '',
    area: d.areaZone ?? '',
    conditions: d.specialConditions ?? [],
    checklist: (d.checklist ?? []).map((c) => ({ seq: c.sequence, item: c.item, done: c.isDone })),
    approvals: (d.approvals ?? []).map((a) => ({ step: a.step, by: a.by ?? '', at: localIso(a.at), done: a.done })),
    assets: (d.assets ?? []).map((a) => ({ code: a.code ?? a.assetId ?? '', name: a.name ?? '' })),
    docs: (d.documents ?? []).map((x) => ({ id: x.id, name: x.name, size: x.size ?? '' })),
    activity: [...(d.history ?? [])]
      .sort((a, b) => b.at.localeCompare(a.at))
      .map((h) => ({ at: localIso(h.at), by: h.by ?? '', text: [h.action, h.notes].filter(Boolean).join(' – ') })),
    compliance: d.compliancePercent ?? 0,
    allowed: d.allowedActions ?? [],
  };
}

@Injectable({ providedIn: 'root' })
export class PermitComplianceApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/permit-masters`;

  list(): Observable<Permit[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'validFrom').set('sortDir', 'desc');
    return this.http.get<{ items: PermitDto[] }>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toPermit)));
  }

  summary(): Observable<PermitSummary> {
    return this.http.get<PermitSummary>(`${this.base}/summary`);
  }

  options(): Observable<PermitOptions> {
    return this.http.get<Partial<PermitOptions> & { owners?: { id: string; name: string }[]; locations?: { id: string; name: string }[] }>(`${this.base}/filter-options`).pipe(
      map((o) => ({
        permitTypes: o.permitTypes ?? [],
        categories: o.categories ?? [],
        defaultCategories: o.defaultCategories ?? {},
        locations: (o.locations ?? []).map((l) => ({ id: l.id, name: l.name })),
        locationNames: o.locationNames ?? [],
        owners: (o.owners ?? []).map((p) => ({ id: p.id, name: p.name })),
        jobOrders: (o.jobOrders ?? []).map((j) => ({ id: j.id, jobOrderNo: j.jobOrderNo, label: j.label })),
        statusFilters: o.statusFilters ?? [],
      })),
    );
  }

  create(body: SavePermitBody): Observable<Permit> {
    return this.http.post<PermitDto>(this.base, body).pipe(map(toPermit));
  }

  update(uid: string, body: SavePermitBody): Observable<Permit> {
    return this.http.put<PermitDto>(`${this.base}/${encodeURIComponent(uid)}`, body).pipe(map(toPermit));
  }

  /** Tick / untick checklist items. */
  checklist(uid: string, checks: { sequence?: number; item: string; isDone: boolean }[]): Observable<Permit> {
    return this.http.patch<PermitDto>(`${this.base}/${encodeURIComponent(uid)}/checklist`, { checks }).pipe(map(toPermit));
  }

  /** Active / Suspended / Closed / Cancelled (the API picks activate, resume, suspend, close or cancel). */
  setStatus(uid: string, status: string, remarks?: string): Observable<Permit> {
    return this.http.patch<PermitDto>(`${this.base}/${encodeURIComponent(uid)}/status`, { status, remarks: remarks ?? null }).pipe(map(toPermit));
  }

  /** HSE review or operations approval step. */
  approval(uid: string, step: 'review' | 'approve'): Observable<Permit> {
    return this.http.post<PermitDto>(`${this.base}/${encodeURIComponent(uid)}/${step}`, {}).pipe(map(toPermit));
  }

  addDocument(uid: string, name: string, size: string): Observable<Permit> {
    return this.http.post<PermitDto>(`${this.base}/${encodeURIComponent(uid)}/documents`, { name, url: null, size }).pipe(map(toPermit));
  }

  removeDocument(uid: string, docId: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}/documents/${encodeURIComponent(docId)}`);
  }

  duplicate(uid: string): Observable<Permit> {
    return this.http.post<PermitDto>(`${this.base}/${encodeURIComponent(uid)}/duplicate`, {}).pipe(map(toPermit));
  }

  remove(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}`);
  }

  /** GET /next-no: the permit no. the next permit will get. */
  nextNo(): Observable<string> {
    return this.http.get<{ permitNo: string }>(`${this.base}/next-no`).pipe(map((r) => r.permitNo));
  }

  /** GET /default-checklist: the checks (and category) a new permit of this type starts with. */
  defaultChecklist(permitType: string): Observable<PermitDefaults> {
    return this.http.get<PermitDefaults>(`${this.base}/default-checklist`, { params: new HttpParams().set('permitType', permitType) });
  }

  /** GET /export: the permits matching the filters as CSV. */
  exportCsv(f: PermitExportFilter): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  /** GET /asset/{assetId}: permits that cover the asset (by asset id or code). */
  byAsset(assetId: string): Observable<Permit[]> {
    return this.http.get<PermitDto[]>(`${this.base}/asset/${encodeURIComponent(assetId)}`).pipe(map((r) => (r ?? []).map(toPermit)));
  }

  /** POST /{id}/suspend */
  suspend(uid: string, remarks?: string): Observable<Permit> {
    return this.http.post<PermitDto>(`${this.base}/${encodeURIComponent(uid)}/suspend`, { remarks: remarks ?? null }).pipe(map(toPermit));
  }

  // ===== Permit control (/api/wip-permits) =====

  private readonly control = `${environment.wipApiUrl}api/wip-permits`;

  /** GET /api/wip-permits/summary (expiring = within 30 days). */
  controlSummary(): Observable<WipPermitSummary> {
    return this.http.get<WipPermitSummary>(`${this.control}/summary`);
  }

  /** GET /api/wip-permits/expiring: permits ending within 30 days (or already ended), soonest first. */
  expiring(): Observable<ExpiringPermit[]> {
    return this.http.get<ExpiringPermit[]>(`${this.control}/expiring`);
  }

  /** GET /api/wip-permits/jobs/{id}/check: can the job start with its permits, per job and per stage. */
  jobCheck(jobId: string): Observable<JobPermitCheck> {
    return this.http.get<JobPermitCheck>(`${this.control}/jobs/${encodeURIComponent(jobId)}/check`);
  }
}
