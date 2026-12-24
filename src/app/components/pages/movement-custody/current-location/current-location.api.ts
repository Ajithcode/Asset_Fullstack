import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

/**
 * Current Location API (`/api/current-locations`), shared by the Current Location and Asset Verification pages.
 * Shapes mirror A360.MovementCustody.Api/Contracts/CurrentLocationContracts.cs (JSON is camelCase).
 */

/** Status values of a row: Located, In Movement, Stale (shown as "Last Seen > 24h"), Not Located, Not Tracked. */
export type CurrentLocationStatusValue = 'Located' | 'In Movement' | 'Stale' | 'Not Located' | 'Not Tracked';

/** Methods a person can verify a location with (LocationVerificationMethods.All). */
export const VERIFICATION_METHODS = ['Manual', 'Barcode', 'QR Code', 'RFID Handheld', 'NFC'] as const;

/** Every filter is optional; empty values are left out of the query. */
export interface CurrentLocationQuery {
  assetType?: string;
  category?: string;
  /** A location or the start of one: "Plant A" matches "Plant A › Shop Floor › Line-02". */
  location?: string;
  custodian?: string;
  status?: string;
  /** Asset ID, name, serial number or tag. */
  search?: string;
  /** lastSeen (default), asset or location. */
  sort?: string;
}

export interface CurrentLocationSummary {
  totalAssets: number;
  located: number;
  locatedPercent: number;
  stale: number;
  notLocated: number;
  notTracked: number;
  inMovement: number;
  underCustody: number;
  trackedAssets: number;
  locatedOfTrackedPercent: number;
  locationMismatches: number;
  freshnessHours: number;
}

export interface CurrentLocationFilters {
  assetTypes: string[];
  categories: string[];
  locations: string[];
  custodians: string[];
  statuses: string[];
}

export interface CurrentLocationRow {
  assetId: string;
  assetCode: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  model: string | null;
  serialNumber: string | null;
  tagIds: string[];
  /** Where the asset was last seen or verified; its registered location when neither. */
  currentLocation: string | null;
  /** The tag technology (BLE, RFID…), the verification method (Manual, Barcode…), or Registered. */
  locationSource: string;
  /** Where the asset is registered, i.e. where it is expected. */
  registeredLocation: string | null;
  locationMismatch: boolean;
  custodian: string | null;
  custodyId: string | null;
  lastSeenAt: string | null;
  status: CurrentLocationStatusValue | string;
  /** Status as shown, e.g. "Last Seen > 24h". */
  statusLabel: string;
  movementStatus: string;
  placeSince: string | null;
  floorPlanId: string | null;
  zoneName: string | null;
  /** Online / Idle / Offline / Unknown. */
  connectivity: string | null;
  battery: number | null;
  /** OK / Low / Critical. */
  batteryState: string | null;
  latitude: number | null;
  longitude: number | null;
  speedKmh: number | null;
}

