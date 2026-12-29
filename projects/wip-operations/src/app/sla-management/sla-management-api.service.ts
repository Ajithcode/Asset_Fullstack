import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { ApplicableFor, SlaPriority, SlaRecord, SlaRule, SlaStatus, SlaType } from './sla.model';

/**
 * SLA Management API of the WIP service (port 5440): /api/sla-masters. Maps SlaResponse rows onto SlaRecord.
 */

/** SlaResponse (camelCase) */
interface SlaDto {
  id: string;
  slaCode: string;
  slaName: string;
  slaType: string | null;
  applicableTo: string | null;
  owner: string | null;
  department: string | null;
  priority: string | null;
  responseTimeMinutes: number | null;
  resolutionTimeMinutes: number | null;
  expiresOn: string | null;
  description: string | null;
  complianceMtd: number | null;
  measuredMtd: number;
  breachedMtd: number;
  status: string;
  assetTypes: string[] | null;
  departments: string[] | null;
  locations: string[] | null;
  serviceCategory: string | null;
  applicableFor: string[] | null;
  rules: { stage: string; targetMinutes: number; measureFrom: string | null; businessHours: string | null }[] | null;
  escalations: { level: number; afterMinutes: number; escalateTo: string | null; email: boolean; push: boolean }[] | null;
  history: { at: string; by: string | null; action: string }[] | null;
  totalTickets: number;
  avgResponseMinutes: number | null;
  avgResolutionMinutes: number | null;
}

/** GET /api/sla-masters/summary */
export interface SlaSummary {
  totalSlas: number;
  active: number;
  inactive: number;
  expired: number;
  expiring: number;
  breached: number;
  overallCompliance: number | null;
  measured: number;
  breachedSlas: number;
}

/** GET /api/sla-masters/filter-options (the lists the screen uses) */
export interface SlaOptions {
  slaTypes: string[];
  applicableTo: string[];
  departments: string[];
  assetTypes: string[];
  locations: string[];
  serviceCategories: string[];
  applicableFor: string[];
  measureFrom: string[];
  businessHours: string[];
  escalateTo: string[];
}

/** An SLA with its API id and change history */
export type ApiSla = SlaRecord & { uid?: string; history?: { at: string; by: string; action: string }[] };

