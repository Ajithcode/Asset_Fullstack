import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from './mc-api';

/**
 * Reservation Management API (A360.MovementCustody.Api, /api/reservations). The interfaces mirror the C# records in
 * Contracts/ReservationContracts.cs (JSON is camelCase); dates are ISO strings in UTC.
 */

// ---------------------------------------------------------------- Shared shapes

/** Domain Custodian (CustodyRecord.cs). */
export interface ResPerson {
  custodianType?: string | null; custodianId?: string | null; custodianCode?: string | null; custodianName: string;
  departmentName?: string | null; designation?: string | null;
}
export interface ResLocation { id?: string | null; name: string; }
export interface ResPeriod { start: string; end: string; }
export interface ResRecurrence { pattern: string; interval: number; occurrences?: number | null; until?: string | null; }
export interface ResItem { assetId: string; assetCode?: string | null; assetTag?: string | null; assetName?: string | null; category?: string | null; assetType?: string | null; }
export interface ResUsage {
  assetId: string; periodStart: string; checkOutId?: string | null; checkOutNumber?: string | null; checkedOutAt?: string | null;
  expectedReturnAt?: string | null; checkedInAt?: string | null; error?: string | null;
}
export interface ResApprovalStep { level: number; role: string; userName?: string | null; name?: string | null; status: string; actedBy?: string | null; actedAt?: string | null; remarks?: string | null; }
export interface ResAttachment { fileName: string; fileUrl: string; contentType?: string | null; fileSize?: number | null; }
export interface ResChange { changedBy?: string | null; changedAt: string; summary: string; reason?: string | null; }
/** MovementWorkflowStage: state is done, current, rejected, skipped or upcoming. */
export interface ResWorkflowStage { key: string; label: string; state: string; role?: string | null; assigneeName?: string | null; actedBy?: string | null; at?: string | null; remarks?: string | null; badge?: string | null; }
/** CustodyActionInfo: a button the user may press (Enabled false with the reason otherwise). */
export interface ResAction { key: string; label: string; enabled: boolean; disabledReason?: string | null; method: string; path: string; }

// ---------------------------------------------------------------- Reservation

export interface Reservation {
  id: string; reservationNumber?: string | null; status: string; isOverdue: boolean; requestType: string; purpose?: string | null;
  requestor?: ResPerson | null; department?: string | null; costCenter?: string | null; projectReference?: string | null; remarks?: string | null;
  from?: string | null; to?: string | null; durationHours: number; duration?: string | null; periods: ResPeriod[]; nextPeriod?: ResPeriod | null;
  recurrence?: ResRecurrence | null; location?: ResLocation | null; reserveFor?: ResPerson | null; autoCheckOut: boolean; autoCheckIn: boolean;
  items: ResItem[]; usages: ResUsage[]; approvalSteps: ResApprovalStep[]; currentApprover?: string | null; attachments: ResAttachment[];
  requestedBy?: string | null; submittedAt?: string | null; approvedAt?: string | null; bookedBy?: string | null; bookedAt?: string | null;
  rejectedBy?: string | null; rejectedAt?: string | null; rejectionReason?: string | null; cancelledBy?: string | null; cancelledAt?: string | null;
  cancellationReason?: string | null; completedAt?: string | null; changes: ResChange[];
  createdBy?: string | null; createdAt?: string | null; updatedBy?: string | null; updatedAt?: string | null; clientId?: string | null;
}

export interface ReservationAssetInfo {
  assetId: string; assetCode?: string | null; assetName?: string | null; category?: string | null; assetType?: string | null; model?: string | null;
  imageUrl?: string | null; location?: string | null; availability: string; checkOutId?: string | null; checkOutNumber?: string | null;
  checkedOutAt?: string | null; expectedReturnAt?: string | null;
}
export interface ReservationDetails { reservation: Reservation; workflow: ResWorkflowStage[]; assets: ReservationAssetInfo[]; actions: ResAction[]; }

export interface ResRecurrenceRequest { pattern?: string | null; interval?: number | null; occurrences?: number | null; until?: string | null; }
export interface ResApproverRequest { role?: string | null; userName?: string | null; name?: string | null; }
/** ReservationRequest: POST saves a draft unless submit is true; PUT changes a draft, request or booking. */
export interface ReservationRequestBody {
  requestType?: string | null; purpose?: string | null; requestor?: ResPerson | null; department?: string | null; costCenter?: string | null;
  projectReference?: string | null; remarks?: string | null; from?: string | null; to?: string | null; recurrence?: ResRecurrenceRequest | null;
  location?: ResLocation | null; reserveFor?: ResPerson | null; autoCheckOut?: boolean | null; autoCheckIn?: boolean | null;
  assetIds?: string[] | null; approvers?: ResApproverRequest[] | null; attachments?: ResAttachment[] | null; submit?: boolean | null; changeReason?: string | null;
}

