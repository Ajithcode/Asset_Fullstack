import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, forkJoin, map, of } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { MC_API, mcParams } from '../mc-api';

/*
 * Asset Movement flow (Movement Request → Approval → Dispatch / Transit → Receipt / History) of the
 * Movement & Custody service. Interfaces mirror A360.MovementCustody.Api Contracts/AssetMovementContracts.cs,
 * Contracts/MovementBoardContracts.cs, Integration/MovementTracking.cs and Domain/Entities/AssetMovement.cs (JSON camelCase).
 */

/** Stored statuses (AssetMovementStatus). */
export type MovementStatus = 'Draft' | 'Requested' | 'Approved' | 'Rejected' | 'In Transit' | 'Received' | 'Cancelled';

export interface MovementAsset {
  assetId: string;
  assetTag?: string | null;
  assetName?: string | null;
  serialNumber?: string | null;
  category?: string | null;
  condition?: string | null;
}

export interface MovementLocation {
  siteId?: string | null;
  siteName?: string | null;
  buildingId?: string | null;
  buildingName?: string | null;
  floorId?: string | null;
  floorName?: string | null;
  zoneId?: string | null;
  zoneName?: string | null;
  roomId?: string | null;
  roomName?: string | null;
  address?: string | null;
  /** Built on the server, e.g. "Plant A › Store". */
  locationPath?: string | null;
}

export interface MovementBusinessUnit { id?: string | null; code?: string | null; name: string; }

/** Waiting, Pending, Approved, Rejected or Skipped. */
export interface MovementApprovalStep {
  level: number;
  role: string;
  userName?: string | null;
  name?: string | null;
  status: string;
  actedBy?: string | null;
  actedAt?: string | null;
  remarks?: string | null;
}

/** A file uploaded through the Media service: gate pass, delivery note, photos. */
export interface MovementAttachment { fileName: string; fileUrl: string; contentType?: string | null; fileSize?: number | null; }

export interface MovementApproverRequest { role: string; userName?: string | null; name?: string | null; }

/** POST /api/asset-movements, POST /drafts, PUT /{id} and each item of POST /bulk. */
export interface AssetMovementRequest {
  movementType?: string | null;
  assets?: MovementAsset[] | null;
  fromLocation?: MovementLocation | null;
  toLocation?: MovementLocation | null;
  reason?: string | null;
  priority?: string | null;
  scheduledDate?: string | null;
  remarks?: string | null;
  attachments?: MovementAttachment[] | null;
  title?: string | null;
  businessUnit?: MovementBusinessUnit | null;
  requestedByName?: string | null;
  requiredBy?: string | null;
  approvers?: MovementApproverRequest[] | null;
}

export interface AssetMovement {
  id: string;
  movementNumber: string;
  movementType: string;
  assets: MovementAsset[];
  fromLocation: MovementLocation;
  toLocation: MovementLocation;
  reason?: string | null;
  priority?: string | null;
  status?: MovementStatus | string | null;
  requestedBy?: string | null;
  requestedAt?: string | null;
  requestedByName?: string | null;
  title?: string | null;
  businessUnit?: MovementBusinessUnit | null;
  requiredBy?: string | null;
  approvalSteps: MovementApprovalStep[];
  scheduledDate?: string | null;
  approvedBy?: string | null;
  approvedAt?: string | null;
  rejectionReason?: string | null;
  dispatchedBy?: string | null;
  dispatchedAt?: string | null;
  carrier?: string | null;
  trackingReference?: string | null;
  receivedBy?: string | null;
  receivedAt?: string | null;
  receivedCondition?: string | null;
  cancellationReason?: string | null;
  remarks?: string | null;
  attachments: MovementAttachment[];
  createdBy?: string | null;
  createdAt?: string | null;
  updatedBy?: string | null;
  updatedAt?: string | null;
  clientId?: string | null;
  tenantId?: string | null;
}

export interface AssetMovementSummary { total: number; requested: number; approved: number; inTransit: number; received: number; rejected: number; cancelled: number; }

/** state: done, current, upcoming, rejected or skipped. */
export interface MovementWorkflowStage {
  key: string; label: string; state: string; role?: string | null; assigneeName?: string | null; actedBy?: string | null; at?: string | null; remarks?: string | null; badge?: string | null;
}
export interface MovementWorkflow { movementId?: string | null; movementNumber?: string | null; status?: string | null; stages: MovementWorkflowStage[]; }

