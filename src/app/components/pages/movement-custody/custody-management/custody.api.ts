import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { map } from 'rxjs/operators';
import { environment } from '../../../../../environments/environment';
import { MC_API, mcParams } from '../mc-api';

/** Custodian (A360.MovementCustody.Domain.Entities.Custodian). custodianType: Employee, Department, Vendor or Other. */
export interface Custodian {
  custodianType: string;
  custodianId?: string | null;
  custodianCode?: string | null;
  custodianName: string;
  departmentName?: string | null;
  designation?: string | null;
  businessUnit?: string | null;
  email?: string | null;
  phone?: string | null;
}

/** One Extend Custody / Extend Check-Out (CustodyExtension). */
export interface CustodyExtension {
  previousExpectedReturnDate: string | null;
  newExpectedReturnDate: string;
  reason: string;
  extendedBy: string | null;
  extendedAt: string;
}

/** CustodyRecordResponse. status is Checked Out, Returned, Handed Over or Released. */
export interface CustodyRecord {
  id: string;
  custodyNumber: string;
  assetId: string;
  assetTag: string | null;
  assetName: string | null;
  custodian: Custodian;
  custodyType: string | null;
  purpose: string | null;
  status: string | null;
  isOverdue: boolean;
  checkedOutBy: string | null;
  checkedOutAt: string;
  conditionOut: string | null;
  expectedReturnDate: string | null;
  acknowledged: boolean;
  acknowledgedAt: string | null;
  returnedTo: string | null;
  returnedAt: string | null;
  conditionIn: string | null;
  returnRemarks: string | null;
  previousCustodyId: string | null;
  nextCustodyId: string | null;
  assetMovementId: string | null;
  remarks: string | null;
  extensions: CustodyExtension[];
  releaseReason: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  clientId: string | null;
  tenantId: string | null;
}

/** CustodySummaryResponse (/api/custody-records/summary). */
export interface CustodySummary {
  checkedOut: number;
  overdue: number;
  dueThisWeek: number;
  returnedThisMonth: number;
  awaitingAcknowledgement: number;
}

/** CustodyOptionsResponse. */
export interface CustodyOptions {
  custodianTypes: string[];
  statuses: string[];
  custodyTypes: string[];
  conditions: string[];
}

/** CustodyAssetInfo: the asset as registered in the Asset service. */
export interface CustodyAssetInfo {
  assetId: string;
  assetCode: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  model: string | null;
  serialNumber: string | null;
  imageUrl: string | null;
  location: string | null;
}

/** CustodyTimelineEntry. state: done, upcoming (or skipped on check-out timelines). */
export interface CustodyTimelineEntry {
  key: string;
  title: string;
  state: string;
  at: string | null;
  description: string | null;
  by: string | null;
  custodyId: string | null;
  expectedReturnDate?: string | null;
}

/** CustodyActionInfo: a button of the actions panel. */
export interface CustodyActionInfo {
  key: string;
  label: string;
  enabled: boolean;
  disabledReason: string | null;
  method: string;
  path: string;
}

/** CustodyDetailsResponse (/api/custody-records/{id}/details). */
export interface CustodyDetails {
  record: CustodyRecord;
  status: string;
  asset: CustodyAssetInfo;
  custodian: Custodian;
  timeline: CustodyTimelineEntry[];
  actions: CustodyActionInfo[];
}

/** CustodyBoardSummaryResponse: the six cards of Custody Management. */
export interface CustodyBoardSummary {
  assetsUnderCustody: number;
  activeCustodians: number;
  custodyTransfersThisMonth: number;
  overdueReturns: number;
  custodyExceptions: number;
  custodyCompliancePercent: number;
}

export interface CustodyBoardCustodianOption { key: string; name: string; custodianType: string | null; }

export interface CustodyBoardFilters {
  categories: string[];
  assetTypes: string[];
  custodians: CustodyBoardCustodianOption[];
  statuses: string[];
  locations: string[];
  tabs: string[];
}

export interface CustodyBoardTabCounts { register: number; pendingHandover: number; transfers: number; overdue: number; history: number; }

/** CustodyBoardRow. status: In Custody, Pending Handover, Overdue, Returned, Handed Over or Released. */
export interface CustodyBoardRow {
  custodyId: string;
  custodyNumber: string;
  assetId: string;
  assetCode: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  model: string | null;
  custodian: Custodian;
  custodyType: string | null;
  custodyFrom: string;
  expectedUntil: string | null;
  returnedAt: string | null;
  location: string | null;
  status: string;
  acknowledged: boolean;
  transferredFrom: string | null;
  previousCustodyId: string | null;
  nextCustodyId: string | null;
}

