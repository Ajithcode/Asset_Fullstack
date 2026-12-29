import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { JobOrder, OrderStatus, Priority } from './job-order.model';

/** Row of GET /api/job-orders */
interface JobOrderListItemDto {
  id: string;
  jobOrderNo: string;
  jobName: string;
  templateId: string | null;
  templateCode: string | null;
  templateName: string | null;
  category: string | null;
  operationType: string | null;
  linkedAssets: string[] | null;
  location: string | null;
  priority: string;
  plannedStart: string | null;
  dueDate: string | null;
  progressPercentage: number;
  status: string;
  isOverdue: boolean;
  assignedTo: string | null;
  createdAt: string | null;
}

/** GET /api/job-orders/{id} (fields the detail panel shows) */
interface JobOrderDto extends JobOrderListItemDto {
  locationId: string | null;
  supervisorId: string | null;
  execution: JobOrderExecutionDto | null;
  description: string | null;
  estimatedDuration: string | null;
  slaTarget: string | null;
  actualStart: string | null;
  actualEnd: string | null;
  remarks: string | null;
  tasks: { isCompleted: boolean }[] | null;
  resources: { resourceName: string }[] | null;
  materials: { materialName: string }[] | null;
  statusHistory: { status: string; changedAt: string }[] | null;
}

export interface JobOrderSummary {
  total: number;
  notStarted: number;
  inProgress: number;
  onHold: number;
  completed: number;
  cancelled: number;
  overdue: number;
}

/** `execution` of GET /api/job-orders/{id} (JobOrderExecutionView, the fields the screen edits or shows). */
interface JobOrderExecutionDto {
  lifecycleStatus: string;
  scheduleHealth: string;
  processMasterId: string | null;
  processCode: string | null;
  progressMethod: string;
  progressOverride: boolean;
  progressOverrideReason: string | null;
  currentStage: string | null;
  workCenterId: string | null;
  productionLine: string | null;
  plant: string | null;
  externalOrderNo: string | null;
  externalSystem: string | null;
  parentJobId: string | null;
  productCode: string | null;
  productName: string | null;
  batchNo: string | null;
  plannedQuantity: number | null;
  uom: string | null;
  executionMode: string | null;
  releasedAt: string | null;
}

/** Body of PUT /api/job-orders/{id}/execution-details – every field is written (null clears it). */
export interface JobOrderExecutionDetails {
  processMasterId: string;
  progressMethod: string;
  executionMode: string;
  externalOrderNo: string;
  externalSystem: string;
  parentJobId: string;
  productCode: string;
  productName: string;
  batchNo: string;
  plannedQuantity: number | null;
  uom: string;
  workCenterId: string;
  productionLine: string;
  plant: string;
}

/** Values of the open order the edit dialogs start from (GET /api/job-orders/{id}). */
export interface JobOrderEditData {
  linkedAssets: string[];
  locationId: string;
  location: string;
  supervisorId: string;
  description: string;
  remarks: string;
  lifecycleStatus: string;
  scheduleHealth: string;
  processCode: string;
  released: boolean;
  progressOverride: boolean;
  progressOverrideReason: string;
  details: JobOrderExecutionDetails;
}

/** Body of PUT /api/job-orders/{id} (UpdateJobOrderRequest); dates are datetime-local strings. */
export interface JobOrderUpdate {
  name: string;
  linkedAssets: string[];
  locationId: string;
  location: string;
  priority: Priority;
  plannedStart: string;
  plannedEnd: string;
  assignedTo: string;
  supervisorId: string;
  description: string;
  remarks: string;
}

/** GET /api/job-orders/lifecycle-summary */
export interface JobOrderLifecycleSummary {
  total: number;
  byLifecycle: Record<string, number>;
  byAnalyticsStatus: Record<string, number>;
  scheduleHealth: { onTrack: number; atRisk: number; overdue: number };
  averageProgress: number;
}

/** GET /api/job-orders/lifecycle-options */
export interface JobOrderLifecycleOptions {
  statuses: string[];
  needsReason: string[];
  scheduleHealth: string[];
  progressMethods: string[];
  stageStatuses: string[];
}

