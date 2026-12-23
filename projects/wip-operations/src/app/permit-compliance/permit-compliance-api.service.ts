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
}