export interface ResApproverOption { level: number; role: string; userName?: string | null; name?: string | null; optional: boolean; condition?: string | null; }
export interface ResPolicyInfo {
  defaultMaxDurationHours: number; maxDurationHoursByCategory: Record<string, number>; maxAdvanceDays: number; maxOccurrences: number; maxAssets: number;
  requireConfirmation: boolean; earlyCheckOutMinutes: number; workdayStartHour: number; workdayEndHour: number; slotMinutes: number; workingDays: string[];
}
export interface ReservationOptions {
  requestTypes: string[]; statuses: string[]; recurrencePatterns: string[]; boardTabs: string[]; overdueTabs: string[]; overdueDurations: string[];
  calendarViews: string[]; conditions: string[]; defaultApprovers: ResApproverOption[]; policy: ResPolicyInfo;
}

// ---------------------------------------------------------------- Availability

export interface AvailabilityConflict { type: string; blocking: boolean; reference?: string | null; referenceId?: string | null; holder?: string | null; from?: string | null; to?: string | null; message: string; }
export interface AssetAvailabilityResult { assetId: string; assetCode?: string | null; assetName?: string | null; category?: string | null; available: boolean; status: string; conflicts: AvailabilityConflict[]; warnings: AvailabilityConflict[]; }
export interface AvailabilityCheckResponse { allAvailable: boolean; message: string; periods: ResPeriod[]; assets: AssetAvailabilityResult[]; }
export interface AvailabilityCheckBody { assetIds: string[]; from: string; to: string; recurrence?: ResRecurrenceRequest | null; excludeReservationId?: string | null; }
export interface ReservationAssetOption {
  assetId: string; assetCode: string; assetName?: string | null; model?: string | null; category?: string | null; assetType?: string | null;
  location?: string | null; imageUrl?: string | null; available: boolean; status: string; reason?: string | null;
}
/** state: available, reserved, pending, in-use, maintenance or partial. */
export interface AvailabilityDay { date: string; state: string; busyHours: number; workingDay: boolean; }
/** state: Booked, Reserved, Pending, In Use, Maintenance or Available. */
export interface AvailabilitySlot { start: string; end: string; label: string; state: string; reservationId?: string | null; reservationNumber?: string | null; holder?: string | null; }
export interface AssetAvailabilityCalendar { assetId: string; assetCode?: string | null; assetName?: string | null; month: string; date: string; utcOffsetMinutes: number; days: AvailabilityDay[]; slots: AvailabilitySlot[]; }
export interface ReservationUtilization { from: string; to: string; categories: string[]; totalAssets: number; reserved: number; inUse: number; underMaintenance: number; available: number; utilizationPercent: number; }

// ---------------------------------------------------------------- Approval / Booking board

export interface ReservationBoardRow {
  id: string; reservationNumber?: string | null; assetId?: string | null; assetCode?: string | null; assetName?: string | null; assetCount: number;
  assetCodes: string[]; requestor?: string | null; department?: string | null; purpose?: string | null; requestType: string; from?: string | null; to?: string | null;
  duration?: string | null; occurrences: number; status: string; currentApprover?: string | null; canApprove: boolean;
}
export interface ReservationBoardPage { tab: string; rows: ReservationBoardRow[]; page: number; pageSize: number; totalCount: number; totalPages: number; tabCounts: Record<string, number>; }
export interface ReservationSummary { totalRequests: number; approved: number; pendingApproval: number; booked: number; rejected: number; cancelled: number; inUse: number; overdue: number; onTimeBookingPercent: number; }
export interface ReservationFilters { categories: string[]; assetTypes: string[]; requestors: string[]; departments: string[]; requestTypes: string[]; statuses: string[]; }
export interface ReservationBoardQuery { category?: string; assetType?: string; requestor?: string; requestType?: string; status?: string; from?: string; to?: string; search?: string; tab?: string; }

// ---------------------------------------------------------------- Overdue

export interface OverdueRow {
  reservationId: string; reservationNumber?: string | null; checkOutId: string; checkOutNumber?: string | null; assetId: string; assetCode?: string | null;
  assetName?: string | null; category?: string | null; assetType?: string | null; custodian?: string | null; custodianCode?: string | null; department?: string | null;
  checkedOutAt: string; expectedReturnAt: string; status: string; overdueHours: number; overdueBy?: string | null; actions: ResAction[];
}
export interface OverduePage { tab: string; rows: OverdueRow[]; page: number; pageSize: number; totalCount: number; totalPages: number; tabCounts: Record<string, number>; }
export interface OverdueFilters { categories: string[]; assetTypes: string[]; departments: string[]; custodians: string[]; overdueDurations: string[]; }
export interface OverdueQuery { category?: string; assetType?: string; department?: string; custodian?: string; overdueDuration?: string; from?: string; to?: string; search?: string; tab?: string; }