export interface CustodyBoardPage {
  tab: string;
  rows: CustodyBoardRow[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  tabCounts: CustodyBoardTabCounts;
}

export type CustodyBoardTab = 'register' | 'pending-handover' | 'transfers' | 'overdue' | 'history';

/** CustodyBoardQuery: every filter optional. date: only custody open on that day (YYYY-MM-DD). */
export interface CustodyBoardQuery {
  tab?: CustodyBoardTab;
  category?: string;
  assetType?: string;
  custodian?: string;
  status?: string;
  location?: string;
  date?: string;
  search?: string;
}

/** CheckOutCustodyRequest (Assign Custody). */
export interface CheckOutCustodyRequest {
  assetId: string;
  assetTag?: string | null;
  assetName?: string | null;
  custodian: Custodian;
  custodyType?: string | null;
  purpose?: string | null;
  checkedOutAt?: string | null;
  conditionOut?: string | null;
  expectedReturnDate?: string | null;
  assetMovementId?: string | null;
  remarks?: string | null;
}

/** UpdateCustodyRequest. */
export interface UpdateCustodyRequest { custodyType?: string | null; purpose?: string | null; expectedReturnDate?: string | null; remarks?: string | null; }
/** HandoverCustodyRequest (Transfer Custody / Handover). */
export interface HandoverCustodyRequest {
  custodian: Custodian;
  custodyType?: string | null;
  purpose?: string | null;
  handedOverAt?: string | null;
  condition?: string | null;
  expectedReturnDate?: string | null;
  remarks?: string | null;
}
export interface ReturnCustodyRequest { returnedAt?: string | null; conditionIn?: string | null; remarks?: string | null; }
export interface ExtendCustodyRequest { newExpectedReturnDate: string; reason: string; }
export interface ReleaseCustodyRequest { releasedAt?: string | null; reason: string; conditionIn?: string | null; remarks?: string | null; }

/** HandoverEvidenceRequest: Media service URLs; photos are added to those already kept. */
export interface HandoverEvidenceRequest { senderSignatureUrl?: string | null; receiverSignatureUrl?: string | null; photoUrls?: string[] | null; source?: string | null; }
/** HandoverEvidence as saved on the custody record. */
export interface HandoverEvidence {
  senderSignatureUrl: string | null; receiverSignatureUrl: string | null; photoUrls: string[]; source: string | null; capturedBy: string | null; capturedAt: string | null;
}
/** Response of POST /{id}/evidence. complete: both signatures and at least one photo (rule CR-04). */
export interface HandoverEvidenceResult { id: string; custodyNumber: string; evidence: HandoverEvidence; complete: boolean; }
/** Body of POST /{id}/confirm: periodic re-confirmation by the custodian (condition required). */
export interface CustodyConfirmationRequest { condition: string; remarks?: string | null; photoUrls?: string[] | null; }
/** One stored confirmation. */
export interface CustodyConfirmation { confirmedAt: string; confirmedBy?: { userId?: string | null; userName?: string | null } | null; condition: string; remarks?: string | null; photoUrls?: string[]; }
/** Response of POST /{id}/confirm. */
export interface CustodyConfirmationResult { id: string; custodyNumber: string; lastConfirmedAt: string | null; confirmations: CustodyConfirmation[]; }

/** Response of PUT /{id}/secondary-custodian. */
export interface SecondaryCustodianResult { id: string; custodyNumber: string; secondaryCustodian: Custodian | null; }

const BASE = `${MC_API}custody-records`;

/** Custody records (/api/custody-records) and the Custody Management board (/api/custody-records/board). */
@Injectable({ providedIn: 'root' })
export class CustodyApi {
  private readonly http = inject(HttpClient);