export interface CurrentLocationPage {
  rows: CurrentLocationRow[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface MapXY {
  x: number;
  y: number;
}

export interface FloorPlanZone {
  zoneId: string;
  code: string | null;
  name: string;
  zoneType: string | null;
  color: string | null;
  shape: string | null;
  /** Percent of the plan. */
  x: number;
  y: number;
  w: number;
  h: number;
  points: MapXY[];
  radius: number | null;
}

export interface FloorPlanMap {
  floorPlanId: string;
  name: string | null;
  locationPath: string | null;
  fileUrl: string | null;
  widthMeters: number | null;
  heightMeters: number | null;
  zones: FloorPlanZone[];
}

export interface RouteFloorOption {
  floorPlanId: string;
  name: string | null;
  locationPath: string | null;
  visitCount: number;
}

export interface CurrentLocationMarker {
  assetId: string;
  assetCode: string;
  assetName: string | null;
  /** Percent of the plan. */
  x: number;
  y: number;
  zoneName: string | null;
  status: string;
  lastSeenAt: string | null;
}

export interface CurrentLocationMap {
  floorPlans: RouteFloorOption[];
  floorPlanId: string | null;
  map: FloorPlanMap | null;
  markers: CurrentLocationMarker[];
}

export interface CurrentLocationTracking {
  tagId: string | null;
  technology: string | null;
  gatewayId: string | null;
  gatewayName: string | null;
  locationPath: string | null;
  firstSeenAt: string | null;
  lastSeenAt: string | null;
  rssi: number | null;
  battery: number | null;
}

export interface CurrentLocationVerification {
  location: string | null;
  locationId: string | null;
  method: string | null;
  verifiedBy: string | null;
  verifiedAt: string | null;
  remarks: string | null;
}

export interface CustodyActionInfo {
  key: string;
  label: string;
  enabled: boolean;
  disabledReason: string | null;
  method: string;
  path: string;
}

export interface CurrentLocationDetails {
  location: CurrentLocationRow;
  imageUrl: string | null;
  condition: string | null;
  lifecycleStatus: string | null;
  /** In Custody, Checked-Out or Not In Custody. */
  custodyStatus: string;
  /** e.g. "Stationary (since 30d)" or "Moving". */
  movement: string;
  previousLocation: string | null;
  previousLeftAt: string | null;
  tracking: CurrentLocationTracking | null;
  verification: CurrentLocationVerification | null;
  actions: CustodyActionInfo[];
}

/** VerifyLocationRequest: Location.Name is required; Method defaults to Manual, VerifiedAt to now. */
export interface VerifyLocationRequest {
  location: { id?: string | null; name: string };
  method?: string | null;
  verifiedAt?: string | null;
  remarks?: string | null;
}

@Injectable({ providedIn: 'root' })
export class CurrentLocationApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}current-locations`;

  list(query: CurrentLocationQuery, page: number, pageSize: number): Observable<CurrentLocationPage> {
    return this.http.get<CurrentLocationPage>(this.base, { params: mcParams({ ...query, page, pageSize }) });
  }

  summary(query: CurrentLocationQuery = {}): Observable<CurrentLocationSummary> {
    return this.http.get<CurrentLocationSummary>(`${this.base}/summary`, { params: mcParams({ ...query }) });
  }

  filters(): Observable<CurrentLocationFilters> {
    return this.http.get<CurrentLocationFilters>(`${this.base}/filters`, { params: mcParams() });
  }

  map(query: CurrentLocationQuery, floorPlanId?: string | null): Observable<CurrentLocationMap> {
    return this.http.get<CurrentLocationMap>(`${this.base}/map`, { params: mcParams({ ...query, floorPlanId }) });
  }

  details(assetId: string): Observable<CurrentLocationDetails> {
    return this.http.get<CurrentLocationDetails>(`${this.base}/${encodeURIComponent(assetId)}`, { params: mcParams() });
  }

  export(query: CurrentLocationQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/export`, { params: mcParams({ ...query }), responseType: 'blob', observe: 'response' });
  }

  /** Records where a person found the asset; returns the refreshed details. */
  verify(assetId: string, body: VerifyLocationRequest): Observable<CurrentLocationDetails> {
    return this.http.post<CurrentLocationDetails>(`${this.base}/${encodeURIComponent(assetId)}/verify`, body, { params: mcParams() });
  }

  /** Removes a location verified by mistake (404 when the asset has none). */
  clearVerification(assetId: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${encodeURIComponent(assetId)}/verify`, { params: mcParams() });
  }
}

/** True when the row's location comes from a person's verification rather than a tag or the registration. */
export function isVerifiedSource(source: string | null | undefined): boolean {
  return !!source && (VERIFICATION_METHODS as readonly string[]).includes(source);
}

/** "18 Nov 2026, 05:28 PM" in the user's time zone; '–' when there is no date. */
export function fmtDateTime(iso: string | null | undefined): string {
  if (!iso) return '–';
  const d = new Date(iso);
  return isNaN(d.getTime())
    ? '–'
    : d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true });
}

/** "18 Nov 2026"; '–' when there is no date. */
export function fmtDate(iso: string | null | undefined): string {
  if (!iso) return '–';
  const d = new Date(iso);
  return isNaN(d.getTime()) ? '–' : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}
