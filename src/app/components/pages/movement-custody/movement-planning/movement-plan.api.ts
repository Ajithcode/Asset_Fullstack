import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { MC_API, mcParams } from '../mc-api';
import { MovementAsset } from '../movement-request/asset-movement.api';

/*
 * Movement Planning of the Movement & Custody service (/api/movement-plans). Interfaces mirror
 * A360.MovementCustody.Api Contracts/MovementPlanContracts.cs and Domain/Entities/MovementPlan.cs (JSON camelCase).
 */

/** Draft, Planned, Converted, Completed, Rejected or Cancelled (GET options → statuses). */
export type PlanStatus = 'Draft' | 'Planned' | 'Converted' | 'Completed' | 'Rejected' | 'Cancelled';

export interface PlanLocation {
  siteId?: string | null;
  siteName?: string | null;
  buildingId?: string | null;
  buildingName?: string | null;
  floorId?: string | null;
  floorName?: string | null;
  zoneId?: string | null;
  zoneName?: string | null;
  /** "Site › Building › Floor › Zone", built on the server. */
  locationPath: string;
}
export interface PlanVehicle { assetId: string; assetCode?: string | null; name?: string | null; registration?: string | null; assetType?: string | null; }
export interface PlanPerson { userId?: string | null; name: string; count: number; }

export interface MovementPlan {
  id: string;
  planNumber: string;
  title: string;
  status: PlanStatus | string;
  planType: string;
  transportMode: string;
  fromLocation: PlanLocation;
  toLocation: PlanLocation;
  plannedStart: string;
  plannedEnd: string;
  durationDays: number;
  vehicle?: PlanVehicle | null;
  driver?: PlanPerson | null;
  crew: PlanPerson[];
  crewSize: number;
  estimatedCost: number;
  currency: string;
  assets: MovementAsset[];
  notes?: string | null;
  readyToConvert: boolean;
  missingForConversion: string[];
  movementId?: string | null;
  movementNumber?: string | null;
  movementType?: string | null;
  movementStatus?: string | null;
  plannedBy?: string | null;
  plannedAt?: string | null;
  convertedBy?: string | null;
  convertedAt?: string | null;
  completedAt?: string | null;
  cancelledAt?: string | null;
  cancelReason?: string | null;
  createdBy?: string | null;
  createdAt?: string | null;
  updatedAt?: string | null;
}

/** POST (create) and PUT (edit). saveAs: Draft or Planned (default); Planned refuses plans with conflicts (409). */
export interface MovementPlanRequest {
  title?: string | null;
  planType?: string | null;
  transportMode?: string | null;
  fromSiteId?: string | null;
  fromLocation?: string | null;
  toSiteId?: string | null;
  toLocation?: string | null;
  plannedStart?: string | null;
  plannedEnd?: string | null;
  vehicleId?: string | null;
  driverId?: string | null;
  /** Comma separated, e.g. "Sanjay Patil, Riggers ×2". */
  crew?: string | null;
  estimatedCost?: number | null;
  assetIds?: string[] | null;
  notes?: string | null;
  saveAs?: 'Draft' | 'Planned' | null;
  clientId?: string | null;
}

/** kind: Asset, Vehicle, Driver or Crew. reference: the plan / movement / booking that clashes. */
export interface PlanConflict { kind: string; subject: string; message: string; reference?: string | null; }
export interface PlanConflictsResponse { hasConflicts: boolean; conflicts: PlanConflict[]; }

export interface MovementPlanOptions {
  planTypes: string[];
  transportModes: string[];
  modesNeedingVehicle: string[];
  statuses: string[];
  movementTypeByPlanType: Record<string, string>;
  vehicleCategories: string[];
  currency: string;
  maxDurationDays: number;
}

export interface MovementPlanSummary {
  days: number;
  plannedNext: number;
  estimatedCostActive: number;
  currency: string;
  convertedToRequests: number;
  completed: number;
  byStatus: Record<string, number>;
}

export interface PlanCalendarEvent {
  id: string; planNumber: string; title: string; status: string; planType: string; start: string; end: string;
  fromLabel: string; toLabel: string; assetCount: number; vehicleName?: string | null; driverName?: string | null;
}

export interface PlanLocationOption { kind: string; id: string; code?: string | null; path: string; buildingName?: string | null; floorName?: string | null; }
export interface PlanVehicleOption {
  id: string; code: string; name?: string | null; tag?: string | null; assetType?: string | null; status?: string | null; available: boolean; conflicts: string[];
}
export interface PlanDriverOption { userId: string; name: string; department?: string | null; jobTitle?: string | null; available: boolean; bookedOn?: string | null; }

/** A site of Master Data for the Site filter and the From / To Site fields. */
export interface PlanSite { id: string; code?: string | null; name: string; }

export interface MovementPlanQuery { search?: string; status?: string; planType?: string; siteId?: string; from?: string; to?: string; }
export interface ResourceQuery { search?: string; from?: string; to?: string; excludePlanId?: string; limit?: number; }

