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

export interface JobOrderOptions {
  categories: string[];
  operationTypes: string[];
  locations: string[];
  statuses: string[];
  priorities: string[];
}

/** Job order with its record id (the JO number is the row key on screen). */
export type ApiJobOrder = JobOrder & { id: string; templateId: string };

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
  };
}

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
}