  boardSummary(): Observable<CustodyBoardSummary> { return this.http.get<CustodyBoardSummary>(`${BASE}/board/summary`, { params: mcParams() }); }
  boardFilters(): Observable<CustodyBoardFilters> { return this.http.get<CustodyBoardFilters>(`${BASE}/board/filters`, { params: mcParams() }); }
  board(query: CustodyBoardQuery, page = 1, pageSize = 10): Observable<CustodyBoardPage> {
    return this.http.get<CustodyBoardPage>(`${BASE}/board`, { params: mcParams({ ...query, page, pageSize }) });
  }
  exportBoard(query: CustodyBoardQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${BASE}/board/export`, { params: mcParams({ ...query }), responseType: 'blob', observe: 'response' });
  }

  list(filter: { search?: string; status?: string; assetId?: string; custodianId?: string } = {}): Observable<CustodyRecord[]> {
    return this.http.get<CustodyRecord[]>(BASE, { params: mcParams(filter) });
  }
  summary(): Observable<CustodySummary> { return this.http.get<CustodySummary>(`${BASE}/summary`, { params: mcParams() }); }
  options(): Observable<CustodyOptions> { return this.http.get<CustodyOptions>(`${BASE}/options`, { params: mcParams() }); }
  get(id: string): Observable<CustodyRecord> { return this.http.get<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}`); }
  details(id: string): Observable<CustodyDetails> { return this.http.get<CustodyDetails>(`${BASE}/${encodeURIComponent(id)}/details`); }
  report(id: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`${BASE}/${encodeURIComponent(id)}/report`, { responseType: 'blob', observe: 'response' });
  }
  currentForAsset(assetId: string): Observable<CustodyRecord> { return this.http.get<CustodyRecord>(`${BASE}/assets/${encodeURIComponent(assetId)}/current`); }
  historyForAsset(assetId: string): Observable<CustodyRecord[]> { return this.http.get<CustodyRecord[]>(`${BASE}/assets/${encodeURIComponent(assetId)}/history`); }

  checkOut(body: CheckOutCustodyRequest): Observable<CustodyRecord> { return this.http.post<CustodyRecord>(BASE, body); }
  update(id: string, body: UpdateCustodyRequest): Observable<CustodyRecord> { return this.http.put<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}`, body); }
  remove(id: string): Observable<void> { return this.http.delete<void>(`${BASE}/${encodeURIComponent(id)}`); }
  acknowledge(id: string): Observable<CustodyRecord> { return this.http.post<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}/acknowledge`, {}); }
  handover(id: string, body: HandoverCustodyRequest): Observable<CustodyRecord> { return this.http.post<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}/handover`, body); }
  returnCustody(id: string, body: ReturnCustodyRequest): Observable<CustodyRecord> { return this.http.post<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}/return`, body); }
  extend(id: string, body: ExtendCustodyRequest): Observable<CustodyRecord> { return this.http.post<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}/extend`, body); }
  release(id: string, body: ReleaseCustodyRequest): Observable<CustodyRecord> { return this.http.post<CustodyRecord>(`${BASE}/${encodeURIComponent(id)}/release`, body); }

  /** CR-04: handover signatures / condition photos (URLs of files already uploaded to the Media service). JSON body, not multipart. */
  recordEvidence(id: string, body: HandoverEvidenceRequest): Observable<HandoverEvidenceResult> {
    return this.http.post<HandoverEvidenceResult>(`${BASE}/${encodeURIComponent(id)}/evidence`, body);
  }
  /** CR-05: second custodian of a high-value asset – a User Management user (user id, username or email). */
  setSecondaryCustodian(id: string, userId: string, remarks?: string | null): Observable<SecondaryCustodianResult> {
    return this.http.put<SecondaryCustodianResult>(`${BASE}/${encodeURIComponent(id)}/secondary-custodian`, { userId, remarks: remarks || null });
  }
  /** Periodic custody re-confirmation (only records in custody); clears the periodic-confirmation compliance violation. */
  confirm(id: string, body: CustodyConfirmationRequest): Observable<CustodyConfirmationResult> {
    return this.http.post<CustodyConfirmationResult>(`${BASE}/${encodeURIComponent(id)}/confirm`, body);
  }
  removeSecondaryCustodian(id: string): Observable<void> { return this.http.delete<void>(`${BASE}/${encodeURIComponent(id)}/secondary-custodian`); }

  /** POST api/media/upload (multipart `file` + `category`) → the stored file's URL, for the evidence request. */
  uploadEvidenceFile(file: File): Observable<string> {
    const form = new FormData();
    form.append('file', file);
    form.append('category', 'custody-evidence');
    return this.http.post<{ url: string }>(`${environment.mediaApiUrl}api/media/upload`, form).pipe(map((r) => r?.url ?? ''));
  }
}

/** '14 Dec 2026, 09:30 AM' from an ISO date ('–' when empty). */
export function fmtDateTime(v: string | null | undefined): string {
  if (!v) return '–';
  const d = new Date(v);
  if (isNaN(d.getTime())) return '–';
  return `${d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })}, ${d.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' })}`;
}

/** '14 Dec 2026' from an ISO date ('–' when empty). */
export function fmtDate(v: string | null | undefined): string {
  if (!v) return '–';
  const d = new Date(v);
  return isNaN(d.getTime()) ? '–' : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** ISO instant from a datetime-local / date input value (null when empty). */
export function toIso(v: string | null | undefined): string | null {
  if (!v) return null;
  const d = new Date(v);
  return isNaN(d.getTime()) ? null : d.toISOString();
}

/** Value for a datetime-local input: now (or the given date) in local time. */
export function localInput(d: Date = new Date()): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}
