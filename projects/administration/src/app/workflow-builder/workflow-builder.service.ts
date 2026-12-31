import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Observable, catchError, concatMap, forkJoin, from, map, of, tap, toArray } from 'rxjs';
import { AuthService, environment } from 'shared-ui';
import { Tone, WfGraph, Workflow, WorkflowIcon, WorkflowStatus, WorkflowVersion } from './workflow-builder.model';

/** WorkflowBuilderResponse from the Workflows service. */
interface WorkflowBuilderDto {
  id: string;
  workflowName: string;
  module: string | null;
  triggerEvent: string | null;
  version: string | null;
  startFromTemplate: boolean;
  status: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  clientId: string | null;
  tenantId: string | null;
  isDeleted: boolean;
  /** JSON of WorkflowDesign. */
  design: string | null;
}

/** Ownership fields every Workflows response carries. */
interface Owned {
  clientId: string | null;
  tenantId: string | null;
  isDeleted: boolean;
}

/** WorkflowInsightResponse: per-workflow figures, matched to a workflow by name. */
export interface WorkflowInsightDto extends Owned {
  id: string;
  workflowName: string;
  module: string | null;
  pendingApprovals: number;
  totalInstances: number;
  avgApprovalTimeHrs: number;
  status: string | null;
}

/** WorkflowInstanceResponse */
export interface WorkflowInstanceDto extends Owned {
  id: string;
  workflowName: string;
  relatedAssetRequest: string | null;
  requestedBy: string | null;
  currentStep: string | null;
  startedOn: string | null;
  status: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
}

/** WorkflowApprovalTaskResponse. Tasks with a sourceModule mirror another module's approval request. */
export interface ApprovalTaskDto extends Owned {
  id: string;
  workflowName: string;
  assetRequest: string | null;
  requestedBy: string | null;
  assignedTo: string | null;
  dueDate: string | null;
  priority: string | null;
  status: string | null;
  createdAt: string | null;
  sourceModule: string | null;
  sourceType: string | null;
  sourceNumber: string | null;
  level: number | null;
  assignedRole: string | null;
  decidedBy: string | null;
  decidedAt: string | null;
  remarks: string | null;
}

/** Body of PUT api/workflow-approval-tasks/{id}. The server replaces every field, so the current values go back. */
interface UpdateApprovalTaskRequest {
  workflowName: string;
  assetRequest: string | null;
  requestedBy: string | null;
  assignedTo: string | null;
  dueDate: string | null;
  priority: string | null;
  updatedBy: string | null;
  status: string;
}

/** Instance statuses that mean the run is over; any other status counts as running. */
const FINISHED = ['completed', 'complete', 'cancelled', 'canceled', 'rejected', 'approved', 'closed', 'failed', 'terminated', 'done'];

export function instanceRunning(i: WorkflowInstanceDto): boolean {
  return !FINISHED.includes((i.status ?? '').trim().toLowerCase());
}

/** The Workflows lists are not filtered by tenant on the server; keep this tenant's rows (rows without one stay). */
function ours<T extends Owned>(rows: T[] | null | undefined): T[] {
  return (rows ?? []).filter(
    (r) => !r.isDeleted && (!r.tenantId || r.tenantId === environment.tenantId) && (!r.clientId || r.clientId === environment.clientId)
  );
}

const nameKey = (name: string) => name.trim().toLowerCase();

/** What the builder keeps in the API's design field: everything the contract has no column for. */
interface WorkflowDesign {
  code: string;
  owner: string;
  description: string;
  icon: WorkflowIcon;
  tone: Tone;
  graph: WfGraph;
  versions: WorkflowVersion[];
}

/** Body of PUT {workflowsApiUrl}api/workflow-builders/{id} */
interface UpdateWorkflowBuilderRequest {
  workflowName: string;
  module: string;
  triggerEvent: string | null;
  version: string;
  startFromTemplate: boolean;
  status: WorkflowStatus;
  design: string;
  updatedBy: string | null;
}

/** Body of POST {workflowsApiUrl}api/workflow-builders */
type CreateWorkflowBuilderRequest = Omit<UpdateWorkflowBuilderRequest, 'updatedBy'> & {
  createdBy: string | null;
  tenantId: string;
  clientId: string;
};

const LOCAL_PREFIX = 'NEW-';
const STATUSES: WorkflowStatus[] = ['Active', 'Draft', 'Inactive'];

function parseDesign(json: string | null): Partial<WorkflowDesign> {
  if (!json) return {};
  try {
    const value = JSON.parse(json);
    return value && typeof value === 'object' ? (value as Partial<WorkflowDesign>) : {};
  } catch {
    return {};
  }
}