export interface MovementAssetOption {
  assetId: string; assetCode: string; assetTag?: string | null; assetName?: string | null; category?: string | null; assetType?: string | null; model?: string | null; location?: string | null;
  /** Set when the asset is already in another open movement and cannot be picked. */
  openMovementNumber?: string | null;
}
export interface MovementAssetOptionsPage { assets: MovementAssetOption[]; page: number; pageSize: number; totalCount: number; totalPages: number; }

export interface AssetMovementOptions { movementTypes: string[]; statuses: string[]; priorities: string[]; }

/** Board status names: Pending Approval, Approved, In Transit, Completed, Rejected, Cancelled. */
export type BoardStatus = 'Pending Approval' | 'Approved' | 'In Transit' | 'Completed' | 'Rejected' | 'Cancelled';
export type BoardView = 'requests' | 'my-requests' | 'awaiting-my-approval';
export type BoardStage = 'request' | 'approval' | 'dispatch' | 'receipt';

export interface MovementBoardQuery {
  view?: BoardView; stage?: BoardStage; movementType?: string; status?: string; priority?: string; from?: string; to?: string; search?: string; page?: number; pageSize?: number;
}
export interface MovementBoardSummary { totalRequests: number; approved: number; inProgress: number; pendingApproval: number; rejected: number; completedThisMonth: number; }
export interface MovementBoardFilters { movementTypes: string[]; statuses: string[]; priorities: string[]; views: string[]; stages: string[]; }
export interface MovementBoardRow {
  id: string; requestNumber: string; requestDate?: string | null; movementType: string; assetCount: number; assetLabels: string[];
  fromLocation?: string | null; toLocation?: string | null; requestedBy?: string | null; approver?: string | null; priority?: string | null; scheduledDate?: string | null;
  status: BoardStatus | string;
  /** True when the signed-in user may approve or reject this request now. */
  canApprove: boolean;
}
export interface MovementBoardPage {
  view: string; stage: string; rows: MovementBoardRow[]; page: number; pageSize: number; totalCount: number; totalPages: number;
  viewCounts: { requests: number; myRequests: number; awaitingMyApproval: number };
}

export interface MovementListQuery { search?: string; status?: string; movementType?: string; assetId?: string; from?: string; to?: string; }

/** Connectivity: Online, Idle, Offline or Unknown. */
export interface MovementAssetTracking {
  assetId: string; assetTag?: string | null; observedLocation?: string | null; lastSeenAt?: string | null; connectivity: string; battery?: number | null; batteryState?: string | null;
  latitude?: number | null; longitude?: number | null; fixAt?: string | null; speedKmh?: number | null; distanceKm?: number | null; eta?: string | null;
}
export interface MovementTracking {
  movementId: string; movementNumber: string; status: string; destination?: string | null; destinationLatitude?: number | null; destinationLongitude?: number | null; eta?: string | null;
  assets: MovementAssetTracking[];
}

/** A pickable place for From / To Location: a site, a building or a floor (Master Data location hierarchy). */
export interface MovementPlace { label: string; location: MovementLocation; }

