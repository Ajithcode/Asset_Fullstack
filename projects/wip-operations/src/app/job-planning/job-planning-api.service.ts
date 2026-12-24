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
      source: src(b.source)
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
        .map((k) => ({ from: localIso(k.from), to: localIso(k.to), reason: k.reason === 'Leave' ? 'Leave' : 'Maintenance', ref: k.reference ?? '' }))
    }));

    const permits: PlanPermit[] = (o.permits ?? [])
      .filter((p) => !!p.validFrom && !!p.validTo)
      .map((p) => ({ id: p.permitNo, title: p.title ?? p.permitNo, validFrom: localIso(p.validFrom), validTo: localIso(p.validTo) }));

    return { workCenters: [...wcs.values()].sort((a, b) => a.code.localeCompare(b.code)), jobs: [...jobs.values()].sort((a, b) => a.code.localeCompare(b.code)), resources, permits, bars };
  }
}