function toWorkflow(dto: WorkflowBuilderDto): Workflow {
  const d = parseDesign(dto.design);
  const graph: WfGraph = d.graph && Array.isArray(d.graph.nodes) && Array.isArray(d.graph.edges) ? d.graph : { nodes: [], edges: [] };
  return {
    id: dto.id,
    code: d.code ?? '',
    name: dto.workflowName,
    category: dto.module ?? '',
    owner: d.owner ?? dto.createdBy ?? '',
    description: d.description ?? '',
    status: STATUSES.find((s) => s.toLowerCase() === (dto.status ?? '').toLowerCase()) ?? 'Draft',
    updated: (dto.updatedAt ?? dto.createdAt ?? new Date().toISOString()).slice(0, 10),
    version: dto.version || 'v0.1',
    versions: Array.isArray(d.versions) ? d.versions : [],
    graph,
    // Filled from workflow-instances / workflow-insights (WorkflowService.withActivity)
    runningInstances: 0,
    pendingApprovals: 0,
    icon: d.icon ?? 'zap',
    tone: d.tone ?? 'purple'
  };
}

function designOf(wf: Workflow): string {
  const design: WorkflowDesign = {
    code: wf.code,
    owner: wf.owner,
    description: wf.description,
    icon: wf.icon,
    tone: wf.tone,
    graph: wf.graph,
    versions: wf.versions
  };
  return JSON.stringify(design);
}

/** First readable message from a ValidationProblem / error body / network failure. */
export function workflowApiError(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error;
    const first = body?.errors && (Object.values(body.errors) as string[][])[0]?.[0];
    if (first) return first;
    if (typeof body?.message === 'string') return body.message;
    if (err.status === 0) return 'The Workflows service could not be reached.';
    if (err.status === 403) return 'Your role does not allow this change.';
  }
  return 'The Workflows service returned an error.';
}

