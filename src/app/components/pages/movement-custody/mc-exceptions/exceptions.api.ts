import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

/** Mirrors MovementCustodyExceptionResponse (Endpoints/MovementCustodyExceptionEndpoints.cs). */
export interface McException {
  id: string; exceptionNumber: string; exceptionType: string; severity: string; status: string; assetId: string; assetCode?: string | null;
  assetName?: string | null; title: string; details?: string | null; sourceModule: string; sourceReference?: string | null; location?: string | null;
  detectedAt: string; lastDetectedAt: string; occurrences: number; relatedMovementId?: string | null; acknowledgedBy?: string | null;
  acknowledgedAt?: string | null; resolvedBy?: string | null; resolvedAt?: string | null; resolution?: string | null;
}
/** MovementCustodyExceptionSummary. */
export interface McExceptionSummary { open: number; acknowledged: number; resolved: number; openByType: Record<string, number>; }
export interface McExceptionOptions { types: string[]; statuses: string[]; }

@Injectable({ providedIn: 'root' })
export class ExceptionsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${MC_API}movement-custody-exceptions`;

  list(q: { status?: string; type?: string; assetId?: string } = {}): Observable<McException[]> { return this.http.get<McException[]>(this.base, { params: mcParams(q) }); }
  get(id: string): Observable<McException> { return this.http.get<McException>(`${this.base}/${encodeURIComponent(id)}`); }
  summary(): Observable<McExceptionSummary> { return this.http.get<McExceptionSummary>(`${this.base}/summary`, { params: mcParams() }); }
  options(): Observable<McExceptionOptions> { return this.http.get<McExceptionOptions>(`${this.base}/options`); }
  /** ExceptionDecisionRequest: remarks optional. */
  acknowledge(id: string, remarks?: string): Observable<McException> { return this.http.post<McException>(`${this.base}/${encodeURIComponent(id)}/acknowledge`, { remarks: remarks || null }); }
  /** Remarks (how it was resolved) are required, at most 500 characters. */
  resolve(id: string, remarks: string): Observable<McException> { return this.http.post<McException>(`${this.base}/${encodeURIComponent(id)}/resolve`, { remarks }); }
}
