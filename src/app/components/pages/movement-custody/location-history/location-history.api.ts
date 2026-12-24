import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';
import { FloorPlanMap, RouteFloorOption } from '../current-location/current-location.api';

/**
 * Location History API (`/api/location-history`). Shapes mirror
 * A360.MovementCustody.Api/Contracts/LocationHistoryContracts.cs (JSON is camelCase).
 * {assetId} is the asset's _id, registration id (AR000001) or asset tag.
 */

/** Period and filters; every value is optional. The period defaults to the last 30 days and is at most 93 days. */
export interface LocationHistoryQuery {
  /** ISO date-time. */
  from?: string;
  to?: string;
  location?: string;
  movementType?: string;
  custodian?: string;
  /** Tracking, Asset Movement or Check-Out / Check-In. */
  event?: string;
  search?: string;
  /** desc (default) or asc. */
  sort?: string;
}

export interface LocationHistoryAssetOption {
  assetId: string;
  assetCode: string;
  assetName: string | null;
  category: string | null;
  tracked: boolean;
}

export interface LocationHistoryEntry {
  number: number;
  eventId: string;
  timestamp: string;
  /** A path for a stay, "From → To" for a movement. */
  location: string;
  fromLocation: string | null;
  toLocation: string | null;
  /** Stationary, Movement, Transfer In, Transfer Out, Check-Out, Check-In. */
  movementType: string;
  /** Tracking, Asset Movement, Check-Out / Check-In. */
  eventSource: string;
  event: string;
  custodian: string | null;
  arrivedAt: string | null;
  departedAt: string | null;
  dwellSeconds: number | null;
  dwell: string | null;
  referenceNumber: string | null;
  referenceId: string | null;
  floorPlanId: string | null;
  gatewayIds: string[];
  readingCount: number | null;
  /** True for tracking movements: only the two places are known, not the path. */
  inferred: boolean;
}

export interface LocationHistorySummary {
  assetId: string;
  assetCode: string;
  assetName: string | null;
  totalLocations: number;
  totalMovements: number;
  totalDurationSeconds: number;
  totalDuration: string;
  firstSeen: string | null;
  lastSeen: string | null;
  from: string;
  to: string;
  tracked: boolean;
  truncated: boolean;
}

export interface LocationHistoryPage {
  summary: LocationHistorySummary;
  entries: LocationHistoryEntry[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface LocationHistoryFilters {
  locations: string[];
  movementTypes: string[];
  custodians: string[];
  events: string[];
}

export interface RoutePoint {
  order: number;
  /** start, intermediate or end. */
  kind: string;
  x: number;
  y: number;
  location: string;
  zoneId: string | null;
  arrivedAt: string;
  lastSeenAt: string;
  dwellSeconds: number;
}

export interface LocationRoute {
  floorPlans: RouteFloorOption[];
  floorPlanId: string | null;
  map: FloorPlanMap | null;
  points: RoutePoint[];
  inferred: boolean;
}

export interface LocationTimeShare {
  location: string;
  visits: number;
  dwellSeconds: number;
  dwell: string;
  percent: number;
}

export interface DailyMovementCount {
  /** yyyy-MM-dd */
  date: string;
  movements: number;
  locations: number;
}

export interface MovementTypeCount {
  movementType: string;
  count: number;
}

export interface DataGap {
  from: string;
  to: string;
  seconds: number;
  duration: string;
}

export interface LocationAnalytics {
  summary: LocationHistorySummary;
  timeByLocation: LocationTimeShare[];
  movementsPerDay: DailyMovementCount[];
  byMovementType: MovementTypeCount[];
  averageDwellSeconds: number;
  averageDwell: string;
  dataGaps: DataGap[];
  coveragePercent: number;
}

export interface LocationHistoryAsset {
  assetId: string;
  assetCode: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  model: string | null;
  serialNumber: string | null;
  imageUrl: string | null;
  tagIds: string[];
  currentLocation: string | null;
  /** Tracking or Registered. */
  currentLocationSource: string;
  lastSeenAt: string | null;
  custodian: string | null;
  /** In Custody, Checked-Out or Not In Custody. */
  custodyStatus: string;
  assignedTo: string | null;
  status: string | null;
  condition: string | null;
}

@Injectable({ providedIn: 'root' })
export class LocationHistoryApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}location-history`;

  private url(assetId: string, path = ''): string {
    return `${this.base}/${encodeURIComponent(assetId)}${path}`;
  }

  /** The Asset dropdown: tracked assets first. */
  assets(search?: string, limit = 200): Observable<LocationHistoryAssetOption[]> {
    return this.http.get<LocationHistoryAssetOption[]>(`${this.base}/assets`, { params: mcParams({ search, limit }) });
  }

  timeline(assetId: string, query: LocationHistoryQuery, page: number, pageSize: number): Observable<LocationHistoryPage> {
    return this.http.get<LocationHistoryPage>(this.url(assetId), { params: mcParams({ ...query, page, pageSize }) });
  }

  summary(assetId: string, query: LocationHistoryQuery): Observable<LocationHistorySummary> {
    return this.http.get<LocationHistorySummary>(this.url(assetId, '/summary'), { params: mcParams({ ...query }) });
  }

  filters(assetId: string, from?: string, to?: string): Observable<LocationHistoryFilters> {
    return this.http.get<LocationHistoryFilters>(this.url(assetId, '/filters'), { params: mcParams({ from, to }) });
  }

  route(assetId: string, from?: string, to?: string, floorPlanId?: string | null): Observable<LocationRoute> {
    return this.http.get<LocationRoute>(this.url(assetId, '/route'), { params: mcParams({ from, to, floorPlanId }) });
  }

  analytics(assetId: string, query: LocationHistoryQuery): Observable<LocationAnalytics> {
    const utcOffsetMinutes = -new Date().getTimezoneOffset();
    return this.http.get<LocationAnalytics>(this.url(assetId, '/analytics'), { params: mcParams({ ...query, utcOffsetMinutes }) });
  }

  asset(assetId: string): Observable<LocationHistoryAsset> {
    return this.http.get<LocationHistoryAsset>(this.url(assetId, '/asset'), { params: mcParams() });
  }

  export(assetId: string, query: LocationHistoryQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(this.url(assetId, '/export'), { params: mcParams({ ...query }), responseType: 'blob', observe: 'response' });
  }
}