@Injectable({ providedIn: 'root' })
export class AssetMovementApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}asset-movements`;
  private readonly masterUrl = `${environment.assetMasterDataApiUrl}api/master-data`;

  /* ---- movements ---- */
  list(q: MovementListQuery = {}): Observable<AssetMovement[]> {
    return this.http.get<AssetMovement[]>(this.base, { params: mcParams({ ...q }) });
  }
  get(id: string): Observable<AssetMovement> { return this.http.get<AssetMovement>(`${this.base}/${id}`); }
  create(body: AssetMovementRequest): Observable<AssetMovement> { return this.http.post<AssetMovement>(this.base, body); }
  createDraft(body: AssetMovementRequest): Observable<AssetMovement> { return this.http.post<AssetMovement>(`${this.base}/drafts`, body); }
  drafts(): Observable<AssetMovement[]> { return this.http.get<AssetMovement[]>(`${this.base}/drafts`, { params: mcParams() }); }
  bulk(requests: AssetMovementRequest[]): Observable<AssetMovement[]> { return this.http.post<AssetMovement[]>(`${this.base}/bulk`, { requests }); }
  update(id: string, body: AssetMovementRequest): Observable<AssetMovement> { return this.http.put<AssetMovement>(`${this.base}/${id}`, body); }
  remove(id: string): Observable<void> { return this.http.delete<void>(`${this.base}/${id}`); }

  submit(id: string): Observable<AssetMovement> { return this.http.post<AssetMovement>(`${this.base}/${id}/submit`, {}); }
  approve(id: string, remarks?: string): Observable<AssetMovement> { return this.http.post<AssetMovement>(`${this.base}/${id}/approve`, { remarks: remarks || null }); }
  reject(id: string, reason: string): Observable<AssetMovement> { return this.http.post<AssetMovement>(`${this.base}/${id}/reject`, { reason }); }
  dispatch(id: string, body: { carrier?: string | null; trackingReference?: string | null; dispatchedAt?: string | null; remarks?: string | null }): Observable<AssetMovement> {
    return this.http.post<AssetMovement>(`${this.base}/${id}/dispatch`, body);
  }
  receive(id: string, body: { receivedCondition?: string | null; receivedAt?: string | null; remarks?: string | null }): Observable<AssetMovement> {
    return this.http.post<AssetMovement>(`${this.base}/${id}/receive`, body);
  }
  cancel(id: string, reason: string): Observable<AssetMovement> { return this.http.post<AssetMovement>(`${this.base}/${id}/cancel`, { reason }); }

  tracking(id: string): Observable<MovementTracking> { return this.http.get<MovementTracking>(`${this.base}/${id}/tracking`); }
  workflow(id: string): Observable<MovementWorkflow> { return this.http.get<MovementWorkflow>(`${this.base}/${id}/workflow`); }
  workflowTemplate(): Observable<MovementWorkflow> { return this.http.get<MovementWorkflow>(`${this.base}/workflow-template`); }

  assetOptions(q: { search?: string; category?: string; location?: string; excludeMovementId?: string; page?: number; pageSize?: number } = {}): Observable<MovementAssetOptionsPage> {
    return this.http.get<MovementAssetOptionsPage>(`${this.base}/asset-options`, { params: mcParams({ ...q }) });
  }
  options(): Observable<AssetMovementOptions> { return this.http.get<AssetMovementOptions>(`${this.base}/options`); }
  summary(): Observable<AssetMovementSummary> { return this.http.get<AssetMovementSummary>(`${this.base}/summary`, { params: mcParams() }); }

  /* ---- board ---- */
  board(q: MovementBoardQuery): Observable<MovementBoardPage> {
    return this.http.get<MovementBoardPage>(`${this.base}/board`, { params: mcParams({ ...q }) });
  }
  boardSummary(): Observable<MovementBoardSummary> { return this.http.get<MovementBoardSummary>(`${this.base}/board/summary`, { params: mcParams() }); }
  boardFilters(): Observable<MovementBoardFilters> { return this.http.get<MovementBoardFilters>(`${this.base}/board/filters`); }
  /** CSV of every row of the view and stage with the filters applied. */
  boardExport(q: MovementBoardQuery): Observable<HttpResponse<Blob>> {
    const { page: _p, pageSize: _s, ...rest } = q;
    return this.http.get(`${this.base}/board/export`, { params: mcParams({ ...rest }), responseType: 'blob', observe: 'response' });
  }

  /* ---- form sources outside the Movement & Custody service ---- */

  /** Master Data business units (GET /api/master-data/business-units). */
  businessUnits(): Observable<MovementBusinessUnit[]> {
    return this.http.get<MasterRow[]>(`${this.masterUrl}/business-units`, { params: mcParams() }).pipe(
      map((rows) => active(rows).map((r) => ({ id: r.id, code: r.code ?? null, name: String(r['businessUnitName'] ?? r['name'] ?? r.code ?? r.id) })))
    );
  }

  /** Sites, buildings and floors of Master Data as pickable places, sorted by path. */
  places(): Observable<MovementPlace[]> {
    const get = (resource: string) => this.http.get<MasterRow[]>(`${this.masterUrl}/${resource}`, { params: mcParams() }).pipe(map(active), catchError(() => of([] as MasterRow[])));
    return forkJoin([get('sites'), get('buildings'), get('floors')]).pipe(
      map(([sites, buildings, floors]) => {
        const siteName = new Map(sites.map((s) => [s.id, String(s['siteName'] ?? s['name'] ?? s.id)]));
        const out: MovementPlace[] = [];
        for (const s of sites) out.push(place({ siteId: s.id, siteName: siteName.get(s.id) }));
        for (const b of buildings) {
          const site = ref(b['site']);
          out.push(place({ siteId: site?.id ?? null, siteName: site?.name ?? (site?.id ? siteName.get(site.id) : null), buildingId: b.id, buildingName: String(b['name'] ?? b.id) }));
        }
        for (const f of floors) {
          const site = ref(f['site']);
          out.push(place({
            siteId: site?.id ?? null, siteName: site?.name ?? (site?.id ? siteName.get(site.id) : null),
            buildingId: text(f['buildingId']), buildingName: text(f['buildingName']), floorId: f.id, floorName: String(f['name'] ?? f.id)
          }));
        }
        return out.filter((p) => p.location.siteId || p.location.siteName).sort((a, b) => a.label.localeCompare(b.label));
      })
    );
  }

  /** POST api/media/upload (multipart `file` + `category`) → the movement attachment to save with the request. */
  upload(file: File): Observable<MovementAttachment> {
    const form = new FormData();
    form.append('file', file);
    form.append('category', 'asset-movements');
    return this.http.post<{ url: string }>(`${environment.mediaApiUrl}api/media/upload`, form).pipe(
      map((r) => ({ fileName: file.name, fileUrl: r?.url ?? '', contentType: file.type || null, fileSize: file.size }))
    );
  }
}

type MasterRow = Record<string, unknown> & { id: string; code?: string | null; status?: string | null };
const active = (rows: MasterRow[] | { items?: MasterRow[] } | null): MasterRow[] =>
  (Array.isArray(rows) ? rows : rows?.items ?? []).filter((r) => r.id && r['isDeleted'] !== true && !/^(inactive|disabled|deleted)$/i.test(String(r.status ?? '')));
const ref = (v: unknown): { id?: string; name?: string } | null => (v && typeof v === 'object' ? (v as { id?: string; name?: string }) : null);
const text = (v: unknown): string | null => (typeof v === 'string' && v ? v : null);
function place(location: MovementLocation): MovementPlace {
  return { label: [location.siteName, location.buildingName, location.floorName].filter(Boolean).join(' › '), location };
}

/* ---- display helpers shared by the movement pages ---- */

/** "18 Nov 2026, 10:24 AM", or "–" when missing. */
export function fmtDateTime(iso?: string | null): string {
  if (!iso) return '–';
  const d = new Date(iso);
  return isNaN(d.getTime()) ? '–' : d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true }).replace(/am|pm/i, (x) => x.toUpperCase());
}
/** "18 Nov 2026", or "–" when missing. */
export function fmtDate(iso?: string | null): string {
  if (!iso) return '–';
  const d = new Date(iso.length === 10 ? iso + 'T00:00:00' : iso);
  return isNaN(d.getTime()) ? '–' : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}
/** Location as shown: the server's path, else the address. */
export function placeText(l?: MovementLocation | null): string {
  return l?.locationPath || [l?.siteName, l?.buildingName, l?.floorName, l?.zoneName, l?.roomName].filter(Boolean).join(' › ') || l?.address || '–';
}
/** yyyy-mm-dd of a local day. */
export function isoDay(ms: number): string {
  const d = new Date(ms);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
/** The header date range ([from, toExclusive] ms) as the service's from / to days. */
export function rangeParams(range: [number, number] | null): { from?: string; to?: string } {
  if (!range) return {};
  const [a, b] = range;
  return { from: a > -8e15 ? isoDay(a) : undefined, to: b < 8e15 ? isoDay(b - 1) : undefined };
}
export function initialsOf(n?: string | null): string {
  return (n ?? '').replace(/[^A-Za-z ]/g, ' ').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase() || '–';
}
/** Movement-type chip class used by the pages' CSS (transfer, relocation, deployment, return). */
export function typeKey(t?: string | null): string {
  return (t ?? '').toLowerCase().split(/[^a-z]/)[0];
}