// ---------------------------------------------------------------- Calendar

/** type: Reserved, Pending, In Use, Overdue or Maintenance. */
export interface CalendarBlock { type: string; start: string; end: string; label: string; reservationId?: string | null; reservationNumber?: string | null; checkOutId?: string | null; reference?: string | null; holder?: string | null; }
export interface CalendarAssetRow { assetId: string; assetCode: string; assetName?: string | null; category?: string | null; assetType?: string | null; location?: string | null; imageUrl?: string | null; status: string; blocks: CalendarBlock[]; }
export interface CalendarResponse { view: string; from: string; to: string; utcOffsetMinutes: number; days: string[]; assets: CalendarAssetRow[]; page: number; pageSize: number; totalCount: number; totalPages: number; }
export interface CalendarSummary { from: string; to: string; reservableAssets: number; reserved: number; available: number; inUse: number; overdue: number; underMaintenance: number; utilizationPercent: number; }
export interface CalendarFilters { categories: string[]; assetTypes: string[]; locations: string[]; custodians: string[]; views: string[]; }
export interface CalendarAssetDetails {
  assetId: string; assetCode: string; assetName?: string | null; category?: string | null; assetType?: string | null; model?: string | null; imageUrl?: string | null;
  status: string; currentLocation?: string | null; owner?: string | null; custodian?: string | null; reservationPolicy: string; maxDurationHours: number;
  upcoming: CalendarBlock[]; actions: ResAction[];
}
export interface CalendarQuery { category?: string; assetType?: string; location?: string; custodian?: string; search?: string; view?: string; date?: string; }

/** The user's offset from UTC in minutes (what the service calls utcOffsetMinutes). */
export function utcOffset(): number { return -new Date().getTimezoneOffset(); }

/** Local 'YYYY-MM-DD' of a date. */
export function localDay(d: Date): string { return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; }

