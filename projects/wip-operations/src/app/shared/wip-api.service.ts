import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of, throwError } from 'rxjs';
import { environment } from 'shared-ui';
import { CarrierRef, WipItemRef, WorkCenterRef } from './wip-reference.data';

/**
 * WIP / Operations API (service on port 5440): WIP Item Register (/api/wip-items, /api/wip-links) and
 * Live WIP Tracking (/api/live-wip, /api/work-centers, /api/wip-alerts). Maps the API rows onto the shapes the
 * screens already use (WipItemRef, CarrierRef, WorkCenterRef).
 */

/** Row of GET /api/wip-items, /api/live-wip/items and the `item` of /api/live-wip/search */
interface WipItemDto {
  id: string;
  wipItemNo: string | null;
  itemCode: string | null;
  itemDescription: string | null;
  serialNo: string | null;
  batchNo: string | null;
  quantity: number | null;
  uom: string | null;
  barcode: string | null;
  rfidEpc: string | null;
  jobOrderId: string | null;
  jobOrderNo: string | null;
  carrierId: string | null;
  currentStageName: string | null;
  currentStationId: string | null;
  previousStationId: string | null;
  nextExpectedStationId: string | null;
  lastLocationId: string | null;
  lastZoneId: string | null;
  lastLocationName: string | null;
  locationSource: string | null;
  lastSeenAt: string | null;
  stageEntryAt: string | null;
  dwellMinutes: number | null;
  maxDwellMinutes: number | null;
  dwellExceeded: boolean;
  qualityStatus: string | null;
  wipStatus: string | null;
  priority: string | null;
  expectedCompletion: string | null;
  externalRef: string | null;
}

interface PagedDto<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

/** GET /api/wip-items/summary */
export interface WipItemSummary {
  total: number;
  active: number;
  onCarriers: number;
  activeCarriers: number;
  dwellExceeded: number;
  qualityHold: number;
}

/** GET /api/wip-items/options */
export interface WipItemOptions {
  statuses: string[];
  qualityStatuses: string[];
  linkMethods: string[];
}

/** GET /api/live-wip/summary */
export interface LiveWipSummary {
  activeWip: number;
  activeWipQuantity: number;
  activeCarriers: number;
  delayedItems: number;
  completedToday: number;
  averageCycleTimeMinutes: number | null;
  routingExceptionsToday: number;
  missingItems: number;
  targetCycleTimeMinutes: number | null;
  workCenterCode: string | null;
}

/** Row of GET /api/live-wip/stations (station occupancy) */
export interface StationLoad {
  station: string;
  name: string;
  wip: number;
  /** Max WIP (or capacity) of the station; 0 when not set */
  capacity: number;
  avgDwell: number;
  /** Max dwell minutes of the station; 0 when not set */
  maxDwell: number;
  carriers: string[];
  overCapacity: boolean;
}

/** A WIP item found by /api/live-wip/search, with the previous station from the API */
export interface WipSearchHit {
  item: WipItemRef;
  previousStation: string;
}

/** A routing exception from the WIP alert feed */
export interface RoutingException {
  item: string;
  text: string;
}

/** Result of POST /api/live-wip/carriers/{id}/blink | read, and GET /api/live-wip/commands/{id} */
export interface DeviceCommand {
  id: string | null;
  state: string;
  note: string;
  at: string | null;
}

interface CarrierDto {
  carrierId: string;
  carrierType: string | null;
  trackerId: string | null;
  trackerTech: string | null;
  stationId: string | null;
  locationName: string | null;
  itemCount: number;
  lastSeenAt: string | null;
  batteryPercent: number | null;
}

interface WorkCenterDto {
  id: string;
  workCenterCode: string;
  workCenterName: string | null;
  productionLine: string | null;
  locationId: string | null;
  zoneId: string | null;
  stations: { stationCode: string; maxWip: number | null; capacity: number | null }[] | null;
}

interface StationDto {
  stationCode: string;
  stationName: string | null;
  currentWip: number;
  capacity: number | null;
  maxWip: number | null;
  carriers: string[] | null;
  overCapacity: boolean;
  averageDwellMinutes: number | null;
  maxDwellMinutes: number | null;
}

interface SearchDto {
  results: { item: WipItemDto; lastKnownLocation: string | null; locationSource: string | null; lastSeen: string | null; previousStation: string | null }[];
}

interface AlertFeedDto {
  items: { kind: string; reference: string | null; title: string | null; related: string | null; location: string | null }[];
}

