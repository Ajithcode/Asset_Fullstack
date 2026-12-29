import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, forkJoin, map } from 'rxjs';
import { environment } from 'shared-ui';
import { localIso } from '../shared/wip-api.service';
import { BarStatus, PlanBar, PlanJob, PlanPermit, PlanResource } from './job-planning.data';

interface ResourceRefDto {
  id: string;
  name: string;
  kind: string;
  reference: string | null;
  role: string | null;
}

/** Row of GET /api/job-planning/schedule (bars) */
interface ScheduleBarDto {
  id: string;
  barNo: string;
  jobOrderId: string;
  jobOrderNo: string;
  jobName: string | null;
  workCenterCode: string;
  workCenterName: string | null;
  start: string;
  end: string;
  durationHours: number;
  status: string;
  resources: ResourceRefDto[];
  predecessorJobNo: string | null;
  permitNo: string | null;
  source: string;
  externalRef: string | null;
  remarks: string | null;
}

interface ScheduleDto {
  from: string;
  to: string;
  now: string;
  workCenters: { code: string; name: string; capacityHoursPerDay: number }[];
  bars: ScheduleBarDto[];
}

interface FormOptionsDto {
  jobs: { id: string; jobOrderNo: string; jobName: string; scheduled: boolean; estimatedHours: number | null }[];
  workCenters: { id: string; code: string; name: string; capacityHoursPerDay: number }[];
  resources: ResourceRefDto[];
  permits: { permitNo: string; title: string | null; validFrom: string | null; validTo: string | null; status: string | null }[];
}

interface ResourceBlockDto {
  id: string;
  resourceId: string;
  from: string;
  to: string;
  reason: string;
  reference: string | null;
}

/** GET /api/job-planning/summary for the planning window. */
export interface PlanSummary {
  from: string;
  to: string;
  scheduledJobs: number;
  inProgress: number;
  completed: number;
  unscheduledJobs: number;
  conflicts: number;
  jobsWithConflicts: number;
  reservedResources: number;
  utilizationPercent: number;
  loadHours: number;
  capacityHours: number;
}

/** Item of GET /api/job-planning/unscheduled */
export interface UnscheduledJob {
  id: string;
  jobOrderNo: string;
  jobName: string | null;
  workCenterId: string | null;
  priority: string | null;
  plannedStart: string | null;
  dueDate: string | null;
  estimatedHours: number | null;
  source: string;
  externalRef: string | null;
}

/** Body of PUT /api/job-planning/resource-blocks/{id} (SaveResourceBlockRequest); times local "YYYY-MM-DDTHH:mm". */
export interface ResourceBlockRequest {
  resourceId: string;
  from: string;
  to: string;
  reason: string;
  reference: string;
}

export interface PlanWorkCenter {
  code: string;
  name: string;
  capacity: number;
}

/** Planning job: the job order plus its id and estimated hours. */
export type ApiPlanJob = PlanJob & { id: string; estHours: number | null; scheduled: boolean };

export interface PlanData {
  workCenters: PlanWorkCenter[];
  jobs: ApiPlanJob[];
  resources: PlanResource[];
  permits: PlanPermit[];
  bars: PlanBar[];
}

export interface ScheduleRequest {
  jobOrderId: string;
  workCenterCode: string;
  /** Local "YYYY-MM-DDTHH:mm" */
  start: string;
  durationHours: number;
  resourceIds: string[];
  predecessorJobNo: string;
  permitNo: string;
  /** Kept on update: PUT /bars/{id} replaces remarks and external ref with what is sent. */
  remarks?: string;
  externalRef?: string;
}

const src = (s: string | null | undefined): 'FE' | 'EXT' => (s === 'EXT' ? 'EXT' : 'FE');
const toUtc = (local: string): string => new Date(local).toISOString();

