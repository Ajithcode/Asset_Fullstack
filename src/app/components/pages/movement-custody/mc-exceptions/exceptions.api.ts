import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

export interface McExceptionLink { type: string; id: string | null; number: string | null; note: string | null; }
export interface McExceptionPerson { type: string | null; id: string | null; name: string; department: string | null; }
export interface McExceptionActivity { at: string; by: string | null; action: string; fromStatus: string | null; toStatus: string | null; remarks: string | null; }

/**
 * MovementCustodyExceptionResponse. status: Detected, Investigating, Assigned, Corrective Action (still being worked, `open`),
 * Resolved, Closed or Dismissed.
 */
export interface McException {
  id: string;
  exceptionNumber: string;
  exceptionType: string;
  severity: string;
  status: string;
  open: boolean;
  assetId: string;
  assetCode: string | null;
  assetName: string | null;
  title: string;
  details: string | null;
  detectedAt: string;
  lastDetectedAt: string;
  occurrences: number;
  detectedBy: string | null;
  sources: string[];
  sourceModule: string;
  sourceReference: string | null;
  siteId: string | null;
  siteName: string | null;
  expectedLocation: string | null;
  observedLocation: string | null;
  linkedTransaction: McExceptionLink | null;
  currentCustodian: McExceptionPerson | null;
  assignedTo: McExceptionPerson | null;
  assignedAt: string | null;
  ageHours: number;
  age: string;
  slaHours: number | null;
  dueAt: string | null;
  slaUsedPercent: number | null;
  slaBreached: boolean;
  rootCause: string | null;
  correctiveAction: string | null;
  acknowledgedBy: string | null;
  acknowledgedAt: string | null;
  resolvedBy: string | null;
  resolvedAt: string | null;
  resolution: string | null;
  closedBy: string | null;
  closedAt: string | null;
  manual: boolean;
  history: McExceptionActivity[];
}

/** ExceptionListResponse: the rows plus the count per type (other filters applied, type not). */
export interface McExceptionList { total: number; countsByType: Record<string, number>; items: McException[]; }

/** MovementCustodyExceptionSummary. */
export interface McExceptionSummary {
  open: number; detected: number; investigating: number; assigned: number; correctiveAction: number;
  resolved: number; closed: number; dismissed: number; slaBreached: number; unassigned: number;
  openByType: Record<string, number>; openBySeverity: Record<string, number>; openBySite: Record<string, number>;
  meanHoursToResolve: number | null;
}

export interface McExceptionOptions {
  types: string[]; statuses: string[]; openStages: string[]; severities: string[];
  sites: { id: string; name: string }[]; linkedTypes: string[]; sources: Record<string, string>;
}

/** ExceptionTriggerResponse: one row of the Exception Trigger Reference. */
export interface McExceptionTrigger {
  type: string; trigger: string; detectedFrom: string[]; defaultSeverity: string; slaHours: number; manualAllowed: boolean; inCurrentView: number;
}

/** ExceptionScanResult (POST /scan). */
export interface McExceptionScan { at: string; raised: number; resolved: number; enriched: number; raisedByType: Record<string, number>; }

/** UpdateExceptionRequest (PUT /{id}): only the fields given change; open exceptions only. slaHours 1–2160, texts ≤ 1000. */
export interface McExceptionUpdate {
  title?: string | null; details?: string | null; severity?: string | null;
  expectedLocation?: string | null; observedLocation?: string | null; slaHours?: number | null;
}

/** ExceptionDecisionRequest. */
export interface McExceptionDecision { remarks?: string | null; rootCause?: string | null; correctiveAction?: string | null; }

/** Movement & Custody exceptions (/api/movement-custody-exceptions). */
@Injectable({ providedIn: 'root' })
export class ExceptionsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}movement-custody-exceptions`;
  private url(id: string, action: string): string { return `${this.base}/${encodeURIComponent(id)}/${action}`; }

  /** status: "open" (service default), a stage, "finished" or "all". */
  list(q: { status?: string; type?: string; severity?: string; siteId?: string; assetId?: string; search?: string; limit?: number } = {}): Observable<McExceptionList> {
    return this.http.get<McExceptionList>(this.base, { params: mcParams(q) });
  }
  get(id: string): Observable<McException> { return this.http.get<McException>(`${this.base}/${encodeURIComponent(id)}`); }
  summary(siteId?: string): Observable<McExceptionSummary> { return this.http.get<McExceptionSummary>(`${this.base}/summary`, { params: mcParams({ siteId }) }); }
  options(): Observable<McExceptionOptions> { return this.http.get<McExceptionOptions>(`${this.base}/options`, { params: mcParams() }); }
  triggers(q: { siteId?: string; severity?: string } = {}): Observable<McExceptionTrigger[]> {
    return this.http.get<McExceptionTrigger[]>(`${this.base}/triggers`, { params: mcParams(q) });
  }
  /** Runs the exception detectors now: raises new exceptions and resolves those whose condition cleared. */
  scan(): Observable<McExceptionScan> { return this.http.post<McExceptionScan>(`${this.base}/scan`, null); }

  /** PUT /{id}: edits an open exception (409 once it is resolved, closed or dismissed). */
  update(id: string, body: McExceptionUpdate): Observable<McException> {
    return this.http.put<McException>(`${this.base}/${encodeURIComponent(id)}`, body);
  }
  /** DELETE /{id}: only a manually raised exception still Detected (409 otherwise: dismiss it instead). */
  remove(id: string): Observable<void> { return this.http.delete<void>(`${this.base}/${encodeURIComponent(id)}`); }

  /** Detected → Investigating (remarks optional). */
  investigate(id: string, remarks?: string | null): Observable<McException> { return this.http.post<McException>(this.url(id, 'investigate'), { remarks: remarks || null }); }
  /** Earlier name of investigate. */
  acknowledge(id: string, remarks?: string | null): Observable<McException> { return this.http.post<McException>(this.url(id, 'acknowledge'), { remarks: remarks || null }); }
  /** A user (user id, username or email) or a team name. */
  assign(id: string, assignTo: string, remarks?: string | null): Observable<McException> { return this.http.post<McException>(this.url(id, 'assign'), { assignTo, remarks: remarks || null }); }
  /** Root cause and corrective action both required. */
  correctiveAction(id: string, body: { rootCause: string | null; correctiveAction: string; remarks?: string | null }): Observable<McException> {
    return this.http.post<McException>(this.url(id, 'corrective-action'), body);
  }
  /** Remarks required (≤ 500); High / Critical also need a root cause. */
  resolve(id: string, body: McExceptionDecision): Observable<McException> { return this.http.post<McException>(this.url(id, 'resolve'), body); }
  /** Resolved → Closed (remarks optional). */
  close(id: string, remarks?: string | null): Observable<McException> { return this.http.post<McException>(this.url(id, 'close'), { remarks: remarks || null }); }
  /** Reason required (e.g. false positive). */
  dismiss(id: string, remarks: string): Observable<McException> { return this.http.post<McException>(this.url(id, 'dismiss'), { remarks }); }
  /** Resolved / Dismissed → Investigating; reason required. */
  reopen(id: string, remarks: string): Observable<McException> { return this.http.post<McException>(this.url(id, 'reopen'), { remarks }); }
}
