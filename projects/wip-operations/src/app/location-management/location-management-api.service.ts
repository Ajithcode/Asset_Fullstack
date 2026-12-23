import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { Criticality, LocationLevel, LocationRecord, LocationStatus } from './location.model';

/** Location Master API of the WIP service (port 5440): /api/location-masters. */

/** LocationResponse (camelCase JSON) */
interface LocationDto {
  id: string;
  locationCode: string;
  locationName: string | null;
  level: string;
  parentId: string | null;
  parentCode: string | null;
  site: string | null;
  locationType: string | null;
  department: string | null;
  areaSqm: number;
  capacity: number;
  description: string | null;
  totalAssets: number;
  openJobs: number;
  status: string;
  layoutType: string | null;
  environment: string | null;
  criticality: string | null;
  operationHours: string | null;
  allowJobExecution: boolean;
  trackMaterialConsumption: boolean;
  applicableForInspection: boolean;
  restrictedAccess: boolean;
  resourceCount: number;
  utilizationPercent: number | null;
}

/** LocationSummaryResponse */
export interface LocationSummary {
  total: number;
  sites: number;
  buildings: number;
  floors: number;
  zones: number;
  active: number;
  inactive: number;
}

/** Body of POST /api/location-masters and PUT /api/location-masters/{id} (SaveLocationRequest) */
interface SaveLocationRequest {
  name: string;
  level: string;
  parentId: string | null;
  type: string;
  department: string;
  areaSqm: number;
  capacity: number;
  description: string | null;
  status: string;
  layoutType: string;
  environment: string;
  criticality: string;
  operationHours: string;
  allowJobExecution: boolean;
  trackMaterialConsumption: boolean;
  applicableForInspection: boolean;
  restrictedAccess: boolean;
}

function toRecord(d: LocationDto): LocationRecord {
  return {
    id: d.id,
    code: d.locationCode,
    name: d.locationName ?? d.locationCode,
    level: d.level as LocationLevel,
    parent: d.parentCode ?? '',
    site: d.site ?? '',
    type: d.locationType ?? '',
    department: d.department ?? '',
    totalAssets: d.totalAssets ?? 0,
    openJobs: d.openJobs ?? 0,
    status: (d.status === 'Inactive' ? 'Inactive' : 'Active') as LocationStatus,
    description: d.description ?? '',
    area: d.areaSqm ?? 0,
    capacity: d.capacity ?? 0,
    layout: d.layoutType ?? '',
    environment: d.environment ?? '',
    criticality: (d.criticality ?? 'Medium') as Criticality,
    operationHours: d.operationHours ?? '',
    allowJobExecution: d.allowJobExecution,
    trackMaterial: d.trackMaterialConsumption,
    applicableInspection: d.applicableForInspection,
    restricted: d.restrictedAccess,
    activeJobs: d.openJobs ?? 0,
    resources: d.resourceCount ?? 0,
    utilization: Math.round(d.utilizationPercent ?? 0),
  };
}

@Injectable({ providedIn: 'root' })
export class LocationManagementApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/location-masters`;

  /** All locations (the API's page limit is 200). */
  list(): Observable<LocationRecord[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 200).set('sortBy', 'locationCode');
    return this.http.get<{ items: LocationDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(toRecord)));
  }

  summary(): Observable<LocationSummary> {
    return this.http.get<LocationSummary>(`${this.url}/summary`);
  }

  /** Locations get their code from the API (LOC-…); `parentId` is the parent's API id. */
  create(r: LocationRecord, parentId: string | null): Observable<LocationRecord> {
    return this.http.post<LocationDto>(this.url, this.body(r, parentId)).pipe(map(toRecord));
  }

  update(r: LocationRecord, parentId: string | null): Observable<LocationRecord> {
    return this.http.put<LocationDto>(`${this.url}/${encodeURIComponent(r.id!)}`, this.body(r, parentId)).pipe(map(toRecord));
  }

  duplicate(r: LocationRecord): Observable<LocationRecord> {
    return this.http.post<LocationDto>(`${this.url}/${encodeURIComponent(r.id!)}/duplicate`, { name: `${r.name} (Copy)` }).pipe(map(toRecord));
  }

  remove(r: LocationRecord): Observable<unknown> {
    return this.http.delete(`${this.url}/${encodeURIComponent(r.id!)}`);
  }

  private body(r: LocationRecord, parentId: string | null): SaveLocationRequest {
    return {
      name: r.name.trim(),
      level: r.level,
      parentId,
      type: r.type,
      department: r.department,
      areaSqm: Number(r.area) || 0,
      capacity: Number(r.capacity) || 0,
      description: r.description?.trim() || null,
      status: r.status,
      layoutType: r.layout,
      environment: r.environment,
      criticality: r.criticality,
      operationHours: r.operationHours,
      allowJobExecution: r.allowJobExecution,
      trackMaterialConsumption: r.trackMaterial,
      applicableForInspection: r.applicableInspection,
      restrictedAccess: r.restricted,
    };
  }
}