/** Workflow designs stored in the Workflows service (GET / POST / PUT / DELETE api/workflow-builders). */
@Injectable({ providedIn: 'root' })
export class WorkflowService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly apiUrl = `${environment.workflowsApiUrl}api/workflow-builders`;
  private readonly insightsUrl = `${environment.workflowsApiUrl}api/workflow-insights`;
  private readonly instancesUrl = `${environment.workflowsApiUrl}api/workflow-instances`;
  private readonly tasksUrl = `${environment.workflowsApiUrl}api/workflow-approval-tasks`;
  private workflows: Workflow[] = [];
  /** workflow-insights by workflow name (lower case). */
  private insights = new Map<string, WorkflowInsightDto>();
  /** Running instances by workflow name (lower case). */
  private running = new Map<string, number>();
  private nextId = 1;

  all(): Workflow[] {
    return this.workflows;
  }

  get(id: string): Workflow | undefined {
    return this.workflows.find((w) => w.id === id);
  }

  codeTaken(code: string, exceptId: string | null): boolean {
    const c = code.trim().toUpperCase();
    return this.workflows.some((w) => w.code.toUpperCase() === c && w.id !== exceptId);
  }

  /** Temporary id for a workflow that has not been sent to the API yet. */
  newId(): string {
    return `${LOCAL_PREFIX}${String(this.nextId++).padStart(4, '0')}`;
  }

  /** The insight row of a workflow, if the Workflows service has one. */
  insightOf(name: string): WorkflowInsightDto | undefined {
    return this.insights.get(nameKey(name));
  }

  /** A workflow with its running-instance and pending-approval counts. */
  private withActivity(w: Workflow): Workflow {
    const key = nameKey(w.name);
    return { ...w, runningInstances: this.running.get(key) ?? 0, pendingApprovals: this.insights.get(key)?.pendingApprovals ?? 0 };
  }

  /**
   * GET api/workflow-insights and api/workflow-instances, then puts the counts on every workflow. A list that fails to
   * load counts as empty; the error goes to onError.
   */
  loadActivity(onError?: (err: unknown) => void): Observable<void> {
    const failed = <T>(err: unknown): Observable<T[]> => {
      onError?.(err);
      return of([]);
    };
    return forkJoin({
      insights: this.http.get<WorkflowInsightDto[]>(this.insightsUrl).pipe(catchError((e) => failed<WorkflowInsightDto>(e))),
      instances: this.http.get<WorkflowInstanceDto[]>(this.instancesUrl).pipe(catchError((e) => failed<WorkflowInstanceDto>(e)))
    }).pipe(
      map(({ insights, instances }) => {
        this.insights = new Map(ours(insights).map((i) => [nameKey(i.workflowName), i]));
        this.running = new Map();
        for (const i of ours(instances).filter(instanceRunning)) {
          const key = nameKey(i.workflowName);
          this.running.set(key, (this.running.get(key) ?? 0) + 1);
        }
        this.workflows = this.workflows.map((w) => this.withActivity(w));
      })
    );
  }

  /** GET api/workflow-instances/workflow/{workflowName}, newest first. */
  instancesOf(workflowName: string): Observable<WorkflowInstanceDto[]> {
    return this.http
      .get<WorkflowInstanceDto[]>(`${this.instancesUrl}/workflow/${encodeURIComponent(workflowName)}`)
      .pipe(map((list) => ours(list).sort((a, b) => (b.startedOn ?? '').localeCompare(a.startedOn ?? ''))));
  }

  /** GET api/workflow-instances/{id} */
  instance(id: string): Observable<WorkflowInstanceDto> {
    return this.http.get<WorkflowInstanceDto>(`${this.instancesUrl}/${encodeURIComponent(id)}`);
  }

  /** GET api/workflow-approval-tasks/mine: the signed-in user's pending tasks (by user name or role), resolved by the server. */
  myTasks(): Observable<ApprovalTaskDto[]> {
    return this.http.get<ApprovalTaskDto[]>(`${this.tasksUrl}/mine`).pipe(map((list) => (list ?? []).filter((t) => !t.isDeleted)));
  }

  /** GET api/workflow-approval-tasks/{id}: the task as stored now. */
  task(id: string): Observable<ApprovalTaskDto> {
    return this.http.get<ApprovalTaskDto>(`${this.tasksUrl}/${encodeURIComponent(id)}`);
  }

  /**
   * PUT api/workflow-approval-tasks/{id} with the decision as the status. The update contract has no decided-by,
   * decided-at or remarks fields; updatedBy records who decided.
   */
  decide(task: ApprovalTaskDto, status: 'Approved' | 'Rejected'): Observable<ApprovalTaskDto> {
    const body: UpdateApprovalTaskRequest = {
      workflowName: task.workflowName,
      assetRequest: task.assetRequest,
      requestedBy: task.requestedBy,
      assignedTo: task.assignedTo,
      dueDate: task.dueDate,
      priority: task.priority,
      updatedBy: this.auth.getUserEmail(),
      status
    };
    return this.http.put<ApprovalTaskDto>(`${this.tasksUrl}/${encodeURIComponent(task.id)}`, body);
  }

  /** GET api/workflow-builders/{id}: the stored copy, which replaces the one in the list. */
  fetch(id: string): Observable<Workflow> {
    return this.http.get<WorkflowBuilderDto>(`${this.apiUrl}/${encodeURIComponent(id)}`).pipe(
      map((dto) => this.withActivity(toWorkflow(dto))),
      tap((stored) => {
        const i = this.workflows.findIndex((w) => w.id === id);
        if (i >= 0) this.workflows[i] = stored;
      })
    );
  }

  /** GET api/workflow-builders; only this tenant's workflows are listed. */
  load(): Observable<Workflow[]> {
    return this.http.get<WorkflowBuilderDto[]>(this.apiUrl).pipe(
      map((list) =>
        (list ?? [])
          .filter((dto) => !dto.isDeleted && (!dto.tenantId || dto.tenantId === environment.tenantId))
          .map((dto) => this.withActivity(toWorkflow(dto)))
          .sort((a, b) => b.updated.localeCompare(a.updated))
      ),
      tap((list) => (this.workflows = list))
    );
  }

  /** POST for a new workflow, PUT for a stored one. Emits the stored copy (a new one gets the server id). */
  save(wf: Workflow): Observable<Workflow> {
    const fields = {
      workflowName: wf.name.trim(),
      module: wf.category,
      triggerEvent: wf.graph.nodes.find((n) => n.type === 'trigger')?.config.triggerEvent || null,
      version: wf.version,
      startFromTemplate: false,
      status: wf.status,
      design: designOf(wf)
    };
    const request$ = wf.id.startsWith(LOCAL_PREFIX)
      ? this.http.post<WorkflowBuilderDto>(this.apiUrl, {
          ...fields,
          createdBy: this.auth.getUserEmail(),
          tenantId: environment.tenantId,
          clientId: environment.clientId
        } satisfies CreateWorkflowBuilderRequest)
      : this.http.put<WorkflowBuilderDto>(`${this.apiUrl}/${encodeURIComponent(wf.id)}`, {
          ...fields,
          updatedBy: this.auth.getUserEmail()
        } satisfies UpdateWorkflowBuilderRequest);
    return request$.pipe(
      map((dto) => this.withActivity(toWorkflow(dto))),
      tap((stored) => {
        const i = this.workflows.findIndex((w) => w.id === wf.id);
        if (i >= 0) this.workflows[i] = stored;
        else this.workflows.unshift(stored);
      })
    );
  }

  /** Saves several new workflows one after another (import); emits the stored copies that succeeded. */
  saveMany(list: Workflow[]): Observable<Workflow[]> {
    if (!list.length) return of([]);
    return from(list).pipe(
      concatMap((wf) => this.save(wf)),
      toArray()
    );
  }

  /** DELETE api/workflow-builders/{id}; a workflow never sent to the API is only dropped locally. */
  remove(id: string): Observable<void> {
    const request$ = id.startsWith(LOCAL_PREFIX) ? of(undefined) : this.http.delete<void>(`${this.apiUrl}/${encodeURIComponent(id)}`);
    return request$.pipe(tap(() => (this.workflows = this.workflows.filter((w) => w.id !== id))));
  }
}
