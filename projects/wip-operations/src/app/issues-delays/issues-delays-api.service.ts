import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { ActionStatus, Issue, IssuePriority, IssueStatus } from './issue.model';

/**
 * Issues & Delays API (WIP service, /api/wip-issues): the board (rows + KPIs), the summary (overdue, active
 * delays, SLA compliance), filter options, issue detail and the logging / status / update / action / attachment commands.
 */

interface ApiRow {
  id: string;
  issueId: string;
  title?: string | null;
  description?: string | null;
  type?: string | null;
  source?: string | null;
  jobOrderId?: string | null;
  jobOrderNo?: string | null;
  jobTitle?: string | null;
  assetId?: string | null;
  assetName?: string | null;
  location?: string | null;
  priority?: string | null;
  delayHours: number;
  status: string;
  slaDue?: string | null;
  slaTargetHours?: number | null;
  elapsedHours: number;
  reportedBy?: string | null;
  reportedOn?: string | null;
}

interface ApiDetail {
  issue: ApiRow;
  detail: {
    description?: string | null;
    productionImpact?: string | null;
    revisedCompletion?: string | null;
    costImpact?: number | null;
    rootCause?: string | null;
  };
  steps: { status: string; at?: string | null; reached: boolean }[];
  actions: { itemNo: number; item: string; owner?: string | null; target?: string | null; status: string }[];
  attachments: string[];
  history: { at: string; by?: string | null; text: string }[];
}

export interface IssueKpis {
  total: number;
  open: number;
  inProgress: number;
  resolved: number;
  breached: number;
}

export interface IssueSummary {
  overdue: number;
  activeDelays: number;
  slaCompliance?: number | null;
}

export interface IssueOptions {
  types: string[];
  priorities: IssuePriority[];
  statuses: IssueStatus[];
  locations: string[];
  jobs: { id: string; jobOrderNo: string; jobName?: string | null }[];
}

export type IssueRow = Issue & { uid: string; jobOrderId: string };

export interface IssueDetailsBody {
  title: string;
  issueType?: string;
  description?: string;
  priority?: string;
  locationId?: string;
  estimatedDelayHours?: number;
  productionImpact?: string;
  revisedCompletion?: string | null;
  costImpact?: number;
  rootCause?: string;
  slaTargetHours?: number;
}

/** Raw issue record of /api/issue-masters (IssueMasterResponse) */
export interface IssueRecord {
  id: string;
  issueId: string;
  assetId: string | null;
  assetName: string | null;
  jobId: string | null;
  taskId: string | null;
  issueType: string | null;
  description: string | null;
  reportedBy: string | null;
  reportedDate: string | null;
  severity: string | null;
  resolutionRemarks: string | null;
  closedDate: string | null;
  clientId: string | null;
  status: string | null;
  isDeleted: boolean;
}

/** Filters of GET /api/wip-issues/export */
export interface IssueExportFilter { search?: string; type?: string; priority?: string; jobOrder?: string; location?: string; status?: string }

/** Local yyyy-MM-ddTHH:mm to an ISO instant, or null. */
const toUtc = (s: string): string | null => (s ? new Date(s).toISOString() : null);

function toRow(r: ApiRow): IssueRow {
  return {
    uid: r.id,
    id: r.issueId,
    title: r.title ?? r.description ?? '',
    type: r.type ?? '',
    source: r.source ?? '',
    jobOrderId: r.jobOrderId ?? '',
    job: r.jobOrderNo ?? '',
    jobTitle: r.jobTitle ?? '',
    asset: r.assetId ?? '',
    assetName: r.assetName ?? '',
    location: r.location ?? '',
    priority: (r.priority ?? 'Medium') as IssuePriority,
    delay: r.delayHours ?? 0,
    status: r.status as IssueStatus,
    slaDue: localIso(r.slaDue),
    reportedBy: r.reportedBy ?? '',
    reportedOn: localIso(r.reportedOn),
    description: r.description ?? '',
    productionImpact: '',
    revisedCompletion: '',
    costImpact: 0,
    rootCause: '',
    steps: [],
    actions: [],
    slaTargetHrs: r.slaTargetHours ?? 0,
    elapsedHrs: r.elapsedHours ?? 0,
    attachments: [],
    history: [],
  };
}

function toDetail(d: ApiDetail): IssueRow {
  const row = toRow(d.issue);
  return {
    ...row,
    description: d.detail.description ?? row.description,
    productionImpact: d.detail.productionImpact ?? '',
    revisedCompletion: localIso(d.detail.revisedCompletion),
    costImpact: d.detail.costImpact ?? 0,
    rootCause: d.detail.rootCause ?? '',
    steps: d.steps.map((s) => ({ status: s.status as IssueStatus, at: localIso(s.at), reached: s.reached })),
    actions: d.actions.map((a) => ({ no: a.itemNo, item: a.item, owner: a.owner ?? '', target: localIso(a.target), status: a.status as ActionStatus })),
    attachments: d.attachments ?? [],
    history: (d.history ?? []).map((h) => ({ at: localIso(h.at), by: h.by ?? '', text: h.text })),
  };
}