/** Task instance of a released order (GET /api/job-orders/{id}/stages → tasks). */
export interface JobTaskInstance {
  id: string;
  stageNo: number;
  sequence: number;
  taskName: string;
  isMandatory: boolean;
  requiresEvidence: boolean;
  completedAt: string | null;
  completedBy: string | null;
  evidenceUrls: string[] | null;
  result: string | null;
  remarks: string | null;
}

/** Stage instance of a released order (GET /api/job-orders/{id}/stages). */
export interface JobStageInstance {
  id: string;
  stageNo: number;
  stageName: string;
  sequence: number;
  status: string;
  completionPercentage: number;
  workCenterId: string | null;
  stationId: string | null;
  arrivedAt: string | null;
  actualStart: string | null;
  actualEnd: string | null;
  tasks: JobTaskInstance[];
}

/** Body of PATCH /api/job-orders/{id}/task-instances/{taskId} (TaskInstanceRequest). */
export interface TaskInstanceUpdate {
  completed: boolean;
  evidenceUrls: string[] | null;
  result: string | null;
  remarks: string | null;
}

export interface JobOrderOptions {
  categories: string[];
  operationTypes: string[];
  locations: string[];
  statuses: string[];
  priorities: string[];
}

/** Job order with its record id (the JO number is the row key on screen). */
export type ApiJobOrder = JobOrder & { id: string; templateId: string; edit?: JobOrderEditData };

/** New-order dialog values (datetime-local strings for the dates). */
export interface NewJobOrder {
  name: string;
  templateId: string;
  assetCode: string;
  location: string;
  priority: Priority;
  plannedStart: string;
  plannedEnd: string;
  assignedTo: string;
}

/** "HH:mm" → decimal hours */
const hours = (v: string | null | undefined): number => {
  const [h, m] = (v ?? '').split(':').map(Number);
  return (h || 0) + (m || 0) / 60;
};

/** Timeline step: 0 Created, 1 Assigned, 2 In Progress, 4 Completed. */
function stageOf(status: string, assigned: boolean): number {
  if (status === 'Completed') return 4;
  if (status === 'In Progress' || status === 'On Hold') return 2;
  return assigned ? 1 : 0;
}

/** Lifecycle status, shown as Overdue while an open order is past its due date. */
function statusOf(d: JobOrderListItemDto): OrderStatus {
  const open = d.status !== 'Completed' && d.status !== 'Cancelled';
  return (d.isOverdue && open ? 'Overdue' : d.status) as OrderStatus;
}

function fromList(d: JobOrderListItemDto): ApiJobOrder {
  return {
    id: d.id,
    templateId: d.templateId ?? '',
    code: d.jobOrderNo,
    name: d.jobName,
    templateCode: d.templateCode ?? '',
    templateName: d.templateName ?? '',
    operationType: d.operationType ?? '',
    category: d.category ?? '',
    assetCode: (d.linkedAssets ?? []).join(', '),
    assetName: '',
    location: d.location ?? '',
    priority: d.priority as Priority,
    plannedStart: localIso(d.plannedStart),
    plannedEnd: localIso(d.dueDate),
    actualStart: '',
    actualEnd: '',
    progress: Math.round(d.progressPercentage ?? 0),
    status: statusOf(d),
    description: '',
    estHours: 0,
    elapsedHours: 0,
    slaHours: 0,
    tasksDone: 0,
    tasksTotal: 0,
    tasksInProgress: 0,
    tasksNotStarted: 0,
    issues: 0,
    team: '',
    assignedTo: d.assignedTo ?? '',
    supportingTeam: '',
    resources: '',
    materials: '',
    tools: '',
    workOrder: '',
    linkedIssue: '',
    estCost: 0,
    actualCost: 0,
    remarks: '',
    stage: stageOf(d.status, !!d.assignedTo),
    createdAt: localIso(d.createdAt),
    assignedAt: '',
  };
}

