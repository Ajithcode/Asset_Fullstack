import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { Evidence, LogStatus, ProgressEntry, ProgressJob, StageState } from './progress-log.model';

/**
 * Progress Log API (WIP service, /api/progress-logs): one row per job order with its latest update,
 * the header counts, the job detail (stages, task counts, updates, evidence) and the update commands.
 */

interface ApiJobRow {
  jobOrderId: string;
  jobOrderNo: string;
  jobName: string;
  process?: string | null;
  stage?: string | null;
  task?: string | null;
  plannedStart?: string | null;
  plannedEnd?: string | null;
  progress: number;
  expectedProgress?: number | null;
  status: string;
  lastUpdate?: string | null;
  lastUpdatedBy?: string | null;
  assetId?: string | null;
  locationName?: string | null;
}

interface ApiUpdate {
  id: string;
  stage?: string | null;
  task?: string | null;
  progressPercentage: number;
  status: string;
  remarks?: string | null;
  timestamp?: string | null;
  updatedBy?: string | null;
  updateSource?: string | null;
  jobOrderNo?: string | null;
}

interface ApiAttachment {
  id: string;
  fileName: string;
  kind?: string | null;
  label?: string | null;
}

interface ApiDetail {
  jobOrderId: string;
  owner?: string | null;
  assetName?: string | null;
  location?: string | null;
  progress: number;
  status: string;
  lastUpdate?: string | null;
  stages: { name: string; percent: number; state: string }[];
  currentStage?: string | null;
  tasks: { done: number; inProgress: number; pending: number; total: number };
  entries: ApiUpdate[];
  attachments: ApiAttachment[];
}

export interface ProgressSummary {
  totalJobs: number;
  onTrack: number;
  inProgress: number;
  atRisk: number;
  delayed: number;
  onHold: number;
  completed: number;
  notStarted: number;
  overallProgress: number;
}

export interface ProgressOptions {
  processes: string[];
  stages: string[];
  defaultStage?: string | null;
  updateStatuses: LogStatus[];
  statuses: LogStatus[];
}

const state = (s: string): StageState => (s === 'done' || s === 'now' ? s : 'todo');
const round = (n: number | null | undefined) => Math.round(n ?? 0);

function toEntry(u: ApiUpdate): ProgressEntry {
  return {
    id: u.id, status: u.status, source: u.updateSource ?? '',
    at: localIso(u.timestamp), stage: u.stage ?? '', task: u.task ?? '', progress: round(u.progressPercentage), remarks: u.remarks ?? '', by: u.updatedBy ?? '',
  };
}

/** One update recorded against an asset (GET /asset/{assetId}). */
export type AssetProgressEntry = ProgressEntry & { jobOrderNo: string };

/** One event of the execution feed (GET /api/wip-progress). */
export interface ProgressFeedEvent {
  id: string;
  jobOrderNo: string | null;
  eventType: string | null;
  stageNo: number | null;
  stageName: string | null;
  fromState: string | null;
  toState: string | null;
  previousProgress: number | null;
  newProgress: number | null;
  quantity: number | null;
  source: string | null;
  deviceId: string | null;
  stationId: string | null;
  eventTime: string | null;
  performedBy: string | null;
  reason: string | null;
  remarks: string | null;
}

