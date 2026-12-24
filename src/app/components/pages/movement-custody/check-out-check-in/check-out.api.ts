import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';
import { Custodian, CustodyActionInfo, CustodyBoardCustodianOption, CustodyExtension, CustodyTimelineEntry } from '../custody-management/custody.api';

/** CheckOutLocation: a location picked from the list (id) or typed (name). */
export interface CheckOutLocation { id?: string | null; name: string; }

/** CheckOutResponse. status: Checked-Out, Overdue or Checked-In. */
export interface CheckOut {
  id: string;
  transactionNumber: string;
  assetId: string;
  assetCode: string | null;
  assetTag: string | null;
  assetName: string | null;
  checkedOutTo: Custodian;
  purpose: string;
  checkOutLocation: CheckOutLocation | null;
  remarks: string | null;
  status: string;
  isOverdue: boolean;
  checkedOutBy: string | null;
  checkedOutAt: string;
  conditionOut: string | null;
  expectedReturnAt: string;
  extensions: CustodyExtension[];
  returnedBy: string | null;
  checkedInBy: string | null;
  checkedInAt: string | null;
  conditionIn: string | null;
  returnLocation: CheckOutLocation | null;
  checkInRemarks: string | null;
  returnedOnTime: boolean | null;
  custodyRecordId: string | null;
  createdBy: string | null;
  createdAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  clientId: string | null;
  tenantId: string | null;
  reservationId: string | null;
  reservationNumber: string | null;
}

/** CheckOutOptionsResponse. */
export interface CheckOutOptions { statuses: string[]; conditions: string[]; tabs: string[]; }

/** CheckOutAssetOption: one entry of the Select Asset(s) list. */
export interface CheckOutAssetOption {
  assetId: string;
  assetCode: string;
  assetName: string | null;
  model: string | null;
  category: string | null;
  available: boolean;
  unavailableReason: string | null;
  openTransactionId: string | null;
  openTransactionNumber: string | null;
}

/** CheckOutAssetInfo: the Asset Details panel. */
export interface CheckOutAssetInfo {
  assetId: string;
  assetCode: string;
  assetTag: string | null;
  assetName: string | null;
  category: string | null;
  assetType: string | null;
  model: string | null;
  serialNumber: string | null;
  imageUrl: string | null;
  currentLocation: string | null;
  currentOwner: string | null;
  condition: string | null;
  warrantyExpiry: string | null;
}

/** CheckOutDetailsResponse. assetStatus: Checked-Out, Overdue, In Custody or Available. */
export interface CheckOutDetails {
  transaction: CheckOut | null;
  assetStatus: string;
  asset: CheckOutAssetInfo;
  timeline: CustodyTimelineEntry[];
  actions: CustodyActionInfo[];
}

export interface CheckOutBoardSummary {
  totalTransactions: number;
  checkedOutActive: number;
  checkedIn: number;
  dueToday: number;
  overdue: number;
  onTimeReturnRatePercent: number;
}

export interface CheckOutBoardFilters {
  categories: string[];
  assetTypes: string[];
  custodians: CustodyBoardCustodianOption[];
  statuses: string[];
  tabs: string[];
}

export interface CheckOutBoardTabCounts { active: number; all: number; overdue: number; dueToday: number; history: number; }

export interface CheckOutBoardRow {
  transactionId: string;
  transactionNumber: string;
  assetId: string;
  assetCode: string;
  assetName: string | null;
  model: string | null;
  category: string | null;
  assetType: string | null;
  checkedOutTo: Custodian;
  purpose: string;
  checkOutLocation: string | null;
  checkedOutAt: string;
  expectedReturnAt: string;
  checkedInAt: string | null;
  status: string;
  isDueToday: boolean;
  extensionCount: number;
}

