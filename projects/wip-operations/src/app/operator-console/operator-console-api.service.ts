import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';

/** Row of GET /api/work-centers/stations */
export interface ConsoleStation {
  workCenterId: string;
  workCenterCode: string;
  workCenterName: string;
  productionLine: string | null;
  stationCode: string;
  stationName: string | null;
  isActive: boolean;
}

/** Row of GET /api/operator-console/stations/{stationId}/jobs */
export interface ConsoleStationJob {
  jobOrderId: string;
  jobOrderNo: string;
  jobName: string;
  lifecycle: string;
  stageNo: number;
  stageName: string;
  stageStatus: string;
  plannedQuantity: number | null;
  goodQuantity: number | null;
}

/** GET /api/operator-console/jobs/{id} (fields the console shows) */
export interface ConsoleJob {
  jobOrderId: string;
  jobOrderNo: string;
  jobName: string;
  productCode: string | null;
  productName: string | null;
  batchNo: string | null;
  lifecycle: string;
  quantities: { planned: number | null; good: number | null; rejected: number | null; rework: number | null; scrap: number | null; uom: string | null };
  currentStage: {
    stageNo: number;
    stageName: string;
    status: string;
    remarks: string | null;
    /** Task instances of the current stage (JobTaskInstance); done when completedAt is set */
    tasks: { id: string; taskName: string; sequence?: number; isMandatory?: boolean; requiresEvidence?: boolean; completedAt?: string | null }[];
  } | null;
  actions: { canStart: boolean; canComplete: boolean; canRecord: boolean; canHold: boolean; canResume: boolean };
}

export interface ConsoleMaterial {
  code: string;
  name: string;
  batch: string | null;
  uom: string | null;
  issued: number;
  consumed: number;
}

export interface ConsoleEventDto {
  time: string;
  text: string;
  eventType: string;
  source: string | null;
  stationId: string | null;
  jobOrderNo: string | null;
}

export interface ConsoleOptions {
  rejectReasons: string[];
  issueTypes: { value: string; label: string }[];
  holdReasons: string[];
}

export interface ConsoleScanResult {
  registered: boolean;
  item: { id: string; wipItemNo: string | null; carrierId: string | null; currentStageName: string | null } | null;
  warnings: string[];
}

export interface OutputRequest {
  stageNo: number | null;
  good: number;
  reject: number;
  rework: number;
  rejectReason: string;
}

export interface ConsumeRequest {
  code: string;
  name: string;
  qty: number;
  uom: string;
  stageNo: number | null;
  batch: string;
  issued: boolean;
}

/** Job Execution / Operator Console (/api/operator-console) plus the station list (/api/work-centers/stations). */
@Injectable({ providedIn: 'root' })
export class OperatorConsoleApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api`;
  private readonly url = `${this.base}/operator-console`;

  stations(): Observable<ConsoleStation[]> {
    return this.http.get<ConsoleStation[]>(`${this.base}/work-centers/stations`).pipe(map((list) => (list ?? []).filter((s) => s.isActive !== false)));
  }

  options(): Observable<ConsoleOptions> {
    return this.http.get<ConsoleOptions>(`${this.url}/options`);
  }

  stationJobs(stationId: string): Observable<ConsoleStationJob[]> {
    return this.http.get<{ jobs: ConsoleStationJob[] }>(`${this.url}/stations/${encodeURIComponent(stationId)}/jobs`).pipe(map((r) => r?.jobs ?? []));
  }

  job(id: string, stationId: string): Observable<ConsoleJob> {
    return this.http.get<ConsoleJob>(`${this.url}/jobs/${encodeURIComponent(id)}`, { params: new HttpParams().set('stationId', stationId) });
  }

  materials(id: string): Observable<ConsoleMaterial[]> {
    return this.http.get<ConsoleMaterial[]>(`${this.url}/jobs/${encodeURIComponent(id)}/materials`);
  }

  events(stationId: string, limit = 10): Observable<ConsoleEventDto[]> {
    return this.http.get<ConsoleEventDto[]>(`${this.url}/stations/${encodeURIComponent(stationId)}/events`, { params: new HttpParams().set('limit', limit) });
  }

  start(id: string, stageNo: number): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/stages/${stageNo}/start`, {});
  }

  /** Output is recorded separately (POST /output), so the stage is completed without quantities. */
  complete(id: string, stageNo: number): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/stages/${stageNo}/complete`, { passed: true });
  }

  /** POST /jobs/{id}/tasks/{taskId}/complete: ticks (or un-ticks) a task of the running stage. */
  completeTask(id: string, taskId: string, completed: boolean): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/tasks/${encodeURIComponent(taskId)}/complete`, {
      completed,
      evidenceUrls: null,
      result: null,
      remarks: null,
    });
  }

  scan(id: string, identifier: string, stageNo: number | null, stationId: string): Observable<ConsoleScanResult> {
    return this.http.post<ConsoleScanResult>(`${this.url}/jobs/${encodeURIComponent(id)}/scan`, { identifier, stageNo, stationId });
  }

  output(id: string, r: OutputRequest): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/output`, {
      stageNo: r.stageNo,
      goodQuantity: r.good,
      rejectQuantity: r.reject,
      reworkQuantity: r.rework,
      scrapQuantity: 0,
      rejectReasons: r.reject && r.rejectReason ? [r.rejectReason] : []
    });
  }

  consume(id: string, r: ConsumeRequest): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/consume`, {
      itemCode: r.code,
      itemName: r.name,
      quantity: r.qty,
      unit: r.uom || null,
      stageNo: r.stageNo,
      batchNo: r.batch || null,
      stockDeductedAtIssue: r.issued
    });
  }

  issue(id: string, issueType: string, text: string, stageNo: number | null): Observable<{ issueId?: string }> {
    return this.http.post<{ issueId?: string }>(`${this.url}/jobs/${encodeURIComponent(id)}/issues`, { title: text, issueType, description: text, stageNo });
  }

  hold(id: string, reason: string): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/hold`, { reason });
  }

  resume(id: string): Observable<unknown> {
    return this.http.post(`${this.url}/jobs/${encodeURIComponent(id)}/resume`, {});
  }
}
