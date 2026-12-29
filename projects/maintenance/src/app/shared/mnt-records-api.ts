import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AuthService } from 'shared-ui';
import { MAINTENANCE_API, ResourceStore } from './maintenance-api';
import { MaintenanceAudit } from './maintenance.models';

/** /api/compliance-inspections (ComplianceInspectionResponse). `checklist` is a list of plain strings. */
export interface ComplianceInspectionDto extends MaintenanceAudit {
  inspectionId: string;
  assetId: string;
  assetName: string;
  inspectionType: string;
  checklist: string[] | null;
  inspectorName: string | null;
  result: string | null;
  nextInspectionDate: string | null;
}

/** /api/cost-tracking (CostTrackingResponse): one cost line per asset. */
export interface CostTrackingDto extends MaintenanceAudit {
  assetId: string;
  assetName: string;
  laborCost: number;
  sparePartsCost: number;
  totalMaintenanceCost: number;
  budgetAllocation: number;
  costPerAsset: number;
}

/** /api/downtime-tracking (DowntimeRecordResponse). `totalDowntime` is free text; an open record has no end. */
export interface DowntimeRecordDto extends MaintenanceAudit {
  assetId: string;
  assetName: string;
  downtimeStart: string | null;
  downtimeEnd: string | null;
  totalDowntime: string | null;
  reasonForDowntime: string | null;
  impactLevel: string | null;
}

/** /api/performance-metrics (PerformanceMetricResponse): reliability figures per asset. */
export interface PerformanceMetricDto extends MaintenanceAudit {
  assetId: string;
  assetName: string;
  mtbfHrs: number;
  mttrHrs: number;
  assetUptimePercent: number;
  maintenanceFrequency: string | null;
}

/** GET /api/maintenance-status?assetIds=a,b (AssetMaintenanceStatus). */
export interface AssetMaintenanceStatusDto {
  assetId: string;
  inMaintenance: boolean;
  inMaintenanceBecause: string | null;
  openWorkOrders: { id: string; workOrderId: string; title: string; status: string | null; priority: string; plannedStart: string | null; plannedEnd: string | null; dueDate: string | null }[];
  nextPmScheduleId: string | null;
  nextPmDue: string | null;
  lastMaintenanceDate: string | null;
}

/**
 * Compliance inspections, cost tracking, downtime and performance metrics of the Maintenance service, one store each
 * (list / create / update / delete), plus the single-record, per-asset and maintenance-status reads.
 */
@Injectable({ providedIn: 'root' })
export class MntRecordsApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  readonly compliance = new ResourceStore<ComplianceInspectionDto>(this.http, this.auth, 'compliance-inspections');
  readonly costs = new ResourceStore<CostTrackingDto>(this.http, this.auth, 'cost-tracking');
  readonly downtime = new ResourceStore<DowntimeRecordDto>(this.http, this.auth, 'downtime-tracking');
  readonly performance = new ResourceStore<PerformanceMetricDto>(this.http, this.auth, 'performance-metrics');

  /** GET /api/{resource}/{id} */
  get<T>(resource: string, id: string): Observable<T> {
    return this.http.get<T>(`${MAINTENANCE_API}${resource}/${encodeURIComponent(id)}`);
  }

  /** GET /api/{resource}/asset/{assetId} */
  byAsset<T>(resource: string, assetId: string): Observable<T[]> {
    return this.http.get<T[]>(`${MAINTENANCE_API}${resource}/asset/${encodeURIComponent(assetId)}`);
  }

  /** GET /api/maintenance-status?assetIds=… (at most 500 ids per call on the server). */
  status(assetIds: string[]): Observable<AssetMaintenanceStatusDto[]> {
    return this.http.get<AssetMaintenanceStatusDto[]>(`${MAINTENANCE_API}maintenance-status`, {
      params: new HttpParams().set('assetIds', assetIds.slice(0, 500).join(','))
    });
  }
}

/** "YYYY-MM-DD" of an API date, or ''. */
export function apiDay(value: string | null | undefined): string {
  return value ? value.slice(0, 10) : '';
}

/** API DateTime for a "YYYY-MM-DD" date input (local midnight), or null. */
export function dayToApi(day: string | null | undefined): string | null {
  return day ? new Date(`${day}T00:00`).toISOString() : null;
}
