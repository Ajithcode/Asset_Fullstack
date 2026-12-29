import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { AssetLinkRecord, LinkHistoryEntry, LinkStatus, LinkedAsset, RegisterAsset, RelationshipType } from './asset-link.model';

/**
 * Asset Linking API of the WIP service (port 5440): /api/asset-links (links, summary, form options with the asset
 * register, clone, delete). Dates on this screen are typed as DD-Mmm-YYYY; the API takes and returns ISO dates.
 */

interface AssetRefDto {
  code: string;
  name: string | null;
  type: string | null;
  location: string | null;
  relationship: string | null;
  status: string | null;
}

/** Row of GET /api/asset-links */
interface AssetLinkDto {
  id: string;
  linkNo: string;
  primary: AssetRefDto;
  linked: AssetRefDto[];
  relationshipType: string;
  linkLevel: string | null;
  status: string;
  effectiveFrom: string | null;
  effectiveTo: string | null;
  description: string | null;
  usedIn: string[] | null;
  dependency: string | null;
  createdOn: string | null;
}

/** GET /api/asset-links/summary */
export interface AssetLinkSummary {
  total: number;
  active: number;
  inactive: number;
  linkedAssets: number;
  primaryAssets: number;
  relationshipTypes: number;
}

/** GET /api/asset-links/form-options */
export interface AssetLinkOptions {
  register: RegisterAsset[];
  relationships: string[];
  levels: string[];
  assetTypes: string[];
  locations: string[];
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

/** ISO date → "DD-Mmm-YYYY" ('' for none). */
export function toDmy(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : `${pad(d.getDate())}-${MONTHS[d.getMonth()]}-${d.getFullYear()}`;
}

/** ISO date-time → "DD-Mmm-YYYY HH:mm". */
export function toDmyTime(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : `${toDmy(iso)} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** "DD-Mmm-YYYY" (or YYYY-MM-DD) → "YYYY-MM-DD"; null when blank or unreadable. */
export function fromDmy(text: string | null | undefined): string | null {
  const t = (text ?? '').trim();
  if (!t || t === '–' || t === '-') return null;
  if (/^\d{4}-\d{2}-\d{2}/.test(t)) return t.slice(0, 10);
  const m = /^(\d{1,2})[-\s/]([A-Za-z]{3})[A-Za-z]*[-\s/](\d{4})$/.exec(t);
  if (!m) return null;
  const month = MONTHS.findIndex((x) => x.toLowerCase() === m[2].toLowerCase());
  return month < 0 ? null : `${m[3]}-${pad(month + 1)}-${pad(Number(m[1]))}`;
}

const status = (s: string | null | undefined): LinkStatus => (s === 'Inactive' ? 'Inactive' : 'Active');

function toRegister(a: AssetRefDto): RegisterAsset {
  return { code: a.code, name: a.name ?? a.code, type: a.type ?? '', location: a.location ?? '', status: status(a.status) };
}

function toLinked(a: AssetRefDto): LinkedAsset {
  return { code: a.code, name: a.name ?? a.code, type: a.type ?? '', relationship: a.relationship ?? '', status: status(a.status) };
}

function toRecord(d: AssetLinkDto): AssetLinkRecord {
  return {
    uid: d.id,
    id: d.linkNo,
    primary: toRegister(d.primary),
    linked: (d.linked ?? []).map(toLinked),
    relationship: d.relationshipType as RelationshipType,
    level: d.linkLevel ?? '',
    status: status(d.status),
    effectiveFrom: toDmy(d.effectiveFrom),
    effectiveTo: toDmy(d.effectiveTo),
    description: d.description ?? '',
    createdOn: toDmyTime(d.createdOn),
    usedIn: d.usedIn ?? [],
    dependency: d.dependency ?? '',
    history: [],
  };
}

/** GET /api/asset-links/asset/{code}: every link the asset is in, as parent and as child. */
export interface AssetLinksOfAsset {
  asParent: AssetLinkRecord[];
  asChild: AssetLinkRecord[];
  descendants: number;
}

/** Filters of GET /api/asset-links/export */
export interface AssetLinkExportFilter {
  search?: string;
  relationship?: string;
  assetType?: string;
  location?: string;
  status?: string;
}

/** A row of the WIP asset register (/api/asset-linkings, AssetLinkingResponse) */
export interface RegisterRecord {
  id: string;
  assetId: string;
  assetName: string | null;
  assetType: string | null;
  serialNumber: string | null;
  rfidTag: string | null;
  iotDeviceId: string | null;
  currentStatus: string | null;
  utilizationStatus: string | null;
  lastMaintenanceDate: string | null;
  condition: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  status: string | null;
}

/** Editable fields of a register asset (CreateAssetLinkingRequest / UpdateAssetLinkingRequest) */
export interface RegisterInput {
  assetName: string | null;
  assetType: string | null;
  serialNumber: string | null;
  rfidTag: string | null;
  iotDeviceId: string | null;
  currentStatus: string | null;
  utilizationStatus: string | null;
  lastMaintenanceDate: string | null;
  condition: string | null;
}

/** Body of POST /api/asset-links and PUT /api/asset-links/{id} (SaveAssetLinkRequest) */
export interface AssetLinkInput {
  primary: RegisterAsset;
  linked: LinkedAsset[];
  relationship: string;
  level: string;
  effectiveFrom: string;
  effectiveTo: string;
  description: string;
  status: LinkStatus;
  usedIn: string[];
  dependency: string;
}

@Injectable({ providedIn: 'root' })
export class AssetLinkingApiService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.wipApiUrl}api/asset-links`;

  list(): Observable<AssetLinkRecord[]> {
    const params = new HttpParams().set('page', 1).set('pageSize', 500).set('sortDir', 'desc');
    return this.http.get<{ items: AssetLinkDto[] }>(this.url, { params }).pipe(map((r) => (r.items ?? []).map(toRecord)));
  }

  summary(): Observable<AssetLinkSummary> {
    return this.http.get<AssetLinkSummary>(`${this.url}/summary`);
  }

  options(): Observable<AssetLinkOptions> {
    return this.http
      .get<{ assets: AssetRefDto[]; relationships: string[]; levels: string[]; assetTypes: string[]; locations: string[] }>(`${this.url}/form-options`)
      .pipe(
        map((o) => ({
          register: (o.assets ?? []).map(toRegister),
          relationships: o.relationships ?? [],
          levels: o.levels ?? [],
          assetTypes: o.assetTypes ?? [],
          locations: o.locations ?? [],
        })),
      );
  }

  /** History of one link (GET /api/asset-links/{id}), newest first. */
  history(uid: string): Observable<LinkHistoryEntry[]> {
    return this.http
      .get<{ history: { at: string; by: string | null; action: string }[] }>(`${this.url}/${encodeURIComponent(uid)}`)
      .pipe(map((r) => (r.history ?? []).map((h) => ({ at: toDmyTime(h.at), by: h.by ?? '—', action: h.action }))));
  }

  create(input: AssetLinkInput): Observable<AssetLinkRecord> {
    return this.http.post<AssetLinkDto>(this.url, this.body(input)).pipe(map(toRecord));
  }

  update(uid: string, input: AssetLinkInput): Observable<AssetLinkRecord> {
    return this.http.put<AssetLinkDto>(`${this.url}/${encodeURIComponent(uid)}`, this.body(input)).pipe(map(toRecord));
  }

  clone(uid: string): Observable<AssetLinkRecord> {
    return this.http.post<AssetLinkDto>(`${this.url}/${encodeURIComponent(uid)}/clone`, {}).pipe(map(toRecord));
  }

  remove(uid: string): Observable<unknown> {
    return this.http.delete(`${this.url}/${encodeURIComponent(uid)}`);
  }

  /** PATCH /{id}/status: Active or Inactive. */
  setStatus(uid: string, status: LinkStatus, reason?: string): Observable<AssetLinkRecord> {
    return this.http.patch<AssetLinkDto>(`${this.url}/${encodeURIComponent(uid)}/status`, { status, reason: reason ?? null }).pipe(map(toRecord));
  }

  /** GET /export: the links matching the filters as CSV. */
  exportCsv(f: AssetLinkExportFilter): Observable<Blob> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  /** GET /asset/{code} */
  linksOfAsset(code: string): Observable<AssetLinksOfAsset> {
    return this.http
      .get<{ asParent: AssetLinkDto[]; asChild: AssetLinkDto[]; descendants: number }>(`${this.url}/asset/${encodeURIComponent(code)}`)
      .pipe(map((r) => ({ asParent: (r.asParent ?? []).map(toRecord), asChild: (r.asChild ?? []).map(toRecord), descendants: r.descendants ?? 0 })));
  }

  // ===== WIP asset register (/api/asset-linkings) =====

  private readonly registerUrl = `${environment.wipApiUrl}api/asset-linkings`;

  registerList(): Observable<RegisterRecord[]> {
    return this.http.get<RegisterRecord[]>(this.registerUrl);
  }

  registerGet(id: string): Observable<RegisterRecord> {
    return this.http.get<RegisterRecord>(`${this.registerUrl}/${encodeURIComponent(id)}`);
  }

  /** GET /api/asset-linkings/asset/{assetId} (404 when the asset is not in the register). */
  registerByAsset(assetId: string): Observable<RegisterRecord> {
    return this.http.get<RegisterRecord>(`${this.registerUrl}/asset/${encodeURIComponent(assetId)}`);
  }

  /** POST /api/asset-linkings (AssetId required; client / tenant / user stamped from the session). */
  registerCreate(assetId: string, input: RegisterInput, user: { clientId?: string | null; tenantId?: string | null; userName?: string | null } | null): Observable<RegisterRecord> {
    return this.http.post<RegisterRecord>(this.registerUrl, {
      assetId, ...input, createdBy: user?.userName ?? null, clientId: user?.clientId ?? null, tenantId: user?.tenantId ?? null, status: 'Active',
    });
  }

  /** PUT /api/asset-linkings/{id} (every field is replaced; CurrentStatus required). */
  registerUpdate(id: string, input: RegisterInput, userName: string | null): Observable<RegisterRecord> {
    return this.http.put<RegisterRecord>(`${this.registerUrl}/${encodeURIComponent(id)}`, { ...input, updatedBy: userName, status: null });
  }

  registerDelete(id: string): Observable<unknown> {
    return this.http.delete(`${this.registerUrl}/${encodeURIComponent(id)}`);
  }

  private body(i: AssetLinkInput) {
    const ref = (a: { code: string; name: string; type: string }, extra: { location?: string; relationship?: string; status?: string }) => ({
      code: a.code,
      name: a.name,
      type: a.type,
      location: extra.location ?? null,
      relationship: extra.relationship ?? null,
      status: extra.status ?? null,
    });
    return {
      primary: ref(i.primary, { location: i.primary.location }),
      linked: i.linked.map((a) => ref(a, { relationship: a.relationship, status: a.status })),
      relationshipType: i.relationship,
      linkLevel: i.level,
      effectiveFrom: fromDmy(i.effectiveFrom),
      effectiveTo: fromDmy(i.effectiveTo),
      description: i.description.trim() || null,
      status: i.status,
      usedIn: i.usedIn,
      dependency: i.dependency || null,
    };
  }
}