@Injectable({ providedIn: 'root' })
export class MovementPlanApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}movement-plans`;
  private readonly masterUrl = `${environment.assetMasterDataApiUrl}api/master-data`;

  list(q: MovementPlanQuery = {}): Observable<MovementPlan[]> {
    return this.http.get<MovementPlan[]>(this.base, { params: mcParams({ ...q }) });
  }
  get(id: string): Observable<MovementPlan> { return this.http.get<MovementPlan>(`${this.base}/${id}`); }
  create(body: MovementPlanRequest): Observable<MovementPlan> { return this.http.post<MovementPlan>(this.base, body); }
  update(id: string, body: MovementPlanRequest): Observable<MovementPlan> { return this.http.put<MovementPlan>(`${this.base}/${id}`, body); }
  remove(id: string): Observable<void> { return this.http.delete<void>(`${this.base}/${id}`); }

  options(): Observable<MovementPlanOptions> { return this.http.get<MovementPlanOptions>(`${this.base}/options`); }
  summary(days?: number): Observable<MovementPlanSummary> {
    return this.http.get<MovementPlanSummary>(`${this.base}/summary`, { params: mcParams({ days }) });
  }
  /** Plans (not cancelled) overlapping from–to (yyyy-mm-dd, at most 400 days). */
  calendar(from: string, to: string, siteId?: string): Observable<PlanCalendarEvent[]> {
    return this.http.get<PlanCalendarEvent[]>(`${this.base}/calendar`, { params: mcParams({ from, to, siteId }) });
  }

  /** "Check Conflicts" on the form, before saving; excludeId = the plan being edited. */
  checkConflicts(body: MovementPlanRequest, excludeId?: string | null): Observable<PlanConflictsResponse> {
    return this.http.post<PlanConflictsResponse>(`${this.base}/check-conflicts`, body, { params: excludeId ? { excludeId } : {} });
  }
  conflicts(id: string): Observable<PlanConflictsResponse> { return this.http.get<PlanConflictsResponse>(`${this.base}/${id}/conflicts`); }

  /** Creates the Movement Request; the returned plan carries its movementNumber. */
  convert(id: string): Observable<MovementPlan> { return this.http.post<MovementPlan>(`${this.base}/${id}/convert`, {}); }
  cancel(id: string, reason: string): Observable<MovementPlan> { return this.http.post<MovementPlan>(`${this.base}/${id}/cancel`, { reason }); }

  /* ---- form sources ---- */
  locations(siteId: string, search?: string): Observable<PlanLocationOption[]> {
    return this.http.get<PlanLocationOption[]>(`${this.base}/options/locations`, { params: mcParams({ siteId, search }) });
  }
  vehicles(q: ResourceQuery = {}): Observable<PlanVehicleOption[]> {
    return this.http.get<PlanVehicleOption[]>(`${this.base}/options/vehicles`, { params: mcParams({ ...q }) });
  }
  drivers(q: ResourceQuery = {}): Observable<PlanDriverOption[]> {
    return this.http.get<PlanDriverOption[]>(`${this.base}/options/drivers`, { params: mcParams({ ...q }) });
  }

  /** Master Data sites (GET /api/master-data/sites), active only, sorted by name. */
  sites(): Observable<PlanSite[]> {
    return this.http.get<MasterRow[] | { items?: MasterRow[] }>(`${this.masterUrl}/sites`, { params: mcParams() }).pipe(
      map((rows) => (Array.isArray(rows) ? rows : rows?.items ?? [])
        .filter((r) => r.id && r['isDeleted'] !== true && !/^(inactive|disabled|deleted)$/i.test(String(r.status ?? '')))
        .map((r) => ({ id: r.id, code: r.code ?? null, name: String(r['siteName'] ?? r['name'] ?? r.code ?? r.id) }))
        .sort((a, b) => a.name.localeCompare(b.name)))
    );
  }
}

type MasterRow = Record<string, unknown> & { id: string; code?: string | null; status?: string | null };

/** The plan as a request body: what PUT needs to re-save it (e.g. Draft → Planned). */
export function planToRequest(p: MovementPlan, saveAs: 'Draft' | 'Planned'): MovementPlanRequest {
  return {
    title: p.title, planType: p.planType, transportMode: p.transportMode,
    fromSiteId: p.fromLocation.siteId ?? null, fromLocation: p.fromLocation.locationPath,
    toSiteId: p.toLocation.siteId ?? null, toLocation: p.toLocation.locationPath,
    plannedStart: p.plannedStart.slice(0, 10), plannedEnd: p.plannedEnd.slice(0, 10),
    vehicleId: p.vehicle?.assetId ?? null, driverId: p.driver?.userId ?? null, crew: crewText(p.crew),
    estimatedCost: p.estimatedCost, assetIds: p.assets.map((a) => a.assetId), notes: p.notes ?? null, saveAs, clientId: environment.clientId
  };
}

/** "Sanjay Patil, Riggers ×2". */
export function crewText(crew: PlanPerson[]): string {
  return crew.map((c) => (c.count > 1 ? `${c.name} ×${c.count}` : c.name)).join(', ');
}
