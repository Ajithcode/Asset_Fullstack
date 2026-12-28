import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';

/**
 * UI-friendly building, read from Master Data (GET /api/master-data/buildings, through the gateway).
 * The old Project API (api/buildings, with project / country / area / outer zone parents) is not part of this stack.
 */
export interface AppBuilding {
  /** Master data id; the id an asset stores in its location. */
  id: string;
  /** Site the building belongs to ('' when the record has none). */
  siteId: string;
  code: string;
  buildingName: string;
  description: string;
  status: boolean;
  // Project API parents and map position: not in Master Data, kept '' so existing consumers keep compiling.
  projectId: string;
  countryId: string;
  areaId: string;
  outerZoneId: string;
  latitude: string;
  longitude: string;
}

/** Raw Master Data building: GET /api/master-data/buildings (a plain array or { items }). */
interface MdmBuildingRecord {
  id: string;
  name?: string | null;
  code?: string | null;
  description?: string | null;
  status?: string | null;
  isDeleted?: boolean;
  site?: { id?: string | null; name?: string | null } | null;
}

function toAppBuilding(r: MdmBuildingRecord): AppBuilding {
  return {
    id: r.id,
    siteId: r.site?.id ?? '',
    code: r.code ?? '',
    buildingName: r.name ?? r.code ?? r.id,
    description: r.description ?? '',
    status: !/^(inactive|disabled|deleted)$/i.test(r.status ?? ''),
    projectId: '',
    countryId: '',
    areaId: '',
    outerZoneId: '',
    latitude: '',
    longitude: '',
  };
}

@Injectable({ providedIn: 'root' })
export class BuildingService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.assetMasterDataApiUrl}api/master-data/buildings`;

  /** GET /api/master-data/buildings: the registered buildings (deleted ones left out). */
  getAll(): Observable<AppBuilding[]> {
    return this.http.get<MdmBuildingRecord[] | { items?: MdmBuildingRecord[] }>(this.url).pipe(
      map((res) => (Array.isArray(res) ? res : res?.items ?? [])),
      map((list) => list.filter((r) => r.id && r.isDeleted !== true).map(toAppBuilding)),
    );
  }
}