interface CommandDto {
  commandId?: string | null;
  id?: string | null;
  state?: string | null;
  status?: string | null;
  message?: string | null;
  note?: string | null;
  at?: string | null;
}

/** Carrier with the live fields the screens show next to the reference data */
export interface LiveCarrier extends CarrierRef {
  itemCount: number;
  lastSeen: string;
  location: string;
}

const pad = (n: number) => String(n).padStart(2, '0');

/** API timestamps (UTC ISO) as local "YYYY-MM-DDTHH:mm", the format the screens format and slice. */
export function localIso(value: string | null | undefined): string {
  if (!value) return '';
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return value;
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

const TRACKER_TECHS: CarrierRef['trackerTech'][] = ['BLE', 'BLE AoA', 'RFID', 'UWB'];

function toItem(d: WipItemDto): WipItemRef {
  return {
    uid: d.id,
    id: d.wipItemNo ?? d.id,
    productCode: d.itemCode ?? '',
    description: d.itemDescription ?? '',
    serial: d.serialNo ?? '',
    batch: d.batchNo ?? '',
    qty: d.quantity ?? 0,
    uom: d.uom ?? '',
    barcode: d.barcode ?? '',
    rfidEpc: d.rfidEpc ?? '',
    jobCode: d.jobOrderNo ?? '',
    carrier: d.carrierId ?? '',
    stage: d.currentStageName ?? '',
    station: d.currentStationId ?? '',
    nextStation: d.nextExpectedStationId ?? '',
    lastLocation: d.lastLocationName ?? d.lastZoneId ?? d.lastLocationId ?? '',
    locationSource: d.locationSource ?? '',
    lastSeen: localIso(d.lastSeenAt),
    stageEntry: localIso(d.stageEntryAt),
    dwellMin: d.dwellMinutes ?? 0,
    maxDwellMin: d.maxDwellMinutes ?? 0,
    dwellExceeded: d.dwellExceeded,
    quality: (d.qualityStatus ?? '') as WipItemRef['quality'],
    status: (d.wipStatus ?? '') as WipItemRef['status'],
    priority: (d.priority ?? '') as WipItemRef['priority'],
    expectedCompletion: localIso(d.expectedCompletion),
    mesRef: d.externalRef ?? '',
  };
}

function toCarrier(d: CarrierDto): LiveCarrier {
  const tech = TRACKER_TECHS.find((t) => t.toLowerCase() === (d.trackerTech ?? '').toLowerCase()) ?? 'BLE';
  return {
    assetId: d.carrierId,
    type: (d.carrierType ?? 'Trolley') as CarrierRef['type'],
    trackerId: d.trackerId ?? '',
    trackerTech: tech,
    station: d.stationId ?? '',
    workCenter: '',
    battery: d.batteryPercent,
    itemCount: d.itemCount ?? 0,
    lastSeen: localIso(d.lastSeenAt).slice(11, 16),
    location: d.locationName ?? d.stationId ?? '',
  };
}

function toCommand(d: CommandDto | null | undefined, fallback: string): DeviceCommand {
  return {
    id: d?.commandId ?? d?.id ?? null,
    state: d?.state ?? d?.status ?? fallback,
    note: d?.note ?? d?.message ?? '',
    at: d?.at ?? null,
  };
}

@Injectable({ providedIn: 'root' })
export class WipApiService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.wipApiUrl}api`;

  /* ---------- WIP Item Register ---------- */

  items(pageSize = 500): Observable<WipItemRef[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', pageSize);
    return this.http.get<PagedDto<WipItemDto>>(`${this.base}/wip-items`, { params }).pipe(map((r) => (r.items ?? []).map(toItem)));
  }

  itemSummary(): Observable<WipItemSummary> {
    return this.http.get<WipItemSummary>(`${this.base}/wip-items/summary`);
  }

  itemOptions(): Observable<WipItemOptions> {
    return this.http.get<WipItemOptions>(`${this.base}/wip-items/options`);
  }

  /** Unlink an item from its carrier; the item keeps its last confirmed location. */
  unlink(item: WipItemRef, remarks?: string): Observable<unknown> {
    return this.http.post(`${this.base}/wip-links/unlink`, { item: item.uid ?? item.id, locationId: null, remarks: remarks ?? null });
  }

  /* ---------- Live WIP Tracking ---------- */

  workCenters(): Observable<WorkCenterRef[]> {
    return this.http.get<WorkCenterDto[]>(`${this.base}/work-centers`).pipe(
      map((list) =>
        (list ?? []).map((w) => ({
          code: w.workCenterCode,
          name: w.workCenterName ?? w.workCenterCode,
          line: w.productionLine ?? '',
          stations: (w.stations ?? []).map((s) => s.stationCode),
          locationId: w.locationId ?? '',
          zoneId: w.zoneId ?? '',
          maxWip: (w.stations ?? []).reduce((sum, s) => sum + (s.maxWip ?? s.capacity ?? 0), 0),
        })),
      ),
    );
  }

  liveSummary(workCenter?: string): Observable<LiveWipSummary> {
    return this.http.get<LiveWipSummary>(`${this.base}/live-wip/summary`, { params: this.wc(workCenter) });
  }

  stations(workCenter?: string): Observable<StationLoad[]> {
    return this.http.get<StationDto[]>(`${this.base}/live-wip/stations`, { params: this.wc(workCenter) }).pipe(
      map((rows) =>
        (rows ?? []).map((s) => ({
          station: s.stationCode,
          name: s.stationName ?? s.stationCode,
          wip: s.currentWip ?? 0,
          capacity: s.maxWip ?? s.capacity ?? 0,
          avgDwell: s.averageDwellMinutes ?? 0,
          maxDwell: s.maxDwellMinutes ?? 0,
          carriers: s.carriers ?? [],
          overCapacity: s.overCapacity,
        })),
      ),
    );
  }

  /** Active WIP items on the floor (all stations). */
  liveItems(limit = 500): Observable<WipItemRef[]> {
    return this.http.get<WipItemDto[]>(`${this.base}/live-wip/items`, { params: new HttpParams().set('limit', limit) }).pipe(map((rows) => (rows ?? []).map(toItem)));
  }

  /** Type-ahead search by serial, barcode, RFID, WIP no., job, carrier or tracker (2+ characters). */
  search(q: string): Observable<WipSearchHit[]> {
    const params = new HttpParams().set('q', q).set('mode', 'contains').set('limit', 50);
    return this.http.get<SearchDto>(`${this.base}/live-wip/search`, { params }).pipe(
      map((r) =>
        (r.results ?? []).map((h) => {
          const item = toItem(h.item);
          return {
            item: {
              ...item,
              lastLocation: h.lastKnownLocation ?? item.lastLocation,
              locationSource: h.locationSource ?? item.locationSource,
              lastSeen: localIso(h.lastSeen) || item.lastSeen,
            },
            previousStation: h.previousStation ?? '',
          };
        }),
      ),
    );
  }

  carriers(workCenter?: string): Observable<LiveCarrier[]> {
    return this.http
      .get<{ items: CarrierDto[] }>(`${this.base}/live-wip/carriers`, { params: this.wc(workCenter) })
      .pipe(map((r) => (r.items ?? []).map(toCarrier)));
  }

  /** Routing exceptions raised in the last 24 hours (WIP alert feed). */
  routingExceptions(): Observable<RoutingException[]> {
    return this.http.get<AlertFeedDto>(`${this.base}/wip-alerts/feed`, { params: new HttpParams().set('hours', 24) }).pipe(
      map((r) =>
        (r.items ?? [])
          .filter((x) => x.kind === 'Routing')
          .map((x) => ({ item: x.reference ?? x.related ?? '—', text: [x.title, x.location].filter(Boolean).join(' · ') || 'Routing exception' })),
      ),
    );
  }

  /** Find item: blink the carrier's tracker, or ask the nearest RFID portal for a read. 501 = device not supported. */
  findCarrier(carrierId: string, rfid: boolean): Observable<DeviceCommand> {
    const url = `${this.base}/live-wip/carriers/${encodeURIComponent(carrierId)}/${rfid ? 'read' : 'blink'}`;
    return this.http.post<CommandDto>(url, {}).pipe(
      map((r) => toCommand(r, 'Sent')),
      catchError((err: HttpErrorResponse) => (err.status === 501 ? of(toCommand(err.error as CommandDto, 'Not Supported')) : throwError(() => err))),
    );
  }

  command(id: string): Observable<DeviceCommand> {
    return this.http.get<CommandDto>(`${this.base}/live-wip/commands/${encodeURIComponent(id)}`).pipe(map((r) => toCommand(r, 'Sent')));
  }

  private wc(workCenter?: string): HttpParams {
    return workCenter ? new HttpParams().set('workCenterId', workCenter) : new HttpParams();
  }
}
