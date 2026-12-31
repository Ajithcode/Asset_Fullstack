import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { AssetRecord, AuthService, environment } from 'shared-ui';
import { TENANT } from '../services/asset-api';
import { AssetListItemDto, AssetLookupService } from '../asset-maintenance/asset-lookup.service';

/** Tracking service routes (/api/location-events). */
export const TRACKING_API = `${environment.trackingApiUrl}api/`;

/** Event types of the Tracking service (LocationEventType). */
export type LocationEventType = 'Entered Zone' | 'Departed Zone' | 'Geofence Alert' | 'Dwell Exceeded';

/** GET /api/location-events row (LocationEventResponse). */
export interface LocationEventDto {
  id: string;
  eventId: string;
  eventTime: string;
  assetId: string;
  assetName: string;
  eventType: string;
  zoneName: string;
  details: string | null;
  createdBy: string | null;
  createdAt: string | null;
  /** Set on events built from zone visits: the tag that was seen, and whether the visit is still open. */
  tagId?: string;
  isCurrent?: boolean;
}

/** GET /api/tag-ids/zone-visits row (ZoneVisitItem): one stay of a tag / asset in a zone; exitedAt null = still there (current). */
export interface ZoneVisitDto {
  visitId: string;
  assetRegistrationId: string | null;
  assetCode: string | null;
  assetName: string | null;
  tagId: string;
  zoneId: string | null;
  zoneName: string | null;
  fromZoneName: string | null;
  enteredAt: string;
  exitedAt: string | null;
  isCurrent: boolean;
  durationSec: number;
}

interface ZoneVisitPageDto {
  totalPages: number;
  items: ZoneVisitDto[];
}

export type MovementType = 'In' | 'Out' | 'Move';

/** One movement as the Location History page shows it. */
export interface ApiMovement {
  id: number;
  eventId: string;
  /** Local time, "YYYY-MM-DDTHH:mm". */
  at: string;
  location: string;
  movement: MovementType;
  source: string;
  remarks: string;
  by: string;
  /** Recorded by a person (POST /api/location-events), so it can be edited or deleted; zone visits are read-only. */
  manual: boolean;
}

/** What the Record / Edit Movement form sends. */
export interface MovementInput { at: string; location: string; movement: MovementType; remarks: string; source: string }

export interface LocationLoad {
  registration: AssetListItemDto | null;
  serialNumber: string;
  assignedTo: string;
  custodian: string;
  movements: ApiMovement[];
}

const pad = (n: number) => String(n).padStart(2, '0');

