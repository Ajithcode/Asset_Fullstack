import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, switchMap } from 'rxjs';
import { environment } from 'shared-ui';
import { JobTemplate, JobType, Priority, Recurrence, TemplateStatus } from './job-template.model';

/** Row of GET /api/job-masters */
interface JobMasterListItemDto {
  id: string;
  templateCode: string;
  templateName: string;
  category: string | null;
  operationType: string | null;
  linkedAssetType: string | null;
  jobType: string;
  estimatedDurationHours: number;
  slaTargetHours: number;
  priority: string;
  version: string;
  status: string | null;
  taskCount: number;
  resourceCount: number;
  materialCount: number;
  createdAt: string | null;
  updatedAt: string | null;
}

/** GET /api/job-masters/{id} (only the fields the form uses) */
interface JobMasterDto {
  id: string;
  templateCode: string;
  templateName: string;
  category: string | null;
  operationType: string | null;
  linkedAssetType: string | null;
  jobType: string;
  description: string | null;
  tags: string[] | null;
  estimatedDurationMinutes: number;
  slaTargetMinutes: number;
  priority: string;
  recurrence: string;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  status: string | null;
  version: string;
  useAsWorkOrderTemplate: boolean;
  allowAdHocTasks: boolean;
  captureActuals: boolean;
  requiresApproval: boolean;
  approvers: unknown[] | null;
  summary: { taskCount: number; resourceCount: number; materialCount: number } | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
}

export interface JobMasterSummary {
  total: number;
  active: number;
  draft: number;
  inactive: number;
}

export interface JobMasterOptions {
  categories: string[];
  operationTypes: string[];
  linkedAssetTypes: string[];
  recurrences: string[];
  jobTypes: string[];
  statuses: string[];
  priorities: string[];
}

/** Body and answer of PATCH /api/job-masters/{id}/execution-setup (JobMasterExecutionSetupRequest) – every field is written. */
export interface JobMasterExecutionSetup {
  processMasterId: string;
  siteId: string;
  departmentId: string;
  progressMethod: string;
  creationTrigger: string;
  externalTemplateRef: string;
}

export interface JobMasterExecutionSetupResult {
  id: string;
  templateCode: string;
  processMasterId: string | null;
  processCode: string | null;
  siteId: string | null;
  departmentId: string | null;
  progressMethod: string;
  creationTrigger: string;
  externalTemplateRef: string | null;
  estimatedDurationMinutes: number;
}

/** API template with its record id (the template code is the row key on screen). */
export type ApiJobTemplate = JobTemplate & { id: string };

const day = (iso: string | null | undefined): string => (iso ? iso.slice(0, 10) : '');
const hhmm = (hours: number): string => {
  const mins = Math.round((Number(hours) || 0) * 60);
  return `${String(Math.floor(mins / 60)).padStart(2, '0')}:${String(mins % 60).padStart(2, '0')}`;
};

function fromList(d: JobMasterListItemDto): ApiJobTemplate {
  return {
    id: d.id,
    code: d.templateCode,
    name: d.templateName,
    category: d.category ?? '',
    operationType: d.operationType ?? '',
    linkedAssetType: d.linkedAssetType ?? '',
    jobType: d.jobType as JobType,
    description: '',
    tags: [],
    estHours: d.estimatedDurationHours ?? 0,
    slaHours: d.slaTargetHours ?? 0,
    priority: d.priority as Priority,
    recurrence: 'Non-Recurring',
    effectiveFrom: '',
    effectiveTo: '',
    version: d.version,
    status: (d.status ?? 'Draft') as TemplateStatus,
    useAsWorkOrder: true,
    allowAdHoc: false,
    captureActuals: false,
    tasksCount: d.taskCount ?? 0,
    resourcesCount: d.resourceCount ?? 0,
    materialsCount: d.materialCount ?? 0,
    approvalLevels: 0,
    lastUpdated: day(d.updatedAt ?? d.createdAt),
    lastUpdatedBy: '',
  };
}

function fromDetail(d: JobMasterDto): ApiJobTemplate {
  return {
    id: d.id,
    code: d.templateCode,
    name: d.templateName,
    category: d.category ?? '',
    operationType: d.operationType ?? '',
    linkedAssetType: d.linkedAssetType ?? '',
    jobType: d.jobType as JobType,
    description: d.description ?? '',
    tags: d.tags ?? [],
    estHours: (d.estimatedDurationMinutes ?? 0) / 60,
    slaHours: (d.slaTargetMinutes ?? 0) / 60,
    priority: d.priority as Priority,
    recurrence: (d.recurrence || 'Non-Recurring') as Recurrence,
    effectiveFrom: day(d.effectiveFrom),
    effectiveTo: day(d.effectiveTo),
    version: d.version,
    status: (d.status ?? 'Draft') as TemplateStatus,
    useAsWorkOrder: d.useAsWorkOrderTemplate,
    allowAdHoc: d.allowAdHocTasks,
    captureActuals: d.captureActuals,
    tasksCount: d.summary?.taskCount ?? 0,
    resourcesCount: d.summary?.resourceCount ?? 0,
    materialsCount: d.summary?.materialCount ?? 0,
    approvalLevels: d.requiresApproval ? (d.approvers?.length ?? 0) || 1 : 0,
    lastUpdated: day(d.updatedAt ?? d.createdAt),
    lastUpdatedBy: d.updatedBy ?? d.createdBy ?? '',
  };
}

