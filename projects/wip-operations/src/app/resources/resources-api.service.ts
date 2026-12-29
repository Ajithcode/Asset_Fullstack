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
  assetId: string | null;
  assetName: string | null;
}

/** GET /api/resource-masters/summary (ResourceMasterSummary) */
export interface ResourceSummary {
  total: number;
  active: number;
  inactive: number;
  onLeave: number;
  onJob: number;
  inMaintenance: number;
  byType: Record<string, number>;
  byAvailability: Record<string, number>;
}

/** GET /api/resource-masters/{id}/leaves row (leave / maintenance block). */
export interface ResourceLeave {
  id: string;
  from: string;
  to: string;
  reason: string | null;
  reference: string | null;
  days?: number;
}

/** POST /api/resource-masters/{id}/leaves (ResourceLeaveRequest) */
export interface ResourceLeaveRequest {
  from: string;
  to: string;
  reason: string | null;
  reference: string | null;
}

/** 201 of POST /{id}/leaves: the block plus open allocations it overlaps. */
export interface ResourceLeaveCreated extends ResourceLeave {
  conflictingAllocations: { id: string; jobOrderNo: string | null; plannedStart: string; plannedEnd: string }[];
  warning: string | null;
}

/** ResourceAllocation entity as returned by /api/resource-allocations. */
export interface ResourceAllocationRow {
  id: string;
  resourceMasterId: string;
  resourceName: string | null;
  jobOrderId: string;
  jobOrderNo: string | null;
  stageNo: number | null;
  taskName: string | null;
  allocationPercent: number;
  plannedStart: string;
  plannedEnd: string;
  actualStart: string | null;
  actualEnd: string | null;
  productiveHours: number | null;
  idleHours: number | null;
  remarks: string | null;
  status: string | null;
}

/** POST /api/resource-allocations (AllocationRequest) */
export interface ResourceAllocationRequest {
  resourceMasterId: string;
  jobOrderId: string;
  stageNo: number | null;
  plannedStart: string;
  plannedEnd: string;
  substituteForId: string | null;
  substitutionReason: string | null;
  conflictOverrideReason: string | null;
  remarks: string | null;
  taskName: string | null;
  allocationPercent: number | null;
}

/** PATCH /api/resource-allocations/{id}/actual (AllocationActualRequest) */
export interface AllocationActualRequest {
  actualStart: string | null;
  actualEnd: string | null;
  productiveHours: number | null;
  idleHours: number | null;
  remarks: string | null;
}

type AllocationRef = { id: string; jobOrderNo: string | null; plannedStart: string; plannedEnd: string };

/** GET /api/resource-allocations/conflicts row: two open allocations of one resource that overlap. */
export interface AllocationConflict {
  resourceId: string;
  resourceName: string | null;
  first: AllocationRef;
  second: AllocationRef;
}

/** GET /api/resource-allocations/utilization row. */
export interface ResourceUtilization {
  id: string;
  resourceId: string;
  resourceName: string;
  kind: string | null;
  availabilityStatus: string | null;
  availableHours: number;
  plannedHours: number;
  productiveHours: number;
  idleHours: number;
  plannedUtilization: number | null;
  utilization: number | null;
  efficiency: number | null;
  cost: number;
  allocations: number;
}

export interface UtilizationReport {
  from: string;
  to: string;
  formula: string;
  efficiencyFormula: string;
  resources: ResourceUtilization[];
}

/** WipAllocationResponse: an asset allocated to a job / project (/api/wip-allocations). */
export interface AssetAllocation {
  id: string;
  allocationNumber: string;
  assetId: string;
  assetName: string | null;
  jobId: string | null;
  projectId: string | null;
  workOrderRef: string | null;
  purpose: string | null;
  allocatedFrom: string;
  allocatedTo: string | null;
  status: string | null;
  releasedAt: string | null;
  releasedBy: string | null;
  releaseRemarks: string | null;
  createdAt: string | null;
  createdBy: string | null;
}

/** POST /api/wip-allocations (CreateWipAllocationRequest); JobId is the job order number. */
export interface AssetAllocationRequest {
  assetId: string;
  assetName: string | null;
  jobId: string | null;
  projectId: string | null;
  workOrderRef: string | null;
  purpose: string | null;
  allocatedFrom: string | null;
  allocatedTo: string | null;
  clientId: null;
}

/** PUT /api/wip-allocations/{id} (UpdateWipAllocationRequest) */
export interface AssetAllocationUpdate {
  allocatedFrom: string | null;
  allocatedTo: string | null;
  purpose: string | null;
  workOrderRef: string | null;
}

/** Filters the server export applies (same names as the list query). */
export interface ResourceExportFilters {
  search: string;
  type: string;
  category: string;
  availability: string;
  location: string;
  status: string;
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
    assetId: d.assetId ?? '',
    assetName: d.assetName ?? '',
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

  /** One resource as stored now (GET /{id}). */
  get(id: string): Observable<ResourceRecord> {
    return this.http.get<ResourceDto>(`${this.url}/${encodeURIComponent(id)}`).pipe(map(toRecord));
  }

  /** Active / Inactive (PATCH /{id}/status, UpdateResourceStatusRequest). */
  setStatus(id: string, status: 'Active' | 'Inactive'): Observable<ResourceRecord> {
    return this.http.patch<ResourceDto>(`${this.url}/${encodeURIComponent(id)}/status`, { status, userName: null }).pipe(map(toRecord));
  }

