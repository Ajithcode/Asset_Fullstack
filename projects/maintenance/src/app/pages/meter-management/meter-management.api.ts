import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from 'shared-ui';
import { MAINTENANCE_API } from '../../shared/maintenance-api';
import { METER_TYPES, Meter, MeterKind, ReadingPoint, isoDate } from './meter-management.data';

/** One row of GET /api/meter-readings, GET /api/meter-readings/latest and POST /api/meter-readings (MeterReadingResponse). */
export interface MeterReadingDto {
  id: string;
  assetId: string;
  assetName?: string | null;
  meter: string;
  value: number;
  unit?: string | null;
  readAt: string;
  recordedBy?: string | null;
  source: string;
  sourceReference?: string | null;
  remarks?: string | null;
}

/** Body of POST /api/meter-readings (CreateMeterReadingRequest). The server fills recordedBy and the client from the token. */
export interface NewMeterReading {
  assetId: string;
  assetName?: string | null;
  meter: string;
  value: number;
  unit?: string | null;
  /** Local date (yyyy-mm-dd) or a full timestamp; must not be in the future. */
  readAt?: string | null;
  source?: string;
  remarks?: string | null;
}

const URL = `${MAINTENANCE_API}meter-readings`;

/** Meter type from the unit the reading was recorded with. */
export function kindOfUnit(unit: string | null | undefined): MeterKind {
  const u = (unit ?? '').trim().toLowerCase();
  if (['h', 'hr', 'hrs', 'hour', 'hours'].includes(u)) return 'Hour';
  if (u === 'kwh') return 'kWh';
  if (u === 'km') return 'km';
  return 'Count';
}

export const unitOf = (kind: MeterKind) => METER_TYPES.find((t) => t.type === kind)?.unit ?? '';

/** Key of a meter in api mode: an asset can have several meters (asset + meter name). */
export const meterKey = (assetId: string, meter: string) => `${assetId}|${meter}`;

const localDay = (iso: string) => isoDate(new Date(iso));

/** A meter row from its latest reading (GET /latest); the history arrives with readings(). */
export function meterFromLatest(r: MeterReadingDto): Meter {
  const day = localDay(r.readAt);
  return {
    key: meterKey(r.assetId, r.meter),
    asset: r.assetId,
    assetName: r.assetName || r.assetId,
    icon: 'other',
    meterName: r.meter,
    type: kindOfUnit(r.unit),
    current: r.value,
    lastReading: r.value,
    lastDate: day,
    status: 'Active',
    usedFor: [],
    series: [{ date: day, value: r.value }]
  };
}

/** Daily series (last reading of each day, oldest first) from GET /api/meter-readings, newest first. */
export function seriesOf(rows: MeterReadingDto[]): ReadingPoint[] {
  const byDay = new Map<string, number>();
  for (const r of rows) {
    const day = localDay(r.readAt);
    if (!byDay.has(day)) byDay.set(day, r.value);
  }
  return [...byDay.entries()].map(([date, value]) => ({ date, value })).sort((a, b) => a.date.localeCompare(b.date));
}

@Injectable({ providedIn: 'root' })
export class MeterReadingApi {
  private readonly http = inject(HttpClient);

  /** GET /latest?assetIds=a,b: the latest reading of every meter of these assets (the server takes up to 500 ids). */
  latest(assetIds: string[]): Observable<MeterReadingDto[]> {
    return this.http.get<MeterReadingDto[]>(`${URL}/latest`, { params: new HttpParams().set('assetIds', assetIds.slice(0, 500).join(',')) });
  }

  /** GET ?assetId&meter: up to 500 readings of one meter, newest first. */
  readings(assetId: string, meter: string): Observable<MeterReadingDto[]> {
    return this.http.get<MeterReadingDto[]>(URL, { params: new HttpParams().set('assetId', assetId).set('meter', meter) });
  }

  /** POST: records a reading (source Manual unless given). */
  add(reading: NewMeterReading): Observable<MeterReadingDto> {
    return this.http.post<MeterReadingDto>(URL, { source: 'Manual', clientId: environment.clientId, ...reading });
  }
}