const pad = (n: number) => String(n).padStart(2, '0');
const localDay = (iso: string | null): string => {
  if (!iso) return '';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? '' : `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
};

function toSla(d: SlaDto): ApiSla {
  return {
    uid: d.id,
    code: d.slaCode,
    name: d.slaName,
    type: (d.slaType ?? 'Maintenance') as SlaType,
    category: d.serviceCategory ?? '',
    applicableTo: d.applicableTo ?? '',
    priority: (d.priority ?? 'Medium') as SlaPriority,
    responseMin: d.responseTimeMinutes ?? 0,
    resolutionMin: d.resolutionTimeMinutes ?? 0,
    compliance: d.complianceMtd ?? 0,
    status: d.status as SlaStatus,
    owner: d.owner ?? d.department ?? '',
    description: d.description ?? '',
    validUntil: localDay(d.expiresOn),
    rules: (d.rules ?? []).map((r) => ({ stage: r.stage as SlaRule['stage'], targetMin: r.targetMinutes, measureFrom: r.measureFrom ?? '', businessHours: r.businessHours ?? '' })),
    assetTypes: d.assetTypes ?? [],
    locations: d.locations ?? [],
    departments: d.departments ?? [],
    applicableFor: (d.applicableFor ?? []) as ApplicableFor[],
    escalations: (d.escalations ?? []).map((e) => ({ level: e.level, afterMin: e.afterMinutes, escalateTo: e.escalateTo ?? '', email: e.email, push: e.push })),
    totalTickets: d.totalTickets || d.measuredMtd || 0,
    breached: d.breachedMtd ?? 0,
    avgResponseMin: Math.round(d.avgResponseMinutes ?? 0),
    avgResolutionMin: Math.round(d.avgResolutionMinutes ?? 0),
    history: (d.history ?? []).map((h) => ({ at: h.at, by: h.by ?? '', action: h.action })),
  };
}

/** Request body (SaveSlaRequest) from a screen record. */
function toBody(s: SlaRecord): Record<string, unknown> {
  return {
    slaName: s.name.trim(),
    slaType: s.type,
    applicableTo: s.applicableTo || null,
    priority: s.priority,
    responseMinutes: Number(s.responseMin) || null,
    resolutionMinutes: Number(s.resolutionMin) || null,
    owner: s.owner || null,
    serviceCategory: s.category || null,
    description: s.description || null,
    expiresOn: s.validUntil ? new Date(`${s.validUntil}T00:00:00`).toISOString() : null,
    clearExpiry: !s.validUntil,
    assetTypes: s.assetTypes,
    departments: s.departments,
    locations: s.locations,
    applicableFor: s.applicableFor,
    rules: s.rules.map((r) => ({ stage: r.stage, targetMinutes: Number(r.targetMin) || 0, measureFrom: r.measureFrom || null, businessHours: r.businessHours || null })),
    escalations: s.escalations.map((e) => ({ level: e.level, afterMinutes: Number(e.afterMin) || 0, escalateTo: e.escalateTo || null, email: e.email, push: e.push })),
  };
}

@Injectable({ providedIn: 'root' })
export class SlaManagementApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/sla-masters`;

  list(): Observable<ApiSla[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200);
    return this.http.get<{ items: SlaDto[] }>(this.base, { params }).pipe(map((r) => (r.items ?? []).map(toSla)));
  }

  summary(): Observable<SlaSummary> {
    return this.http.get<SlaSummary>(`${this.base}/summary`);
  }

  options(): Observable<SlaOptions> {
    return this.http.get<Partial<SlaOptions>>(`${this.base}/filter-options`).pipe(
      map((o) => ({
        slaTypes: o.slaTypes ?? [],
        applicableTo: o.applicableTo ?? [],
        departments: o.departments ?? [],
        assetTypes: o.assetTypes ?? [],
        locations: o.locations ?? [],
        serviceCategories: o.serviceCategories ?? [],
        applicableFor: o.applicableFor ?? [],
        measureFrom: o.measureFrom ?? [],
        businessHours: o.businessHours ?? [],
        escalateTo: o.escalateTo ?? [],
      })),
    );
  }

  create(s: SlaRecord): Observable<ApiSla> {
    return this.http.post<SlaDto>(this.base, toBody(s)).pipe(map(toSla));
  }

  update(uid: string, s: SlaRecord): Observable<ApiSla> {
    return this.http.put<SlaDto>(`${this.base}/${encodeURIComponent(uid)}`, toBody(s)).pipe(map(toSla));
  }

  setStatus(uid: string, status: 'Active' | 'Inactive'): Observable<ApiSla> {
    return this.http.patch<SlaDto>(`${this.base}/${encodeURIComponent(uid)}/status`, { status }).pipe(map(toSla));
  }

  duplicate(uid: string, name: string): Observable<ApiSla> {
    return this.http.post<SlaDto>(`${this.base}/${encodeURIComponent(uid)}/duplicate`, { slaName: name }).pipe(map(toSla));
  }

  /** GET /{id}/history (the list leaves history out). */
  history(uid: string): Observable<{ at: string; by: string; action: string }[]> {
    return this.http
      .get<{ history: { at: string; by: string | null; action: string }[] | null }>(`${this.base}/${encodeURIComponent(uid)}/history`)
      .pipe(map((r) => (r.history ?? []).map((h) => ({ at: h.at, by: h.by ?? '', action: h.action }))));
  }

  remove(uid: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(uid)}`);
  }

  /** Server CSV of the SLAs matching the filters (GET /export). */
  exportCsv(f: { search: string; slaType: string; assetType: string; department: string; status: string }): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  // ----- SLA engine (/api/wip-sla): running SLA clocks applied to jobs, stages, queues …

  private readonly engine = `${environment.wipApiUrl}api/wip-sla`;

  instanceTypes(): Observable<string[]> {
    return this.http.get<string[]>(`${this.engine}/types`);
  }

  instances(f: { type: string; state: string; openOnly: boolean; page: number; pageSize: number }): Observable<SlaInstancePage> {
    let params = new HttpParams().set('openOnly', f.openOnly).set('page', f.page).set('pageSize', f.pageSize);
    if (f.type) params = params.set('type', f.type);
    if (f.state) params = params.set('state', f.state);
    return this.http.get<SlaInstancePage>(`${this.engine}/instances`, { params });
  }

  instanceSummary(): Observable<SlaEngineSummary> {
    return this.http.get<SlaEngineSummary>(`${this.engine}/summary`);
  }

  /** Re-evaluates every running clock now; returns how many changed. */
  evaluate(): Observable<{ updated: number }> {
    return this.http.post<{ updated: number }>(`${this.engine}/evaluate`, {});
  }

  exclude(id: string, reason: string): Observable<SlaInstance> {
    return this.http.post<SlaInstance>(`${this.engine}/instances/${encodeURIComponent(id)}/exclude`, { reason });
  }
}

/** SlaInstance entity (GET /api/wip-sla/instances). */
export interface SlaInstance {
  id: string;
  slaMasterId: string | null;
  slaName: string | null;
  slaType: string;
  jobOrderId: string | null;
  jobOrderNo: string | null;
  stageNo: number | null;
  subjectRef: string | null;
  targetMinutes: number;
  warningThresholdPercent: number;
  startedAt: string;
  stoppedAt: string | null;
  elapsedMinutes: number;
  remainingMinutes: number;
  breachMinutes: number;
  /** Running, Warning, Breached, Met, MissedClosed, Excluded. */
  slaState: string;
  exclusionReason: string | null;
}

export interface SlaInstancePage {
  items: SlaInstance[];
  totalCount: number;
  page: number;
  pageSize: number;
}

/** GET /api/wip-sla/summary */
export interface SlaEngineSummary {
  definitions: number;
  definitionsExpiringIn30Days: number;
  instances: number;
  running: number;
  warningNow: number;
  breachedNow: number;
  met: number;
  missed: number;
  excluded: number;
  overallCompliance: number | null;
  byType: { type: string; running: number; breachedNow: number; closed: number; compliance: number | null; averageBreachMinutes: number }[];
}
