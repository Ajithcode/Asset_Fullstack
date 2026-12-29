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
  externalSystem?: string | null;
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

/** Station of a work center as the API stores it (WorkStation) */
export interface WorkStationRecord {
  stationCode: string;
  stationName: string;
  stationType: string | null;
  locationId: string | null;
  zoneId: string | null;
  capacity: number | null;
  maxWip: number | null;
  maxDwellMinutes: number | null;
  equipmentAssetIds: string[] | null;
  isActive: boolean;
}

/** GET /api/work-centers/{id}: the full work center (WorkCenter entity) */
export interface WorkCenterRecord {
  id: string;
  workCenterCode: string;
  workCenterName: string;
  plant: string | null;
  productionLine: string | null;
  locationId: string | null;
  siteId: string | null;
  capacity: number | null;
  maxWip: number | null;
  equipmentAssetIds: string[] | null;
  targetCycleMinutes: number | null;
  capacityHoursPerDay: number | null;
  calendarId: string | null;
  status: string | null;
  stations: WorkStationRecord[] | null;
}

/** GET /api/live-wip/queue-slas */
export interface QueueSlaRef {
  code: string;
  name: string;
  rule: string;
  limitMinutes: number;
}

/** POST /api/live-wip/monitor/run (MonitorRunResult) */
export interface MonitorRun {
  stagesChecked: number;
  itemsChecked: number;
  issuesRaised: number;
  slaInstancesUpdated: number;
  permitAlerts: number;
  findings: string[];
}

/** Body of PUT /api/live-wip/carriers/{carrierId} (SaveCarrierRequest) */
export interface SaveCarrier {
  carrierType: string;
  trackerId: string | null;
  trackerTech: string | null;
  batteryPercent: number | null;
  stationId: string | null;
  locationName: string | null;
}

/** GET /api/live-wip/carriers with the carrier type / tracker technology lists the API accepts */
export interface CarrierList {
  carriers: LiveCarrier[];
  carrierTypes: string[];
  trackerTechs: string[];
}

/** Row of GET /api/wip-device-events (WipDeviceEvent) */
export interface DeviceEventRow {
  id: string;
  sourceSystem: string;
  sourceEventId: string;
  eventType: string;
  technology: string | null;
  deviceId: string | null;
  assetId: string | null;
  identifier: string | null;
  jobOrderNo: string | null;
  stationId: string | null;
  zoneId: string | null;
  result: string | null;
  eventTime: string;
  receivedTime: string;
  processingStatus: string;
  processingNotes: string[] | null;
}

/** Body of POST /api/wip-device-events (DeviceEventRequest; fields left out are null) */
export interface DeviceEventInput {
  sourceSystem: string;
  sourceEventId: string;
  eventType: string;
  technology?: string | null;
  deviceId?: string | null;
  assetId?: string | null;
  identifier?: string | null;
  jobOrderNo?: string | null;
  stationId?: string | null;
  zoneId?: string | null;
  locationId?: string | null;
  value?: number | null;
  unit?: string | null;
  result?: string | null;
  eventTime?: string | null;
}

/** Editable fields of PUT /api/wip-items/{id}; the rest are sent back as the API returned them. */
export interface WipItemEdit {
  productCode: string;
  description: string;
  serial: string;
  batch: string;
  qty: number;
  uom: string;
  barcode: string;
  rfidEpc: string;
  priority: string;
  mesRef: string;
}

/** Row of GET /api/wip-items/{id}/history (TraceabilityEvent) */
export interface WipItemEvent {
  id: string;
  dimension: string;
  eventType: string;
  stageName: string | null;
  stationId: string | null;
  carrierId: string | null;
  operator: string | null;
  result: string | null;
  remarks: string | null;
  source: string | null;
  eventTime: string;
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
    jobOrderId: d.jobOrderId ?? '',
    externalSystem: d.externalSystem ?? '',
    expectedCompletionAt: d.expectedCompletion,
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

  /** Move an item to another carrier (closes the current link, opens the new one). */
  transfer(item: WipItemRef, toCarrierId: string, linkMethod: string | null, remarks?: string): Observable<unknown> {
    return this.http.post(`${this.base}/wip-links/transfer`, { item: item.uid ?? item.id, toCarrierId, linkMethod, remarks: remarks || null });
  }

  /** PUT /api/wip-items/{id}: the API replaces the identification fields, so the unchanged ones are sent back as loaded. */
  updateItem(item: WipItemRef, e: WipItemEdit): Observable<WipItemRef> {
    const body = {
      wipItemNo: item.id,
      itemCode: e.productCode,
      itemDescription: e.description,
      serialNo: e.serial,
      batchNo: e.batch,
      quantity: Number(e.qty) || null,
      uom: e.uom,
      barcode: e.barcode,
      rfidEpc: e.rfidEpc,
      jobOrderId: item.jobOrderId || null,
      priority: e.priority,
      expectedCompletion: item.expectedCompletionAt ?? null,
      externalRef: e.mesRef,
      externalSystem: item.externalSystem || null,
      carrierId: null,
      linkMethod: null,
    };
    return this.http.put<WipItemDto>(`${this.base}/wip-items/${encodeURIComponent(item.uid ?? item.id)}`, body).pipe(map(toItem));
  }