/** General-tab fields of POST / PUT /api/job-masters (the form edits only the General tab). */
function toBody(t: JobTemplate, keepCode: boolean): Record<string, unknown> {
  return {
    templateCode: keepCode ? t.code : null,
    templateName: t.name.trim(),
    category: t.category || null,
    operationType: t.operationType || null,
    linkedAssetType: t.linkedAssetType || null,
    jobType: t.jobType,
    description: t.description || null,
    tags: t.tags,
    estimatedDuration: hhmm(t.estHours),
    slaTarget: hhmm(t.slaHours),
    priority: t.priority,
    recurrence: t.recurrence,
    effectiveFrom: t.effectiveFrom || null,
    effectiveTo: t.effectiveTo || null,
    useAsWorkOrderTemplate: t.useAsWorkOrder,
    allowAdHocTasks: t.allowAdHoc,
    captureActuals: t.captureActuals,
  };
}

/** Job Master (Template) API: /api/job-masters on the WIP service (port 5440). */
@Injectable({ providedIn: 'root' })
export class JobTemplatesApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/job-masters`;

  list(): Observable<ApiJobTemplate[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200);
    return this.http.get<{ items: JobMasterListItemDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(fromList)));
  }

  summary(): Observable<JobMasterSummary> {
    return this.http.get<JobMasterSummary>(`${this.url}/summary`);
  }

  options(): Observable<JobMasterOptions> {
    return this.http.get<JobMasterOptions>(`${this.url}/filter-options`);
  }

  get(id: string): Observable<ApiJobTemplate> {
    return this.http.get<JobMasterDto>(`${this.url}/${encodeURIComponent(id)}`).pipe(map(fromDetail));
  }

  /** status: Draft → mode=draft, Active → mode=activate; otherwise the template's own status is sent. */
  create(t: JobTemplate, status?: TemplateStatus): Observable<ApiJobTemplate> {
    return this.http
      .post<JobMasterDto>(this.url, { ...toBody(t, false), status: status ?? t.status }, { params: this.mode(status) })
      .pipe(map(fromDetail));
  }

  /**
   * PUT replaces every tab, so the saved template is read first and only the General-tab fields are changed;
   * tasks, resources, materials, KPIs, permits, instructions and approvers are sent back unchanged.
   */
  update(id: string, t: JobTemplate, status?: TemplateStatus): Observable<ApiJobTemplate> {
    const url = `${this.url}/${encodeURIComponent(id)}`;
    return this.http.get<Record<string, unknown>>(url).pipe(
      switchMap((saved) =>
        this.http.put<JobMasterDto>(url, { ...saved, ...toBody(t, true), status: status ?? t.status }, { params: this.mode(status) }),
      ),
      map(fromDetail),
    );
  }

  setStatus(id: string, status: TemplateStatus): Observable<unknown> {
    return this.http.patch(`${this.url}/${encodeURIComponent(id)}/status`, { status });
  }

  duplicate(id: string, name: string): Observable<ApiJobTemplate> {
    return this.http.post<JobMasterDto>(`${this.url}/${encodeURIComponent(id)}/duplicate`, { templateName: name }).pipe(map(fromDetail));
  }

  remove(id: string): Observable<unknown> {
    return this.http.delete(`${this.url}/${encodeURIComponent(id)}`);
  }

  /** CSV built by the API; `ids` limits it to the given ids / template codes. */
  exportCsv(ids: string[]): Observable<Blob> {
    let params = new HttpParams();
    if (ids.length) params = params.set('ids', ids.join(','));
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  /** PATCH /execution-setup: process, site / department, progress method, creation trigger, external ref (blank = cleared / default). */
  executionSetup(id: string, s: JobMasterExecutionSetup): Observable<JobMasterExecutionSetupResult> {
    const v = (x: string) => x.trim() || null;
    return this.http.patch<JobMasterExecutionSetupResult>(`${this.url}/${encodeURIComponent(id)}/execution-setup`, {
      processMasterId: v(s.processMasterId),
      siteId: v(s.siteId),
      departmentId: v(s.departmentId),
      progressMethod: v(s.progressMethod),
      creationTrigger: v(s.creationTrigger),
      externalTemplateRef: v(s.externalTemplateRef),
    });
  }

  private mode(status?: TemplateStatus): HttpParams {
    return status === 'Draft' ? new HttpParams().set('mode', 'draft') : status === 'Active' ? new HttpParams().set('mode', 'activate') : new HttpParams();
  }
}