/** WIP / Operations › Job Planning & Scheduling (/api/job-planning). */
@Injectable({ providedIn: 'root' })
export class JobPlanningApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/job-planning`;

  /** Everything the screen needs for the week starting at `weekStart` (local YYYY-MM-DD). */
  load(weekStart: string): Observable<PlanData> {
    const params = new HttpParams().set('from', weekStart).set('days', 7);
    return forkJoin({
      schedule: this.http.get<ScheduleDto>(`${this.url}/schedule`, { params }),
      options: this.http.get<FormOptionsDto>(`${this.url}/form-options`),
      blocks: this.http.get<ResourceBlockDto[]>(`${this.url}/resource-blocks`)
    }).pipe(map(({ schedule, options, blocks }) => this.toPlan(schedule, options, blocks ?? [])));
  }

  schedule(r: ScheduleRequest): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`${this.url}/bars`, {
      jobOrderId: r.jobOrderId,
      workCenterCode: r.workCenterCode,
      start: toUtc(r.start),
      durationHours: r.durationHours,
      resourceIds: r.resourceIds,
      predecessorJobNo: r.predecessorJobNo || null,
      permitNo: r.permitNo || null
    });
  }

  summary(weekStart: string): Observable<PlanSummary> {
    const params = new HttpParams().set('from', weekStart).set('days', 7);
    return this.http.get<PlanSummary>(`${this.url}/summary`, { params });
  }

  unscheduled(): Observable<UnscheduledJob[]> {
    return this.http.get<{ items: UnscheduledJob[] }>(`${this.url}/unscheduled`).pipe(map((r) => r?.items ?? []));
  }

  /** PUT /bars/{id} – the whole bar is replaced (resources, predecessor, permit, remarks). */
  updateBar(barId: string, r: ScheduleRequest): Observable<unknown> {
    return this.http.put(`${this.url}/bars/${encodeURIComponent(barId)}`, {
      jobOrderId: r.jobOrderId,
      workCenterCode: r.workCenterCode,
      start: toUtc(r.start),
      durationHours: r.durationHours,
      resourceIds: r.resourceIds,
      predecessorJobNo: r.predecessorJobNo || null,
      permitNo: r.permitNo || null,
      externalRef: r.externalRef || null,
      remarks: r.remarks || null
    });
  }

  updateBlock(blockId: string, r: ResourceBlockRequest): Observable<unknown> {
    return this.http.put(`${this.url}/resource-blocks/${encodeURIComponent(blockId)}`, this.blockBody(r));
  }

  /** POST /resource-blocks – same SaveResourceBlockRequest contract and validation as the update. */
  createBlock(r: ResourceBlockRequest): Observable<unknown> {
    return this.http.post(`${this.url}/resource-blocks`, this.blockBody(r));
  }

  deleteBlock(blockId: string): Observable<unknown> {
    return this.http.delete(`${this.url}/resource-blocks/${encodeURIComponent(blockId)}`);
  }

  private blockBody(r: ResourceBlockRequest) {
    return { resourceId: r.resourceId, from: toUtc(r.from), to: toUtc(r.to), reason: r.reason, reference: r.reference || null };
  }

  setCapacity(code: string, hoursPerDay: number): Observable<{ code: string; name: string; capacityHoursPerDay: number }> {
    return this.http.put<{ code: string; name: string; capacityHoursPerDay: number }>(`${this.url}/work-centers/${encodeURIComponent(code)}/capacity`, { hoursPerDay });
  }

  shift(barId: string, hours: number): Observable<unknown> {
    return this.http.post(`${this.url}/bars/${encodeURIComponent(barId)}/shift`, { hours });
  }

  unschedule(barId: string): Observable<unknown> {
    return this.http.delete(`${this.url}/bars/${encodeURIComponent(barId)}`);
  }

  private toPlan(s: ScheduleDto, o: FormOptionsDto, blocks: ResourceBlockDto[]): PlanData {
    const wcs = new Map<string, PlanWorkCenter>();
    for (const w of o.workCenters ?? []) wcs.set(w.code, { code: w.code, name: w.name, capacity: w.capacityHoursPerDay });
    for (const w of s.workCenters ?? []) if (!wcs.has(w.code)) wcs.set(w.code, { code: w.code, name: w.name, capacity: w.capacityHoursPerDay });

    const bars: PlanBar[] = (s.bars ?? []).map((b) => ({
      id: b.id,
      jobCode: b.jobOrderNo,
      workCenter: b.workCenterCode,
      start: localIso(b.start),
      dur: b.durationHours,
      status: b.status as BarStatus,
      resources: (b.resources ?? []).map((r) => r.id),
      pred: b.predecessorJobNo ?? '',
      permit: b.permitNo ?? '',
      source: src(b.source),
      extRef: b.externalRef ?? '',
      remarks: b.remarks ?? ''
    }));

    const jobs = new Map<string, ApiPlanJob>();
    for (const j of o.jobs ?? []) {
      jobs.set(j.jobOrderNo, { id: j.id, code: j.jobOrderNo, name: j.jobName, workCenter: '', source: 'FE', extRef: '', estHours: j.estimatedHours, scheduled: j.scheduled });
    }
    for (const b of s.bars ?? []) {
      const known = jobs.get(b.jobOrderNo);
      const job: ApiPlanJob = known ?? { id: b.jobOrderId, code: b.jobOrderNo, name: b.jobName ?? b.jobOrderNo, workCenter: '', source: 'FE', extRef: '', estHours: null, scheduled: true };
      jobs.set(b.jobOrderNo, { ...job, workCenter: b.workCenterCode, source: src(b.source), extRef: b.externalRef ?? '', scheduled: true });
    }

    const resources: PlanResource[] = (o.resources ?? []).map((r) => ({
      id: r.id,
      name: r.name,
      kind: r.kind === 'Operator' ? 'Operator' : 'Asset',
      ref: r.reference ?? '',
      role: r.role ?? '',
      blocks: blocks
        .filter((k) => k.resourceId === r.id)
        .map((k) => ({ id: k.id, from: localIso(k.from), to: localIso(k.to), reason: k.reason === 'Leave' ? 'Leave' : 'Maintenance', ref: k.reference ?? '' }))
    }));

    const permits: PlanPermit[] = (o.permits ?? [])
      .filter((p) => !!p.validFrom && !!p.validTo)
      .map((p) => ({ id: p.permitNo, title: p.title ?? p.permitNo, validFrom: localIso(p.validFrom), validTo: localIso(p.validTo) }));

    return { workCenters: [...wcs.values()].sort((a, b) => a.code.localeCompare(b.code)), jobs: [...jobs.values()].sort((a, b) => a.code.localeCompare(b.code)), resources, permits, bars };
  }
}