function fromDetail(d: JobOrderDto): ApiJobOrder {
  const base = fromList(d);
  const tasks = d.tasks ?? [];
  const done = tasks.filter((t) => t.isCompleted).length;
  const start = d.actualStart ? new Date(d.actualStart).getTime() : NaN;
  const end = d.actualEnd ? new Date(d.actualEnd).getTime() : Date.now();
  const assigned = (d.statusHistory ?? []).find((h) => h.status !== 'Not Started');
  return {
    ...base,
    description: d.description ?? '',
    estHours: hours(d.estimatedDuration),
    slaHours: hours(d.slaTarget),
    actualStart: localIso(d.actualStart),
    actualEnd: localIso(d.actualEnd),
    elapsedHours: Number.isNaN(start) ? 0 : Math.max(0, (end - start) / 3_600_000),
    tasksTotal: tasks.length,
    tasksDone: done,
    tasksNotStarted: tasks.length - done,
    resources: (d.resources ?? []).map((r) => r.resourceName).join(', '),
    materials: (d.materials ?? []).map((m) => m.materialName).join(', '),
    remarks: d.remarks ?? '',
    assignedAt: localIso(assigned?.changedAt),
    edit: editOf(d),
  };
}

function editOf(d: JobOrderDto): JobOrderEditData {
  const x = d.execution;
  return {
    linkedAssets: d.linkedAssets ?? [],
    locationId: d.locationId ?? '',
    location: d.location ?? '',
    supervisorId: d.supervisorId ?? '',
    description: d.description ?? '',
    remarks: d.remarks ?? '',
    lifecycleStatus: x?.lifecycleStatus ?? '',
    scheduleHealth: x?.scheduleHealth ?? '',
    processCode: x?.processCode ?? '',
    released: !!x?.releasedAt,
    progressOverride: !!x?.progressOverride,
    progressOverrideReason: x?.progressOverrideReason ?? '',
    details: {
      processMasterId: x?.processMasterId ?? '',
      progressMethod: x?.progressMethod ?? '',
      executionMode: x?.executionMode ?? '',
      externalOrderNo: x?.externalOrderNo ?? '',
      externalSystem: x?.externalSystem ?? '',
      parentJobId: x?.parentJobId ?? '',
      productCode: x?.productCode ?? '',
      productName: x?.productName ?? '',
      batchNo: x?.batchNo ?? '',
      plannedQuantity: x?.plannedQuantity ?? null,
      uom: x?.uom ?? '',
      workCenterId: x?.workCenterId ?? '',
      productionLine: x?.productionLine ?? '',
      plant: x?.plant ?? '',
    },
  };
}

const orNull = (v: string): string | null => v.trim() || null;

const utc = (local: string): string | null => (local ? new Date(local).toISOString() : null);