  /** Copy with a new ID (POST /{id}/duplicate); a blank name gives "<name> (Copy)". */
  duplicate(id: string, resourceName: string | null): Observable<ResourceRecord> {
    return this.http.post<ResourceDto>(`${this.url}/${encodeURIComponent(id)}/duplicate`, { resourceName, userName: null }).pipe(map(toRecord));
  }

  /** Soft-deletes several resources (POST /bulk-delete, BulkDeleteResourcesRequest); returns how many. */
  bulkDelete(ids: string[]): Observable<number> {
    return this.http.post<{ deleted: number }>(`${this.url}/bulk-delete`, { ids, userName: null }).pipe(map((r) => r.deleted ?? 0));
  }

  /** Header counts (GET /summary). */
  summary(): Observable<ResourceSummary> {
    return this.http.get<ResourceSummary>(`${this.url}/summary`);
  }

  /** The ID the next new resource will get (GET /next-id). */
  nextId(): Observable<string> {
    return this.http.get<{ resourceId: string }>(`${this.url}/next-id`).pipe(map((r) => r.resourceId));
  }

  /** Server CSV of the resources matching the filters (GET /export). */
  exportCsv(f: ResourceExportFilters): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  /** Resources standing for one asset (GET /asset/{assetId}). */
  byAsset(assetId: string): Observable<ResourceRecord[]> {
    return this.http.get<ResourceDto[]>(`${this.url}/asset/${encodeURIComponent(assetId)}`).pipe(map((rows) => (rows ?? []).map(toRecord)));
  }

  remove(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${encodeURIComponent(id)}`);
  }

  // ----- leave / maintenance blocks (resource schedule endpoints)

  leaves(id: string, upcomingOnly: boolean): Observable<ResourceLeave[]> {
    const params = new HttpParams().set('upcomingOnly', upcomingOnly);
    return this.http.get<ResourceLeave[]>(`${this.url}/${encodeURIComponent(id)}/leaves`, { params });
  }

  addLeave(id: string, body: ResourceLeaveRequest): Observable<ResourceLeaveCreated> {
    return this.http.post<ResourceLeaveCreated>(`${this.url}/${encodeURIComponent(id)}/leaves`, body);
  }

  removeLeave(id: string, leaveId: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${encodeURIComponent(id)}/leaves/${encodeURIComponent(leaveId)}`);
  }

  // ----- job allocations (/api/resource-allocations)

  private readonly allocUrl = `${environment.wipApiUrl}api/resource-allocations`;

  jobAllocations(resourceMasterId: string): Observable<ResourceAllocationRow[]> {
    return this.http.get<ResourceAllocationRow[]>(this.allocUrl, { params: new HttpParams().set('resourceId', resourceMasterId) });
  }

  allocate(body: ResourceAllocationRequest): Observable<ResourceAllocationRow> {
    return this.http.post<ResourceAllocationRow>(this.allocUrl, body);
  }

  /** Overlapping open allocations across all resources. */
  conflicts(): Observable<AllocationConflict[]> {
    return this.http.get<AllocationConflict[]>(`${this.allocUrl}/conflicts`);
  }

  utilization(resourceId: string, from: string, to: string): Observable<UtilizationReport> {
    const params = new HttpParams().set('resourceId', resourceId).set('from', from).set('to', to);
    return this.http.get<UtilizationReport>(`${this.allocUrl}/utilization`, { params });
  }

  recordActual(id: string, body: AllocationActualRequest): Observable<ResourceAllocationRow> {
    return this.http.patch<ResourceAllocationRow>(`${this.allocUrl}/${encodeURIComponent(id)}/actual`, body);
  }

  releaseAllocation(id: string): Observable<ResourceAllocationRow> {
    return this.http.post<ResourceAllocationRow>(`${this.allocUrl}/${encodeURIComponent(id)}/release`, {});
  }

  cancelAllocation(id: string): Observable<ResourceAllocationRow> {
    return this.http.post<ResourceAllocationRow>(`${this.allocUrl}/${encodeURIComponent(id)}/cancel`, {});
  }

  // ----- asset allocations (/api/wip-allocations) for a resource that stands for an asset

  private readonly assetAllocUrl = `${environment.wipApiUrl}api/wip-allocations`;

  assetAllocations(assetId: string): Observable<AssetAllocation[]> {
    return this.http.get<AssetAllocation[]>(this.assetAllocUrl, { params: new HttpParams().set('assetId', assetId) });
  }

  activeAssetAllocations(assetId: string): Observable<AssetAllocation[]> {
    return this.http.get<AssetAllocation[]>(`${this.assetAllocUrl}/asset/${encodeURIComponent(assetId)}/active`);
  }

  assetAllocation(id: string): Observable<AssetAllocation> {
    return this.http.get<AssetAllocation>(`${this.assetAllocUrl}/${encodeURIComponent(id)}`);
  }

  createAssetAllocation(body: AssetAllocationRequest): Observable<AssetAllocation> {
    return this.http.post<AssetAllocation>(this.assetAllocUrl, body);
  }

  updateAssetAllocation(id: string, body: AssetAllocationUpdate): Observable<AssetAllocation> {
    return this.http.put<AssetAllocation>(`${this.assetAllocUrl}/${encodeURIComponent(id)}`, body);
  }

  releaseAssetAllocation(id: string, remarks: string | null): Observable<AssetAllocation> {
    return this.http.post<AssetAllocation>(`${this.assetAllocUrl}/${encodeURIComponent(id)}/release`, { releasedAt: null, remarks });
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