/** '19 Nov 2026, 09:00 AM' in local time; '–' when empty. */
export function fmtDateTime(iso: string | null | undefined): string {
  if (!iso) return '–';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '–';
  return d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true }).replace(/ (am|pm)$/i, (m) => m.toUpperCase());
}
/** '19 Nov 2026' in local time; '–' when empty. */
export function fmtDate(iso: string | null | undefined): string {
  if (!iso) return '–';
  const d = new Date(iso);
  return isNaN(d.getTime()) ? '–' : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

@Injectable({ providedIn: 'root' })
export class ReservationApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}reservations`;

  // Reads
  list(q: { search?: string; status?: string; assetId?: string } = {}): Observable<Reservation[]> { return this.http.get<Reservation[]>(this.base, { params: mcParams(q) }); }
  get(id: string): Observable<Reservation> { return this.http.get<Reservation>(`${this.base}/${encodeURIComponent(id)}`); }
  details(id: string): Observable<ReservationDetails> { return this.http.get<ReservationDetails>(`${this.base}/${encodeURIComponent(id)}/details`); }
  options(): Observable<ReservationOptions> { return this.http.get<ReservationOptions>(`${this.base}/options`); }
  assetOptions(q: { search?: string; category?: string; assetType?: string; from?: string; to?: string; excludeReservationId?: string; limit?: number } = {}): Observable<ReservationAssetOption[]> {
    return this.http.get<ReservationAssetOption[]>(`${this.base}/asset-options`, { params: mcParams(q) });
  }
  assetAvailability(assetId: string, q: { month?: string; date?: string } = {}): Observable<AssetAvailabilityCalendar> {
    return this.http.get<AssetAvailabilityCalendar>(`${this.base}/assets/${encodeURIComponent(assetId)}/availability`, { params: mcParams({ ...q, utcOffsetMinutes: utcOffset() }) });
  }
  utilization(q: { assetIds?: string; category?: string; month?: string } = {}): Observable<ReservationUtilization> {
    return this.http.get<ReservationUtilization>(`${this.base}/utilization`, { params: mcParams({ ...q, utcOffsetMinutes: utcOffset() }) });
  }

  // Changes
  checkAvailability(body: AvailabilityCheckBody): Observable<AvailabilityCheckResponse> { return this.http.post<AvailabilityCheckResponse>(`${this.base}/availability/check`, body); }
  create(body: ReservationRequestBody): Observable<Reservation> { return this.http.post<Reservation>(this.base, body); }
  update(id: string, body: ReservationRequestBody): Observable<Reservation> { return this.http.put<Reservation>(`${this.base}/${encodeURIComponent(id)}`, body); }
  remove(id: string): Observable<unknown> { return this.http.delete(`${this.base}/${encodeURIComponent(id)}`); }
  submit(id: string): Observable<Reservation> { return this.http.post<Reservation>(`${this.base}/${encodeURIComponent(id)}/submit`, {}); }
  approve(id: string, remarks?: string): Observable<Reservation> { return this.http.post<Reservation>(`${this.base}/${encodeURIComponent(id)}/approve`, { remarks: remarks || null }); }
  reject(id: string, reason: string): Observable<Reservation> { return this.http.post<Reservation>(`${this.base}/${encodeURIComponent(id)}/reject`, { reason }); }
  confirm(id: string): Observable<Reservation> { return this.http.post<Reservation>(`${this.base}/${encodeURIComponent(id)}/confirm`, {}); }
  cancel(id: string, reason: string): Observable<Reservation> { return this.http.post<Reservation>(`${this.base}/${encodeURIComponent(id)}/cancel`, { reason }); }
  checkOut(id: string, body: { assetIds?: string[] | null; conditionOut?: string | null; remarks?: string | null } = {}): Observable<ReservationDetails> {
    return this.http.post<ReservationDetails>(`${this.base}/${encodeURIComponent(id)}/check-out`, body);
  }
  checkIn(id: string, body: { assetIds?: string[] | null; conditionIn?: string | null; remarks?: string | null } = {}): Observable<ReservationDetails> {
    return this.http.post<ReservationDetails>(`${this.base}/${encodeURIComponent(id)}/check-in`, body);
  }
  /** Extend a check-out (CheckOutEndpoints: POST /api/check-outs/{id}/extend), offered by the Overdue rows. */
  extendCheckOut(checkOutId: string, newExpectedReturnAt: string, reason: string): Observable<unknown> {
    return this.http.post(`${MC_API}check-outs/${encodeURIComponent(checkOutId)}/extend`, { newExpectedReturnAt, reason });
  }

  // Approval / Booking board
  board(q: ReservationBoardQuery, page: number, pageSize: number): Observable<ReservationBoardPage> {
    return this.http.get<ReservationBoardPage>(`${this.base}/board`, { params: mcParams({ ...q, page, pageSize }) });
  }
  boardSummary(q: ReservationBoardQuery): Observable<ReservationSummary> { return this.http.get<ReservationSummary>(`${this.base}/board/summary`, { params: mcParams({ ...q, tab: undefined }) }); }
  boardFilters(): Observable<ReservationFilters> { return this.http.get<ReservationFilters>(`${this.base}/board/filters`, { params: mcParams() }); }
  boardExport(q: ReservationBoardQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/board/export`, { params: mcParams({ ...q }), responseType: 'blob', observe: 'response' });
  }

  // Overdue
  overdue(q: OverdueQuery, page: number, pageSize: number): Observable<OverduePage> {
    return this.http.get<OverduePage>(`${this.base}/overdue`, { params: mcParams({ ...q, page, pageSize, utcOffsetMinutes: utcOffset() }) });
  }
  overdueFilters(): Observable<OverdueFilters> { return this.http.get<OverdueFilters>(`${this.base}/overdue/filters`, { params: mcParams() }); }
  overdueExport(q: OverdueQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/overdue/export`, { params: mcParams({ ...q, utcOffsetMinutes: utcOffset() }), responseType: 'blob', observe: 'response' });
  }

  // Calendar
  calendar(q: CalendarQuery, page = 1, pageSize = 100): Observable<CalendarResponse> {
    return this.http.get<CalendarResponse>(`${this.base}/calendar`, { params: mcParams({ ...q, page, pageSize, utcOffsetMinutes: utcOffset() }) });
  }
  calendarSummary(q: CalendarQuery): Observable<CalendarSummary> {
    return this.http.get<CalendarSummary>(`${this.base}/calendar/summary`, { params: mcParams({ ...q, utcOffsetMinutes: utcOffset() }) });
  }
  calendarFilters(): Observable<CalendarFilters> { return this.http.get<CalendarFilters>(`${this.base}/calendar/filters`, { params: mcParams() }); }
  calendarAsset(assetId: string): Observable<CalendarAssetDetails> {
    return this.http.get<CalendarAssetDetails>(`${this.base}/calendar/assets/${encodeURIComponent(assetId)}`, { params: mcParams({ utcOffsetMinutes: utcOffset() }) });
  }
  calendarExport(q: CalendarQuery): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/calendar/export`, { params: mcParams({ ...q, utcOffsetMinutes: utcOffset() }), responseType: 'blob', observe: 'response' });
  }
}