@Injectable({ providedIn: 'root' })
export class ProgressLogApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api/progress-logs`;

  /** GET /api/progress-logs: job rows (max page size 200). `stages` is the master stage list from filter-options. */
  list(stages: string[]): Observable<ProgressJob[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'lastUpdate').set('sortDir', 'desc');
    return this.http.get<{ items: ApiJobRow[] }>(this.base, { params }).pipe(map((r) => (r.items ?? []).map((row) => this.toJob(row, stages))));
  }

  summary(): Observable<ProgressSummary> {
    return this.http.get<ProgressSummary>(`${this.base}/summary`);
  }

  options(): Observable<ProgressOptions> {
    return this.http.get<ProgressOptions>(`${this.base}/filter-options`);
  }

  /** GET /jobs/{jobId}/detail merged over the list row. */
  detail(job: ProgressJob): Observable<ProgressJob> {
    return this.http.get<ApiDetail>(`${this.base}/jobs/${encodeURIComponent(job.uid)}/detail`).pipe(
      map((d) => {
        const stageNames = d.stages.length ? d.stages.map((s) => s.name) : job.stageNames;
        const current = d.currentStage ? stageNames.indexOf(d.currentStage) : -1;
        return {
          ...job,
          owner: d.owner ?? job.owner,
          asset: d.assetName ?? job.asset,
          location: d.location ?? job.location,
          progress: round(d.progress),
          status: d.status as LogStatus,
          lastUpdate: localIso(d.lastUpdate) || job.lastUpdate,
          stageNames,
          stagePct: d.stages.length ? d.stages.map((s) => round(s.percent)) : job.stagePct,
          stageStates: d.stages.length ? d.stages.map((s) => state(s.state)) : job.stageStates,
          stage: current >= 0 ? current : job.stage,
          stageName: d.currentStage ?? job.stageName,
          tasksDone: d.tasks?.done ?? 0,
          tasksInProgress: d.tasks?.inProgress ?? 0,
          tasksPending: d.tasks?.pending ?? 0,
          entries: (d.entries ?? []).map(toEntry),
          evidence: (d.attachments ?? []).map((a): Evidence => ({ kind: a.kind === 'video' ? 'video' : a.kind === 'document' ? 'document' : 'photo', label: a.label || a.fileName })),
        };
      }),
    );
  }

  /** POST /api/progress-logs: Add Progress Update. */
  addUpdate(body: { jobOrderId: string; stage?: string; task?: string; progressPercentage: number; status?: string; remarks: string }): Observable<unknown> {
    return this.http.post(this.base, body);
  }

  /** PATCH /jobs/{jobId}/status: an update at the job's current % with the new status. */
  setStatus(jobId: string, status: LogStatus): Observable<unknown> {
    return this.http.patch(`${this.base}/jobs/${encodeURIComponent(jobId)}/status`, { status });
  }

  /** POST /jobs/{jobId}/stages/complete (stage defaults to the current one). */
  completeStage(jobId: string, stage?: string): Observable<unknown> {
    return this.http.post(`${this.base}/jobs/${encodeURIComponent(jobId)}/stages/complete`, { stage: stage || null });
  }

  /** POST /jobs/{jobId}/attachments: evidence metadata (the file itself goes to the Media service). */
  addEvidence(jobId: string, file: { fileName: string; size: number; kind: string }): Observable<unknown> {
    return this.http.post(`${this.base}/jobs/${encodeURIComponent(jobId)}/attachments`, file);
  }

  /** PUT /{id}: edits a manual update (fields sent are changed; System / Device rows answer 409). */
  updateEntry(id: string, body: { stage: string; task: string; progressPercentage: number; status: string; remarks: string }): Observable<unknown> {
    return this.http.put(`${this.base}/${encodeURIComponent(id)}`, body);
  }

  /** DELETE /{id} */
  removeEntry(id: string): Observable<unknown> {
    return this.http.delete(`${this.base}/${encodeURIComponent(id)}`);
  }

  /** GET /asset/{assetId}: every update logged against the asset. */
  byAsset(assetId: string): Observable<AssetProgressEntry[]> {
    return this.http
      .get<ApiUpdate[]>(`${this.base}/asset/${encodeURIComponent(assetId)}`)
      .pipe(map((r) => (r ?? []).map((u) => ({ ...toEntry(u), jobOrderNo: u.jobOrderNo ?? '' })).sort((a, b) => b.at.localeCompare(a.at))));
  }

  /** GET /export: server CSV with the given filters. */
  exportCsv(f: Record<string, string>): Observable<Blob> {
    let params = new HttpParams().set('sortBy', 'lastUpdate').set('sortDir', 'desc');
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.base}/export`, { params, responseType: 'blob' });
  }

  /** GET /api/wip-progress?jobOrderId=: the job's execution events (state changes, progress, quantities), newest first. */
  feed(jobOrderId: string): Observable<ProgressFeedEvent[]> {
    const params = new HttpParams().set('jobOrderId', jobOrderId).set('page', 1).set('pageSize', 200);
    return this.http.get<{ items: ProgressFeedEvent[] }>(`${environment.wipApiUrl}api/wip-progress`, { params }).pipe(map((r) => r.items ?? []));
  }

  private toJob(r: ApiJobRow, stages: string[]): ProgressJob {
    const stageNames = r.stage && !stages.includes(r.stage) ? [...stages, r.stage] : stages;
    const stage = Math.max(0, r.stage ? stageNames.indexOf(r.stage) : 0);
    const progress = round(r.progress);
    // Until the detail is loaded, the strip is spread evenly from the overall %.
    const share = 100 / Math.max(1, stageNames.length);
    const stagePct = stageNames.map((_, i) => Math.max(0, Math.min(100, Math.round(((progress - i * share) / share) * 100))));
    return {
      uid: r.jobOrderId,
      code: r.jobOrderNo,
      title: r.jobName,
      process: r.process ?? '',
      asset: r.assetId ?? '',
      assetId: r.assetId ?? undefined,
      location: r.locationName ?? '',
      owner: '',
      stage,
      stageName: r.stage ?? stageNames[stage] ?? '',
      stageNames,
      stagePct,
      stageStates: stagePct.map((p, i) => (p >= 100 ? 'done' : i === stage ? 'now' : 'todo')),
      plannedStart: (r.plannedStart ?? '').slice(0, 10),
      plannedEnd: (r.plannedEnd ?? '').slice(0, 10),
      progress,
      status: r.status as LogStatus,
      lastUpdate: localIso(r.lastUpdate),
      tasksDone: 0,
      tasksInProgress: 0,
      tasksPending: 0,
      entries: [],
      evidence: [],
    };
  }
}
