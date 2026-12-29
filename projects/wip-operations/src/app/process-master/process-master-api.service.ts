import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { ProcessRecord, ProcessStatus } from './process.model';

/**
 * Process Master API of the WIP service (port 5440): /api/process-masters.
 * Durations go out and come back in hours; the API stores minutes.
 */

/** ProcessMasterResponse (camelCase JSON) */
interface ProcessMasterDto {
  id: string;
  processCode: string;
  processName: string;
  category: string;
  operationType: string;
  linkedAssetType: string;
  estimatedDurationHours: number;
  slaTargetHours: number;
  stageCount: number;
  version: string;
  description: string | null;
  status: string | null;
  priority: string;
  recurrence: string;
  isStageBased: boolean;
  enforceTaskCompletion: boolean;
  autoCreateJobOrder: boolean;
  requireMaterialIssue: boolean;
  captureOutput: boolean;
  requireQc: boolean;
  applicability: string[];
  applicabilityOther: string | null;
  tags: string[];
  totalTasks: number | null;
  approvalLevels: number | null;
}

/** Body of POST /api/process-masters and PUT /api/process-masters/{id} (SaveProcessMasterRequest) */
interface SaveProcessMasterRequest {
  processCode: string | null;
  processName: string;
  category: string;
  operationType: string;
  linkedAssetType: string;
  estimatedDurationHours: number;
  slaTargetHours: number;
  version: string | null;
  description: string | null;
  status: string;
  priority: string;
  recurrence: string;
  isStageBased: boolean;
  enforceTaskCompletion: boolean;
  autoCreateJobOrder: boolean;
  requireMaterialIssue: boolean;
  captureOutput: boolean;
  requireQc: boolean;
  applicability: string[];
  tags: string[];
}

/** GET /api/process-masters/summary */
export interface ProcessSummary {
  total: number;
  active: number;
  draft: number;
  inactive: number;
}

/** GET /api/process-masters/filter-options */
export interface ProcessFilterOptions {
  categories: string[];
  operationTypes: string[];
  linkedAssetTypes: string[];
  statuses: string[];
  priorities: string[];
  recurrences: string[];
  applicability: string[];
}

/** Applicability keys the form shows as checkboxes. */
export const APPLICABILITY_KEYS = ['Manufacturing', 'Assembly', 'Testing', 'Packaging', 'Other'];

function toRecord(d: ProcessMasterDto): ProcessRecord {
  const applicability: Record<string, boolean> = {};
  for (const k of APPLICABILITY_KEYS) applicability[k] = (d.applicability ?? []).includes(k);
  return {
    id: d.id,
    code: d.processCode,
    name: d.processName,
    category: d.category,
    operationType: d.operationType,
    assetType: d.linkedAssetType,
    description: d.description ?? '',
    estHours: d.estimatedDurationHours ?? 0,
    slaHours: d.slaTargetHours ?? 0,
    version: d.version,
    status: (d.status ?? 'Draft') as ProcessStatus,
    priority: d.priority,
    recurrence: d.recurrence,
    stageBased: d.isStageBased,
    enforceTasks: d.enforceTaskCompletion,
    autoCreateJob: d.autoCreateJobOrder,
    requireMaterial: d.requireMaterialIssue,
    captureOutput: d.captureOutput,
    requireQc: d.requireQc,
    applicability,
    tags: d.tags ?? [],
    totalTasks: d.totalTasks ?? 0,
    approvalLevels: d.approvalLevels ?? 0,
    stageCount: d.stageCount ?? 0,
  };
}

function toRequest(p: ProcessRecord, isNew: boolean): SaveProcessMasterRequest {
  return {
    // A blank code on create gets the next PRC-NNN from the API.
    processCode: isNew ? null : p.code || null,
    processName: p.name.trim(),
    category: p.category,
    operationType: p.operationType,
    linkedAssetType: p.assetType,
    estimatedDurationHours: Number(p.estHours) || 0,
    slaTargetHours: Number(p.slaHours) || 0,
    version: p.version || null,
    description: p.description?.trim() || null,
    status: p.status,
    priority: p.priority,
    recurrence: p.recurrence,
    isStageBased: p.stageBased,
    enforceTaskCompletion: p.enforceTasks,
    autoCreateJobOrder: p.autoCreateJob,
    requireMaterialIssue: p.requireMaterial,
    captureOutput: p.captureOutput,
    requireQc: p.requireQc,
    applicability: Object.entries(p.applicability).filter(([, on]) => on).map(([k]) => k),
    tags: p.tags,
  };
}

@Injectable({ providedIn: 'root' })
export class ProcessMasterApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/process-masters`;

  list(): Observable<ProcessRecord[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'processCode');
    return this.http.get<{ items: ProcessMasterDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(toRecord)));
  }

  summary(): Observable<ProcessSummary> {
    return this.http.get<ProcessSummary>(`${this.url}/summary`);
  }

  filterOptions(): Observable<ProcessFilterOptions> {
    return this.http.get<ProcessFilterOptions>(`${this.url}/filter-options`);
  }

  /** One process with Total Tasks and Approval Levels worked out from its stages. */
  get(id: string): Observable<ProcessRecord> {
    return this.http.get<ProcessMasterDto>(`${this.url}/${encodeURIComponent(id)}`).pipe(map(toRecord));
  }

  create(p: ProcessRecord): Observable<ProcessRecord> {
    return this.http.post<ProcessMasterDto>(this.url, toRequest(p, true)).pipe(map(toRecord));
  }

  update(id: string, p: ProcessRecord): Observable<ProcessRecord> {
    return this.http.put<ProcessMasterDto>(`${this.url}/${encodeURIComponent(id)}`, toRequest(p, false)).pipe(map(toRecord));
  }

  setStatus(id: string, status: ProcessStatus): Observable<ProcessRecord> {
    return this.http.patch<ProcessMasterDto>(`${this.url}/${encodeURIComponent(id)}/status`, { status }).pipe(map(toRecord));
  }

  /** Copies a process (new code, "(Copy)" name) on the server. */
  duplicate(id: string): Observable<ProcessRecord> {
    return this.http.post<ProcessMasterDto>(`${this.url}/${encodeURIComponent(id)}/duplicate`, {}).pipe(map(toRecord));
  }

  delete(id: string): Observable<unknown> {
    return this.http.delete(`${this.url}/${encodeURIComponent(id)}`);
  }

  /** How the process's active stages would run (routes, rework, dependencies) and any routing errors; releases nothing. */
  routingCheck(id: string): Observable<RoutingCheck> {
    return this.http.get<RoutingCheck>(`${this.url}/${encodeURIComponent(id)}/routing-check`);
  }

  /** Server CSV (GET /export) with the grid filters. */
  exportCsv(f: { search?: string; category?: string; operationType?: string; assetType?: string; status?: string }): Observable<Blob> {
    let params = new HttpParams().set('sortBy', 'processCode');
    Object.entries(f).forEach(([k, v]) => {
      if (v) params = params.set(k, v);
    });
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }
}

/** GET /api/process-masters/{id}/routing-check */
export interface RoutingCheck {
  processCode: string;
  valid: boolean;
  errors: Record<string, string[]>;
  estimatedDurationMinutes: number;
  stages: {
    stageNo: number;
    stageName: string;
    stageType: string;
    nextStageOnPass: number | null;
    failAction: string | null;
    nextStageOnFail: number | null;
    reworkLimit: number | null;
    dependsOn: number[];
    weight: number | null;
    tasks: number;
  }[];
}
