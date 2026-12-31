import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, finalize, map, tap } from 'rxjs';
import { MDM_API, MdmApi, apiErrorMessage, inSequence } from '../../shared/mdm-api';
import { RoomRecord, RoomStatus } from './room.model';

const RESOURCE = 'rooms';

/** RoomResponse of /api/master-data/rooms. */
interface RoomDto {
  id: string;
  name: string;
  code: string;
  site: { id: string; name: string } | null;
  buildingId: string;
  buildingName: string;
  floorId: string;
  floorName: string;
  zoneId: string | null;
  zoneName: string | null;
  roomType: string | null;
  description: string | null;
  capacity: number | null;
  area: number | null;
  status: string | null;
  clientId: string | null;
}

/** LocationPathResponse of GET /api/master-data/location-path/{level}/{id}. */
export interface LocationPathDto {
  level: string;
  id: string;
  levels: { level: string; id: string; name: string }[];
  // e.g. "Plant A › Block B › Floor 2 › Line-02 › Room 2.04"
  path: string;
}

/**
 * Rooms from `/api/master-data/rooms`. The server takes the floor (and optional zone) by id and fills in
 * building and site from the floor; a room code only has to be unique on its floor.
 */
@Injectable({ providedIn: 'root' })
export class RoomService {
  private readonly api = inject(MdmApi);
  private readonly http = inject(HttpClient);
  private records: RoomRecord[] = [];
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  all(): RoomRecord[] {
    return this.records;
  }

  find(id: string | null | undefined): RoomRecord | undefined {
    return id ? this.records.find((r) => r.id === id) : undefined;
  }

  /** Room types already in use, for the form's suggestions (the server has no fixed list). */
  roomTypes(): string[] {
    return [...new Set(this.records.map((r) => r.roomType).filter((t) => !!t))].sort((a, b) => a.localeCompare(b));
  }

  /** The same code on the same floor is refused by the server; checked here first for a clearer message. */
  isCodeTaken(code: string, floorId: string, exceptId: string): boolean {
    const wanted = code.trim().toLowerCase();
    return this.records.some((r) => r.floorId === floorId && r.code.toLowerCase() === wanted && r.id !== exceptId);
  }

  load(): Observable<RoomRecord[]> {
    this.loading.set(true);
    this.error.set(null);
    return this.api.list<RoomDto>(RESOURCE).pipe(
      map((dtos) => (this.records = dtos.map((dto) => this.toRecord(dto)))),
      tap({ error: (err) => this.error.set(apiErrorMessage(err)) }),
      finalize(() => this.loading.set(false))
    );
  }

  /** POST for a new room (no id), PUT otherwise; keeps what the server returned. */
  persist(record: RoomRecord): Observable<RoomRecord> {
    const body = this.toRequest(record);
    const call = record.id ? this.api.update<RoomDto>(RESOURCE, record.id, body) : this.api.create<RoomDto>(RESOURCE, body);
    return call.pipe(
      map((dto) => {
        const saved = this.toRecord(dto);
        const index = this.records.findIndex((r) => r.id === saved.id);
        this.records = index >= 0 ? this.records.map((r, i) => (i === index ? saved : r)) : [...this.records, saved];
        return saved;
      })
    );
  }

  /** Rooms have no status PATCH; the status goes through the full PUT. */
  setStatus(record: RoomRecord, status: RoomStatus): Observable<RoomRecord> {
    return this.persist({ ...record, status });
  }

  /** Deletes one at a time; rooms deleted before a failure are still removed locally. */
  delete(ids: string[]): Observable<unknown> {
    return inSequence(
      ids.map((id) => this.api.remove(RESOURCE, id).pipe(tap(() => (this.records = this.records.filter((r) => r.id !== id)))))
    );
  }

  /** Full path of the room from its site down, with current names. */
  path(id: string): Observable<LocationPathDto> {
    return this.http.get<LocationPathDto>(`${MDM_API}location-path/room/${id}`);
  }

  private toRecord(dto: RoomDto): RoomRecord {
    return {
      id: dto.id,
      name: dto.name ?? '',
      code: dto.code ?? '',
      siteName: dto.site?.name ?? '',
      buildingId: dto.buildingId ?? '',
      buildingName: dto.buildingName ?? '',
      floorId: dto.floorId ?? '',
      floorName: dto.floorName ?? '',
      zoneId: dto.zoneId ?? '',
      zoneName: dto.zoneName ?? '',
      roomType: dto.roomType ?? '',
      description: dto.description ?? '',
      capacity: dto.capacity ?? null,
      area: dto.area ?? null,
      status: (dto.status ?? 'Active').toLowerCase() === 'inactive' ? 'Inactive' : 'Active'
    };
  }

  private toRequest(r: RoomRecord): object {
    return {
      name: r.name,
      code: r.code,
      floorId: r.floorId,
      zoneId: r.zoneId || null,
      roomType: r.roomType || null,
      description: r.description || null,
      capacity: r.capacity,
      area: r.area,
      status: r.status
    };
  }
}