export interface CheckOutBoardPage {
  tab: string;
  rows: CheckOutBoardRow[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  tabCounts: CheckOutBoardTabCounts;
}

export type CheckOutBoardTab = 'active' | 'all' | 'overdue' | 'due-today' | 'history';

/** CheckOutBoardQuery. date: only transactions open on that day (YYYY-MM-DD). */
export interface CheckOutBoardQuery {
  tab?: CheckOutBoardTab;
  category?: string;
  assetType?: string;
  custodian?: string;
  status?: string;
  date?: string;
  search?: string;
}

/** CheckOutAssetsRequest: one transaction (and Temporary custody record) per asset. */
export interface CheckOutAssetsRequest {
  assetIds: string[];
  checkedOutTo: Custodian;
  expectedReturnAt: string;
  location?: CheckOutLocation | null;
  purpose: string;
  remarks?: string | null;
  checkedOutAt?: string | null;
  conditionOut?: string | null;
}

export interface UpdateCheckOutRequest { purpose: string; location?: CheckOutLocation | null; remarks?: string | null; }
export interface ExtendCheckOutRequest { newExpectedReturnAt: string; reason: string; }
export interface MeterReadingInput { assetId?: string | null; meter?: string | null; value?: number | null; unit?: string | null; }
export interface CheckInRequest {
  checkedInAt?: string | null;
  returnedBy?: string | null;
  conditionIn?: string | null;
  returnLocation?: CheckOutLocation | null;
  remarks?: string | null;
  meterReadings?: MeterReadingInput[] | null;
}
export interface CheckInAssetsRequest extends CheckInRequest { assetIds: string[]; }

const BASE = `${MC_API}check-outs`;

/** Check-Out / Check-In transactions (/api/check-outs) and their board (/api/check-outs/board). */
@Injectable({ providedIn: 'root' })
export class CheckOutApi {
  private readonly http = inject(HttpClient);
  /** The board's "today" is the user's day. */
  private readonly offset = -new Date().getTimezoneOffset();

  boardSummary(): Observable<CheckOutBoardSummary> { return this.http.get<CheckOutBoardSummary>(`${BASE}/board/summary`, { params: mcParams({ utcOffsetMinutes: this.offset }) }); }
  boardFilters(): Observable<CheckOutBoardFilters> { return this.http.get<CheckOutBoardFilters>(`${BASE}/board/filters`, { params: mcParams() }); }
  board(query: CheckOutBoardQuery, page = 1, pageSize = 10): Observable<CheckOutBoardPage> {
    return this.http.get<CheckOutBoardPage>(`${BASE}/board`, { params: mcParams({ ...query, page, pageSize, utcOffsetMinutes: this.offset }) });
  }
  exportBoard(query: CheckOutBoardQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${BASE}/board/export`, { params: mcParams({ ...query, utcOffsetMinutes: this.offset }), responseType: 'blob', observe: 'response' });
  }

  /** status: Checked-Out (every open one, overdue included), Overdue or Checked-In. */
  list(filter: { search?: string; status?: string; assetId?: string; custodianId?: string } = {}): Observable<CheckOut[]> {
    return this.http.get<CheckOut[]>(BASE, { params: mcParams(filter) });
  }
  options(): Observable<CheckOutOptions> { return this.http.get<CheckOutOptions>(`${BASE}/options`, { params: mcParams() }); }
  /** mode check-out: every asset (available or not); check-in: assets with an open check-out. */
  assetOptions(mode: 'check-out' | 'check-in' = 'check-out', search = '', limit = 100): Observable<CheckOutAssetOption[]> {
    return this.http.get<CheckOutAssetOption[]>(`${BASE}/asset-options`, { params: mcParams({ mode, search, limit }) });
  }
  assetDetails(assetId: string): Observable<CheckOutDetails> { return this.http.get<CheckOutDetails>(`${BASE}/assets/${encodeURIComponent(assetId)}`); }
  assetHistory(assetId: string): Observable<CheckOut[]> { return this.http.get<CheckOut[]>(`${BASE}/assets/${encodeURIComponent(assetId)}/history`); }
  get(id: string): Observable<CheckOut> { return this.http.get<CheckOut>(`${BASE}/${encodeURIComponent(id)}`); }
  details(id: string): Observable<CheckOutDetails> { return this.http.get<CheckOutDetails>(`${BASE}/${encodeURIComponent(id)}/details`); }

  checkOut(body: CheckOutAssetsRequest): Observable<CheckOut[]> { return this.http.post<CheckOut[]>(BASE, body); }
  checkInMany(body: CheckInAssetsRequest): Observable<CheckOut[]> { return this.http.post<CheckOut[]>(`${BASE}/check-in`, body); }
  update(id: string, body: UpdateCheckOutRequest): Observable<CheckOut> { return this.http.put<CheckOut>(`${BASE}/${encodeURIComponent(id)}`, body); }
  extend(id: string, body: ExtendCheckOutRequest): Observable<CheckOut> { return this.http.post<CheckOut>(`${BASE}/${encodeURIComponent(id)}/extend`, body); }
  checkIn(id: string, body: CheckInRequest): Observable<CheckOut> { return this.http.post<CheckOut>(`${BASE}/${encodeURIComponent(id)}/check-in`, body); }
  remove(id: string): Observable<void> { return this.http.delete<void>(`${BASE}/${encodeURIComponent(id)}`); }
}