/** Job Order (Instance) API: /api/job-orders on the WIP service (port 5440). */
@Injectable({ providedIn: 'root' })
export class JobOrdersApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/job-orders`;

  list(): Observable<ApiJobOrder[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200);
    return this.http.get<{ items: JobOrderListItemDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(fromList)));
  }

  summary(): Observable<JobOrderSummary> {
    return this.http.get<JobOrderSummary>(`${this.url}/summary`);
  }

  options(): Observable<JobOrderOptions> {
    return this.http.get<JobOrderOptions>(`${this.url}/filter-options`);
  }

  get(id: string): Observable<ApiJobOrder> {
    return this.http.get<JobOrderDto>(`${this.url}/${encodeURIComponent(id)}`).pipe(map(fromDetail));
  }

  /** Raised from an Active template; the API assigns the JO number and copies the template's tasks, resources and materials. */
  create(d: NewJobOrder): Observable<ApiJobOrder> {
    return this.http
      .post<JobOrderDto>(this.url, {
        jobName: d.name.trim(),
        templateId: d.templateId,
        linkedAsset: d.assetCode.trim(),
        location: d.location.trim(),
        priority: d.priority,
        plannedStart: utc(d.plannedStart),
        dueDate: utc(d.plannedEnd),
        assignedTo: d.assignedTo.trim() || null,
      })
      .pipe(map(fromDetail));
  }

  setStatus(id: string, status: string): Observable<unknown> {
    return this.http.patch(`${this.url}/${encodeURIComponent(id)}/status`, { status });
  }

  setProgress(id: string, progress: number): Observable<unknown> {
    return this.http.patch(`${this.url}/${encodeURIComponent(id)}/progress`, { progressPercentage: progress });
  }

  duplicate(id: string, name: string): Observable<ApiJobOrder> {
    return this.http.post<JobOrderDto>(`${this.url}/${encodeURIComponent(id)}/duplicate`, { jobName: name }).pipe(map(fromDetail));
  }

  lifecycleSummary(): Observable<JobOrderLifecycleSummary> {
    return this.http.get<JobOrderLifecycleSummary>(`${this.url}/lifecycle-summary`);
  }

  lifecycleOptions(): Observable<JobOrderLifecycleOptions> {
    return this.http.get<JobOrderLifecycleOptions>(`${this.url}/lifecycle-options`);
  }

  /** The JO number the next created order will get. */
  nextNumber(): Observable<string> {
    return this.http.get<{ jobOrderNo: string }>(`${this.url}/next-number`).pipe(map((r) => r?.jobOrderNo ?? ''));
  }

  /** CSV built by the API; `ids` limits it to the given ids / JO numbers. */
  exportCsv(ids: string[]): Observable<Blob> {
    let params = new HttpParams();
    if (ids.length) params = params.set('ids', ids.join(','));
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  /** PUT /api/job-orders/{id}: the dialog fields are written as sent (supervisor and location id are passed through). */
  update(id: string, d: JobOrderUpdate): Observable<ApiJobOrder> {
    return this.http
      .put<JobOrderDto>(`${this.url}/${encodeURIComponent(id)}`, {
        jobName: d.name.trim(),
        linkedAssets: d.linkedAssets,
        locationId: orNull(d.locationId),
        location: orNull(d.location),
        priority: d.priority,
        plannedStart: utc(d.plannedStart),
        dueDate: utc(d.plannedEnd),
        assignedTo: orNull(d.assignedTo),
        supervisorId: orNull(d.supervisorId),
        description: orNull(d.description),
        remarks: orNull(d.remarks),
      })
      .pipe(map(fromDetail));
  }

  updateExecutionDetails(id: string, d: JobOrderExecutionDetails): Observable<unknown> {
    return this.http.put(`${this.url}/${encodeURIComponent(id)}/execution-details`, {
      processMasterId: orNull(d.processMasterId),
      progressMethod: orNull(d.progressMethod),
      executionMode: orNull(d.executionMode),
      externalOrderNo: orNull(d.externalOrderNo),
      externalSystem: orNull(d.externalSystem),
      parentJobId: orNull(d.parentJobId),
      productCode: orNull(d.productCode),
      productName: orNull(d.productName),
      batchNo: orNull(d.batchNo),
      plannedQuantity: d.plannedQuantity,
      uom: orNull(d.uom),
      workCenterId: orNull(d.workCenterId),
      productionLine: orNull(d.productionLine),
      plant: orNull(d.plant),
    });
  }

  /** Stage instances with their task instances (empty until the order is released). */
  stages(id: string): Observable<JobStageInstance[]> {
    return this.http.get<JobStageInstance[]>(`${this.url}/${encodeURIComponent(id)}/stages`);
  }

  arriveStage(id: string, stageNo: number): Observable<unknown> {
    return this.http.post(`${this.url}/${encodeURIComponent(id)}/stages/${stageNo}/arrive`, {});
  }

  updateTask(id: string, taskId: string, body: TaskInstanceUpdate): Observable<unknown> {
    return this.http.patch(`${this.url}/${encodeURIComponent(id)}/task-instances/${encodeURIComponent(taskId)}`, body);
  }

  /** PATCH /execution-progress: manual override with a reason, or `clear` to go back to the calculated progress. */
  setExecutionProgress(id: string, progress: number | null, reason: string, clear: boolean): Observable<unknown> {
    return this.http.patch(`${this.url}/${encodeURIComponent(id)}/execution-progress`, {
      progressPercentage: clear ? null : progress,
      reason: orNull(reason),
      clearOverride: clear,
    });
  }
}