/** API date-time → local "YYYY-MM-DDTHH:mm". */
export function localStamp(value: string): string {
  const d = new Date(value);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function movementOf(eventType: string): MovementType {
  return eventType === 'Entered Zone' ? 'In' : eventType === 'Departed Zone' ? 'Out' : 'Move';
}

function eventTypeOf(m: MovementType): LocationEventType {
  return m === 'Out' ? 'Departed Zone' : 'Entered Zone';
}

/** Movements of one asset from the Tracking service's location events (oldest = id 1). */
export function toMovements(events: LocationEventDto[]): ApiMovement[] {
  return [...events]
    .sort((a, b) => a.eventTime.localeCompare(b.eventTime))
    .map((e, i) => {
      const manual = !!e.createdBy && !/^system$/i.test(e.createdBy);
      return {
        id: i + 1,
        eventId: e.eventId,
        at: localStamp(e.eventTime),
        location: e.zoneName,
        movement: movementOf(e.eventType),
        source: manual ? 'Manual Update' : 'GPS Tag',
        remarks: e.details || e.eventType,
        by: e.createdBy || 'System',
        manual,
      };
    });
}

/** "1h 5m" style duration from minutes. */
export function fmtMinutes(minutes: number): string {
  const m = Math.max(0, Math.round(minutes));
  const d = Math.floor(m / 1440);
  const h = Math.floor((m % 1440) / 60);
  return d ? `${d}d ${h}h ${m % 60}m` : h ? `${h}h ${m % 60}m` : `${m}m`;
}

/**
 * Zone visits (ZoneVisit, written by the location resolver) as location events: "Entered Zone" at the visit start,
 * "Departed Zone" at its end (none for the current visit), both with the time spent in the zone.
 */
export function visitsToEvents(rows: ZoneVisitDto[], assetKey: (v: ZoneVisitDto) => string, assetName: (v: ZoneVisitDto) => string): LocationEventDto[] {
  const out: LocationEventDto[] = [];
  for (const v of rows) {
    const zone = v.zoneName || v.zoneId || 'Unknown location';
    const spent = fmtMinutes(v.durationSec / 60);
    const base = { assetId: assetKey(v), assetName: assetName(v), zoneName: zone, createdBy: 'System', createdAt: null, tagId: v.tagId, isCurrent: v.isCurrent };
    out.push({
      ...base, id: `${v.visitId}-in`, eventId: `${v.visitId}-in`, eventTime: v.enteredAt,
      eventType: 'Entered Zone', details: v.isCurrent ? `Current location, ${spent} so far (BLE)` : `Time spent in zone ${spent} (BLE)`,
    });
    if (v.exitedAt) {
      out.push({
        ...base, id: `${v.visitId}-out`, eventId: `${v.visitId}-out`, eventTime: v.exitedAt,
        eventType: 'Departed Zone', details: `Left after ${spent} (BLE)`,
      });
    }
  }
  return out;
}

@Injectable({ providedIn: 'root' })
export class LocationHistoryService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly lookup = inject(AssetLookupService);

  /** The asset's location events (Tracking service) and its serial number / custodian (Asset API registration). */
  load(asset: AssetRecord): Observable<LocationLoad> {
    const reg$ = this.lookup.byTag(asset.tag).pipe(
      switchMap((item) =>
        item
          ? this.lookup.registration(item.assetRegistrationId).pipe(
              map((full) => ({ item, full })),
              catchError(() => of({ item, full: null })),
            )
          : of(null),
      ),
      // the history still shows without the registration
      catchError(() => of(null)),
    );
    const manual$ = this.http.get<LocationEventDto[]>(`${TRACKING_API}location-events`).pipe(catchError(() => of([] as LocationEventDto[])));
    // resolved zone visits of the asset's tags, last 31 days
    const resolved$ = reg$.pipe(
      switchMap((reg) =>
        reg
          ? this.fetchVisits(new Date(Date.now() - 31 * 86_400_000 + 60_000), new Date(), reg.item.assetRegistrationId).pipe(
              map((rows) => visitsToEvents(rows, () => asset.tag, () => asset.name)),
            )
          : of([] as LocationEventDto[]),
      ),
    );
    const events$ = forkJoin({ manual: manual$, resolved: resolved$ }).pipe(map((r) => [...r.manual, ...r.resolved]));
    return forkJoin({ reg: reg$, events: events$ }).pipe(
      map(({ reg, events }) => {
        const tag = asset.tag.toUpperCase();
        const assignment = reg?.full?.locationAssignment?.assignment;
        return {
          registration: reg?.item ?? null,
          serialNumber: reg?.full?.basicInformation?.serialNumber || asset.serialNumber || '—',
          assignedTo: assignment?.custodianDepartment || reg?.item.department || (asset.department ? `${asset.department} Dept.` : '—'),
          custodian: assignment?.assignedToName || reg?.item.custodianName || asset.custodian || '—',
          movements: toMovements(events.filter((e) => (e.assetId ?? '').toUpperCase() === tag)),
        };
      }),
    );
  }

  /** Zone visits (newest first) of all assets, or of one, between from and to (the API allows 31 days), all pages. */
  private fetchVisits(from: Date, to: Date, assetId?: string): Observable<ZoneVisitDto[]> {
    const page = (n: number): Observable<ZoneVisitPageDto> => {
      let params = new HttpParams().set('page', n).set('pageSize', 200).set('from', from.toISOString()).set('to', to.toISOString());
      if (assetId) params = params.set('assetId', assetId);
      return this.http.get<ZoneVisitPageDto>(`${TRACKING_API}tag-ids/zone-visits`, { params });
    };
    return page(1).pipe(
      switchMap((first) =>
        first.totalPages > 1
          ? forkJoin(Array.from({ length: first.totalPages - 1 }, (_, i) => page(i + 2))).pipe(map((rest) => [first, ...rest].flatMap((p) => p.items)))
          : of(first.items),
      ),
      catchError(() => of([] as ZoneVisitDto[])),
    );
  }

  /**
   * Overview: the resolved zone visits of the period (Tracking service, from the worker-resolved zone readings)
   * plus manually recorded location events, and the registered assets (Asset API) they refer to.
   */
  overview(window: { from: Date; to: Date }): Observable<{ assets: AssetListItemDto[]; events: LocationEventDto[] }> {
    return forkJoin({
      assets: this.lookup.list(),
      manual: this.http.get<LocationEventDto[]>(`${TRACKING_API}location-events`).pipe(catchError(() => of([] as LocationEventDto[]))),
      visits: this.fetchVisits(window.from, window.to),
    }).pipe(
      map(({ assets, manual, visits }) => {
        const byReg = new Map(assets.map((a) => [a.assetRegistrationId, a]));
        const asset = (v: ZoneVisitDto) => (v.assetRegistrationId ? byReg.get(v.assetRegistrationId) : undefined);
        const resolved = visitsToEvents(
          visits.filter((v) => v.assetRegistrationId),
          (v) => asset(v)?.assetTag || v.tagId || v.assetCode || v.assetRegistrationId || '',
          (v) => asset(v)?.assetName || v.assetName || v.assetCode || '',
        );
        return { assets, events: [...manual, ...resolved] };
      }),
    );
  }

  /** Records a movement as a location event. */
  record(asset: Pick<AssetRecord, 'tag' | 'name'>, m: MovementInput): Observable<LocationEventDto> {
    return this.http.post<LocationEventDto>(`${TRACKING_API}location-events`, this.body(asset, m));
  }

  /** PUT /api/location-events/{eventId}: corrects a manually recorded movement (same body as create; the event keeps its id). */
  update(eventId: string, asset: Pick<AssetRecord, 'tag' | 'name'>, m: MovementInput): Observable<LocationEventDto> {
    return this.http.put<LocationEventDto>(`${TRACKING_API}location-events/${encodeURIComponent(eventId)}`, this.body(asset, m));
  }

  /** DELETE /api/location-events/{eventId}: removes a manually recorded movement. */
  remove(eventId: string): Observable<void> {
    return this.http.delete<void>(`${TRACKING_API}location-events/${encodeURIComponent(eventId)}`);
  }

  /** CreateLocationEventRequest */
  private body(asset: Pick<AssetRecord, 'tag' | 'name'>, m: MovementInput) {
    return {
      eventTime: new Date(m.at).toISOString(),
      assetId: asset.tag,
      assetName: asset.name,
      eventType: eventTypeOf(m.movement),
      zoneName: m.location,
      details: m.remarks ? `${m.remarks} (${m.source})` : m.source,
      createdBy: this.auth.getUser()?.userName || this.auth.getUserEmail() || null,
      ...TENANT,
    };
  }
}
