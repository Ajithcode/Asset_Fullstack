import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { Allocation, Availability, Certification, DayState, ResourceRecord, ResourceType } from './resource.model';

/**
 * Resource Master API of the WIP service (port 5440): /api/resource-masters (+ /{id}/schedule and /{id}/allocations
 * from the resource schedule endpoints).
 */

/** ResourceMasterResponse (camelCase JSON) */
interface ResourceDto {
  id: string;
  resourceId: string;
  resourceName: string;
  resourceType: string | null;
  category: string | null;
  roleSkill: string | null;
  skillSet: string[] | null;
  departmentName: string | null;
  locationId: string | null;
  locationName: string | null;
  hourlyRate: number | null;
  availability: string | null;
  utilizationPercent: number;
  contactNumber: string | null;
  email: string | null;
  status: string | null;
  reportingToId: string | null;
  reportingToName: string | null;
  costType: string | null;
  overtimeRate: number | null;
  costCenter: string | null;
  certifications: { name: string; number: string | null; validUntil: string | null; status: string }[] | null;
}

/** GET /api/resource-masters/filter-options */
export interface ResourceOptions {
  resourceTypes: string[];
  categories: string[];
  departments: string[];
  locations: string[];
  availabilities: string[];
  costTypes: string[];
  reportingTo: { id: string; resourceId: string; resourceName: string; roleSkill: string | null }[];
}

const DEFAULT_SCHEDULE: DayState[] = ['Available', 'Available', 'Available', 'Available', 'Available', 'Available', 'Available'];

/** The strip shows three states; leave and maintenance both block the day. */
function toDayState(s: string | null): DayState {
  const v = (s ?? '').toLowerCase();
  if (v.includes('leave') || v.includes('maint') || v.includes('unavail')) return 'On Leave';
  if (v.includes('assign') || v.includes('job') || v.includes('use')) return 'Assigned';
  return 'Available';
}

function toRecord(d: ResourceDto): ResourceRecord {
  return {
    id: d.id,
    code: d.resourceId,
    name: d.resourceName,
    type: (d.resourceType ?? 'Person') as ResourceType,
    category: d.category ?? '',
    role: d.roleSkill ?? '',
    department: d.departmentName ?? '',
    location: d.locationName ?? '',
    reportingTo: d.reportingToName ?? '',
    contact: d.contactNumber ?? '',
    email: d.email ?? '',
    status: d.status === 'Inactive' ? 'Inactive' : 'Active',
    availability: (d.availability ?? 'Available') as Availability,
    utilization: Math.round(d.utilizationPercent ?? 0),
    skills: d.skillSet ?? [],
    certifications: (d.certifications ?? []).map(
      (c): Certification => ({ name: c.name, number: c.number ?? '', validUntil: c.validUntil ?? '', status: (c.status as Certification['status']) ?? 'Valid' }),
    ),
    schedule: [...DEFAULT_SCHEDULE],
    allocations: [],
    // Hours / efficiency are not returned by the resource API.
    assignedHours: 0,
    availableHours: 0,
    productiveHours: 0,
    efficiency: 0,
    costType: d.costType ?? '',
    hourlyRate: d.hourlyRate ?? 0,
    overtimeRate: d.overtimeRate ?? 0,
    costCenter: d.costCenter ?? '',
  };
}

@Injectable({ providedIn: 'root' })
export class ResourcesApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/resource-masters`;

  /** All resources (the API's page limit is 200). */
  list(): Observable<ResourceRecord[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'resourceId');
    return this.http.get<{ items: ResourceDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(toRecord)));
  }

  options(): Observable<ResourceOptions> {
    return this.http.get<Partial<ResourceOptions>>(`${this.url}/filter-options`).pipe(
      map((o) => ({
        resourceTypes: o.resourceTypes ?? [],
        categories: o.categories ?? [],
        departments: o.departments ?? [],
        locations: o.locations ?? [],
        availabilities: o.availabilities ?? [],
        costTypes: o.costTypes ?? [],
        reportingTo: o.reportingTo ?? [],
      })),
    );
  }

  /** Seven-day schedule strip starting today (GET /{id}/schedule). */
  schedule(id: string): Observable<DayState[]> {
    const params = new HttpParams().set('days', 7);
    return this.http
      .get<{ schedule: { state: string }[] }>(`${this.url}/${encodeURIComponent(id)}/schedule`, { params })
      .pipe(map((r) => (r.schedule ?? []).map((s) => toDayState(s.state))));
  }

  /** Open job allocations (GET /{id}/allocations). */
  allocations(id: string): Observable<Allocation[]> {
    return this.http
      .get<{ jobOrderNo: string | null; task: string | null; allocationPercent: number; plannedStart: string | null; plannedEnd: string | null }[]>(
        `${this.url}/${encodeURIComponent(id)}/allocations`,
      )
      .pipe(
        map((rows) =>
          (rows ?? []).map((a) => ({
            job: a.jobOrderNo ?? '—',
            task: a.task ?? '—',
            start: a.plannedStart ?? '',
            end: a.plannedEnd ?? '',
            allocation: a.allocationPercent ?? 0,
          })),
        ),
      );
  }

  /** Resources get their ID from the API (RES-…). */
  create(r: ResourceRecord, reportingToId: string | null): Observable<ResourceRecord> {
    return this.http.post<ResourceDto>(this.url, this.body(r, reportingToId, true)).pipe(map(toRecord));
  }

  update(r: ResourceRecord, reportingToId: string | null): Observable<ResourceRecord> {
    return this.http.put<ResourceDto>(`${this.url}/${encodeURIComponent(r.id!)}`, this.body(r, reportingToId, false)).pipe(map(toRecord));
  }

  setAvailability(r: ResourceRecord, availability: Availability): Observable<ResourceRecord> {
    return this.http
      .patch<ResourceDto>(`${this.url}/${encodeURIComponent(r.id!)}/availability`, { availability, utilizationPercent: null, userName: null })
      .pipe(map(toRecord));
  }

  private body(r: ResourceRecord, reportingToId: string | null, isNew: boolean) {
    return {
      resourceId: isNew ? null : r.code,
      resourceName: r.name.trim(),
      resourceType: r.type,
      category: r.category,
      roleSkill: r.role.trim() || null,
      skillSet: r.skills,
      departmentId: null,
      departmentName: r.department || null,
      locationId: null,
      locationName: r.location || null,
      hourlyRate: Number(r.hourlyRate) || 0,
      availability: r.availability,
      utilizationPercent: r.utilization,
      employeeId: null,
      assetId: null,
      assetName: null,
      contactNumber: r.contact || null,
      email: r.email || null,
      shiftId: null,
      certificationDetails: null,
      description: null,
      status: r.status,
      clientId: null,
      tenantId: null,
      userName: null,
      reportingToId,
      reportingToName: r.reportingTo || null,
      costType: r.costType || null,
      overtimeRate: Number(r.overtimeRate) || 0,
      costCenter: r.costCenter || null,
      certifications: r.certifications.map((c) => ({ name: c.name, number: c.number || null, validUntil: c.validUntil || null })),
    };
  }
}