@Injectable({ providedIn: 'root' })
export class IssuesDelaysApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/wip-issues`;

  /** GET /board: rows (up to 500) and the KPI counts. */
  board(): Observable<{ kpis: IssueKpis; rows: IssueRow[] }> {
    const params = new HttpParams().set('page', 1).set('pageSize', 500);
    return this.http
      .get<{ kpis: IssueKpis; page: { items: ApiRow[] } }>(`${this.base}/board`, { params })
      .pipe(map((r) => ({ kpis: r.kpis, rows: (r.page?.items ?? []).map(toRow) })));
  }

  summary(): Observable<IssueSummary> {
    return this.http.get<IssueSummary>(`${this.base}/summary`);
  }

  options(): Observable<IssueOptions> {
    return this.http.get<IssueOptions>(`${this.base}/filter-options`);
  }

  detail(uid: string): Observable<IssueRow> {
    return this.http.get<ApiDetail>(`${this.base}/${encodeURIComponent(uid)}`).pipe(map(toDetail));
  }

  /** POST /api/wip-issues: Log Issue (job order by id). */
  create(body: { jobOrderId: string; title: string; issueType?: string; description?: string; priority?: string; assetId?: string; locationId?: string; estimatedDelayHours: number }): Observable<{ id: string }> {
    const { estimatedDelayHours, ...rest } = body;
    return this.http.post<{ id: string }>(this.base, {
      ...rest,
      estimatedDelayMinutes: estimatedDelayHours > 0 ? Math.round(estimatedDelayHours * 60) : null,
      startsDelay: estimatedDelayHours > 0,
    });
  }

  /** PUT /{id}: edit details (also used to raise the estimated delay). */
  update(uid: string, body: IssueDetailsBody): Observable<unknown> {
    return this.http.put(`${this.base}/${encodeURIComponent(uid)}`, { ...body, revisedCompletion: body.revisedCompletion ? toUtc(body.revisedCompletion) : null });
  }

  /** PATCH /{id}/status: Open / Assigned / In Progress / Closed. */
  setStatus(uid: string, status: IssueStatus, assignedOwner?: string): Observable<unknown> {
    return this.http.patch(`${this.base}/${encodeURIComponent(uid)}/status`, { status, assignedOwner: assignedOwner || null });
  }

  /** PATCH /{id}/assign */
  assign(uid: string, assignedOwner: string | null): Observable<unknown> {
    return this.http.patch(`${this.base}/${encodeURIComponent(uid)}/assign`, { assignedOwner, status: 'Assigned' });
  }

  /** POST /{id}/resolve (a corrective action or remarks is required). */
  resolve(uid: string, body: { rootCause?: string; correctiveAction?: string; remarks?: string }): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/resolve`, body);
  }

  /** POST /{id}/reopen */
  reopen(uid: string, reason: string): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/reopen`, { reason });
  }

  /** POST /{id}/updates */
  addUpdate(uid: string, text: string): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/updates`, { text });
  }

  /** PUT /{id}/actions/{itemNo} */
  updateAction(uid: string, itemNo: number, a: { item: string; owner: string; target: string; status: ActionStatus }): Observable<unknown> {
    return this.http.put(`${this.base}/${encodeURIComponent(uid)}/actions/${itemNo}`, { item: a.item, owner: a.owner || null, target: toUtc(a.target), status: a.status });
  }

  /** GET /export: the issues matching the filters as CSV. */
  exportCsv(f: IssueExportFilter): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  // ===== Issue records (/api/issue-masters) =====

  private readonly masters = `${environment.wipApiUrl}api/issue-masters`;

  /** GET /api/issue-masters/{id} */
  record(uid: string): Observable<IssueRecord> {
    return this.http.get<IssueRecord>(`${this.masters}/${encodeURIComponent(uid)}`);
  }

  /** PUT /api/issue-masters/{id}: every field is replaced, so the record is sent back whole with the changes. */
  updateRecord(r: IssueRecord, changes: { severity: string | null; resolutionRemarks: string | null; closedDate: string | null }, userName: string | null): Observable<IssueRecord> {
    return this.http.put<IssueRecord>(`${this.masters}/${encodeURIComponent(r.id)}`, {
      assetId: r.assetId, assetName: r.assetName, jobId: r.jobId, taskId: r.taskId, issueType: r.issueType, description: r.description,
      reportedBy: r.reportedBy, reportedDate: r.reportedDate, severity: changes.severity, resolutionRemarks: changes.resolutionRemarks,
      closedDate: changes.closedDate ? toUtc(changes.closedDate) : null, updatedBy: userName, status: null,
    });
  }

  /** GET /api/issue-masters/asset/{assetId} */
  recordsOfAsset(assetId: string): Observable<IssueRecord[]> {
    return this.http.get<IssueRecord[]>(`${this.masters}/asset/${encodeURIComponent(assetId)}`);
  }

  /** GET /api/issue-masters/job/{jobId} */
  recordsOfJob(jobId: string): Observable<IssueRecord[]> {
    return this.http.get<IssueRecord[]>(`${this.masters}/job/${encodeURIComponent(jobId)}`);
  }

  /** DELETE /api/issue-masters/{id} */
  removeRecord(uid: string): Observable<unknown> {
    return this.http.delete(`${this.masters}/${encodeURIComponent(uid)}`);
  }

  /** POST /{id}/attachments (file name; the file itself goes to the Media service). */
  attach(uid: string, fileName: string): Observable<unknown> {
    return this.http.post(`${this.base}/${encodeURIComponent(uid)}/attachments`, { fileName });
  }
}