  /** PATCH /api/wip-items/{id}/status: On Hold, Scrapped, Quarantine and Failed need a reason. */
  setItemStatus(item: WipItemRef, wipStatus: string | null, qualityStatus: string | null, reason: string | null): Observable<WipItemRef> {
    return this.http
      .patch<WipItemDto>(`${this.base}/wip-items/${encodeURIComponent(item.uid ?? item.id)}/status`, { wipStatus, qualityStatus, reason })
      .pipe(map(toItem));
  }

  /** Trace events of the item, oldest first. */
  itemHistory(item: WipItemRef): Observable<WipItemEvent[]> {
    return this.http.get<WipItemEvent[]>(`${this.base}/wip-items/${encodeURIComponent(item.uid ?? item.id)}/history`).pipe(map((r) => r ?? []));
  }

  /* ---------- Live WIP Tracking ---------- */

  workCenters(): Observable<WorkCenterRef[]> {
    return this.http.get<WorkCenterDto[]>(`${this.base}/work-centers`).pipe(
      map((list) =>
        (list ?? []).map((w) => ({
          id: w.id,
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

  /** Carriers plus the carrier types and tracker technologies PUT /carriers/{id} accepts. */
  carrierList(workCenter?: string): Observable<CarrierList> {
    return this.http
      .get<{ items: CarrierDto[]; carrierTypes?: string[]; trackerTechs?: string[] }>(`${this.base}/live-wip/carriers`, { params: this.wc(workCenter) })
      .pipe(map((r) => ({ carriers: (r.items ?? []).map(toCarrier), carrierTypes: r.carrierTypes ?? [], trackerTechs: r.trackerTechs ?? [] })));
  }

  /** Register a carrier (201) or update it (200). */
  saveCarrier(carrierId: string, body: SaveCarrier): Observable<unknown> {
    return this.http.put(`${this.base}/live-wip/carriers/${encodeURIComponent(carrierId)}`, body);
  }

  /** Queue SLA rules (start-of-stage and buffer limits). */
  queueSlas(): Observable<QueueSlaRef[]> {
    return this.http.get<QueueSlaRef[]>(`${this.base}/live-wip/queue-slas`).pipe(map((r) => r ?? []));
  }

  /** Runs the WIP checks now (queue / dwell, SLA clocks, permits); breaches raise issues. */
  runMonitor(): Observable<MonitorRun> {
    return this.http.post<MonitorRun>(`${this.base}/live-wip/monitor/run`, {});
  }

  /* ---------- Work centers ---------- */

  workCenter(id: string): Observable<WorkCenterRecord> {
    return this.http.get<WorkCenterRecord>(`${this.base}/work-centers/${encodeURIComponent(id)}`);
  }

  /** PUT replaces the work center, so stations and the other fields are sent back as loaded. */
  updateWorkCenter(w: WorkCenterRecord): Observable<WorkCenterRecord> {
    const body = {
      workCenterCode: w.workCenterCode,
      workCenterName: w.workCenterName,
      plant: w.plant,
      productionLine: w.productionLine,
      locationId: w.locationId,
      siteId: w.siteId,
      capacity: w.capacity,
      maxWip: w.maxWip,
      equipmentAssetIds: w.equipmentAssetIds ?? [],
      calendarId: w.calendarId,
      stations: (w.stations ?? []).map((s) => ({
        stationCode: s.stationCode,
        stationName: s.stationName,
        stationType: s.stationType,
        locationId: s.locationId,
        zoneId: s.zoneId,
        capacity: s.capacity,
        maxWip: s.maxWip,
        maxDwellMinutes: s.maxDwellMinutes,
        equipmentAssetIds: s.equipmentAssetIds ?? [],
        isActive: s.isActive,
      })),
      status: w.status,
      targetCycleMinutes: w.targetCycleMinutes,
      capacityHoursPerDay: w.capacityHoursPerDay,
    };
    return this.http.put<WorkCenterRecord>(`${this.base}/work-centers/${encodeURIComponent(w.id)}`, body);
  }

  /** Refused (409) while open job stages still use the work center's stations. */
  deleteWorkCenter(id: string): Observable<unknown> {
    return this.http.delete(`${this.base}/work-centers/${encodeURIComponent(id)}`);
  }

  /* ---------- Device events (/api/wip-device-events) ---------- */

  deviceEvents(filter: { eventType?: string; status?: string; pageSize?: number }): Observable<{ items: DeviceEventRow[]; totalCount: number }> {
    let params = new HttpParams().set('page', 1).set('pageSize', filter.pageSize ?? 50);
    if (filter.eventType) params = params.set('eventType', filter.eventType);
    if (filter.status) params = params.set('status', filter.status);
    return this.http
      .get<{ items: DeviceEventRow[]; totalCount: number }>(`${this.base}/wip-device-events`, { params })
      .pipe(map((r) => ({ items: r.items ?? [], totalCount: r.totalCount ?? 0 })));
  }

  deviceEventTypes(): Observable<string[]> {
    return this.http.get<string[]>(`${this.base}/wip-device-events/types`).pipe(map((r) => r ?? []));
  }

  /** Ingest one event (idempotent on sourceSystem + sourceEventId; a repeat returns { duplicate: true }). */
  ingestDeviceEvent(e: DeviceEventInput): Observable<{ duplicate?: boolean; processingStatus?: string; processingNotes?: string[] }> {
    return this.http.post<{ duplicate?: boolean; processingStatus?: string; processingNotes?: string[] }>(`${this.base}/wip-device-events`, e);
  }

  private wc(workCenter?: string): HttpParams {
    return workCenter ? new HttpParams().set('workCenterId', workCenter) : new HttpParams();
  }
}
